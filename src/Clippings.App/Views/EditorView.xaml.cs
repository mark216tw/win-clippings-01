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

public partial class EditorView : UserControl
{
    private const double CropHandleSize = 9;
    private const double CropResizeHitThickness = 8;
    private const double AnnotationHandleHitRadius = 9;
    private const float AnnotationHandleVisualSize = 9f;
    private const float AnnotationLineHitThickness = 8f;
    private const int MinimumCropSize = 8;
    private const float DefaultZoom = 1f;
    private const double ActualPixelSnapEpsilon = 0.001;
    private const double WheelActualPixelSnapRatio = 0.02;
    private static readonly SKTypeface EditorTypeface = SKTypeface.FromFamilyName(EditorFontCatalog.DefaultFontFamily) ?? SKTypeface.Default;

    private readonly List<Annotation> _annotations = [];
    private readonly UndoStack<EditorSnapshot> _undo;
    private readonly Dictionary<Annotation, SKBitmap> _blurCache = [];
    private readonly Dictionary<AnnotationTool, RadioButton> _toolButtons = [];
    private readonly ILogger<EditorView> _logger;

    private SharedEditorBitmap _image;
    private SKColor _color = new(0xFF, 0x3B, 0x30);
    private float _strokeWidth = 4;
    private float _fontSize = 24;
    private string _fontFamilyName = EditorFontCatalog.DefaultFontFamily;
    private bool _fontBold;
    private bool _syncingFontCombo;
    private bool _fillStyleEnabled;
    private AnnotationTool _tool = AnnotationTool.Pan;
    private AnnotationTool _toolBeforeCrop = AnnotationTool.Pan;
    private AnnotationTool _toolBeforeEraser = AnnotationTool.Pan;
    private AnnotationTool? _toolBeforeSpacePan;
    private float _zoom = DefaultZoom;
    private SKPoint _offset;
    private bool _initialZoomApplied;
    private bool _panning;
    private MouseButton? _panButton;
    private Point _panStart;
    private SKPoint _panOrigin;
    private Annotation? _draft;
    private List<Vector2>? _draftPoints;
    private bool _erasing;
    private bool _eraseSnapshotPushed;
    private PixelRect _cropSelection;
    private CropInteraction _cropInteraction;
    private SelectionGrip _cropGrip;
    private SKPoint _cropStartPoint;
    private Point _cropAdjustStartCanvas;
    private PixelRect _cropAdjustStartSelection;
    private bool _busy;
    private bool _colorPopupClosedByLightDismiss;
    private TextBox? _textEditor;
    private SKPoint _textPoint;
    private int _editingTextIndex = -1;
    private int _activeAnnotationIndex = -1;
    private AnnotationHandle _activeDragHandle = AnnotationHandle.None;
    private Annotation? _dragOriginalAnnotation;
    private SKRect _dragOriginalBounds;
    private SKPoint _dragStartImagePoint;
    private bool _dragSnapshotPushed;
    private int _nextNumber = 1;
    private bool _initialized;
    private bool _hasImage;
    private bool _canNavigatePrevious;
    private bool _canNavigateNext;

    public EditorView(ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _logger = loggerFactory.CreateLogger<EditorView>();
        _image = new SharedEditorBitmap(CreateBlankBitmap());
        _undo = new UndoStack<EditorSnapshot>(40, snapshot => snapshot.Dispose());

        try
        {
            InitializeComponent();

            StrokeCombo.Items.Add(2);
            StrokeCombo.Items.Add(3);
            StrokeCombo.Items.Add(4);
            StrokeCombo.Items.Add(5);
            StrokeCombo.Items.Add(6);
            StrokeCombo.Items.Add(7);
            StrokeCombo.Items.Add(8);
            StrokeCombo.Items.Add(10);
            StrokeCombo.Items.Add(12);
            StrokeCombo.Items.Add(16);
            StrokeCombo.Items.Add(20);
            StrokeCombo.SelectedItem = 4;

            InitializeFontCombo();

            RegisterToolButtons();
            _initialized = true;
            UpdateToolVisuals();

            UpdateActionButtons();
            UpdateUndoButtons();
            UpdateStatus();
            UpdateOverlayLayout();
        }
        catch
        {
            CancelTextInput();
            ClearBlurCache();
            _undo?.Clear();
            _image?.Release();
            throw;
        }
    }

