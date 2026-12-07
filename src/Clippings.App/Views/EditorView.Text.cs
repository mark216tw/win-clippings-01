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
    private void BeginTextInput(SKPoint point)
    {
        CommitTextInput(selectCommitted: false);
        ClearActiveAnnotation();
        OpenTextEditor(point, initialText: string.Empty, fontSize: _fontSize, fontFamily: _fontFamilyName, isBold: _fontBold, color: _color, editingIndex: -1);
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
        var fontFamily = string.IsNullOrWhiteSpace(existing.FontFamily) ? _fontFamilyName : existing.FontFamily;
        SyncFontCombo(fontFamily);
        SyncBoldToggle(existing.IsBold);
        OpenTextEditor(origin, existing.Text ?? string.Empty, existing.FontSize, fontFamily, existing.IsBold, color, index);
        CanvasElement.InvalidateVisual();
    }

    private void OpenTextEditor(SKPoint point, string initialText, float fontSize, string fontFamily, bool isBold, SKColor color, int editingIndex)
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
            FontFamily = new FontFamily(fontFamily),
            FontWeight = isBold ? FontWeights.Bold : FontWeights.Normal,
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
            else if (!string.Equals(existing.Text, text, StringComparison.Ordinal) ||
                     !string.Equals(existing.FontFamily, _fontFamilyName, StringComparison.OrdinalIgnoreCase) ||
                     existing.IsBold != _fontBold)
            {
                PushCurrentSnapshot();
                _annotations[editingIndex] = existing with
                {
                    Text = text,
                    FontFamily = _fontFamilyName,
                    IsBold = _fontBold,
                };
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
            FontFamily = _fontFamilyName,
            IsBold = _fontBold,
            HasTextBackdrop = _fillStyleEnabled,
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
}
