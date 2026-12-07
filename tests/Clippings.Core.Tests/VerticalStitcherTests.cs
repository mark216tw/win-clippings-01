using Clippings.Core.Editing;

namespace Clippings.Core.Tests;

public sealed class VerticalStitcherTests
{
    private static byte[] CreatePatternImage(int width, int height, int rowOffset)
    {
        var buffer = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var globalY = y + rowOffset;
            for (var x = 0; x < width; x++)
            {
                var idx = (y * width + x) * 4;
                buffer[idx] = (byte)((globalY * 7 + x * 3) & 0xFF);
                buffer[idx + 1] = (byte)((globalY * 13 + x * 5) & 0xFF);
                buffer[idx + 2] = (byte)((globalY * 19 + x * 11) & 0xFF);
                buffer[idx + 3] = 255;
            }
        }

        return buffer;
    }

    [Fact]
    public void FindVerticalOverlap_FindsExactOverlapBetweenScrolledFrames()
    {
        const int width = 80;
        const int height = 100;
        var frame1 = CreatePatternImage(width, height, rowOffset: 0);
        var frame2 = CreatePatternImage(width, height, rowOffset: 40);

        var match = VerticalStitcher.FindVerticalOverlap(frame1, height, frame2, height, width, minOverlap: 16);

        Assert.False(match.IsIdenticalFrame);
        Assert.Equal(60, match.OverlapRows);
        Assert.True(match.MeanDifference < 0.1);
    }

    [Fact]
    public void FindVerticalOverlap_DetectsIdenticalFrameAtBottom()
    {
        const int width = 80;
        const int height = 100;
        var frame1 = CreatePatternImage(width, height, rowOffset: 0);
        var frame2 = CreatePatternImage(width, height, rowOffset: 0);

        var match = VerticalStitcher.FindVerticalOverlap(frame1, height, frame2, height, width, minOverlap: 16);

        Assert.True(match.IsIdenticalFrame);
        Assert.Equal(height, match.OverlapRows);
    }
}
