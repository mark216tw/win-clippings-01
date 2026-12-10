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
            IsFilled = _fillStyleEnabled,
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
        var isBlur = draft.Tool == AnnotationTool.Blur;

        var valid = isStroke
            ? draft.Points.Count > 2
            : isBlur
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
            if (_blurCache.Remove(annotation, out var blurred))
            {
                blurred.Dispose();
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

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            switch (e.Key)
            {
                case Key.S:
                    SaveAsRequested?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    return true;
                case Key.C:
                    _ = CopyToClipboardAsync();
                    e.Handled = true;
                    return true;
            }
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
                    if (TryCopyActiveAnnotation())
                    {
                        e.Handled = true;
                        return true;
                    }

                    _ = CopyToClipboardAsync();
                    e.Handled = true;
                    return true;
                case Key.X:
                    if (TryCutActiveAnnotation())
                    {
                        e.Handled = true;
                        return true;
                    }

                    break;
                case Key.V:
                    if (TryPasteCopiedAnnotation())
                    {
                        e.Handled = true;
                        return true;
                    }

                    break;
                case Key.D:
                    if (TryDuplicateActiveAnnotation())
                    {
                        e.Handled = true;
                        return true;
                    }

                    break;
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

        if (Keyboard.Modifiers == ModifierKeys.None && _textEditor is null)
        {
            if (e.Key == Key.Space)
            {
                if (!e.IsRepeat && _toolBeforeSpacePan is null && _tool != AnnotationTool.Pan)
                {
                    _toolBeforeSpacePan = _tool;
                    ApplyTool(AnnotationTool.Pan);
                }

                e.Handled = true;
                return true;
            }

            AnnotationTool? mappedTool = e.Key switch
            {
                Key.V => AnnotationTool.Pan,
                Key.T => AnnotationTool.Text,
                Key.N => AnnotationTool.Number,
                Key.B => AnnotationTool.Blur,
                Key.S => AnnotationTool.Spotlight,
                Key.L => AnnotationTool.Line,
                Key.A => AnnotationTool.Arrow,
                Key.R => AnnotationTool.Rectangle,
                Key.O => AnnotationTool.Ellipse,
                Key.P => AnnotationTool.Pen,
                Key.H => AnnotationTool.Highlighter,
                Key.E => AnnotationTool.Eraser,
                Key.C => AnnotationTool.Crop,
                _ => null,
            };

            if (mappedTool is { } nextTool)
            {
                ApplyTool(nextTool);
                e.Handled = true;
                return true;
            }
        }

        return false;
    }

    public bool HandleEditorKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Space && _toolBeforeSpacePan is { } previousTool)
        {
            _toolBeforeSpacePan = null;
            StopPan(releaseCapture: true);
            ApplyTool(previousTool);
            e.Handled = true;
            return true;
        }

        return false;
    }
}
