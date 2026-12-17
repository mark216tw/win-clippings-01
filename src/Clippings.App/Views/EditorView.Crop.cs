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
    private void UpdateOverlayLayout()
    {
        if (!_initialized || TextOverlay is null || CropOverlay is null)
        {
            return;
        }

        TextOverlay.Clip = new RectangleGeometry(GetImageCanvasRect());
        RenderCropSelection();
        UpdateImageNavigationVisibility();
    }

    private void UpdateImageNavigationVisibility()
    {
        if (!_initialized || PreviousImageButton is null || NextImageButton is null)
        {
            return;
        }

        var visible = _hasImage && _tool != AnnotationTool.Crop;
        PreviousImageButton.Visibility = visible && _canNavigatePrevious
            ? Visibility.Visible
            : Visibility.Collapsed;
        NextImageButton.Visibility = visible && _canNavigateNext
            ? Visibility.Visible
            : Visibility.Collapsed;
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
}
