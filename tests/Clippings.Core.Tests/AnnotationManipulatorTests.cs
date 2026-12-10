using System.Numerics;
using Clippings.Core.Editing;
using Clippings.Core.Models;

namespace Clippings.Core.Tests;

public class AnnotationManipulatorTests
{
    [Theory]
    [InlineData(AnnotationTool.Line, true)]
    [InlineData(AnnotationTool.Arrow, true)]
    [InlineData(AnnotationTool.Rectangle, true)]
    [InlineData(AnnotationTool.Ellipse, true)]
    [InlineData(AnnotationTool.Blur, true)]
    [InlineData(AnnotationTool.Spotlight, true)]
    [InlineData(AnnotationTool.Text, true)]
    [InlineData(AnnotationTool.Number, true)]
    [InlineData(AnnotationTool.Pen, false)]
    [InlineData(AnnotationTool.Highlighter, false)]
    [InlineData(AnnotationTool.Pan, false)]
    [InlineData(AnnotationTool.Crop, false)]
    [InlineData(AnnotationTool.Eraser, false)]
    public void SupportsAdjustment_MatchesExpectedTools(AnnotationTool tool, bool expected)
    {
        Assert.Equal(expected, AnnotationManipulator.SupportsAdjustment(tool));
    }

    [Fact]
    public void MoveWithin_ClampsLineInsideImageBounds()
    {
        var line = new Annotation
        {
            Tool = AnnotationTool.Line,
            Points = [new Vector2(20, 30), new Vector2(80, 70)],
        };

        var moved = AnnotationManipulator.MoveWithin(line, 50, 50, boundsWidth: 100, boundsHeight: 100);

        Assert.Equal(new Vector2(40, 60), moved.Points[0]);
        Assert.Equal(new Vector2(100, 100), moved.Points[1]);
    }

    [Fact]
    public void ResizeEndpoint_MovesStartAndEndAndClamps()
    {
        var arrow = new Annotation
        {
            Tool = AnnotationTool.Arrow,
            Points = [new Vector2(10, 20), new Vector2(60, 80)],
        };

        var resizedEnd = AnnotationManipulator.ResizeEndpoint(arrow, AnnotationHandle.End, new Vector2(150, 90), 100, 100);
        Assert.Equal(new Vector2(10, 20), resizedEnd.Points[0]);
        Assert.Equal(new Vector2(100, 90), resizedEnd.Points[1]);

        var resizedStart = AnnotationManipulator.ResizeEndpoint(arrow, AnnotationHandle.Start, new Vector2(-10, 5), 100, 100);
        Assert.Equal(new Vector2(0, 5), resizedStart.Points[0]);
        Assert.Equal(new Vector2(60, 80), resizedStart.Points[1]);
    }

    [Fact]
    public void ResizeEndpoint_SnapsAngleToFifteenDegreeStep()
    {
        var line = new Annotation
        {
            Tool = AnnotationTool.Line,
            Points = [new Vector2(50, 50), new Vector2(90, 50)],
        };

        var snapped = AnnotationManipulator.ResizeEndpoint(
            line,
            AnnotationHandle.End,
            new Vector2(90, 52),
            boundsWidth: 200,
            boundsHeight: 200,
            snapAngle: true);

        Assert.Equal(50f, snapped.Points[1].Y, precision: 3);
        Assert.True(snapped.Points[1].X > 89f);
    }

    [Fact]
    public void ResizeBox_AdjustsEdgesWithMinimumSizeAndClamping()
    {
        var rect = new Annotation
        {
            Tool = AnnotationTool.Rectangle,
            Points = [new Vector2(100, 80), new Vector2(40, 20)],
        };

        var resized = AnnotationManipulator.ResizeBox(
            rect,
            AnnotationHandle.TopLeft,
            dx: 200,
            dy: -50,
            boundsWidth: 200,
            boundsHeight: 200,
            minimumSize: 10f);

        Assert.Equal(new Vector2(90, 0), resized.Points[0]);
        Assert.Equal(new Vector2(100, 80), resized.Points[1]);
    }

