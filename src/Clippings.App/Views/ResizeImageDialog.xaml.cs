using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Clippings.App.Strings;
using Clippings.Core.Models;
using Clippings.Platform.Imaging;
using SkiaSharp;

namespace Clippings.App.Views;

public partial class ResizeImageDialog : Window
{
    private const int MinDimension = 8;
    private const int MaxDimension = 16000;
    private const int EstimateDebounceMs = 180;

    private readonly int _originalWidth;
    private readonly int _originalHeight;
    private readonly double _aspectRatio;
    private readonly ImageFormat _previewFormat;
    private readonly int _jpegQuality;
    private readonly SemaphoreSlim _bitmapGate = new(1, 1);

    private SKBitmap? _sourceBitmap;
    private CancellationTokenSource? _estimateCts;
    private long? _originalFileSize;
    private bool _updating;
    private bool _closed;

    public ResizeImageDialog(SKBitmap sourceBitmap, ImageFormat previewFormat = ImageFormat.Png, int jpegQuality = 90)
    {
        ArgumentNullException.ThrowIfNull(sourceBitmap);
        InitializeComponent();

        _sourceBitmap = sourceBitmap;
        _previewFormat = previewFormat;
        _jpegQuality = jpegQuality;
        _originalWidth = Math.Max(MinDimension, sourceBitmap.Width);
        _originalHeight = Math.Max(MinDimension, sourceBitmap.Height);
        _aspectRatio = (double)_originalWidth / _originalHeight;

        _updating = true;
        WidthBox.Text = _originalWidth.ToString(CultureInfo.InvariantCulture);
        HeightBox.Text = _originalHeight.ToString(CultureInfo.InvariantCulture);
        _updating = false;
    }

    public int TargetWidth { get; private set; }

    public int TargetHeight { get; private set; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var size = await ComputeEncodedSizeAsync(_originalWidth, _originalHeight, CancellationToken.None);
        if (_closed)
        {
            return;
        }

        _originalFileSize = size;
        var formatted = FormatFileSize(size, _previewFormat);
        OriginalSizeText.Text = formatted;

        if (TryGetValidDimensions(out var width, out var height) &&
            width == _originalWidth &&
            height == _originalHeight)
        {
            ResizedSizeText.Text = formatted;
        }
        else
        {
            ScheduleResizedSizeEstimate();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _estimateCts?.Cancel();
        _estimateCts?.Dispose();
        _estimateCts = null;

        _ = DisposeBitmapSafelyAsync();
    }

    private async Task DisposeBitmapSafelyAsync()
    {
        await _bitmapGate.WaitAsync().ConfigureAwait(false);
        try
        {
            _sourceBitmap?.Dispose();
            _sourceBitmap = null;
        }
        finally
        {
            _bitmapGate.Release();
            _bitmapGate.Dispose();
        }
    }

    private void OnWidthChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        if (KeepAspectCheckBox.IsChecked == true &&
            int.TryParse(WidthBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) &&
            width > 0)
        {
            _updating = true;
            var height = Math.Clamp((int)Math.Round(width / _aspectRatio), MinDimension, MaxDimension);
            HeightBox.Text = height.ToString(CultureInfo.InvariantCulture);
            _updating = false;
        }

        ScheduleResizedSizeEstimate();
    }

    private void OnHeightChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        if (KeepAspectCheckBox.IsChecked == true &&
            int.TryParse(HeightBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var height) &&
            height > 0)
        {
            _updating = true;
            var width = Math.Clamp((int)Math.Round(height * _aspectRatio), MinDimension, MaxDimension);
            WidthBox.Text = width.ToString(CultureInfo.InvariantCulture);
            _updating = false;
        }

        ScheduleResizedSizeEstimate();
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } &&
            double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale))
        {
            _updating = true;
            WidthBox.Text = Math.Clamp((int)Math.Round(_originalWidth * scale), MinDimension, MaxDimension)
                .ToString(CultureInfo.InvariantCulture);
            HeightBox.Text = Math.Clamp((int)Math.Round(_originalHeight * scale), MinDimension, MaxDimension)
                .ToString(CultureInfo.InvariantCulture);
            _updating = false;
            ScheduleResizedSizeEstimate();
        }
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        if (!TryGetValidDimensions(out var width, out var height))
        {
            return;
        }

        TargetWidth = width;
        TargetHeight = height;
        DialogResult = true;
    }

    private bool TryGetValidDimensions(out int width, out int height)
    {
        height = 0;
        return int.TryParse(WidthBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out width) &&
               int.TryParse(HeightBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out height) &&
               width >= MinDimension && width <= MaxDimension &&
               height >= MinDimension && height <= MaxDimension;
    }

    private void ScheduleResizedSizeEstimate()
    {
        if (_closed)
        {
            return;
        }

        _estimateCts?.Cancel();
        _estimateCts?.Dispose();
        _estimateCts = null;

        if (!TryGetValidDimensions(out var width, out var height))
        {
            ResizedSizeText.Text = "—";
            return;
        }

        if (width == _originalWidth && height == _originalHeight && _originalFileSize.HasValue)
        {
            ResizedSizeText.Text = FormatFileSize(_originalFileSize.Value, _previewFormat);
            return;
        }

        ResizedSizeText.Text = AppStrings.ResizeCalculating;
        var cts = new CancellationTokenSource();
        _estimateCts = cts;
        _ = UpdateResizedSizeAsync(width, height, cts.Token);
    }

    private async Task UpdateResizedSizeAsync(int width, int height, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(EstimateDebounceMs, cancellationToken);
            var size = await ComputeEncodedSizeAsync(width, height, cancellationToken);
            if (!cancellationToken.IsCancellationRequested && !_closed)
            {
                ResizedSizeText.Text = FormatFileSize(size, _previewFormat);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<long> ComputeEncodedSizeAsync(int width, int height, CancellationToken cancellationToken)
    {
        return await Task.Run(async () =>
        {
            await _bitmapGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_closed || _sourceBitmap is null)
                {
                    return 0L;
                }

                if (width == _sourceBitmap.Width && height == _sourceBitmap.Height)
                {
                    return ImageCodec.MeasureEncodedSize(_sourceBitmap, _previewFormat, _jpegQuality);
                }

                using var resized = ImageCodec.Resize(_sourceBitmap, width, height);
                return ImageCodec.MeasureEncodedSize(resized, _previewFormat, _jpegQuality);
            }
            finally
            {
                _bitmapGate.Release();
            }
        }, cancellationToken);
    }

    private static string FormatFileSize(long bytes, ImageFormat format)
    {
        var formatLabel = format == ImageFormat.Jpeg ? "JPEG" : "PNG";
        var sizeText = bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
            _ => $"{bytes / (1024.0 * 1024.0):0.##} MB",
        };
        return $"{sizeText} ({formatLabel})";
    }
}
