using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Clippings.Core.Helpers;
using SkiaSharp;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Clippings.Platform.Ocr;

public sealed record OcrLanguageInfo(string Tag, string DisplayName);

public sealed record OcrRecognitionResult(string Text, string LanguageTag);

public sealed class WindowsOcrService
{
    public IReadOnlyList<OcrLanguageInfo> GetAvailableLanguages()
    {
        return OcrEngine.AvailableRecognizerLanguages
            .Select(language => new OcrLanguageInfo(language.LanguageTag, language.DisplayName))
            .ToList();
    }

    public async Task<OcrRecognitionResult> RecognizeAsync(
        SKBitmap bitmap,
        string? languageTag = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        cancellationToken.ThrowIfCancellationRequested();

        var engine = CreateEngine(languageTag)
            ?? throw new InvalidOperationException("系統尚未安裝可用的 Windows OCR 語言套件。");

        using var softwareBitmap = ConvertToSoftwareBitmap(bitmap);
        var result = await engine.RecognizeAsync(softwareBitmap).AsTask(cancellationToken).ConfigureAwait(false);
        var lines = result.Lines
            .Select(line => (IReadOnlyList<string>)line.Words.Select(word => word.Text).ToList())
            .ToList();

        var text = OcrTextFormatter.FormatLines(lines);
        return new OcrRecognitionResult(text, engine.RecognizerLanguage.LanguageTag);
    }

    private static OcrEngine? CreateEngine(string? languageTag)
    {
        if (!string.IsNullOrWhiteSpace(languageTag))
        {
            var language = new Language(languageTag);
            if (OcrEngine.IsLanguageSupported(language))
            {
                return OcrEngine.TryCreateFromLanguage(language);
            }
        }

        var userEngine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (userEngine is not null)
        {
            return userEngine;
        }

        var firstAvailable = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault();
        return firstAvailable is null ? null : OcrEngine.TryCreateFromLanguage(firstAvailable);
    }

    private static SoftwareBitmap ConvertToSoftwareBitmap(SKBitmap source)
    {
        SKBitmap? converted = null;
        var target = source;
        if (source.ColorType != SKColorType.Bgra8888 || source.AlphaType != SKAlphaType.Premul)
        {
            converted = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(converted);
            canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
            target = converted;
        }

        try
        {
            var byteCount = target.ByteCount;
            var pixels = new byte[byteCount];
            Marshal.Copy(target.GetPixels(), pixels, 0, byteCount);
            return SoftwareBitmap.CreateCopyFromBuffer(
                pixels.AsBuffer(),
                BitmapPixelFormat.Bgra8,
                target.Width,
                target.Height,
                BitmapAlphaMode.Premultiplied);
        }
        finally
        {
            converted?.Dispose();
        }
    }
}
