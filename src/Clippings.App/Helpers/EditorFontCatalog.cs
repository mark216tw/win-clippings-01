using System.Collections.Concurrent;
using System.Windows.Markup;
using System.Windows.Media;
using SkiaSharp;

namespace Clippings.App.Helpers;

public static class EditorFontCatalog
{
    public const string DefaultFontFamily = "Microsoft JhengHei";

    private static readonly XmlLanguage EnUsLanguage = XmlLanguage.GetLanguage("en-us");
    private static readonly XmlLanguage ZhTwLanguage = XmlLanguage.GetLanguage("zh-tw");
    private static readonly XmlLanguage ZhHantLanguage = XmlLanguage.GetLanguage("zh-hant");
    private static readonly XmlLanguage ZhHkLanguage = XmlLanguage.GetLanguage("zh-hk");

    private static readonly (string FamilyName, string DisplayName)[] BuiltInTraditionalChineseFonts =
    [
        ("Microsoft JhengHei", "微軟正黑體"),
        ("DFKai-SB", "標楷體"),
        ("PMingLiU", "新細明體"),
        ("MingLiU", "細明體"),
    ];

    private static readonly HashSet<string> ExcludedFontFamilies = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft JhengHei UI",
    };

    private static readonly string[] CommonEnglishFonts =
    [
        "Arial",
        "Bahnschrift",
        "Calibri",
        "Cambria",
        "Cascadia Code",
        "Cascadia Mono",
        "Century Gothic",
        "Comic Sans MS",
        "Consolas",
        "Courier New",
        "Garamond",
        "Georgia",
        "Impact",
        "Palatino Linotype",
        "Segoe UI",
        "Tahoma",
        "Times New Roman",
        "Trebuchet MS",
        "Verdana",
    ];

    private static readonly ConcurrentDictionary<string, SKTypeface> TypefaceCache = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<EditorFontOption> GetAvailableFonts()
    {
        var installedByCanonical = new Dictionary<string, (string CanonicalName, string? TraditionalChineseName)>(StringComparer.OrdinalIgnoreCase);

        foreach (var family in Fonts.SystemFontFamilies)
        {
            var canonical = GetCanonicalFamilyName(family);
            if (string.IsNullOrWhiteSpace(canonical))
            {
                continue;
            }

            var tcName = TryGetTraditionalChineseName(family);
            if (!installedByCanonical.ContainsKey(canonical))
            {
                installedByCanonical[canonical] = (canonical, tcName);
            }
        }

        var result = new List<EditorFontOption>();
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Windows built-in Traditional Chinese fonts always appear at the very top.
        foreach (var (familyName, displayName) in BuiltInTraditionalChineseFonts)
        {
            if (installedByCanonical.ContainsKey(familyName) ||
                string.Equals(familyName, DefaultFontFamily, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(new EditorFontOption(familyName, displayName, IsTraditionalChinese: true));
                added.Add(familyName);
            }
        }

        // 2. Other installed Traditional Chinese fonts (e.g. Noto Sans TC, user-installed CJK TC fonts).
        var extraTcFonts = new List<EditorFontOption>();

        foreach (var (canonical, tcName) in installedByCanonical.Values)
        {
            if (added.Contains(canonical) || IsExcludedFont(canonical, tcName))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(tcName))
            {
                extraTcFonts.Add(new EditorFontOption(canonical, tcName, IsTraditionalChinese: true));
                added.Add(canonical);
            }
            else if (IsTraditionalChineseByName(canonical))
            {
                extraTcFonts.Add(new EditorFontOption(canonical, canonical, IsTraditionalChinese: true));
                added.Add(canonical);
            }
        }

        extraTcFonts.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase));
        result.AddRange(extraTcFonts);

        // 3. Common English fonts installed on the system.
        foreach (var familyName in CommonEnglishFonts)
        {
            if (!added.Contains(familyName) && installedByCanonical.TryGetValue(familyName, out var installed))
            {
                result.Add(new EditorFontOption(installed.CanonicalName, installed.CanonicalName, IsTraditionalChinese: false));
                added.Add(installed.CanonicalName);
            }
        }

        return result;
    }

    public static SKTypeface ResolveTypeface(string? familyName, SKTypeface fallback, bool isBold = false)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        if (string.IsNullOrWhiteSpace(familyName))
        {
            if (!isBold)
            {
                return fallback;
            }

            familyName = string.IsNullOrWhiteSpace(fallback.FamilyName)
                ? DefaultFontFamily
                : fallback.FamilyName;
        }

        var cacheKey = isBold ? $"{familyName}|B" : familyName;
        return TypefaceCache.GetOrAdd(
            cacheKey,
            static (_, state) => SKTypeface.FromFamilyName(state.Name, state.Bold ? SKFontStyle.Bold : SKFontStyle.Normal) ?? SKTypeface.Default,
            (Name: familyName, Bold: isBold));
    }

    private static bool IsExcludedFont(string canonicalName, string? tcName)
    {
        if (ExcludedFontFamilies.Contains(canonicalName) ||
            canonicalName.Contains("MingLiU", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(tcName) &&
            (tcName.Contains("細明體", StringComparison.Ordinal) ||
             tcName.Contains("微軟正黑體 UI", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private static bool IsTraditionalChineseByName(string canonicalName)
        => canonicalName.EndsWith(" TC", StringComparison.OrdinalIgnoreCase) ||
           canonicalName.EndsWith(" HK", StringComparison.OrdinalIgnoreCase) ||
           canonicalName.EndsWith(" Traditional", StringComparison.OrdinalIgnoreCase);

    private static string GetCanonicalFamilyName(FontFamily family)
    {
        if (family.FamilyNames.TryGetValue(EnUsLanguage, out var enName) && !string.IsNullOrWhiteSpace(enName))
        {
            return enName.Trim();
        }

        return family.Source?.Trim() ?? string.Empty;
    }

    private static string? TryGetTraditionalChineseName(FontFamily family)
    {
        if (family.FamilyNames.TryGetValue(ZhTwLanguage, out var zhTw) && !string.IsNullOrWhiteSpace(zhTw))
        {
            return zhTw.Trim();
        }

        if (family.FamilyNames.TryGetValue(ZhHantLanguage, out var zhHant) && !string.IsNullOrWhiteSpace(zhHant))
        {
            return zhHant.Trim();
        }

        if (family.FamilyNames.TryGetValue(ZhHkLanguage, out var zhHk) && !string.IsNullOrWhiteSpace(zhHk))
        {
            return zhHk.Trim();
        }

        return null;
    }
}
