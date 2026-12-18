using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Undo;
using TabularEditor.UI.Extensions;

namespace TabularEditor.UI.Dialogs
{
    internal sealed class PendingChangesDialog : Form
    {
        private readonly TabularModelHandler handler;
        private readonly DataGridView grid;
        private readonly Label lblHeader;
        private readonly ModernButton btnRollback;
        private readonly ModernButton btnClose;
        private readonly Panel footerPanel;
        private Font gridHeaderFont;

        public PendingChangesDialog(TabularModelHandler handler)
        {
            this.handler = handler;

            Text = "Pending Changes (Not Yet Saved)";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(820, 460);
            MinimumSize = new Size(600, 340);
            MaximizeBox = true;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            Padding = new Padding(14);

            lblHeader = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(0, 0, 0, 10),
                Font = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.75f)
            };

            grid = new QueryResultGrid
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                AllowUserToResizeRows = false,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                BorderStyle = BorderStyle.None
            };

            grid.Columns.Add("Seq", "#");
            grid.Columns.Add("Operation", "Action");
            grid.Columns.Add("Details", "Change Details");
            foreach (DataGridViewColumn col in grid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.SizeChanged += (s, e) => AutoSizeColumns();

            btnRollback = new ModernButton("Discard All Changes", primary: false);
            btnClose = new ModernButton("Close", primary: false);

            btnRollback.Click += (s, e) =>
            {
                if (this.handler == null || !this.handler.HasUnsavedChanges) return;
                var confirm = AppMessageBox.Show(
                    this,
                    "Discard all pending changes and revert the model to the last saved state?",
                    "Discard pending changes",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (confirm != DialogResult.Yes) return;

                this.handler.UndoManager.Rollback(toCheckPoint: true);
                Populate();
            };

            btnClose.Click += (s, e) => Close();

            footerPanel = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(0, 8, 0, 0) };
            footerPanel.Controls.AddRange(new Control[] { btnRollback, btnClose });
            footerPanel.Resize += (s, e) => LayoutFooter();

            Controls.Add(grid);
            Controls.Add(lblHeader);
            Controls.Add(footerPanel);

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
            };

            AppTheme.Apply(this);
            footerPanel.BackColor = BackColor;
            btnRollback.ApplyTheme();
            btnClose.ApplyTheme();
            ModernUi.StyleGrid(grid, ref gridHeaderFont, minRowHeight: 26, minHeaderHeight: 28);

            Populate();
            LayoutFooter();
            Shown += (s, e) => AutoSizeColumns();
            Disposed += (s, e) => gridHeaderFont?.Dispose();
        }

        private void Populate()
        {
            grid.Rows.Clear();
            var changes = handler?.UndoManager?.GetPendingChanges() ?? new List<PendingChangeEntry>();

            if (changes.Count == 0)
            {
                lblHeader.Text = "No pending changes — the model matches the last saved state.";
            }
            else
            {
                lblHeader.Text = $"{changes.Count:N0} pending change{(changes.Count == 1 ? "" : "s")} accepted in Model Explorer (not yet saved to the semantic model):";
                foreach (var c in changes)
                    grid.Rows.Add(c.Index.ToString("N0"), c.Operation, c.Summary);
            }

            var hasPending = handler?.HasUnsavedChanges == true;
            btnRollback.Enabled = hasPending;
            AutoSizeColumns();
            LayoutFooter();
        }

        private void LayoutFooter()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = Math.Max(4, (footerPanel.Height - h) / 2 + 2);

            btnRollback.SetBounds(0, y, btnRollback.PreferredWidth(), h);

            var closeW = btnClose.PreferredWidth();
            btnClose.SetBounds(footerPanel.Width - closeW, y, closeW, h);
        }

        private void AutoSizeColumns()
        {
            if (grid == null || grid.IsDisposed || grid.Columns.Count == 0) return;

            var scale = DeviceDpi / 96.0;
            var padding = Math.Max(18, (int)Math.Round(22 * scale));
            var cellFont = grid.DefaultCellStyle.Font ?? grid.Font;
            var headerFont = grid.ColumnHeadersDefaultCellStyle.Font ?? grid.Font;
            var widths = new int[grid.Columns.Count];

            for (var c = 0; c < grid.Columns.Count; c++)
            {
                var best = TextRenderer.MeasureText(grid.Columns[c].HeaderText ?? "", headerFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                for (var r = 0; r < Math.Min(grid.Rows.Count, 500); r++)
                {
                    var val = grid.Rows[r].Cells[c].Value?.ToString();
                    if (string.IsNullOrEmpty(val)) continue;
                    var w = TextRenderer.MeasureText(val, cellFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                    if (w > best) best = w;
                }
                var minW = c == 0 ? (int)Math.Round(42 * scale) : (int)Math.Round(90 * scale);
                var maxW = c == 0 ? (int)Math.Round(70 * scale) : (c == 1 ? (int)Math.Round(240 * scale) : (int)Math.Round(680 * scale));
                widths[c] = Math.Max(minW, Math.Min(maxW, best));
            }

            var available = grid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4;
            var total = widths.Sum();
            if (available > total)
                widths[widths.Length - 1] += available - total;

            for (var c = 0; c < grid.Columns.Count; c++)
                grid.Columns[c].Width = widths[c];
        }
    }
}
