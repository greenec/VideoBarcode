using SkiaSharp;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VideoBarcode;

internal class FrameColorData
{
    [JsonPropertyName("P")]
    public uint PackedColor { get; set; }

    [JsonPropertyName("T")]
    public int TimestampMillisec { get; set; }

    // Implicit operator from uint turns 0xARGB into an SKColor
    [JsonIgnore]
    internal SKColor Color => PackedColor;

    public FrameColorData()
    {

    }

    internal FrameColorData(SKColor color, int timestampMsec)
    {
        PackedColor = (uint)color; // 0xARGB
        TimestampMillisec = timestampMsec;
    }

    internal static List<FrameColorData> Deserialize(string jsonFilePath)
        => JsonSerializer.Deserialize<List<FrameColorData>>(File.ReadAllText(jsonFilePath))
            ?? throw new InvalidOperationException("Failed to deserialize JSON file with color data");
}
