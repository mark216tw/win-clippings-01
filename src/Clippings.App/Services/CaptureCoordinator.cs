using System.Media;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Clippings.App.Helpers;
using Clippings.App.Models;
using Clippings.App.Strings;
using Clippings.App.Views;
using Clippings.Core.Editing;
using Clippings.Core.Helpers;
using Clippings.Core.Models;
using Clippings.Platform.Capture;
using Clippings.Platform.Display;
using Clippings.Platform.Imaging;
using Clippings.Platform.Interop;
using Clippings.Platform.Ocr;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using SkiaSharp;

namespace Clippings.App.Services;

public sealed record OverlayResult(SKBitmap Image, PixelRect Bounds, OverlayAction Action);

public sealed record CaptureAddedEventArgs(WorkspaceTab Tab, bool ShowWindow);

public enum CaptureInvocationSource
{
    UserInterface,
    GlobalHotkey,
    CommandLine,
    QuickCapture,
}

public sealed class CaptureCoordinator
{
    private readonly ScreenCaptureService _capture;
    private readonly WindowsGraphicsCaptureService _windowsGraphicsCapture;
    private readonly MonitorService _monitors;
    private readonly ForegroundWindowTracker _foregroundWindows;
    private readonly WindowEnumerationService _windowEnumeration;
    private readonly CaptureWorkspaceService _workspace;
    private readonly PinnedImageService _pinnedImages;
    private readonly WindowsOcrService _ocrService;
    private readonly AppState _state;
    private readonly INotificationService _notifications;
    private readonly ILogger<CaptureCoordinator> _logger;
    private bool _busy;

    public CaptureCoordinator(
        ScreenCaptureService capture,
        WindowsGraphicsCaptureService windowsGraphicsCapture,
        MonitorService monitors,
        ForegroundWindowTracker foregroundWindows,
        WindowEnumerationService windowEnumeration,
        CaptureWorkspaceService workspace,
        PinnedImageService pinnedImages,
        WindowsOcrService ocrService,
        AppState state,
        INotificationService notifications,
        ILogger<CaptureCoordinator> logger)
    {
        _capture = capture;
        _windowsGraphicsCapture = windowsGraphicsCapture;
        _monitors = monitors;
        _foregroundWindows = foregroundWindows;
        _windowEnumeration = windowEnumeration;
        _workspace = workspace;
        _pinnedImages = pinnedImages;
        _ocrService = ocrService;
        _state = state;
        _notifications = notifications;
        _logger = logger;
    }

    public Window? MainWindow { get; set; }

    public ScreenAnnotationService? AnnotationService { get; set; }

    public event EventHandler<CaptureAddedEventArgs>? CaptureAdded;

