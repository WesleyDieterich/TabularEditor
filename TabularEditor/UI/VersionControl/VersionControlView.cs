using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.Extensions;

namespace TabularEditor.UI.VersionControl
{
    internal sealed class VersionControlView : UserControl
    {
        private readonly VersionHistoryService historyService;
        private readonly Func<TabularModelHandler> getHandler;

        private readonly ModernCommandBar headerBar = new ModernCommandBar();
        private readonly Label headerTitleLabel = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label summaryLabel = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight };
        private readonly Label statusBanner = new Label { Dock = DockStyle.Bottom, AutoSize = true, Visible = false, Padding = new Padding(12, 5, 12, 5) };

        private readonly Label emptyStateLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = "No model loaded",
            TextAlign = ContentAlignment.MiddleCenter,
            Visible = true
        };

        private readonly Panel contentHost = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(10, 6, 10, 6) };
        private readonly DataGridView versionsGrid = CreateReadOnlyGrid();
        private Font versionsHeaderFont;

        public VersionControlView(VersionHistoryService historyService, Func<TabularModelHandler> getHandler)
        {
            this.historyService = historyService;
            this.getHandler = getHandler;
            Dock = DockStyle.Fill;

            headerTitleLabel.Text = "Local Version History";
            headerTitleLabel.Font = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.5f);

            headerBar.Controls.AddRange(new Control[] { headerTitleLabel, summaryLabel });
            headerBar.Resize += (s, e) => LayoutHeaderBar();

            versionsGrid.Columns.Add("Timestamp", "Date / Time");
            versionsGrid.Columns.Add("Changes", "Changes");
            versionsGrid.Columns.Add("Target", "Target");
            versionsGrid.Columns.Add("Summary", "Summary");
            foreach (DataGridViewColumn col in versionsGrid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
            versionsGrid.SizeChanged += (s, e) => AutoSizeGridColumns(versionsGrid);

            contentHost.Controls.Add(versionsGrid);

            Controls.Add(contentHost);
            Controls.Add(emptyStateLabel);
            Controls.Add(headerBar);
            Controls.Add(statusBanner);

            if (this.historyService != null)
                this.historyService.HistoryChanged += OnHistoryChanged;

            Disposed += (s, e) =>
            {
                if (this.historyService != null)
                    this.historyService.HistoryChanged -= OnHistoryChanged;
                versionsHeaderFont?.Dispose();
            };

            ApplyTheme();
            RefreshView();
        }

        private static DataGridView CreateReadOnlyGrid() => new QueryResultGrid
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

        private void OnHistoryChanged(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired)
            {
                BeginInvoke(new System.Action(RefreshView));
                return;
            }
            RefreshView();
        }

        public void RefreshView()
        {
            if (IsDisposed || Disposing) return;

            var warning = historyService?.LastWarning;
            if (!string.IsNullOrWhiteSpace(warning))
            {
                statusBanner.Text = warning;
                statusBanner.Visible = true;
            }
            else
            {
                statusBanner.Text = string.Empty;
                statusBanner.Visible = false;
            }

            if (historyService == null || !historyService.HasModel)
            {
                contentHost.Visible = false;
                emptyStateLabel.Text = "No model loaded";
                emptyStateLabel.Visible = true;
                summaryLabel.Text = "No model loaded";
                LayoutHeaderBar();
                return;
            }

            if (string.IsNullOrWhiteSpace(historyService.CurrentModelKey))
            {
                contentHost.Visible = false;
                emptyStateLabel.Text = "Save this new model first (Ctrl+S) to start recording local version history.";
                emptyStateLabel.Visible = true;
                summaryLabel.Text = historyService.CurrentModelName ?? "(Unsaved model)";
                LayoutHeaderBar();
                return;
            }

            var entries = historyService.Entries ?? new List<VersionEntry>();
            summaryLabel.Text = $"{historyService.CurrentModelName} · {entries.Count:N0} version{(entries.Count == 1 ? "" : "s")}";
            LayoutHeaderBar();

            if (entries.Count == 0)
            {
                versionsGrid.Rows.Clear();
                contentHost.Visible = false;
                emptyStateLabel.Text = "No version history recorded yet for this model.\r\nChanges are captured automatically each time you Save (Ctrl+S).";
                emptyStateLabel.Visible = true;
                return;
            }

            emptyStateLabel.Visible = false;
            contentHost.Visible = true;

            versionsGrid.SuspendLayout();
            try
            {
                versionsGrid.Rows.Clear();
                foreach (var entry in entries)
                {
                    var localTime = entry.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                    var count = entry.Changes?.Count ?? 0;
                    var idx = versionsGrid.Rows.Add(
                        localTime,
                        $"{count:N0} object{(count == 1 ? "" : "s")}",
                        entry.SaveTarget ?? string.Empty,
                        entry.Summary ?? string.Empty);
                    versionsGrid.Rows[idx].Tag = entry;
                }
            }
            finally
            {
                versionsGrid.ResumeLayout();
            }

            AutoSizeGridColumns(versionsGrid);
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            contentHost.BackColor = BackColor;
            emptyStateLabel.BackColor = BackColor;
            emptyStateLabel.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;

            headerBar.ApplyTheme();
            headerTitleLabel.BackColor = headerBar.BackColor;
            headerTitleLabel.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            summaryLabel.BackColor = headerBar.BackColor;
            summaryLabel.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;

            statusBanner.BackColor = dark ? Color.FromArgb(62, 48, 22) : Color.FromArgb(255, 244, 206);
            statusBanner.ForeColor = dark ? Color.FromArgb(245, 200, 95) : Color.FromArgb(128, 72, 0);

            ModernUi.StyleGrid(versionsGrid, ref versionsHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
            AutoSizeGridColumns(versionsGrid);
            LayoutHeaderBar();
        }

        private void LayoutHeaderBar()
        {
            var x = headerBar.Padding.Left;
            headerTitleLabel.Location = new Point(x, (headerBar.Height - headerTitleLabel.Height) / 2);
            var sumSize = summaryLabel.PreferredSize;
            summaryLabel.Location = new Point(
                Math.Max(headerTitleLabel.Right + 12, headerBar.Width - headerBar.Padding.Right - sumSize.Width),
                (headerBar.Height - sumSize.Height) / 2);
        }

        private void AutoSizeGridColumns(DataGridView grid)
        {
            if (grid == null || grid.IsDisposed || grid.Columns.Count == 0) return;

            var scale = DeviceDpi / 96.0;
            var padding = Math.Max(18, (int)Math.Round(22 * scale));
            var minW = Math.Max(60, (int)Math.Round(66 * scale));
            var cellFont = grid.DefaultCellStyle.Font ?? grid.Font;
            var headerFont = grid.ColumnHeadersDefaultCellStyle.Font ?? grid.Font;
            var widths = new int[grid.Columns.Count];

            for (var c = 0; c < grid.Columns.Count; c++)
            {
                var best = TextRenderer.MeasureText(grid.Columns[c].HeaderText ?? "", headerFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                for (var r = 0; r < Math.Min(grid.Rows.Count, 300); r++)
                {
                    var val = grid.Rows[r].Cells[c].Value?.ToString();
                    if (string.IsNullOrEmpty(val)) continue;
                    var w = TextRenderer.MeasureText(val, cellFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                    if (w > best) best = w;
                }
                var cap = c == grid.Columns.Count - 1 ? 680 : 280;
                widths[c] = Math.Max(minW, Math.Min(cap, best));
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