    public event EventHandler? DocumentChanged;

    public event EventHandler? DirtyChanged;

    public event EventHandler? SaveAsRequested;

    public event EventHandler? PinToScreenRequested;

    public event EventHandler? OcrRequested;

    public event EventHandler? OpenImageFromClipboardRequested;

    public event EventHandler? OpenImageFileRequested;

    public event EventHandler? ViewInfoChanged;

    public event EventHandler? PreviousImageRequested;

    public event EventHandler? NextImageRequested;

    public bool IsDirty { get; private set; }

    public bool HasImage => _hasImage;

    public Func<(ImageFormat Format, int JpegQuality)>? ExportFormatProvider { get; set; }

    public int EditVersion { get; private set; }

    public string ImageSizeDisplay => _hasImage ? $"{Bitmap.Width} × {Bitmap.Height}" : "—";

    public string ZoomDisplay => $"{_zoom * 100:0}%";

    public string ZoomToolTip => string.Format(CultureInfo.CurrentCulture, AppStrings.PixelZoomToolTipFormat,
        _zoom * 100, _zoom * VisualTreeHelper.GetDpi(CanvasElement).DpiScaleX * 100);

    public void SetNavigationAvailability(bool canPrevious, bool canNext)
    {
        _canNavigatePrevious = canPrevious;
        _canNavigateNext = canNext;
        UpdateImageNavigationVisibility();
    }

    public void SetTabBar(UIElement content)
    {
        ArgumentNullException.ThrowIfNull(content);
        TabBarHost.Content = content;
    }

    public void ClearTabBar() => TabBarHost.Content = null;

    public void ReleaseResources()
    {
        ClearImage();
        ClearTabBar();
        _image.Release();
    }

    private SKBitmap Bitmap => _image.Bitmap;

    public void LoadImage(SKBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        CancelTextInput();
        ClearActiveAnnotation();
        ClearBlurCache();
        ClearCropSelection();
        _undo.Clear();
        _annotations.Clear();
        _draft = null;
        _draftPoints = null;
        _nextNumber = 1;
        _tool = AnnotationTool.Pan;
        _toolBeforeCrop = _tool;
        _toolBeforeEraser = _tool;
        _initialZoomApplied = false;

        _image.Release();
        _image = new SharedEditorBitmap(bitmap);
        _hasImage = true;
        IsDirty = false;
        DirtyChanged?.Invoke(this, EventArgs.Empty);

        UpdateActionButtons();
        UpdateStatus();
        UpdateToolVisuals();
        UpdateUndoButtons();
        if (CanvasElement.ActualWidth > 1 && CanvasElement.ActualHeight > 1)
        {
            ApplyDefaultZoom();
        }
        else
        {
            UpdateOverlayLayout();
        }
    }

    public void ClearImage()
    {
        CancelTextInput();
        ClearActiveAnnotation();
        ClearBlurCache();
        ClearCropSelection();
        _undo.Clear();
        _annotations.Clear();
        _draft = null;
        _draftPoints = null;
        _nextNumber = 1;
        _initialZoomApplied = false;

        _image.Release();
        _image = new SharedEditorBitmap(CreateBlankBitmap());
        _hasImage = false;
        IsDirty = false;
        DirtyChanged?.Invoke(this, EventArgs.Empty);

        UpdateActionButtons();
        UpdateStatus();
        UpdateUndoButtons();
        UpdateOverlayLayout();
        CanvasElement?.InvalidateVisual();
    }

