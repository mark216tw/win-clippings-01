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
    private static readonly FontFamily EditorFontFamily = new("Microsoft JhengHei UI");
    private static readonly SKTypeface EditorTypeface = SKTypeface.FromFamilyName("Microsoft JhengHei UI") ?? SKTypeface.Default;

    private readonly List<Annotation> _annotations = [];
    private readonly UndoStack<EditorSnapshot> _undo;
    private readonly Dictionary<Annotation, SKBitmap> _mosaicCache = [];
    private readonly Dictionary<AnnotationTool, RadioButton> _toolButtons = [];
    private readonly ILogger<EditorView> _logger;

    private SharedEditorBitmap _image;
    private SKColor _color = new(0xFF, 0x3B, 0x30);
    private float _strokeWidth = 4;
    private float _fontSize = 24;
    private AnnotationTool _tool = AnnotationTool.Pan;
    private AnnotationTool _toolBeforeCrop = AnnotationTool.Pan;
    private AnnotationTool _toolBeforeEraser = AnnotationTool.Pan;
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
            ClearMosaicCache();
            _undo?.Clear();
            _image?.Release();
            throw;
        }
    }

    public event EventHandler? DocumentChanged;

    public event EventHandler? DirtyChanged;

    public event EventHandler? SaveAsRequested;

    public event EventHandler? OpenImageFromClipboardRequested;

    public event EventHandler? OpenImageFileRequested;

    public event EventHandler? ViewInfoChanged;

    public bool IsDirty { get; private set; }

    public bool HasImage => _hasImage;

    public int EditVersion { get; private set; }

    public string ImageSizeDisplay => _hasImage ? $"{Bitmap.Width} × {Bitmap.Height}" : "—";

    public string ZoomDisplay => $"{_zoom * 100:0}%";

    public string ZoomToolTip => string.Format(CultureInfo.CurrentCulture, AppStrings.PixelZoomToolTipFormat,
        _zoom * 100, _zoom * VisualTreeHelper.GetDpi(CanvasElement).DpiScaleX * 100);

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
        ClearMosaicCache();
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
        ClearMosaicCache();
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
        AddToolButton(AnnotationTool.Mosaic, MosaicToolButton);
        AddToolButton(AnnotationTool.Eraser, EraserButton);
        AddToolButton(AnnotationTool.Crop, CropButton);
    }

    private void AddToolButton(AnnotationTool tool, RadioButton button) => _toolButtons[tool] = button;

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

            AnnotationRenderer.Draw(canvas, _annotations[i], EditorTypeface, ResolveMosaic);
        }

        if (_draft is not null)
        {
            AnnotationRenderer.Draw(canvas, _draft, EditorTypeface, ResolveMosaic);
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

    private SKBitmap? ResolveMosaic(Annotation annotation, SKRect rect)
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

        if (!_mosaicCache.TryGetValue(annotation, out var mosaic))
        {
            var smallWidth = Math.Max(1, (int)(rect.Width / 12));
            var smallHeight = Math.Max(1, (int)(rect.Height / 12));
            mosaic = new SKBitmap(new SKImageInfo(smallWidth, smallHeight, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var mosaicCanvas = new SKCanvas(mosaic);
            mosaicCanvas.DrawBitmap(
                Bitmap,
                rect,
                SKRect.Create(0, 0, smallWidth, smallHeight),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            _mosaicCache[annotation] = mosaic;
        }

        return mosaic;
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

    private void UpdateOverlayLayout()
    {
        if (!_initialized || TextOverlay is null || CropOverlay is null)
        {
            return;
        }

        TextOverlay.Clip = new RectangleGeometry(GetImageCanvasRect());
        RenderCropSelection();
    }

    private void RenderCropSelection()
    {
        if (_cropSelection.IsEmpty || _tool != AnnotationTool.Crop)
        {
            CropOverlay.Visibility = Visibility.Collapsed;
            CropActionBar.Visibility = Visibility.Collapsed;
            return;
        }

        var rect = GetCropCanvasRect();
        CropOverlay.Visibility = Visibility.Visible;
        Canvas.SetLeft(CropSelectionBorder, rect.Left);
        Canvas.SetTop(CropSelectionBorder, rect.Top);
        CropSelectionBorder.Width = Math.Max(0, rect.Width);
        CropSelectionBorder.Height = Math.Max(0, rect.Height);

        PositionCropHandle(CropTopLeftHandle, rect.Left, rect.Top);
        PositionCropHandle(CropTopHandle, rect.Left + rect.Width / 2, rect.Top);
        PositionCropHandle(CropTopRightHandle, rect.Right, rect.Top);
        PositionCropHandle(CropLeftHandle, rect.Left, rect.Top + rect.Height / 2);
        PositionCropHandle(CropRightHandle, rect.Right, rect.Top + rect.Height / 2);
        PositionCropHandle(CropBottomLeftHandle, rect.Left, rect.Bottom);
        PositionCropHandle(CropBottomHandle, rect.Left + rect.Width / 2, rect.Bottom);
        PositionCropHandle(CropBottomRightHandle, rect.Right, rect.Bottom);

        var ready = _cropInteraction == CropInteraction.Ready;
        CropHandleLayer.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        CropActionBar.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        if (ready)
        {
            PositionCropActionBar(rect);
        }
    }

    private static void PositionCropHandle(FrameworkElement handle, double x, double y)
    {
        Canvas.SetLeft(handle, x - CropHandleSize / 2);
        Canvas.SetTop(handle, y - CropHandleSize / 2);
    }

    private void PositionCropActionBar(Rect selectionRect)
    {
        CropActionBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = CropActionBar.DesiredSize;
        var left = selectionRect.Right - size.Width;
        var top = selectionRect.Bottom + 8;
        if (top + size.Height > CanvasHost.ActualHeight)
        {
            top = selectionRect.Top - size.Height - 8;
        }

        left = Math.Clamp(left, 4, Math.Max(4, CanvasHost.ActualWidth - size.Width - 4));
        top = Math.Clamp(top, 4, Math.Max(4, CanvasHost.ActualHeight - size.Height - 4));
        Canvas.SetLeft(CropActionBar, left);
        Canvas.SetTop(CropActionBar, top);
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        var position = e.GetPosition(CanvasElement);

        if (e.ChangedButton is MouseButton.Middle or MouseButton.Right)
        {
            StartPan(position, e.ChangedButton);
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        var imagePoint = ToImage(position);
        if (_tool == AnnotationTool.Crop)
        {
            BeginCropInteraction(position, imagePoint);
            e.Handled = true;
            return;
        }

        if (CanSelectExistingAnnotation(_tool))
        {
            if (TryGetActiveAnnotation(out var activeAnnotation))
            {
                var handle = HitTestActiveAnnotation(position, activeAnnotation);
                if (handle != AnnotationHandle.None)
                {
                    if (activeAnnotation.Tool == AnnotationTool.Text &&
                        handle == AnnotationHandle.Move &&
                        e.ClickCount == 2)
                    {
                        BeginEditTextAnnotation(_activeAnnotationIndex);
                        e.Handled = true;
                        return;
                    }

                    BeginAnnotationDrag(activeAnnotation, handle, imagePoint);
                    e.Handled = true;
                    return;
                }

                var wasActiveText = activeAnnotation.Tool == AnnotationTool.Text;
                ClearActiveAnnotation();
                CanvasElement.InvalidateVisual();

                var switchedIndex = HitTestSelectableAnnotation(position);
                if (switchedIndex >= 0)
                {
                    SelectAndBeginDrag(switchedIndex, imagePoint, e.ClickCount);
                    e.Handled = true;
                    return;
                }

                if (_tool == AnnotationTool.Text && wasActiveText)
                {
                    UpdateHoverCursor(position);
                    e.Handled = true;
                    return;
                }
            }
            else
            {
                var hitIndex = HitTestSelectableAnnotation(position);
                if (hitIndex >= 0)
                {
                    SelectAndBeginDrag(hitIndex, imagePoint, e.ClickCount);
                    e.Handled = true;
                    return;
                }
            }
        }

        if (_tool == AnnotationTool.Pan)
        {
            StartPan(position, e.ChangedButton);
            e.Handled = true;
            return;
        }

        if (!IsInsideImage(imagePoint))
        {
            return;
        }

        if (_tool == AnnotationTool.Eraser)
        {
            BeginErase(imagePoint);
            e.Handled = true;
            return;
        }

        if (_tool == AnnotationTool.Text)
        {
            BeginTextInput(imagePoint);
            return;
        }

        if (_tool == AnnotationTool.Number)
        {
            AddAnnotation(new Annotation
            {
                Tool = AnnotationTool.Number,
                Points = [imagePoint],
                ColorArgb = AnnotationRenderer.ToArgb(_color),
                StrokeWidth = _strokeWidth,
                FontSize = _fontSize,
                Number = _nextNumber,
            });
            _activeAnnotationIndex = _annotations.Count - 1;
            _nextNumber++;
            MarkDirty();
            CanvasElement.InvalidateVisual();
            return;
        }

        _draftPoints = _tool is AnnotationTool.Pen or AnnotationTool.Highlighter
            ? [imagePoint]
            : null;

        _draft = new Annotation
        {
            Tool = _tool,
            Points = _draftPoints ?? [imagePoint, imagePoint],
            ColorArgb = AnnotationRenderer.ToAnnotationArgb(_tool, _color),
            StrokeWidth = _strokeWidth,
            FontSize = _fontSize,
        };

        CanvasElement.CaptureMouse();
        CanvasElement.InvalidateVisual();
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        var position = e.GetPosition(CanvasElement);

        if (_panning)
        {
            _offset = new SKPoint(
                _panOrigin.X + (float)(position.X - _panStart.X),
                _panOrigin.Y + (float)(position.Y - _panStart.Y));
            UpdateOverlayLayout();
            CanvasElement.InvalidateVisual();
            return;
        }

        if (_tool == AnnotationTool.Crop)
        {
            HandleCropMouseMove(position);
            return;
        }

        if (_erasing)
        {
            EraseAt(ClampToImage(ToImage(position)));
            return;
        }

        if (_activeDragHandle != AnnotationHandle.None)
        {
            UpdateAnnotationDrag(position);
            return;
        }

        if (_draft is null)
        {
            UpdateHoverCursor(position);
            return;
        }

        var imagePoint = ClampToImage(ToImage(position));
        if (_draftPoints is not null)
        {
            var last = _draftPoints[^1];
            var distance = Vector2.Distance(last, imagePoint);
            if (distance < 1.5f / Math.Max(0.05f, _zoom))
            {
                return;
            }

            _draftPoints.Add(imagePoint);
        }
        else
        {
            var start = _draft.Points[0];
            _draft = _draft with { Points = [start, imagePoint] };
        }

        CanvasElement.InvalidateVisual();
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_panning && e.ChangedButton == _panButton)
        {
            StopPan(releaseCapture: true);
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && _tool == AnnotationTool.Crop &&
            _cropInteraction is CropInteraction.Selecting or CropInteraction.Moving or CropInteraction.Resizing)
        {
            CompleteCropInteraction();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && _erasing)
        {
            EndErase();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Left && _activeDragHandle != AnnotationHandle.None)
        {
            CompleteAnnotationDrag(e.GetPosition(CanvasElement));
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left || _draft is null)
        {
            return;
        }

        var draft = _draftPoints is not null
            ? _draft with { Points = [.. _draftPoints] }
            : _draft;
        _draft = null;
        _draftPoints = null;
        CanvasElement.ReleaseMouseCapture();

        var start = draft.Points[0];
        var end = draft.Points[^1];
        var distance = Vector2.Distance(start, end);
        var isStroke = draft.Tool is AnnotationTool.Pen or AnnotationTool.Highlighter;
        var isMosaic = draft.Tool == AnnotationTool.Mosaic;

        var valid = isStroke
            ? draft.Points.Count > 2
            : isMosaic
                ? MathF.Abs(end.X - start.X) > 5 && MathF.Abs(end.Y - start.Y) > 5
                : distance > 3;

        if (valid)
        {
            AddAnnotation(draft);
            if (AnnotationManipulator.SupportsAdjustment(draft.Tool))
            {
                _activeAnnotationIndex = _annotations.Count - 1;
            }

            MarkDirty();
        }

        CanvasElement.InvalidateVisual();
    }

    private void OnCanvasMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_textEditor is not null ||
            _activeDragHandle != AnnotationHandle.None ||
            _cropInteraction is CropInteraction.Selecting or CropInteraction.Moving or CropInteraction.Resizing)
        {
            return;
        }

        var position = e.GetPosition(CanvasElement);
        var imagePoint = ClampToImage(ToImage(position));
        var factor = e.Delta > 0 ? 1.12f : 1 / 1.12f;
        var newZoom = SnapZoomNearActualPixels(Math.Clamp(_zoom * factor, 0.05f, 8f));
        if (Math.Abs(newZoom - _zoom) < 0.0001f)
        {
            return;
        }

        _zoom = newZoom;
        _offset = new SKPoint(
            (float)(position.X - imagePoint.X * _zoom),
            (float)(position.Y - imagePoint.Y * _zoom));
        UpdateZoomText();
        UpdateOverlayLayout();
        CanvasElement.InvalidateVisual();
    }

    private void BeginErase(SKPoint point)
    {
        ClearActiveAnnotation();
        _erasing = true;
        _eraseSnapshotPushed = false;
        CanvasElement.CaptureMouse();
        EraseAt(point);
    }

    private void EraseAt(SKPoint point)
    {
        List<Annotation>? hits = null;
        var target = new Vector2(point.X, point.Y);
        foreach (var annotation in _annotations)
        {
            if (StrokeHitTester.HitTest(annotation, target, EraserTolerance))
            {
                (hits ??= []).Add(annotation);
            }
        }

        if (hits is null)
        {
            return;
        }

        if (!_eraseSnapshotPushed)
        {
            PushCurrentSnapshot();
            _eraseSnapshotPushed = true;
        }

        foreach (var annotation in hits)
        {
            _annotations.Remove(annotation);
            if (_mosaicCache.Remove(annotation, out var mosaic))
            {
                mosaic.Dispose();
            }
        }

        MarkDirty();
        UpdateUndoButtons();
        CanvasElement.InvalidateVisual();
    }

    private void EndErase()
    {
        ResetEraseState();
        if (CanvasElement is not null && CanvasElement.IsMouseCaptured)
        {
            CanvasElement.ReleaseMouseCapture();
        }
    }

    private void ResetEraseState()
    {
        _erasing = false;
        _eraseSnapshotPushed = false;
    }

    private void StartPan(Point position, MouseButton button)
    {
        CommitTextInput(selectCommitted: false);
        _panning = true;
        _panButton = button;
        _panStart = position;
        _panOrigin = _offset;
        CanvasElement.Cursor = Cursors.SizeAll;
        CanvasElement.CaptureMouse();
    }

    private void StopPan(bool releaseCapture)
    {
        _panning = false;
        _panButton = null;
        if (CanvasElement is null)
        {
            return;
        }

        if (releaseCapture && CanvasElement.IsMouseCaptured)
        {
            CanvasElement.ReleaseMouseCapture();
        }

        UpdateCanvasCursor();
    }

    private void OnCanvasLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_panning)
        {
            StopPan(releaseCapture: false);
            return;
        }

        if (_erasing)
        {
            ResetEraseState();
            CanvasElement.InvalidateVisual();
            return;
        }

        if (_cropInteraction is CropInteraction.Selecting or CropInteraction.Moving or CropInteraction.Resizing)
        {
            CancelCropAdjustment(releaseCapture: false);
            return;
        }

        if (_activeDragHandle != AnnotationHandle.None)
        {
            _activeDragHandle = AnnotationHandle.None;
            _dragOriginalAnnotation = null;
            _dragSnapshotPushed = false;
            UpdateCanvasCursor();
            CanvasElement.InvalidateVisual();
            return;
        }

        _draft = null;
        _draftPoints = null;
        CanvasElement.InvalidateVisual();
    }

    private void BeginCropInteraction(Point canvasPoint, SKPoint imagePoint)
    {
        if (!_cropSelection.IsEmpty)
        {
            var grip = HitTestCropGrip(canvasPoint);
            if (grip != SelectionGrip.None)
            {
                _cropGrip = grip;
                _cropAdjustStartCanvas = canvasPoint;
                _cropAdjustStartSelection = _cropSelection;
                _cropInteraction = grip == SelectionGrip.Inside
                    ? CropInteraction.Moving
                    : CropInteraction.Resizing;
                CropActionBar.Visibility = Visibility.Collapsed;
                CanvasElement.Cursor = CursorFor(grip);
                CanvasElement.CaptureMouse();
                RenderCropSelection();
                return;
            }
        }

        if (!IsInsideImage(imagePoint))
        {
            return;
        }

        _cropStartPoint = ClampToImage(imagePoint);
        _cropSelection = PixelRect.Empty;
        _cropGrip = SelectionGrip.None;
        _cropInteraction = CropInteraction.Selecting;
        CanvasElement.Cursor = Cursors.Cross;
        CanvasElement.CaptureMouse();
        RenderCropSelection();
    }

    private void HandleCropMouseMove(Point canvasPoint)
    {
        switch (_cropInteraction)
        {
            case CropInteraction.Selecting:
                {
                    var current = ClampToImage(ToImage(canvasPoint));
                    _cropSelection = PixelRect
                        .FromPoints(_cropStartPoint, current)
                        .ClampTo(Bitmap.Width, Bitmap.Height);
                    RenderCropSelection();
                    break;
                }
            case CropInteraction.Moving:
            case CropInteraction.Resizing:
                {
                    var dx = (int)Math.Round(
                        (canvasPoint.X - _cropAdjustStartCanvas.X) / _zoom,
                        MidpointRounding.AwayFromZero);
                    var dy = (int)Math.Round(
                        (canvasPoint.Y - _cropAdjustStartCanvas.Y) / _zoom,
                        MidpointRounding.AwayFromZero);
                    _cropSelection = _cropInteraction == CropInteraction.Moving
                        ? _cropAdjustStartSelection.MoveWithin(dx, dy, Bitmap.Width, Bitmap.Height)
                        : _cropAdjustStartSelection.ResizeWithin(
                            ToResizeEdges(_cropGrip),
                            dx,
                            dy,
                            Bitmap.Width,
                            Bitmap.Height,
                            MinimumCropSize,
                            MinimumCropSize);
                    RenderCropSelection();
                    break;
                }
            case CropInteraction.Ready:
                CanvasElement.Cursor = CursorFor(HitTestCropGrip(canvasPoint));
                break;
            default:
                CanvasElement.Cursor = Cursors.Cross;
                break;
        }
    }

    private void CompleteCropInteraction()
    {
        _cropInteraction = _cropSelection.Width >= MinimumCropSize && _cropSelection.Height >= MinimumCropSize
            ? CropInteraction.Ready
            : CropInteraction.None;
        if (_cropInteraction == CropInteraction.None)
        {
            _cropSelection = PixelRect.Empty;
        }

        _cropGrip = SelectionGrip.None;
        if (CanvasElement.IsMouseCaptured)
        {
            CanvasElement.ReleaseMouseCapture();
        }

        RenderCropSelection();
        UpdateCanvasCursor();
    }

    private void CancelCropAdjustment(bool releaseCapture)
    {
        if (_cropInteraction is CropInteraction.Moving or CropInteraction.Resizing)
        {
            _cropSelection = _cropAdjustStartSelection;
            _cropInteraction = CropInteraction.Ready;
        }
        else
        {
            _cropSelection = PixelRect.Empty;
            _cropInteraction = CropInteraction.None;
        }

        _cropGrip = SelectionGrip.None;
        if (releaseCapture && CanvasElement.IsMouseCaptured)
        {
            CanvasElement.ReleaseMouseCapture();
        }

        RenderCropSelection();
        UpdateCanvasCursor();
    }

    private void ClearCropSelection(bool releaseCapture = true)
    {
        _cropSelection = PixelRect.Empty;
        _cropInteraction = CropInteraction.None;
        _cropGrip = SelectionGrip.None;
        if (releaseCapture && CanvasElement is not null && CanvasElement.IsMouseCaptured)
        {
            CanvasElement.ReleaseMouseCapture();
        }

        if (CropOverlay is not null)
        {
            CropOverlay.Visibility = Visibility.Collapsed;
            CropActionBar.Visibility = Visibility.Collapsed;
        }
    }

    private SelectionGrip HitTestCropGrip(Point point)
    {
        if (_cropSelection.IsEmpty)
        {
            return SelectionGrip.None;
        }

        var rect = GetCropCanvasRect();
        var horizontal = SelectionGrip.None;
        if (point.Y >= rect.Top - CropResizeHitThickness && point.Y <= rect.Bottom + CropResizeHitThickness)
        {
            var toLeft = Math.Abs(point.X - rect.Left);
            var toRight = Math.Abs(point.X - rect.Right);
            if (toLeft <= CropResizeHitThickness && toLeft <= toRight)
            {
                horizontal = SelectionGrip.Left;
            }
            else if (toRight <= CropResizeHitThickness)
            {
                horizontal = SelectionGrip.Right;
            }
        }

        var vertical = SelectionGrip.None;
        if (point.X >= rect.Left - CropResizeHitThickness && point.X <= rect.Right + CropResizeHitThickness)
        {
            var toTop = Math.Abs(point.Y - rect.Top);
            var toBottom = Math.Abs(point.Y - rect.Bottom);
            if (toTop <= CropResizeHitThickness && toTop <= toBottom)
            {
                vertical = SelectionGrip.Top;
            }
            else if (toBottom <= CropResizeHitThickness)
            {
                vertical = SelectionGrip.Bottom;
            }
        }

        return (horizontal, vertical) switch
        {
            (SelectionGrip.Left, SelectionGrip.Top) => SelectionGrip.TopLeft,
            (SelectionGrip.Right, SelectionGrip.Top) => SelectionGrip.TopRight,
            (SelectionGrip.Left, SelectionGrip.Bottom) => SelectionGrip.BottomLeft,
            (SelectionGrip.Right, SelectionGrip.Bottom) => SelectionGrip.BottomRight,
            (SelectionGrip.Left, _) => SelectionGrip.Left,
            (SelectionGrip.Right, _) => SelectionGrip.Right,
            (_, SelectionGrip.Top) => SelectionGrip.Top,
            (_, SelectionGrip.Bottom) => SelectionGrip.Bottom,
            _ => rect.Contains(point) ? SelectionGrip.Inside : SelectionGrip.None,
        };
    }

    private static Cursor CursorFor(SelectionGrip grip) => grip switch
    {
        SelectionGrip.Inside => Cursors.SizeAll,
        SelectionGrip.Left or SelectionGrip.Right => Cursors.SizeWE,
        SelectionGrip.Top or SelectionGrip.Bottom => Cursors.SizeNS,
        SelectionGrip.TopLeft or SelectionGrip.BottomRight => Cursors.SizeNWSE,
        SelectionGrip.TopRight or SelectionGrip.BottomLeft => Cursors.SizeNESW,
        _ => Cursors.Cross,
    };

    private static ResizeEdges ToResizeEdges(SelectionGrip grip) => grip switch
    {
        SelectionGrip.Left => ResizeEdges.Left,
        SelectionGrip.Top => ResizeEdges.Top,
        SelectionGrip.Right => ResizeEdges.Right,
        SelectionGrip.Bottom => ResizeEdges.Bottom,
        SelectionGrip.TopLeft => ResizeEdges.Left | ResizeEdges.Top,
        SelectionGrip.TopRight => ResizeEdges.Right | ResizeEdges.Top,
        SelectionGrip.BottomLeft => ResizeEdges.Left | ResizeEdges.Bottom,
        SelectionGrip.BottomRight => ResizeEdges.Right | ResizeEdges.Bottom,
        _ => ResizeEdges.None,
    };

    private void OnConfirmCropClick(object sender, RoutedEventArgs e)
    {
        if (_cropInteraction != CropInteraction.Ready)
        {
            return;
        }

        var selection = _cropSelection;
        ClearCropSelection();
        ApplyCrop(selection);
    }

    private void OnCancelCropClick(object sender, RoutedEventArgs e) => ClearCropSelection();

    private void BeginTextInput(SKPoint point)
    {
        CommitTextInput(selectCommitted: false);
        ClearActiveAnnotation();
        OpenTextEditor(point, initialText: string.Empty, fontSize: _fontSize, color: _color, editingIndex: -1);
    }

    private void BeginEditTextAnnotation(int index)
    {
        if (index < 0 || index >= _annotations.Count)
        {
            return;
        }

        var existing = _annotations[index];
        if (existing.Tool != AnnotationTool.Text || existing.Points.Count == 0)
        {
            return;
        }

        CommitTextInput(selectCommitted: false);
        var origin = new SKPoint(existing.Points[0].X, existing.Points[0].Y);
        var color = AnnotationRenderer.ToSKColor(existing.ColorArgb);
        OpenTextEditor(origin, existing.Text ?? string.Empty, existing.FontSize, color, index);
        CanvasElement.InvalidateVisual();
    }

    private void OpenTextEditor(SKPoint point, string initialText, float fontSize, SKColor color, int editingIndex)
    {
        _textPoint = point;
        _editingTextIndex = editingIndex;
        var availableWidth = Math.Max(40, (Bitmap.Width - point.X) * _zoom);
        var availableHeight = Math.Max(32, (Bitmap.Height - point.Y) * _zoom);
        var editor = new TextBox
        {
            Text = initialText,
            MinWidth = Math.Min(180, availableWidth),
            MaxWidth = availableWidth,
            MaxHeight = availableHeight,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontSize = Math.Max(12, fontSize * _zoom),
            FontFamily = EditorFontFamily,
            Padding = new Thickness(4, 2, 4, 2),
            Foreground = new SolidColorBrush(Color.FromRgb(color.Red, color.Green, color.Blue)),
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x2D, 0x6B, 0xF2)),
            BorderThickness = new Thickness(1),
        };

        Canvas.SetLeft(editor, point.X * _zoom + _offset.X);
        Canvas.SetTop(editor, point.Y * _zoom + _offset.Y);
        editor.KeyDown += OnTextEditorKeyDown;
        editor.LostKeyboardFocus += OnTextEditorLostFocus;

        _textEditor = editor;
        TextOverlay.IsHitTestVisible = true;
        TextOverlay.Children.Add(editor);
        editor.Focus();
        editor.CaretIndex = editor.Text.Length;
    }

    private void OnTextOverlayMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_textEditor is null || !ReferenceEquals(e.OriginalSource, TextOverlay))
        {
            return;
        }

        var hadText = !string.IsNullOrWhiteSpace(_textEditor.Text);
        var position = e.GetPosition(CanvasElement);
        CommitTextInput(selectCommitted: true);
        e.Handled = true;

        if (!hadText && e.ChangedButton == MouseButton.Left && _tool == AnnotationTool.Text)
        {
            var imagePoint = ToImage(position);
            if (IsInsideImage(imagePoint))
            {
                BeginTextInput(imagePoint);
            }
        }
    }

    private void OnTextEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift)
        {
            CommitTextInput(selectCommitted: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelTextInput();
            e.Handled = true;
        }
    }

    private void OnTextEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
        => CommitTextInput(selectCommitted: true);

    private void CommitTextInput(bool selectCommitted = true)
    {
        var editor = _textEditor;
        if (editor is null)
        {
            return;
        }

        var editingIndex = _editingTextIndex;
        _textEditor = null;
        _editingTextIndex = -1;
        editor.KeyDown -= OnTextEditorKeyDown;
        editor.LostKeyboardFocus -= OnTextEditorLostFocus;
        TextOverlay.Children.Remove(editor);
        TextOverlay.IsHitTestVisible = false;

        var text = editor.Text.Trim();
        if (editingIndex >= 0 && editingIndex < _annotations.Count)
        {
            var existing = _annotations[editingIndex];
            if (text.Length == 0)
            {
                PushCurrentSnapshot();
                _annotations.RemoveAt(editingIndex);
                ClearActiveAnnotation();
                MarkDirty();
                UpdateUndoButtons();
            }
            else if (!string.Equals(existing.Text, text, StringComparison.Ordinal))
            {
                PushCurrentSnapshot();
                _annotations[editingIndex] = existing with { Text = text };
                _activeAnnotationIndex = selectCommitted ? editingIndex : -1;
                MarkDirty();
                UpdateUndoButtons();
            }
            else
            {
                _activeAnnotationIndex = selectCommitted ? editingIndex : -1;
            }

            CanvasElement.InvalidateVisual();
            return;
        }

        if (text.Length == 0)
        {
            CanvasElement.InvalidateVisual();
            return;
        }

        AddAnnotation(new Annotation
        {
            Tool = AnnotationTool.Text,
            Points = [_textPoint],
            Text = text,
            ColorArgb = AnnotationRenderer.ToAnnotationArgb(AnnotationTool.Text, _color),
            StrokeWidth = _strokeWidth,
            FontSize = _fontSize,
        });
        _activeAnnotationIndex = selectCommitted ? _annotations.Count - 1 : -1;
        MarkDirty();
        CanvasElement.InvalidateVisual();
    }

    private void CancelTextInput()
    {
        var editor = _textEditor;
        if (editor is null)
        {
            return;
        }

        var editingIndex = _editingTextIndex;
        _textEditor = null;
        _editingTextIndex = -1;
        editor.KeyDown -= OnTextEditorKeyDown;
        editor.LostKeyboardFocus -= OnTextEditorLostFocus;
        TextOverlay.Children.Remove(editor);
        TextOverlay.IsHitTestVisible = false;
        if (editingIndex >= 0 && editingIndex < _annotations.Count)
        {
            _activeAnnotationIndex = editingIndex;
        }

        CanvasElement.InvalidateVisual();
    }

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
        ClearMosaicCache();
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

        ClearMosaicCache();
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

        ClearMosaicCache();
        UpdateUndoButtons();
        MarkDirty();
        _initialZoomApplied = false;
        UpdateStatus();
        FitCanvas(force: true);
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
        CanvasElement?.InvalidateVisual();
    }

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
            else if (TryGetActiveAnnotation(out var active) && active.Tool != AnnotationTool.Mosaic)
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

    private void OnCopyClick(object sender, RoutedEventArgs e) => _ = CopyToClipboardAsync();

    private void OnOpenImageClick(object sender, RoutedEventArgs e)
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
                if (!ClipboardHelper.TrySetImage(source))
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
            AnnotationRenderer.Draw(canvas, annotation, EditorTypeface, ResolveMosaic);
        }

        canvas.Flush();
        return result;
    }

    private void UpdateActionButtons()
    {
        var enabled = _hasImage && !_busy;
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

    public bool HandleEditorKey(KeyEventArgs e)
    {
        if (!_hasImage || _busy)
        {
            return false;
        }

        if (e.OriginalSource is TextBox)
        {
            return false;
        }

        if (e.Key == Key.Enter && _cropInteraction == CropInteraction.Ready)
        {
            OnConfirmCropClick(this, e);
            e.Handled = true;
            return true;
        }

        if (TryGetActiveAnnotation(out _))
        {
            if (e.Key is Key.Delete or Key.Back)
            {
                DeleteActiveAnnotation();
                e.Handled = true;
                return true;
            }

            if (e.Key == Key.Enter)
            {
                ClearActiveAnnotation();
                UpdateCanvasCursor();
                CanvasElement.InvalidateVisual();
                e.Handled = true;
                return true;
            }

            var nudge = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10f : 1f;
            var (dx, dy) = e.Key switch
            {
                Key.Left => (-nudge, 0f),
                Key.Right => (nudge, 0f),
                Key.Up => (0f, -nudge),
                Key.Down => (0f, nudge),
                _ => (0f, 0f),
            };
            if (dx != 0f || dy != 0f)
            {
                NudgeActiveAnnotation(dx, dy);
                e.Handled = true;
                return true;
            }
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            SaveAsRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return true;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key is Key.OemPlus or Key.Add)
        {
            ZoomFromKeyboard(1.25f);
            e.Handled = true;
            return true;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key is Key.OemMinus or Key.Subtract)
        {
            ZoomFromKeyboard(1 / 1.25f);
            e.Handled = true;
            return true;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key is Key.D0 or Key.NumPad0)
        {
            FitCanvas(force: true);
            e.Handled = true;
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.Z:
                    Undo();
                    e.Handled = true;
                    return true;
                case Key.Y:
                    Redo();
                    e.Handled = true;
                    return true;
                case Key.C:
                    _ = CopyToClipboardAsync();
                    e.Handled = true;
                    return true;
                case Key.S:
                    SaveAsRequested?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    return true;
            }
        }

        if (e.Key == Key.Escape)
        {
            EndErase();
            StopPan(releaseCapture: true);
            _draft = null;
            _draftPoints = null;
            ClearActiveAnnotation();
            ClearCropSelection();
            CancelTextInput();
            UpdateCanvasCursor();
            CanvasElement.InvalidateVisual();
            e.Handled = true;
            return true;
        }

        return false;
    }

    private bool TryGetActiveAnnotation(out Annotation annotation)
    {
        if (_activeAnnotationIndex >= 0 && _activeAnnotationIndex < _annotations.Count)
        {
            annotation = _annotations[_activeAnnotationIndex];
            return true;
        }

        annotation = null!;
        _activeAnnotationIndex = -1;
        return false;
    }

    private void ClearActiveAnnotation()
    {
        _activeAnnotationIndex = -1;
        _activeDragHandle = AnnotationHandle.None;
        _dragOriginalAnnotation = null;
        _dragSnapshotPushed = false;
    }

    private void InvalidateMosaicFor(Annotation annotation)
    {
        if (_mosaicCache.Remove(annotation, out var cached))
        {
            cached.Dispose();
        }
    }

    private void BeginAnnotationDrag(Annotation annotation, AnnotationHandle handle, SKPoint imagePoint)
    {
        _activeDragHandle = handle;
        _dragOriginalAnnotation = annotation;
        _dragOriginalBounds = AnnotationRenderer.GetAnnotationBounds(annotation, EditorTypeface);
        _dragStartImagePoint = imagePoint;
        _dragSnapshotPushed = false;
        CanvasElement.Cursor = CursorFor(handle);
        CanvasElement.CaptureMouse();
    }

    private void UpdateAnnotationDrag(Point canvasPoint)
    {
        if (_dragOriginalAnnotation is null || !TryGetActiveAnnotation(out var current))
        {
            return;
        }

        var imagePoint = ToImage(canvasPoint);
        var original = _dragOriginalAnnotation;
        Annotation updated;

        if (_activeDragHandle == AnnotationHandle.Move)
        {
            var dx = imagePoint.X - _dragStartImagePoint.X;
            var dy = imagePoint.Y - _dragStartImagePoint.Y;
            Vector2? shapeMin = AnnotationManipulator.IsLineTool(original.Tool)
                ? null
                : new Vector2(_dragOriginalBounds.Left, _dragOriginalBounds.Top);
            Vector2? shapeMax = AnnotationManipulator.IsLineTool(original.Tool)
                ? null
                : new Vector2(_dragOriginalBounds.Right, _dragOriginalBounds.Bottom);
            updated = AnnotationManipulator.MoveWithin(original, dx, dy, Bitmap.Width, Bitmap.Height, shapeMin, shapeMax);
        }
        else if (AnnotationManipulator.IsLineTool(original.Tool))
        {
            var snapAngle = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            updated = AnnotationManipulator.ResizeEndpoint(
                original,
                _activeDragHandle,
                new Vector2(imagePoint.X, imagePoint.Y),
                Bitmap.Width,
                Bitmap.Height,
                snapAngle);
        }
        else if (AnnotationManipulator.IsBoxTool(original.Tool))
        {
            var dx = imagePoint.X - _dragStartImagePoint.X;
            var dy = imagePoint.Y - _dragStartImagePoint.Y;
            var minSize = original.Tool == AnnotationTool.Mosaic ? 6f : 4f;
            updated = AnnotationManipulator.ResizeBox(
                original,
                _activeDragHandle,
                dx,
                dy,
                Bitmap.Width,
                Bitmap.Height,
                minSize);
        }
        else if (original.Tool == AnnotationTool.Text)
        {
            updated = AnnotationManipulator.ResizeText(
                original,
                _dragOriginalBounds.Width,
                _dragOriginalBounds.Height,
                _activeDragHandle,
                new Vector2(imagePoint.X, imagePoint.Y),
                Bitmap.Width,
                Bitmap.Height);
            _fontSize = updated.FontSize;
        }
        else if (original.Tool == AnnotationTool.Number)
        {
            updated = AnnotationManipulator.ResizeNumber(
                original,
                _activeDragHandle,
                new Vector2(imagePoint.X, imagePoint.Y),
                Bitmap.Width,
                Bitmap.Height);
            _fontSize = updated.FontSize;
        }
        else
        {
            return;
        }

        if (updated.Points.SequenceEqual(current.Points) &&
            MathF.Abs(updated.FontSize - current.FontSize) < 0.001f)
        {
            return;
        }

        if (!_dragSnapshotPushed)
        {
            PushCurrentSnapshot();
            _dragSnapshotPushed = true;
        }

        if (current.Tool == AnnotationTool.Mosaic)
        {
            InvalidateMosaicFor(current);
        }

        _annotations[_activeAnnotationIndex] = updated;
        MarkDirty();
        UpdateUndoButtons();
        CanvasElement.InvalidateVisual();
    }

    private void CompleteAnnotationDrag(Point canvasPoint)
    {
        _activeDragHandle = AnnotationHandle.None;
        _dragOriginalAnnotation = null;
        _dragSnapshotPushed = false;
        if (CanvasElement.IsMouseCaptured)
        {
            CanvasElement.ReleaseMouseCapture();
        }

        UpdateHoverCursor(canvasPoint);
        CanvasElement.InvalidateVisual();
    }

    private void DeleteActiveAnnotation()
    {
        if (!TryGetActiveAnnotation(out var active))
        {
            return;
        }

        PushCurrentSnapshot();
        _annotations.RemoveAt(_activeAnnotationIndex);
        InvalidateMosaicFor(active);
        ClearActiveAnnotation();
        MarkDirty();
        UpdateUndoButtons();
        UpdateCanvasCursor();
        CanvasElement.InvalidateVisual();
    }

    private void NudgeActiveAnnotation(float dx, float dy)
    {
        if (!TryGetActiveAnnotation(out var active))
        {
            return;
        }

        var bounds = AnnotationRenderer.GetAnnotationBounds(active, EditorTypeface);
        Vector2? shapeMin = AnnotationManipulator.IsLineTool(active.Tool)
            ? null
            : new Vector2(bounds.Left, bounds.Top);
        Vector2? shapeMax = AnnotationManipulator.IsLineTool(active.Tool)
            ? null
            : new Vector2(bounds.Right, bounds.Bottom);
        var updated = AnnotationManipulator.MoveWithin(active, dx, dy, Bitmap.Width, Bitmap.Height, shapeMin, shapeMax);

        PushCurrentSnapshot();
        if (active.Tool == AnnotationTool.Mosaic)
        {
            InvalidateMosaicFor(active);
        }

        _annotations[_activeAnnotationIndex] = updated;
        MarkDirty();
        UpdateUndoButtons();
        CanvasElement.InvalidateVisual();
    }

    private void UpdateHoverCursor(Point canvasPoint)
    {
        if (CanSelectExistingAnnotation(_tool))
        {
            if (TryGetActiveAnnotation(out var active))
            {
                var handle = HitTestActiveAnnotation(canvasPoint, active);
                if (handle != AnnotationHandle.None)
                {
                    CanvasElement.Cursor = CursorFor(handle);
                    return;
                }
            }

            if (HitTestSelectableAnnotation(canvasPoint) >= 0)
            {
                CanvasElement.Cursor = Cursors.SizeAll;
                return;
            }
        }

        UpdateCanvasCursor();
    }

    private static bool CanSelectExistingAnnotation(AnnotationTool tool)
        => tool == AnnotationTool.Pan || AnnotationManipulator.SupportsAdjustment(tool);

    private void SelectAndBeginDrag(int index, SKPoint imagePoint, int clickCount)
    {
        _activeAnnotationIndex = index;
        var annotation = _annotations[index];
        if (annotation.Tool == AnnotationTool.Text && clickCount == 2)
        {
            BeginEditTextAnnotation(index);
            return;
        }

        BeginAnnotationDrag(annotation, AnnotationHandle.Move, imagePoint);
        CanvasElement.InvalidateVisual();
    }

    private int HitTestSelectableAnnotation(Point canvasPoint)
    {
        var imagePoint = ToImage(canvasPoint);
        var target = new Vector2(imagePoint.X, imagePoint.Y);
        var tolerance = (float)(AnnotationLineHitThickness / Math.Max(0.05f, _zoom));

        for (var i = _annotations.Count - 1; i >= 0; i--)
        {
            if (i == _editingTextIndex)
            {
                continue;
            }

            var annotation = _annotations[i];
            if (!AnnotationManipulator.SupportsAdjustment(annotation.Tool) || annotation.Points.Count == 0)
            {
                continue;
            }

            bool hit;
            if (annotation.Tool == AnnotationTool.Text)
            {
                var bounds = AnnotationRenderer.MeasureTextBounds(annotation, EditorTypeface);
                bounds.Inflate(tolerance * 0.5f, tolerance * 0.5f);
                hit = bounds.Contains(imagePoint);
            }
            else if (annotation.Tool == AnnotationTool.Number)
            {
                var radius = AnnotationManipulator.GetNumberRadius(annotation.FontSize) + tolerance * 0.5f;
                hit = Vector2.Distance(annotation.Points[0], target) <= radius;
            }
            else if (annotation.Tool == AnnotationTool.Mosaic)
            {
                var rect = AnnotationRenderer.GetRect(annotation);
                hit = rect.Contains(imagePoint);
            }
            else
            {
                hit = StrokeHitTester.HitTest(annotation, target, tolerance);
            }

            if (hit)
            {
                return i;
            }
        }

        return -1;
    }

    private AnnotationHandle HitTestActiveAnnotation(Point canvasPoint, Annotation annotation)
    {
        if (annotation.Points.Count == 0)
        {
            return AnnotationHandle.None;
        }

        if (AnnotationManipulator.IsLineTool(annotation.Tool))
        {
            var start = ToCanvasPoint(annotation.Points[0]);
            var end = ToCanvasPoint(annotation.Points[^1]);
            if (PointDistance(canvasPoint, end) <= AnnotationHandleHitRadius)
            {
                return AnnotationHandle.End;
            }

            if (PointDistance(canvasPoint, start) <= AnnotationHandleHitRadius)
            {
                return AnnotationHandle.Start;
            }

            var lineTolerance = Math.Max(AnnotationLineHitThickness, annotation.StrokeWidth * _zoom / 2.0 + 4.0);
            return DistanceToSegment(start, end, canvasPoint) <= lineTolerance
                ? AnnotationHandle.Move
                : AnnotationHandle.None;
        }

        var bounds = AnnotationRenderer.GetAnnotationBounds(annotation, EditorTypeface);
        var rect = ToCanvasRect(bounds);

        if (AnnotationManipulator.IsScaledTool(annotation.Tool))
        {
            if (PointDistance(canvasPoint, rect.TopLeft) <= AnnotationHandleHitRadius) return AnnotationHandle.TopLeft;
            if (PointDistance(canvasPoint, rect.TopRight) <= AnnotationHandleHitRadius) return AnnotationHandle.TopRight;
            if (PointDistance(canvasPoint, rect.BottomLeft) <= AnnotationHandleHitRadius) return AnnotationHandle.BottomLeft;
            if (PointDistance(canvasPoint, rect.BottomRight) <= AnnotationHandleHitRadius) return AnnotationHandle.BottomRight;
            return rect.Contains(canvasPoint) ? AnnotationHandle.Move : AnnotationHandle.None;
        }

        if (AnnotationManipulator.IsBoxTool(annotation.Tool))
        {
            var horizontal = AnnotationHandle.None;
            if (canvasPoint.Y >= rect.Top - AnnotationHandleHitRadius && canvasPoint.Y <= rect.Bottom + AnnotationHandleHitRadius)
            {
                var toLeft = Math.Abs(canvasPoint.X - rect.Left);
                var toRight = Math.Abs(canvasPoint.X - rect.Right);
                if (toLeft <= AnnotationHandleHitRadius && toLeft <= toRight)
                {
                    horizontal = AnnotationHandle.Left;
                }
                else if (toRight <= AnnotationHandleHitRadius)
                {
                    horizontal = AnnotationHandle.Right;
                }
            }

            var vertical = AnnotationHandle.None;
            if (canvasPoint.X >= rect.Left - AnnotationHandleHitRadius && canvasPoint.X <= rect.Right + AnnotationHandleHitRadius)
            {
                var toTop = Math.Abs(canvasPoint.Y - rect.Top);
                var toBottom = Math.Abs(canvasPoint.Y - rect.Bottom);
                if (toTop <= AnnotationHandleHitRadius && toTop <= toBottom)
                {
                    vertical = AnnotationHandle.Top;
                }
                else if (toBottom <= AnnotationHandleHitRadius)
                {
                    vertical = AnnotationHandle.Bottom;
                }
            }

            var edgeHandle = (horizontal, vertical) switch
            {
                (AnnotationHandle.Left, AnnotationHandle.Top) => AnnotationHandle.TopLeft,
                (AnnotationHandle.Right, AnnotationHandle.Top) => AnnotationHandle.TopRight,
                (AnnotationHandle.Left, AnnotationHandle.Bottom) => AnnotationHandle.BottomLeft,
                (AnnotationHandle.Right, AnnotationHandle.Bottom) => AnnotationHandle.BottomRight,
                (AnnotationHandle.Left, _) => AnnotationHandle.Left,
                (AnnotationHandle.Right, _) => AnnotationHandle.Right,
                (_, AnnotationHandle.Top) => AnnotationHandle.Top,
                (_, AnnotationHandle.Bottom) => AnnotationHandle.Bottom,
                _ => AnnotationHandle.None,
            };

            if (edgeHandle != AnnotationHandle.None)
            {
                return edgeHandle;
            }

            var expanded = rect;
            var pad = Math.Max(4.0, annotation.StrokeWidth * _zoom / 2.0);
            expanded.Inflate(pad, pad);
            return expanded.Contains(canvasPoint) ? AnnotationHandle.Move : AnnotationHandle.None;
        }

        return AnnotationHandle.None;
    }

    private void DrawActiveAnnotationOverlay(
        SKCanvas canvas,
        Annotation annotation,
        bool isActualPixels,
        float scaleX,
        float scaleY)
    {
        if (annotation.Points.Count == 0)
        {
            return;
        }

        var accent = GetAccentColor();
        using var dashEffect = SKPathEffect.CreateDash([4f, 3f], 0f);
        using var outlinePaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            Color = accent,
            PathEffect = dashEffect,
        };
        using var handleFillPaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
            Color = SKColors.White,
        };
        using var handleStrokePaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
            Color = accent,
        };

        SKPoint MapPoint(Vector2 imagePoint)
        {
            if (isActualPixels)
            {
                var snappedX = MathF.Round(_offset.X * scaleX) / scaleX;
                var snappedY = MathF.Round(_offset.Y * scaleY) / scaleY;
                return new SKPoint(snappedX + imagePoint.X / scaleX, snappedY + imagePoint.Y / scaleY);
            }

            return new SKPoint(_offset.X + imagePoint.X * _zoom, _offset.Y + imagePoint.Y * _zoom);
        }

        if (AnnotationManipulator.IsLineTool(annotation.Tool))
        {
            var start = MapPoint(annotation.Points[0]);
            var end = MapPoint(annotation.Points[^1]);
            DrawCircleHandle(canvas, start, 5f, handleFillPaint, handleStrokePaint);
            DrawCircleHandle(canvas, end, 5f, handleFillPaint, handleStrokePaint);
            return;
        }

        var bounds = AnnotationRenderer.GetAnnotationBounds(annotation, EditorTypeface);
        var topLeft = MapPoint(new Vector2(bounds.Left, bounds.Top));
        var bottomRight = MapPoint(new Vector2(bounds.Right, bounds.Bottom));
        var rect = SKRect.Create(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
        canvas.DrawRect(rect, outlinePaint);

        DrawSquareHandle(canvas, rect.Left, rect.Top, handleFillPaint, handleStrokePaint);
        DrawSquareHandle(canvas, rect.Right, rect.Top, handleFillPaint, handleStrokePaint);
        DrawSquareHandle(canvas, rect.Left, rect.Bottom, handleFillPaint, handleStrokePaint);
        DrawSquareHandle(canvas, rect.Right, rect.Bottom, handleFillPaint, handleStrokePaint);

        if (AnnotationManipulator.IsBoxTool(annotation.Tool))
        {
            DrawSquareHandle(canvas, rect.MidX, rect.Top, handleFillPaint, handleStrokePaint);
            DrawSquareHandle(canvas, rect.MidX, rect.Bottom, handleFillPaint, handleStrokePaint);
            DrawSquareHandle(canvas, rect.Left, rect.MidY, handleFillPaint, handleStrokePaint);
            DrawSquareHandle(canvas, rect.Right, rect.MidY, handleFillPaint, handleStrokePaint);
        }
    }

    private static void DrawSquareHandle(SKCanvas canvas, float cx, float cy, SKPaint fill, SKPaint stroke)
    {
        var half = AnnotationHandleVisualSize / 2f;
        var rect = SKRect.Create(cx - half, cy - half, AnnotationHandleVisualSize, AnnotationHandleVisualSize);
        canvas.DrawRoundRect(rect, 2f, 2f, fill);
        canvas.DrawRoundRect(rect, 2f, 2f, stroke);
    }

    private static void DrawCircleHandle(SKCanvas canvas, SKPoint center, float radius, SKPaint fill, SKPaint stroke)
    {
        canvas.DrawCircle(center, radius, fill);
        canvas.DrawCircle(center, radius, stroke);
    }

    private SKColor GetAccentColor()
    {
        if (TryFindResource("AccentBrush") is SolidColorBrush brush)
        {
            var color = brush.Color;
            return new SKColor(color.R, color.G, color.B, color.A);
        }

        return new SKColor(0x2D, 0x6B, 0xF2);
    }

    private Point ToCanvasPoint(Vector2 imagePoint)
        => new(_offset.X + imagePoint.X * _zoom, _offset.Y + imagePoint.Y * _zoom);

    private Rect ToCanvasRect(SKRect imageRect)
        => new(
            _offset.X + imageRect.Left * _zoom,
            _offset.Y + imageRect.Top * _zoom,
            Math.Max(0, imageRect.Width * _zoom),
            Math.Max(0, imageRect.Height * _zoom));

    private static double PointDistance(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static double DistanceToSegment(Point start, Point end, Point point)
    {
        var sx = end.X - start.X;
        var sy = end.Y - start.Y;
        var lenSq = sx * sx + sy * sy;
        if (lenSq <= double.Epsilon)
        {
            return PointDistance(start, point);
        }

        var t = Math.Clamp(((point.X - start.X) * sx + (point.Y - start.Y) * sy) / lenSq, 0.0, 1.0);
        var proj = new Point(start.X + sx * t, start.Y + sy * t);
        return PointDistance(proj, point);
    }

    private static Cursor CursorFor(AnnotationHandle handle) => handle switch
    {
        AnnotationHandle.Move => Cursors.SizeAll,
        AnnotationHandle.Start or AnnotationHandle.End => Cursors.Hand,
        AnnotationHandle.Left or AnnotationHandle.Right => Cursors.SizeWE,
        AnnotationHandle.Top or AnnotationHandle.Bottom => Cursors.SizeNS,
        AnnotationHandle.TopLeft or AnnotationHandle.BottomRight => Cursors.SizeNWSE,
        AnnotationHandle.TopRight or AnnotationHandle.BottomLeft => Cursors.SizeNESW,
        _ => Cursors.Cross,
    };

    private void ClearMosaicCache()
    {
        foreach (var bitmap in _mosaicCache.Values)
        {
            bitmap.Dispose();
        }

        _mosaicCache.Clear();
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



