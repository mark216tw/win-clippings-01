using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Clippings.App.Helpers;
using Clippings.App.Strings;
using Clippings.Core.Editing;
using Clippings.Core.Models;
using Clippings.Platform.Imaging;
using Microsoft.Win32;
using SkiaSharp;

namespace Clippings.App.Views;

public partial class PinnedImageWindow : Window
{
    private const double OuterMargin = 10;
    private const double MinScale = 0.2;
    private const double MaxScale = 5.0;
    private const double MinOpacity = 0.2;

    private readonly SKBitmap _bitmap;
    private readonly Action _closeAllRequested;
    private readonly DispatcherTimer _badgeTimer;
    private double _scale = 1.0;
    private double _baseDipWidth;
    private double _baseDipHeight;
    private MenuItem? _topmostMenuItem;

    public PinnedImageWindow(
        SKBitmap bitmap,
        PixelRect? physicalAnchor,
        Action closeAllRequested)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        ArgumentNullException.ThrowIfNull(closeAllRequested);

        InitializeComponent();

        _bitmap = bitmap;
        _closeAllRequested = closeAllRequested;
        PinnedImage.Source = BitmapSourceHelper.FromSKBitmap(_bitmap);

        _badgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _badgeTimer.Tick += (_, _) =>
        {
            _badgeTimer.Stop();
            BadgeBorder.Visibility = Visibility.Collapsed;
        };

        var dpiScale = VisualTreeHelper.GetDpi(this);
        var scaleX = dpiScale.DpiScaleX > 0 ? dpiScale.DpiScaleX : 1.0;
        var scaleY = dpiScale.DpiScaleY > 0 ? dpiScale.DpiScaleY : 1.0;

        _baseDipWidth = Math.Max(32, _bitmap.Width / scaleX);
        _baseDipHeight = Math.Max(32, _bitmap.Height / scaleY);

        Width = _baseDipWidth + OuterMargin * 2;
        Height = _baseDipHeight + OuterMargin * 2;

        if (physicalAnchor is { IsEmpty: false } anchor)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = anchor.X / scaleX - OuterMargin;
            Top = anchor.Y / scaleY - OuterMargin;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        BuildContextMenu();
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenu();

        var copyItem = new MenuItem { Header = AppStrings.ActionCopy + " (Ctrl+C)" };
        copyItem.Click += (_, _) => CopyImage();
        menu.Items.Add(copyItem);

        var saveItem = new MenuItem { Header = AppStrings.ActionSaveAs + " (Ctrl+S)" };
        saveItem.Click += (_, _) => SaveImage();
        menu.Items.Add(saveItem);

        var resetItem = new MenuItem { Header = AppStrings.PinResetSize };
        resetItem.Click += (_, _) => ResetSizeAndOpacity();
        menu.Items.Add(resetItem);

        _topmostMenuItem = new MenuItem
        {
            Header = AppStrings.PinKeepOnTop,
            IsCheckable = true,
            IsChecked = Topmost,
        };
        _topmostMenuItem.Click += (_, _) =>
        {
            Topmost = _topmostMenuItem.IsChecked;
            ShowBadge(Topmost ? AppStrings.PinTopmostOn : AppStrings.PinTopmostOff);
        };
        menu.Items.Add(_topmostMenuItem);

        menu.Items.Add(new Separator());

        var closeItem = new MenuItem { Header = AppStrings.PinClose + " (Esc)" };
        closeItem.Click += (_, _) => Close();
        menu.Items.Add(closeItem);

        var closeAllItem = new MenuItem { Header = AppStrings.PinCloseAll };
        closeAllItem.Click += (_, _) => _closeAllRequested();
        menu.Items.Add(closeAllItem);

        ContextMenu = menu;
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            Close();
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // 滑鼠按鍵已放開時忽略
        }
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            var deltaOpacity = e.Delta > 0 ? 0.1 : -0.1;
            Opacity = Math.Clamp(Math.Round(Opacity + deltaOpacity, 2), MinOpacity, 1.0);
            ShowBadge(string.Format(CultureInfo.CurrentCulture, "{0:0}%", Opacity * 100));
            e.Handled = true;
            return;
        }

        var factor = e.Delta > 0 ? 1.1 : 1 / 1.1;
        var nextScale = Math.Clamp(_scale * factor, MinScale, MaxScale);
        ApplyScale(nextScale);
        ShowBadge(string.Format(CultureInfo.CurrentCulture, "{0:0}%", _scale * 100));
        e.Handled = true;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.C)
            {
                CopyImage();
                e.Handled = true;
            }
            else if (e.Key == Key.S)
            {
                SaveImage();
                e.Handled = true;
            }
            else if (e.Key is Key.D0 or Key.NumPad0)
            {
                ResetSizeAndOpacity();
                e.Handled = true;
            }
        }
    }

    private void ApplyScale(double nextScale)
    {
        var centerX = Left + Width / 2;
        var centerY = Top + Height / 2;
        _scale = nextScale;

        var newWidth = Math.Max(48, _baseDipWidth * _scale) + OuterMargin * 2;
        var newHeight = Math.Max(48, _baseDipHeight * _scale) + OuterMargin * 2;
        Width = newWidth;
        Height = newHeight;
        Left = centerX - newWidth / 2;
        Top = centerY - newHeight / 2;
    }

    private void ResetSizeAndOpacity()
    {
        Opacity = 1.0;
        ApplyScale(1.0);
        ShowBadge("100%");
    }

    private void CopyImage()
    {
        if (PinnedImage.Source is System.Windows.Media.Imaging.BitmapSource source)
        {
            ClipboardHelper.TrySetImage(source);
            ShowBadge(AppStrings.ActionCopy);
        }
    }

    private void SaveImage()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "PNG 影像 (*.png)|*.png|JPEG 影像 (*.jpg;*.jpeg)|*.jpg;*.jpeg",
            FileName = $"Clippings_Pin_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            DefaultExt = ".png",
            AddExtension = true,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var format = dialog.FilterIndex == 2 ? ImageFormat.Jpeg : ImageFormat.Png;
        var bytes = ImageCodec.Encode(_bitmap, format);
        File.WriteAllBytes(dialog.FileName, bytes);
        ShowBadge(AppStrings.Saved);
    }

    private void ShowBadge(string text)
    {
        BadgeText.Text = text;
        BadgeBorder.Visibility = Visibility.Visible;
        _badgeTimer.Stop();
        _badgeTimer.Start();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _badgeTimer.Stop();
        PinnedImage.Source = null;
        _bitmap.Dispose();
    }
}
