using System.Text;

namespace Clippings.Core.Helpers;

public static class OcrTextFormatter
{
    public static string FormatLines(IEnumerable<IReadOnlyList<string>> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var output = new List<string>();
        foreach (var words in lines)
        {
            var line = JoinWords(words);
            if (!string.IsNullOrWhiteSpace(line))
            {
                output.Add(line);
            }
        }

        return string.Join(Environment.NewLine, output);
    }

    public static string JoinWords(IReadOnlyList<string> words)
    {
        if (words.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        char? previousLast = null;

        foreach (var rawWord in words)
        {
            var word = rawWord?.Trim();
            if (string.IsNullOrEmpty(word))
            {
                continue;
            }

            if (previousLast is { } prev && NeedsSpace(prev, word[0]))
            {
                builder.Append(' ');
            }

            builder.Append(word);
            previousLast = word[^1];
        }

        return builder.ToString();
    }

    private static bool NeedsSpace(char left, char right)
    {
        if (IsCjkOrFullWidth(left) || IsCjkOrFullWidth(right))
        {
            return false;
        }

        if (right is ',' or '.' or ';' or ':' or '!' or '?' or ')' or ']' or '}')
        {
            return false;
        }

        if (left is '(' or '[' or '{')
        {
            return false;
        }

        return true;
    }

    private static bool IsCjkOrFullWidth(char ch) =>
        (ch >= '\u3000' && ch <= '\u303F') ||
        (ch >= '\u3040' && ch <= '\u30FF') ||
        (ch >= '\u3400' && ch <= '\u4DBF') ||
        (ch >= '\u4E00' && ch <= '\u9FFF') ||
        (ch >= '\uAC00' && ch <= '\uD7AF') ||
        (ch >= '\uF900' && ch <= '\uFAFF') ||
        (ch >= '\uFF00' && ch <= '\uFFEF');
}