    public void FlushPendingEdits() => CommitTextInput(selectCommitted: false);

    public void MarkClean()
    {
        if (!IsDirty)
        {
            return;
        }

        IsDirty = false;
        DirtyChanged?.Invoke(this, EventArgs.Empty);
    }

    public SKBitmap CreateFlattenedBitmap(SKColor background)
    {
        if (!_hasImage)
        {
            throw new InvalidOperationException("目前沒有可輸出的圖片。");
        }

        return RenderComposite(background);
    }

    public SKBitmap CreateFlattenedSelectionOrFullBitmap(SKColor background)
    {
        if (!_hasImage)
        {
            throw new InvalidOperationException("目前沒有可輸出的圖片。");
        }

        var full = RenderComposite(background);
        if (_tool == AnnotationTool.Crop && _cropInteraction == CropInteraction.Ready && !_cropSelection.IsEmpty)
        {
            var cropped = ImageCodec.Crop(full, _cropSelection);
            full.Dispose();
            return cropped;
        }

        return full;
    }

    public byte[] EncodeFlattened(ImageFormat format, int quality)
    {
        if (!_hasImage)
        {
            throw new InvalidOperationException("目前沒有可輸出的圖片。");
        }

        if (_annotations.Count == 0)
        {
            return ImageCodec.Encode(Bitmap, format, quality);
        }

        using var composite = RenderComposite(SKColors.White);
        return ImageCodec.Encode(composite, format, quality);
    }

