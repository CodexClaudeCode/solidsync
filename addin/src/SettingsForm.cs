using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net;
using System.Windows.Forms;

namespace SolidSync
{
    // Settings: sign in (or create an account), pick the project and its project password, and the local folder.
    // The account password is only sent to the server to sign in and is never saved; the session token and the
    // project password are stored encrypted for this Windows user.
    class SettingsForm : Form
    {
        readonly Config cfg;
        readonly TextBox url = new TextBox(), email = new TextBox(), pass = new TextBox { UseSystemPasswordChar = true },
            name = new TextBox(), code = new TextBox { UseSystemPasswordChar = true },
            project = new TextBox(), projPass = new TextBox { UseSystemPasswordChar = true }, folder = new TextBox();
        readonly GlassToggle create = new GlassToggle("Create a new account") { Width = 330 };
        readonly GlassToggle autoSave = new GlassToggle("Autosave files I'm editing (10 s after a change)") { Width = 330 };
        readonly Label signedIn = new Label { AutoSize = true, ForeColor = Theme.Muted, BackColor = Theme.Card, Margin = new Padding(0, 0, 0, 4) };
        readonly List<Control> createOnly = new List<Control>();

        public SettingsForm(Config cfg)
        {
            this.cfg = cfg;
            Text = "SolidSync settings";
            Font = Theme.Body;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(520, 590);
            BackColor = Theme.Backdrop;

            url.Text = cfg.ServerUrl; email.Text = cfg.Email; name.Text = ""; project.Text = cfg.ProjectId; folder.Text = cfg.LocalFolder;
            projPass.Text = cfg.ProjectPassword;
            signedIn.Text = cfg.Token != "" ? "Signed in as " + cfg.UserName + " (" + cfg.Email + "). Leave the password empty to stay signed in."
                : "Not signed in. Enter your email and password.";

            var card = new GlassPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 16) };
            var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 12, 12, 0), BackColor = Theme.Backdrop };
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, BackColor = Theme.Card };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            Heading(grid, "ACCOUNT");
            Row(grid, "Server URL", url, null);
            Row(grid, "Email", email, null);
            Row(grid, "Password", pass, null);
            grid.Controls.Add(new Label { AutoSize = true, BackColor = Theme.Card });
            grid.Controls.Add(signedIn);
            grid.SetColumnSpan(signedIn, 2);
            Row(grid, "", create, null);
            createOnly.AddRange(Row(grid, "Your name", name, null));
            createOnly.AddRange(Row(grid, "Sign-up code", code, null));
            create.CheckedChanged += (s, e) => ShowCreate();

            Heading(grid, "PROJECT");
            Row(grid, "Project", project, null);
            Row(grid, "Project password", projPass, null);
            var browse = new GlassButton("Browse...", false) { Width = 84, Height = 30 };
            browse.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "Folder that holds this project's SOLIDWORKS files" })
                    if (d.ShowDialog(this) == DialogResult.OK) folder.Text = d.SelectedPath;
            };
            Row(grid, "Local folder", folder, browse);
            autoSave.Checked = cfg.AutoSaveSeconds > 0;
            Row(grid, "", autoSave, null);
            var note = new Label { Text = "Files are encrypted on your PC with the project password before they upload, so the server can't read them. " +
                "Everyone on the project needs the same password; it can't be recovered if everyone forgets it.",
                ForeColor = Theme.Muted, BackColor = Theme.Card, MaximumSize = new Size(440, 0), AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            grid.Controls.Add(new Label { AutoSize = true, BackColor = Theme.Card });
            grid.Controls.Add(note);
            grid.SetColumnSpan(note, 2);
            ShowCreate();
            card.Controls.Add(grid);
            outer.Controls.Add(card);

            var ok = new GlassButton("Save", true) { Size = new Size(96, 34) };
            var cancel = new GlassButton("Cancel", false) { Size = new Size(96, 34) };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 56,
                Padding = new Padding(10, 10, 10, 10), BackColor = Theme.Backdrop };
            bar.Controls.Add(cancel);
            bar.Controls.Add(ok);
            Controls.Add(outer);
            Controls.Add(bar);
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; };
            ok.Click += (s, e) => Save();
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        }

        void ShowCreate() { foreach (var c in createOnly) c.Visible = create.Checked; }

        void Save()
        {
            var p = project.Text.Trim().ToLowerInvariant();
            if (!System.Text.RegularExpressions.Regex.IsMatch(p, "^[a-z0-9][a-z0-9-]{0,39}$"))
            { MessageBox.Show(this, "Project: use letters, numbers and dashes, e.g. go-kart-2026", "SolidSync"); return; }
            if (projPass.Text.Length < 8)
            { MessageBox.Show(this, "The project password needs at least 8 characters.", "SolidSync"); return; }
            var mail = email.Text.Trim();
            var sessionOk = cfg.Token != "" && string.Equals(cfg.Email, mail, StringComparison.OrdinalIgnoreCase) && cfg.ServerUrl.TrimEnd('/') == url.Text.Trim().TrimEnd('/');
            if (pass.Text.Length > 0 || !sessionOk)
            {
                if (pass.Text.Length == 0) { MessageBox.Show(this, "Enter your email and password to sign in.", "SolidSync"); return; }
                Cursor = Cursors.WaitCursor;
                try
                {
                    var r = Api.Auth(url.Text.Trim(), create.Checked, mail, pass.Text, name.Text.Trim(), code.Text);
                    cfg.Token = (string)r["token"];
                    cfg.Email = (string)r["email"];
                    cfg.UserName = (string)r["name"];
                }
                catch (ApiException ex) { MessageBox.Show(this, ex.Message, "SolidSync"); return; }
                catch (WebException ex) { MessageBox.Show(this, "Can't reach the server: " + ex.Message, "SolidSync"); return; }
                finally { Cursor = Cursors.Default; }
            }
            cfg.ServerUrl = url.Text.Trim();
            cfg.ProjectId = p;
            cfg.ProjectPassword = projPass.Text;
            cfg.LocalFolder = folder.Text.Trim();
            cfg.AutoSaveSeconds = autoSave.Checked ? 10 : 0;
            DialogResult = DialogResult.OK;
        }

        static void Heading(TableLayoutPanel grid, string text)
        {
            var h = new Label { Text = text, AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Label, BackColor = Theme.Card, Margin = new Padding(0, 10, 0, 2) };
            grid.Controls.Add(h);
            grid.SetColumnSpan(h, 3);
        }

        // Adds label + input (+ extra) as one row; returns the controls so a row can be shown or hidden together.
        static Control[] Row(TableLayoutPanel grid, string label, Control input, Control extra)
        {
            var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 9, 12, 0), ForeColor = Theme.Muted, BackColor = Theme.Card };
            grid.Controls.Add(l);
            if (!(input is GlassToggle)) input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 6, 6, 6);
            grid.Controls.Add(input);
            var e = extra ?? new Label { AutoSize = true, BackColor = Theme.Card };
            grid.Controls.Add(e);
            return new[] { l, input, e };
        }
    }
}
