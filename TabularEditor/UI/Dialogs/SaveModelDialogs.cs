using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TabularEditor.TOMWrapper.Undo;

namespace TabularEditor.UI.Dialogs
{
    internal enum SaveConfirmChoice
    {
        Cancel,
        Save,
        ApplyDraftsAndSave
    }

    internal enum SaveConflictChoice
    {
        Cancel,
        Overwrite,
        SaveLocalCopy,
        ReloadFromService
    }

    internal sealed class SaveModelConfirmDialog : Form
    {
        private readonly Label lblHeader = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 44, Padding = new Padding(16, 12, 16, 4) };
        private readonly Label lblDraftWarning = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 44, Padding = new Padding(16, 6, 16, 6), Visible = false };
        private readonly ListBox lstChanges = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            IntegralHeight = false,
            HorizontalScrollbar = true
        };
        private readonly Panel listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 6, 16, 10) };
        private readonly Panel listBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(16, 10, 16, 10) };
        private readonly ModernButton btnCancel = new ModernButton("Cancel", primary: false);
        private readonly ModernButton btnSave = new ModernButton("Save", primary: true);
        private readonly ModernButton btnApplyAndSave = new ModernButton("Apply Drafts & Save", primary: true) { Visible = false };

        public SaveConfirmChoice Choice { get; private set; } = SaveConfirmChoice.Cancel;

        public SaveModelConfirmDialog(string destination, IReadOnlyList<PendingChangeEntry> pendingChanges, int unappliedDraftCount)
        {
            var changes = pendingChanges ?? Array.Empty<PendingChangeEntry>();

            Text = "Save Model";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(520, 300);
            Size = new Size(620, changes.Count > 0 ? 400 : 250);
            ShowIcon = false;
            ShowInTaskbar = false;

            var summary = changes.Count == 0
                ? $"Save changes to {destination}?"
                : $"You are about to save {changes.Count} pending change{(changes.Count == 1 ? "" : "s")} to {destination}:";
            lblHeader.Text = summary;

            if (unappliedDraftCount > 0)
            {
                lblDraftWarning.Visible = true;
                lblDraftWarning.Text = unappliedDraftCount == 1
                    ? "1 expression tab has unapplied edits. You can apply drafts before saving, or save only accepted model changes."
                    : $"{unappliedDraftCount} expression tabs have unapplied edits. You can apply drafts before saving, or save only accepted model changes.";
                btnApplyAndSave.Visible = true;
                btnSave.Text = "Save Without Drafts";
            }

            if (changes.Count > 0)
            {
                foreach (var item in changes.Take(100))
                {
                    var line = string.IsNullOrWhiteSpace(item.Summary)
                        ? $"[{item.Operation}]"
                        : $"[{item.Operation}] {item.Summary}";
                    lstChanges.Items.Add(line);
                }
                if (changes.Count > 100)
                    lstChanges.Items.Add($"… and {changes.Count - 100} more change(s)");
            }
            else
            {
                lstChanges.Items.Add("(No accepted in-memory model changes)");
            }

            lstChanges.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(lstChanges);

            btnCancel.Click += (s, e) => { Choice = SaveConfirmChoice.Cancel; DialogResult = DialogResult.Cancel; Close(); };
            btnSave.Click += (s, e) => { Choice = SaveConfirmChoice.Save; DialogResult = DialogResult.OK; Close(); };
            btnApplyAndSave.Click += (s, e) => { Choice = SaveConfirmChoice.ApplyDraftsAndSave; DialogResult = DialogResult.OK; Close(); };

            bottomBar.Controls.AddRange(new Control[] { btnCancel, btnSave, btnApplyAndSave });
            bottomBar.Resize += (s, e) => LayoutBottomBar();

            listBorder.Controls.Add(lstChanges);
            listHost.Controls.Add(listBorder);

            Controls.Add(listHost);
            Controls.Add(lblDraftWarning);
            Controls.Add(lblHeader);
            Controls.Add(bottomBar);

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Choice = SaveConfirmChoice.Cancel;
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };

            Shown += (s, e) => LayoutBottomBar();
            ApplyTheme();
        }

        private void ApplyTheme()
        {
            AppTheme.Apply(this);
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            lblHeader.BackColor = BackColor;
            lblHeader.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            lblDraftWarning.BackColor = dark ? Color.FromArgb(62, 48, 22) : Color.FromArgb(255, 244, 206);
            lblDraftWarning.ForeColor = dark ? Color.FromArgb(245, 200, 95) : Color.FromArgb(128, 72, 0);
            listHost.BackColor = BackColor;
            listBorder.BackColor = AppTheme.DividerColor;
            lstChanges.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            lstChanges.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
            if (lstChanges.IsHandleCreated)
                AppTheme.ApplyScrollBarTheme(lstChanges);
            bottomBar.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            btnCancel.ApplyTheme();
            btnSave.ApplyTheme();
            btnApplyAndSave.ApplyTheme();
        }

        private void LayoutBottomBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = (bottomBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));
            var rightX = bottomBar.Width - bottomBar.Padding.Right;

            if (btnApplyAndSave.Visible)
            {
                var w = btnApplyAndSave.PreferredWidth();
                btnApplyAndSave.SetBounds(rightX - w, y, w, h);
                rightX = btnApplyAndSave.Left - gap;
            }

            var saveW = btnSave.PreferredWidth();
            btnSave.SetBounds(rightX - saveW, y, saveW, h);
            rightX = btnSave.Left - gap;

            var cancelW = btnCancel.PreferredWidth();
            btnCancel.SetBounds(rightX - cancelW, y, cancelW, h);
        }
    }

    internal sealed class SaveConflictDialog : Form
    {
        private readonly Label lblMessage = new Label { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 10) };
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(14, 10, 14, 10) };
        private readonly ModernButton btnOverwrite = new ModernButton("Overwrite Service", primary: true);
        private readonly ModernButton btnSaveLocal = new ModernButton("Save Local Copy (.bim)…", primary: false);
        private readonly ModernButton btnReload = new ModernButton("Reload from Service", primary: false);
        private readonly ModernButton btnCancel = new ModernButton("Cancel", primary: false);

        public SaveConflictChoice Choice { get; private set; } = SaveConflictChoice.Cancel;

        public SaveConflictDialog(long serviceVersion, DateTime serviceLastUpdate, long loadedVersion)
        {
            Text = "Change Conflict";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            Size = new Size(600, 240);

            lblMessage.Text =
                "The semantic model on the service changed after you opened it in Tabular Editor.\n\n" +
                $"• Service version: {serviceVersion} (updated {serviceLastUpdate.ToLocalTime():G})\n" +
                $"• Version opened in Tabular Editor: {loadedVersion}\n\n" +
                "Choose how to proceed: overwrite the model on the service, save a local .bim backup first, or reload the latest version from the service.";

            btnOverwrite.Click += (s, e) => { Choice = SaveConflictChoice.Overwrite; DialogResult = DialogResult.OK; Close(); };
            btnSaveLocal.Click += (s, e) => { Choice = SaveConflictChoice.SaveLocalCopy; DialogResult = DialogResult.OK; Close(); };
            btnReload.Click += (s, e) => { Choice = SaveConflictChoice.ReloadFromService; DialogResult = DialogResult.OK; Close(); };
            btnCancel.Click += (s, e) => { Choice = SaveConflictChoice.Cancel; DialogResult = DialogResult.Cancel; Close(); };

            bottomBar.Controls.AddRange(new Control[] { btnReload, btnSaveLocal, btnCancel, btnOverwrite });
            bottomBar.Resize += (s, e) => LayoutBottomBar();

            Controls.Add(lblMessage);
            Controls.Add(bottomBar);

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Choice = SaveConflictChoice.Cancel;
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };

            Shown += (s, e) => LayoutBottomBar();
            ApplyTheme();
        }

        private void ApplyTheme()
        {
            AppTheme.Apply(this);
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            lblMessage.BackColor = BackColor;
            lblMessage.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            bottomBar.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            btnOverwrite.ApplyTheme();
            btnSaveLocal.ApplyTheme();
            btnReload.ApplyTheme();
            btnCancel.ApplyTheme();
        }

        private void LayoutBottomBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = (bottomBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            var x = bottomBar.Padding.Left;
            var reloadW = btnReload.PreferredWidth();
            btnReload.SetBounds(x, y, reloadW, h);
            x = btnReload.Right + gap;

            var localW = btnSaveLocal.PreferredWidth();
            btnSaveLocal.SetBounds(x, y, localW, h);

            var rightX = bottomBar.Width - bottomBar.Padding.Right;
            var overwriteW = btnOverwrite.PreferredWidth();
            btnOverwrite.SetBounds(rightX - overwriteW, y, overwriteW, h);
            rightX = btnOverwrite.Left - gap;

            var cancelW = btnCancel.PreferredWidth();
            btnCancel.SetBounds(rightX - cancelW, y, cancelW, h);
        }
    }
}
