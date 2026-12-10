using System.Numerics;
using Clippings.Core.Models;

namespace Clippings.Core.Editing;

public static class AnnotationManipulator
{
    public const float MinTextFontSize = 8f;
    public const float MaxTextFontSize = 200f;
    public const float MinNumberFontSize = 10f;
    public const float MaxNumberFontSize = 160f;

    public static bool SupportsAdjustment(AnnotationTool tool) => tool is
        AnnotationTool.Line or
        AnnotationTool.Arrow or
        AnnotationTool.Rectangle or
        AnnotationTool.Ellipse or
        AnnotationTool.Blur or
        AnnotationTool.Spotlight or
        AnnotationTool.Text or
        AnnotationTool.Number;

    public static bool IsLineTool(AnnotationTool tool)
        => tool is AnnotationTool.Line or AnnotationTool.Arrow;

    public static bool IsBoxTool(AnnotationTool tool)
        => tool is AnnotationTool.Rectangle or AnnotationTool.Ellipse or AnnotationTool.Blur or AnnotationTool.Spotlight;

    public static bool IsScaledTool(AnnotationTool tool)
        => tool is AnnotationTool.Text or AnnotationTool.Number;

    public static float GetNumberRadius(float fontSize)
        => MathF.Max(11f, fontSize * 0.8f);

    public static Annotation MoveWithin(
        Annotation annotation,
        float dx,
        float dy,
        float boundsWidth,
        float boundsHeight,
        Vector2? shapeMin = null,
        Vector2? shapeMax = null)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        if (annotation.Points.Count == 0)
        {
            return annotation;
        }

        float minX;
        float minY;
        float maxX;
        float maxY;
        if (shapeMin.HasValue && shapeMax.HasValue)
        {
            minX = shapeMin.Value.X;
            minY = shapeMin.Value.Y;
            maxX = shapeMax.Value.X;
            maxY = shapeMax.Value.Y;
        }
        else
        {
            minX = float.MaxValue;
            minY = float.MaxValue;
            maxX = float.MinValue;
            maxY = float.MinValue;
            foreach (var p in annotation.Points)
            {
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }
        }

        var clampedDx = dx;
        var clampedDy = dy;
        if (boundsWidth > 0)
        {
            var minAllowedDx = -minX;
            var maxAllowedDx = boundsWidth - maxX;
            clampedDx = minAllowedDx <= maxAllowedDx
                ? Math.Clamp(dx, minAllowedDx, maxAllowedDx)
                : 0f;
        }

        if (boundsHeight > 0)
        {
            var minAllowedDy = -minY;
            var maxAllowedDy = boundsHeight - maxY;
            clampedDy = minAllowedDy <= maxAllowedDy
                ? Math.Clamp(dy, minAllowedDy, maxAllowedDy)
                : 0f;
        }

