using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SolidSync
{
    // Glass style: frosted white cards on a pale backdrop, black for primary/own, deep red for teammates and problems.
    static class Theme
    {
        public static readonly Color Backdrop = Color.FromArgb(236, 236, 239);
        public static readonly Color Card = Color.FromArgb(252, 252, 253);
        public static readonly Color CardTop = Color.White;
        public static readonly Color CardBorder = Color.FromArgb(220, 221, 226);
        public static readonly Color Accent = Color.FromArgb(20, 21, 24);        // ink: primary actions, your files
        public static readonly Color AccentHover = Color.FromArgb(52, 54, 59);
        public static readonly Color AccentSoft = Color.FromArgb(236, 236, 239);  // selection
        public static readonly Color Text = Color.FromArgb(20, 21, 24);
        public static readonly Color Muted = Color.FromArgb(98, 101, 109);       // 5.9:1 on white
        public static readonly Color Faint = Color.FromArgb(145, 148, 156);
        public static readonly Color Border = Color.FromArgb(217, 218, 223);
        public static readonly Color Line = Color.FromArgb(236, 237, 240);
        public static readonly Color Subtle = Color.FromArgb(244, 244, 246);
        public static readonly Color Hover = Color.FromArgb(246, 246, 248);
        public static readonly Color Red = Color.FromArgb(170, 32, 26);          // deep, not neon; 7:1 on white
        public static readonly Color RedSoft = Color.FromArgb(249, 233, 231);
        public static readonly Font Body = new Font("Segoe UI", 9f);
        public static readonly Font Bold = new Font("Segoe UI Semibold", 9.25f);
        public static readonly Font Small = new Font("Segoe UI", 8.25f);
        public static readonly Font Label = new Font("Segoe UI Semibold", 7.5f);
        public static readonly Font Title = new Font("Segoe UI Semibold", 11.5f);

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float radius, Color c)
        {
            using (var path = Round(r, radius))
            using (var b = new SolidBrush(c)) g.FillPath(b, path);
        }

        public static void Stroke(Graphics g, RectangleF r, float radius, Color c, float width = 1f)
        {
            using (var path = Round(r, radius))
            using (var p = new Pen(c, width)) g.DrawPath(p, path);
        }

        // Frosted card: soft shadow, white-to-card gradient, hairline border, bright top highlight.
        public static void GlassCard(Graphics g, Rectangle bounds, float radius)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1.5f, bounds.Height - 4f);
            for (var i = 3; i >= 1; i--) Fill(g, new RectangleF(r.X, r.Y + i, r.Width, r.Height), radius, Color.FromArgb(9 - i * 2, 0, 0, 0));
            using (var path = Round(r, radius))
            using (var b = new LinearGradientBrush(r, CardTop, Card, 90f)) g.FillPath(b, path);
            Stroke(g, r, radius, CardBorder);
            using (var p = new Pen(Color.White, 1.2f)) g.DrawLine(p, r.X + radius, r.Y + 1.2f, r.Right - radius, r.Y + 1.2f);
        }

        // Pill right-aligned at (right, centerY); returns its left edge.
        public static int Pill(Graphics g, string text, Color fg, Color bg, int right, int centerY, Color? border = null)
        {
            var size = TextRenderer.MeasureText(g, text, Label, Size.Empty, TextFormatFlags.NoPadding);
            var r = new RectangleF(right - size.Width - 16, centerY - 9, size.Width + 16, 18);
            Fill(g, r, 9, bg);
            if (border.HasValue) Stroke(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 8.5f, border.Value);
            TextRenderer.DrawText(g, text, Label, Rectangle.Round(r), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return (int)r.X;
        }

        public static string Initials(string name)
        {
            var parts = (name ?? "?").Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
            return new string(parts.Take(2).Select(w => char.ToUpperInvariant(w[0])).ToArray());
        }

        public static string Ago(long ms)
        {
            if (ms <= 0) return "";
            var s = (DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(ms)).TotalSeconds;
            if (s < 60) return "just now";
            if (s < 3600) return (int)(s / 60) + " min ago";
            if (s < 86400) return (int)(s / 3600) + " h ago";
            return DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime.ToString("d MMM");
        }

        public static Pen IconPen(Color c, float w = 1.5f)
        {
            return new Pen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        }

        // ---- line icons, drawn in a 16x16 box
        public static void IconSync(Graphics g, Rectangle b, Pen p)
        {
            g.DrawArc(p, b.X + 2.5f, b.Y + 2.5f, 11, 11, 210, 240);
            g.DrawLines(p, new[] { new PointF(b.X + 13.5f, b.Y + 3.5f), new PointF(b.X + 13.2f, b.Y + 7f), new PointF(b.X + 9.8f, b.Y + 6.6f) });
        }
        public static void IconUpload(Graphics g, Rectangle b, Pen p)
        {
            g.DrawLine(p, b.X + 8, b.Y + 10.5f, b.X + 8, b.Y + 2.5f);
            g.DrawLines(p, new[] { new PointF(b.X + 5, b.Y + 5.5f), new PointF(b.X + 8, b.Y + 2.5f), new PointF(b.X + 11, b.Y + 5.5f) });
            g.DrawLines(p, new[] { new PointF(b.X + 2.5f, b.Y + 10), new PointF(b.X + 2.5f, b.Y + 13.5f), new PointF(b.X + 13.5f, b.Y + 13.5f), new PointF(b.X + 13.5f, b.Y + 10) });
        }
        public static void IconSettings(Graphics g, Rectangle b, Pen p)
        {
            foreach (var row in new[] { new[] { 4f, 10.5f }, new[] { 8f, 5.5f }, new[] { 12f, 10f } })
            {
                g.DrawLine(p, b.X + 2.5f, b.Y + row[0], b.X + 13.5f, b.Y + row[0]);
                using (var br = new SolidBrush(Backdrop)) g.FillEllipse(br, b.X + row[1] - 2.2f, b.Y + row[0] - 2.2f, 4.4f, 4.4f);
                g.DrawEllipse(p, b.X + row[1] - 2.2f, b.Y + row[0] - 2.2f, 4.4f, 4.4f);
            }
        }
        public static void Chevron(Graphics g, RectangleF b, Color c, bool open)
        {
            using (var p = IconPen(c, 1.5f))
            {
                var cx = b.X + b.Width / 2f; var cy = b.Y + b.Height / 2f;
                if (open) g.DrawLines(p, new[] { new PointF(cx - 3.5f, cy - 1.5f), new PointF(cx, cy + 2), new PointF(cx + 3.5f, cy - 1.5f) });
                else g.DrawLines(p, new[] { new PointF(cx - 1.5f, cy - 3.5f), new PointF(cx + 2, cy), new PointF(cx - 1.5f, cy + 3.5f) });
            }
        }
        public static void Lock(Graphics g, float x, float y, Color c)
        {
            using (var p = new Pen(c, 1.3f)) g.DrawArc(p, x + 1.5f, y, 6, 7, 180, 180);
            Fill(g, new RectangleF(x, y + 4, 9, 6.5f), 1.5f, c);
        }

        static PointF[] Hex(float cx, float cy, float r)
        {
            var k = 0.866f * r;
            return new[] { new PointF(cx, cy - r), new PointF(cx + k, cy - r / 2), new PointF(cx + k, cy + r / 2),
                new PointF(cx, cy + r), new PointF(cx - k, cy + r / 2), new PointF(cx - k, cy - r / 2) };
        }
        static void Cube(Graphics g, Pen p, float cx, float cy, float r, Color fill)
        {
            var h = Hex(cx, cy, r);
            using (var b = new SolidBrush(fill)) g.FillPolygon(b, h);
            g.DrawPolygon(p, h);
            g.DrawLine(p, cx, cy, cx, cy + r);
            g.DrawLine(p, cx, cy, h[5].X, h[5].Y);
            g.DrawLine(p, cx, cy, h[1].X, h[1].Y);
        }

        // Monochrome glyph tile for a file type: cube = part, stacked cubes = assembly, sheet = drawing.
        public static void FileGlyph(Graphics g, RectangleF tile, string ext, bool dim)
        {
            using (var path = Round(tile, 7))
            using (var b = new LinearGradientBrush(tile, Color.White, Subtle, 90f)) g.FillPath(b, path);
            Stroke(g, tile, 7, Border);
            var c = dim ? Faint : Text;
            var cx = tile.X + tile.Width / 2; var cy = tile.Y + tile.Height / 2;
            var s = tile.Width / 28f;
            using (var p = IconPen(c, 1.25f))
            {
                if (ext == ".sldprt") Cube(g, p, cx, cy, 7f * s, Color.White);
                else if (ext == ".sldasm") { Cube(g, p, cx - 3.2f * s, cy - 2.4f * s, 5f * s, Color.White); Cube(g, p, cx + 3.2f * s, cy + 2.6f * s, 5f * s, Color.White); }
                else if (ext == ".slddrw")
                {
                    var r = new RectangleF(cx - 5.5f * s, cy - 7 * s, 11 * s, 14 * s);
                    g.DrawLines(p, new[] { new PointF(r.Right - 3.5f * s, r.Y), new PointF(r.X, r.Y), new PointF(r.X, r.Bottom), new PointF(r.Right, r.Bottom),
                        new PointF(r.Right, r.Y + 3.5f * s), new PointF(r.Right - 3.5f * s, r.Y), new PointF(r.Right - 3.5f * s, r.Y + 3.5f * s), new PointF(r.Right, r.Y + 3.5f * s) });
                    g.DrawLine(p, r.X + 2.5f * s, r.Y + 8 * s, r.Right - 2.5f * s, r.Y + 8 * s);
                    g.DrawLine(p, r.X + 2.5f * s, r.Y + 10.5f * s, r.Right - 4.5f * s, r.Y + 10.5f * s);
                }
                else g.DrawRectangle(p, cx - 5 * s, cy - 6 * s, 10 * s, 12 * s);
            }
        }
    }

    // A section of the panel drawn as a frosted card; children sit inside its padding.
    class GlassPanel : Panel
    {
        public float Radius = 14;
        public GlassPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Card;
            Padding = new Padding(6, 6, 6, 10);
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            Theme.GlassCard(e.Graphics, ClientRectangle, Radius);
        }
    }

    // Rounded glass button. Primary = black glass, secondary = white glass. Keyboard focus shows a red ring.
    class GlassButton : Control
    {
        bool primary_;
        public bool Primary { get { return primary_; } set { primary_ = value; Invalidate(); } }
        bool hot, down;
        public GlassButton(string text, bool primary)
        {
            Primary = primary;
            Text = text;
            AccessibleName = text;
            AccessibleRole = AccessibleRole.PushButton;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            Font = Theme.Bold;
            Height = 34;
        }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            var a = Enabled ? 255 : 105;
            var r = new RectangleF(1.5f, 1.5f, Width - 3, Height - 3.5f);
            Color top, bottom, border, fg;
            if (Primary)
            {
                top = down ? Color.FromArgb(14, 15, 17) : hot ? Color.FromArgb(72, 74, 80) : Color.FromArgb(58, 60, 65);
                bottom = down ? Color.FromArgb(14, 15, 17) : hot ? Color.FromArgb(32, 33, 37) : Color.FromArgb(18, 19, 22);
                border = Color.FromArgb(10, 11, 13); fg = Color.White;
            }
            else
            {
                top = down ? Color.FromArgb(232, 232, 235) : Color.White;
                bottom = down ? Color.FromArgb(232, 232, 235) : hot ? Color.FromArgb(236, 236, 239) : Color.FromArgb(243, 243, 245);
                border = Theme.Border; fg = Theme.Text;
            }
            Theme.Fill(g, new RectangleF(r.X, r.Y + 1.2f, r.Width, r.Height), 10, Color.FromArgb(Enabled ? 16 : 6, 0, 0, 0));
            using (var path = Theme.Round(r, 10))
            using (var b = new LinearGradientBrush(r, Color.FromArgb(a, top), Color.FromArgb(a, bottom), 90f)) g.FillPath(b, path);
            Theme.Stroke(g, r, 10, Color.FromArgb(a, border));
            using (var p = new Pen(Color.FromArgb(Primary ? 60 : 255, 255, 255, 255), 1f))
                g.DrawLine(p, r.X + 9, r.Y + 1.3f, r.Right - 9, r.Y + 1.3f);
            if (Focused) Theme.Stroke(g, new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), 11, Theme.Red, 1.5f);
            TextRenderer.DrawText(g, Text, Font, Rectangle.Round(r), Color.FromArgb(Enabled ? 255 : 120, fg),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // Borderless icon + text action.
    class IconLink : Control
    {
        readonly Action<Graphics, Rectangle, Pen> icon;
        bool hot;
        public IconLink(string text, Action<Graphics, Rectangle, Pen> icon)
        {
            this.icon = icon;
            Text = text;
            AccessibleName = text;
            AccessibleRole = AccessibleRole.PushButton;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            Font = Theme.Body;
            Height = 28;
            Width = TextRenderer.MeasureText(text, Theme.Body).Width + 34;
            Margin = new Padding(0, 0, 2, 0);
        }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (hot) { Theme.Fill(g, r, 8, Color.FromArgb(170, 255, 255, 255)); Theme.Stroke(g, r, 8, Theme.CardBorder); }
            if (Focused) Theme.Stroke(g, r, 8, Theme.Red, 1.5f);
            var c = hot ? Theme.Text : Theme.Muted;
            using (var p = Theme.IconPen(c)) icon(g, new Rectangle(8, (Height - 16) / 2, 16, 16), p);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(28, 0, Width - 30, Height), c, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // iOS-style switch with a label.
    class GlassToggle : Control
    {
        bool on;
        public event EventHandler CheckedChanged;
        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); var h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); }
        }
        public GlassToggle(string text)
        {
            Text = text;
            AccessibleName = text;
            AccessibleRole = AccessibleRole.CheckButton;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            Font = Theme.Body;
            Height = 28;
        }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) Checked = !Checked; base.OnKeyDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            var track = new RectangleF(1.5f, (Height - 20) / 2f, 36, 20);
            Theme.Fill(g, track, 10, on ? Theme.Accent : Color.FromArgb(212, 213, 218));
            Theme.Stroke(g, track, 10, Color.FromArgb(30, 0, 0, 0));
            var knob = new RectangleF(on ? track.Right - 18 : track.X + 2, track.Y + 2, 16, 16);
            using (var b = new SolidBrush(Color.FromArgb(45, 0, 0, 0))) g.FillEllipse(b, knob.X, knob.Y + 1, knob.Width, knob.Height);
            using (var b = new LinearGradientBrush(knob, Color.White, Color.FromArgb(238, 238, 241), 90f)) g.FillEllipse(b, knob);
            if (Focused) Theme.Stroke(g, new RectangleF(track.X - 1.5f, track.Y - 1.5f, track.Width + 3, track.Height + 3), 11.5f, Theme.Red, 1.5f);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(46, 0, Width - 46, Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // Glass segmented control (tabs) with counts.
    class GlassTabs : Control
    {
        public readonly List<string> Tabs = new List<string>();
        public readonly List<int> Counts = new List<int>();
        int selected;
        public event EventHandler SelectedChanged;
        public int Selected
        {
            get { return selected; }
            set { if (selected == value) return; selected = value; Invalidate(); var h = SelectedChanged; if (h != null) h(this, EventArgs.Empty); }
        }
        public GlassTabs(params string[] tabs)
        {
            Tabs.AddRange(tabs);
            Counts.AddRange(tabs.Select(t => 0));
            AccessibleRole = AccessibleRole.PageTabList;
            AccessibleName = "File views";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            Height = 34;
            Font = Theme.Bold;
        }
        RectangleF Seg(int i) { var w = (Width - 7f) / Tabs.Count; return new RectangleF(3.5f + i * w, 3.5f, w, Height - 7.5f); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            for (var i = 0; i < Tabs.Count; i++) if (Seg(i).Contains(e.Location)) Selected = i;
            Focus();
            base.OnMouseDown(e);
        }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Right) Selected = Math.Min(Tabs.Count - 1, selected + 1);
            if (e.KeyCode == Keys.Left) Selected = Math.Max(0, selected - 1);
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            var track = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.Fill(g, track, 11, Color.FromArgb(232, 232, 236));
            Theme.Stroke(g, track, 11, Color.FromArgb(222, 223, 228));
            for (var i = 0; i < Tabs.Count; i++)
            {
                var s = Seg(i);
                var on = i == selected;
                if (on)
                {
                    Theme.Fill(g, new RectangleF(s.X, s.Y + 1, s.Width, s.Height), 8.5f, Color.FromArgb(22, 0, 0, 0));
                    using (var path = Theme.Round(s, 8.5f))
                    using (var b = new LinearGradientBrush(s, Color.White, Color.FromArgb(248, 248, 250), 90f)) g.FillPath(b, path);
                    Theme.Stroke(g, s, 8.5f, Color.FromArgb(214, 215, 220));
                    if (Focused) Theme.Stroke(g, new RectangleF(s.X - 1, s.Y - 1, s.Width + 2, s.Height + 2), 9.5f, Theme.Red, 1.5f);
                }
                var label = Tabs[i];
                var count = Counts[i].ToString();
                var lw = TextRenderer.MeasureText(g, label, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                var cw = TextRenderer.MeasureText(g, count, Theme.Label, Size.Empty, TextFormatFlags.NoPadding).Width + 10;
                var x = s.X + (s.Width - lw - cw - 6) / 2;
                TextRenderer.DrawText(g, label, Font, new Point((int)x, (int)(s.Y + (s.Height - Font.Height) / 2)), on ? Theme.Text : Theme.Muted,
                    TextFormatFlags.NoPadding);
                var badge = new RectangleF(x + lw + 6, s.Y + (s.Height - 16) / 2, cw, 16);
                Theme.Fill(g, badge, 8, on ? Theme.Accent : Color.FromArgb(214, 215, 220));
                TextRenderer.DrawText(g, count, Theme.Label, Rectangle.Round(badge), on ? Color.White : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    // Search box: rounded glass field with a magnifier, a native placeholder and a clear button.
    class GlassSearch : Control
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr wParam, string lParam);
        readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, Font = Theme.Body, BackColor = Color.White, ForeColor = Theme.Text, AccessibleName = "Search files" };
        public event EventHandler QueryChanged;
        public string Query { get { return box.Text.Trim(); } }
        public bool HasFocus { get { return box.Focused; } }

        public GlassSearch(string placeholder)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 36;
            Controls.Add(box);
            hint = placeholder;
            box.Visible = false; // hidden while empty and unfocused so the placeholder can show through
            box.TextChanged += (s, e) => { Invalidate(); var h = QueryChanged; if (h != null) h(this, EventArgs.Empty); };
            box.GotFocus += (s, e) => Invalidate();
            box.LostFocus += (s, e) => { if (box.Text.Length == 0) box.Visible = false; Invalidate(); };
            box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { box.Clear(); e.Handled = e.SuppressKeyPress = true; } };
        }
        readonly string hint;
        void Edit() { box.Visible = true; box.Focus(); }
        public void FocusBox() { Edit(); box.SelectAll(); }
        public void Clear() { box.Clear(); }
        Rectangle ClearRect { get { return new Rectangle(Width - 30, (Height - 20) / 2, 20, 20); } }
        protected override void OnLayout(LayoutEventArgs e)
        {
            box.SetBounds(34, (Height - box.Height) / 2, Math.Max(10, Width - 34 - 34), box.Height);
            base.OnLayout(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (box.Text.Length > 0 && ClearRect.Contains(e.Location)) { box.Clear(); Edit(); }
            else Edit();
            base.OnMouseDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.Fill(g, r, 10, Color.White);
            Theme.Stroke(g, r, 10, box.Focused ? Theme.Accent : Theme.Border, box.Focused ? 1.5f : 1f);
            using (var p = Theme.IconPen(box.Focused ? Theme.Text : Theme.Muted, 1.6f))
            {
                g.DrawEllipse(p, 12, Height / 2f - 6, 9, 9);
                g.DrawLine(p, 19.5f, Height / 2f + 2, 24, Height / 2f + 6.5f);
            }
            if (!box.Visible)
                TextRenderer.DrawText(g, hint, Theme.Body, new Rectangle(34, 0, Width - 40, Height), Theme.Faint,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            if (box.Text.Length > 0)
            {
                var c = ClearRect;
                using (var b = new SolidBrush(Color.FromArgb(226, 227, 231))) g.FillEllipse(b, c.X + 2, c.Y + 2, 16, 16);
                using (var p = Theme.IconPen(Theme.Muted, 1.4f))
                {
                    g.DrawLine(p, c.X + 7, c.Y + 7, c.X + 13, c.Y + 13);
                    g.DrawLine(p, c.X + 13, c.Y + 7, c.X + 7, c.Y + 13);
                }
            }
        }
    }

    // "Open now": the file you're working on in SOLIDWORKS, with its status and a one-click Lock or Release.
    class ActiveStrip : Control
    {
        public string FileName = "", Detail = "", Ext = "";
        public string Who;             // teammate holding the lock, if any
        public readonly GlassButton Action = new GlassButton("Lock", true) { Width = 84, Height = 30 };

        public ActiveStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 66;
            Controls.Add(Action);
            AccessibleName = "File open in SOLIDWORKS";
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            Action.SetBounds(Width - Action.Width - 12, 26, Action.Width, Action.Height);
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 3f);
            using (var path = Theme.Round(r, 12))
            using (var b = new LinearGradientBrush(r, Color.FromArgb(247, 247, 249), Color.FromArgb(239, 239, 242), 90f)) g.FillPath(b, path);
            Theme.Stroke(g, r, 12, Theme.CardBorder);
            TextRenderer.DrawText(g, "OPEN NOW", Theme.Label, new Point(12, 7), Theme.Red);
            Theme.FileGlyph(g, new RectangleF(12, 26, 30, 30), Ext, false);
            var tw = Action.Visible ? Action.Left - 56 : Width - 66;
            TextRenderer.DrawText(g, FileName, Theme.Bold, new Rectangle(50, 26, tw, 18), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Detail, Theme.Small, new Rectangle(50, 43, tw, 15), Who != null ? Theme.Red : Theme.Muted,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    // Notification bar at the top of the panel: a teammate is waiting for your file, or a file you asked for is free.
    class AlertBanner : Control
    {
        public string Title = "", Body = "";
        public readonly GlassButton Act = new GlassButton("", true) { Width = 110, Height = 28 };
        public readonly GlassButton Dismiss = new GlassButton("Dismiss", false) { Width = 78, Height = 28 };

        public AlertBanner()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 96;
            Controls.Add(Act);
            Controls.Add(Dismiss);
            AccessibleRole = AccessibleRole.Alert;
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            Dismiss.SetBounds(Width - Dismiss.Width - 14, Height - 40, Dismiss.Width, Dismiss.Height);
            Act.SetBounds(Dismiss.Left - Act.Width - 6, Height - 40, Act.Width, Act.Height);
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            Theme.GlassCard(g, ClientRectangle, 14);
            Theme.Fill(g, new RectangleF(1, 14, 4, Height - 32), 2, Theme.Red);
            TextRenderer.DrawText(g, Title, Theme.Bold, new Rectangle(16, 10, Width - 32, 20), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Body, Theme.Small, new Rectangle(16, 30, Width - 32, 16), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    // Painted header card: logo, title, project, status, online people.
    class Header : Control
    {
        public string Project = "", StatusText = "Starting...";
        public Color StatusDot = Theme.Faint;
        public List<string> Online = new List<string>();

        public Header()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 100;
            Dock = DockStyle.Top;
            AccessibleRole = AccessibleRole.StatusBar;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            Theme.GlassCard(g, ClientRectangle, 16);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // logo: deep red glass tile with white sync arrows
            var logo = new RectangleF(14, 14, 30, 30);
            using (var path = Theme.Round(logo, 8))
            using (var b = new LinearGradientBrush(logo, Color.FromArgb(192, 46, 38), Color.FromArgb(146, 24, 18), 90f)) g.FillPath(b, path);
            using (var p = new Pen(Color.FromArgb(80, 255, 255, 255))) g.DrawLine(p, logo.X + 7, logo.Y + 1.5f, logo.Right - 7, logo.Y + 1.5f);
            using (var p = Theme.IconPen(Color.White, 1.8f))
            {
                g.DrawArc(p, 21, 21, 16, 16, 200, 130);
                g.DrawArc(p, 21, 21, 16, 16, 20, 130);
                g.DrawLines(p, new[] { new PointF(33.5f, 21.8f), new PointF(35.6f, 25.2f), new PointF(32f, 26f) });
                g.DrawLines(p, new[] { new PointF(24.5f, 36.2f), new PointF(22.4f, 32.8f), new PointF(26f, 32f) });
            }
            TextRenderer.DrawText(g, "SolidSync", Theme.Title, new Point(52, 13), Theme.Text);
            TextRenderer.DrawText(g, Project == "" ? "Not connected" : Project, Theme.Small, new Point(53, 32), Theme.Muted);

            var size = TextRenderer.MeasureText(g, StatusText, Theme.Small);
            var chip = new RectangleF(14.5f, 58.5f, Math.Min(size.Width + 26, Width - 30), 23);
            using (var path = Theme.Round(chip, 11.5f))
            using (var b = new LinearGradientBrush(chip, Color.White, Theme.Subtle, 90f)) g.FillPath(b, path);
            Theme.Stroke(g, chip, 11.5f, Theme.CardBorder);
            using (var b = new SolidBrush(StatusDot)) g.FillEllipse(b, chip.X + 10, chip.Y + 8.5f, 6, 6);
            TextRenderer.DrawText(g, StatusText, Theme.Small, new Rectangle((int)chip.X + 21, (int)chip.Y, (int)chip.Width - 25, (int)chip.Height), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            var x = Width - 16f;
            foreach (var name in Online.Take(4).Reverse())
            {
                x -= 26;
                var r = new RectangleF(x, 16, 26, 26);
                using (var b = new LinearGradientBrush(r, Color.FromArgb(72, 74, 80), Color.FromArgb(26, 27, 31), 90f)) g.FillEllipse(b, r);
                using (var p = new Pen(Color.White, 2)) g.DrawEllipse(p, r);
                TextRenderer.DrawText(g, Theme.Initials(name), Theme.Label, Rectangle.Round(r), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                x += 8;
            }
            if (Online.Count > 0)
                TextRenderer.DrawText(g, Online.Count + " online", Theme.Small, new Rectangle(Width - 132, 46, 116, 16), Theme.Muted, TextFormatFlags.Right);
        }
    }
}
