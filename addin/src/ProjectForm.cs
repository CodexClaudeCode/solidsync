using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SolidSync
{
    // Asks for what a project needs on this PC: its name (new projects), the project password and the local folder.
    class ProjectForm : Form
    {
        readonly TextBox name = new TextBox(), pass = new TextBox { UseSystemPasswordChar = true }, folder = new TextBox();
        readonly bool isNew;
        readonly string parentDir;
        public string ProjectId, Password, Folder;

        public ProjectForm(string id, string parentDir)
        {
            isNew = id == null;
            this.parentDir = parentDir;
            ProjectId = id;
            Text = isNew ? "New project" : "Open " + id;
            Font = Theme.Body;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(470, isNew ? 270 : 220);
            BackColor = Theme.Backdrop;
            if (!isNew) folder.Text = Path.Combine(parentDir, id);

            var card = new GlassPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 14) };
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, BackColor = Theme.Card };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            if (isNew) Row(grid, "Name", name, null);
            Row(grid, "Project password", pass, null);
            var browse = new GlassButton("Browse...", false) { Width = 84, Height = 28 };
            browse.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "Folder for this project's SOLIDWORKS files" })
                    if (d.ShowDialog(this) == DialogResult.OK) folder.Text = d.SelectedPath;
            };
            Row(grid, "Local folder", folder, browse);
            var note = new Label { ForeColor = Theme.Muted, BackColor = Theme.Card, AutoSize = true, MaximumSize = new Size(400, 0), Margin = new Padding(0, 8, 0, 0),
                Text = isNew ? "Use letters, numbers and dashes, e.g. go-kart-2026. Everyone on the project needs the same password; it can't be recovered."
                             : "Enter the password your team set for this project. This PC remembers it for next time." };
            grid.Controls.Add(new Label { AutoSize = true, BackColor = Theme.Card });
            grid.Controls.Add(note);
            grid.SetColumnSpan(note, 2);
            card.Controls.Add(grid);
            var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 12, 12, 0), BackColor = Theme.Backdrop };
            outer.Controls.Add(card);
            var ok = new GlassButton(isNew ? "Create" : "Open", true) { Size = new Size(96, 34) };
            var cancel = new GlassButton("Cancel", false) { Size = new Size(96, 34) };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 56, Padding = new Padding(10), BackColor = Theme.Backdrop };
            bar.Controls.Add(cancel); bar.Controls.Add(ok);
            Controls.Add(outer); Controls.Add(bar);
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            ok.Click += (s, e) => Done();
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
            name.TextChanged += (s, e) => { if (isNew && (folder.Text == "" || folder.Text.StartsWith(parentDir, StringComparison.OrdinalIgnoreCase))) folder.Text = Path.Combine(parentDir, name.Text.Trim().ToLowerInvariant()); };
        }

        void Done()
        {
            if (isNew)
            {
                ProjectId = name.Text.Trim().ToLowerInvariant();
                if (!System.Text.RegularExpressions.Regex.IsMatch(ProjectId, "^[a-z0-9][a-z0-9-]{0,39}$"))
                { MessageBox.Show(this, "Name: use letters, numbers and dashes, e.g. go-kart-2026", "SolidSync"); return; }
            }
            if (pass.Text.Length < 8) { MessageBox.Show(this, "The project password needs at least 8 characters.", "SolidSync"); return; }
            if (folder.Text.Trim() == "") { MessageBox.Show(this, "Pick a folder for the project's files.", "SolidSync"); return; }
            try { Directory.CreateDirectory(folder.Text.Trim()); }
            catch (Exception ex) { MessageBox.Show(this, "Can't use that folder: " + ex.Message, "SolidSync"); return; }
            Password = pass.Text; Folder = folder.Text.Trim();
            DialogResult = DialogResult.OK;
        }

        static void Row(TableLayoutPanel grid, string label, Control input, Control extra)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 9, 12, 0), ForeColor = Theme.Muted, BackColor = Theme.Card });
            input.Dock = DockStyle.Fill; input.Margin = new Padding(0, 6, 6, 6);
            grid.Controls.Add(input);
            grid.Controls.Add(extra ?? new Label { AutoSize = true, BackColor = Theme.Card });
        }
    }
}
