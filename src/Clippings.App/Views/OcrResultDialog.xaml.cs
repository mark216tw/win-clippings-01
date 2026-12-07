using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clippings.App.Strings;
using Clippings.Platform.Ocr;
using SkiaSharp;

namespace Clippings.App.Views;

public partial class OcrResultDialog : Window
{
    private readonly WindowsOcrService _ocrService;
    private readonly SKBitmap _bitmap;
    private bool _suppressLanguageChange;

    public OcrResultDialog(
        WindowsOcrService ocrService,
        SKBitmap bitmap,
        OcrRecognitionResult initialResult)
    {
        ArgumentNullException.ThrowIfNull(ocrService);
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(initialResult);

        InitializeComponent();

        _ocrService = ocrService;
        _bitmap = bitmap;

        _suppressLanguageChange = true;
        var languages = _ocrService.GetAvailableLanguages();
        LanguageCombo.ItemsSource = languages;
        LanguageCombo.SelectedValue = initialResult.LanguageTag;
        _suppressLanguageChange = false;

        ApplyResult(initialResult.Text, autoCopy: true);
    }

    private void ApplyResult(string text, bool autoCopy)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            ResultTextBox.Text = string.Empty;
            StatusLabel.Text = AppStrings.OcrNoTextFound;
            CopyButton.IsEnabled = false;
            return;
        }

        ResultTextBox.Text = text;
        CopyButton.IsEnabled = true;

        if (autoCopy)
        {
            TryCopyText(text);
            StatusLabel.Text = AppStrings.OcrCopiedToClipboard;
        }
        else
        {
            StatusLabel.Text = AppStrings.OcrCompleted;
        }
    }

    private async void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressLanguageChange || LanguageCombo.SelectedValue is not string tag)
        {
            return;
        }

        LanguageCombo.IsEnabled = false;
        CopyButton.IsEnabled = false;
        StatusLabel.Text = AppStrings.OcrRecognizing;
        try
        {
            var result = await _ocrService.RecognizeAsync(_bitmap, tag);
            ApplyResult(result.Text, autoCopy: true);
        }
        catch (Exception exception)
        {
            StatusLabel.Text = AppStrings.OcrFailedPrefix + exception.Message;
        }
        finally
        {
            LanguageCombo.IsEnabled = true;
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        var text = ResultTextBox.Text;
        if (!string.IsNullOrWhiteSpace(text))
        {
            TryCopyText(text);
            StatusLabel.Text = AppStrings.OcrCopiedToClipboard;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private static void TryCopyText(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch
        {
            // 剪貼簿暫時被其他程式佔用時忽略
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _bitmap.Dispose();
    }
}