    public async Task CaptureAsync(
        CaptureMode mode,
        CaptureInvocationSource source = CaptureInvocationSource.UserInterface,
        string? explicitOutputPath = null)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        var includeCursor = _state.Settings.CaptureCursor;
        var mainWindow = MainWindow;
        var annotations = AnnotationService;
        var restoreMainWindow = mainWindow?.IsVisible == true;
        var needsScreenSettleDelay = restoreMainWindow || annotations?.IsActive == true;
        WindowCaptureTarget? windowTarget = null;
        SKBitmap? screen = null;
        try
        {
            if (mode == CaptureMode.Window)
            {
                if (!_foregroundWindows.TryGetTarget(out var target))
                {
                    throw new InvalidOperationException("找不到可擷取的目前視窗，請先切換到目標視窗後再試一次。");
                }

                windowTarget = target;
            }

            if (restoreMainWindow)
            {
                mainWindow!.Hide();
            }

            annotations?.PrepareForCapture();
            if (needsScreenSettleDelay)
            {
                await Task.Delay(180);
            }

            if (mode == CaptureMode.Delayed)
            {
                await ShowCountdownAsync(Math.Max(1, _state.Settings.DelaySeconds));
                mode = CaptureMode.Region;
            }

            var monitors = _monitors.GetMonitors();
            if (monitors.Count == 0)
            {
                throw new InvalidOperationException("找不到可擷取的螢幕。");
            }

            if (mode == CaptureMode.Window)
            {
                if (windowTarget is not { } target || !NativeMethods.IsWindow(target.Handle))
                {
                    throw new InvalidOperationException("目前視窗已關閉、最小化或無法擷取。");
                }

                var image = await CaptureWindowAsync(target, monitors, includeCursor);
                await HandleCaptureAsync(image, OverlayAction.Copy, CaptureMode.Window, source, explicitOutputPath);
                restoreMainWindow = false;
                return;
            }

            var visibleWindowBounds = _windowEnumeration.GetVisibleWindowBounds();
            var captured = await Task.Run(() => _capture.CaptureVirtualScreen(monitors, includeCursor));
            screen = captured.Bitmap;
            var virtualBounds = captured.Bounds;

            if (mode == CaptureMode.Region)
            {
                var overlayScreen = screen!;
                screen = null;
                annotations?.SuspendOverlays();
                OverlayResult? result;
                try
                {
                    result = await RunOverlayAsync(overlayScreen, virtualBounds, monitors, visibleWindowBounds);
                }
                finally
                {
                    annotations?.ResumeOverlays();
                }

                if (result is null)
                {
                    if (source == CaptureInvocationSource.GlobalHotkey)
                    {
                        restoreMainWindow = false;
                    }

                    return;
                }

                if (result.Action == OverlayAction.Pin)
                {
                    _pinnedImages.Pin(result.Image, result.Bounds);
                    restoreMainWindow = false;
                }
                else if (result.Action == OverlayAction.Ocr)
                {
                    await RunOcrDialogAsync(result.Image);
                    restoreMainWindow = false;
                }
                else
                {
                    await HandleCaptureAsync(result.Image, result.Action, CaptureMode.Region, source, explicitOutputPath);
                    restoreMainWindow = false;
                }
            }
            else
            {
                SKBitmap image;
                if (mode == CaptureMode.FullScreen)
                {
                    image = screen!;
                    screen = null;
                }
                else
                {
                    var region = GetCurrentMonitorBounds(virtualBounds, monitors);
                    image = await Task.Run(() => ImageCodec.Crop(screen!, region));
                    screen.Dispose();
                    screen = null;
                }

                await HandleCaptureAsync(image, OverlayAction.Copy, mode, source, explicitOutputPath);
                restoreMainWindow = false;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception, "擷取流程失敗。");
            MessageBox.Show(AppStrings.CaptureFailed + " " + exception.Message, AppStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            screen?.Dispose();
            _busy = false;
            annotations?.RestoreAfterCapture();
            if (restoreMainWindow && mainWindow is not null)
            {
                mainWindow.Show();
                mainWindow.Activate();
            }
            else if (mainWindow?.IsVisible != true)
            {
                MemoryTrimmer.ScheduleTrim(
                    delayMilliseconds: 500,
                    shouldTrim: () => !_busy && App.Current?.IsMainWindowVisible != true);
            }
        }
    }

    private async Task RunOcrDialogAsync(SKBitmap image)
    {
        try
        {
            var result = await _ocrService.RecognizeAsync(image);
            var dialog = new OcrResultDialog(_ocrService, image, result);
            dialog.Show();
        }
        catch (Exception exception)
        {
            image.Dispose();
            _logger.LogWarning(exception, "離線 OCR 辨識失敗。");
            _notifications.Show(AppStrings.OcrFailedPrefix + exception.Message, isError: true);
        }
    }

    public async Task<(MonitorInfo Monitor, PixelRect LocalRegion, PixelRect PhysicalBounds)?> SelectRegionAsync()
    {
        if (_busy)
        {
            return null;
        }

        _busy = true;
        var mainWindow = MainWindow;
        var restoreMainWindow = mainWindow?.IsVisible == true;
        SKBitmap? screen = null;
        try
        {
            if (restoreMainWindow)
            {
                mainWindow!.Hide();
                await Task.Delay(180);
            }

            var monitors = _monitors.GetMonitors();
            if (monitors.Count == 0)
            {
                return null;
            }

            var visibleWindowBounds = _windowEnumeration.GetVisibleWindowBounds();
            var captured = await Task.Run(() => _capture.CaptureVirtualScreen(monitors, includeCursor: false));
            screen = captured.Bitmap;
            var overlayScreen = screen;
            screen = null;

            var result = await RunOverlayAsync(overlayScreen, captured.Bounds, monitors, visibleWindowBounds);
            if (result is null)
            {
                return null;
            }

            using (result.Image)
            {
                var monitor = _monitors.GetMonitorForRect(result.Bounds) ?? monitors[0];
                var local = result.Bounds
                    .Offset(-monitor.Bounds.X, -monitor.Bounds.Y)
                    .ClampTo(monitor.Bounds.Width, monitor.Bounds.Height);
                if (local.IsEmpty || local.Width < 16 || local.Height < 16)
                {
                    return null;
                }

                restoreMainWindow = false;
                return (monitor, local, result.Bounds);
            }
        }
        finally
        {
            screen?.Dispose();
            _busy = false;
            if (restoreMainWindow && mainWindow is not null)
            {
                mainWindow.Show();
                mainWindow.Activate();
            }
        }
    }

