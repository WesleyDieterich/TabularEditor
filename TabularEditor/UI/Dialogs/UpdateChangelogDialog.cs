using System;
using System.Diagnostics;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using TabularEditor.UIServices;

namespace TabularEditor.UI.Dialogs
{
    internal enum UpdateDialogAction
    {
        Cancel,
        Install
    }

    internal sealed class UpdateChangelogDialog : Form
    {
        private readonly ReleaseUpdateInfo release;
        private readonly bool alreadyDownloaded;

        private readonly Label lblTitle = new Label { Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false, Padding = new Padding(AppTheme.DialogPadding, AppTheme.DialogSectionSpacing, AppTheme.DialogPadding, 4) };
        private readonly Label lblSubtitle = new Label { Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false, Padding = new Padding(AppTheme.DialogPadding, 0, AppTheme.DialogPadding, 10) };
        private readonly Panel notesHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(AppTheme.DialogPadding, 0, AppTheme.DialogPadding, 14) };
        private readonly Panel notesBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        private readonly RichTextBox notesBox = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            WordWrap = true,
            DetectUrls = false,
            BorderStyle = BorderStyle.None,
            ScrollBars = RichTextBoxScrollBars.Vertical
        };
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 54, Padding = new Padding(AppTheme.DialogPadding, 10, AppTheme.DialogPadding, 10) };
        private readonly ModernButton btnGitHub = new ModernButton("Open on GitHub", primary: false);
        private readonly ModernButton btnLater = new ModernButton("Later", primary: false);
        private readonly ModernButton btnInstall;

        private Font titleFont;
        private Font bodyFont;
        private Font boldFont;
        private Font headingFont;
        private Font subHeadingFont;

        public UpdateDialogAction Choice { get; private set; } = UpdateDialogAction.Cancel;

        public UpdateChangelogDialog(ReleaseUpdateInfo release, bool alreadyDownloaded = false)
        {
            this.release = release;
            this.alreadyDownloaded = alreadyDownloaded;

            var versionText = !string.IsNullOrWhiteSpace(release?.VersionLabel)
                ? $"v{release.VersionLabel}"
                : "New version";

            Text = $"Update Available — Tabular Editor Next {versionText}";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(600, 400);
            Size = new Size(720, 520);
            ShowIcon = false;
            ShowInTaskbar = false;

            titleFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 10.5f);
            bodyFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 9.25f);
            boldFont = new Font(bodyFont, FontStyle.Bold);
            headingFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 10.5f);
            subHeadingFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.5f);

            lblTitle.Font = titleFont;
            lblTitle.Text = $"Tabular Editor {versionText} is available";
            lblSubtitle.Text = $"Installed version: v{UpdateService.CurrentVersion}   ·   Changelog:";

            btnInstall = new ModernButton(alreadyDownloaded ? "Restart to Update" : "Download & Install", primary: true) { IconKind = IconKind.Update };
            btnInstall.Click += (s, e) => { Choice = UpdateDialogAction.Install; DialogResult = DialogResult.OK; Close(); };
            btnLater.Click += (s, e) => { Choice = UpdateDialogAction.Cancel; DialogResult = DialogResult.Cancel; Close(); };
            btnGitHub.Click += (s, e) => OpenReleaseOnGitHub();

            notesBox.Font = bodyFont;
            notesBox.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(notesBox);
            notesBorder.Controls.Add(notesBox);
            notesHost.Controls.Add(notesBorder);

            bottomBar.Controls.AddRange(new Control[] { btnGitHub, btnLater, btnInstall });
            bottomBar.Resize += (s, e) => LayoutBottomBar();

            Controls.Add(notesHost);
            Controls.Add(lblSubtitle);
            Controls.Add(lblTitle);
            Controls.Add(bottomBar);

            AcceptButton = btnInstall;
            CancelButton = btnLater;
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Choice = UpdateDialogAction.Cancel;
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };

            Disposed += (s, e) =>
            {
                titleFont?.Dispose();
                bodyFont?.Dispose();
                boldFont?.Dispose();
                headingFont?.Dispose();
                subHeadingFont?.Dispose();
            };

            Shown += (s, e) => LayoutBottomBar();
            ApplyTheme();
            RenderChangelog(release?.ReleaseNotes);
        }

        private void OpenReleaseOnGitHub()
        {
            var url = !string.IsNullOrWhiteSpace(release?.HtmlUrl)
                ? release.HtmlUrl
                : UpdateService.DOWNLOAD_UPDATE_URL;
            try
            {
                Process.Start(url);
            }
            catch (Exception ex)
            {
                AppMessageBox.Show(this, "Could not open GitHub page:\n\n" + ex.Message,
                    "Open on GitHub", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RenderChangelog(string markdown)
        {
            notesBox.Clear();
            var dark = AppTheme.IsDark;
            var normalColor = dark ? AppTheme.Text : SystemColors.WindowText;
            var mutedColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            var headingColor = AppTheme.AccentColor;

            if (string.IsNullOrWhiteSpace(markdown))
            {
                AppendStyled("No changelog details were provided for this release. Click \"Open on GitHub\" to view the release page.", bodyFont, mutedColor);
                return;
            }

            var lines = markdown.Replace("\r\n", "\n").Split('\n');
            var inDownloadsSection = false;
            foreach (var rawLine in lines)
            {
                var line = rawLine.TrimEnd();
                if (Regex.IsMatch(line, @"^##\s+Downloads\b", RegexOptions.IgnoreCase))
                {
                    inDownloadsSection = true;
                    continue;
                }
                if (inDownloadsSection)
                {
                    if (line.StartsWith("## ") || line.StartsWith("---"))
                    {
                        inDownloadsSection = false;
                        if (line.StartsWith("---")) continue;
                    }
                    else
                    {
                        continue;
                    }
                }

                if (line.StartsWith("---")) continue;

                if (line.StartsWith("# "))
                {
                    AppendStyled(line.Substring(2).Trim() + "\n", headingFont, headingColor);
                }
                else if (line.StartsWith("## "))
                {
                    if (notesBox.TextLength > 0) AppendStyled("\n", bodyFont, normalColor);
                    AppendStyled(line.Substring(3).Trim() + "\n", headingFont, headingColor);
                }
                else if (line.StartsWith("### "))
                {
                    if (notesBox.TextLength > 0) AppendStyled("\n", bodyFont, normalColor);
                    AppendStyled(line.Substring(4).Trim() + "\n", subHeadingFont, normalColor);
                }
                else if (Regex.IsMatch(line, @"^\s*[-*]\s+"))
                {
                    var trimmed = line.TrimStart();
                    var indent = line.Length - trimmed.Length;
                    var prefix = indent >= 2 ? "    ◦ " : "• ";
                    AppendMarkdownInline(prefix + trimmed.Substring(2), normalColor);
                    AppendStyled("\n", bodyFont, normalColor);
                }
                else if (string.IsNullOrWhiteSpace(line))
                {
                    if (notesBox.TextLength > 0 && !notesBox.Text.EndsWith("\n\n"))
                        AppendStyled("\n", bodyFont, normalColor);
                }
                else
                {
                    AppendMarkdownInline(line, normalColor);
                    AppendStyled("\n", bodyFont, normalColor);
                }
            }

            notesBox.SelectionStart = 0;
            notesBox.SelectionLength = 0;
            notesBox.ScrollToCaret();
        }

        private void AppendMarkdownInline(string text, Color color)
        {
            // Simplify markdown links [label](url) -> label and inline backticks `code` -> code
            text = Regex.Replace(text, @"\[([^\]]+)\]\([^\)]+\)", "$1");
            text = text.Replace("`", "");

            var parts = Regex.Split(text, @"(\*\*[^\*]+\*\*)");
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part)) continue;
                if (part.StartsWith("**") && part.EndsWith("**") && part.Length > 4)
                    AppendStyled(part.Substring(2, part.Length - 4), boldFont, color);
                else
                    AppendStyled(part, bodyFont, color);
            }
        }

        private void AppendStyled(string text, Font font, Color color)
        {
            notesBox.SelectionStart = notesBox.TextLength;
            notesBox.SelectionLength = 0;
            notesBox.SelectionFont = font;
            notesBox.SelectionColor = color;
            notesBox.AppendText(text);
        }

        private void ApplyTheme()
        {
            AppTheme.Apply(this);
            BackColor = AppTheme.ElevatedBackColor;
            lblTitle.BackColor = BackColor;
            lblTitle.ForeColor = AppTheme.TextPrimaryColor;
            lblSubtitle.BackColor = BackColor;
            lblSubtitle.ForeColor = AppTheme.TextMutedColor;
            notesHost.BackColor = BackColor;
            notesBorder.BackColor = AppTheme.DividerColor;
            notesBox.BackColor = AppTheme.SurfaceBackColor;
            notesBox.ForeColor = AppTheme.TextPrimaryColor;
            AppTheme.ApplyDialogFooter(bottomBar);
            btnGitHub.ApplyTheme();
            btnLater.ApplyTheme();
            btnInstall.ApplyTheme();
        }

        private void LayoutBottomBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = (bottomBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            var ghW = btnGitHub.PreferredWidth();
            btnGitHub.SetBounds(bottomBar.Padding.Left, y, ghW, h);

            var rightX = bottomBar.Width - bottomBar.Padding.Right;
            var installW = btnInstall.PreferredWidth();
            btnInstall.SetBounds(rightX - installW, y, installW, h);
            rightX = btnInstall.Left - gap;

            var laterW = btnLater.PreferredWidth();
            btnLater.SetBounds(rightX - laterW, y, laterW, h);
        }
    }
}
