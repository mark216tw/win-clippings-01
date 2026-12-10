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
    private const float AnnotationPasteOffset = 16f;

    private static Annotation? s_copiedAnnotation;
    private static uint s_copiedAnnotationClipboardSequence;
    private static int s_copiedAnnotationPasteCount;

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

    private void InvalidateBlurFor(Annotation annotation)
    {
        if (_blurCache.Remove(annotation, out var cached))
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
            var minSize = original.Tool == AnnotationTool.Blur ? 6f : 4f;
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

        if (current.Tool == AnnotationTool.Blur)
        {
            InvalidateBlurFor(current);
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
        InvalidateBlurFor(active);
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
        if (active.Tool == AnnotationTool.Blur)
        {
            InvalidateBlurFor(active);
        }

        _annotations[_activeAnnotationIndex] = updated;
        MarkDirty();
        UpdateUndoButtons();
        CanvasElement.InvalidateVisual();
    }

    private static void ClearCopiedAnnotation()
    {
        s_copiedAnnotation = null;
        s_copiedAnnotationClipboardSequence = 0;
        s_copiedAnnotationPasteCount = 0;
    }

    private bool TryCopyActiveAnnotation()
    {
        if (!TryGetActiveAnnotation(out var active))
        {
            return false;
        }

        s_copiedAnnotation = active;
        s_copiedAnnotationClipboardSequence = ClipboardHelper.GetSequenceNumber();
        s_copiedAnnotationPasteCount = 0;
        return true;
    }

    private bool TryCutActiveAnnotation()
    {
        if (!TryCopyActiveAnnotation())
        {
            return false;
        }

        DeleteActiveAnnotation();
        return true;
    }

    private bool TryPasteCopiedAnnotation()
    {
        if (s_copiedAnnotation is null)
        {
            return false;
        }

        if (ClipboardHelper.GetSequenceNumber() != s_copiedAnnotationClipboardSequence)
        {
            ClearCopiedAnnotation();
            return false;
        }

        s_copiedAnnotationPasteCount++;
        var offset = AnnotationPasteOffset * s_copiedAnnotationPasteCount;
        PasteAnnotation(s_copiedAnnotation, offset, offset);
        return true;
    }

    private bool TryDuplicateActiveAnnotation()
    {
        if (!TryGetActiveAnnotation(out var active))
        {
            return false;
        }

        PasteAnnotation(active, AnnotationPasteOffset, AnnotationPasteOffset);
        return true;
    }

    private void PasteAnnotation(Annotation source, float dx, float dy)
    {
        var bounds = AnnotationRenderer.GetAnnotationBounds(source, EditorTypeface);
        Vector2? shapeMin = AnnotationManipulator.IsLineTool(source.Tool)
            ? null
            : new Vector2(bounds.Left, bounds.Top);
        Vector2? shapeMax = AnnotationManipulator.IsLineTool(source.Tool)
            ? null
            : new Vector2(bounds.Right, bounds.Bottom);
        var pasted = AnnotationManipulator.OffsetForPaste(
            source,
            dx,
            dy,
            Bitmap.Width,
            Bitmap.Height,
            shapeMin,
            shapeMax);

        PushCurrentSnapshot();
        if (pasted.Tool == AnnotationTool.Number)
        {
            pasted = pasted with { Number = _nextNumber++ };
        }

        _annotations.Add(pasted);
        _activeAnnotationIndex = _annotations.Count - 1;
        _activeDragHandle = AnnotationHandle.None;
        _dragOriginalAnnotation = null;
        _dragSnapshotPushed = false;
        MarkDirty();
        UpdateUndoButtons();
        UpdateCanvasCursor();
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
        if (annotation.Tool == AnnotationTool.Text)
        {
            SyncFontCombo(annotation.FontFamily);
            SyncBoldToggle(annotation.IsBold);
            if (clickCount == 2)
            {
                BeginEditTextAnnotation(index);
                return;
            }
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
            else if (annotation.Tool == AnnotationTool.Blur)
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
}
