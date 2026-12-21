using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Undo;

namespace TabularEditor.UI.Dialogs
{
    internal sealed class PendingChangesDialog : Form
    {
        private readonly TabularModelHandler handler;
        private readonly IReadOnlyList<UIController.PendingDraftInfo> drafts;
        private readonly DataGridView grid;
        private readonly Label lblHeader;
        private readonly Label lblLegend;
        private readonly ModernButton btnRollback;
        private readonly ModernButton btnClose;
        private readonly Panel footerPanel;
        private Font gridHeaderFont;

        public PendingChangesDialog(TabularModelHandler handler, IReadOnlyList<UIController.PendingDraftInfo> unappliedDrafts = null)
        {
            this.handler = handler;
            this.drafts = unappliedDrafts ?? Array.Empty<UIController.PendingDraftInfo>();

            Text = "Pending Changes (Not Yet Saved)";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(860, 480);
            MinimumSize = new Size(640, 360);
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

            grid = PendingChangeRowFormatter.CreatePendingGrid();
            grid.SizeChanged += (s, e) => PendingChangeRowFormatter.AutoSizeColumns(grid, DeviceDpi / 96.0);

            btnRollback = new ModernButton("Undo All Accepted Changes", primary: false);
            btnClose = new ModernButton("Close", primary: true);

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
            footerPanel.Controls.Add(btnRollback);
            footerPanel.Controls.Add(btnClose);
            footerPanel.Resize += (s, e) => LayoutFooter();

            var gridBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
            gridBorder.Controls.Add(grid);

            Controls.Add(gridBorder);
            Controls.Add(lblLegend);
            Controls.Add(lblHeader);
            Controls.Add(footerPanel);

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
            gridBorder.BackColor = AppTheme.DividerColor;
            footerPanel.BackColor = BackColor;
            btnRollback.ApplyTheme();
            btnClose.ApplyTheme();
            ModernUi.StyleGrid(grid, ref gridHeaderFont, minRowHeight: 26, minHeaderHeight: 28);

            Populate();
            LayoutFooter();
            Shown += (s, e) => PendingChangeRowFormatter.AutoSizeColumns(grid, DeviceDpi / 96.0);
            Disposed += (s, e) => gridHeaderFont?.Dispose();
        }

        private void Populate()
        {
            var accepted = handler?.UndoManager?.GetPendingChanges() ?? new List<PendingChangeEntry>();
            var rows = PendingChangeRowFormatter.BuildRows(accepted, drafts);
            PendingChangeRowFormatter.PopulateGrid(grid, rows);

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
            PendingChangeRowFormatter.AutoSizeColumns(grid, DeviceDpi / 96.0);
            LayoutFooter();
        }

        private void LayoutFooter()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = Math.Max(4, (footerPanel.Height - h) / 2 + 2);
            var rollbackW = btnRollback.PreferredWidth();
            var closeW = btnClose.PreferredWidth();

            btnRollback.SetBounds(0, y, rollbackW, h);
            btnClose.SetBounds(footerPanel.Width - closeW, y, closeW, h);
        }
    }
}
