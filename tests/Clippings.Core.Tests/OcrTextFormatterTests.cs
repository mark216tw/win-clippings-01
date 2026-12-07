using Clippings.Core.Helpers;

namespace Clippings.Core.Tests;

public sealed class OcrTextFormatterTests
{
    [Fact]
    public void JoinWords_RemovesArtificialSpacesBetweenCjkCharacters()
    {
        var result = OcrTextFormatter.JoinWords(["剪", "貼", "簿", "工", "具"]);
        Assert.Equal("剪貼簿工具", result);
    }

    [Fact]
    public void JoinWords_PreservesSpacesBetweenEnglishWords()
    {
        var result = OcrTextFormatter.JoinWords(["Hello", "World", "2026"]);
        Assert.Equal("Hello World 2026", result);
    }

    [Fact]
    public void JoinWords_HandlesMixedChineseAndEnglishCleanly()
    {
        var result = OcrTextFormatter.JoinWords(["使", "用", "Windows", "OCR", "辨", "識"]);
        Assert.Equal("使用Windows OCR辨識", result);
    }

    [Fact]
    public void FormatLines_JoinsMultipleLinesAndSkipsEmpty()
    {
        var lines = new List<IReadOnlyList<string>>
        {
            new[] { "第", "一", "行" },
            Array.Empty<string>(),
            new[] { "Line", "Two" },
        };

        var result = OcrTextFormatter.FormatLines(lines);
        Assert.Equal($"第一行{Environment.NewLine}Line Two", result);
    }
}