    [Fact]
    public void ResizeText_BottomRightDoublesFontSizeAndKeepsOrigin()
    {
        var text = new Annotation
        {
            Tool = AnnotationTool.Text,
            Points = [new Vector2(20, 30)],
            FontSize = 24f,
            Text = "測試",
        };

        var resized = AnnotationManipulator.ResizeText(
            text,
            originalWidth: 60f,
            originalHeight: 30f,
            AnnotationHandle.BottomRight,
            new Vector2(140, 90),
            boundsWidth: 400f,
            boundsHeight: 400f);

        Assert.Equal(48f, resized.FontSize, precision: 2);
        Assert.Equal(20f, resized.Points[0].X, precision: 2);
        Assert.Equal(30f, resized.Points[0].Y, precision: 2);
    }

    [Fact]
    public void ResizeText_TopLeftAnchorsBottomRightCorner()
    {
        var text = new Annotation
        {
            Tool = AnnotationTool.Text,
            Points = [new Vector2(100, 100)],
            FontSize = 20f,
            Text = "ABC",
        };

        // Original bounds: (100, 100) to (160, 130). Dragging TopLeft to (40, 70) doubles width/height.
        var resized = AnnotationManipulator.ResizeText(
            text,
            originalWidth: 60f,
            originalHeight: 30f,
            AnnotationHandle.TopLeft,
            new Vector2(40, 70),
            boundsWidth: 400f,
            boundsHeight: 400f);

        Assert.Equal(40f, resized.FontSize, precision: 2);
        Assert.Equal(40f, resized.Points[0].X, precision: 2);
        Assert.Equal(70f, resized.Points[0].Y, precision: 2);
    }

    [Fact]
    public void ResizeNumber_ScalesFontSizeAndClampsBounds()
    {
        var number = new Annotation
        {
            Tool = AnnotationTool.Number,
            Points = [new Vector2(100, 100)],
            FontSize = 20f,
            Number = 1,
        };

        var radius = AnnotationManipulator.GetNumberRadius(20f);
        var resized = AnnotationManipulator.ResizeNumber(
            number,
            AnnotationHandle.BottomRight,
            new Vector2(100 - radius + radius * 4f, 100 - radius + radius * 4f),
            boundsWidth: 400f,
            boundsHeight: 400f);

        Assert.Equal(40f, resized.FontSize, precision: 2);
        var expectedRadius = AnnotationManipulator.GetNumberRadius(40f);
        Assert.Equal(100f - radius + expectedRadius, resized.Points[0].X, precision: 2);
        Assert.Equal(100f - radius + expectedRadius, resized.Points[0].Y, precision: 2);
    }

    [Fact]
    public void OffsetForPaste_OffsetsWithinBoundsAndReturnsDistinctInstance()
    {
        var rect = new Annotation
        {
            Tool = AnnotationTool.Rectangle,
            Points = [new Vector2(20, 30), new Vector2(120, 90)],
        };

        var pasted = AnnotationManipulator.OffsetForPaste(
            rect,
            dx: 16f,
            dy: 16f,
            boundsWidth: 400f,
            boundsHeight: 300f);

        Assert.NotSame(rect, pasted);
        Assert.Equal(new Vector2(36, 46), pasted.Points[0]);
        Assert.Equal(new Vector2(136, 106), pasted.Points[1]);
    }

    [Fact]
    public void OffsetForPaste_ClampsOversizedShapeIntoSmallerCanvas()
    {
        var rect = new Annotation
        {
            Tool = AnnotationTool.Rectangle,
            Points = [new Vector2(300, 250), new Vector2(600, 500)],
        };

        var pasted = AnnotationManipulator.OffsetForPaste(
            rect,
            dx: 16f,
            dy: 16f,
            boundsWidth: 200f,
            boundsHeight: 150f);

        Assert.Equal(new Vector2(0, 0), pasted.Points[0]);
        Assert.Equal(new Vector2(300, 250), pasted.Points[1]);
    }
}
