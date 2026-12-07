using System.Runtime.InteropServices;
using Clippings.App.Strings;
using Clippings.Core.Editing;
using Clippings.Platform.Capture;
using Clippings.Platform.Interop;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Clippings.App.Services;

public sealed class ScrollingCaptureService
{
    private const int MaxFrames = 25;
    private const int MaxOutputHeight = 16000;
    private const int ScrollDelta = -360;
    private const int SettleDelayMs = 280;

    private readonly CaptureCoordinator _coordinator;
    private readonly ScreenCaptureService _screenCapture;
    private readonly INotificationService _notifications;
    private readonly ILogger<ScrollingCaptureService> _logger;
    private bool _busy;

    public ScrollingCaptureService(
        CaptureCoordinator coordinator,
        ScreenCaptureService screenCapture,
        INotificationService notifications,
        ILogger<ScrollingCaptureService> logger)
    {
        _coordinator = coordinator;
        _screenCapture = screenCapture;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task CaptureScrollingAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            var selected = await _coordinator.SelectRegionAsync();
            if (selected is not { } region)
            {
                return;
            }

            var bounds = region.PhysicalBounds;
            if (bounds.Width < 32 || bounds.Height < 48)
            {
                return;
            }

            var monitors = _screenCapture.GetMonitors();
            var centerX = bounds.X + bounds.Width / 2;
            var centerY = bounds.Y + bounds.Height / 2;
            NativeMethods.SetCursorPos(centerX, centerY);

            var frames = new List<(SKBitmap Bitmap, int AppendStartRow)>();
            SKBitmap? previous = null;
            byte[]? previousBytes = null;
            var totalHeight = 0;

            try
            {
                for (var step = 0; step < MaxFrames; step++)
                {
                    if ((NativeMethods.GetAsyncKeyState(NativeMethods.VirtualKeyEscape) & 0x8000) != 0)
                    {
                        break;
                    }

                    var current = await Task.Run(() => _screenCapture.CaptureScreenRegion(bounds, monitors, includeCursor: false));
                    var currentBytes = ExtractBgraBytes(current);

                    if (previous is null || previousBytes is null)
                    {
                        frames.Add((current, 0));
                        totalHeight = current.Height;
                        previous = current;
                        previousBytes = currentBytes;
                    }
                    else
                    {
                        var match = VerticalStitcher.FindVerticalOverlap(
                            previousBytes,
                            previous.Height,
                            currentBytes,
                            current.Height,
                            current.Width);

                        if (match.IsIdenticalFrame)
                        {
                            current.Dispose();
                            break;
                        }

                        var appendStart = match.OverlapRows;
                        var appendRows = current.Height - appendStart;
                        if (appendRows <= 4 || totalHeight + appendRows > MaxOutputHeight)
                        {
                            current.Dispose();
                            break;
                        }

                        frames.Add((current, appendStart));
                        totalHeight += appendRows;
                        previous = current;
                        previousBytes = currentBytes;
                    }

                    NativeMethods.SetCursorPos(centerX, centerY);
                    NativeMethods.mouse_event(NativeMethods.MouseEventWheel, 0, 0, ScrollDelta, UIntPtr.Zero);
                    await Task.Delay(SettleDelayMs);
                }

                if (frames.Count == 0)
                {
                    return;
                }

                var stitched = await Task.Run(() => StitchFrames(frames, bounds.Width, totalHeight));
                await _coordinator.AddCapturedBitmapAsync(stitched, AppStrings.CaptureScrolling);
            }
            finally
            {
                foreach (var (bitmap, _) in frames)
                {
                    bitmap.Dispose();
                }
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "滾動長截圖失敗。");
            _notifications.Show(AppStrings.CaptureFailed + " " + exception.Message, isError: true);
        }
        finally
        {
            _busy = false;
        }
    }

    private static byte[] ExtractBgraBytes(SKBitmap bitmap)
    {
        var bytes = new byte[bitmap.ByteCount];
        Marshal.Copy(bitmap.GetPixels(), bytes, 0, bytes.Length);
        return bytes;
    }

    private static SKBitmap StitchFrames(
        IReadOnlyList<(SKBitmap Bitmap, int AppendStartRow)> frames,
        int width,
        int totalHeight)
    {
        var result = new SKBitmap(new SKImageInfo(width, totalHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.White);

        var destY = 0;
        foreach (var (bitmap, startRow) in frames)
        {
            var rows = bitmap.Height - startRow;
            if (rows <= 0)
            {
                continue;
            }

            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(
                image,
                SKRect.Create(0, startRow, width, rows),
                SKRect.Create(0, destY, width, rows),
                new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
            destY += rows;
        }

        canvas.Flush();
        return result;
    }
}