    public async Task AddCapturedBitmapAsync(SKBitmap image, string? title = null)
    {
        try
        {
            var settings = _state.Settings;
            if (settings.AutoCopy)
            {
                await CopyToClipboardAsync(image);
            }

            var png = await Task.Run(() => ImageCodec.Encode(image, ImageFormat.Png));
            var result = await _workspace.AddTabAsync(png, image.Width, image.Height, title);
            if (result.Tab is { } tab)
            {
                AnnotationService?.Stop();
                CaptureAdded?.Invoke(this, new CaptureAddedEventArgs(tab, ShowWindow: true));
            }
        }
        finally
        {
            image.Dispose();
        }
    }

    public Task CaptureRegionAsync(
        CaptureInvocationSource source = CaptureInvocationSource.UserInterface,
        string? explicitOutputPath = null)
        => CaptureAsync(CaptureMode.Region, source, explicitOutputPath);

    public Task CaptureFullScreenAsync(
        CaptureInvocationSource source = CaptureInvocationSource.UserInterface,
        string? explicitOutputPath = null)
        => CaptureAsync(CaptureMode.FullScreen, source, explicitOutputPath);

    public Task CaptureMonitorAsync(
        CaptureInvocationSource source = CaptureInvocationSource.UserInterface,
        string? explicitOutputPath = null)
        => CaptureAsync(CaptureMode.Monitor, source, explicitOutputPath);

    public Task CaptureDelayedAsync(
        CaptureInvocationSource source = CaptureInvocationSource.UserInterface)
        => CaptureAsync(CaptureMode.Delayed, source);

    public Task CaptureWindowAsync(
        CaptureInvocationSource source = CaptureInvocationSource.UserInterface,
        string? explicitOutputPath = null)
        => CaptureAsync(CaptureMode.Window, source, explicitOutputPath);

