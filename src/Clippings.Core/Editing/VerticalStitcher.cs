namespace Clippings.Core.Editing;

public readonly record struct VerticalStitchMatch(int OverlapRows, double MeanDifference, bool IsIdenticalFrame);

public static class VerticalStitcher
{
    public const double IdenticalFrameThreshold = 2.0;
    public const double MaxAcceptableOverlapDifference = 14.0;

    public static VerticalStitchMatch FindVerticalOverlap(
        ReadOnlySpan<byte> topBgra,
        int topHeight,
        ReadOnlySpan<byte> bottomBgra,
        int bottomHeight,
        int width,
        int minOverlap = 24,
        int maxOverlap = 0)
    {
        if (width <= 0 || topHeight <= 0 || bottomHeight <= 0)
        {
            return new VerticalStitchMatch(0, double.MaxValue, false);
        }

        var stride = width * 4;
        if (topBgra.Length < topHeight * stride || bottomBgra.Length < bottomHeight * stride)
        {
            return new VerticalStitchMatch(0, double.MaxValue, false);
        }

        // Ignore outer 10% margins to avoid scrollbars or window shadows skewing the match.
        var marginX = width >= 40 ? width / 10 : 0;
        var sampleStartX = marginX;
        var sampleEndX = Math.Max(sampleStartX + 1, width - marginX);
        var stepX = Math.Max(1, (sampleEndX - sampleStartX) / 64);

        var maxAllowed = maxOverlap > 0
            ? Math.Min(maxOverlap, Math.Min(topHeight, bottomHeight))
            : Math.Min(topHeight, bottomHeight);
        var minAllowed = Math.Clamp(minOverlap, 1, maxAllowed);

        if (topHeight >= bottomHeight)
        {
            var identicalDiff = ComputeBandDifference(
                topBgra,
                topHeight - bottomHeight,
                bottomBgra,
                0,
                bottomHeight,
                stride,
                sampleStartX,
                sampleEndX,
                stepX);
            if (identicalDiff <= IdenticalFrameThreshold)
            {
                return new VerticalStitchMatch(bottomHeight, identicalDiff, IsIdenticalFrame: true);
            }
        }

        var bestOverlap = 0;
        var bestDiff = double.MaxValue;

        for (var overlap = maxAllowed; overlap >= minAllowed; overlap--)
        {
            var topStartRow = topHeight - overlap;
            var diff = ComputeBandDifference(
                topBgra,
                topStartRow,
                bottomBgra,
                0,
                overlap,
                stride,
                sampleStartX,
                sampleEndX,
                stepX);

            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestOverlap = overlap;
                if (diff <= 0.5)
                {
                    break;
                }
            }
        }

        if (bestDiff > MaxAcceptableOverlapDifference)
        {
            return new VerticalStitchMatch(0, bestDiff, IsIdenticalFrame: false);
        }

        return new VerticalStitchMatch(bestOverlap, bestDiff, IsIdenticalFrame: false);
    }

    private static double ComputeBandDifference(
        ReadOnlySpan<byte> topBgra,
        int topStartRow,
        ReadOnlySpan<byte> bottomBgra,
        int bottomStartRow,
        int rowCount,
        int stride,
        int startX,
        int endX,
        int stepX)
    {
        var stepY = Math.Max(1, rowCount / 32);
        long totalDiff = 0;
        long samples = 0;

        for (var r = 0; r < rowCount; r += stepY)
        {
            var topRowOffset = (topStartRow + r) * stride;
            var bottomRowOffset = (bottomStartRow + r) * stride;

            for (var x = startX; x < endX; x += stepX)
            {
                var pTop = topRowOffset + x * 4;
                var pBot = bottomRowOffset + x * 4;
                totalDiff += Math.Abs(topBgra[pTop] - bottomBgra[pBot]);
                totalDiff += Math.Abs(topBgra[pTop + 1] - bottomBgra[pBot + 1]);
                totalDiff += Math.Abs(topBgra[pTop + 2] - bottomBgra[pBot + 2]);
                samples += 3;
            }
        }

        return samples == 0 ? double.MaxValue : (double)totalDiff / samples;
    }
}
