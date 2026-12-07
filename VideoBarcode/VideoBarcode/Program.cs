using System.Diagnostics;
using System.Text.Json;
using OpenCvSharp;
using SkiaSharp;
using VideoBarcode;

int sampleMsec = 1000;
bool parallelize = true;

string directory = @"/Users/Connor/Desktop/Video Barcode/Her";

string videoFilePath = Path.Combine(directory, "Her (2013).mp4");
string jsonFilePath = Path.Combine(directory, "Her.argb.uint.json");
string gradientFilePath = Path.Combine(directory, "Her.png");

if (!File.Exists(videoFilePath))
{
    throw new FileNotFoundException($"{videoFilePath} not found");
}

var sw = Stopwatch.StartNew();

// opens the video file (ffmpeg may not be needed as long as the native bindings are available for the platform)
var capture = new VideoCapture(videoFilePath);

Console.WriteLine($"Processing {Path.GetFileName(videoFilePath)}...");
Console.WriteLine($"Frame Rate: {capture.Fps} FPS, Sampling every {sampleMsec} ms");
Console.WriteLine($"Duration: {TimeSpan.FromSeconds(capture.FrameCount / capture.Fps)}");

IReadOnlyList<FrameColorData> averageColors;

// use the JSON file of average colors if it exists, otherwise compute a new list from the capture
if (File.Exists(jsonFilePath))
{
    averageColors = FrameColorData.Deserialize(jsonFilePath);
}
else
{
    averageColors = AverageColorsOfCapture(capture, sampleMsec, parallelize);

    // Serialize the average colors list and write it to a file.
    // Note that this is the "packed" color format used by ImageSharp, different from the bit-shifted ARGB int that System.Drawing.Color uses.
    // From MSB to LSB, Bgra32 will be packed into the uint as 0xARGB. LSB to MSB is 0xBGRA, hence the type name.
    File.WriteAllText(jsonFilePath, JsonSerializer.Serialize(averageColors));
}

var summarizedColors = SummarizeColorsByTime(averageColors);

WriteHistogram(gradientFilePath, summarizedColors, height: summarizedColors.Count / 4, width: summarizedColors.Count);

Console.WriteLine($"\nFinished. Took {sw.Elapsed}");

static IReadOnlyList<FrameColorData> AverageColorsOfCapture(VideoCapture capture, int sampleMsec, bool parallelize)
{
    int captureLengthSeconds = Convert.ToInt32(capture.FrameCount / capture.Fps);

    // this list represents the average color of every frame of the video
    var averageColorTasks = new List<Task<FrameColorData>>(capacity: captureLengthSeconds + 1);

    while (true)
    {
        // Mat is IDisposable
        var image = new Mat<Vec3b>();
        capture.Read(image);
        if (image.Empty())
        {
            break;
        }

        // read PosMsec here, because advancing the time seems to cause the value to decrease until the next capture.Read() call
        int timestampMillis = capture.PosMsec;

        var averageFrameColorTask = Task.Run(() =>
        {
            var frameColorData = new FrameColorData(AverageFrameColorHSV(image), timestampMillis);
            image.Dispose();

            return frameColorData;
        });
        averageColorTasks.Add(averageFrameColorTask);

        if (!parallelize)
        {
            // block rather than read the next frame right away
            averageFrameColorTask.GetAwaiter().GetResult();
        }

        // advance the time to the next sample
        capture.PosMsec += sampleMsec;

        // display progress, formatted to two decimal places. \r is a carriage return without a newline to overwrite the previous line
        float progress = (float)Math.Min(capture.PosFrames, capture.FrameCount) / capture.FrameCount;
        Console.Write($"\rProgress: {string.Format("{0:0.00}", progress * 100.0)}% {TimeSpan.FromMilliseconds(timestampMillis)}");
    }

    return Task.WhenAll(averageColorTasks).Result;
}

static SKColor AverageFrameColorHSV(Mat<Vec3b> image)
{
    // accumulators for hue, saturation, and value
    Span<int> hueCounts = stackalloc int[360];
    Span<float> saturationAccum = stackalloc float[360];
    Span<float> valueAccum = stackalloc float[360];

    int hue;
    float saturation, value;

    var indexer = image.GetIndexer();

    int height = image.Height;
    int width = image.Width;

    for (int y = 0; y < height; y++)
    {
        for (int x = 0; x < width; x++)
        {
            Vec3b pixel = indexer[y, x];
            var (h, s, v) = ColorHelp.RGBtoHSV(pixel.Item2, pixel.Item1, pixel.Item0);

            // Use cast instead of Convert because Convert will round up to 360 (out of bounds)
            hue = (int)h;

            hueCounts[hue] += 1;
            saturationAccum[hue] += s;
            valueAccum[hue] += v;
        }
    }

    // smooth out the hue array by adding neigboring hues
    var smoothHueCounts = SmoothArray(hueCounts, factor: 10, outputBuffer: stackalloc int[hueCounts.Length]);

    // compute the average hue, saturation, and value
    hue = smoothHueCounts.IndexOf(smoothHueCounts.Max());
    saturation = saturationAccum[hue] / hueCounts[hue];
    value = valueAccum[hue] / hueCounts[hue];

    if (double.IsNaN(saturation))
    {
        saturation = 0;
    }

    if (double.IsNaN(value))
    {
        value = 0;
    }

    var (r, g, b) = ColorHelp.HSVtoRGB(hue, saturation, value);
    return new SKColor((byte)r, (byte)g, (byte)b);
}

static ReadOnlySpan<int> SmoothArray(ReadOnlySpan<int> inputArr, int factor, Span<int> outputBuffer)
{
    for (int i = 0; i < inputArr.Length; i++)
    {
        int startIdx = Math.Max(0, i - factor);
        int end = Math.Min(inputArr.Length - 1, i + factor);

        outputBuffer[i] = inputArr.Slice(startIdx, length: end - startIdx + 1).Sum();
    }

    return outputBuffer;
}

static IReadOnlyList<SKColor> SummarizeColorsByTime(IReadOnlyList<FrameColorData> frameData)
{
    int totalFrames = frameData.Count;
    int numGroups = (frameData.Last().TimestampMillisec / 1_000) + 1;

    var colorGroups = Enumerable.Range(0, numGroups).Select(_ => new List<SKColor>()).ToList();

    foreach (FrameColorData entry in frameData)
    {
        int second = entry.TimestampMillisec / 1_000;
        colorGroups[second].Add(entry.Color);
    }

    return colorGroups.Select(g =>
    {
        if (g.Count == 0)
        {
            return SKColor.Empty; // black
        }

        byte averageRed = Convert.ToByte(g.Average(c => c.Red));
        byte averageGreen = Convert.ToByte(g.Average(c => c.Green));
        byte averageBlue = Convert.ToByte(g.Average(c => c.Blue));

        return new SKColor(averageRed, averageGreen, averageBlue);
    }).ToList();
}

static void WriteHistogram(string gradientFilePath, IReadOnlyList<SKColor> colors, int height, int width)
{
    using SKBitmap bitmap = new(new SKImageInfo(width, height));
    using SKCanvas canvas = new(bitmap);

    for (int i = 0; i < colors.Count; i++)
    {
        using var paint = new SKPaint { Color = colors[i] };
        var rect = new SKRect(left: i, top: 0, right: i + 1, bottom: height);

        canvas.DrawRect(rect, paint);
    }

    using SKImage image = SKImage.FromBitmap(bitmap);
    using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
    using FileStream stream = File.OpenWrite(gradientFilePath);
    data.SaveTo(stream);
}