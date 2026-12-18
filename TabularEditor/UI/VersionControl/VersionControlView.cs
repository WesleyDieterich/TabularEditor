using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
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
        private readonly Label lblPeriod = new Label { Text = "Period:", AutoSize = true };
        private readonly ModernDropdown cmbPeriod = new ModernDropdown();
        private readonly Label lblFrom = new Label { Text = "From:", AutoSize = true, Visible = false };
        private readonly DateTimePicker dtpFrom = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 104, Visible = false };
        private readonly Label lblTo = new Label { Text = "To:", AutoSize = true, Visible = false };
        private readonly DateTimePicker dtpTo = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 104, Visible = false };
        private readonly ModernSearchBox txtSearch = new ModernSearchBox("Filter by object, table, or summary...");
        private readonly ModernButton btnClearHistory = new ModernButton("Clear History…", primary: false) { Enabled = false };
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
        private readonly SplitContainer mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 5,
            Panel1MinSize = 110,
            Panel2MinSize = 130
        };
        private readonly SplitContainer detailSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 5,
            Panel1MinSize = 200,
            Panel2MinSize = 220
        };

        private readonly DataGridView versionsGrid = CreateReadOnlyGrid();
        private readonly Label lblChangesTitle = new Label { Text = "Changed Objects", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 4, 0, 5) };
        private readonly DataGridView changesGrid = CreateReadOnlyGrid();
        private readonly Label lblDiffTitle = new Label { Text = "Before / After Diff", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 4, 0, 5) };
        private readonly TextBox diffViewer = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BorderStyle = BorderStyle.None
        };

        private Font sectionFont;
        private Font diffFont;
        private Font versionsHeaderFont;
        private Font changesHeaderFont;
        private List<VersionEntry> filteredEntries = new List<VersionEntry>();
        private bool splitInitialized;

        public VersionControlView(VersionHistoryService historyService, Func<TabularModelHandler> getHandler)
        {
            this.historyService = historyService;
            this.getHandler = getHandler;
            Dock = DockStyle.Fill;

            sectionFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.25f);
            diffFont = FormMain.CreateWorkspaceFont("Cascadia Mono", "Consolas", 9.25f);
            lblChangesTitle.Font = sectionFont;
            lblDiffTitle.Font = sectionFont;
            diffViewer.Font = diffFont;
            diffViewer.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(diffViewer);

            cmbPeriod.SetItems(new[] { "All", "Today", "Last 7 days", "Last 30 days", "Custom range" }, 0);
            cmbPeriod.SelectedIndexChanged += (s, e) =>
            {
                var isCustom = cmbPeriod.SelectedIndex == 4;
                lblFrom.Visible = isCustom;
                dtpFrom.Visible = isCustom;
                lblTo.Visible = isCustom;
                dtpTo.Visible = isCustom;
                LayoutHeaderBar();
                PopulateFilteredVersions();
            };
            dtpFrom.Value = DateTime.Today.AddDays(-7);
            dtpTo.Value = DateTime.Today;
            dtpFrom.ValueChanged += (s, e) => PopulateFilteredVersions();
            dtpTo.ValueChanged += (s, e) => PopulateFilteredVersions();

            txtSearch.TextChanged += (s, e) => PopulateFilteredVersions();
            txtSearch.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape && !string.IsNullOrEmpty(txtSearch.Text))
                {
                    txtSearch.Text = string.Empty;
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };

            btnClearHistory.Click += (s, e) => ClearHistoryWithConfirm();

            headerBar.Controls.AddRange(new Control[]
            {
                lblPeriod, cmbPeriod, lblFrom, dtpFrom, lblTo, dtpTo, txtSearch, btnClearHistory, summaryLabel
            });
            headerBar.Resize += (s, e) => LayoutHeaderBar();

            versionsGrid.Columns.Add("Timestamp", "Date / Time");
            versionsGrid.Columns.Add("Changes", "Changes");
            versionsGrid.Columns.Add("Target", "Target");
            versionsGrid.Columns.Add("Summary", "Summary");
            foreach (DataGridViewColumn col in versionsGrid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
            versionsGrid.SelectionChanged += (s, e) => PopulateSelectedVersionDetails();
            versionsGrid.SizeChanged += (s, e) => AutoSizeGridColumns(versionsGrid);

            changesGrid.Columns.Add("Change", "Change");
            changesGrid.Columns.Add("Object", "Object");
            changesGrid.Columns.Add("Type", "Type");
            changesGrid.Columns.Add("Table", "Table");
            changesGrid.Columns.Add("Properties", "Changed Properties");
            foreach (DataGridViewColumn col in changesGrid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
            changesGrid.CellFormatting += FormatChangeKindCell;
            changesGrid.SelectionChanged += (s, e) => ShowSelectedObjectDiff();
            changesGrid.SizeChanged += (s, e) => AutoSizeGridColumns(changesGrid);

            detailSplit.Panel1.Controls.Add(changesGrid);
            detailSplit.Panel1.Controls.Add(lblChangesTitle);
            detailSplit.Panel2.Controls.Add(diffViewer);
            detailSplit.Panel2.Controls.Add(lblDiffTitle);

            mainSplit.Panel1.Controls.Add(versionsGrid);
            mainSplit.Panel2.Controls.Add(detailSplit);
            contentHost.Controls.Add(mainSplit);
            contentHost.SizeChanged += (s, e) => EnsureDefaultSplitterDistances();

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
                sectionFont?.Dispose();
                diffFont?.Dispose();
                versionsHeaderFont?.Dispose();
                changesHeaderFont?.Dispose();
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

        private void EnsureDefaultSplitterDistances()
        {
            if (splitInitialized || !contentHost.Visible || mainSplit.Height < 260 || detailSplit.Width < 460)
                return;
            splitInitialized = true;
            try
            {
                mainSplit.SplitterDistance = Math.Max(mainSplit.Panel1MinSize, mainSplit.Height * 45 / 100);
                detailSplit.SplitterDistance = Math.Max(detailSplit.Panel1MinSize, detailSplit.Width * 52 / 100);
            }
            catch { }
        }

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
            statusBanner.Text = warning ?? string.Empty;
            statusBanner.Visible = !string.IsNullOrWhiteSpace(warning);

            if (historyService == null || !historyService.HasModel)
            {
                contentHost.Visible = false;
                emptyStateLabel.Text = "No model loaded";
                emptyStateLabel.Visible = true;
                btnClearHistory.Enabled = false;
                summaryLabel.Text = "No model loaded";
                LayoutHeaderBar();
                return;
            }

            if (string.IsNullOrWhiteSpace(historyService.CurrentModelKey))
            {
                contentHost.Visible = false;
                emptyStateLabel.Text = "Save this new model first (Ctrl+S) to start recording local version history.";
                emptyStateLabel.Visible = true;
                btnClearHistory.Enabled = false;
                summaryLabel.Text = historyService.CurrentModelName ?? "(Unsaved model)";
                LayoutHeaderBar();
                return;
            }

            var totalEntries = historyService.Entries?.Count ?? 0;
            btnClearHistory.Enabled = totalEntries > 0;

            if (totalEntries == 0)
            {
                versionsGrid.Rows.Clear();
                changesGrid.Rows.Clear();
                diffViewer.Text = string.Empty;
                contentHost.Visible = false;
                emptyStateLabel.Text = "No version history recorded yet for this model.\r\nChanges are captured automatically each time you Save (Ctrl+S).";
                emptyStateLabel.Visible = true;
                summaryLabel.Text = $"{historyService.CurrentModelName} · 0 versions";
                LayoutHeaderBar();
                return;
            }

            emptyStateLabel.Visible = false;
            contentHost.Visible = true;
            EnsureDefaultSplitterDistances();
            PopulateFilteredVersions();
        }

        private void PopulateFilteredVersions()
        {
            if (historyService == null || !historyService.HasModel || string.IsNullOrWhiteSpace(historyService.CurrentModelKey))
                return;

            var all = historyService.Entries ?? new List<VersionEntry>();
            var preset = (VersionPeriodPreset)Math.Max(0, Math.Min(4, cmbPeriod.SelectedIndex));
            filteredEntries = VersionHistoryFilter.Filter(
                all,
                preset,
                dtpFrom.Value.Date,
                dtpTo.Value.Date,
                txtSearch.Text);

            summaryLabel.Text = filteredEntries.Count == all.Count
                ? $"{historyService.CurrentModelName} · {all.Count:N0} version{(all.Count == 1 ? "" : "s")}"
                : $"{historyService.CurrentModelName} · {filteredEntries.Count:N0} of {all.Count:N0} versions";
            LayoutHeaderBar();

            versionsGrid.SuspendLayout();
            try
            {
                versionsGrid.Rows.Clear();
                foreach (var entry in filteredEntries)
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

            if (versionsGrid.Rows.Count > 0)
                versionsGrid.Rows[0].Selected = true;

            PopulateSelectedVersionDetails();
        }

        private void PopulateSelectedVersionDetails()
        {
            changesGrid.Rows.Clear();
            diffViewer.Text = string.Empty;

            var entry = versionsGrid.CurrentRow?.Tag as VersionEntry
                ?? (versionsGrid.SelectedRows.Count > 0 ? versionsGrid.SelectedRows[0].Tag as VersionEntry : null);
            if (entry == null || entry.Changes == null) return;

            changesGrid.SuspendLayout();
            try
            {
                foreach (var c in entry.Changes)
                {
                    var objLabel = c.ChangeKind == VersionChangeKind.Renamed && !string.IsNullOrWhiteSpace(c.OldObjectName)
                        ? $"{c.OldObjectName} → {c.ObjectName}"
                        : c.ObjectName;
                    var props = c.PropertyDiffs != null && c.PropertyDiffs.Count > 0
                        ? string.Join(", ", c.PropertyDiffs.Select(p => p.Property))
                        : string.Empty;
                    var idx = changesGrid.Rows.Add(
                        c.ChangeKind.ToString(),
                        objLabel,
                        c.ObjectKind ?? string.Empty,
                        c.TableName ?? string.Empty,
                        props);
                    changesGrid.Rows[idx].Tag = c;
                }
            }
            finally
            {
                changesGrid.ResumeLayout();
            }

            AutoSizeGridColumns(changesGrid);

            if (changesGrid.Rows.Count > 0)
                changesGrid.Rows[0].Selected = true;

            ShowSelectedObjectDiff();
        }

        private void ShowSelectedObjectDiff()
        {
            var change = changesGrid.CurrentRow?.Tag as VersionObjectChange
                ?? (changesGrid.SelectedRows.Count > 0 ? changesGrid.SelectedRows[0].Tag as VersionObjectChange : null);
            if (change == null)
            {
                diffViewer.Text = string.Empty;
                return;
            }

            var sb = new StringBuilder();
            sb.Append($"[{change.ChangeKind}] {change.ObjectKind}: ");
            if (change.ChangeKind == VersionChangeKind.Renamed && !string.IsNullOrWhiteSpace(change.OldObjectName))
                sb.Append($"{change.OldObjectName} → {change.ObjectName}");
            else
                sb.Append(change.ObjectName);
            if (!string.IsNullOrWhiteSpace(change.TableName) && !string.Equals(change.TableName, change.ObjectName, StringComparison.OrdinalIgnoreCase))
                sb.Append($" (Table: {change.TableName})");
            sb.AppendLine();
            sb.AppendLine(new string('─', 56));

            if (change.PropertyDiffs == null || change.PropertyDiffs.Count == 0)
            {
                sb.AppendLine("(No property differences recorded)");
            }
            else
            {
                foreach (var pd in change.PropertyDiffs)
                {
                    sb.AppendLine($"Property: {pd.Property}");
                    if (change.ChangeKind != VersionChangeKind.Added)
                    {
                        sb.AppendLine("  BEFORE:");
                        AppendIndented(sb, string.IsNullOrEmpty(pd.OldValue) ? "(empty)" : pd.OldValue);
                    }
                    if (change.ChangeKind != VersionChangeKind.Deleted)
                    {
                        sb.AppendLine("  AFTER:");
                        AppendIndented(sb, string.IsNullOrEmpty(pd.NewValue) ? "(empty)" : pd.NewValue);
                    }
                    sb.AppendLine();
                }
            }

            diffViewer.Text = sb.ToString().TrimEnd();
            diffViewer.SelectionStart = 0;
            diffViewer.SelectionLength = 0;
        }

        private static void AppendIndented(StringBuilder sb, string text)
        {
            var lines = (text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            foreach (var line in lines)
                sb.Append("    ").AppendLine(line);
        }

        private void FormatChangeKindCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex != 0 || e.RowIndex < 0 || !(e.Value is string kind)) return;
            var dark = AppTheme.IsDark;
            switch (kind)
            {
                case "Added":
                    e.CellStyle.ForeColor = dark ? Color.FromArgb(106, 209, 134) : Color.FromArgb(16, 124, 65);
                    break;
                case "Modified":
                    e.CellStyle.ForeColor = AppTheme.AccentColor;
                    break;
                case "Renamed":
                    e.CellStyle.ForeColor = dark ? Color.FromArgb(182, 149, 248) : Color.FromArgb(116, 77, 169);
                    break;
                case "Deleted":
                    e.CellStyle.ForeColor = dark ? Color.FromArgb(236, 108, 108) : Color.FromArgb(196, 43, 28);
                    break;
            }
        }

        private void ClearHistoryWithConfirm()
        {
            if (historyService == null || string.IsNullOrWhiteSpace(historyService.CurrentModelKey)) return;
            var res = AppMessageBox.Show(
                FindForm(),
                $"Clear all local version history for \"{historyService.CurrentModelName}\"?\n\nThis removes the local history file for this model only and cannot be undone.",
                "Clear Version History",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (res != DialogResult.Yes) return;

            historyService.ClearCurrentModelHistory();
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            contentHost.BackColor = BackColor;
            mainSplit.BackColor = AppTheme.DividerColor;
            mainSplit.Panel1.BackColor = BackColor;
            mainSplit.Panel2.BackColor = BackColor;
            detailSplit.BackColor = AppTheme.DividerColor;
            detailSplit.Panel1.BackColor = BackColor;
            detailSplit.Panel2.BackColor = BackColor;

            emptyStateLabel.BackColor = BackColor;
            emptyStateLabel.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblChangesTitle.BackColor = BackColor;
            lblChangesTitle.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            lblDiffTitle.BackColor = BackColor;
            lblDiffTitle.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;

            diffViewer.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            diffViewer.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
            if (diffViewer.IsHandleCreated)
                AppTheme.ApplyScrollBarTheme(diffViewer);

            headerBar.ApplyTheme();
            cmbPeriod.ApplyTheme();
            txtSearch.ApplyTheme();
            btnClearHistory.ApplyTheme();

            var barBg = headerBar.BackColor;
            var mutedFg = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblPeriod.BackColor = barBg;
            lblPeriod.ForeColor = mutedFg;
            lblFrom.BackColor = barBg;
            lblFrom.ForeColor = mutedFg;
            lblTo.BackColor = barBg;
            lblTo.ForeColor = mutedFg;
            summaryLabel.BackColor = barBg;
            summaryLabel.ForeColor = mutedFg;

            statusBanner.BackColor = dark ? Color.FromArgb(62, 48, 22) : Color.FromArgb(255, 244, 206);
            statusBanner.ForeColor = dark ? Color.FromArgb(245, 200, 95) : Color.FromArgb(128, 72, 0);

            ModernUi.StyleGrid(versionsGrid, ref versionsHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
            ModernUi.StyleGrid(changesGrid, ref changesHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
            AutoSizeGridColumns(versionsGrid);
            AutoSizeGridColumns(changesGrid);
            LayoutHeaderBar();
        }

        private void LayoutHeaderBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(26, (int)Math.Round(28 * scale));
            var y = (headerBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));
            var x = headerBar.Padding.Left;

            lblPeriod.Location = new Point(x, (headerBar.Height - lblPeriod.Height) / 2);
            x = lblPeriod.Right + 4;
            cmbPeriod.SetBounds(x, y, (int)Math.Round(112 * scale), h);
            x = cmbPeriod.Right + gap;

            if (dtpFrom.Visible)
            {
                lblFrom.Location = new Point(x, (headerBar.Height - lblFrom.Height) / 2);
                x = lblFrom.Right + 4;
                dtpFrom.SetBounds(x, (headerBar.Height - dtpFrom.Height) / 2, (int)Math.Round(104 * scale), dtpFrom.Height);
                x = dtpFrom.Right + gap;

                lblTo.Location = new Point(x, (headerBar.Height - lblTo.Height) / 2);
                x = lblTo.Right + 4;
                dtpTo.SetBounds(x, (headerBar.Height - dtpTo.Height) / 2, (int)Math.Round(104 * scale), dtpTo.Height);
                x = dtpTo.Right + gap;
            }

            txtSearch.SetBounds(x, y, (int)Math.Round(220 * scale), h);
            x = txtSearch.Right + gap;

            btnClearHistory.SetBounds(x, y, btnClearHistory.PreferredWidth(), h);
            x = btnClearHistory.Right + gap;

            var sumSize = summaryLabel.PreferredSize;
            summaryLabel.Location = new Point(
                Math.Max(x + 8, headerBar.Width - headerBar.Padding.Right - sumSize.Width),
                (headerBar.Height - sumSize.Height) / 2);
        }

        private void AutoSizeGridColumns(DataGridView grid)
        {
            if (grid == null || grid.IsDisposed || grid.Columns.Count == 0) return;

            var scale = DeviceDpi / 96.0;
            var padding = Math.Max(18, (int)Math.Round(22 * scale));
            var minW = Math.Max(56, (int)Math.Round(62 * scale));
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
