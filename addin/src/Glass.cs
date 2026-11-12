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
        public static readonly Color Backdrop = Color.FromArgb(17, 17, 19);      // window
        public static readonly Color Card = Color.FromArgb(27, 27, 30);         // rounded glass panels
        public static readonly Color CardTop = Color.FromArgb(33, 33, 37);
        public static readonly Color CardBorder = Color.FromArgb(58, 59, 66);
        public static readonly Color Accent = Color.FromArgb(236, 236, 240);     // primary buttons: light on dark
        public static readonly Color AccentHover = Color.White;
        public static readonly Color AccentSoft = Color.FromArgb(46, 46, 51);    // selected row
        public static readonly Color Text = Color.FromArgb(236, 236, 240);
        public static readonly Color Muted = Color.FromArgb(152, 154, 162);      // 7:1 on the card
        public static readonly Color Faint = Color.FromArgb(108, 110, 118);
        public static readonly Color Border = Color.FromArgb(52, 53, 58);
        public static readonly Color Line = Color.FromArgb(38, 39, 43);
        public static readonly Color Subtle = Color.FromArgb(38, 38, 42);
        public static readonly Color Hover = Color.FromArgb(36, 36, 40);
        public static readonly Color Red = Color.FromArgb(214, 58, 50);          // the accent (toggles, teammate locks); 4.6:1 on the card
        public static readonly Color RedSoft = Color.FromArgb(60, 26, 26);
        public static readonly Color Blue = Color.FromArgb(58, 136, 255);          // brand + selection only
        public static readonly Color BlueSoft = Color.FromArgb(27, 41, 64);        // selected row / tab fill
        public static readonly Color BlueEdge = Color.FromArgb(50, 86, 140);
        public static readonly Color Outer = Color.FromArgb(9, 9, 11);             // around the panel frame
        public static readonly Color Rail = Color.FromArgb(27, 27, 30);
        public static readonly Color SubRail = Color.FromArgb(27, 27, 30);
        public static readonly Color RailText = Color.FromArgb(152, 154, 162);
        public static readonly Font Body = new Font("Segoe UI", 9.75f);
        public static readonly Font Bold = new Font("Segoe UI Semibold", 9.75f);
        public static readonly Font Small = new Font("Segoe UI", 8.75f);
        public static readonly Font Label = new Font("Segoe UI Semibold", 8f);
        public static readonly Font Title = new Font("Segoe UI Semibold", 15f);
        public static readonly Font Display = new Font("Segoe UI Semibold", 18f);
        public static readonly Font Item = new Font("Segoe UI", 10.5f);
        public static readonly Font Brand = new Font("Segoe UI Semibold", 13f);
        public static readonly Font Heading = new Font("Segoe UI Semibold", 16.5f);

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            if (radius <= 0) { p.AddRectangle(r); return p; }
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
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, path);
            g.SmoothingMode = old;
        }

        public static void Stroke(Graphics g, RectangleF r, float radius, Color c, float width = 1f)
        {
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            var rr = new RectangleF(r.X + width / 2, r.Y + width / 2, r.Width - width - 0.5f, r.Height - width - 0.5f);
            using (var path = Round(rr, radius)) using (var p = new Pen(c, width)) g.DrawPath(p, path);
            g.SmoothingMode = old;
        }

        // A glass card: rounded, a faint top-lit gradient and a hairline border.
        public static void GlassCard(Graphics g, Rectangle bounds, float radius)
        {
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            using (var path = Round(r, Math.Min(radius, 10))) using (var b = new SolidBrush(Card)) g.FillPath(b, path);
            using (var p = new Pen(Color.FromArgb(22, 255, 255, 255))) g.DrawLine(p, r.X + Math.Min(radius, 10), r.Y + 1, r.Right - Math.Min(radius, 10), r.Y + 1);
            g.SmoothingMode = old;
            Stroke(g, bounds, Math.Min(radius, 10), CardBorder);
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

        // Lockout tag (a rounded tag with a punched hole and a name), right-aligned at (right, centerY); returns its left edge.
        // filled = solid tag (teammate's lock in red, your own in light); otherwise an outlined tag (draft).
        public static int Tag(Graphics g, string text, int right, int centerY, Color color, bool filled)
        {
            var size = TextRenderer.MeasureText(g, text, Label, Size.Empty, TextFormatFlags.NoPadding);
            float h = 20, w = size.Width + 24, x = right - w, y = centerY - h / 2;
            var r = new RectangleF(x, y, w, h);
            var light = color.GetBrightness() > 0.6f;
            if (filled) Fill(g, r, 10, color);
            else { Fill(g, r, 10, Card); Stroke(g, r, 10, color, 1.2f); }
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(filled ? (light ? Card : Color.FromArgb(255, 255, 255)) : color)) g.FillEllipse(b, x + 7f, centerY - 2.3f, 4.6f, 4.6f);
            g.SmoothingMode = old;
            TextRenderer.DrawText(g, text, Label, new Rectangle((int)(x + 15), (int)y, (int)w - 17, (int)h),
                filled ? (light ? Color.FromArgb(20, 20, 22) : Color.White) : color, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return (int)x;
        }

        // "Update waiting": a rounded outline with a down arrow and the version, right-aligned; returns its left edge.
        public static int UpdateMark(Graphics g, string text, int right, int centerY)
        {
            var size = TextRenderer.MeasureText(g, text, Label, Size.Empty, TextFormatFlags.NoPadding);
            var r = new RectangleF(right - size.Width - 26, centerY - 10, size.Width + 26, 20);
            Fill(g, r, 10, Subtle);
            Stroke(g, r, 10, Border);
            using (var p = IconPen(Text, 1.5f))
            {
                g.DrawLine(p, r.X + 10, r.Y + 5.5f, r.X + 10, r.Y + 13.5f);
                g.DrawLines(p, new[] { new PointF(r.X + 7, r.Y + 10.5f), new PointF(r.X + 10, r.Y + 13.5f), new PointF(r.X + 13, r.Y + 10.5f) });
            }
            TextRenderer.DrawText(g, text, Label, new Rectangle((int)r.X + 17, (int)r.Y, (int)r.Width - 19, (int)r.Height), Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return (int)r.X;
        }

        public static string Initials(string name)
        {
            var parts = (name ?? "?").Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1 && parts[0].Length > 1) return parts[0].Substring(0, 1).ToUpperInvariant();
            return new string(parts.Take(2).Select(w => char.ToUpperInvariant(w[0])).ToArray());
        }

        public static string Ago(long ms)
        {
            if (ms <= 0) return "";
            var s = (DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(ms)).TotalSeconds;
            if (s < 60) return "now";
            if (s < 3600) return (int)(s / 60) + "m";
            if (s < 86400) return (int)(s / 3600) + "h";
            return (int)(s / 86400) + "d";
        }

        // SOLIDWORKS' own icon, read from the installed SLDWORKS.exe at run time (nothing copied or redrawn); null if not found.
        static Bitmap swLogo;
        static bool swLogoTried;
        public static Bitmap SolidWorksLogo()
        {
            if (swLogoTried) return swLogo;
            swLogoTried = true;
            try
            {
                var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                // shortcut: outside SOLIDWORKS (the preview script) assume the default install folder
                if (!exe.EndsWith("SLDWORKS.exe", StringComparison.OrdinalIgnoreCase)) exe = @"C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS\SLDWORKS.exe";
                if (System.IO.File.Exists(exe)) using (var ic = Icon.ExtractAssociatedIcon(exe)) swLogo = ic.ToBitmap();
            }
            catch (Exception) { }
            return swLogo;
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
        // Folder outline, like a project folder in a sidebar.
        public static void Folder(Graphics g, RectangleF b, Color c)
        {
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = IconPen(c, 1.4f))
                g.DrawLines(p, new[] { new PointF(b.X + 1.5f, b.Y + 4), new PointF(b.X + 6, b.Y + 4), new PointF(b.X + 7.5f, b.Y + 5.8f),
                    new PointF(b.X + 14.5f, b.Y + 5.8f), new PointF(b.X + 14.5f, b.Y + 13.5f), new PointF(b.X + 1.5f, b.Y + 13.5f), new PointF(b.X + 1.5f, b.Y + 4) });
            g.SmoothingMode = old;
        }
        public static void Chevron(Graphics g, RectangleF b, Color c, bool open)
        {
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = IconPen(c, 1.5f))
            {
                var cx = b.X + b.Width / 2f; var cy = b.Y + b.Height / 2f;
                if (open) g.DrawLines(p, new[] { new PointF(cx - 3.5f, cy - 1.5f), new PointF(cx, cy + 2), new PointF(cx + 3.5f, cy - 1.5f) });
                else g.DrawLines(p, new[] { new PointF(cx - 1.5f, cy - 3.5f), new PointF(cx + 2, cy), new PointF(cx - 1.5f, cy + 3.5f) });
            }
            g.SmoothingMode = old;
        }
        public static void Lock(Graphics g, float x, float y, Color c)
        {
            using (var p = new Pen(c, 1.3f)) g.DrawArc(p, x + 1.5f, y, 6, 7, 180, 180);
            Fill(g, new RectangleF(x, y + 4, 9, 6.5f), 1.5f, c);
        }
        public static void Note(Graphics g, float x, float y, Color c)
        {
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = IconPen(c, 1.3f)) g.DrawLines(p, new[] { new PointF(x, y), new PointF(x + 11, y), new PointF(x + 11, y + 7), new PointF(x + 5, y + 7),
                new PointF(x + 2.5f, y + 9.5f), new PointF(x + 2.5f, y + 7), new PointF(x, y + 7), new PointF(x, y) });
            g.SmoothingMode = old;
        }
        public static void Eye(Graphics g, float x, float y, Color c)
        {
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = IconPen(c, 1.2f))
            {
                g.DrawBezier(p, x, y + 4, x + 3, y - 1, x + 9, y - 1, x + 12, y + 4);
                g.DrawBezier(p, x, y + 4, x + 3, y + 9, x + 9, y + 9, x + 12, y + 4);
            }
            using (var b = new SolidBrush(c)) g.FillEllipse(b, x + 4.3f, y + 2.3f, 3.4f, 3.4f);
            g.SmoothingMode = old;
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

        // Glyph for a file type when Windows has no thumbnail: cube = part, two cubes = assembly, sheet = drawing.
        public static void FileGlyph(Graphics g, RectangleF tile, string ext, bool dim)
        {
            Fill(g, tile, tile.Width / 4.5f, Subtle);
            var c = dim ? Faint : Text;
            var cx = tile.X + tile.Width / 2; var cy = tile.Y + tile.Height / 2;
            var s = tile.Width / 28f;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(c, 1.2f) { LineJoin = LineJoin.Round })
            {
                if (ext == ".sldprt") Cube(g, p, cx, cy, 7f * s, Subtle);
                else if (ext == ".sldasm") { Cube(g, p, cx - 3.2f * s, cy - 2.4f * s, 5f * s, Subtle); Cube(g, p, cx + 3.2f * s, cy + 2.6f * s, 5f * s, Subtle); }
                else if (ext == ".slddrw")
                {
                    var r = new RectangleF(cx - 5.5f * s, cy - 7 * s, 11 * s, 14 * s);
                    g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                    g.DrawLine(p, r.X + 2.5f * s, r.Y + 8 * s, r.Right - 2.5f * s, r.Y + 8 * s);
                }
                else g.DrawRectangle(p, cx - 5 * s, cy - 6 * s, 10 * s, 12 * s);
            }
            g.SmoothingMode = old;
        }

        // A file's picture: the Windows thumbnail in a rounded tile (an app-icon look), else the glyph.
        public static void FilePicture(Graphics g, RectangleF r, Bitmap thumb, string ext, bool dim)
        {
            if (thumb == null) { FileGlyph(g, r, ext, dim); return; }
            var radius = r.Width / 4.5f;
            Fill(g, r, radius, Color.White);
            var old = g.InterpolationMode;
            var clip = g.Clip;
            using (var path = Round(r, radius))
            {
                g.SetClip(path);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(thumb, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2));
                g.Clip = clip;
            }
            g.InterpolationMode = old;
        }

        public static void Kicker(Graphics g, string text, Rectangle r, Color c, TextFormatFlags extra = 0)
        {
            TextRenderer.DrawText(g, text, Small, r, c, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | extra);
        }
    }

    // ListBox that paints itself into a back buffer, so refreshes and scrolling don't flicker.
    class BufferedList : ListBox
    {
        public BufferedList()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            using (var b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, e.ClipRectangle);
            for (var i = 0; i < Items.Count; i++)
            {
                var r = GetItemRectangle(i);
                if (r.Bottom < e.ClipRectangle.Top) continue;
                if (r.Top > e.ClipRectangle.Bottom) break;
                OnDrawItem(new DrawItemEventArgs(e.Graphics, Font, r, i, SelectedIndices.Contains(i) ? DrawItemState.Selected : DrawItemState.Default, ForeColor, BackColor));
            }
        }
    }

    // A rounded glass card; children sit inside its padding.
    class GlassPanel : Panel
    {
        public float Radius = 16;
        public GlassPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Card;
            Padding = new Padding(10, 8, 10, 10);
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            Theme.GlassCard(e.Graphics, ClientRectangle, Radius);
        }
    }

    // Rounded button. Primary = light pill on dark, secondary = dark pill with a hairline.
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
            var r = new RectangleF(0, 0, Width, Height);
            Color fill, fg;
            if (!Enabled) { fill = Parent != null ? Parent.BackColor : Theme.Card; fg = Theme.Faint; }
            else if (Primary) { fill = down ? Color.FromArgb(200, 200, 205) : hot ? Theme.AccentHover : Theme.Accent; fg = Color.FromArgb(20, 20, 22); }
            else { fill = down ? Theme.Card : hot ? Color.FromArgb(50, 50, 55) : Theme.Subtle; fg = Theme.Text; }
            Theme.Fill(g, r, 8, fill);
            if (!Primary || !Enabled) Theme.Stroke(g, r, 8, Enabled ? Theme.Border : Theme.Line);
            if (Focused) Theme.Stroke(g, r, 8, Theme.Red, 2f);
            TextRenderer.DrawText(g, Text, Font, Rectangle.Round(r), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    // Icon + text action, like a sidebar item: no frame until hovered.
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
            Height = 30;
            Width = TextRenderer.MeasureText(text, Theme.Body).Width + 36;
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
            var r = new RectangleF(0, 0, Width, Height);
            if (hot) Theme.Fill(g, r, 9, Theme.Subtle);
            if (Focused) Theme.Stroke(g, r, 9, Theme.Red, 1.5f);
            var c = Theme.Text;
            var tw = TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            var x = Math.Max(4, (Width - tw - 22) / 2);
            using (var p = Theme.IconPen(c, 1.4f)) icon(g, new Rectangle(x, (Height - 16) / 2, 16, 16), p);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x + 22, 0, Width - x - 22, Height), c, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // Pill switch with a label: red when on.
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
            Height = 38;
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
            var track = new RectangleF(2, (Height - 20) / 2f, 36, 20);
            Theme.Fill(g, track, 10, on ? Theme.Red : Color.FromArgb(74, 74, 80));
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, on ? track.Right - 17 : track.X + 3, track.Y + 3, 14, 14);
            if (Focused) Theme.Stroke(g, new RectangleF(track.X - 2, track.Y - 2, track.Width + 4, track.Height + 4), 12, Theme.Red, 1.5f);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(48, 0, Width - 50, Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // Segmented control (views) with counts: a dark rounded track, the selected segment a lighter pill.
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
            Height = 32;
            Font = new Font("Segoe UI Semibold", 9f);
        }
        RectangleF Seg(int i) { var w = (Width - 6f) / Tabs.Count; return new RectangleF(3 + i * w, 3, w, Height - 6); }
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
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            Theme.Fill(g, new RectangleF(0, 0, Width, Height), 11, Color.FromArgb(20, 20, 23));
            for (var i = 0; i < Tabs.Count; i++)
            {
                var s = Seg(i);
                var on = i == selected;
                if (on) { Theme.Fill(g, s, 8, Theme.BlueSoft); Theme.Stroke(g, s, 8, Focused ? Theme.Red : Theme.Blue, 1.2f); }
                var label = Tabs[i];
                var count = Counts[i].ToString();
                var lw = TextRenderer.MeasureText(g, label, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                var cw = TextRenderer.MeasureText(g, count, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width;
                var x = (int)(s.X + (s.Width - lw - cw - 5) / 2);
                TextRenderer.DrawText(g, label, Font, new Rectangle(x, 0, lw + 2, Height), on ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, count, Theme.Small, new Rectangle(x + lw + 5, 0, cw + 2, Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    // Search box: a dark rounded field with a magnifier, a placeholder and a clear button.
    class GlassSearch : Control
    {
        static readonly Color FieldColor = Color.FromArgb(22, 22, 25);
        readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, Font = Theme.Body, BackColor = Color.FromArgb(22, 22, 25), ForeColor = Theme.Text, AccessibleName = "Search files" };
        public event EventHandler QueryChanged;
        public string Query { get { return box.Text.Trim(); } }
        public bool HasFocus { get { return box.Focused; } }

        public GlassSearch(string placeholder)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 34;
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
            box.SetBounds(34, (Height - box.Height) / 2, Math.Max(10, Width - 34 - 32), box.Height);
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
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            var r = new RectangleF(0, 0, Width, Height);
            Theme.Fill(g, r, 10, FieldColor);
            Theme.Stroke(g, r, 10, box.Focused ? Theme.Muted : Theme.Border);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.IconPen(Theme.Muted, 1.5f))
            {
                g.DrawEllipse(p, 12, Height / 2f - 6, 9, 9);
                g.DrawLine(p, 19.5f, Height / 2f + 2, 23.5f, Height / 2f + 6);
            }
            if (!box.Visible)
            {
                TextRenderer.DrawText(g, hint, Theme.Body, new Rectangle(34, 0, Width - 90, Height), Theme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "Ctrl+F", Theme.Small, new Rectangle(0, 0, Width - 12, Height), Theme.Faint,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
            }
            if (box.Text.Length > 0)
            {
                var c = ClearRect;
                using (var p = Theme.IconPen(Theme.Muted, 1.5f))
                {
                    g.DrawLine(p, c.X + 6, c.Y + 6, c.X + 14, c.Y + 14);
                    g.DrawLine(p, c.X + 14, c.Y + 6, c.X + 6, c.Y + 14);
                }
            }
        }
    }

    // "Open in SOLIDWORKS": the file you're working on, with its status and a one-click Lock or Ask to release.
    class ActiveStrip : Control
    {
        public string FileName = "", Detail = "", Ext = "";
        public string Who;             // teammate holding the lock, if any
        public Bitmap Thumb;
        public readonly GlassButton Action = new GlassButton("Lock", true) { Width = 84, Height = 30 };

        public ActiveStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 64;
            Controls.Add(Action);
            AccessibleName = "File open in SOLIDWORKS";
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            Action.SetBounds(Width - Action.Width - 10, (Height - Action.Height) / 2, Action.Width, Action.Height);
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            var box = new RectangleF(0, 0, Width, Height);
            Theme.Fill(g, box, 12, Theme.Subtle);
            Theme.Stroke(g, box, 12, Theme.Border);
            Theme.FilePicture(g, new RectangleF(10, 12, 40, 40), Thumb, Ext, false);
            var tw = Action.Visible ? Action.Left - 70 : Width - 70;
            TextRenderer.DrawText(g, "OPEN IN SOLIDWORKS", Theme.Label, new Rectangle(60, 9, tw, 14), Theme.Faint, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, FileName, Theme.Bold, new Rectangle(60, 23, tw, 18), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Detail, Theme.Small, new Rectangle(60, 41, tw, 16), Who != null ? Theme.Red : Theme.Muted,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    // Notification at the top: a teammate is waiting for your file, a file you asked for is free, or a note for you.
    class AlertBanner : Control
    {
        public string Title = "", Body = "";
        public readonly GlassButton Act = new GlassButton("", true) { Width = 110, Height = 30 };
        public readonly GlassButton Dismiss = new GlassButton("Dismiss", false) { Width = 80, Height = 30 };

        public AlertBanner()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 100;
            Controls.Add(Act);
            Controls.Add(Dismiss);
            AccessibleRole = AccessibleRole.Alert;
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            // buttons on their own line under the text, lined up with it
            Act.SetBounds(26, Height - 40, Act.Width, 28);
            Dismiss.SetBounds(Act.Right + 8, Height - 40, Dismiss.Width, 28);
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Backdrop);
            var r = new Rectangle(8, 10, Width - 16, Height - 10);
            Theme.Fill(g, r, 8, Theme.Card);
            Theme.Stroke(g, r, 8, Theme.Border);
            Theme.Fill(g, new RectangleF(r.X, r.Y + 10, 3, r.Height - 20), 1.5f, Theme.Red);   // one red edge marks it as needing you
            TextRenderer.DrawText(g, Title, Theme.Bold, new Rectangle(r.X + 18, r.Y + 10, r.Width - 30, 20), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Body, Theme.Small, new Rectangle(r.X + 18, r.Y + 30, r.Width - 30, 18), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    // Header: the project title and status like a page heading, with round avatars of who's online.
    class Header : Control
    {
        public string Project = "", StatusText = "Starting...", Me = "";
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
            g.Clear(Theme.Backdrop);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var people = Online.Take(4).ToList();
            var avatarsW = people.Count > 0 ? 26 + (people.Count - 1) * 18 : 0;
            var tw = Width - 34 - avatarsW;
            // logo row: the SOLIDWORKS icon (blue hex mark if it can't be found), the name and version, a hairline under it
            var logo = Theme.SolidWorksLogo();
            if (logo != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(logo, new Rectangle(12, 8, 24, 24));
            }
            else
            {
                var hex = new PointF[6];
                for (var i = 0; i < 6; i++) { var a = Math.PI / 3 * i - Math.PI / 2; hex[i] = new PointF(24 + 11 * (float)Math.Cos(a), 20 + 11 * (float)Math.Sin(a)); }
                using (var p = new Pen(Theme.Blue, 2.2f) { LineJoin = LineJoin.Round }) g.DrawPolygon(p, hex);
                TextRenderer.DrawText(g, "S", Theme.Bold, new Rectangle(13, 9, 23, 23), Theme.Blue, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            var bw = TextRenderer.MeasureText(g, "SolidSync", Theme.Brand, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, "SolidSync", Theme.Brand, new Rectangle(44, 6, bw + 2, 28), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, SwAddin.Version, Theme.Brand, new Rectangle(50 + bw, 6, Width - bw - 60, 28), Theme.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            using (var p = new Pen(Theme.Line)) g.DrawLine(p, 12, 40, Width - 12, 40);
            // the project like a page heading, then one muted line with a status dot
            TextRenderer.DrawText(g, Project == "" ? "Not connected" : Project, Theme.Heading, new Rectangle(12, 48, tw, 30), Theme.Text,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            var live = StatusDot == Theme.Accent;
            using (var b = new SolidBrush(live || StatusDot == Theme.Red ? Theme.Red : Theme.Muted)) g.FillEllipse(b, 14, 84, 6, 6);
            TextRenderer.DrawText(g, StatusText, Theme.Small, new Rectangle(26, 78, tw - 14, 18), Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            var x = Width - 14 - avatarsW;
            foreach (var name in people)
            {
                var r = new RectangleF(x, 56, 26, 26);
                var mine = string.Equals(name, Me, StringComparison.OrdinalIgnoreCase);
                using (var b = new SolidBrush(mine ? Theme.Red : Color.FromArgb(58, 58, 64))) g.FillEllipse(b, r);
                using (var p = new Pen(Theme.Backdrop, 2f)) g.DrawEllipse(p, r);
                TextRenderer.DrawText(g, Theme.Initials(name), Theme.Label, Rectangle.Round(r), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                x += 18;
            }
        }
    }

    // The lock summary: a rounded row with a red dot saying how many files are locked and by whom.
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
            g.Clear(Theme.Backdrop);
            // a glass card: red dot + "4 locked", then each holder as an avatar chip with their count
            Theme.GlassCard(g, new Rectangle(0, 0, Width, Height), 10);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var cy = Height / 2f;
            using (var b = new SolidBrush(Theme.Red)) g.FillEllipse(b, 13, cy - 4, 8, 8);
            var head = Count + " locked";
            var hw = TextRenderer.MeasureText(g, head, Theme.Bold, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, head, Theme.Bold, new Rectangle(29, 0, hw + 4, Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            var x = Width - 10f;
            foreach (var h in Enumerable.Reverse(Holders))
            {
                var n = h.Value.ToString();
                var nw = TextRenderer.MeasureText(g, n, Theme.Bold, Size.Empty, TextFormatFlags.NoPadding).Width;
                if (x - nw - 26 < 29 + hw + 10) break;   // out of room: the click-through list has everyone
                TextRenderer.DrawText(g, n, Theme.Bold, new Rectangle((int)(x - nw), 0, nw + 2, Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                var dot = new RectangleF(x - nw - 24, cy - 10, 20, 20);
                using (var b = new SolidBrush(h.Key == "You" ? Theme.Red : Color.FromArgb(62, 62, 68))) g.FillEllipse(b, dot);
                TextRenderer.DrawText(g, h.Key == "You" ? "You".Substring(0, 1) : Theme.Initials(h.Key), Theme.Label, Rectangle.Round(dot), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                x = dot.X - 12;
            }
        }
    }

    // "Your work": the files you are editing or drafting, each with Release or Publish.
    class Bench : Control
    {
        public class Item { public string Rel, Name, Detail, Ext; public bool Draft; public Bitmap Thumb; }
        public List<Item> Items = new List<Item>();
        public event Action<string, bool> Act;   // (rel, isDraft): Publish for a draft, else Release
        public event Action<string> Pick;        // select the file in the list
        const int RowH = 50, Gap = 6, Head = 22, MaxRows = 3;
        int hotButton = -1;

        public Bench()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Top;
            AccessibleName = "Your work: files you are editing";
        }
        public int WantedHeight { get { var n = Math.Min(MaxRows, Items.Count); return n == 0 ? 0 : Head + n * (RowH + Gap) + (Items.Count > MaxRows ? 16 : 0); } }
        Rectangle RowRect(int i) { return new Rectangle(0, Head + i * (RowH + Gap), Width, RowH); }
        Rectangle ButtonRect(int i) { var r = RowRect(i); return new Rectangle(r.Right - 86, r.Y + 10, 76, 30); }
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
            TextRenderer.DrawText(g, "YOUR BENCH", Theme.Label, new Rectangle(4, 0, Width / 2, Head - 4), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Items.Count + (Items.Count == 1 ? " FILE" : " FILES"), Theme.Label, new Rectangle(0, 0, Width - 4, Head - 4), Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
            for (var i = 0; i < Math.Min(MaxRows, Items.Count); i++)
            {
                var it = Items[i];
                var r = RowRect(i);
                Theme.GlassCard(g, r, 14);
                Theme.FilePicture(g, new RectangleF(r.X + 9, r.Y + 8, 34, 34), it.Thumb, it.Ext, false);
                var tw = r.Width - 52 - 94;
                TextRenderer.DrawText(g, it.Name, Theme.Bold, new Rectangle(r.X + 52, r.Y + 8, tw, 18), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, it.Detail, Theme.Small, new Rectangle(r.X + 52, r.Y + 27, tw, 16), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                var b = ButtonRect(i);
                var hot = i == hotButton;
                if (it.Draft) Theme.Fill(g, b, 10, hot ? Theme.AccentHover : Theme.Accent);
                else { Theme.Fill(g, b, 10, hot ? Color.FromArgb(50, 50, 55) : Theme.Subtle); Theme.Stroke(g, b, 10, Theme.Border); }
                TextRenderer.DrawText(g, it.Draft ? "Publish" : "Release", Theme.Bold, b, it.Draft ? Color.FromArgb(20, 20, 22) : Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (Items.Count > MaxRows)
                TextRenderer.DrawText(g, "+ " + (Items.Count - MaxRows) + " more of yours in the list", Theme.Small,
                    new Rectangle(6, Head + MaxRows * (RowH + Gap) - 2, Width, 16), Theme.Muted, TextFormatFlags.NoPadding);
        }
    }

    // A sidebar item: icon + label, an optional glowing badge, a selected pill; Pill = the bottom "Settings" style.
    class NavItem : Control
    {
        readonly Action<Graphics, Rectangle, Pen> icon;
        public string Badge;
        public bool BadgeLive, Selected, Pill;
        bool hot;
        public NavItem(string text, Action<Graphics, Rectangle, Pen> icon)
        {
            this.icon = icon;
            Text = text;
            AccessibleName = text;
            AccessibleRole = AccessibleRole.PushButton;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            Height = 42;
            Dock = DockStyle.Top;
        }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty); base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 3, Width, Height - 6);
            if (Pill) { using (var p = new Pen(Theme.Line)) g.DrawLine(p, 6, 0, Width - 6, 0); if (hot) Theme.Fill(g, r, 6, Theme.Hover); }
            else if (Selected) Theme.Fill(g, r, 6, Theme.AccentSoft);
            else if (hot) Theme.Fill(g, r, 6, Theme.Hover);
            if (Focused) Theme.Stroke(g, r, 6, Theme.Red, 1.5f);
            using (var p = Theme.IconPen(Theme.Text, 1.4f)) icon(g, new Rectangle(14, (Height - 16) / 2, 16, 16), p);
            TextRenderer.DrawText(g, Text, Theme.Item, new Rectangle(44, 0, Width - 44, Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (Pill) Theme.Chevron(g, new RectangleF(Width - 26, Height / 2f - 8, 16, 16), Theme.Text, false);
            if (string.IsNullOrEmpty(Badge)) return;
            // plain status text with a small dot: red when live, grey otherwise
            var bw = TextRenderer.MeasureText(g, Badge, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width;
            var bx = Width - bw - 12;
            using (var br = new SolidBrush(BadgeLive ? Theme.Red : Theme.Faint)) g.FillEllipse(br, bx - 11, Height / 2f - 3, 6, 6);
            TextRenderer.DrawText(g, Badge, Theme.Small, new Rectangle(bx, 0, bw + 2, Height), Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    // A small section heading in the sidebar ("Files") with an icon button on the right.
    class SectionHead : Control
    {
        public event EventHandler IconClick;
        public SectionHead()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 32;
            Dock = DockStyle.Top;
        }
        Rectangle IconRect { get { return new Rectangle(Width - 34, (Height - 24) / 2, 24, 24); } }
        protected override void OnMouseMove(MouseEventArgs e) { Cursor = IconRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default; base.OnMouseMove(e); }
        protected override void OnMouseClick(MouseEventArgs e) { if (IconRect.Contains(e.Location)) { var h = IconClick; if (h != null) h(this, EventArgs.Empty); } base.OnMouseClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            TextRenderer.DrawText(g, Text, Theme.Small, new Rectangle(14, 0, Width - 60, Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            var r = IconRect;
            Theme.Folder(g, new RectangleF(r.X + 2, r.Y + 4, 16, 16), Theme.Muted);
            using (var p = Theme.IconPen(Theme.Muted, 1.3f)) { g.DrawLine(p, r.X + 17, r.Y + 3, r.X + 17, r.Y + 9); g.DrawLine(p, r.X + 14, r.Y + 6, r.X + 20, r.Y + 6); }
        }
    }

    // "Your work", laid out like a skills page: a big title, a line of help, then each file as an
    // app-icon tile with its name, a two-line description and a switch (on = you're editing it).
    class WorkCards : Control
    {
        public class Item { public string Rel, Name, Detail, Ext; public Bitmap Thumb; public bool On, Draft, Other; }
        public List<Item> Items = new List<Item>();
        public event Action<Item> Flip;
        public event Action<string> Pick;
        const int Head = 28, RowH = 50, MaxRows = 3;

        public WorkCards()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Bottom;
            AccessibleName = "Your work";
        }
        public int WantedHeight { get { return Head + Math.Max(1, Math.Min(MaxRows, Items.Count)) * RowH + 2; } }
        Rectangle RowRect(int i) { return new Rectangle(0, Head + i * RowH, Width, RowH); }
        Rectangle SwitchRect(int i) { var r = RowRect(i); return new Rectangle(r.Right - 42, r.Y + (RowH - 20) / 2, 36, 20); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var hand = false;
            for (var i = 0; i < Math.Min(MaxRows, Items.Count); i++) if (RowRect(i).Contains(e.Location)) hand = true;
            Cursor = hand ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            for (var i = 0; i < Math.Min(MaxRows, Items.Count); i++)
            {
                if (SwitchRect(i).Contains(e.Location)) { var h = Flip; if (h != null) h(Items[i]); return; }
                if (RowRect(i).Contains(e.Location)) { var p = Pick; if (p != null) p(Items[i].Rel); return; }
            }
            base.OnMouseClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Backdrop);
            TextRenderer.DrawText(g, "Your work", Theme.Bold, new Point(6, 6), Theme.Text, TextFormatFlags.NoPadding);
            var hw = TextRenderer.MeasureText(g, "Your work", Theme.Bold, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, "On to edit, off to hand it back", Theme.Small, new Rectangle(14 + hw, 7, Width - hw - 80, 16), Theme.Muted,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            if (Items.Count == 0)
            {
                TextRenderer.DrawText(g, "Open a part in SOLIDWORKS and it shows up here.", Theme.Small, new Rectangle(6, Head + 4, Width - 12, 18), Theme.Muted, TextFormatFlags.NoPadding);
                return;
            }
            for (var i = 0; i < Math.Min(MaxRows, Items.Count); i++)
            {
                var it = Items[i];
                var r = RowRect(i);
                if (i > 0) using (var p = new Pen(Theme.Line)) g.DrawLine(p, r.X + 50, r.Y, r.Right - 6, r.Y);
                var tile = new RectangleF(r.X + 6, r.Y + (RowH - 34) / 2f, 34, 34);
                Theme.FilePicture(g, tile, it.Thumb, it.Ext, false);
                var tw = r.Width - 52 - 52;
                TextRenderer.DrawText(g, it.Name, Theme.Body, new Rectangle(r.X + 50, r.Y + 5, tw, 18), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, it.Detail, Theme.Small, new Rectangle(r.X + 50, r.Y + 22, tw, 27), it.Other ? Theme.Red : Theme.Muted,
                    TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                var s = SwitchRect(i);
                Theme.Fill(g, s, s.Height / 2f, it.On ? Theme.Red : Theme.Border);
                var knob = new RectangleF(it.On ? s.Right - s.Height + 3 : s.X + 3, s.Y + 3, s.Height - 6, s.Height - 6);
                using (var b = new SolidBrush(Theme.Text)) g.FillEllipse(b, knob);
            }
            if (Items.Count > MaxRows)
                TextRenderer.DrawText(g, "+ " + (Items.Count - MaxRows) + " more", Theme.Small, new Point(Width - 60, 8), Theme.Muted, TextFormatFlags.NoPadding);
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
            Height = 46;
            Dock = DockStyle.Top;
            AccessibleName = "Selected file";
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            if (FileName == "")
            {
                TextRenderer.DrawText(g, "Select a file to see who has it and what changed.", Theme.Small, new Rectangle(0, 0, Width, Height), Theme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                return;
            }
            Theme.FilePicture(g, new RectangleF(0, 3, 40, 40), Thumb, Ext, false);
            TextRenderer.DrawText(g, FileName, Theme.Bold, new Rectangle(52, 1, Width - 52, 18), Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Line1, Theme.Small, new Rectangle(52, 19, Width - 52, 14), Teammate ? Theme.Red : Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Line2, Theme.Small, new Rectangle(52, 33, Width - 52, 14), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }
}
