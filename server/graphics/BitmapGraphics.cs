#nullable enable
using Maps.Utilities;
using SkiaSharp;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace Maps.Graphics {
  // AbstractGraphics implementation backed by SkiaSharp.
  // Replaces the GDI+-based implementation for cross-platform Linux support.
  internal sealed class BitmapGraphics : AbstractGraphics {
    private readonly SKCanvas _canvas;
    private bool _disposed;

    // Reused paint objects to avoid per-call allocations.
    private readonly SKPaint _fillPaint = new SKPaint { IsAntialias = true };
    private readonly SKPaint _strokePaint = new SKPaint { IsAntialias = true, IsStroke = true };

    public BitmapGraphics(SKCanvas canvas) { _canvas = canvas; }

    // Kept for API compatibility; SkiaSharp doesn't expose GDI Graphics.
    public System.Drawing.Graphics? Graphics => null;

    public bool SupportsWingdings => false;

    // SkiaSharp antialiasing is controlled per-paint, not globally.
    // Store the mode so callers can read it back.
    private SmoothingMode _smoothingMode = SmoothingMode.AntiAlias;
    public SmoothingMode SmoothingMode {
      get => _smoothingMode;
      set {
        _smoothingMode = value;
        bool aa = value != SmoothingMode.None && value != SmoothingMode.HighSpeed;
        _fillPaint.IsAntialias = aa;
        _strokePaint.IsAntialias = aa;
      }
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static SKColor ToSK(Color c) => new SKColor(c.R, c.G, c.B, c.A);

    private void ApplyBrush(AbstractBrush brush) {
      _fillPaint.Color = ToSK(brush.Color);
      _fillPaint.Shader = null;
    }

    // Thinner lines would fade out instead of staying visible when zoomed out.
    private const float MinPenPixels = 1;

    private void ApplyPen(AbstractPen pen) {
      _strokePaint.Color = ToSK(pen.Color);
      SKMatrix m = _canvas.TotalMatrix;
      float scale = MathF.Sqrt(MathF.Abs(m.ScaleX * m.ScaleY - m.SkewX * m.SkewY));
      float width = Math.Max(pen.Width, MinPenPixels / scale);
      _strokePaint.StrokeWidth = width;
      _strokePaint.PathEffect = null;

      switch (pen.DashStyle) {
        case DashStyle.Dot:
          _strokePaint.PathEffect = SKPathEffect.CreateDash(
              new[] { width, width }, 0);
          break;
        case DashStyle.Dash:
          _strokePaint.PathEffect = SKPathEffect.CreateDash(
              new[] { width * 2, width }, 0);
          break;
        case DashStyle.DashDot:
          _strokePaint.PathEffect = SKPathEffect.CreateDash(
              new[] { width * 2, width, width, width }, 0);
          break;
        case DashStyle.DashDotDot:
          _strokePaint.PathEffect = SKPathEffect.CreateDash(
              new[] { width * 2, width, width, width, width, width }, 0);
          break;
        case DashStyle.Custom when pen.CustomDashPattern != null:
          _strokePaint.PathEffect = SKPathEffect.CreateDash(
              pen.CustomDashPattern.Select(f => f * width).ToArray(), 0);
          break;
      }
    }

    private static SKPath ToSKPath(AbstractPath path) {
      var skPath = new SKPath { FillType = SKPathFillType.Winding };
      PointF[] points = path.Points;
      for (int i = 0; i < points.Length; ++i) {
        PathPointType type = (PathPointType)path.Types[i];
        switch (type & PathPointType.PathTypeMask) {
          case PathPointType.Start:
            skPath.MoveTo(points[i].X, points[i].Y);
            break;
          case PathPointType.Line:
            skPath.LineTo(points[i].X, points[i].Y);
            break;
          case PathPointType.Bezier:
            skPath.CubicTo(points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y, points[i + 2].X, points[i + 2].Y);
            i += 2;
            type = (PathPointType)path.Types[i];
            break;
        }
        if (type.HasFlag(PathPointType.CloseSubpath))
          skPath.Close();
      }
      return skPath;
    }

    private static SKFont CreateFont(AbstractFont font, string text) {
      return new SKFont(Fonts.Typeface(font, text), font.Size) {
        Edging = SKFontEdging.Antialias,
        Hinting = SKFontHinting.Normal,
        LinearMetrics = true,  // don't snap glyph advances to pixel boundaries
        Subpixel = true,
      };
    }

    // ── Transforms ───────────────────────────────────────────────────────

    public void ScaleTransform(float scaleXY) => _canvas.Scale(scaleXY, scaleXY);
    public void ScaleTransform(float sx, float sy) => _canvas.Scale(sx, sy);
    public void TranslateTransform(float dx, float dy) => _canvas.Translate(dx, dy);
    public void RotateTransform(float angle) => _canvas.RotateDegrees(angle);

    public void MultiplyTransform(AbstractMatrix m) {
      var skm = m.ToSKMatrix();
      _canvas.Concat(ref skm);
    }

    // ── Clipping ─────────────────────────────────────────────────────────

    public void IntersectClip(AbstractPath path) {
      using var skPath = ToSKPath(path);
      _canvas.ClipPath(skPath, SKClipOperation.Intersect, antialias: true);
    }

    public void IntersectClip(RectangleF rect) =>
        _canvas.ClipRect(new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom),
            SKClipOperation.Intersect, antialias: true);

    // ── Lines ────────────────────────────────────────────────────────────

    public void DrawLine(AbstractPen pen, float x1, float y1, float x2, float y2) {
      ApplyPen(pen);
      _canvas.DrawLine(x1, y1, x2, y2, _strokePaint);
    }

    public void DrawLine(AbstractPen pen, PointF pt1, PointF pt2) {
      ApplyPen(pen);
      _canvas.DrawLine(pt1.X, pt1.Y, pt2.X, pt2.Y, _strokePaint);
    }

    public void DrawLines(AbstractPen pen, PointF[] points) {
      if (points.Length < 2) return;
      ApplyPen(pen);
      using var path = new SKPath();
      path.MoveTo(points[0].X, points[0].Y);
      for (int i = 1; i < points.Length; i++)
        path.LineTo(points[i].X, points[i].Y);
      _canvas.DrawPath(path, _strokePaint);
    }

    // ── Paths ────────────────────────────────────────────────────────────

    public void DrawPath(AbstractPen pen, AbstractPath path) {
      ApplyPen(pen);
      using var skPath = ToSKPath(path);
      _canvas.DrawPath(skPath, _strokePaint);
    }

    public void DrawPath(AbstractBrush brush, AbstractPath path) {
      ApplyBrush(brush);
      using var skPath = ToSKPath(path);
      _canvas.DrawPath(skPath, _fillPaint);
    }

    // ── Curves ───────────────────────────────────────────────────────────

    public void DrawCurve(AbstractPen pen, PointF[] points, float tension = 0.5f) {
      if (points.Length < 2) return;
      ApplyPen(pen);
      using var path = CardinalSpline(points, tension, closed: false);
      _canvas.DrawPath(path, _strokePaint);
    }

    public void DrawClosedCurve(AbstractPen pen, PointF[] points, float tension = 0.5f) {
      if (points.Length < 2) return;
      ApplyPen(pen);
      using var path = CardinalSpline(points, tension, closed: true);
      _canvas.DrawPath(path, _strokePaint);
    }

    public void DrawClosedCurve(AbstractBrush brush, PointF[] points, float tension = 0.5f) {
      if (points.Length < 2) return;
      ApplyBrush(brush);
      using var path = CardinalSpline(points, tension, closed: true);
      _canvas.DrawPath(path, _fillPaint);
    }

    // Cardinal spline as cubic Bezier segments, matching GDI+'s DrawCurve and DrawClosedCurve.
    private static SKPath CardinalSpline(PointF[] points, float tension, bool closed) {
      int n = points.Length;
      PointF Point(int i) => closed ? points[(i + n) % n] : points[Math.Clamp(i, 0, n - 1)];

      var path = new SKPath { FillType = SKPathFillType.Winding };
      path.MoveTo(points[0].X, points[0].Y);
      for (int i = 0; i < (closed ? n : n - 1); ++i) {
        PointF before = Point(i - 1), start = Point(i), end = Point(i + 1), after = Point(i + 2);
        path.CubicTo(
            start.X + (end.X - before.X) * tension / 3, start.Y + (end.Y - before.Y) * tension / 3,
            end.X - (after.X - start.X) * tension / 3, end.Y - (after.Y - start.Y) * tension / 3,
            end.X, end.Y);
      }
      if (closed)
        path.Close();
      return path;
    }

    // ── Rectangles ───────────────────────────────────────────────────────

    public void DrawRectangle(AbstractPen pen, float x, float y, float width, float height) {
      ApplyPen(pen);
      _canvas.DrawRect(x, y, width, height, _strokePaint);
    }

    public void DrawRectangle(AbstractPen pen, RectangleF rect) {
      ApplyPen(pen);
      _canvas.DrawRect(new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom), _strokePaint);
    }

    public void DrawRectangle(AbstractBrush brush, float x, float y, float width, float height) {
      ApplyBrush(brush);
      _canvas.DrawRect(x, y, width, height, _fillPaint);
    }

    public void DrawRectangle(AbstractBrush brush, RectangleF rect) {
      ApplyBrush(brush);
      _canvas.DrawRect(new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom), _fillPaint);
    }

    // ── Ellipses / Arcs ──────────────────────────────────────────────────

    public void DrawEllipse(AbstractPen pen, float x, float y, float width, float height) {
      ApplyPen(pen);
      _canvas.DrawOval(x + width / 2, y + height / 2, width / 2, height / 2, _strokePaint);
    }

    public void DrawEllipse(AbstractBrush brush, float x, float y, float width, float height) {
      ApplyBrush(brush);
      _canvas.DrawOval(x + width / 2, y + height / 2, width / 2, height / 2, _fillPaint);
    }

    public void DrawEllipse(AbstractPen pen, AbstractBrush brush, float x, float y, float width, float height) {
      var oval = new SKRect(x, y, x + width, y + height);
      ApplyBrush(brush);
      _canvas.DrawOval(oval, _fillPaint);
      ApplyPen(pen);
      _canvas.DrawOval(oval, _strokePaint);
    }

    public void DrawArc(AbstractPen pen, float x, float y, float width, float height, float startAngle, float sweepAngle) {
      ApplyPen(pen);
      using var path = new SKPath();
      path.ArcTo(new SKRect(x, y, x + width, y + height), startAngle, sweepAngle, true);
      _canvas.DrawPath(path, _strokePaint);
    }

    // ── Images ───────────────────────────────────────────────────────────

    private static readonly SKSamplingOptions s_smooth = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

    public void DrawImage(AbstractImage image, float x, float y, float width, float height) =>
        DrawImageAlpha(1, image, new RectangleF(x, y, width, height));

    public void DrawImageAlpha(float alpha, AbstractImage image, RectangleF targetRect) {
      if (alpha <= 0) return;
      var dest = new SKRect(targetRect.Left, targetRect.Top, targetRect.Right, targetRect.Bottom);
      using var paint = new SKPaint {
        IsAntialias = true,
        Color = new SKColor(255, 255, 255, (byte)(Math.Clamp(alpha, 0f, 1f) * 255))
      };
      _canvas.DrawImage(image.SKImage, dest, s_smooth, paint);
    }

    // ── Text ─────────────────────────────────────────────────────────────

    public SizeF MeasureString(string text, AbstractFont font) {
      using var skFont = CreateFont(font, text);
      float width = skFont.MeasureText(text);
      skFont.GetFontMetrics(out var metrics);
      float height = metrics.Descent - metrics.Ascent;
      return new SizeF(width, height);
    }

    public void DrawString(string s, AbstractFont font, AbstractBrush brush, float x, float y, StringAlignment alignment, AbstractPen? pen = null) {
      ApplyBrush(brush);
      if (pen != null) {
        ApplyPen(pen);
        using var path = TextPath(s, font, x, y, alignment);
        _canvas.DrawPath(path, _strokePaint);
        _canvas.DrawPath(path, _fillPaint);
        return;
      }
      using var skFont = CreateFont(font, s);
      SKPoint origin = TextOrigin(skFont, s, x, y, alignment);
      _canvas.DrawText(s, origin.X, origin.Y, skFont, _fillPaint);
    }

    internal static SKPath TextPath(string s, AbstractFont font, float x, float y, StringAlignment alignment) {
      using var skFont = CreateFont(font, s);
      return skFont.GetTextPath(s, TextOrigin(skFont, s, x, y, alignment));
    }

    // Baseline start point that places the text at x, y with the given alignment.
    private static SKPoint TextOrigin(SKFont font, string s, float x, float y, StringAlignment alignment) {
      font.GetFontMetrics(out var metrics);
      float width = font.MeasureText(s);
      float top = y - metrics.Ascent;
      float middle = y - (metrics.Descent + metrics.Ascent) / 2;
      return alignment switch {
        StringAlignment.Centered => new SKPoint(x - width / 2, middle),
        StringAlignment.TopLeft => new SKPoint(x, top),
        StringAlignment.TopCenter => new SKPoint(x - width / 2, top),
        StringAlignment.TopRight => new SKPoint(x - width, top),
        StringAlignment.CenterLeft => new SKPoint(x, middle),
        _ => new SKPoint(x, y),
      };
    }

    // ── State save/restore ───────────────────────────────────────────────

    public AbstractGraphicsState Save() {
      int count = _canvas.Save();
      return new CanvasState(this, count);
    }

    public void Restore(AbstractGraphicsState state) {
      if (state is CanvasState cs)
        _canvas.RestoreToCount(cs.SaveCount);
    }

    private sealed class CanvasState : AbstractGraphicsState {
      public readonly int SaveCount;
      public CanvasState(AbstractGraphics g, int count) : base(g) { SaveCount = count; }
    }

    // ── Disposal ─────────────────────────────────────────────────────────

    public void Dispose() {
      if (_disposed) return;
      _fillPaint.Dispose();
      _strokePaint.Dispose();
      _disposed = true;
    }
  }
}
