using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace OnTopReplica.Theming {

    /// <summary>Vector glyphs drawn in code, so they stay crisp at any DPI and follow the theme.</summary>
    enum FluentGlyph {
        None,
        More,
        Refresh,
        Stop,
        Check,
        Window,
        Search,
        Pin,
        PinFilled,
        Close,
        Coffee
    }

    /// <summary>
    /// Windows 11 (Fluent) look for the code-built views: colour tokens, rounded shapes,
    /// vector glyphs and the small illustrations of the setup view.
    /// </summary>
    static class Fluent {

        #region Tokens

        //Point-sized fonts are DPI independent, so they can be shared by every owner-drawn control.
        public static readonly Font TitleFont = new Font("Segoe UI Semibold", 10.5f);
        public static readonly Font CaptionFont = new Font("Segoe UI", 8.75f);
        public static readonly Font SmallFont = new Font("Segoe UI", 8.25f);

        public static Color CardBackground { get { return ThemeManager.IsDark ? Color.FromArgb(43, 43, 43) : Color.FromArgb(251, 251, 251); } }
        public static Color CardBorder { get { return ThemeManager.IsDark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(226, 226, 226); } }
        public static Color SecondaryText { get { return ThemeManager.IsDark ? Color.FromArgb(200, 200, 200) : Color.FromArgb(96, 96, 96); } }
        public static Color TertiaryText { get { return ThemeManager.IsDark ? Color.FromArgb(150, 150, 150) : Color.FromArgb(128, 128, 128); } }
        public static Color ErrorText { get { return ThemeManager.IsDark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28); } }

        /// <summary>Accent that stays readable as text or strokes on the current background.</summary>
        public static Color AccentStrong { get { return ThemeManager.IsDark ? Color.FromArgb(96, 205, 255) : Color.FromArgb(0, 95, 184); } }

        /// <summary>Translucent fill laid over a surface on hover (or stronger, when pressed or selected).</summary>
        public static Color Overlay(int strength) {
            //strength: 1 = hover, 2 = pressed/selected
            return ThemeManager.IsDark
                ? Color.FromArgb(strength == 1 ? 15 : 24, 255, 255, 255)
                : Color.FromArgb(strength == 1 ? 10 : 16, 0, 0, 0);
        }

        public static Color Mix(Color a, Color b, float t) {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        #endregion

        #region Shapes

        public static GraphicsPath RoundRect(RectangleF r, float radius) {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, Color color, RectangleF r, float radius) {
            using (var path = RoundRect(r, radius))
            using (var brush = new SolidBrush(color))
                g.FillPath(brush, path);
        }

        public static void StrokeRound(Graphics g, Color color, float width, RectangleF r, float radius) {
            var inset = RectangleF.Inflate(r, -width / 2f, -width / 2f);
            using (var path = RoundRect(inset, Math.Max(0, radius - width / 2f)))
            using (var pen = new Pen(color, width))
                g.DrawPath(pen, path);
        }

        #endregion

        #region Glyphs

        /// <summary>Draws a glyph centred in the given box (designed on a 16×16 grid).</summary>
        public static void DrawGlyph(Graphics g, FluentGlyph glyph, RectangleF box, Color color) {
            if (glyph == FluentGlyph.None)
                return;

            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Math.Min(box.Width, box.Height) / 16f;
            g.TranslateTransform(box.X + (box.Width - 16 * s) / 2f, box.Y + (box.Height - 16 * s) / 2f);
            g.ScaleTransform(s, s);

            using (var brush = new SolidBrush(color))
            using (var pen = new Pen(color, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                switch (glyph) {
                    case FluentGlyph.More:
                        foreach (var x in new[] { 3f, 8f, 13f })
                            g.FillEllipse(brush, x - 1.2f, 8f - 1.2f, 2.4f, 2.4f);
                        break;

                    case FluentGlyph.Refresh:
                        g.DrawArc(pen, 2.5f, 2.5f, 11f, 11f, -60, 290);
                        //Arrow head at the end of the arc (top right)
                        g.DrawLines(pen, new[] { new PointF(13.6f, 1.8f), new PointF(13.6f, 5.4f), new PointF(10f, 5.4f) });
                        break;

                    case FluentGlyph.Stop:
                        FillRound(g, color, new RectangleF(3.5f, 3.5f, 9f, 9f), 1.6f);
                        break;

                    case FluentGlyph.Check:
                        pen.Width = 1.8f;
                        g.DrawLines(pen, new[] { new PointF(3.5f, 8.4f), new PointF(6.6f, 11.3f), new PointF(12.6f, 4.8f) });
                        break;

                    case FluentGlyph.Window:
                        using (var path = RoundRect(new RectangleF(1.5f, 2.5f, 13f, 11f), 2f))
                            g.DrawPath(pen, path);
                        g.DrawLine(pen, 1.8f, 5.6f, 14.2f, 5.6f);
                        break;

                    case FluentGlyph.Search:
                        g.DrawEllipse(pen, 2.5f, 2.5f, 8.5f, 8.5f);
                        g.DrawLine(pen, 9.9f, 9.9f, 13.6f, 13.6f);
                        break;

                    case FluentGlyph.Pin:
                    case FluentGlyph.PinFilled:
                        //Push pin: head bar, tapered body with a flared collar, needle
                        var body = new[] {
                            new PointF(6.2f, 2.4f), new PointF(9.8f, 2.4f), new PointF(9.8f, 6.6f),
                            new PointF(12f, 9.2f), new PointF(4f, 9.2f), new PointF(6.2f, 6.6f)
                        };
                        if (glyph == FluentGlyph.PinFilled)
                            g.FillPolygon(brush, body);
                        g.DrawPolygon(pen, body);
                        g.DrawLine(pen, 4.8f, 2.4f, 11.2f, 2.4f);
                        g.DrawLine(pen, 8f, 9.2f, 8f, 14.4f);
                        break;

                    case FluentGlyph.Close:
                        g.DrawLine(pen, 4f, 4f, 12f, 12f);
                        g.DrawLine(pen, 12f, 4f, 4f, 12f);
                        break;

                    case FluentGlyph.Coffee:
                        g.DrawArc(pen, 8.5f, 6f, 5.5f, 4.5f, -90f, 180f);
                        using (var cup = RoundRect(new RectangleF(2.5f, 5.5f, 8.75f, 6.25f), 2f))
                            g.DrawPath(pen, cup);
                        g.DrawLine(pen, 2f, 14f, 11.75f, 14f);
                        g.DrawLine(pen, 5f, 1.65f, 5f, 3.25f);
                        g.DrawLine(pen, 8.5f, 1.65f, 8.5f, 3.25f);
                        break;
                }
            }
            g.Restore(state);
        }

        #endregion

        #region Illustrations

        /// <summary>A TV glowing with a playing video, with sound waves: "show it on the TV".</summary>
        public static void DrawTvArt(Graphics g, RectangleF box, bool enabled) {
            var state = BeginArt(g, box, 96, 56, out float _);

            Color top = enabled ? Color.FromArgb(0, 120, 212) : Gray(0.55f);
            Color bottom = enabled ? Color.FromArgb(76, 194, 255) : Gray(0.7f);
            Color frame = ThemeManager.IsDark ? Color.FromArgb(24, 24, 24) : Color.FromArgb(60, 60, 60);

            var body = new RectangleF(16, 3, 60, 38);
            FillRound(g, frame, body, 5);
            var screen = RectangleF.Inflate(body, -3, -3);
            using (var path = RoundRect(screen, 3))
            using (var brush = new LinearGradientBrush(screen, top, bottom, 35f))
                g.FillPath(brush, path);
            //Soft reflection
            using (var path = RoundRect(new RectangleF(screen.X, screen.Y, screen.Width, screen.Height * 0.45f), 3))
            using (var brush = new SolidBrush(Color.FromArgb(28, 255, 255, 255)))
                g.FillPath(brush, path);

            using (var brush = new SolidBrush(Color.FromArgb(240, 255, 255, 255)))
                g.FillPolygon(brush, new[] { new PointF(42, 15), new PointF(42, 29), new PointF(53, 22) });

            FillRound(g, frame, new RectangleF(40, 42, 12, 5), 1);
            FillRound(g, frame, new RectangleF(32, 47, 28, 4), 2);

            using (var pen = new Pen(enabled ? AccentStrong : Gray(0.6f), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                g.DrawArc(pen, 72, 13, 12, 18, -50, 100);
                pen.Color = Color.FromArgb(150, pen.Color);
                g.DrawArc(pen, 72, 7, 20, 30, -50, 100);
            }

            g.Restore(state);
        }

        /// <summary>A desktop with a small window pinned in its corner: "small window on top".</summary>
        public static void DrawPipArt(Graphics g, RectangleF box, bool enabled) {
            var state = BeginArt(g, box, 96, 56, out float _);

            bool dark = ThemeManager.IsDark;
            Color desk = dark ? Color.FromArgb(62, 62, 62) : Color.FromArgb(228, 228, 228);
            Color deskLine = dark ? Color.FromArgb(84, 84, 84) : Color.FromArgb(206, 206, 206);
            Color frame = dark ? Color.FromArgb(24, 24, 24) : Color.FromArgb(60, 60, 60);

            var body = new RectangleF(16, 3, 60, 38);
            FillRound(g, frame, body, 5);
            var screen = RectangleF.Inflate(body, -3, -3);
            FillRound(g, desk, screen, 3);
            //"Work" on the desktop: a document with text lines
            FillRound(g, deskLine, new RectangleF(screen.X + 4, screen.Y + 4, 26, 3), 1.5f);
            FillRound(g, deskLine, new RectangleF(screen.X + 4, screen.Y + 10, 34, 3), 1.5f);
            FillRound(g, deskLine, new RectangleF(screen.X + 4, screen.Y + 16, 20, 3), 1.5f);

            FillRound(g, frame, new RectangleF(40, 42, 12, 5), 1);
            FillRound(g, frame, new RectangleF(32, 47, 28, 4), 2);

            //The small window, on top, with a drop shadow
            var pip = new RectangleF(48, 21, 30, 18);
            using (var shadow = new SolidBrush(Color.FromArgb(dark ? 110 : 60, 0, 0, 0)))
            using (var path = RoundRect(new RectangleF(pip.X + 1, pip.Y + 2, pip.Width, pip.Height), 3))
                g.FillPath(shadow, path);
            Color top = enabled ? Color.FromArgb(0, 120, 212) : Gray(0.55f);
            Color bottom = enabled ? Color.FromArgb(76, 194, 255) : Gray(0.7f);
            using (var path = RoundRect(pip, 3))
            using (var brush = new LinearGradientBrush(pip, top, bottom, 35f)) {
                g.FillPath(brush, path);
                using (var pen = new Pen(Color.FromArgb(200, 255, 255, 255), 1f))
                    g.DrawPath(pen, path);
            }
            using (var brush = new SolidBrush(Color.FromArgb(240, 255, 255, 255)))
                g.FillPolygon(brush, new[] { new PointF(60, 25.5f), new PointF(60, 34.5f), new PointF(67, 30) });

            g.Restore(state);
        }

        /// <summary>Two outlined windows: "nothing to show yet".</summary>
        public static void DrawEmptyWindowsArt(Graphics g, RectangleF box) {
            var state = BeginArt(g, box, 96, 64, out float _);

            Color line = TertiaryText;
            Color fill = CardBackground;
            using (var pen = new Pen(line, 1.6f) { DashStyle = DashStyle.Dash, DashPattern = new[] { 3f, 2.5f } }) {
                using (var path = RoundRect(new RectangleF(14, 6, 52, 36), 5))
                    g.DrawPath(pen, path);
            }
            var front = new RectangleF(30, 20, 52, 36);
            FillRound(g, fill, front, 5);
            using (var pen = new Pen(line, 1.6f)) {
                using (var path = RoundRect(front, 5))
                    g.DrawPath(pen, path);
                g.DrawLine(pen, front.X, front.Y + 9, front.Right, front.Y + 9);
            }
            using (var brush = new SolidBrush(line))
                foreach (var x in new[] { 6f, 11f, 16f })
                    g.FillEllipse(brush, front.X + x - 1.5f, front.Y + 3f, 3f, 3f);

            g.Restore(state);
        }

        private static GraphicsState BeginArt(Graphics g, RectangleF box, float w, float h, out float scale) {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            scale = Math.Min(box.Width / w, box.Height / h);
            g.TranslateTransform(box.X + (box.Width - w * scale) / 2f, box.Y + (box.Height - h * scale) / 2f);
            g.ScaleTransform(scale, scale);
            return state;
        }

        private static Color Gray(float lightness) {
            var dark = ThemeManager.IsDark;
            int v = (int)(255 * (dark ? lightness * 0.75f : lightness));
            return Color.FromArgb(v, v, v);
        }

        #endregion

    }

}