        return annotation.Translate(clampedDx, clampedDy);
    }

    public static Annotation OffsetForPaste(
        Annotation annotation,
        float dx,
        float dy,
        float boundsWidth,
        float boundsHeight,
        Vector2? shapeMin = null,
        Vector2? shapeMax = null)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        if (annotation.Points.Count == 0)
        {
            return annotation;
        }

        float minX;
        float minY;
        float maxX;
        float maxY;
        if (shapeMin.HasValue && shapeMax.HasValue)
        {
            minX = shapeMin.Value.X;
            minY = shapeMin.Value.Y;
            maxX = shapeMax.Value.X;
            maxY = shapeMax.Value.Y;
        }
        else
        {
            minX = float.MaxValue;
            minY = float.MaxValue;
            maxX = float.MinValue;
            maxY = float.MinValue;
            foreach (var p in annotation.Points)
            {
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }
        }

        var clampedDx = dx;
        var clampedDy = dy;
        if (boundsWidth > 0)
        {
            var minAllowedDx = -minX;
            var maxAllowedDx = boundsWidth - maxX;
            clampedDx = minAllowedDx <= maxAllowedDx
                ? Math.Clamp(dx, minAllowedDx, maxAllowedDx)
                : minAllowedDx;
        }

        if (boundsHeight > 0)
        {
            var minAllowedDy = -minY;
            var maxAllowedDy = boundsHeight - maxY;
            clampedDy = minAllowedDy <= maxAllowedDy
                ? Math.Clamp(dy, minAllowedDy, maxAllowedDy)
                : minAllowedDy;
        }

        return annotation.Translate(clampedDx, clampedDy);
    }

    public static Annotation ResizeEndpoint(
        Annotation annotation,
        AnnotationHandle handle,
        Vector2 targetPoint,
        float boundsWidth,
        float boundsHeight,
        bool snapAngle = false)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        if (annotation.Points.Count < 2 || handle is not (AnnotationHandle.Start or AnnotationHandle.End))
        {
            return annotation;
        }

        var start = annotation.Points[0];
        var end = annotation.Points[^1];
        var clamped = ClampPoint(targetPoint, boundsWidth, boundsHeight);

        if (handle == AnnotationHandle.Start)
        {
            if (snapAngle)
            {
                clamped = ClampPoint(SnapToAngle(end, clamped), boundsWidth, boundsHeight);
            }

            return annotation with { Points = [clamped, end] };
        }

        if (snapAngle)
        {
            clamped = ClampPoint(SnapToAngle(start, clamped), boundsWidth, boundsHeight);
        }

        return annotation with { Points = [start, clamped] };
    }

    public static Annotation ResizeBox(
        Annotation annotation,
        AnnotationHandle handle,
        float dx,
        float dy,
        float boundsWidth,
        float boundsHeight,
        float minimumSize = 4f)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        if (annotation.Points.Count < 2)
        {
            return annotation;
        }

        var start = annotation.Points[0];
        var end = annotation.Points[^1];
        var left = MathF.Min(start.X, end.X);
        var top = MathF.Min(start.Y, end.Y);
        var right = MathF.Max(start.X, end.X);
        var bottom = MathF.Max(start.Y, end.Y);
        var minSize = MathF.Max(1f, minimumSize);

        var movesLeft = handle is AnnotationHandle.Left or AnnotationHandle.TopLeft or AnnotationHandle.BottomLeft;
        var movesRight = handle is AnnotationHandle.Right or AnnotationHandle.TopRight or AnnotationHandle.BottomRight;
        var movesTop = handle is AnnotationHandle.Top or AnnotationHandle.TopLeft or AnnotationHandle.TopRight;
        var movesBottom = handle is AnnotationHandle.Bottom or AnnotationHandle.BottomLeft or AnnotationHandle.BottomRight;

        if (!movesLeft && !movesRight && !movesTop && !movesBottom)
        {
            return annotation;
        }

        var maxW = MathF.Max(0f, boundsWidth);
        var maxH = MathF.Max(0f, boundsHeight);

        if (movesLeft)
        {
            left = Math.Clamp(left + dx, 0f, MathF.Max(0f, right - minSize));
        }

        if (movesRight)
        {
            right = Math.Clamp(right + dx, MathF.Min(left + minSize, maxW), maxW);
        }

        if (movesTop)
        {
            top = Math.Clamp(top + dy, 0f, MathF.Max(0f, bottom - minSize));
        }

        if (movesBottom)
        {
            bottom = Math.Clamp(bottom + dy, MathF.Min(top + minSize, maxH), maxH);
        }

        return annotation with { Points = [new Vector2(left, top), new Vector2(right, bottom)] };
    }

    public static Annotation ResizeText(
        Annotation annotation,
        float originalWidth,
        float originalHeight,
        AnnotationHandle handle,
        Vector2 currentPoint,
        float boundsWidth,
        float boundsHeight)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        if (annotation.Points.Count == 0 || originalWidth <= 0.5f || originalHeight <= 0.5f)
        {
            return annotation;
        }

        var origin = annotation.Points[0];
        var left = origin.X;
        var top = origin.Y;
        var right = left + originalWidth;
        var bottom = top + originalHeight;

        var clamped = ClampPoint(currentPoint, boundsWidth, boundsHeight);
        var (anchorX, anchorY, signX, signY) = handle switch
        {
            AnnotationHandle.TopLeft => (right, bottom, -1f, -1f),
            AnnotationHandle.TopRight => (left, bottom, 1f, -1f),
            AnnotationHandle.BottomLeft => (right, top, -1f, 1f),
            AnnotationHandle.BottomRight => (left, top, 1f, 1f),
            _ => (0f, 0f, 0f, 0f),
        };

        if (signX == 0f)
        {
            return annotation;
        }

        var targetW = MathF.Max(4f, (clamped.X - anchorX) * signX);
        var targetH = MathF.Max(4f, (clamped.Y - anchorY) * signY);
        var rawScale = MathF.Max(targetW / originalWidth, targetH / originalHeight);
        var newFontSize = Math.Clamp(annotation.FontSize * rawScale, MinTextFontSize, MaxTextFontSize);
        var actualScale = newFontSize / MathF.Max(1f, annotation.FontSize);

        var scaledW = originalWidth * actualScale;
        var scaledH = originalHeight * actualScale;
        var newX = signX > 0 ? anchorX : anchorX - scaledW;
        var newY = signY > 0 ? anchorY : anchorY - scaledH;
        newX = Math.Clamp(newX, 0f, MathF.Max(0f, boundsWidth - scaledW));
        newY = Math.Clamp(newY, 0f, MathF.Max(0f, boundsHeight - scaledH));

        return annotation with
        {
            Points = [new Vector2(newX, newY)],
            FontSize = newFontSize,
        };
    }

    public static Annotation ResizeNumber(
        Annotation annotation,
        AnnotationHandle handle,
        Vector2 currentPoint,
        float boundsWidth,
        float boundsHeight)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        if (annotation.Points.Count == 0)
        {
            return annotation;
        }

        var center = annotation.Points[0];
        var radius = GetNumberRadius(annotation.FontSize);
        var diameter = radius * 2f;
        var left = center.X - radius;
        var top = center.Y - radius;
        var right = center.X + radius;
        var bottom = center.Y + radius;

        var clamped = ClampPoint(currentPoint, boundsWidth, boundsHeight);
        var (anchorX, anchorY, signX, signY) = handle switch
        {
            AnnotationHandle.TopLeft => (right, bottom, -1f, -1f),
            AnnotationHandle.TopRight => (left, bottom, 1f, -1f),
            AnnotationHandle.BottomLeft => (right, top, -1f, 1f),
            AnnotationHandle.BottomRight => (left, top, 1f, 1f),
            _ => (0f, 0f, 0f, 0f),
        };

        if (signX == 0f)
        {
            return annotation;
        }

        var targetW = MathF.Max(8f, (clamped.X - anchorX) * signX);
        var targetH = MathF.Max(8f, (clamped.Y - anchorY) * signY);
        var targetDiameter = MathF.Max(targetW, targetH);
        var rawScale = targetDiameter / MathF.Max(1f, diameter);
        var newFontSize = Math.Clamp(annotation.FontSize * rawScale, MinNumberFontSize, MaxNumberFontSize);
        var newRadius = GetNumberRadius(newFontSize);

        var newCenterX = signX > 0 ? anchorX + newRadius : anchorX - newRadius;
        var newCenterY = signY > 0 ? anchorY + newRadius : anchorY - newRadius;
        newCenterX = Math.Clamp(newCenterX, newRadius, MathF.Max(newRadius, boundsWidth - newRadius));
        newCenterY = Math.Clamp(newCenterY, newRadius, MathF.Max(newRadius, boundsHeight - newRadius));

        return annotation with
        {
            Points = [new Vector2(newCenterX, newCenterY)],
            FontSize = newFontSize,
        };
    }

    public static Vector2 SnapToAngle(Vector2 anchor, Vector2 target, float stepDegrees = 15f)
    {
        var delta = target - anchor;
        var length = delta.Length();
        if (length <= float.Epsilon || stepDegrees <= 0f)
        {
            return target;
        }

        var stepRadians = stepDegrees * MathF.PI / 180f;
        var angle = MathF.Atan2(delta.Y, delta.X);
        var snapped = MathF.Round(angle / stepRadians) * stepRadians;
        return new Vector2(
            anchor.X + length * MathF.Cos(snapped),
            anchor.Y + length * MathF.Sin(snapped));
    }

    private static Vector2 ClampPoint(Vector2 point, float boundsWidth, float boundsHeight)
        => new(
            Math.Clamp(point.X, 0f, MathF.Max(0f, boundsWidth)),
            Math.Clamp(point.Y, 0f, MathF.Max(0f, boundsHeight)));
}