    private async Task<SKBitmap> CaptureWindowAsync(
        WindowCaptureTarget target,
        IReadOnlyList<MonitorInfo> monitors,
        bool includeCursor)
    {
        var supportsCursorCapture = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);
        if (_windowsGraphicsCapture.IsSupported && supportsCursorCapture)
        {
            try
            {
                var image = await _windowsGraphicsCapture.CaptureWindowAsync(target.Handle, includeCursor);
                _logger.LogInformation(
                    "使用 Windows.Graphics.Capture 完成視窗擷取：{Width}x{Height}",
                    image.Width,
                    image.Height);
                return image;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception, "進階視窗擷取失敗，改用桌面可見畫面擷取。");
            }
        }

        if (!WindowHelper.TryGetVisibleWindowBounds(target, out var windowBounds))
        {
            throw new InvalidOperationException("目前視窗已關閉、最小化或無法擷取。");
        }

        return await Task.Run(() => _capture.CaptureScreenRegion(windowBounds, monitors, includeCursor));
    }

    private PixelRect GetCurrentMonitorBounds(PixelRect virtualBounds, IReadOnlyList<MonitorInfo> monitors)
    {
        var (cursorX, cursorY) = WindowHelper.GetCursorPosition();
        var monitor = monitors.FirstOrDefault(item =>
            cursorX >= item.Bounds.X && cursorX < item.Bounds.Right &&
            cursorY >= item.Bounds.Y && cursorY < item.Bounds.Bottom);
        if (monitor is null)
        {
            return virtualBounds;
        }

        return monitor.Bounds.Offset(-virtualBounds.X, -virtualBounds.Y);
    }

    private async Task<OverlayResult?> RunOverlayAsync(
        SKBitmap screen,
        PixelRect virtualBounds,
        IReadOnlyList<MonitorInfo> monitors,
        IReadOnlyList<PixelRect>? visibleWindowBounds = null)
    {
        var completion = new TaskCompletionSource<OverlayResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlays = new List<CaptureOverlayWindow>();
        var crops = new List<SKBitmap>();
        var bitmapSources = new List<BitmapSource>();
        var screenDisposed = false;
        var finished = false;

        void Finish(OverlayResult? result)
        {
            if (finished)
            {
                return;
            }

            finished = true;
            completion.TrySetResult(result);
        }

        void CloseAll()
        {
            foreach (var overlay in overlays)
            {
                if (overlay.IsVisible)
                {
                    overlay.Close();
                }
            }
        }

        try
        {
            var useUnifiedVirtualOverlay = monitors.Count > 1;
            var overlayTargets = useUnifiedVirtualOverlay
                ? new[]
                {
                    new MonitorInfo(
                        0,
                        monitors[0].Handle,
                        "VIRTUAL_DESKTOP",
                        virtualBounds,
                        virtualBounds,
                        monitors.FirstOrDefault(m => m.IsPrimary)?.Dpi ?? monitors[0].Dpi,
                        IsPrimary: true),
                }
                : monitors.ToArray();

            await Task.Run(() =>
            {
                if (useUnifiedVirtualOverlay)
                {
                    crops.Add(screen);
                    screenDisposed = true;
                }
                else
                {
                    foreach (var monitor in overlayTargets)
                    {
                        var cropRect = monitor.Bounds.Offset(-virtualBounds.X, -virtualBounds.Y);
                        crops.Add(ImageCodec.Crop(screen, cropRect));
                    }

                    screen.Dispose();
                    screenDisposed = true;
                }

                foreach (var crop in crops)
                {
                    bitmapSources.Add(BitmapSourceHelper.FromSKBitmap(crop));
                }
            });

            for (var i = 0; i < overlayTargets.Length; i++)
            {
                var overlay = new CaptureOverlayWindow(
                    overlayTargets[i],
                    crops[i],
                    bitmapSources[i],
                    _state.Settings.ShowMagnifier,
                    visibleWindowBounds);
                overlay.Completed += (_, args) =>
                {
                    Finish(new OverlayResult(args.Image, args.Bounds, args.Action));
                    CloseAll();
                };
                overlay.Cancelled += (_, _) =>
                {
                    Finish(null);
                    CloseAll();
                };
                overlays.Add(overlay);
            }

            foreach (var overlay in overlays)
            {
                overlay.Show();
            }

            var (cursorX, cursorY) = WindowHelper.GetCursorPosition();
            var active = overlays.FirstOrDefault(overlay =>
                cursorX >= overlay.Monitor.Bounds.X && cursorX < overlay.Monitor.Bounds.Right &&
                cursorY >= overlay.Monitor.Bounds.Y && cursorY < overlay.Monitor.Bounds.Bottom) ?? overlays[0];
            active.Activate();
            active.Focus();

            var result = await completion.Task;
            CloseAll();
            await Task.Yield();
            return result;
        }
        finally
        {
            if (!screenDisposed)
            {
                screen.Dispose();
            }

            foreach (var crop in crops)
            {
                crop.Dispose();
            }

            crops.Clear();
            bitmapSources.Clear();
            overlays.Clear();
        }
    }

    private async Task HandleCaptureAsync(
        SKBitmap image,
        OverlayAction action,
        CaptureMode mode,
        CaptureInvocationSource source,
        string? explicitOutputPath = null)
    {
        try
        {
            _logger.LogInformation("擷取完成：{Action} {Width}x{Height}", action, image.Width, image.Height);
            var settings = _state.Settings;
            if (source == CaptureInvocationSource.GlobalHotkey && settings.PlayCaptureSound)
            {
                TryPlayCaptureSound();
            }

            if (action == OverlayAction.Copy || settings.AutoCopy)
            {
                if (!await CopyToClipboardAsync(image))
                {
                    _notifications.Show(AppStrings.ClipboardCopyFailed, isError: true);
                }
            }

            if (mode == CaptureMode.Region && action == OverlayAction.Copy)
            {
                return;
            }

            var createdAt = DateTimeOffset.Now;
            var png = await Task.Run(() => ImageCodec.Encode(image, ImageFormat.Png));

            string? savedPath = null;
            if (!string.IsNullOrWhiteSpace(explicitOutputPath))
            {
                var fullPath = Path.GetFullPath(explicitOutputPath);
                var directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var isJpeg = Path.GetExtension(fullPath).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetExtension(fullPath).Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
                var outputBytes = isJpeg
                    ? await Task.Run(() => ImageCodec.Encode(image, ImageFormat.Jpeg, settings.JpegQuality))
                    : png;
                await File.WriteAllBytesAsync(fullPath, outputBytes);
                savedPath = fullPath;
            }
            else if (action == OverlayAction.Save)
            {
                savedPath = await SaveAsAsync(image);
            }
            else if (settings.SaveAutomatically && action != OverlayAction.Edit)
            {
                savedPath = await SaveToDirectoryAsync(image, png, createdAt);
            }

            var savedTitle = !string.IsNullOrWhiteSpace(savedPath)
                ? Path.GetFileName(savedPath)
                : null;
            var result = await _workspace.AddTabAsync(png, image.Width, image.Height, savedTitle);
            if (result.Tab is { } tab)
            {
                if (!string.IsNullOrWhiteSpace(savedPath))
                {
                    tab.SavedFilePath = savedPath;
                    tab.IsSaved = true;
                }

                var showWindow = source != CaptureInvocationSource.CommandLine;
                if (showWindow)
                {
                    AnnotationService?.Stop();
                }

                CaptureAdded?.Invoke(this, new CaptureAddedEventArgs(tab, showWindow));
            }
            else if (result.LimitReached)
            {
                _notifications.Show(AppStrings.WorkspaceTabLimitReached, isError: true);
            }
            else
            {
                _notifications.Show(AppStrings.FormatWorkspaceTempSaveFailed("請確認資料夾權限或磁碟空間。"), isError: true);
            }
        }
        finally
        {
            image.Dispose();
        }
    }

    private static async Task<bool> CopyToClipboardAsync(SKBitmap image)
    {
        var source = await Task.Run(() => BitmapSourceHelper.FromSKBitmap(image));
        return ClipboardHelper.TrySetImage(source);
    }

    private async Task<string?> SaveToDirectoryAsync(SKBitmap image, byte[] historyPng, DateTimeOffset createdAt)
    {
        try
        {
            var settings = _state.Settings;
            var directory = string.IsNullOrWhiteSpace(settings.SaveDirectory)
                ? PathUtil.DefaultSaveRoot
                : settings.SaveDirectory;
            var format = settings.DefaultFormat;
            var extension = format == ImageFormat.Jpeg ? "jpg" : "png";
            var bytes = format == ImageFormat.Jpeg
                ? await Task.Run(() => ImageCodec.Encode(image, format, settings.JpegQuality))
                : historyPng;
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, PathUtil.BuildImageFileName(createdAt, HashUtil.Sha256Hex(bytes), extension));
            await File.WriteAllBytesAsync(path, bytes);
            return path;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "自動儲存圖檔失敗。");
            _notifications.Show(AppStrings.AutoSaveFailed, isError: true);
            return null;
        }
    }

    private async Task<string?> SaveAsAsync(SKBitmap image)
    {
        var settings = _state.Settings;
        var defaultJpeg = settings.DefaultFormat == ImageFormat.Jpeg;
        var extension = defaultJpeg ? ".jpg" : ".png";
        var dialog = new SaveFileDialog
        {
            Filter = "PNG 影像 (*.png)|*.png|JPEG 影像 (*.jpg;*.jpeg)|*.jpg;*.jpeg",
            FilterIndex = defaultJpeg ? 2 : 1,
            FileName = $"Clippings_{DateTime.Now:yyyyMMdd_HHmmss}{extension}",
            DefaultExt = extension,
            AddExtension = true,
            InitialDirectory = string.IsNullOrWhiteSpace(_state.Settings.SaveDirectory)
                ? PathUtil.DefaultSaveRoot
                : _state.Settings.SaveDirectory,
        };

        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        try
        {
            var format = Path.GetExtension(dialog.FileName).ToLowerInvariant() is ".jpg" or ".jpeg"
                ? ImageFormat.Jpeg
                : ImageFormat.Png;
            var bytes = await Task.Run(() => ImageCodec.Encode(image, format, settings.JpegQuality));
            await File.WriteAllBytesAsync(dialog.FileName, bytes);
            return dialog.FileName;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "另存圖檔失敗。");
            MessageBox.Show("儲存失敗：" + exception.Message, AppStrings.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    private void TryPlayCaptureSound()
    {
        try
        {
            SystemSounds.Asterisk.Play();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "播放擷取完成音效失敗。");
        }
    }


    private static async Task ShowCountdownAsync(int seconds)
    {
        var text = new System.Windows.Controls.TextBlock
        {
            Text = seconds.ToString(),
            FontSize = 72,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var caption = new System.Windows.Controls.TextBlock
        {
            Text = "秒後擷取",
            FontSize = 13,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 22),
            VerticalAlignment = VerticalAlignment.Bottom,
        };

        var border = new System.Windows.Controls.Border
        {
            CornerRadius = new CornerRadius(24),
            Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x1E, 0x24, 0x30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Child = new System.Windows.Controls.Grid
            {
                Children = { text, caption },
            },
        };

        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            Focusable = false,
            IsHitTestVisible = false,
            Width = 220,
            Height = 220,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = border,
        };

        window.Show();
        try
        {
            for (var remaining = seconds; remaining > 0; remaining--)
            {
                text.Text = remaining.ToString();
                await Task.Delay(1000);
            }
        }
        finally
        {
            window.Close();
        }
    }
}






