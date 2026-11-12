using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SolidSync
{
    // "Shop tags" style: a steel rack of white bin labels on black shelf rails, square edges, Bahnschrift lettering,
    // and red used for one thing only: a teammate's lock (drawn as a lockout tag with their name).
    static class Theme
    {
        public static readonly Color Backdrop = Color.FromArgb(223, 224, 227);   // steel
        public static readonly Color Card = Backdrop;                           // sections sit flat on the steel
        public static readonly Color CardTop = Color.White;
        public static readonly Color CardBorder = Color.FromArgb(185, 187, 193);
        public static readonly Color Accent = Color.FromArgb(18, 18, 20);        // ink: primary actions, your files
        public static readonly Color AccentHover = Color.FromArgb(52, 54, 59);
        public static readonly Color AccentSoft = Color.FromArgb(236, 236, 239);
        public static readonly Color Text = Color.FromArgb(18, 18, 20);
        public static readonly Color Muted = Color.FromArgb(87, 89, 96);         // 6.3:1 on white, 5.1:1 on steel
        public static readonly Color Faint = Color.FromArgb(120, 122, 130);
        public static readonly Color Border = Color.FromArgb(185, 187, 193);
        public static readonly Color Line = Color.FromArgb(227, 228, 231);
        public static readonly Color Subtle = Color.FromArgb(242, 242, 244);
        public static readonly Color Hover = Color.FromArgb(246, 246, 248);
        public static readonly Color Red = Color.FromArgb(163, 25, 26);          // lockout red, 7:1 on white
        public static readonly Color RedSoft = Color.FromArgb(249, 233, 231);
        public static readonly Color Rail = Color.FromArgb(24, 24, 27);          // top-level shelf rail
        public static readonly Color SubRail = Color.FromArgb(59, 60, 66);       // sub-assembly rail
        public static readonly Color RailText = Color.FromArgb(169, 171, 178);
        public static readonly Font Body = new Font("Bahnschrift", 9.5f);
        public static readonly Font Bold = new Font("Bahnschrift SemiBold", 9.75f);
        public static readonly Font Small = new Font("Bahnschrift", 8.75f);
        public static readonly Font Label = new Font("Bahnschrift SemiBold", 8f);
        public static readonly Font Title = new Font("Bahnschrift SemiBold", 13f);

        // Square corners everywhere: the radius is accepted for old callers and ignored.
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            p.AddRectangle(r);
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float radius, Color c)
        {
            using (var b = new SolidBrush(c)) g.FillRectangle(b, r);
        }

        public static void Stroke(Graphics g, RectangleF r, float radius, Color c, float width = 1f)
        {
            using (var p = new Pen(c, width) { Alignment = PenAlignment.Inset }) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
        }

        // Sections are flat on the steel: no shadow, no gloss.
        public static void GlassCard(Graphics g, Rectangle bounds, float radius)
        {
            using (var b = new SolidBrush(Card)) g.FillRectangle(b, bounds);
        }

        // Small square chip right-aligned at (right, centerY); returns its left edge.
        public static int Pill(Graphics g, string text, Color fg, Color bg, int right, int centerY, Color? border = null)
        {
            var size = TextRenderer.MeasureText(g, text, Label, Size.Empty, TextFormatFlags.NoPadding);
            var r = new RectangleF(right - size.Width - 12, centerY - 9, size.Width + 12, 18);
            Fill(g, r, 0, bg);
            if (border.HasValue) Stroke(g, r, 0, border.Value, 1.2f);
            TextRenderer.DrawText(g, text, Label, Rectangle.Round(r), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return (int)r.X;
        }

        // Lockout tag: a tag with a pointed, punched end and a name on it, right-aligned at (right, centerY); returns its left edge.
        // filled = solid tag (teammate's lock in red, your own in ink); otherwise an outlined tag (draft).
        public static int Tag(Graphics g, string text, int right, int centerY, Color color, bool filled)
        {
            text = text.ToUpperInvariant();
            var size = TextRenderer.MeasureText(g, text, Label, Size.Empty, TextFormatFlags.NoPadding);
            float h = 19, w = size.Width + 22, x = right - w, y = centerY - h / 2;
            var pts = new[] { new PointF(x + 7, y), new PointF(x + w, y), new PointF(x + w, y + h), new PointF(x + 7, y + h), new PointF(x, y + h / 2) };
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (filled) using (var b = new SolidBrush(color)) g.FillPolygon(b, pts);
            else
            {
                g.FillPolygon(Brushes.White, pts);
                using (var p = new Pen(color, 1.4f)) g.DrawPolygon(p, pts);
            }
            using (var b = new SolidBrush(filled ? Color.White : color)) g.FillEllipse(b, x + 5f, y + h / 2 - 2.3f, 4.6f, 4.6f);
            g.SmoothingMode = old;
            TextRenderer.DrawText(g, text, Label, new Rectangle((int)(x + 13), (int)y, (int)w - 15, (int)h), filled ? Color.White : color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return (int)x;
        }

        // "Update waiting" marker: an outlined box with a down arrow and the version, right-aligned; returns its left edge.
        public static int UpdateMark(Graphics g, string text, int right, int centerY)
        {
            var size = TextRenderer.MeasureText(g, text, Label, Size.Empty, TextFormatFlags.NoPadding);
            var r = new RectangleF(right - size.Width - 24, centerY - 9.5f, size.Width + 24, 19);
            g.FillRectangle(Brushes.White, r);
            Stroke(g, r, 0, Text, 1.2f);
            using (var p = IconPen(Text, 1.5f))
            {
                g.DrawLine(p, r.X + 9, r.Y + 5, r.X + 9, r.Y + 13);
                g.DrawLines(p, new[] { new PointF(r.X + 6, r.Y + 10), new PointF(r.X + 9, r.Y + 13), new PointF(r.X + 12, r.Y + 10) });
            }
            TextRenderer.DrawText(g, text, Label, new Rectangle((int)r.X + 16, (int)r.Y, (int)r.Width - 18, (int)r.Height), Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return (int)r.X;
        }

        public static string Initials(string name)
        {
            var parts = (name ?? "?").Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1 && parts[0].Length > 1) return parts[0].Substring(0, 2).ToUpperInvariant();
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
            return new Pen(c, w) { StartCap = LineCap.Square, EndCap = LineCap.Square, LineJoin = LineJoin.Miter };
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
                using (var br = new SolidBrush(Backdrop)) g.FillRectangle(br, b.X + row[1] - 2.2f, b.Y + row[0] - 2.2f, 4.4f, 4.4f);
                g.DrawRectangle(p, b.X + row[1] - 2.2f, b.Y + row[0] - 2.2f, 4.4f, 4.4f);
            }
        }
        public static void Chevron(Graphics g, RectangleF b, Color c, bool open)
        {
            using (var p = IconPen(c, 1.6f))
            {
                var cx = b.X + b.Width / 2f; var cy = b.Y + b.Height / 2f;
                if (open) g.DrawLines(p, new[] { new PointF(cx - 3.5f, cy - 1.5f), new PointF(cx, cy + 2), new PointF(cx + 3.5f, cy - 1.5f) });
                else g.DrawLines(p, new[] { new PointF(cx - 1.5f, cy - 3.5f), new PointF(cx + 2, cy), new PointF(cx - 1.5f, cy + 3.5f) });
            }
        }
        public static void Lock(Graphics g, float x, float y, Color c)
        {
            using (var p = new Pen(c, 1.3f)) g.DrawArc(p, x + 1.5f, y, 6, 7, 180, 180);
            Fill(g, new RectangleF(x, y + 4, 9, 6.5f), 0, c);
        }
        public static void Note(Graphics g, float x, float y, Color c)
        {
            using (var p = IconPen(c, 1.3f)) g.DrawLines(p, new[] { new PointF(x, y), new PointF(x + 11, y), new PointF(x + 11, y + 7), new PointF(x + 5, y + 7),
                new PointF(x + 2.5f, y + 9.5f), new PointF(x + 2.5f, y + 7), new PointF(x, y + 7), new PointF(x, y) });
        }
        public static void Eye(Graphics g, float x, float y, Color c)
        {
            using (var p = IconPen(c, 1.2f))
            {
                g.DrawBezier(p, x, y + 4, x + 3, y - 1, x + 9, y - 1, x + 12, y + 4);
                g.DrawBezier(p, x, y + 4, x + 3, y + 9, x + 9, y + 9, x + 12, y + 4);
            }
            using (var b = new SolidBrush(c)) g.FillEllipse(b, x + 4.3f, y + 2.3f, 3.4f, 3.4f);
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

        // Monochrome glyph for a file type when Windows has no thumbnail: cube = part, two cubes = assembly, sheet = drawing.
        public static void FileGlyph(Graphics g, RectangleF tile, string ext, bool dim)
        {
            g.FillRectangle(Brushes.White, tile);
            Stroke(g, tile, 0, Border);
            var c = dim ? Faint : Text;
            var cx = tile.X + tile.Width / 2; var cy = tile.Y + tile.Height / 2;
            var s = tile.Width / 28f;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(c, 1.2f) { LineJoin = LineJoin.Round })
            {
                if (ext == ".sldprt") Cube(g, p, cx, cy, 7f * s, Color.White);
                else if (ext == ".sldasm") { Cube(g, p, cx - 3.2f * s, cy - 2.4f * s, 5f * s, Color.White); Cube(g, p, cx + 3.2f * s, cy + 2.6f * s, 5f * s, Color.White); }
                else if (ext == ".slddrw")
                {
                    var r = new RectangleF(cx - 5.5f * s, cy - 7 * s, 11 * s, 14 * s);
                    g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                    g.DrawLine(p, r.X + 2.5f * s, r.Y + 8 * s, r.Right - 2.5f * s, r.Y + 8 * s);
                    g.DrawLine(p, r.X + 2.5f * s, r.Y + 10.5f * s, r.Right - 4.5f * s, r.Y + 10.5f * s);
                }
                else g.DrawRectangle(p, cx - 5 * s, cy - 6 * s, 10 * s, 12 * s);
            }
            g.SmoothingMode = old;
        }

        // A file's picture: the Windows thumbnail when there is one, else the glyph.
        public static void FilePicture(Graphics g, RectangleF r, Bitmap thumb, string ext, bool dim)
        {
            if (thumb == null) { FileGlyph(g, r, ext, dim); return; }
            g.FillRectangle(Brushes.White, r);
            var old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(thumb, r);
            g.InterpolationMode = old;
            Stroke(g, r, 0, Border);
        }

        public static void Kicker(Graphics g, string text, Rectangle r, Color c, TextFormatFlags extra = 0)
        {
            TextRenderer.DrawText(g, text.ToUpperInvariant(), Label, r, c, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | extra);
        }
    }

    // A section of the panel; flat on the steel, children sit inside its padding.
    class GlassPanel : Panel
    {
        public float Radius = 0;
        public GlassPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Card;
            Padding = new Padding(10, 6, 10, 8);
        }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(BackColor); }
    }

    // Square button. Primary = solid ink, secondary = white with an ink frame. Keyboard focus shows a red inner frame.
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
            Height = 32;
        }
        protected override void OnTextChanged(EventArgs e) { AccessibleName = Text; Invalidate(); base.OnTextChanged(e); }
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
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            var r = new Rectangle(0, 0, Width, Height);
            Color fill, frame, fg;
            if (!Enabled) { fill = Theme.Subtle; frame = Theme.Border; fg = Theme.Faint; }
            else if (Primary) { fill = down ? Color.Black : hot ? Theme.AccentHover : Theme.Accent; frame = fill; fg = Color.White; }
            else { fill = down ? Theme.Line : hot ? Theme.Subtle : Color.White; frame = Theme.Text; fg = Theme.Text; }
            using (var b = new SolidBrush(fill)) g.FillRectangle(b, r);
            Theme.Stroke(g, r, 0, frame, 1f);
            if (Focused) Theme.Stroke(g, new Rectangle(2, 2, Width - 4, Height - 4), 0, Theme.Red, 2f);
            TextRenderer.DrawText(g, Text, Font, r, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // Icon + text action with no frame until hovered.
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
            Font = Theme.Bold;
            Height = 28;
            Width = TextRenderer.MeasureText(text, Theme.Bold).Width + 32;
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
            var r = new Rectangle(0, 0, Width, Height);
            if (hot) { g.FillRectangle(Brushes.White, r); Theme.Stroke(g, r, 0, Theme.Text); }
            if (Focused) Theme.Stroke(g, r, 0, Theme.Red, 2f);
            var c = hot ? Theme.Text : Color.FromArgb(44, 45, 49);
            using (var p = Theme.IconPen(c, 1.5f)) icon(g, new Rectangle(7, (Height - 16) / 2, 16, 16), p);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(27, 0, Width - 28, Height), c, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // On/off switch with a label: a square track with a square knob.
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
            Height = 34;
        }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) Checked = !Checked; base.OnKeyDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            var track = new Rectangle(10, (Height - 18) / 2, 34, 18);
            using (var b = new SolidBrush(on ? Theme.Accent : Color.White)) g.FillRectangle(b, track);
            Theme.Stroke(g, track, 0, Theme.Text);
            var knob = new Rectangle(on ? track.Right - 15 : track.X + 3, track.Y + 3, 12, 12);
            using (var b = new SolidBrush(on ? Color.White : Theme.Text)) g.FillRectangle(b, knob);
            if (Focused) Theme.Stroke(g, new Rectangle(track.X - 3, track.Y - 3, track.Width + 6, track.Height + 6), 0, Theme.Red, 2f);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(54, 0, Width - 56, Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // Segmented control (views) with counts: an ink-framed bar, the selected segment filled with ink.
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
            Height = 28;
            Font = Theme.Bold;
        }
        Rectangle Seg(int i)
        {
            var x0 = i * (Width - 1) / Tabs.Count;
            var x1 = (i + 1) * (Width - 1) / Tabs.Count;
            return new Rectangle(x0, 0, x1 - x0 + 1, Height);
        }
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
            g.Clear(Color.White);
            for (var i = 0; i < Tabs.Count; i++)
            {
                var s = Seg(i);
                var on = i == selected;
                if (on) using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, s);
                Theme.Stroke(g, s, 0, Theme.Text);
                var label = Tabs[i];
                var count = Counts[i].ToString();
                var lw = TextRenderer.MeasureText(g, label, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                var cw = TextRenderer.MeasureText(g, count, Theme.Body, Size.Empty, TextFormatFlags.NoPadding).Width;
                var x = s.X + (s.Width - lw - cw - 5) / 2;
                TextRenderer.DrawText(g, label, Font, new Rectangle(x, 0, lw + 2, Height), on ? Color.White : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, count, Theme.Body, new Rectangle(x + lw + 5, 0, cw + 2, Height), on ? Theme.RailText : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                if (on && Focused) Theme.Stroke(g, new Rectangle(s.X + 2, s.Y + 2, s.Width - 4, s.Height - 4), 0, Theme.Red, 2f);
            }
        }
    }

    // Search box: a white field with an ink frame, a magnifier, a placeholder and a clear button.
    class GlassSearch : Control
    {
        readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, Font = Theme.Body, BackColor = Color.White, ForeColor = Theme.Text, AccessibleName = "Search files" };
        public event EventHandler QueryChanged;
        public string Query { get { return box.Text.Trim(); } }
        public bool HasFocus { get { return box.Focused; } }

        public GlassSearch(string placeholder)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 32;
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
        Rectangle ClearRect { get { return new Rectangle(Width - 28, (Height - 20) / 2, 20, 20); } }
        protected override void OnLayout(LayoutEventArgs e)
        {
            box.SetBounds(32, (Height - box.Height) / 2, Math.Max(10, Width - 32 - 32), box.Height);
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
            var r = new Rectangle(0, 0, Width, Height);
            g.FillRectangle(Brushes.White, r);
            Theme.Stroke(g, r, 0, Theme.Text, box.Focused ? 2f : 1f);
            using (var p = Theme.IconPen(Theme.Muted, 1.6f))
            {
                g.DrawEllipse(p, 11, Height / 2f - 6, 9, 9);
                g.DrawLine(p, 18.5f, Height / 2f + 2, 22.5f, Height / 2f + 6);
            }
            if (!box.Visible)
            {
                TextRenderer.DrawText(g, hint, Theme.Body, new Rectangle(32, 0, Width - 90, Height), Theme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "Ctrl+F", Theme.Small, new Rectangle(Width - 54, 0, 46, Height), Theme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
            }
            if (box.Text.Length > 0)
            {
                var c = ClearRect;
                using (var p = Theme.IconPen(Theme.Text, 1.5f))
                {
                    g.DrawLine(p, c.X + 6, c.Y + 6, c.X + 14, c.Y + 14);
                    g.DrawLine(p, c.X + 14, c.Y + 6, c.X + 6, c.Y + 14);
                }
            }
        }
    }

    // "Open in SOLIDWORKS": the file you're working on, as a framed label with its status and a one-click Lock or Release.
    class ActiveStrip : Control
    {
        public string FileName = "", Detail = "", Ext = "";
        public string Who;             // teammate holding the lock, if any
        public Bitmap Thumb;
        public readonly GlassButton Action = new GlassButton("Lock", true) { Width = 84, Height = 28 };

        public ActiveStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 64;
            Controls.Add(Action);
            AccessibleName = "File open in SOLIDWORKS";
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            Action.SetBounds(Width - Action.Width - 8, 28, Action.Width, Action.Height);
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            Theme.Kicker(g, "Open in SOLIDWORKS", new Rectangle(0, 0, Width, 18), Theme.Muted);
            var box = new Rectangle(0, 20, Width, Height - 20);
            g.FillRectangle(Brushes.White, box);
            Theme.Stroke(g, box, 0, Theme.Text);
            Theme.FilePicture(g, new RectangleF(5, 25, 34, 34), Thumb, Ext, false);
            var tw = Action.Visible ? Action.Left - 56 : Width - 58;
            TextRenderer.DrawText(g, FileName, Theme.Bold, new Rectangle(47, 26, tw, 18), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Detail, Theme.Small, new Rectangle(47, 44, tw, 15), Who != null ? Theme.Red : Theme.Muted,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    // Notification at the top of the panel: a teammate is waiting for your file, a file you asked for is free, or a note for you.
    class AlertBanner : Control
    {
        public string Title = "", Body = "";
        public readonly GlassButton Act = new GlassButton("", true) { Width = 110, Height = 28 };
        public readonly GlassButton Dismiss = new GlassButton("Dismiss", false) { Width = 78, Height = 28 };

        public AlertBanner()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 84;
            Controls.Add(Act);
            Controls.Add(Dismiss);
            AccessibleRole = AccessibleRole.Alert;
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            Dismiss.SetBounds(Width - Dismiss.Width - 10, Height - 38, Dismiss.Width, Dismiss.Height);
            Act.SetBounds(Dismiss.Left - Act.Width - 6, Height - 38, Act.Width, Act.Height);
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.White);
            using (var b = new SolidBrush(Theme.Text)) g.FillRectangle(b, 0, Height - 2, Width, 2);
            TextRenderer.DrawText(g, Title, Theme.Bold, new Rectangle(12, 9, Width - 24, 20), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Body, Theme.Small, new Rectangle(12, 28, Width - 24, 16), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    // Header: a black bar with the project, sync status and who's online (square initials, yours framed in white).
    class Header : Control
    {
        public string Project = "", StatusText = "Starting...", Me = "";
        public Color StatusDot = Theme.Faint;
        public List<string> Online = new List<string>();

        public Header()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 58;
            Dock = DockStyle.Top;
            AccessibleRole = AccessibleRole.StatusBar;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Rail);
            var people = Online.Take(4).ToList();
            var avatarsW = people.Count * 28;
            var tw = Width - 24 - avatarsW - (people.Count > 0 ? 8 : 0);
            TextRenderer.DrawText(g, Project == "" ? "SolidSync" : Project, Theme.Title, new Rectangle(12, 8, tw, 24), Color.White,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            using (var b = new SolidBrush(StatusDot == Theme.Red ? Color.FromArgb(232, 92, 86) : StatusDot == Theme.Accent ? Color.White : Theme.RailText))
                g.FillRectangle(b, 12, 39, 6, 6);
            TextRenderer.DrawText(g, StatusText, Theme.Small, new Rectangle(23, 33, tw - 11, 18), Theme.RailText,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            var x = Width - 12 - avatarsW + 4;
            foreach (var name in people)
            {
                var r = new Rectangle(x, 17, 24, 24);
                var mine = string.Equals(name, Me, StringComparison.OrdinalIgnoreCase);
                Theme.Stroke(g, r, 0, mine ? Color.White : Color.FromArgb(84, 85, 92), 1.5f);
                TextRenderer.DrawText(g, Theme.Initials(name), Theme.Label, r, mine ? Color.White : Color.FromArgb(222, 223, 227),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                x += 28;
            }
        }
    }

    // The lockout board: a red bar saying how many files are locked and by whom. Hidden when nothing is locked.
    class LockBoard : Control
    {
        public int Count;
        public List<KeyValuePair<string, int>> Holders = new List<KeyValuePair<string, int>>();
        public LockBoard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 30;
            Dock = DockStyle.Top;
            AccessibleRole = AccessibleRole.StatusBar;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Red);
            var head = (Count + " locked").ToUpperInvariant();
            var hw = TextRenderer.MeasureText(g, head, Theme.Bold, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, head, Theme.Bold, new Rectangle(12, 0, hw + 4, Height), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            var list = string.Join("   ", Holders.Select(h => h.Key + " " + h.Value));
            TextRenderer.DrawText(g, list, Theme.Body, new Rectangle(hw + 24, 0, Width - hw - 36, Height), Color.FromArgb(250, 228, 226),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    // "Your bench": the files you are editing or drafting, each a framed label with Release or Publish.
    class Bench : Control
    {
        public class Item { public string Rel, Name, Detail, Ext; public bool Draft; public Bitmap Thumb; }
        public List<Item> Items = new List<Item>();
        public event Action<string, bool> Act;   // (rel, isDraft): Publish for a draft, else Release
        public event Action<string> Pick;        // select the file in the list
        const int RowH = 44, Gap = 5, Head = 20, MaxRows = 3;
        int hotButton = -1;

        public Bench()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Top;
            AccessibleName = "Your bench: files you are editing";
        }
        public int WantedHeight { get { var n = Math.Min(MaxRows, Items.Count); return n == 0 ? 0 : Head + n * (RowH + Gap) + (Items.Count > MaxRows ? 16 : 0) + 4; } }
        Rectangle RowRect(int i) { return new Rectangle(0, Head + i * (RowH + Gap), Width, RowH); }
        Rectangle ButtonRect(int i) { var r = RowRect(i); return new Rectangle(r.Right - 82, r.Y + 8, 74, 28); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var h = -1;
            for (var i = 0; i < Math.Min(MaxRows, Items.Count); i++) if (ButtonRect(i).Contains(e.Location)) h = i;
            if (h != hotButton) { hotButton = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hotButton = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            for (var i = 0; i < Math.Min(MaxRows, Items.Count); i++)
            {
                if (ButtonRect(i).Contains(e.Location)) { var h = Act; if (h != null) h(Items[i].Rel, Items[i].Draft); return; }
                if (RowRect(i).Contains(e.Location)) { var p = Pick; if (p != null) p(Items[i].Rel); return; }
            }
            base.OnMouseClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            Theme.Kicker(g, "Your bench", new Rectangle(0, 0, Width / 2, Head - 2), Theme.Muted);
            Theme.Kicker(g, Items.Count + (Items.Count == 1 ? " file" : " files"), new Rectangle(Width / 2, 0, Width / 2, Head - 2), Theme.Muted, TextFormatFlags.Right);
            for (var i = 0; i < Math.Min(MaxRows, Items.Count); i++)
            {
                var it = Items[i];
                var r = RowRect(i);
                g.FillRectangle(Brushes.White, r);
                Theme.Stroke(g, r, 0, Theme.Text);
                Theme.FilePicture(g, new RectangleF(r.X + 5, r.Y + 5, 34, 34), it.Thumb, it.Ext, false);
                var tw = r.Width - 48 - 90;
                TextRenderer.DrawText(g, it.Name, Theme.Bold, new Rectangle(r.X + 47, r.Y + 6, tw, 18), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, it.Detail, Theme.Small, new Rectangle(r.X + 47, r.Y + 24, tw, 15), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                var b = ButtonRect(i);
                var hot = i == hotButton;
                var solid = it.Draft;
                using (var br = new SolidBrush(solid ? (hot ? Theme.AccentHover : Theme.Accent) : (hot ? Theme.Subtle : Color.White))) g.FillRectangle(br, b);
                Theme.Stroke(g, b, 0, Theme.Text);
                TextRenderer.DrawText(g, it.Draft ? "Publish" : "Release", Theme.Bold, b, solid ? Color.White : Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (Items.Count > MaxRows)
                TextRenderer.DrawText(g, "+ " + (Items.Count - MaxRows) + " more of yours in the list", Theme.Small,
                    new Rectangle(0, Head + MaxRows * (RowH + Gap) - 2, Width, 16), Theme.Muted, TextFormatFlags.NoPadding);
        }
    }

    // The selected file: its picture, name and status, above the action buttons.
    class FileCard : Control
    {
        public string FileName = "", Line1 = "", Line2 = "", Ext = "";
        public bool Teammate;
        public Bitmap Thumb;
        public FileCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 62;
            Dock = DockStyle.Top;
            AccessibleName = "Selected file";
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.White);
            if (FileName == "")
            {
                TextRenderer.DrawText(g, "Select a file to see who has it and what changed.", Theme.Small, new Rectangle(0, 0, Width, Height), Theme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                return;
            }
            Theme.FilePicture(g, new RectangleF(0, 5, 52, 52), Thumb, Ext, false);
            TextRenderer.DrawText(g, FileName, Theme.Title, new Rectangle(62, 5, Width - 62, 22), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Line1, Theme.Small, new Rectangle(62, 28, Width - 62, 15), Teammate ? Theme.Red : Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Line2, Theme.Small, new Rectangle(62, 43, Width - 62, 15), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }
}
