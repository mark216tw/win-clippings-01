using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Clippings.App.Helpers;
using Clippings.App.Strings;
using Clippings.Core.Editing;
using Clippings.Core.Models;
using Clippings.Platform.Imaging;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using SkiaSharp.Views.Desktop;

namespace Clippings.App.Views;

public partial class EditorView
{
    private void OnViewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_initialized)
        {
            return;
        }

        if (_hasImage && !_initialZoomApplied && CanvasElement.ActualWidth > 1 && CanvasElement.ActualHeight > 1)
        {
            ApplyDefaultZoom();
        }

        UpdateZoomText();
        UpdateOverlayLayout();
    }

    private static float GetActualPixelZoom(DpiScale dpi)
        => (float)(1.0 / Math.Max(0.25, dpi.DpiScaleX));

    private SKPoint CenterOffsetAligned(double zoom, DpiScale dpi)
    {
        var x = Math.Round((CanvasElement.ActualWidth - Bitmap.Width * zoom) * dpi.DpiScaleX / 2.0) / dpi.DpiScaleX;
        var y = Math.Round((CanvasElement.ActualHeight - Bitmap.Height * zoom) * dpi.DpiScaleY / 2.0) / dpi.DpiScaleY;
        return new SKPoint((float)x, (float)y);
    }

    private float SnapZoomNearActualPixels(float candidateZoom)
    {
        var actualZoom = GetActualPixelZoom(VisualTreeHelper.GetDpi(CanvasElement));
        return Math.Abs(candidateZoom - actualZoom) / actualZoom <= WheelActualPixelSnapRatio
            ? actualZoom
            : candidateZoom;
    }

    private static SKSamplingOptions SelectBitmapSampling(double pixelZoom)
    {
        if (Math.Abs(pixelZoom - 1.0) < ActualPixelSnapEpsilon || pixelZoom >= 2.0)
        {
            return new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        }

        if (pixelZoom >= 0.5)
        {
            return new SKSamplingOptions(SKCubicResampler.CatmullRom);
        }

        return new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
    }

    private void ApplyDefaultZoom()
    {
        if (!_hasImage || Bitmap.Width <= 0 || Bitmap.Height <= 0)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(CanvasElement);
        var actualPixelZoom = GetActualPixelZoom(dpi);
        var availableWidth = Math.Max(64, CanvasElement.ActualWidth - 48);
        var availableHeight = Math.Max(64, CanvasElement.ActualHeight - 48);
        var fitZoom = Math.Min(availableWidth / Bitmap.Width, availableHeight / Bitmap.Height);
        _zoom = (float)Math.Min(actualPixelZoom, fitZoom);
        if (_zoom <= 0 || float.IsNaN(_zoom) || float.IsInfinity(_zoom))
        {
            _zoom = actualPixelZoom;
        }

        _offset = CenterOffsetAligned(_zoom, dpi);
        _initialZoomApplied = true;
        UpdateZoomText();
        UpdateOverlayLayout();
        CanvasElement.InvalidateVisual();
    }

    private void FitCanvas(bool force = false)
    {
        if (!_hasImage || Bitmap.Width <= 0 || Bitmap.Height <= 0)
        {
            return;
        }

        if (!force && _initialZoomApplied)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(CanvasElement);
        var actualPixelZoom = GetActualPixelZoom(dpi);
        var availableWidth = Math.Max(64, CanvasElement.ActualWidth - 48);
        var availableHeight = Math.Max(64, CanvasElement.ActualHeight - 48);
        _zoom = (float)Math.Min(actualPixelZoom, Math.Min(availableWidth / Bitmap.Width, availableHeight / Bitmap.Height));
        if (_zoom <= 0 || float.IsNaN(_zoom) || float.IsInfinity(_zoom))
        {
            _zoom = actualPixelZoom;
        }

        _offset = CenterOffsetAligned(_zoom, dpi);
        _initialZoomApplied = true;
        UpdateZoomText();
        UpdateOverlayLayout();
        CanvasElement.InvalidateVisual();
    }

    private void ZoomFromKeyboard(float factor)
    {
        if (!_hasImage || CanvasElement.ActualWidth <= 1 || CanvasElement.ActualHeight <= 1)
        {
            return;
        }

        var center = new Point(CanvasElement.ActualWidth / 2, CanvasElement.ActualHeight / 2);
        var imagePoint = ClampToImage(ToImage(center));
        var newZoom = SnapZoomNearActualPixels(Math.Clamp(_zoom * factor, 0.05f, 8f));
        if (Math.Abs(newZoom - _zoom) < 0.0001f)
        {
            return;
        }

        _zoom = newZoom;
        _offset = new SKPoint(
            (float)(center.X - imagePoint.X * _zoom),
            (float)(center.Y - imagePoint.Y * _zoom));
        UpdateZoomText();
        UpdateOverlayLayout();
        CanvasElement.InvalidateVisual();
    }

    private void UpdateZoomText() => ViewInfoChanged?.Invoke(this, EventArgs.Empty);

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (!_initialized)
        {
            return;
        }

        UpdateZoomText();
        CanvasElement.InvalidateVisual();
    }

    public void ZoomToActualPixels()
    {
        if (!_hasImage)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(CanvasElement);
        _zoom = GetActualPixelZoom(dpi);
        _offset = CenterOffsetAligned(_zoom, dpi);
        _initialZoomApplied = true;
        UpdateZoomText();
        UpdateOverlayLayout();
        CanvasElement.InvalidateVisual();
    }

    private void UpdateStatus() => ViewInfoChanged?.Invoke(this, EventArgs.Empty);

    private void OnPaintSurface(object sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        if (!_hasImage)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(CanvasElement);
        var scaleX = (float)dpi.DpiScaleX;
        var scaleY = (float)dpi.DpiScaleY;
        var pixelZoom = _zoom * dpi.DpiScaleX;
        var isActualPixels = Math.Abs(pixelZoom - 1.0) < ActualPixelSnapEpsilon;
        var sampling = SelectBitmapSampling(pixelZoom);

        canvas.Save();
        if (isActualPixels)
        {
            // Snap to integer display pixels and draw at exact 1:1 to avoid float drift and sub-pixel blur.
            canvas.Translate(MathF.Round(_offset.X * scaleX), MathF.Round(_offset.Y * scaleY));
        }
        else
        {
            // Keep input and WPF overlays in DIP; only the Skia rendering surface uses display pixels.
            canvas.Scale(scaleX, scaleY);
            canvas.Translate(_offset.X, _offset.Y);
            canvas.Scale(_zoom);
        }

        canvas.DrawBitmap(Bitmap, 0, 0, sampling);

        canvas.Save();
        canvas.ClipRect(SKRect.Create(0, 0, Bitmap.Width, Bitmap.Height));
        for (var i = 0; i < _annotations.Count; i++)
        {
            if (i == _editingTextIndex)
            {
                continue;
            }

            AnnotationRenderer.Draw(canvas, _annotations[i], EditorTypeface, ResolveBlur);
        }

        if (_draft is not null)
        {
            AnnotationRenderer.Draw(canvas, _draft, EditorTypeface, ResolveBlur);
        }
        canvas.Restore();

        using var borderPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(0.5f, 1f / _zoom),
            Color = new SKColor(0x80, 0x80, 0x80, 0x80),
            IsAntialias = true,
        };
        canvas.DrawRect(SKRect.Create(0, 0, Bitmap.Width, Bitmap.Height), borderPaint);
        canvas.Restore();

        if (TryGetActiveAnnotation(out var activeAnnotation) && _editingTextIndex < 0)
        {
            canvas.Save();
            canvas.Scale(scaleX, scaleY);
            DrawActiveAnnotationOverlay(canvas, activeAnnotation, isActualPixels, scaleX, scaleY);
            canvas.Restore();
        }
    }

    private SKBitmap? ResolveBlur(Annotation annotation, SKRect rect)
    {
        var bounds = SKRect.Create(0, 0, Bitmap.Width, Bitmap.Height);
        if (!rect.IntersectsWith(bounds))
        {
            return null;
        }

        rect.Intersect(bounds);
        if (rect.Width < 1 || rect.Height < 1)
        {
            return null;
        }

        if (!_blurCache.TryGetValue(annotation, out var blurred))
        {
            var outWidth = Math.Max(1, (int)Math.Ceiling(rect.Width));
            var outHeight = Math.Max(1, (int)Math.Ceiling(rect.Height));
            blurred = new SKBitmap(new SKImageInfo(outWidth, outHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var blurCanvas = new SKCanvas(blurred);
            var sigma = Math.Clamp(annotation.StrokeWidth * 2.2f, 4f, 30f);
            using var blurPaint = new SKPaint
            {
                ImageFilter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp),
            };
            using var image = SKImage.FromBitmap(Bitmap);
            blurCanvas.DrawImage(
                image,
                rect,
                SKRect.Create(0, 0, outWidth, outHeight),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
                blurPaint);
            blurCanvas.Flush();

            _blurCache[annotation] = blurred;
        }

        return blurred;
    }

    private SKPoint ToImage(Point point)
        => new(
            (float)((point.X - _offset.X) / _zoom),
            (float)((point.Y - _offset.Y) / _zoom));

    private bool IsInsideImage(SKPoint point)
        => point.X >= 0 && point.X < Bitmap.Width && point.Y >= 0 && point.Y < Bitmap.Height;

    private SKPoint ClampToImage(SKPoint point)
        => new(
            Math.Clamp(point.X, 0, Bitmap.Width),
            Math.Clamp(point.Y, 0, Bitmap.Height));

    private Rect GetImageCanvasRect()
        => new(_offset.X, _offset.Y, Bitmap.Width * _zoom, Bitmap.Height * _zoom);

    private Rect GetCropCanvasRect()
        => new(
            _offset.X + _cropSelection.X * _zoom,
            _offset.Y + _cropSelection.Y * _zoom,
            _cropSelection.Width * _zoom,
            _cropSelection.Height * _zoom);
}
