using System.Numerics;

namespace VideoBarcode;

internal static class SpanExtensions
{
    internal static T Sum<T>(this ReadOnlySpan<T> span) where T : INumber<T>
    {
        T sum = T.Zero;
        foreach (T item in span)
        {
            sum += item;
        }

        return sum;
    }

    internal static T Max<T>(this ReadOnlySpan<T> span) where T : INumber<T>, IMinMaxValue<T>
    {
        T maxValue = T.MinValue;
        foreach (T item in span)
        {
            if (item > maxValue)
            {
                maxValue = item;
            }
        }

        return maxValue;
    }
}