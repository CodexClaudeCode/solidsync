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
        public string Bin;             // shelf position inside its assembly, e.g. "G-04"
        public int Locked;             // assemblies: how many of their direct parts are locked
    }

    // Side panel inside SOLIDWORKS.
    public class TaskPaneControl : UserControl
    {
        public Func<string, List<string>> DependencyProvider; // full path -> referenced full paths (set by the add-in)
        readonly SwAddin addin;
        readonly Header header = new Header();
        readonly GlassTabs tabs = new GlassTabs("Assemblies", "Other", "Hidden", "Projects") { Dock = DockStyle.Top };
        // files this user tucked away (their own list, per project; everything still syncs)
        readonly HashSet<string> hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string hiddenFor;
        Control mainRow, quietRow, activityCard;
        IconLink tourLink;
        bool tourSeen = File.Exists(TourFlag);
        readonly Thumbs thumbs = new Thumbs();
        NavItem navSync, navUpload, navTeam, settingsPill;
        readonly SectionHead filesHead = new SectionHead { Text = "Files" };
        readonly WorkCards work = new WorkCards();
        readonly HashSet<string> showAll = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // folders showing every part
        readonly LockBoard board = new LockBoard { Visible = false };
        readonly Bench bench = new Bench();
        readonly FileCard card = new FileCard();
        Panel benchWrap;
        readonly Panel topStack = new Panel { Dock = DockStyle.Top, BackColor = Theme.Backdrop, Visible = false };
        readonly GlassSearch search = new GlassSearch("Search files by name...") { Dock = DockStyle.Top };
        readonly ActiveStrip strip = new ActiveStrip { Dock = DockStyle.Top, Visible = false };
        readonly AlertBanner banner = new AlertBanner { Dock = DockStyle.Top, Visible = false };
        string stripMode = "lock"; // what the strip's button does: lock | release | ask
        readonly Dictionary<string, string> parentOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<string> openRels = new List<string>();
        string activeRel;
        bool selectActive;
        readonly BufferedList files = new BufferedList { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawVariable, BorderStyle = BorderStyle.None,
            IntegralHeight = false, BackColor = Theme.Card, AccessibleName = "Project files" };
        readonly Label empty = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted,
            BackColor = Theme.Card, Padding = new Padding(20) };
        readonly ListBox activity = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Backdrop,
            IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 19, SelectionMode = SelectionMode.None, TabStop = false,
            AccessibleName = "Activity" };
        readonly GlassToggle pause = new GlassToggle("Pause teammates' updates");
        NavItem navLocks;
        readonly GlassButton lockBtn, releaseBtn, historyBtn, hideBtn;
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
            Padding = new Padding(10, 4, 10, 10);
            ResizeRedraw = true;   // the frame follows the pane size
            DoubleBuffered = true;

            // the selected file's card and its action buttons, docked at the bottom
            var selPanel = new GlassPanel { Dock = DockStyle.Bottom, Height = 100, Padding = new Padding(12, 9, 12, 9), Radius = 12 };
            var main = new TableLayoutPanel { Dock = DockStyle.Top, Height = 28, ColumnCount = 4, BackColor = Theme.Card };
            for (var i = 0; i < 4; i++) main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            mainRow = main;
            lockBtn = Btn("Lock", "Take the edit lock so you can change and save the selected file", true, (s, e) => WithSelected(addin.LockFromPane));
            releaseBtn = Btn("Release", "Let teammates edit the selected file", false, (s, e) => WithSelected(addin.ReleaseFromPane));
            historyBtn = Btn("History", "Every saved version of the selected file; restore one", false, (s, e) => WithSelected(ShowHistory));
            hideBtn = Btn("Hide", "Tuck the selected file into the Hidden tab (Delete key does the same). Nothing is deleted for your team.", false,
                (s, e) => WithSelected(rel => SetHidden(rel, !hidden.Contains(rel))));
            foreach (var b in new[] { lockBtn, releaseBtn, historyBtn, hideBtn }) { b.Dock = DockStyle.Fill; b.Margin = new Padding(0, 0, 5, 0); main.Controls.Add(b); }
            hideBtn.Margin = Padding.Empty;
            selPanel.Controls.Add(main);
            selPanel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Theme.Card });
            selPanel.Controls.Add(card);
            var quiet = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(6, 6, 6, 0), BackColor = Theme.Backdrop };
            quietRow = quiet;
            quiet.Controls.Add(Link("Sync", "Check the server right away", Theme.IconSync, () => { if (addin != null && addin.Engine != null) addin.Engine.RequestSync(); }));
            quiet.Controls.Add(Link("Upload", "Upload files you copied into the project folder", Theme.IconUpload, () =>
            {
                if (addin != null && addin.Engine != null) { addin.Engine.RequestUploadNew(); Notice("Uploading new files..."); }
            }));
            var more = new ContextMenuStrip { ShowImageMargin = false };
            more.Items.Add("Settings...", null, (s, e) => { if (addin != null) OpenSettings(); });
            more.Items.Add("Milestones...", null, (s, e) => ShowMilestones());
            more.Items.Add("Deleted files...", null, (s, e) => ShowDeleted());
            more.Items.Add("Team and invite...", null, (s, e) => ShowTeam());
            more.Items.Add("Open web viewer", null, (s, e) =>
            {
                if (last != null) System.Diagnostics.Process.Start(last.Cfg.ServerUrl.TrimEnd('/') + "/viewer/");
            });
            IconLink moreLink = null;
            moreLink = Link("More", "Settings, milestones, deleted files, team, web viewer", Theme.IconSettings, () => more.Show(moreLink, 0, moreLink.Height));
            quiet.Controls.Add(moreLink);
            thumbs.Ready = () => Post(files.Invalidate);
            tourLink = Link("Tour", "A quick walk around this panel", (g, r, p) =>
            {
                g.DrawEllipse(p, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
                TextRenderer.DrawText(g, "?", Theme.Label, r, p.Color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }, StartTour);
            quiet.Controls.Add(tourLink);
            quiet.Padding = new Padding(0, 6, 0, 0);
            quiet.Resize += (s, e) => { foreach (Control c in quiet.Controls) { c.Margin = Padding.Empty; c.Width = quiet.ClientSize.Width / quiet.Controls.Count; } }; // four equal links

            // your bench: files you're editing or drafting
            var benchWrap = new Panel { Dock = DockStyle.Top, BackColor = Theme.Backdrop, Padding = new Padding(0, 10, 0, 0), Visible = false };
            benchWrap.Controls.Add(bench);
            bench.Dock = DockStyle.Fill;
            this.benchWrap = benchWrap;
            bench.Act += (rel, draft) => { if (draft) ToggleDraft(rel); else if (addin != null) addin.ReleaseFromPane(rel); if (last != null) RefreshFrom(last); };
            bench.Pick += rel =>
            {
                var i = files.Items.Cast<FileRow>().ToList().FindIndex(r => string.Equals(r.Rel, rel, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) { files.SelectedIndex = i; files.Focus(); }
            };

            // files card: tabs + list
            var filesCard = new GlassPanel { Dock = DockStyle.Fill, Padding = new Padding(10, 10, 10, 8), Radius = 14 };
            tabs.SelectedChanged += (s, e) => { if (last != null) { if (tabs.Selected == 3) LoadProjects(last); RefreshFrom(last); } };
            files.MeasureItem += (s, e) =>
            {
                var row = e.Index >= 0 && e.Index < files.Items.Count ? files.Items[e.Index] as FileRow : null;
                e.ItemHeight = row == null ? 28 : row.Kind == "section" ? 26 : row.Kind == "more" ? 24 : row.Kind == "project" || row.Kind == "newproject" ? 36 : 28;
            };
            files.DrawItem += DrawFile;
            files.HandleCreated += (s, e) => { try { SetWindowTheme(files.Handle, "DarkMode_Explorer", null); } catch (Exception) { } }; // dark scrollbar (Windows 10 1809+)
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
                if (row != null && row.Kind == "more") { showAll.Add(row.Rel); if (last != null) RefreshFrom(last); return; }
                if (row != null && e.Button == MouseButtons.Left && (row.Kind == "project" || row.Kind == "newproject")) { BeginInvoke(new Action(() => ProjectClick(row))); return; }
                if (row != null && row.Expandable && (e.X < Indent(row) + 34 || e.X > files.ClientSize.Width - 80)) { Toggle(row); return; }
                if (e.Button == MouseButtons.Right) files.SelectedIndex = i;
            };
            files.KeyDown += (s, e) =>
            {
                var row = files.SelectedItem as FileRow;
                if (row == null) return;
                if (row.Expandable && ((e.KeyCode == Keys.Left && row.Expanded) || (e.KeyCode == Keys.Right && !row.Expanded))) { Toggle(row); e.Handled = true; }
                if (e.KeyCode == Keys.Enter && row.Rel != null && addin != null) addin.OpenFromPane(row.Rel);
                if (e.KeyCode == Keys.Delete && row.Kind == "file" && row.Rel != null) { SetHidden(row.Rel, !hidden.Contains(row.Rel)); e.Handled = true; }
            };
            files.Resize += (s, e) => files.Invalidate();
            var menu = new ContextMenuStrip { ShowImageMargin = false };
            menu.Items.Add("Open in SOLIDWORKS", null, (s, e) => WithSelected(addin.OpenFromPane));
            menu.Items.Add("Lock (edit it)", null, (s, e) => WithSelected(addin.LockFromPane));
            menu.Items.Add("Release", null, (s, e) => WithSelected(addin.ReleaseFromPane));
            menu.Items.Add("Ask to release", null, (s, e) => WithSelected(AskRelease));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("History...", null, (s, e) => WithSelected(ShowHistory));
            menu.Items.Add("Notes...", null, (s, e) => WithSelected(ShowNotes));
            var draftItem = menu.Items.Add("Draft mode (keep my saves private)", null, (s, e) => WithSelected(ToggleDraft));
            menu.Items.Add(new ToolStripSeparator());
            var hideItem = menu.Items.Add("Hide from list", null, (s, e) => WithSelected(rel => SetHidden(rel, !hidden.Contains(rel))));
            menu.Items.Add("Rename...", null, (s, e) => WithSelected(RenameFile));
            menu.Items.Add("Delete for everyone...", null, (s, e) => WithSelected(DeleteFile));
            menu.Opening += (s, e) =>
            {
                var rel = Selected;
                hideItem.Text = rel != null && hidden.Contains(rel) ? "Unhide" : "Hide from list";
                var drafting = rel != null && last != null && last.IsDraft(rel);
                draftItem.Text = drafting ? "Publish draft to the team" : "Draft mode (keep my saves private)";
                var row = files.SelectedItem as FileRow;
                draftItem.Enabled = drafting || (row != null && row.State == "mine");
            };
            files.ContextMenuStrip = menu;
            search.QueryChanged += (s, e) => { if (last != null) RefreshFrom(last); };
            strip.Action.Click += (s, e) =>
            {
                if (activeRel == null || addin == null) return;
                if (stripMode == "ask") AskRelease(activeRel);
                else if (stripMode == "publish") ToggleDraft(activeRel);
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
            filesCard.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Theme.Card });
            filesCard.Controls.Add(tabs);
            filesCard.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 7, BackColor = Theme.Card });
            filesCard.Controls.Add(search);
            filesCard.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Theme.Card, Name = "stripGap" });
            filesCard.Controls.Add(strip);

            // activity: a plain section like "Recommended", with the pause switch on its heading
            var activityCard = new Panel { Dock = DockStyle.Bottom, Height = 118, Padding = new Padding(6, 0, 4, 2), BackColor = Theme.Backdrop };
            this.activityCard = activityCard;
            Resize += (s, e) => { if (tourStep >= 0) ShowStep(tourStep); };
            var actHead = new Label { Text = "ACTIVITY", Dock = DockStyle.Top, Height = 22, ForeColor = Theme.Muted, Font = Theme.Label,
                BackColor = Theme.Backdrop, TextAlign = ContentAlignment.MiddleLeft };
            pause.Dock = DockStyle.Bottom;
            pause.Height = 30;
            activity.DrawItem += DrawActivity;
            activityCard.Controls.Add(activity);
            activityCard.Controls.Add(actHead);
            activityCard.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Theme.Line });
            activityCard.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 4, BackColor = Theme.Backdrop });
            activityCard.Controls.Add(pause);
            activityCard.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Theme.Line });

            tips.SetToolTip(pause, "Hold teammates' changes so nothing reloads while you work. Turn off to catch up.");
            pause.CheckedChanged += (s, e) =>
            {
                if (addin == null || addin.Engine == null || addin.Engine.Paused == pause.Checked) return;
                addin.Engine.Paused = pause.Checked;
                if (!pause.Checked) addin.Engine.RequestSync();
                Notice(pause.Checked ? "Paused: teammates' changes will wait." : "Catching up on teammates' changes...");
            };

            // sidebar: menu items, the Files list (like threads), and a Settings pill
            navSync = new NavItem("Sync now", Theme.IconSync);
            navSync.Click += (s, e) => { if (addin != null && addin.Engine != null) { addin.Engine.RequestSync(); Notice("Syncing..."); } };
            navUpload = new NavItem("Upload new files", Theme.IconUpload);
            navUpload.Click += (s, e) => { if (addin != null && addin.Engine != null) { addin.Engine.RequestUploadNew(); Notice("Uploading new files..."); } };
            navTeam = new NavItem("Team", (g, r, p) =>
            {
                g.DrawEllipse(p, r.X + 2, r.Y + 1, 6, 6); g.DrawArc(p, r.X, r.Y + 9, 10, 10, 180, 180);
                g.DrawEllipse(p, r.X + 9, r.Y + 3, 5, 5); g.DrawArc(p, r.X + 8, r.Y + 10, 8, 8, 200, 140);
            });
            navTeam.Click += (s, e) => ShowTeam();
            // who holds what: "4 locked   You 2 · Bob 2"
            navLocks = new NavItem("Nothing locked", (g, r, p) => { g.DrawArc(p, r.X + 4, r.Y + 1, 8, 9, 180, 180); g.DrawRectangle(p, r.X + 2.5f, r.Y + 6.5f, 11, 8); });
            navLocks.Click += (s, e) =>
            {
                if (last == null) return;
                var held = last.Files().Where(f => f.LockedBy != null).OrderBy(f => f.LockedBy).Select(f => (f.LockedBy == me ? "You" : f.LockedBy) + "  ·  " + f.Path).ToList();
                MessageBox.Show(this, held.Count == 0 ? "Nothing is locked." : string.Join("\n", held), "Locked files");
            };
            foreach (var n in new[] { navSync, navUpload, navTeam, navLocks }) n.Height = 30;
            tips.SetToolTip(navLocks, "Who is editing what. Click for the full list.");
            settingsPill = new NavItem("Settings", Theme.IconSettings) { Pill = true, Dock = DockStyle.Bottom, Height = 38 };
            var pauseItem = new ToolStripMenuItem("Pause teammates' updates") { CheckOnClick = true };
            pauseItem.CheckedChanged += (s, e) => pause.Checked = pauseItem.Checked;
            more.Items.Add(new ToolStripSeparator());
            more.Items.Add(pauseItem);
            more.Items.Add("Activity...", null, (s, e) => MessageBox.Show(this, string.Join("\n", last != null ? last.Notes() : localNotes), "SolidSync activity"));
            more.Items.Add("Tour", null, (s, e) => StartTour());
            more.Opening += (s, e) => pauseItem.Checked = pause.Checked;
            settingsPill.Click += (s, e) => more.Show(settingsPill, new Point(0, -more.PreferredSize.Height));
            filesHead.IconClick += (s, e) => { if (addin != null && addin.Engine != null) { addin.Engine.RequestUploadNew(); Notice("Uploading new files..."); } };
            search.Height = 32;
            work.Flip += it =>
            {
                if (addin == null) return;
                if (it.Other) AskRelease(it.Rel);
                else if (!it.On) addin.LockFromPane(it.Rel);
                else if (it.Draft) ToggleDraft(it.Rel);
                else addin.ReleaseFromPane(it.Rel);
                if (last != null) RefreshFrom(last);
            };
            work.Pick += rel =>
            {
                var i = files.Items.Cast<FileRow>().ToList().FindIndex(r => string.Equals(r.Rel, rel, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) { files.SelectedIndex = i; files.Focus(); }
            };
            // The shop-rack layout, top to bottom: heading, lock board, your bench, Sync/Upload/More/Tour,
            // then one glass card with the open file, search, tabs and the rack; the selected file; activity and pause.
            topStack.Controls.Add(benchWrap);
            topStack.Controls.Add(board);
            Controls.Add(filesCard);
            Controls.Add(Gap(DockStyle.Bottom, 8));
            Controls.Add(selPanel);
            Controls.Add(Gap(DockStyle.Bottom, 4));
            Controls.Add(activityCard);
            Controls.Add(quiet);
            Controls.Add(topStack);
            Controls.Add(banner);
            Controls.Add(header);
            banner.Dismiss.Click += (s, e) => banner.Visible = false;
            ShowSetupNeeded("click Settings to connect to your team");
        }

        // the whole panel sits in one rounded glass frame (children fill it with Backdrop)
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Outer);
            var r = new Rectangle(2, 0, Width - 4, Height - 2);
            Theme.Fill(e.Graphics, r, 18, Theme.Backdrop);
            Theme.Stroke(e.Graphics, r, 18, Theme.CardBorder);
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
            LoadHidden(e.Cfg.ProjectId);
            var byKey = e.Files().Where(f => !hidden.Contains(f.Path)).ToDictionary(f => f.Path.ToLowerInvariant(), f => f);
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
                    if (hidden.Contains(rel)) continue;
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
                    r.Locked = kids.Count(k => { ServerFile kf; return byKey.TryGetValue(k.ToLowerInvariant(), out kf) && kf.LockedBy != null; });
                    r.Expanded = !collapsed.Contains(f.Path);
                    tree.Add(r);
                    if (!r.Expanded) return;
                    var next = new HashSet<string>(path, StringComparer.OrdinalIgnoreCase) { f.Path };
                    var ordered = kids.OrderBy(k => IsContainer(k.TrimStart('!')) ? 0 : 1).ThenBy(k => Path.GetFileName(k)).ToList();
                    var cap = showAll.Contains(f.Path) ? int.MaxValue : 8;
                    foreach (var k in ordered.Take(cap)) add(k, depth + 1, next);
                    if (ordered.Count > cap) tree.Add(new FileRow { Kind = "more", Rel = f.Path, Depth = depth + 1, Name = "Show more" });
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
            // shelf positions: parts numbered inside the assembly that holds them (G-01, G-02 in Gearbox), loose parts P-01...
            var count = new Dictionary<int, int>();
            var prefix = new Dictionary<int, string>();
            foreach (var r in tree.Where(x => x.Kind == "file"))
            {
                if (r.Expandable) { prefix[r.Depth + 1] = r.Name.Substring(0, 1).ToUpperInvariant(); count[r.Depth + 1] = 0; continue; }
                if (r.Depth == 0) continue;
                int n; count.TryGetValue(r.Depth, out n); count[r.Depth] = ++n;
                string p; prefix.TryGetValue(r.Depth, out p);
                r.Bin = (p ?? "#") + "-" + n.ToString("00");
            }
            for (var i = 0; i < loose.Count; i++) loose[i].Bin = "P-" + (i + 1).ToString("00");
            var gone = e.Files().Where(f => hidden.Contains(f.Path)).OrderBy(f => f.Path).Select(row).ToList();
            return new[] { tree, loose, gone };
        }

        // ---------------- hide / unhide

        static string HiddenFile(string project)
        {
            var bad = Path.GetInvalidFileNameChars();
            return Path.Combine(Util.AppDir, "hidden-" + new string(project.Select(c => bad.Contains(c) ? '_' : c).ToArray()) + ".txt");
        }

        void LoadHidden(string project)
        {
            if (hiddenFor == project) return;
            hiddenFor = project;
            hidden.Clear();
            try
            {
                if (File.Exists(HiddenFile(project)))
                    foreach (var l in File.ReadAllLines(HiddenFile(project))) if (l.Trim().Length > 0) hidden.Add(l.Trim());
            }
            catch (IOException) { }
        }

        void SetHidden(string rel, bool hide)
        {
            if (hide) hidden.Add(rel); else hidden.Remove(rel);
            try { Directory.CreateDirectory(Util.AppDir); File.WriteAllLines(HiddenFile(hiddenFor), hidden.ToArray()); }
            catch (Exception ex) { Util.Log("hidden list save failed: " + ex.Message); }
            if (last != null) RefreshFrom(last);
        }

        // ---------------- guided tour

        static string TourFlag { get { return Path.Combine(Util.AppDir, "tour-done"); } }
        readonly List<Panel> frame = new List<Panel>();
        List<Tuple<Control, string, string>> tour;
        GlassPanel tourCard;
        Label tourTitle, tourBody;
        GlassButton tourBack, tourNext, tourSkip;
        int tourStep = -1;

        public void StartTour()
        {
            tour = new List<Tuple<Control, string, string>>
            {
                Tuple.Create<Control, string, string>(header, "Status", "Your project, whether you're live, and who's online."),
                Tuple.Create<Control, string, string>(quietRow, "Sync, upload, more", "Sync checks the server now. Upload adds files you copied in. More has settings, milestones, deleted files and the team."),
                Tuple.Create<Control, string, string>(search, "Search", "Type part of a name to find it fast, even in a huge assembly. Ctrl+F jumps here."),
                Tuple.Create<Control, string, string>(files, "The rack", "Assemblies with their parts. A tag shows who is editing, an eye who is viewing, bold = open on this PC."),
                Tuple.Create<Control, string, string>(card, "Selected file", "Who has it and what changed. Lock it to edit, Release to hand it back, History to restore an old version."),
                Tuple.Create<Control, string, string>(pause, "Pause", "Hold teammates' changes so nothing reloads while you work.")
            };
            if (tourCard == null) BuildTourCard();
            ShowStep(0);
        }

        void BuildTourCard()
        {
            for (var i = 0; i < 4; i++) { var f = new Panel { BackColor = Theme.Red, Visible = false }; frame.Add(f); Controls.Add(f); }
            tourCard = new GlassPanel { Visible = false, Height = 150 };
            tourTitle = new Label { Left = 14, Top = 10, Height = 22, Font = Theme.Bold, ForeColor = Theme.Text, BackColor = Theme.Card };
            tourBody = new Label { Left = 14, Top = 36, Height = 62, ForeColor = Theme.Muted, BackColor = Theme.Card };
            tourSkip = new GlassButton("Skip", false) { Size = new Size(64, 32) };
            tourBack = new GlassButton("Back", false) { Size = new Size(64, 32) };
            tourNext = new GlassButton("Next", true) { Size = new Size(76, 32) };
            tourSkip.Click += (s, e) => EndTour();
            tourBack.Click += (s, e) => ShowStep(tourStep - 1);
            tourNext.Click += (s, e) => { if (tourStep >= tour.Count - 1) EndTour(); else ShowStep(tourStep + 1); };
            foreach (Control c in new Control[] { tourTitle, tourBody, tourSkip, tourBack, tourNext }) tourCard.Controls.Add(c);
            Controls.Add(tourCard);
        }

        void ShowStep(int i)
        {
            if (tour == null || tourCard == null) return;
            tourStep = Math.Max(0, Math.Min(tour.Count - 1, i));
            var t = tour[tourStep];
            tourTitle.Text = (tourStep + 1) + " / " + tour.Count + "    " + t.Item2;
            tourBody.Text = t.Item3;
            tourNext.Text = tourStep == tour.Count - 1 ? "Done" : "Next";
            tourBack.Enabled = tourStep > 0;

            var r = RectangleToClient(t.Item1.RectangleToScreen(t.Item1.ClientRectangle));
            r.Inflate(3, 3);
            var edges = new[] { new Rectangle(r.X, r.Y, r.Width, 2), new Rectangle(r.X, r.Bottom - 2, r.Width, 2),
                new Rectangle(r.X, r.Y, 2, r.Height), new Rectangle(r.Right - 2, r.Y, 2, r.Height) };
            for (var k = 0; k < 4; k++) { frame[k].Bounds = edges[k]; frame[k].Visible = true; frame[k].BringToFront(); }

            var w = Math.Max(200, Width - 20);
            var y = r.Y + r.Height / 2 < Height / 2 ? r.Bottom + 8 : r.Top - tourCard.Height - 8;
            y = Math.Max(4, Math.Min(Height - tourCard.Height - 4, y));
            tourCard.SetBounds(10, y, w, tourCard.Height);
            tourTitle.Width = tourBody.Width = w - 28;
            tourNext.Location = new Point(w - 14 - tourNext.Width, tourCard.Height - 44);
            tourBack.Location = new Point(tourNext.Left - 6 - tourBack.Width, tourNext.Top);
            tourSkip.Location = new Point(14, tourNext.Top);
            tourCard.Visible = true;
            tourCard.BringToFront();
            tourNext.Focus();
        }

        void EndTour()
        {
            tourStep = -1;
            foreach (var f in frame) f.Visible = false;
            if (tourCard != null) tourCard.Visible = false;
            try { Directory.CreateDirectory(Util.AppDir); File.WriteAllText(TourFlag, "seen"); } catch (IOException) { }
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
            var x0 = r.X + Indent(row);
            if (row.Kind == "more")
            {
                TextRenderer.DrawText(g, "Show more", Theme.Small, new Rectangle(x0 + 44, r.Y, r.Width, r.Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                return;
            }
            if (row.Kind == "project" || row.Kind == "newproject")
            {
                var pt = new RectangleF(x0 + 2, r.Y + 1, r.Right - x0 - 4, r.Height - 2);
                var pcy = r.Y + r.Height / 2;
                if (selected) { Theme.Fill(g, pt, 8, Theme.BlueSoft); Theme.Stroke(g, pt, 8, Theme.BlueEdge); }
                else if (e.Index == hover) Theme.Fill(g, pt, 8, Theme.Hover);
                if (row.Kind == "newproject")
                {
                    using (var p = Theme.IconPen(Theme.Muted, 1.6f)) { g.DrawLine(p, x0 + 16, pcy - 6, x0 + 16, pcy + 6); g.DrawLine(p, x0 + 10, pcy, x0 + 22, pcy); }
                    TextRenderer.DrawText(g, "New project", Theme.Body, new Rectangle(x0 + 34, r.Y, r.Width - 60, r.Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    return;
                }
                Theme.Folder(g, new RectangleF(x0 + 8, pcy - 8, 16, 16), Theme.Text);
                var pe = r.Right - 12;
                if (row.State == "current") pe = Theme.Tag(g, "OPEN", pe, pcy, Theme.Blue, false) - 8;
                else if (row.State == "none")
                {
                    var hint = "needs setup";
                    var hw = TextRenderer.MeasureText(g, hint, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width;
                    TextRenderer.DrawText(g, hint, Theme.Small, new Rectangle(pe - hw, r.Y, hw + 2, r.Height), Theme.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    pe -= hw + 8;
                }
                TextRenderer.DrawText(g, row.Name, row.State == "current" ? Theme.Bold : Theme.Body, new Rectangle(x0 + 34, r.Y, Math.Max(0, pe - x0 - 34), r.Height), Theme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                return;
            }
            var cy = r.Y + r.Height / 2;
            var ext = Path.GetExtension(row.Name).ToLowerInvariant();
            var stem = Path.GetFileNameWithoutExtension(row.Name);
            var tile = new RectangleF(x0 + 2, r.Y + 1, r.Right - x0 - 4, r.Height - 2);
            if (selected) { Theme.Fill(g, tile, 8, Theme.BlueSoft); Theme.Stroke(g, tile, 8, Theme.BlueEdge); Theme.Fill(g, new RectangleF(tile.X + 1, tile.Y + 6, 2.5f, tile.Height - 12), 1.2f, Theme.Blue); }
            else if (e.Index == hover) Theme.Fill(g, tile, 8, Theme.Hover);

            // right column: version (like a thread's time), then the state tag, then folder counts
            var edge = r.Right - 10;
            if (row.F != null)
            {
                var v = "v" + row.F.Version;
                var vw = TextRenderer.MeasureText(g, v, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width;
                TextRenderer.DrawText(g, v, Theme.Small, new Rectangle(edge - vw, r.Y, vw + 2, r.Height), Theme.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                edge -= Math.Max(vw, 18) + 8;
            }
            if (row.State == "mine") edge = (last != null && last.IsDraft(row.Rel) ? Theme.Tag(g, "DRAFT", edge, cy, Theme.Text, false) : Theme.Tag(g, "YOU", edge, cy, Theme.Accent, true)) - 8;
            else if (row.State == "other") edge = Theme.Tag(g, row.F.LockedBy.ToUpperInvariant(), edge, cy, Theme.Red, true) - 8;
            else if (row.State == "update") edge = Theme.UpdateMark(g, "v" + row.F.Version, edge, cy) - 8;
            else if (row.State == "outside") edge = Theme.Tag(g, "NOT SYNCED", edge, cy, Theme.Red, false) - 8;

            int tx;
            if (row.Expandable)
            {
                // like the rack's shelf header: chevron, folder, name ... "9 parts · 3 locked"
                if (row.Locked > 0)
                {
                    var lk = " · " + row.Locked + " locked";
                    var lw = TextRenderer.MeasureText(g, lk, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width;
                    TextRenderer.DrawText(g, lk, Theme.Small, new Rectangle(edge - lw, r.Y, lw + 2, r.Height), Theme.Red, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    edge -= lw;
                }
                var parts = row.Children + (row.Children == 1 ? " part" : " parts");
                var pw = TextRenderer.MeasureText(g, parts, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width;
                TextRenderer.DrawText(g, parts, Theme.Small, new Rectangle(edge - pw, r.Y, pw + 2, r.Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                edge -= pw + 10;
                Theme.Chevron(g, new RectangleF(x0 + 4, cy - 6, 12, 12), Theme.Muted, row.Expanded);
                Theme.Folder(g, new RectangleF(x0 + 20, cy - 8, 16, 16), Theme.Text);
                tx = x0 + 42;
            }
            else
            {
                // shelf position (G-03), then the part's picture, like a bin label on a rack
                var px = x0 + 8;
                if (row.Bin != null)
                {
                    TextRenderer.DrawText(g, row.Bin, Theme.Label, new Rectangle(px, r.Y, 32, r.Height), Theme.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    px += 32;
                }
                var thumb = row.Rel != null && last != null ? thumbs.Get(last.FullPath(row.Rel)) : null;
                Theme.FilePicture(g, new RectangleF(px, cy - 10, 20, 20), thumb, ext, row.State == "outside");
                tx = px + 28;
            }
            var name = row.Kind == "group" ? row.Name : stem + (ext == ".slddrw" ? " (drawing)" : "");
            var nameFont = row.IsOpen || row.Expandable ? Theme.Bold : Theme.Body;   // bold = open in SOLIDWORKS on this PC
            var nw = Math.Max(0, Math.Min(TextRenderer.MeasureText(g, name, nameFont, Size.Empty, TextFormatFlags.NoPadding).Width + 2, edge - tx));
            TextRenderer.DrawText(g, name, nameFont, new Rectangle(tx, r.Y, nw, r.Height), row.State == "outside" ? Theme.Faint : Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            // quiet extras after the name: where it lives (search), notes, who else has it open
            var ax = tx + nw + 7;
            Action<string, Action<float, float>> extra = (text, icon) =>
            {
                var w = TextRenderer.MeasureText(g, text, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width + (icon != null ? 15 : 0);
                if (ax + w > edge) return;
                if (icon != null) icon(ax, cy - 4);
                TextRenderer.DrawText(g, text, Theme.Small, new Rectangle(ax + (icon != null ? 15 : 0), r.Y, w, r.Height), Theme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                ax += w + 7;
            };
            if (row.Parent != null) extra("in " + Path.GetFileNameWithoutExtension(row.Parent), null);
            if (row.F != null && row.F.Notes > 0) extra(row.F.Notes.ToString(), (x, y) => Theme.Note(g, x, y - 1, Theme.Muted));
            var viewers = row.F == null ? new List<string>() : row.F.OpenBy.Where(n => n != me && n != row.F.LockedBy).ToList();
            if (viewers.Count > 0) extra(viewers[0] + (viewers.Count > 1 ? " +" + (viewers.Count - 1) : ""), (x, y) => Theme.Eye(g, x, y, Theme.Muted));
        }

        static int Indent(FileRow r) { return r.Depth * 14; }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        void DrawActivity(object sender, DrawItemEventArgs e)
        {
            using (var b = new SolidBrush(activity.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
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

        string Selected { get { var r = files.SelectedItem as FileRow; return r != null && r.Kind == "file" ? r.Rel : null; } }

        void WithSelected(Action<string> act)
        {
            var s = Selected;
            if (s != null && addin != null) act(s);
        }

        // The red lockout board (who holds what) and your bench (files you're editing or drafting).
        void UpdateBoardAndBench(SyncEngine e)
        {
            var all = e.Files();
            var locked = all.Where(f => f.LockedBy != null).ToList();
            board.Count = locked.Count;
            board.Holders = locked.GroupBy(f => f.LockedBy).OrderByDescending(gr => gr.Count())
                .Select(gr => new KeyValuePair<string, int>(gr.Key == me ? "You" : gr.Key, gr.Count())).ToList();
            board.Visible = locked.Count > 0;
            board.Invalidate();
            navLocks.Text = locked.Count == 0 ? "Nothing locked" : locked.Count + " locked";
            navLocks.AccessibleName = navLocks.Text;
            navLocks.Badge = string.Join(" · ", board.Holders.Select(h => h.Key + " " + h.Value));
            navLocks.BadgeLive = locked.Count > 0;
            navLocks.Invalidate();
            bench.Items = all.Where(f => f.LockedBy == me).Select(f =>
            {
                var draft = e.IsDraft(f.Path);
                var others = f.OpenBy.Where(n => n != me).ToList();
                return new Bench.Item
                {
                    Rel = f.Path, Name = Path.GetFileNameWithoutExtension(f.Path), Ext = Path.GetExtension(f.Path).ToLowerInvariant(), Draft = draft,
                    Detail = draft ? "Draft · private saves" : "Editing · v" + f.Version + " saved " + Theme.Ago(f.UpdatedAt)
                        + (others.Count > 0 ? " · " + others[0] + " is viewing" : ""),
                    Thumb = thumbs.Get(e.FullPath(f.Path)),
                };
            }).OrderBy(i => i.Draft ? 1 : 0).ToList();
            benchWrap.Visible = bench.Items.Count > 0;
            bench.Invalidate();
            // "Your work": the file open right now (if it isn't already yours), then everything you're editing
            var items = bench.Items.Select(b => new WorkCards.Item { Rel = b.Rel, Name = b.Name, Ext = b.Ext, Thumb = b.Thumb, On = true, Draft = b.Draft,
                Detail = b.Draft ? "Draft · switch off to publish" : b.Detail }).ToList();
            var open = activeRel == null ? null : all.FirstOrDefault(f => string.Equals(f.Path, activeRel, StringComparison.OrdinalIgnoreCase));
            if (open != null && open.LockedBy != me)
                items.Insert(0, new WorkCards.Item { Rel = open.Path, Name = Path.GetFileNameWithoutExtension(open.Path), Ext = Path.GetExtension(open.Path).ToLowerInvariant(),
                    Thumb = thumbs.Get(e.FullPath(open.Path)), Other = open.LockedBy != null,
                    Detail = open.LockedBy != null ? open.LockedBy + " is editing it. Switch on to ask them for it." : "Open now, read-only. Switch on to edit it." });
            work.Items = items;
            work.Height = work.WantedHeight;
            work.Invalidate();
            var y = 0;
            var w = Math.Max(1, ClientSize.Width); // topStack may still be hidden, so size from the panel itself
            topStack.Width = w;                     // parent first, so the anchored children don't stretch twice
            if (locked.Count > 0) { board.SetBounds(0, 0, w, 38); y = 38; }
            if (bench.Items.Count > 0) { benchWrap.SetBounds(0, y, w, bench.WantedHeight + 10); y += bench.WantedHeight + 10; }
            topStack.Height = y;
            topStack.Visible = y > 0;
        }

        void UpdateCard(FileRow row)
        {
            if (row == null || row.Kind != "file") { card.FileName = ""; card.Invalidate(); return; }
            card.FileName = Path.GetFileNameWithoutExtension(row.Name);
            card.Ext = Path.GetExtension(row.Name).ToLowerInvariant();
            card.Thumb = row.Rel != null && last != null ? thumbs.Get(last.FullPath(row.Rel)) : null;
            card.Teammate = row.State == "other";
            string parent;
            parentOf.TryGetValue(row.Rel ?? "", out parent);
            if (row.F == null)
            {
                card.Line1 = row.Section == "not uploaded yet" ? "In the folder, not uploaded yet" : "Not synced: used from outside the project folder";
                card.Line2 = row.Section ?? "";
            }
            else
            {
                card.Line1 = row.State == "other" ? row.F.LockedBy + " is editing this"
                    : row.State == "mine" ? (last != null && last.IsDraft(row.Rel) ? "Draft · only you see your saves" : "You are editing this")
                    : row.State == "update" ? "v" + row.F.Version + " ready · you have v" + row.Have
                    : "Read-only until you lock it";
                var watchers = row.F.OpenBy.Where(n => n != me && n != row.F.LockedBy).ToList();
                card.Line2 = "v" + row.F.Version + " by " + (row.F.Author == me ? "you" : row.F.Author) + " " + Theme.Ago(row.F.UpdatedAt)
                    + (parent != null ? " · in " + Path.GetFileNameWithoutExtension(parent) : "")
                    + (watchers.Count > 0 ? " · " + string.Join(", ", watchers) + " viewing" : "")
                    + (row.F.Notes > 0 ? " · " + row.F.Notes + (row.F.Notes == 1 ? " note" : " notes") : "");
            }
            card.Invalidate();
        }

        void UpdateButtons()
        {
            var row = files.SelectedItem as FileRow;
            UpdateCard(row);
            var real = row != null && row.Kind == "file" && row.F != null;
            hideBtn.Text = row != null && row.Rel != null && hidden.Contains(row.Rel) ? "Unhide" : "Hide";   // tabs are gone; hidden files sit in the Hidden folder
            hideBtn.Enabled = row != null && row.Kind == "file" && row.Rel != null;
            hideBtn.Invalidate();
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
            var want = notes.Count == 0 ? new List<string> { "Saves, locks and updates from your team show up here." } : notes.Take(3).ToList(); // the full log is in More > Activity
            if (want.SequenceEqual(activity.Items.Cast<string>())) return;
            activity.BeginUpdate();
            activity.Items.Clear();
            foreach (var n in want) activity.Items.Add(n);
            activity.EndUpdate();
        }

        string rowSig = "";
        string RowSig(FileRow r)
        {
            var f = r.F;
            return string.Join("|", r.Kind, r.Rel, r.Name, r.Depth, r.State, r.Have, r.Expanded, r.Children, r.Locked, r.IsOpen, r.Bin, r.Parent, r.Section,
                f == null ? "" : f.Version + "/" + f.LockedBy + "/" + f.Notes + "/" + string.Join(",", f.OpenBy),
                r.Rel != null && last != null && last.IsDraft(r.Rel));
        }

        void SetStatus(Color dot, string text)
        {
            if (header.StatusDot == dot && header.StatusText == text) return;
            header.StatusDot = dot;
            header.StatusText = text;
            header.Invalidate();
        }

        public void ShowSetupNeeded(string problem)
        {
            last = null;
            header.Project = "";
            header.Online = new List<string>();
            topStack.Visible = false;
            navTeam.Badge = "Not set up";
            navTeam.BadgeLive = false;
            navLocks.Text = "Nothing locked";
            navLocks.Badge = null;
            navLocks.Invalidate();
            filesHead.Text = "Files";
            work.Items = new List<WorkCards.Item>();
            work.Height = work.WantedHeight;
            SetStatus(Theme.Red, "Not set up: " + problem);
            files.Items.Clear();
            rowSig = "";
            tabs.Counts[0] = tabs.Counts[1] = tabs.Counts[2] = tabs.Counts[3] = 0;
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
            header.Project = e.Cfg.ProjectId;
            header.Me = me;
            var onlineNow = e.Online().OrderBy(n => n == me ? 0 : 1).ToList();
            if (!onlineNow.SequenceEqual(header.Online) || header.Project != e.Cfg.ProjectId) { header.Online = onlineNow; header.Project = e.Cfg.ProjectId; header.Invalidate(); }
            var online = e.Online().Count;
            navTeam.Badge = e.Paused ? "Paused" : e.Connected ? (online <= 1 ? "Live" : "Live · " + online + " online") : "Offline";
            navTeam.BadgeLive = e.Connected && !e.Paused;
            navTeam.Invalidate();
            filesHead.Text = e.Cfg.ProjectId + " · " + e.Files().Count + " files";
            filesHead.Invalidate();
            UpdateBoardAndBench(e);
            var both = BuildRows(e);
            tabs.Counts[0] = both[0].Count(r => r.Kind == "file" && r.Depth == 0);
            tabs.Counts[1] = both[1].Count;
            tabs.Counts[2] = both[2].Count;
            var projRows = ProjectRows(e);
            tabs.Counts[3] = projRows.Count - 1;
            tabs.Invalidate();
            var q = search.Query;
            var rows = tabs.Selected == 3 ? projRows : q.Length > 0 ? SearchRows(e, q) : both[tabs.Selected];
            foreach (var r in both[0].Concat(both[1]).Concat(rows))
                r.IsOpen = r.Rel != null && openRels.Contains(r.Rel, StringComparer.OrdinalIgnoreCase);

            var waiting = e.Files().Count(f => e.LocalVersion(f.Path) < f.Version);
            if (e.Paused) SetStatus(Theme.Faint, "Paused" + (waiting > 0 ? "  \u00B7  " + waiting + " update" + (waiting == 1 ? "" : "s") + " waiting" : ""));
            else if (e.Activity != null) SetStatus(Theme.Accent, e.Activity);
            else if (e.Connected) SetStatus(Theme.Accent, "Live  \u00B7  " + e.Status.Replace("Up to date (", "synced ").TrimEnd(')'));
            else SetStatus(Theme.Red, "Offline  \u00B7  " + e.Status.Replace("Offline: ", ""));
            if (pause.Checked != e.Paused) pause.Checked = e.Paused;

            var selected = files.SelectedItem as FileRow;
            var selKey = selected == null ? null : selected.Rel + "|" + selected.Depth;
            var top = files.TopIndex;
            // Rebuild only if something visible changed; refreshes fire on every heartbeat and used to repaint everything each time.
            var sig = string.Join(";", rows.Select(RowSig));
            if (sig != rowSig)
            {
                rowSig = sig;
                files.BeginUpdate();
                files.Items.Clear();
                foreach (var r in rows) files.Items.Add(r);
                var again = rows.FindIndex(r => r.Rel + "|" + r.Depth == selKey);
                if (again >= 0) files.SelectedIndex = again;
                files.EndUpdate();
                if (top < files.Items.Count) files.TopIndex = top; // after EndUpdate, or the update's own scroll-to-selection wins
            }
            if (selectActive && !search.HasFocus)
            {
                var ai = activeRel == null ? -1 : rows.FindIndex(r => r.Kind == "file" && string.Equals(r.Rel, activeRel, StringComparison.OrdinalIgnoreCase));
                if (ai >= 0) { files.SelectedIndex = ai; files.TopIndex = Math.Max(0, ai - 2); }
            }
            selectActive = false;
            UpdateStrip(e);
            if (!tourSeen && IsHandleCreated) { tourSeen = true; BeginInvoke(new Action(StartTour)); }
            empty.Text = tabs.Selected == 0
                ? "No assemblies yet\n\nSave an assembly into the project folder and its parts will appear underneath it."
                : tabs.Selected == 1
                ? "Every part is used by an assembly.\n\nParts that aren't in any assembly show up here."
                : "Nothing hidden\n\nSelect a file and click Hide (or press Delete) to tuck it away here.";
            if (e.Files().Count == 0 && tabs.Selected != 2 && tabs.Selected != 3) empty.Text = "No files yet\n\nSave SOLIDWORKS files into\n" + e.Cfg.LocalFolder + "\nor click Upload new.";
            if (q.Length > 0) empty.Text = "No files match “" + q + "”";
            if (empty.Visible != (rows.Count == 0))
            {
                empty.Visible = rows.Count == 0;
                if (empty.Visible) empty.BringToFront(); else files.BringToFront();
            }
            else if (empty.Visible) empty.Invalidate();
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
                if (!tokens.All(t => hay.Contains(t)) || hidden.Contains(f.Path)) continue;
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
            var name = Path.GetFileNameWithoutExtension(path ?? "");
            banner.Act.Click -= BannerAct;
            if (type == "nudge")
            {
                banner.Title = (from ?? "A teammate") + " is waiting for " + name;
                banner.Body = "Release it when you're done so they can edit.";
                banner.Act.Text = "Release now";
                banner.Act.Primary = true;
            }
            else if (type == "comment")
            {
                banner.Title = (from ?? "A teammate") + " left you a note on " + name;
                banner.Body = "Open it to read and reply.";
                banner.Act.Text = "Read";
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
            if (alertType == "nudge") addin.ReleaseFromPane(alertPath);
            else if (alertType == "comment") ShowNotes(alertPath);
            else addin.LockFromPane(alertPath);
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
            var show = activeRel != null && !(f != null && f.LockedBy == me); // your own files are already on your bench
            strip.Visible = show;
            foreach (var g in gap) g.Visible = show;
            if (!show) return;
            strip.Ext = Path.GetExtension(activeRel).ToLowerInvariant();
            strip.FileName = Path.GetFileNameWithoutExtension(activeRel);
            strip.Thumb = thumbs.Get(e.FullPath(activeRel));
            strip.Who = null;
            strip.Action.Visible = true;
            var others = f == null ? new List<string>() : f.OpenBy.Where(n => n != me && n != f.LockedBy).ToList();
            var alsoOpen = others.Count > 0 ? " · " + others[0] + (others.Count > 1 ? " +" + (others.Count - 1) : "") + " viewing" : "";
            var width = 70;
            if (f == null) { strip.Detail = "Not uploaded yet"; strip.Action.Visible = false; }
            else if (f.LockedBy == me && e.IsDraft(f.Path)) { stripMode = "publish"; strip.Detail = "Draft · only you see your saves"; strip.Action.Text = "Publish"; strip.Action.Primary = true; }
            else if (f.LockedBy == me) { stripMode = "release"; strip.Detail = "You're editing this · v" + f.Version + alsoOpen; strip.Action.Text = "Release"; strip.Action.Primary = false; }
            else if (f.LockedBy != null) { stripMode = "ask"; strip.Detail = f.LockedBy + " is editing this"; strip.Who = f.LockedBy; strip.Action.Text = "Ask to release"; strip.Action.Primary = false; width = 118; }
            else { stripMode = "lock"; strip.Detail = "Read-only · v" + f.Version + alsoOpen; strip.Action.Text = "Lock"; strip.Action.Primary = true; }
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
                    if (v.ContainsKey("deleted") && v["deleted"] is bool && (bool)v["deleted"]) summary = "Deleted (restore an earlier version to bring it back)";
                    var note = v.ContainsKey("note") ? engine.DecodeMeta(v["note"]) : null;
                    if (!string.IsNullOrEmpty(note)) summary = "“" + note + "”  " + summary;
                    lv.Items.Add(new ListViewItem(new[] { "v" + v["version"], (string)v["author"], when.ToString("d MMM HH:mm"), summary })
                        { Tag = Convert.ToInt32(v["version"]), ToolTipText = summary, Name = (string)v["author"] });
                }
                var restore = new GlassButton("Restore for everyone", true) { Width = 180 };
                var addNote = new GlassButton("Add note", false) { Width = 110 };
                restore.Enabled = addNote.Enabled = false;
                lv.SelectedIndexChanged += (s, e) =>
                {
                    restore.Enabled = lv.SelectedItems.Count > 0;
                    addNote.Enabled = lv.SelectedItems.Count > 0 && lv.SelectedItems[0].Name == engine.Cfg.UserName;
                };
                addNote.Click += (s, e) =>
                {
                    var version = (int)lv.SelectedItems[0].Tag;
                    var text = Ask(form, "Note for v" + version, "What did you change in this version?", "");
                    if (string.IsNullOrWhiteSpace(text)) return;
                    var err = engine.SetNote(rel, version, text.Trim());
                    if (err != null) { MessageBox.Show(form, err, "SolidSync"); return; }
                    lv.SelectedItems[0].SubItems[3].Text = "“" + text.Trim() + "”  " + lv.SelectedItems[0].SubItems[3].Text;
                };
                var hint = new Label { Text = "Pick a version. Nothing is deleted: newer versions stay in the history.", Dock = DockStyle.Top,
                    Height = 30, ForeColor = Theme.Muted, Padding = new Padding(8, 8, 8, 0) };
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(8), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Backdrop };
                bar.Controls.Add(restore);
                bar.Controls.Add(addNote);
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

        // A small one-line (or multi-line) text prompt. Returns null on cancel.
        static string Ask(IWin32Window owner, string title, string prompt, string initial, bool multiline = false)
        {
            using (var f = new Form { Text = title, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, ClientSize = new Size(420, multiline ? 200 : 120), BackColor = Theme.Backdrop, Font = Theme.Body })
            {
                var label = new Label { Text = prompt, Left = 12, Top = 12, Width = 396, Height = 20 };
                var box = new TextBox { Text = initial, Left = 12, Top = 36, Width = 396, Multiline = multiline, Height = multiline ? 110 : 24 };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 252, Top = f.ClientSize.Height - 40, Width = 74 };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 334, Top = ok.Top, Width = 74 };
                f.Controls.AddRange(new Control[] { label, box, ok, cancel });
                f.AcceptButton = multiline ? null : ok;
                f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }

        static Form Dialog(string title, int w, int h)
        {
            return new Form { Text = title, Font = Theme.Body, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(w, h),
                MinimizeBox = false, ShowInTaskbar = false, BackColor = Theme.Backdrop };
        }

        static FlowLayoutPanel ButtonBar()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(8), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Backdrop };
        }

        static string When(object ms) { return DateTimeOffset.FromUnixTimeMilliseconds(Convert.ToInt64(ms)).LocalDateTime.ToString("d MMM HH:mm"); }

        void ToggleDraft(string rel)
        {
            var e = last;
            if (e == null) return;
            if (e.IsDraft(rel))
            {
                if (MessageBox.Show(this, "Publish your draft of " + Path.GetFileName(rel) + " to the team now?", "SolidSync", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    e.Publish(rel);
            }
            else
            {
                var err = e.StartDraft(rel);
                if (err != null) MessageBox.Show(this, err, "SolidSync");
            }
            RefreshFrom(e);
        }

        void RenameFile(string rel)
        {
            var e = last;
            if (e == null) return;
            if (parentOf.ContainsKey(rel))
            {
                MessageBox.Show(this, Path.GetFileName(rel) + " is used by " + parentOf[rel] + ". Renaming it here would break that assembly.\n\n"
                    + "Rename it inside SOLIDWORKS instead (right-click the part in the assembly tree > Rename), then save.", "SolidSync");
                return;
            }
            if (openRels.Contains(rel, StringComparer.OrdinalIgnoreCase)) { MessageBox.Show(this, "Close " + Path.GetFileName(rel) + " in SOLIDWORKS first.", "SolidSync"); return; }
            var name = Ask(this, "Rename", "New name for " + Path.GetFileName(rel) + ":", Path.GetFileName(rel));
            if (string.IsNullOrWhiteSpace(name) || name == Path.GetFileName(rel)) return;
            if (!string.Equals(Path.GetExtension(name), Path.GetExtension(rel), StringComparison.OrdinalIgnoreCase)) name += Path.GetExtension(rel);
            var dir = Path.GetDirectoryName(rel.Replace('/', '\\'));
            var err = e.Rename(rel, (string.IsNullOrEmpty(dir) ? "" : dir.Replace('\\', '/') + "/") + name.Trim());
            if (err != null) MessageBox.Show(this, err, "SolidSync");
        }

        void DeleteFile(string rel)
        {
            var e = last;
            if (e == null) return;
            var used = parentOf.ContainsKey(rel) ? "\n\nWarning: " + parentOf[rel] + " uses it, so that assembly will be missing a part." : "";
            if (MessageBox.Show(this, "Delete " + Path.GetFileName(rel) + " for everyone?" + used + "\n\nNothing is erased: it moves to More > Deleted files, and "
                + "everyone's copy moves to the .solidsync\\deleted folder. You can bring it back any time.", "SolidSync",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            var err = e.Delete(rel);
            if (err != null) MessageBox.Show(this, err, "SolidSync");
        }

        void ShowNotes(string rel)
        {
            var e = last;
            if (e == null || rel == null) return;
            using (var form = Dialog("Notes on " + Path.GetFileName(rel), 520, 420))
            {
                var list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, HorizontalScrollbar = true };
                Action load = () =>
                {
                    list.Items.Clear();
                    try
                    {
                        foreach (var c in e.Comments(rel))
                            list.Items.Add(When(c["createdAt"]) + "  " + c["author"] + ":  " + (e.DecodeMeta(c["body"]) ?? "(can't read: wrong project password?)"));
                    }
                    catch (Exception ex) { list.Items.Add("Couldn't load notes: " + ex.Message); }
                    if (list.Items.Count == 0) list.Items.Add("No notes yet. Write one below; type @Name to notify a teammate.");
                };
                var box = new TextBox { Dock = DockStyle.Bottom, Multiline = true, Height = 70 };
                var send = new GlassButton("Send", true) { Width = 100 };
                send.Click += (s, ev) =>
                {
                    if (string.IsNullOrWhiteSpace(box.Text)) return;
                    var err = e.AddComment(rel, box.Text.Trim());
                    if (err != null) { MessageBox.Show(form, err, "SolidSync"); return; }
                    box.Text = "";
                    load();
                };
                var bar = ButtonBar();
                bar.Controls.Add(send);
                bar.Controls.Add(new Label { Text = "Type @Name to notify someone", AutoSize = true, ForeColor = Theme.Muted, Padding = new Padding(0, 10, 10, 0) });
                form.Controls.Add(list);
                form.Controls.Add(box);
                form.Controls.Add(bar);
                load();
                form.ShowDialog(this);
            }
        }

        void ShowMilestones()
        {
            var e = last;
            if (e == null) return;
            using (var form = Dialog("Milestones", 560, 380))
            {
                var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, BorderStyle = BorderStyle.None };
                lv.Columns.Add("Milestone", 240);
                lv.Columns.Add("By", 90);
                lv.Columns.Add("When", 110);
                lv.Columns.Add("Files", 60);
                Action load = () =>
                {
                    lv.Items.Clear();
                    try
                    {
                        foreach (var m in e.Milestones())
                        {
                            var filesOf = (Dictionary<string, object>)m["files"];
                            lv.Items.Add(new ListViewItem(new[] { (string)m["name"], (string)m["createdBy"], When(m["createdAt"]), filesOf.Count.ToString() }) { Tag = m });
                        }
                    }
                    catch (Exception ex) { MessageBox.Show(form, "Couldn't load milestones: " + ex.Message, "SolidSync"); }
                };
                var create = new GlassButton("Save milestone now", true) { Width = 170 };
                var download = new GlassButton("Download a copy", false) { Width = 150, Enabled = false };
                lv.SelectedIndexChanged += (s, ev) => download.Enabled = lv.SelectedItems.Count > 0;
                create.Click += (s, ev) =>
                {
                    var name = Ask(form, "New milestone", "Name it (e.g. \"Sent to manufacturer\"). It records every file's current version.", "");
                    if (string.IsNullOrWhiteSpace(name)) return;
                    var err = e.CreateMilestone(name.Trim());
                    if (err != null) MessageBox.Show(form, err, "SolidSync"); else load();
                };
                download.Click += (s, ev) =>
                {
                    var m = (Dictionary<string, object>)lv.SelectedItems[0].Tag;
                    using (var pick = new FolderBrowserDialog { Description = "Where should the copy of \"" + m["name"] + "\" go? (Pick an empty folder outside the project folder.)" })
                    {
                        if (pick.ShowDialog(form) != DialogResult.OK) return;
                        if (pick.SelectedPath.StartsWith(Path.GetFullPath(e.Cfg.LocalFolder), StringComparison.OrdinalIgnoreCase))
                        { MessageBox.Show(form, "Pick a folder outside the project folder, so the old versions don't get synced as changes.", "SolidSync"); return; }
                        form.Cursor = Cursors.WaitCursor;
                        var err = e.DownloadMilestone((Dictionary<string, object>)m["files"], pick.SelectedPath, null);
                        form.Cursor = Cursors.Default;
                        if (err != null) MessageBox.Show(form, err, "SolidSync");
                        else { MessageBox.Show(form, "Saved " + ((Dictionary<string, object>)m["files"]).Count + " files to " + pick.SelectedPath, "SolidSync"); System.Diagnostics.Process.Start(pick.SelectedPath); }
                    }
                };
                var bar = ButtonBar();
                bar.Controls.Add(create);
                bar.Controls.Add(download);
                form.Controls.Add(lv);
                form.Controls.Add(bar);
                load();
                form.ShowDialog(this);
            }
        }

        void ShowDeleted()
        {
            var e = last;
            if (e == null) return;
            using (var form = Dialog("Deleted files", 520, 340))
            {
                var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, BorderStyle = BorderStyle.None };
                lv.Columns.Add("File", 250);
                lv.Columns.Add("Deleted by", 100);
                lv.Columns.Add("When", 120);
                foreach (var d in e.Deleted())
                    lv.Items.Add(new ListViewItem(new[] { (string)d["path"], (string)d["author"], When(d["deletedAt"]) }) { Tag = d });
                var restore = new GlassButton("Bring it back", true) { Width = 140, Enabled = false };
                lv.SelectedIndexChanged += (s, ev) => restore.Enabled = lv.SelectedItems.Count > 0;
                restore.Click += (s, ev) =>
                {
                    var d = (Dictionary<string, object>)lv.SelectedItems[0].Tag;
                    var err = e.Restore((string)d["path"], Convert.ToInt32(d["version"]) - 1); // the version before the deletion
                    if (err != null) { MessageBox.Show(form, err, "SolidSync"); return; }
                    lv.Items.Remove(lv.SelectedItems[0]);
                };
                var bar = ButtonBar();
                bar.Controls.Add(restore);
                bar.Controls.Add(new Label { Text = lv.Items.Count == 0 ? "Nothing has been deleted." : "History is kept for every deleted file.", AutoSize = true,
                    ForeColor = Theme.Muted, Padding = new Padding(0, 10, 10, 0) });
                form.Controls.Add(lv);
                form.Controls.Add(bar);
                form.ShowDialog(this);
            }
        }

        void ShowTeam()
        {
            var e = last;
            if (e == null) return;
            var api = new Api(e.Cfg);
            bool admin;
            try { admin = (bool)api.Me()["isAdmin"]; }
            catch (Exception ex) { MessageBox.Show(this, "Can't reach the server: " + ex.Message, "SolidSync"); return; }
            if (!admin)
            {
                MessageBox.Show(this, "Only the team admin (the first person who signed up) can see the team list and invite people.", "SolidSync");
                return;
            }
            using (var form = Dialog("Team", 520, 380))
            {
                var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, BorderStyle = BorderStyle.None };
                lv.Columns.Add("Name", 140);
                lv.Columns.Add("Email", 230);
                lv.Columns.Add("Since", 110);
                Action load = () =>
                {
                    lv.Items.Clear();
                    foreach (Dictionary<string, object> u in (System.Collections.IEnumerable)api.Users()["users"])
                        lv.Items.Add(new ListViewItem(new[] { (string)u["name"] + (Convert.ToBoolean(u["isAdmin"]) ? " (admin)" : ""), (string)u["email"], When(u["createdAt"]) }) { Tag = u["email"] });
                };
                var invite = new GlassButton("Copy invite", true) { Width = 130 };
                var remove = new GlassButton("Remove", false) { Width = 100, Enabled = false };
                lv.SelectedIndexChanged += (s, ev) => remove.Enabled = lv.SelectedItems.Count > 0;
                invite.Click += (s, ev) =>
                {
                    try
                    {
                        Clipboard.SetText("Join our SolidSync team:\r\n1. Download the add-in: " + e.Cfg.ServerUrl.TrimEnd('/') + "/SolidSync-addin.zip and run install.cmd\r\n"
                            + "2. In SOLIDWORKS open the SolidSync tab > More > Settings > Create an account\r\n"
                            + "   Server: " + e.Cfg.ServerUrl + "\r\n   Sign-up code: " + api.InviteCode() + "\r\n"
                            + "3. Project: " + e.Cfg.ProjectId + " (ask me for the project password in person, not in this message)\r\n");
                        MessageBox.Show(form, "Invite copied. Paste it into a private message. Send the project password separately.", "SolidSync");
                    }
                    catch (Exception ex) { MessageBox.Show(form, ex.Message, "SolidSync"); }
                };
                remove.Click += (s, ev) =>
                {
                    var email = (string)lv.SelectedItems[0].Tag;
                    if (MessageBox.Show(form, "Remove " + email + "? They're signed out at once and can't sign back in. Their files and history stay.",
                        "SolidSync", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                    try { api.RemoveUser(email); load(); } catch (Exception ex) { MessageBox.Show(form, ex.Message, "SolidSync"); }
                };
                var bar = ButtonBar();
                bar.Controls.Add(invite);
                bar.Controls.Add(remove);
                form.Controls.Add(lv);
                form.Controls.Add(bar);
                try { load(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "SolidSync"); return; }
                form.ShowDialog(this);
            }
        }

        void OpenSettings()
        {
            var cfg = Config.Load();
            using (var form = new SettingsForm(cfg))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                cfg.Remember();
                ApplyConfig(cfg);
            }
        }

        // Save the config and restart sync on it (creating the project on the server if it's new).
        void ApplyConfig(Config cfg)
        {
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

        // ---------------- projects tab

        List<string> projectIds = new List<string>();
        bool projectsLoading;

        // The server's project list, fetched off the UI thread.
        void LoadProjects(SyncEngine e)
        {
            if (projectsLoading) return;
            projectsLoading = true;
            var cfg = e.Cfg;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                List<string> ids = null;
                try { ids = new Api(cfg).ListProjects(); } catch (Exception ex) { Util.Log("project list failed: " + ex.Message); }
                Post(() => { projectsLoading = false; if (ids != null) { projectIds = ids; if (last != null) RefreshFrom(last); } });
            });
        }

        // Every project the server has or this PC remembers, the open one first, then "New project".
        List<FileRow> ProjectRows(SyncEngine e)
        {
            var cur = e.Cfg.ProjectId;
            var saved = e.Cfg.Saved ?? new List<SavedProject>();
            var ids = projectIds.Concat(saved.Select(s => s.Id)).Concat(new[] { cur }).Where(i => !string.IsNullOrEmpty(i))
                .Distinct().OrderBy(i => i == cur ? 0 : 1).ThenBy(i => i).ToList();
            var rows = ids.Select(i => new FileRow { Kind = "project", Name = i, State = i == cur ? "current" : saved.Any(s => s.Id == i && s.PasswordProtected != "") ? "saved" : "none" }).ToList();
            rows.Add(new FileRow { Kind = "newproject", Name = "New project" });
            return rows;
        }

        void ProjectClick(FileRow row)
        {
            if (addin == null) return;
            if (row.Kind == "newproject") { OpenProject(null); return; }
            if (row.State != "current") OpenProject(row.Name);
        }

        // Switch to a project (null = make a new one). A project this PC remembers opens straight away; otherwise ask for its password and folder.
        void OpenProject(string id)
        {
            var cfg = Config.Load();
            var parent = string.IsNullOrEmpty(cfg.LocalFolder) ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                : (Path.GetDirectoryName(cfg.LocalFolder.TrimEnd('\\', '/')) ?? cfg.LocalFolder);
            var s = id == null ? null : cfg.FindSaved(id);
            string folder, pass = null;
            if (s != null && s.PasswordProtected != "" && Directory.Exists(s.Folder)) folder = s.Folder;
            else
                using (var f = new ProjectForm(id, parent))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return;
                    id = f.ProjectId; folder = f.Folder; pass = f.Password;
                }
            cfg.Remember(); // the project we're leaving
            cfg.ProjectId = id;
            cfg.LocalFolder = folder;
            if (pass != null) cfg.ProjectPassword = pass; else cfg.ProjectPasswordProtected = s.PasswordProtected;
            cfg.Remember();
            ApplyConfig(cfg);
            tabs.Selected = 0;
            if (last != null) RefreshFrom(last);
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
