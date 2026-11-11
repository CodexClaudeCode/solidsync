using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SolidSync
{
    class FileRow
    {
        public string Kind = "file";   // file | section
        public string Section;         // section title, or the outside path for State "outside"
        public ServerFile F;           // null for a reference that isn't on the server
        public string Name, Rel;       // display name, project path (null if outside)
        public int Have, Depth, Children;
        public string State = "none";  // mine | other | update | outside | none
        public bool Expandable, Expanded;
        public bool IsOpen;            // open in SOLIDWORKS right now
        public string Parent;          // search results: the assembly that uses this part
    }

    // Side panel inside SOLIDWORKS.
    public class TaskPaneControl : UserControl
    {
        public Func<string, List<string>> DependencyProvider; // full path -> referenced full paths (set by the add-in)
        readonly SwAddin addin;
        readonly Header header = new Header();
        readonly GlassTabs tabs = new GlassTabs("Assemblies", "Other parts") { Dock = DockStyle.Top };
        readonly GlassSearch search = new GlassSearch("Search files by name...") { Dock = DockStyle.Top };
        readonly ActiveStrip strip = new ActiveStrip { Dock = DockStyle.Top, Visible = false };
        readonly AlertBanner banner = new AlertBanner { Dock = DockStyle.Top, Visible = false };
        string stripMode = "lock"; // what the strip's button does: lock | release | ask
        readonly Dictionary<string, string> parentOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<string> openRels = new List<string>();
        string activeRel;
        bool selectActive;
        readonly ListBox files = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawVariable, BorderStyle = BorderStyle.None,
            IntegralHeight = false, BackColor = Theme.Card, AccessibleName = "Project files" };
        readonly Label empty = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted,
            BackColor = Theme.Card, Padding = new Padding(20) };
        readonly ListBox activity = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Card,
            IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 21, SelectionMode = SelectionMode.None, TabStop = false,
            AccessibleName = "Activity" };
        readonly GlassToggle pause = new GlassToggle("Pause teammates' updates") { Dock = DockStyle.Bottom };
        readonly GlassButton lockBtn, releaseBtn, historyBtn;
        readonly List<string> localNotes = new List<string>();
        readonly ToolTip tips = new ToolTip();
        readonly HashSet<string> collapsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, KeyValuePair<long, List<string>>> depCache = new Dictionary<string, KeyValuePair<long, List<string>>>(StringComparer.OrdinalIgnoreCase);
        SyncEngine last;
        string me = "";
        int hover = -1;

        public TaskPaneControl(SwAddin addin)
        {
            this.addin = addin;
            Font = Theme.Body;
            BackColor = Theme.Backdrop;
            ForeColor = Theme.Text;
            Padding = new Padding(10, 10, 10, 8);

            // actions: three glass buttons + quiet links
            var actions = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Theme.Backdrop, Padding = new Padding(0, 10, 0, 0) };
            var main = new TableLayoutPanel { Dock = DockStyle.Top, Height = 36, ColumnCount = 3, BackColor = Theme.Backdrop };
            for (var i = 0; i < 3; i++) main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            lockBtn = Btn("Lock", "Take the edit lock so you can change and save the selected file", true, (s, e) => WithSelected(addin.LockFromPane));
            releaseBtn = Btn("Release", "Let teammates edit the selected file", false, (s, e) => WithSelected(addin.ReleaseFromPane));
            historyBtn = Btn("History", "Every saved version of the selected file; restore one", false, (s, e) => WithSelected(ShowHistory));
            foreach (var b in new[] { lockBtn, releaseBtn, historyBtn }) { b.Dock = DockStyle.Fill; b.Margin = new Padding(0, 0, 6, 0); main.Controls.Add(b); }
            historyBtn.Margin = Padding.Empty;
            var quiet = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(0, 4, 0, 0), BackColor = Theme.Backdrop };
            quiet.Controls.Add(Link("Sync now", "Check the server right away", Theme.IconSync, () => { if (addin != null && addin.Engine != null) addin.Engine.RequestSync(); }));
            quiet.Controls.Add(Link("Upload new", "Upload files you copied into the project folder", Theme.IconUpload, () =>
            {
                if (addin != null && addin.Engine != null) { addin.Engine.RequestUploadNew(); Notice("Uploading new files..."); }
            }));
            quiet.Controls.Add(Link("Settings", "Server, team key, your name, project, folder, autosave", Theme.IconSettings, () => { if (addin != null) OpenSettings(); }));
            actions.Controls.Add(quiet);
            actions.Controls.Add(main);

            // files card: tabs + list
            var filesCard = new GlassPanel { Dock = DockStyle.Fill, Padding = new Padding(8, 8, 8, 12) };
            tabs.SelectedChanged += (s, e) => { if (last != null) RefreshFrom(last); };
            files.MeasureItem += (s, e) =>
            {
                var row = e.Index >= 0 && e.Index < files.Items.Count ? files.Items[e.Index] as FileRow : null;
                e.ItemHeight = row == null ? 40 : row.Kind == "section" ? 28 : row.Depth == 0 ? 48 : 40;
            };
            files.DrawItem += DrawFile;
            files.SelectedIndexChanged += (s, e) => { UpdateButtons(); files.Invalidate(); };
            files.DoubleClick += (s, e) => { var r = files.SelectedItem as FileRow; if (r != null && r.Rel != null && addin != null) addin.OpenFromPane(r.Rel); };
            files.MouseMove += (s, e) =>
            {
                var i = files.IndexFromPoint(e.Location);
                if (i == hover) return;
                hover = i;
                files.Invalidate();
                var row = i >= 0 ? files.Items[i] as FileRow : null;
                tips.SetToolTip(files, row != null && row.Kind == "file" ? Tip(row) : "");
            };
            files.MouseLeave += (s, e) => { hover = -1; files.Invalidate(); };
            files.MouseDown += (s, e) =>
            {
                var i = files.IndexFromPoint(e.Location);
                if (i < 0) return;
                var row = files.Items[i] as FileRow;
                if (row != null && row.Expandable && e.X < 36 + row.Depth * 18) { Toggle(row); return; }
                if (e.Button == MouseButtons.Right) files.SelectedIndex = i;
            };
            files.KeyDown += (s, e) =>
            {
                var row = files.SelectedItem as FileRow;
                if (row == null) return;
                if (row.Expandable && ((e.KeyCode == Keys.Left && row.Expanded) || (e.KeyCode == Keys.Right && !row.Expanded))) { Toggle(row); e.Handled = true; }
                if (e.KeyCode == Keys.Enter && row.Rel != null && addin != null) addin.OpenFromPane(row.Rel);
            };
            files.Resize += (s, e) => files.Invalidate();
            var menu = new ContextMenuStrip { ShowImageMargin = false };
            menu.Items.Add("Open in SOLIDWORKS", null, (s, e) => WithSelected(addin.OpenFromPane));
            menu.Items.Add("Lock (edit it)", null, (s, e) => WithSelected(addin.LockFromPane));
            menu.Items.Add("Release", null, (s, e) => WithSelected(addin.ReleaseFromPane));
            menu.Items.Add("Ask to release", null, (s, e) => WithSelected(AskRelease));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("History...", null, (s, e) => WithSelected(ShowHistory));
            files.ContextMenuStrip = menu;
            search.QueryChanged += (s, e) => { if (last != null) RefreshFrom(last); };
            strip.Action.Click += (s, e) =>
            {
                if (activeRel == null || addin == null) return;
                if (stripMode == "ask") AskRelease(activeRel);
                else if (stripMode == "lock") addin.LockFromPane(activeRel);
                else addin.ReleaseFromPane(activeRel);
                if (last != null) RefreshFrom(last);
            };
            var poll = new Timer { Interval = 1500 }; // what's open in SOLIDWORKS changes without any server event
            poll.Tick += (s, e) => PollOpen();
            Disposed += (s, e) => poll.Dispose();
            poll.Start();
            filesCard.Controls.Add(files);
            filesCard.Controls.Add(empty);
            filesCard.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Theme.Card });
            filesCard.Controls.Add(tabs);
            filesCard.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Theme.Card });
            filesCard.Controls.Add(search);
            filesCard.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Theme.Card, Name = "stripGap" });
            filesCard.Controls.Add(strip);

            // activity card
            var activityCard = new GlassPanel { Dock = DockStyle.Bottom, Height = 136, Padding = new Padding(14, 10, 12, 12) };
            var actTitle = new Label { Text = "ACTIVITY", Dock = DockStyle.Top, Height = 20, ForeColor = Theme.Muted, Font = Theme.Label,
                BackColor = Theme.Card, TextAlign = ContentAlignment.TopLeft };
            activity.DrawItem += DrawActivity;
            activityCard.Controls.Add(activity);
            activityCard.Controls.Add(actTitle);

            tips.SetToolTip(pause, "Hold teammates' changes so nothing reloads while you work. Turn off to catch up.");
            pause.CheckedChanged += (s, e) =>
            {
                if (addin == null || addin.Engine == null || addin.Engine.Paused == pause.Checked) return;
                addin.Engine.Paused = pause.Checked;
                if (!pause.Checked) addin.Engine.RequestSync();
                Notice(pause.Checked ? "Paused: teammates' changes will wait." : "Catching up on teammates' changes...");
            };

            // dock order: fill first, then bottom edge outward, then top edge outward
            Controls.Add(filesCard);
            Controls.Add(Gap(DockStyle.Bottom, 8));
            Controls.Add(activityCard);
            Controls.Add(Gap(DockStyle.Bottom, 4));
            Controls.Add(pause);
            Controls.Add(Gap(DockStyle.Top, 4));
            Controls.Add(actions);
            Controls.Add(header);
            Controls.Add(banner);
            banner.Dismiss.Click += (s, e) => banner.Visible = false;
            ShowSetupNeeded("click Settings to connect to your team");
        }

        static Panel Gap(DockStyle dock, int size)
        {
            return new Panel { Dock = dock, Height = size, BackColor = Theme.Backdrop };
        }

        GlassButton Btn(string text, string tip, bool primary, EventHandler onClick)
        {
            var b = new GlassButton(text, primary);
            tips.SetToolTip(b, tip);
            if (onClick != null) b.Click += onClick;
            return b;
        }

        IconLink Link(string text, string tip, Action<Graphics, Rectangle, Pen> icon, Action onClick)
        {
            var l = new IconLink(text, icon);
            tips.SetToolTip(l, tip);
            l.Click += (s, e) => onClick();
            return l;
        }

        // ---------------- tree

        List<string> Deps(SyncEngine e, string rel)
        {
            if (DependencyProvider == null) return new List<string>();
            var full = e.FullPath(rel);
            if (!File.Exists(full)) return new List<string>();
            var stamp = File.GetLastWriteTimeUtc(full).Ticks;
            KeyValuePair<long, List<string>> hit;
            if (depCache.TryGetValue(full, out hit) && hit.Key == stamp) return hit.Value;
            var deps = DependencyProvider(full) ?? new List<string>();
            depCache[full] = new KeyValuePair<long, List<string>>(stamp, deps);
            return deps;
        }

        static bool IsContainer(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".sldasm" || ext == ".slddrw";
        }

        // Builds both tabs: [0] assemblies (and drawings) with their parts nested, [1] files no assembly uses.
        List<FileRow>[] BuildRows(SyncEngine e)
        {
            var byKey = e.Files().ToDictionary(f => f.Path.ToLowerInvariant(), f => f);
            Func<ServerFile, FileRow> row = f =>
            {
                var have = e.LocalVersion(f.Path);
                return new FileRow { F = f, Name = Path.GetFileName(f.Path), Rel = f.Path, Have = have,
                    State = f.LockedBy == me ? "mine" : f.LockedBy != null ? "other" : have < f.Version ? "update" : "none" };
            };
            parentOf.Clear();
            var children = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in byKey.Values.Where(f => IsContainer(f.Path)))
            {
                var list = new List<string>();
                foreach (var dep in Deps(e, f.Path))
                {
                    var rel = e.Rel(dep);
                    if (rel == null) { list.Add("!" + dep); continue; } // used from outside the project folder
                    if (!list.Contains(rel, StringComparer.OrdinalIgnoreCase)) list.Add(rel);
                    used.Add(rel);
                    if (!parentOf.ContainsKey(rel)) parentOf[rel] = Path.GetFileName(f.Path);
                }
                children[f.Path] = list;
            }

            var tree = new List<FileRow>();
            Action<string, int, HashSet<string>> add = null;
            add = (rel, depth, path) =>
            {
                ServerFile f;
                if (rel.StartsWith("!"))
                {
                    tree.Add(new FileRow { Name = Path.GetFileName(rel.Substring(1)), Depth = depth, State = "outside", Section = rel.Substring(1) });
                    return;
                }
                if (!byKey.TryGetValue(rel.ToLowerInvariant(), out f))
                {
                    tree.Add(new FileRow { Name = Path.GetFileName(rel), Depth = depth, State = "outside", Section = "not uploaded yet" });
                    return;
                }
                var r = row(f);
                r.Depth = depth;
                List<string> kids;
                if (children.TryGetValue(f.Path, out kids) && kids.Count > 0 && depth < 5 && !path.Contains(f.Path))
                {
                    r.Expandable = true;
                    r.Children = kids.Count;
                    r.Expanded = !collapsed.Contains(f.Path);
                    tree.Add(r);
                    if (!r.Expanded) return;
                    var next = new HashSet<string>(path, StringComparer.OrdinalIgnoreCase) { f.Path };
                    foreach (var k in kids.OrderBy(k => IsContainer(k.TrimStart('!')) ? 0 : 1).ThenBy(k => Path.GetFileName(k))) add(k, depth + 1, next);
                }
                else tree.Add(r);
            };
            var tops = byKey.Values.Where(f => IsContainer(f.Path) && !used.Contains(f.Path)).ToList();
            var asms = tops.Where(f => f.Path.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Path).ToList();
            var drws = tops.Except(asms).OrderBy(f => f.Path).ToList();
            foreach (var t in asms) add(t.Path, 0, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            if (drws.Count > 0)
            {
                tree.Add(new FileRow { Kind = "section", Section = "DRAWINGS" });
                foreach (var t in drws) add(t.Path, 0, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            }

            var loose = byKey.Values.Where(f => !IsContainer(f.Path) && !used.Contains(f.Path)).OrderBy(f => f.Path).Select(row).ToList();
            return new[] { tree, loose };
        }

        void Toggle(FileRow row)
        {
            if (row.Expanded) collapsed.Add(row.Rel); else collapsed.Remove(row.Rel);
            if (last != null) RefreshFrom(last);
        }

        // ---------------- painting

        void DrawFile(object sender, DrawItemEventArgs e)
        {
            var g = e.Graphics;
            var r = e.Bounds;
            using (var b = new SolidBrush(Theme.Card)) g.FillRectangle(b, r);
            if (e.Index < 0 || e.Index >= files.Items.Count) return;
            var row = (FileRow)files.Items[e.Index];
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (row.Kind == "section")
            {
                TextRenderer.DrawText(g, row.Section, Theme.Label, new Rectangle(r.X + 8, r.Y, r.Width - 16, r.Height - 5), Theme.Muted,
                    TextFormatFlags.Bottom | TextFormatFlags.NoPadding);
                return;
            }

            var selected = (e.State & DrawItemState.Selected) != 0;
            var tile = new RectangleF(r.X + 1.5f, r.Y + 1.5f, r.Width - 3, r.Height - 3);
            if (selected)
            {
                using (var path = Theme.Round(tile, 9))
                using (var b = new LinearGradientBrush(tile, Color.FromArgb(240, 240, 243), Color.FromArgb(232, 232, 236), 90f)) g.FillPath(b, path);
                Theme.Stroke(g, tile, 9, Color.FromArgb(222, 223, 228));
            }
            else if (e.Index == hover) Theme.Fill(g, tile, 9, Theme.Hover);
            if (row.State == "mine" || row.State == "other")
                Theme.Fill(g, new RectangleF(r.X + 2, r.Y + 10, 3, r.Height - 20), 1.5f, row.State == "mine" ? Theme.Accent : Theme.Red);

            var indent = 8 + row.Depth * 18;
            if (row.Depth > 0)
                using (var p = new Pen(Theme.Border))
                {
                    var gx = indent - 7;
                    var mid = r.Y + r.Height / 2;
                    var next = e.Index + 1 < files.Items.Count ? files.Items[e.Index + 1] as FileRow : null;
                    g.DrawLine(p, gx, r.Y, gx, next != null && next.Kind == "file" && next.Depth >= row.Depth ? r.Bottom : mid);
                    g.DrawLine(p, gx, mid, gx + 6, mid);
                }
            if (row.Expandable) Theme.Chevron(g, new RectangleF(indent, r.Y + (r.Height - 16) / 2f, 16, 16), Theme.Muted, row.Expanded);
            var glyphX = indent + (row.Expandable ? 18 : row.Depth == 0 ? 2 : 2);

            var ext = Path.GetExtension(row.Name).ToLowerInvariant();
            var gs = row.Depth == 0 ? 30f : 26f;
            var glyph = new RectangleF(r.X + glyphX, r.Y + (r.Height - gs) / 2, gs, gs);
            Theme.FileGlyph(g, glyph, ext, row.State == "outside");

            var right = r.Right - 10;
            var cy = r.Y + r.Height / 2;
            var pillLeft = right;
            // teammates who have this file open right now (not locked, just open): small initials, so you see them coming
            var watchers = row.F == null ? new List<string>() : row.F.OpenBy.Where(n => n != me && n != row.F.LockedBy).Take(3).ToList();
            if (row.State == "mine") pillLeft = Theme.Pill(g, "Editing", Color.White, Theme.Accent, right, cy);
            else if (row.State == "other") { pillLeft = Theme.Pill(g, row.F.LockedBy, Theme.Red, Theme.RedSoft, right, cy); Theme.Lock(g, pillLeft - 14, cy - 6, Theme.Red); pillLeft -= 16; }
            else if (row.State == "update") pillLeft = Theme.Pill(g, "Update", Theme.Text, Color.White, right, cy, Theme.Border);
            else if (row.State == "outside") pillLeft = Theme.Pill(g, "Not synced", Theme.Red, Color.White, right, cy, Theme.Red);

            for (var i = 0; i < watchers.Count; i++)
            {
                var av = new RectangleF(pillLeft - 22 - i * 14, cy - 9, 18, 18);
                using (var b = new LinearGradientBrush(av, Color.FromArgb(72, 74, 80), Color.FromArgb(26, 27, 31), 90f)) g.FillEllipse(b, av);
                using (var p = new Pen(Theme.Card, 1.5f)) g.DrawEllipse(p, av);
                TextRenderer.DrawText(g, Theme.Initials(watchers[i]).Substring(0, 1), Theme.Label, Rectangle.Round(av), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (watchers.Count > 0) pillLeft -= 8 + watchers.Count * 14 + 8;
            var tx = (int)glyph.Right + 9;
            var tw = pillLeft - tx - 8;
            string detail;
            if (row.State == "outside") detail = row.Section == "not uploaded yet" ? "In the folder, not uploaded yet" : "Used from outside the project folder";
            else if (row.State == "update") detail = "v" + row.F.Version + " ready \u00B7 you have v" + row.Have;
            else detail = "v" + row.F.Version + "  \u00B7  " + (row.F.Author == me ? "you" : row.F.Author) + "  \u00B7  " + Theme.Ago(row.F.UpdatedAt);
            if (row.Expandable) detail = row.Children + (row.Children == 1 ? " part" : " parts") + "  \u00B7  " + detail;
            if (row.Parent != null) detail = "in " + row.Parent + "  \u00B7  " + detail;
            if (row.IsOpen) detail = "\u25CF open  \u00B7  " + detail;
            var top = r.Y + (r.Height - 33) / 2;
            TextRenderer.DrawText(g, row.Name, row.Depth == 0 ? Theme.Bold : Theme.Body, new Rectangle(tx, top, tw, 18),
                row.State == "outside" ? Theme.Muted : Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, detail, Theme.Small, new Rectangle(tx, top + 18, tw, 16),
                row.State == "outside" ? Theme.Red : Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            if ((e.State & DrawItemState.Focus) != 0 && files.Focused && selected) Theme.Stroke(g, tile, 9, Color.FromArgb(150, 152, 160), 1.2f);
        }

        void DrawActivity(object sender, DrawItemEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= activity.Items.Count) return;
            var s = (string)activity.Items[e.Index];
            var hasTime = s.Length > 6 && s[2] == ':';
            if (hasTime)
                TextRenderer.DrawText(e.Graphics, s.Substring(0, 5), Theme.Small, new Rectangle(e.Bounds.X, e.Bounds.Y, 40, e.Bounds.Height), Theme.Faint,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(e.Graphics, hasTime ? s.Substring(6) : s, Theme.Small,
                new Rectangle(e.Bounds.X + (hasTime ? 40 : 0), e.Bounds.Y, e.Bounds.Width - 40, e.Bounds.Height),
                hasTime ? Theme.Text : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        string Tip(FileRow row)
        {
            if (row.State == "outside")
                return row.Section == "not uploaded yet" ? row.Name + " isn't on the server yet. Click Upload new."
                    : "This assembly uses " + row.Section + ",\nwhich is outside the project folder, so teammates won't get it.\nReplace the component with the copy inside the project folder.";
            var who = row.State == "mine" ? "You're editing this." : row.State == "other" ? row.F.LockedBy + " is editing this." : "Nobody is editing this.";
            var watching = row.F == null ? new List<string>() : row.F.OpenBy.Where(n => n != me && n != row.F.LockedBy).ToList();
            if (watching.Count > 0) who += "\nOpen right now: " + string.Join(", ", watching) + ".";
            return row.Rel + "\n" + who + "\nDouble-click to open, right-click for more.";
        }

        // ---------------- state

        string Selected { get { var r = files.SelectedItem as FileRow; return r != null ? r.Rel : null; } }

        void WithSelected(Action<string> act)
        {
            var s = Selected;
            if (s != null && addin != null) act(s);
        }

        void UpdateButtons()
        {
            var row = files.SelectedItem as FileRow;
            var real = row != null && row.Kind == "file" && row.F != null;
            lockBtn.Enabled = real && (row.State == "none" || row.State == "update");
            releaseBtn.Enabled = real && row.State == "mine";
            historyBtn.Enabled = real;
        }

        public void Post(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        public void Notice(string msg)
        {
            var engine = addin != null ? addin.Engine : null;
            if (engine != null) { engine.Note(msg); RefreshFrom(engine); return; }
            localNotes.Insert(0, DateTime.Now.ToString("HH:mm ") + msg);
            SetActivity(localNotes);
        }

        void SetActivity(List<string> notes)
        {
            var want = notes.Count == 0 ? new List<string> { "Saves, locks and updates from your team show up here." } : notes;
            if (want.SequenceEqual(activity.Items.Cast<string>())) return;
            activity.BeginUpdate();
            activity.Items.Clear();
            foreach (var n in want) activity.Items.Add(n);
            activity.EndUpdate();
        }

        void SetStatus(Color dot, string text)
        {
            header.StatusDot = dot;
            header.StatusText = text;
            header.Invalidate();
        }

        public void ShowSetupNeeded(string problem)
        {
            last = null;
            header.Project = "";
            header.Online = new List<string>();
            SetStatus(Theme.Red, "Not set up: " + problem);
            files.Items.Clear();
            tabs.Counts[0] = tabs.Counts[1] = 0;
            tabs.Invalidate();
            empty.Text = "Connect to your team\n\nOpen Settings and enter the server address and team key your admin gave you.";
            empty.Visible = true;
            empty.BringToFront();
            SetActivity(localNotes);
            UpdateButtons();
        }

        public void RefreshFrom(SyncEngine e)
        {
            last = e;
            me = e.Cfg.UserName;
            header.Project = "Project: " + e.Cfg.ProjectId;
            header.Online = e.Online();
            var both = BuildRows(e);
            tabs.Counts[0] = both[0].Count(r => r.Kind == "file" && r.Depth == 0);
            tabs.Counts[1] = both[1].Count;
            tabs.Invalidate();
            var q = search.Query;
            var rows = q.Length > 0 ? SearchRows(e, q) : both[tabs.Selected];
            foreach (var r in both[0].Concat(both[1]).Concat(rows))
                r.IsOpen = r.Rel != null && openRels.Contains(r.Rel, StringComparer.OrdinalIgnoreCase);

            var waiting = e.Files().Count(f => e.LocalVersion(f.Path) < f.Version);
            if (e.Paused) SetStatus(Theme.Faint, "Paused" + (waiting > 0 ? "  \u00B7  " + waiting + " update" + (waiting == 1 ? "" : "s") + " waiting" : ""));
            else if (e.Connected) SetStatus(Theme.Accent, "Live  \u00B7  " + e.Status.Replace("Up to date (", "synced ").TrimEnd(')'));
            else SetStatus(Theme.Red, "Offline  \u00B7  " + e.Status.Replace("Offline: ", ""));
            if (pause.Checked != e.Paused) pause.Checked = e.Paused;

            var selected = files.SelectedItem as FileRow;
            var selKey = selected == null ? null : selected.Rel + "|" + selected.Depth;
            var top = files.TopIndex;
            files.BeginUpdate();
            files.Items.Clear();
            foreach (var r in rows) files.Items.Add(r);
            var again = rows.FindIndex(r => r.Rel + "|" + r.Depth == selKey);
            if (again >= 0) files.SelectedIndex = again;
            if (top < files.Items.Count) files.TopIndex = top;
            files.EndUpdate();
            if (selectActive && !search.HasFocus)
            {
                var ai = activeRel == null ? -1 : rows.FindIndex(r => r.Kind == "file" && string.Equals(r.Rel, activeRel, StringComparison.OrdinalIgnoreCase));
                if (ai >= 0) { files.SelectedIndex = ai; files.TopIndex = Math.Max(0, ai - 2); }
            }
            selectActive = false;
            UpdateStrip(e);
            empty.Text = tabs.Selected == 0
                ? "No assemblies yet\n\nSave an assembly into the project folder and its parts will appear underneath it."
                : "Every part is used by an assembly.\n\nParts that aren't in any assembly show up here.";
            if (e.Files().Count == 0) empty.Text = "No files yet\n\nSave SOLIDWORKS files into\n" + e.Cfg.LocalFolder + "\nor click Upload new.";
            if (q.Length > 0) empty.Text = "No files match “" + q + "”";
            empty.Visible = rows.Count == 0;
            if (empty.Visible) empty.BringToFront(); else files.BringToFront();
            SetActivity(e.Notes());
            UpdateButtons();
        }

        // ---------------- search and "open now"

        // Every file whose path contains all the words typed, best (name starts with the first word) first.
        List<FileRow> SearchRows(SyncEngine e, string q)
        {
            var tokens = q.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var hits = new List<FileRow>();
            foreach (var f in e.Files())
            {
                var hay = f.Path.ToLowerInvariant();
                if (!tokens.All(t => hay.Contains(t))) continue;
                var have = e.LocalVersion(f.Path);
                string parent;
                parentOf.TryGetValue(f.Path, out parent);
                hits.Add(new FileRow { F = f, Name = Path.GetFileName(f.Path), Rel = f.Path, Have = have, Parent = parent,
                    State = f.LockedBy == me ? "mine" : f.LockedBy != null ? "other" : have < f.Version ? "update" : "none" });
            }
            var first = tokens[0];
            hits = hits.OrderBy(r => r.Name.ToLowerInvariant().StartsWith(first) ? 0 : 1).ThenBy(r => r.Name).ToList();
            if (hits.Count > 0) hits.Insert(0, new FileRow { Kind = "section", Section = "RESULTS · " + hits.Count });
            return hits;
        }

        void AskRelease(string rel)
        {
            if (addin == null || addin.Engine == null) return;
            var err = addin.Engine.Nudge(rel);
            Notice(err ?? "Asked to release " + Path.GetFileName(rel) + ". You'll be told when it's free.");
        }

        // A teammate nudged you, or a file you asked for was released.
        public void ShowAlert(string type, string path, string from)
        {
            var name = Path.GetFileName(path ?? "");
            banner.Act.Click -= BannerAct;
            if (type == "nudge")
            {
                banner.Title = (from ?? "A teammate") + " is waiting for " + name;
                banner.Body = "Release it when you're done so they can edit.";
                banner.Act.Text = "Release now";
                banner.Act.Primary = true;
            }
            else
            {
                banner.Title = name + " is free";
                banner.Body = "You asked to edit it. Lock it now before someone else does.";
                banner.Act.Text = "Lock it";
                banner.Act.Primary = true;
            }
            alertType = type;
            alertPath = path;
            banner.Act.Click += BannerAct;
            banner.Visible = true;
            banner.Invalidate();
            Notice(banner.Title);
        }
        string alertType, alertPath;
        void BannerAct(object s, EventArgs e)
        {
            banner.Visible = false;
            if (addin == null || alertPath == null) return;
            if (alertType == "nudge") addin.ReleaseFromPane(alertPath); else addin.LockFromPane(alertPath);
            if (last != null) RefreshFrom(last);
        }

        void PollOpen()
        {
            if (addin == null || addin.Engine == null || last == null) return;
            string active;
            var opens = addin.OpenFiles(out active);
            addin.Engine.SetOpen(opens); // teammates see what you have open
            var sameActive = string.Equals(active, activeRel, StringComparison.OrdinalIgnoreCase);
            if (sameActive && opens.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).SequenceEqual(openRels.OrderBy(x => x, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase)) return;
            if (!sameActive) selectActive = true; // jump to it in the list when you switch documents
            activeRel = active;
            openRels = opens;
            RefreshFrom(last);
        }

        void UpdateStrip(SyncEngine e)
        {
            var gap = Controls.Find("stripGap", true);
            var f = activeRel == null ? null : e.Files().FirstOrDefault(x => string.Equals(x.Path, activeRel, StringComparison.OrdinalIgnoreCase));
            var show = activeRel != null;
            strip.Visible = show;
            foreach (var g in gap) g.Visible = show;
            if (!show) return;
            strip.Ext = Path.GetExtension(activeRel).ToLowerInvariant();
            strip.FileName = Path.GetFileName(activeRel);
            strip.Who = null;
            strip.Action.Visible = true;
            var others = f == null ? new List<string>() : f.OpenBy.Where(n => n != me && n != f.LockedBy).ToList();
            var alsoOpen = others.Count > 0 ? " · " + others[0] + (others.Count > 1 ? " +" + (others.Count - 1) : "") + " also has it open" : "";
            var width = 84;
            if (f == null) { strip.Detail = "Not uploaded yet"; strip.Action.Visible = false; }
            else if (f.LockedBy == me) { stripMode = "release"; strip.Detail = "You're editing this · v" + f.Version + alsoOpen; strip.Action.Text = "Release"; strip.Action.Primary = false; }
            else if (f.LockedBy != null) { stripMode = "ask"; strip.Detail = f.LockedBy + " is editing this"; strip.Who = f.LockedBy; strip.Action.Text = "Ask to release"; strip.Action.Primary = false; width = 118; }
            else { stripMode = "lock"; strip.Detail = "Read-only until you lock it · v" + f.Version + alsoOpen; strip.Action.Text = "Lock"; strip.Action.Primary = true; }
            strip.Action.Width = width;
            strip.PerformLayout();
            strip.Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F)) { search.FocusBox(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---------------- dialogs

        void ShowHistory(string rel)
        {
            var engine = addin.Engine;
            if (engine == null) return;
            List<Dictionary<string, object>> versions;
            try { versions = engine.History(rel); }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't load history: " + ex.Message, "SolidSync"); return; }

            using (var form = new Form { Text = "History of " + rel, Font = Font, StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(660, 360), MinimizeBox = false, ShowInTaskbar = false, BackColor = Theme.Backdrop })
            {
                var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, BorderStyle = BorderStyle.None };
                lv.Columns.Add("Version", 62);
                lv.Columns.Add("Saved by", 90);
                lv.Columns.Add("When", 110);
                lv.Columns.Add("What changed", 380);
                for (var i = 0; i < versions.Count; i++)
                {
                    var v = versions[i];
                    var when = DateTimeOffset.FromUnixTimeMilliseconds(Convert.ToInt64(v["updatedAt"])).LocalDateTime;
                    var cur = engine.DecodeMeta(v["meta"]);
                    var older = i + 1 < versions.Count ? versions[i + 1] : null;
                    var summary = older == null ? "First version" : cur == null ? "(no details saved)" : Summary.Diff(engine.DecodeMeta(older["meta"]), cur);
                    if (summary == "") summary = "(no details saved)";
                    lv.Items.Add(new ListViewItem(new[] { "v" + v["version"], (string)v["author"], when.ToString("d MMM HH:mm"), summary })
                        { Tag = Convert.ToInt32(v["version"]), ToolTipText = summary });
                }
                var restore = new GlassButton("Restore for everyone", true) { Width = 180 };
                restore.Enabled = false;
                lv.SelectedIndexChanged += (s, e) => restore.Enabled = lv.SelectedItems.Count > 0;
                var hint = new Label { Text = "Pick a version. Nothing is deleted: newer versions stay in the history.", Dock = DockStyle.Top,
                    Height = 30, ForeColor = Theme.Muted, Padding = new Padding(8, 8, 8, 0) };
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(8), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Backdrop };
                bar.Controls.Add(restore);
                form.Controls.Add(lv);
                form.Controls.Add(hint);
                form.Controls.Add(bar);
                restore.Click += (s, e) =>
                {
                    var version = (int)lv.SelectedItems[0].Tag;
                    if (MessageBox.Show(form, "Make v" + version + " of " + rel + " the current version for everyone?",
                        "SolidSync", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                    var err = engine.Restore(rel, version);
                    if (err != null) { MessageBox.Show(form, err, "SolidSync"); return; }
                    form.Close();
                };
                form.ShowDialog(this);
            }
        }

        void OpenSettings()
        {
            var cfg = Config.Load();
            using (var form = new SettingsForm(cfg))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                cfg.Save();
                Cursor = Cursors.WaitCursor;
                try
                {
                    addin.StopEngine();
                    if (cfg.Problem == null) EnsureProject(cfg);
                    addin.StartEngine();
                }
                finally { Cursor = Cursors.Default; }
            }
        }

        void EnsureProject(Config cfg)
        {
            var api = new Api(cfg);
            try { api.ListFiles(); }
            catch (ApiException e)
            {
                if (e.Status != 404) { MessageBox.Show(this, "Server said: " + e.Message, "SolidSync"); return; }
                if (MessageBox.Show(this, "Project '" + cfg.ProjectId + "' doesn't exist yet. Create it as an encrypted project?\n\n" +
                    "Everyone who joins needs the project password you entered. It can't be recovered if everyone forgets it.",
                    "SolidSync", MessageBoxButtons.YesNo) == DialogResult.Yes)
                {
                    try
                    {
                        string salt, check;
                        Vault.CreateNew(cfg.ProjectPassword, out salt, out check);
                        api.CreateProject(cfg.ProjectId, salt, check);
                    }
                    catch (Exception ex) { MessageBox.Show(this, "Couldn't create project: " + ex.Message, "SolidSync"); }
                }
            }
            catch (Exception e) { MessageBox.Show(this, "Can't reach the server: " + e.Message, "SolidSync"); }
        }
    }
}