    private static SKBitmap CreateBlankBitmap()
        => new(new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul));

    private void MarkDirty()
    {
        EditVersion++;
        IsDirty = true;
        DirtyChanged?.Invoke(this, EventArgs.Empty);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private float EraserTolerance => Math.Max(8f, _strokeWidth * 2f);

    private void RegisterToolButtons()
    {
        AddToolButton(AnnotationTool.Pan, PanToolButton);
        AddToolButton(AnnotationTool.Pen, PenToolButton);
        AddToolButton(AnnotationTool.Highlighter, HighlighterToolButton);
        AddToolButton(AnnotationTool.Line, LineToolButton);
        AddToolButton(AnnotationTool.Arrow, ArrowToolButton);
        AddToolButton(AnnotationTool.Rectangle, RectangleToolButton);
        AddToolButton(AnnotationTool.Ellipse, EllipseToolButton);
        AddToolButton(AnnotationTool.Text, TextToolButton);
        AddToolButton(AnnotationTool.Number, NumberToolButton);
        AddToolButton(AnnotationTool.Blur, BlurToolButton);
        AddToolButton(AnnotationTool.Spotlight, SpotlightToolButton);
        AddToolButton(AnnotationTool.Eraser, EraserButton);
        AddToolButton(AnnotationTool.Crop, CropButton);
    }

    private void AddToolButton(AnnotationTool tool, RadioButton button) => _toolButtons[tool] = button;


    private void AddAnnotation(Annotation annotation)
    {
        PushCurrentSnapshot();
        _annotations.Add(annotation);
        UpdateUndoButtons();
        CanvasElement.InvalidateVisual();
    }

    private void PushCurrentSnapshot() => _undo.Push(CaptureSnapshot());

    private EditorSnapshot CaptureSnapshot()
    {
        _image.AddReference();
        return new EditorSnapshot(_image, [.. _annotations], _nextNumber);
    }

    private void RestoreSnapshot(EditorSnapshot snapshot)
    {
        ClearActiveAnnotation();
        ClearCropSelection();
        ClearBlurCache();
        var currentImage = _image;
        var restoredImage = snapshot.TakeImage();
        var imageChanged = !ReferenceEquals(currentImage, restoredImage);
        currentImage.Release();
        _image = restoredImage;
        _annotations.Clear();
        _annotations.AddRange(snapshot.Annotations);
        _nextNumber = snapshot.NextNumber;
        UpdateStatus();

        if (imageChanged)
        {
            _initialZoomApplied = false;
            FitCanvas(force: true);
            return;
        }

        UpdateOverlayLayout();
        CanvasElement.InvalidateVisual();
    }

    private void ApplyCrop(PixelRect selection)
    {
        ClearActiveAnnotation();
        var pixels = selection.ClampTo(Bitmap.Width, Bitmap.Height);

        if (pixels.Width < MinimumCropSize || pixels.Height < MinimumCropSize)
        {
            return;
        }

        var cropped = ImageCodec.Crop(Bitmap, pixels);
        PushCurrentSnapshot();
        _image.Release();
        _image = new SharedEditorBitmap(cropped);

        for (var i = 0; i < _annotations.Count; i++)
        {
            _annotations[i] = _annotations[i].Translate(-pixels.X, -pixels.Y);
        }

        ClearBlurCache();
        UpdateUndoButtons();
        MarkDirty();
        _initialZoomApplied = false;
        UpdateStatus();
        FitCanvas(force: true);
    }

    private void OnRotateRightClick(object sender, RoutedEventArgs e) => ApplyRotateFlip(RotateFlipKind.Rotate90Cw);

    private void OnRotateLeftClick(object sender, RoutedEventArgs e) => ApplyRotateFlip(RotateFlipKind.Rotate90Ccw);

    private void OnFlipVerticalClick(object sender, RoutedEventArgs e) => ApplyRotateFlip(RotateFlipKind.FlipVertical);

    private void OnFlipHorizontalClick(object sender, RoutedEventArgs e) => ApplyRotateFlip(RotateFlipKind.FlipHorizontal);

    private void ApplyRotateFlip(RotateFlipKind kind)
    {
        if (!_hasImage || _busy)
        {
            return;
        }

        CommitTextInput(selectCommitted: false);
        ClearActiveAnnotation();
        _draft = null;
        _draftPoints = null;

        if (_tool == AnnotationTool.Crop)
        {
            ApplyTool(_toolBeforeCrop);
        }

        ClearCropSelection();
        StopPan(releaseCapture: true);
        PushCurrentSnapshot();

        SKBitmap? merged = null;
        var source = Bitmap;
        if (_annotations.Count > 0)
        {
            merged = RenderComposite(SKColors.Transparent);
            source = merged;
            _annotations.Clear();
        }

        var transformed = ImageCodec.RotateFlip(source, kind);
        merged?.Dispose();
        _image.Release();
        _image = new SharedEditorBitmap(transformed);

        ClearBlurCache();
        UpdateUndoButtons();
        MarkDirty();
        _initialZoomApplied = false;
        UpdateStatus();
        FitCanvas(force: true);
    }

    private void OnFillStyleToggleClick(object sender, RoutedEventArgs e)
    {
        _fillStyleEnabled = FillStyleToggle.IsChecked == true;
        if (TryGetActiveAnnotation(out var active))
        {
            if (active.Tool is AnnotationTool.Rectangle or AnnotationTool.Ellipse &&
                active.IsFilled != _fillStyleEnabled)
            {
                PushCurrentSnapshot();
                _annotations[_activeAnnotationIndex] = active with { IsFilled = _fillStyleEnabled };
                MarkDirty();
                UpdateUndoButtons();
                CanvasElement.InvalidateVisual();
            }
            else if (active.Tool == AnnotationTool.Text &&
                active.HasTextBackdrop != _fillStyleEnabled)
            {
                PushCurrentSnapshot();
                _annotations[_activeAnnotationIndex] = active with { HasTextBackdrop = _fillStyleEnabled };
                MarkDirty();
                UpdateUndoButtons();
                CanvasElement.InvalidateVisual();
            }
        }
    }

    private void OnResizeClick(object sender, RoutedEventArgs e)
    {
        if (!_hasImage || _busy)
        {
            return;
        }

        CommitTextInput(selectCommitted: false);
        var (format, quality) = ExportFormatProvider?.Invoke() ?? (ImageFormat.Png, 90);
        var previewBitmap = RenderComposite(SKColors.White);
        var dialog = new ResizeImageDialog(previewBitmap, format, quality)
        {
            Owner = Window.GetWindow(this),
        };
        if (dialog.ShowDialog() != true ||
            (dialog.TargetWidth == Bitmap.Width && dialog.TargetHeight == Bitmap.Height))
        {
            return;
        }

        ApplyBitmapTransform(source => ImageCodec.Resize(source, dialog.TargetWidth, dialog.TargetHeight));
    }

    private void ApplyBitmapTransform(Func<SKBitmap, SKBitmap> transform)
    {
        ClearActiveAnnotation();
        ClearCropSelection();
        PushCurrentSnapshot();

        using var flattened = RenderComposite(SKColors.Transparent);
        var transformed = transform(flattened);
        _image.Release();
        _image = new SharedEditorBitmap(transformed);
        _annotations.Clear();
        ClearBlurCache();
        _nextNumber = 1;
        _initialZoomApplied = false;
        MarkDirty();
        UpdateUndoButtons();
        UpdateStatus();
        ApplyDefaultZoom();
        CanvasElement.InvalidateVisual();
    }

    private void OnToolButtonClick(object sender, RoutedEventArgs e)
    {
        if (!_initialized || sender is not FrameworkElement { Tag: AnnotationTool tool })
        {
            return;
        }

        if (tool == _tool)
        {
            if (tool == AnnotationTool.Eraser)
            {
                ApplyTool(_toolBeforeEraser);
            }
            else if (tool == AnnotationTool.Crop)
            {
                ApplyTool(_toolBeforeCrop);
            }

            return;
        }

        ApplyTool(tool);
    }

    private void ApplyTool(AnnotationTool tool)
    {
        if (!_initialized)
        {
            return;
        }

        if (tool == AnnotationTool.Eraser && _tool != AnnotationTool.Eraser)
        {
            _toolBeforeEraser = _tool == AnnotationTool.Crop ? _toolBeforeCrop : _tool;
        }
        else if (tool == AnnotationTool.Crop && _tool != AnnotationTool.Crop)
        {
            _toolBeforeCrop = _tool == AnnotationTool.Eraser ? _toolBeforeEraser : _tool;
        }

        if (tool != AnnotationTool.Eraser)
        {
            EndErase();
        }

        if (tool != AnnotationTool.Crop)
        {
            ClearCropSelection();
        }

        StopPan(releaseCapture: true);
        CommitTextInput(selectCommitted: false);
        ClearActiveAnnotation();
        _tool = tool;

        if (tool is not (AnnotationTool.Crop or AnnotationTool.Eraser))
        {
            _toolBeforeCrop = tool;
            _toolBeforeEraser = tool;
        }

        _draft = null;
        _draftPoints = null;

        UpdateCanvasCursor();
        UpdateToolVisuals();
        UpdateImageNavigationVisibility();
        CanvasElement?.InvalidateVisual();
    }

    private void OnPreviousImageClick(object sender, RoutedEventArgs e)
        => PreviousImageRequested?.Invoke(this, EventArgs.Empty);

    private void OnNextImageClick(object sender, RoutedEventArgs e)
        => NextImageRequested?.Invoke(this, EventArgs.Empty);

    private void UpdateToolVisuals()
    {
        if (_toolButtons.Count == 0)
        {
            return;
        }

        foreach (var (tool, button) in _toolButtons)
        {
            button.IsChecked = tool == _tool;
        }
    }

    private void UpdateCanvasCursor()
    {
        if (CanvasElement is null)
        {
            return;
        }

        CanvasElement.Cursor = _tool switch
        {
            AnnotationTool.Pan => Cursors.Arrow,
            AnnotationTool.Text => Cursors.IBeam,
            AnnotationTool.Crop when _cropInteraction == CropInteraction.Ready => Cursors.Arrow,
            _ => Cursors.Cross,
        };
    }

    private void OnColorMenuClick(object sender, RoutedEventArgs e)
    {
        if (_colorPopupClosedByLightDismiss)
        {
            return;
        }

        ColorPopup.IsOpen = !ColorPopup.IsOpen;
    }

    private void OnColorPopupClosed(object? sender, EventArgs e)
    {
        _colorPopupClosedByLightDismiss = true;
        Dispatcher.BeginInvoke(() => _colorPopupClosedByLightDismiss = false);
    }

    private void OnColorChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true, Tag: string hex } &&
            uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            _color = new SKColor(
                (byte)((rgb >> 16) & 0xFF),
                (byte)((rgb >> 8) & 0xFF),
                (byte)(rgb & 0xFF),
                255);
            var selectedColor = Color.FromRgb(_color.Red, _color.Green, _color.Blue);
            var selectedBrush = new SolidColorBrush(selectedColor);
            ColorMenuButton.Background = selectedBrush;
            ColorMenuButton.Foreground = new SolidColorBrush(GetContrastingTextColor(selectedColor));
            PopupCurrentColorSwatch.Fill = selectedBrush;
            ColorPopup.IsOpen = false;

            if (_textEditor is not null)
            {
                _textEditor.Foreground = selectedBrush;
            }
            else if (TryGetActiveAnnotation(out var active) && active.Tool != AnnotationTool.Blur)
            {
                var updatedArgb = AnnotationRenderer.ToAnnotationArgb(active.Tool, _color);
                if (active.ColorArgb != updatedArgb)
                {
                    PushCurrentSnapshot();
                    _annotations[_activeAnnotationIndex] = active with { ColorArgb = updatedArgb };
                    MarkDirty();
                    UpdateUndoButtons();
                    CanvasElement.InvalidateVisual();
                }
            }
        }
    }

    private static Color GetContrastingTextColor(Color background)
    {
        var luminance = background.R * 299 + background.G * 587 + background.B * 114;
        return luminance >= 160_000
            ? Color.FromRgb(0x1B, 0x1F, 0x2A)
            : Colors.White;
    }

    private void OnStrokeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StrokeCombo.SelectedItem is int width)
        {
            _strokeWidth = Math.Clamp(width, 1, 20);
            if (_initialized && TryGetActiveAnnotation(out var active) &&
                active.Tool is AnnotationTool.Line or AnnotationTool.Arrow or AnnotationTool.Rectangle or AnnotationTool.Ellipse or AnnotationTool.Number &&
                MathF.Abs(active.StrokeWidth - _strokeWidth) > 0.01f)
            {
                PushCurrentSnapshot();
                _annotations[_activeAnnotationIndex] = active with { StrokeWidth = _strokeWidth };
                MarkDirty();
                UpdateUndoButtons();
                CanvasElement.InvalidateVisual();
            }
        }
    }

    private void InitializeFontCombo()
    {
        var fonts = EditorFontCatalog.GetAvailableFonts();
        FontCombo.ItemsSource = fonts;
        var defaultFont = fonts.FirstOrDefault(item =>
            string.Equals(item.FamilyName, _fontFamilyName, StringComparison.OrdinalIgnoreCase)) ?? fonts.FirstOrDefault();
        if (defaultFont is not null)
        {
            _syncingFontCombo = true;
            FontCombo.SelectedItem = defaultFont;
            _fontFamilyName = defaultFont.FamilyName;
            _syncingFontCombo = false;
        }
    }

    private void SyncFontCombo(string? fontFamily)
    {
        if (FontCombo.ItemsSource is not IEnumerable<EditorFontOption> fonts)
        {
            return;
        }

        var target = string.IsNullOrWhiteSpace(fontFamily) ? EditorFontCatalog.DefaultFontFamily : fontFamily;
        var match = fonts.FirstOrDefault(item =>
            string.Equals(item.FamilyName, target, StringComparison.OrdinalIgnoreCase));
        if (match is null || ReferenceEquals(FontCombo.SelectedItem, match))
        {
            return;
        }

        _syncingFontCombo = true;
        FontCombo.SelectedItem = match;
        _fontFamilyName = match.FamilyName;
        _syncingFontCombo = false;
    }

    private void OnFontFamilyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingFontCombo || FontCombo.SelectedItem is not EditorFontOption selected)
        {
            return;
        }

        _fontFamilyName = selected.FamilyName;

        if (_textEditor is not null)
        {
            _textEditor.FontFamily = new FontFamily(_fontFamilyName);
            return;
        }

        if (_initialized &&
            TryGetActiveAnnotation(out var active) &&
            active.Tool == AnnotationTool.Text &&
            !string.Equals(active.FontFamily, _fontFamilyName, StringComparison.OrdinalIgnoreCase))
        {
            PushCurrentSnapshot();
            _annotations[_activeAnnotationIndex] = active with { FontFamily = _fontFamilyName };
            MarkDirty();
            UpdateUndoButtons();
            CanvasElement.InvalidateVisual();
        }
    }

    private void SyncBoldToggle(bool isBold)
    {
        _fontBold = isBold;
        if (BoldToggle.IsChecked != isBold)
        {
            BoldToggle.IsChecked = isBold;
        }
    }

    private void OnBoldToggleClick(object sender, RoutedEventArgs e)
    {
        _fontBold = BoldToggle.IsChecked == true;

        if (_textEditor is not null)
        {
            _textEditor.FontWeight = _fontBold ? FontWeights.Bold : FontWeights.Normal;
            return;
        }

        if (_initialized &&
            TryGetActiveAnnotation(out var active) &&
            active.Tool == AnnotationTool.Text &&
            active.IsBold != _fontBold)
        {
            PushCurrentSnapshot();
            _annotations[_activeAnnotationIndex] = active with { IsBold = _fontBold };
            MarkDirty();
            UpdateUndoButtons();
            CanvasElement.InvalidateVisual();
        }
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => Undo();

    private void OnRedoClick(object sender, RoutedEventArgs e) => Redo();

    private void Undo()
    {
        EndErase();
        ClearActiveAnnotation();
        ClearCropSelection();
        if (!_undo.CanUndo)
        {
            return;
        }

        var previous = _undo.Undo(CaptureSnapshot());
        RestoreSnapshot(previous);
        MarkDirty();
        UpdateUndoButtons();
        CanvasElement.InvalidateVisual();
    }

    private void Redo()
    {
        EndErase();
        ClearActiveAnnotation();
        ClearCropSelection();
        if (!_undo.CanRedo)
        {
            return;
        }

        var next = _undo.Redo(CaptureSnapshot());
        RestoreSnapshot(next);
        MarkDirty();
        UpdateUndoButtons();
        CanvasElement.InvalidateVisual();
    }

    private void UpdateUndoButtons()
    {
        UndoButton.IsEnabled = _undo.CanUndo;
        RedoButton.IsEnabled = _undo.CanRedo;
    }

    private void OnFitClick(object sender, RoutedEventArgs e) => FitCanvas(force: true);

    private void OnPinToScreenClick(object sender, RoutedEventArgs e)
        => PinToScreenRequested?.Invoke(this, EventArgs.Empty);

    private void OnOcrClick(object sender, RoutedEventArgs e)
        => OcrRequested?.Invoke(this, EventArgs.Empty);

    private void OnCopyClick(object sender, RoutedEventArgs e) => _ = CopyToClipboardAsync();

    private void OnDropdownMenuButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void OnOpenFromClipboardClick(object sender, RoutedEventArgs e)
        => OpenImageFromClipboardRequested?.Invoke(this, EventArgs.Empty);

    private void OnOpenFileClick(object sender, RoutedEventArgs e)
        => OpenImageFileRequested?.Invoke(this, EventArgs.Empty);

    private void OnSaveAsClick(object sender, RoutedEventArgs e) => SaveAsRequested?.Invoke(this, EventArgs.Empty);

    private async Task CopyToClipboardAsync()
    {
        if (_busy)
        {
            return;
        }

        var selection = _tool == AnnotationTool.Crop && !_cropSelection.IsEmpty ? _cropSelection : default;
        SetBusy(true);
        try
        {
            using var composite = RenderComposite(SKColors.White);
            SKBitmap? cropped = null;
            try
            {
                var output = composite;
                if (!selection.IsEmpty)
                {
                    cropped = ImageCodec.Crop(composite, selection);
                    output = cropped;
                }

                var source = await Task.Run(() => BitmapSourceHelper.FromSKBitmap(output));
                if (ClipboardHelper.TrySetImage(source))
                {
                    ClearCopiedAnnotation();
                }
                else
                {
                    _logger.LogWarning("複製編輯結果到剪貼簿失敗。");
                }
            }
            finally
            {
                cropped?.Dispose();
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "複製編輯結果失敗。");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private SKBitmap RenderComposite(SKColor background)
    {
        var result = new SKBitmap(new SKImageInfo(Bitmap.Width, Bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(result);
        canvas.Clear(background);
        canvas.DrawBitmap(
            Bitmap,
            SKRect.Create(0, 0, Bitmap.Width, Bitmap.Height),
            new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));

        foreach (var annotation in _annotations)
        {
            AnnotationRenderer.Draw(canvas, annotation, EditorTypeface, ResolveBlur);
        }

        canvas.Flush();
        return result;
    }

    private void UpdateActionButtons()
    {
        var enabled = _hasImage && !_busy;
        TransformMenuButton.IsEnabled = enabled;
        MoreActionsMenuButton.IsEnabled = enabled;
        OcrMenuItem.IsEnabled = enabled;
        PinToScreenMenuItem.IsEnabled = enabled;
        FitWindowMenuItem.IsEnabled = enabled;
        ResizeMenuItem.IsEnabled = enabled;
        CopyButton.IsEnabled = enabled;
        SaveAsButton.IsEnabled = enabled;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateActionButtons();
        CanvasElement.IsEnabled = !busy;

        if (busy)
        {
            UndoButton.IsEnabled = false;
            RedoButton.IsEnabled = false;
        }
        else
        {
            UpdateUndoButtons();
        }
    }


    private void ClearBlurCache()
    {
        foreach (var bitmap in _blurCache.Values)
        {
            bitmap.Dispose();
        }

        _blurCache.Clear();
    }

    private enum CropInteraction
    {
        None,
        Selecting,
        Ready,
        Moving,
        Resizing,
    }

    private enum SelectionGrip
    {
        None,
        Inside,
        Left,
        Top,
        Right,
        Bottom,
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    private sealed class EditorSnapshot : IDisposable
    {
        private SharedEditorBitmap? _image;

        public EditorSnapshot(SharedEditorBitmap image, IReadOnlyList<Annotation> annotations, int nextNumber)
        {
            _image = image;
            Annotations = annotations;
            NextNumber = nextNumber;
        }

        public IReadOnlyList<Annotation> Annotations { get; }

        public int NextNumber { get; }

        public SharedEditorBitmap TakeImage()
        {
            var image = _image ?? throw new InvalidOperationException("編輯器歷史影像已經釋放。");
            _image = null;
            return image;
        }

        public void Dispose()
        {
            _image?.Release();
            _image = null;
        }
    }

    private sealed class SharedEditorBitmap
    {
        private int _referenceCount = 1;

        public SharedEditorBitmap(SKBitmap bitmap)
        {
            Bitmap = bitmap;
        }

        public SKBitmap Bitmap { get; }

        public void AddReference() => _referenceCount++;

        public void Release()
        {
            _referenceCount--;
            if (_referenceCount == 0)
            {
                Bitmap.Dispose();
            }
        }
    }
}
