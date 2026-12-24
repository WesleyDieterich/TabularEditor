using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Undo;

namespace TabularEditor.UI.Dialogs
{
    internal sealed class PendingChangesDialog : Form
    {
        private readonly TabularModelHandler handler;
        private readonly IReadOnlyList<UIController.PendingDraftInfo> drafts;
        private readonly PendingChangesInspector inspector = new PendingChangesInspector(allowSelection: true);
        private readonly Label lblHeader;
        private readonly Label lblLegend;
        private readonly ModernButton btnUndoSelected;
        private readonly ModernButton btnRollback;
        private readonly ModernButton btnClose;
        private readonly Panel footerPanel;

        public PendingChangesDialog(TabularModelHandler handler, IReadOnlyList<UIController.PendingDraftInfo> unappliedDrafts = null)
        {
            this.handler = handler;
            this.drafts = unappliedDrafts ?? Array.Empty<UIController.PendingDraftInfo>();

            Text = "Pending Changes (Not Yet Saved)";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(980, 620);
            MinimumSize = new Size(760, 480);
            MaximizeBox = true;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            Padding = new Padding(14);

            lblHeader = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(0, 0, 0, 4),
                Font = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.75f)
            };

            lblLegend = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(0, 0, 0, 10),
                Text = "Status:  Accepted = applied to model in memory (ready to save)   ·   Draft = edited in Expression Editor only (not yet applied)"
            };

            btnUndoSelected = new ModernButton("Undo Selected (0)", primary: false) { Enabled = false, IconKind = IconKind.Undo };
            btnRollback = new ModernButton("Undo All Accepted Changes", primary: false) { IconKind = IconKind.Undo };
            btnClose = new ModernButton("Close", primary: true);

            inspector.SelectionCountChanged += (s, e) => UpdateUndoSelectedButton();

            btnUndoSelected.Click += (s, e) =>
            {
                if (this.handler == null) return;
                var selected = inspector.GetSelectedEntries();
                if (selected.Count == 0) return;

                var confirm = AppMessageBox.Show(
                    this,
                    $"Undo the {selected.Count} selected pending change{(selected.Count == 1 ? "" : "s")}?\n\nAll other pending changes will remain intact.",
                    "Undo Selected Changes",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (confirm != DialogResult.Yes) return;

                try
                {
                    this.handler.UndoManager.UndoSelectedPendingChanges(selected);
                    Populate();
                }
                catch (Exception ex)
                {
                    AppMessageBox.Show(this, "Could not undo selected changes:\n\n" + ex.Message, "Undo Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };

            btnRollback.Click += (s, e) =>
            {
                if (this.handler == null || !this.handler.HasUnsavedChanges) return;
                var confirm = AppMessageBox.Show(
                    this,
                    "Undo all accepted in-memory changes back to the last saved state?",
                    "Undo Pending Changes",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (confirm != DialogResult.Yes) return;

                while (this.handler.HasUnsavedChanges && this.handler.UndoManager.CanUndo)
                    this.handler.UndoManager.Undo();
                Populate();
            };

            btnClose.Click += (s, e) => Close();

            footerPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 44,
                Padding = new Padding(0, 8, 0, 0)
            };
            footerPanel.Controls.Add(btnUndoSelected);
            footerPanel.Controls.Add(btnRollback);
            footerPanel.Controls.Add(btnClose);
            footerPanel.Resize += (s, e) => LayoutFooter();

            Controls.Add(inspector);
            Controls.Add(lblLegend);
            Controls.Add(lblHeader);
            Controls.Add(footerPanel);

            AcceptButton = btnClose;
            CancelButton = btnClose;
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
            };

            AppTheme.Apply(this);
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            lblHeader.BackColor = BackColor;
            lblHeader.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            lblLegend.BackColor = BackColor;
            lblLegend.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            inspector.ApplyTheme();
            footerPanel.BackColor = BackColor;
            btnUndoSelected.ApplyTheme();
            btnRollback.ApplyTheme();
            btnClose.ApplyTheme();

            Populate();
            LayoutFooter();
            Shown += (s, e) => inspector.RefreshLayout();
        }

        private void Populate()
        {
            var accepted = handler?.UndoManager?.GetPendingChanges() ?? new List<PendingChangeEntry>();
            var rows = PendingChangeRowFormatter.BuildRows(accepted, drafts);
            inspector.SetRows(rows);

            if (accepted.Count == 0 && drafts.Count == 0)
            {
                lblHeader.Text = "No pending changes or drafts — the model matches the last saved state.";
            }
            else
            {
                var parts = new List<string>();
                if (accepted.Count > 0) parts.Add($"{accepted.Count:N0} accepted change{(accepted.Count == 1 ? "" : "s")} ready to save");
                if (drafts.Count > 0) parts.Add($"{drafts.Count:N0} unapplied draft{(drafts.Count == 1 ? "" : "s")} in Expression Editor");
                lblHeader.Text = string.Join(" · ", parts) + ":";
            }

            btnRollback.Enabled = handler?.HasUnsavedChanges == true;
            UpdateUndoSelectedButton();
            LayoutFooter();
        }

        private void UpdateUndoSelectedButton()
        {
            var count = inspector.GetSelectedEntries().Count;
            btnUndoSelected.Text = $"Undo Selected ({count})";
            btnUndoSelected.Enabled = count > 0;
            LayoutFooter();
        }

        private void LayoutFooter()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = Math.Max(4, (footerPanel.Height - h) / 2 + 2);
            var gap = Math.Max(6, (int)Math.Round(8 * scale));
            var undoSelW = btnUndoSelected.PreferredWidth();
            var rollbackW = btnRollback.PreferredWidth();
            var closeW = btnClose.PreferredWidth();

            btnUndoSelected.SetBounds(0, y, undoSelW, h);
            btnRollback.SetBounds(btnUndoSelected.Right + gap, y, rollbackW, h);
            btnClose.SetBounds(footerPanel.Width - closeW, y, closeW, h);
        }
    }
}
