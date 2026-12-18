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
        private readonly ModernButton btnRevert = new ModernButton("Revert Period…", primary: true) { Enabled = false };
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
            SplitterWidth = 5
        };
        private readonly SplitContainer detailSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 5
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
        private readonly HashSet<string> checkedVersionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool suppressVersionCheckEvents;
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

            btnRevert.Click += (s, e) => StartRevertFlow();
            btnClearHistory.Click += (s, e) => ClearHistoryWithConfirm();

            headerBar.Controls.AddRange(new Control[]
            {
                lblPeriod, cmbPeriod, lblFrom, dtpFrom, lblTo, dtpTo, txtSearch, btnRevert, btnClearHistory, summaryLabel
            });
            headerBar.Resize += (s, e) => LayoutHeaderBar();

            versionsGrid.ReadOnly = false;
            var colSelect = new DataGridViewCheckBoxColumn
            {
                Name = "Select",
                HeaderText = "",
                Width = 32,
                Resizable = DataGridViewTriState.False,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            versionsGrid.Columns.Add(colSelect);
            versionsGrid.Columns.Add("Timestamp", "Date / Time");
            versionsGrid.Columns.Add("Changes", "Changes");
            versionsGrid.Columns.Add("Target", "Target");
            versionsGrid.Columns.Add("Summary", "Summary");
            for (var i = 1; i < versionsGrid.Columns.Count; i++)
            {
                versionsGrid.Columns[i].ReadOnly = true;
                versionsGrid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
            }
            versionsGrid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (versionsGrid.IsCurrentCellDirty && versionsGrid.CurrentCell?.ColumnIndex == 0)
                    versionsGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            versionsGrid.CellValueChanged += OnVersionCheckChanged;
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
                mainSplit.Panel1MinSize = 110;
                mainSplit.Panel2MinSize = 130;
                mainSplit.SplitterDistance = Math.Max(mainSplit.Panel1MinSize, mainSplit.Height * 45 / 100);
                detailSplit.Panel1MinSize = 200;
                detailSplit.Panel2MinSize = 220;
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
                checkedVersionIds.Clear();
                contentHost.Visible = false;
                emptyStateLabel.Text = "No model loaded";
                emptyStateLabel.Visible = true;
                btnRevert.Enabled = false;
                btnClearHistory.Enabled = false;
                summaryLabel.Text = "No model loaded";
                LayoutHeaderBar();
                return;
            }

            if (string.IsNullOrWhiteSpace(historyService.CurrentModelKey))
            {
                checkedVersionIds.Clear();
                contentHost.Visible = false;
                emptyStateLabel.Text = "Save this new model first (Ctrl+S) to start recording local version history.";
                emptyStateLabel.Visible = true;
                btnRevert.Enabled = false;
                btnClearHistory.Enabled = false;
                summaryLabel.Text = historyService.CurrentModelName ?? "(Unsaved model)";
                LayoutHeaderBar();
                return;
            }

            var totalEntries = historyService.Entries?.Count ?? 0;
            btnClearHistory.Enabled = totalEntries > 0;

            if (totalEntries == 0)
            {
                checkedVersionIds.Clear();
                versionsGrid.Rows.Clear();
                changesGrid.Rows.Clear();
                diffViewer.Text = string.Empty;
                contentHost.Visible = false;
                emptyStateLabel.Text = "No version history recorded yet for this model.\r\nChanges are captured automatically each time you Save (Ctrl+S).";
                emptyStateLabel.Visible = true;
                btnRevert.Enabled = false;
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

            // Drop checked IDs that are no longer in the model's history
            var validIds = new HashSet<string>(all.Where(e => !string.IsNullOrEmpty(e?.Id)).Select(e => e.Id), StringComparer.OrdinalIgnoreCase);
            checkedVersionIds.RemoveWhere(id => !validIds.Contains(id));

            versionsGrid.SuspendLayout();
            suppressVersionCheckEvents = true;
            try
            {
                versionsGrid.Rows.Clear();
                foreach (var entry in filteredEntries)
                {
                    var localTime = entry.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                    var count = entry.Changes?.Count ?? 0;
                    var isChecked = !string.IsNullOrEmpty(entry.Id) && checkedVersionIds.Contains(entry.Id);
                    var idx = versionsGrid.Rows.Add(
                        isChecked,
                        localTime,
                        $"{count:N0} object{(count == 1 ? "" : "s")}",
                        entry.SaveTarget ?? string.Empty,
                        entry.Summary ?? string.Empty);
                    versionsGrid.Rows[idx].Tag = entry;
                }
            }
            finally
            {
                suppressVersionCheckEvents = false;
                versionsGrid.ResumeLayout();
            }

            UpdateRevertButtonState();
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

        private void OnVersionCheckChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (suppressVersionCheckEvents || e.RowIndex < 0 || e.ColumnIndex != 0) return;
            var row = versionsGrid.Rows[e.RowIndex];
            var entry = row.Tag as VersionEntry;
            if (entry == null || string.IsNullOrEmpty(entry.Id)) return;

            var isChecked = row.Cells[0].Value is bool b && b;
            if (isChecked) checkedVersionIds.Add(entry.Id);
            else checkedVersionIds.Remove(entry.Id);

            UpdateRevertButtonState();
        }

        private List<VersionEntry> GetTargetVersionsForRevert()
        {
            var checkedInFiltered = filteredEntries
                .Where(e => !string.IsNullOrEmpty(e?.Id) && checkedVersionIds.Contains(e.Id))
                .ToList();
            return checkedInFiltered.Count > 0 ? checkedInFiltered : filteredEntries.ToList();
        }

        private void UpdateRevertButtonState()
        {
            var checkedCount = filteredEntries.Count(e => !string.IsNullOrEmpty(e?.Id) && checkedVersionIds.Contains(e.Id));
            if (checkedCount > 0)
            {
                btnRevert.Text = $"Revert Selected ({checkedCount})…";
                btnRevert.Enabled = true;
            }
            else if (filteredEntries.Count > 0)
            {
                btnRevert.Text = $"Revert Period ({filteredEntries.Count})…";
                btnRevert.Enabled = true;
            }
            else
            {
                btnRevert.Text = "Revert Period…";
                btnRevert.Enabled = false;
            }
            LayoutHeaderBar();
        }

        private void StartRevertFlow()
        {
            var handler = getHandler?.Invoke();
            if (handler?.Model == null)
            {
                AppMessageBox.Show(FindForm(), "No model is currently loaded.", "Version Control", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var targetVersions = GetTargetVersionsForRevert();
            if (targetVersions.Count == 0) return;

            var plan = VersionRevertPlanner.PlanRevert(handler, targetVersions);
            if (plan.Count == 0)
            {
                AppMessageBox.Show(FindForm(), "No object changes were found in the selected version(s).", "Revert Changes", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new VersionRevertConfirmDialog(targetVersions.Count, plan))
            {
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK)
                    return;

                var chosen = dlg.SelectedActions;
                if (chosen.Count == 0)
                    return;

                try
                {
                    VersionRevertExecutor.Apply(handler, chosen);
                    FormMain.Singleton?.UpdateSaveActionVisual(force: true);
                    AppMessageBox.Show(
                        FindForm(),
                        $"Reverted {chosen.Count} object change{(chosen.Count == 1 ? "" : "s")} in memory.\n\nReview the changes in Model Explorer and press Ctrl+S to save, or Ctrl+Z to undo.",
                        "Revert Applied (Pending Save)",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    AppMessageBox.Show(
                        FindForm(),
                        $"Revert failed and all changes were rolled back.\n\n{ex.Message}",
                        "Revert Failed",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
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
            btnRevert.ApplyTheme();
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

            btnRevert.SetBounds(x, y, btnRevert.PreferredWidth(), h);
            x = btnRevert.Right + gap;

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
                if (grid.Columns[c] is DataGridViewCheckBoxColumn)
                {
                    widths[c] = Math.Max(30, (int)Math.Round(32 * scale));
                    continue;
                }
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

    internal sealed class VersionRevertConfirmDialog : Form
    {
        private readonly List<PlannedRevertAction> actions;
        private readonly DataGridView grid = new QueryResultGrid
        {
            Dock = DockStyle.Fill,
            ReadOnly = false,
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

        private readonly Label lblIntro = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(14, 12, 14, 10) };
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(14, 10, 14, 10) };
        private readonly ModernButton btnSelectSafe = new ModernButton("Select Safe", primary: false);
        private readonly ModernButton btnSelectAll = new ModernButton("Select All", primary: false);
        private readonly ModernButton btnClear = new ModernButton("Clear", primary: false);
        private readonly ModernButton btnCancel = new ModernButton("Cancel", primary: false);
        private readonly ModernButton btnApply = new ModernButton("Revert Checked (0)", primary: true);
        private Font headerFont;

        public List<PlannedRevertAction> SelectedActions { get; } = new List<PlannedRevertAction>();

        public VersionRevertConfirmDialog(int versionCount, List<PlannedRevertAction> plannedActions)
        {
            actions = plannedActions ?? new List<PlannedRevertAction>();

            Text = "Confirm Surgical Revert";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(760, 440);
            Size = new Size(920, 540);
            ShowIcon = false;
            ShowInTaskbar = false;

            var applicable = actions.Count(a => a.CanApply);
            var conflicts = actions.Count(a => a.CanApply && a.HasConflict);
            var skipped = actions.Count(a => !a.CanApply);
            lblIntro.Text =
                $"Reverting {versionCount} version{(versionCount == 1 ? "" : "s")}: {applicable} applicable object action{(applicable == 1 ? "" : "s")}" +
                (conflicts > 0 ? $", {conflicts} conflict{(conflicts == 1 ? "" : "s")} (unchecked by default)" : "") +
                (skipped > 0 ? $", {skipped} skipped" : "") +
                ".\nChanges will be applied in memory only and left pending save (Ctrl+S).";

            var colCheck = new DataGridViewCheckBoxColumn
            {
                Name = "Apply",
                HeaderText = "",
                Width = 32,
                Resizable = DataGridViewTriState.False,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            grid.Columns.Add(colCheck);
            grid.Columns.Add("Action", "Action");
            grid.Columns.Add("Object", "Object");
            grid.Columns.Add("Type", "Type");
            grid.Columns.Add("Table", "Table");
            grid.Columns.Add("Reason", "Status / Reason");
            for (var i = 1; i < grid.Columns.Count; i++)
            {
                grid.Columns[i].ReadOnly = true;
                grid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
            }

            foreach (var action in actions)
            {
                var objLabel = action.ActionKind == RevertActionKind.Rename && !string.IsNullOrEmpty(action.RenameFromName) && !string.IsNullOrEmpty(action.RenameToName)
                    ? $"{action.RenameFromName} → {action.RenameToName}"
                    : action.ObjectName;
                var defaultChecked = action.CanApply && !action.HasConflict;
                var rowIdx = grid.Rows.Add(
                    defaultChecked,
                    action.ActionKind.ToString(),
                    objLabel ?? string.Empty,
                    action.ObjectKind ?? string.Empty,
                    action.TableName ?? string.Empty,
                    action.Reason ?? string.Empty);
                grid.Rows[rowIdx].Tag = action;
                if (!action.CanApply)
                    grid.Rows[rowIdx].Cells[0].ReadOnly = true;
            }

            grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (grid.IsCurrentCellDirty && grid.CurrentCell?.ColumnIndex == 0)
                    grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged += (s, e) =>
            {
                if (e.ColumnIndex == 0 && e.RowIndex >= 0)
                    UpdateApplyButton();
            };
            grid.CellFormatting += FormatActionCell;
            grid.SizeChanged += (s, e) => AutoSizeColumns();

            btnSelectSafe.Click += (s, e) => SetSelection(a => a.CanApply && !a.HasConflict);
            btnSelectAll.Click += (s, e) => SetSelection(a => a.CanApply);
            btnClear.Click += (s, e) => SetSelection(_ => false);
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            btnApply.Click += (s, e) =>
            {
                SelectedActions.Clear();
                foreach (DataGridViewRow row in grid.Rows)
                {
                    if (row.Tag is PlannedRevertAction a && a.CanApply && row.Cells[0].Value is bool b && b)
                        SelectedActions.Add(a);
                }
                DialogResult = DialogResult.OK;
                Close();
            };

            bottomBar.Controls.AddRange(new Control[] { btnSelectSafe, btnSelectAll, btnClear, btnCancel, btnApply });
            bottomBar.Resize += (s, e) => LayoutBottomBar();

            var gridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 0, 14, 6) };
            gridHost.Controls.Add(grid);

            Controls.Add(gridHost);
            Controls.Add(lblIntro);
            Controls.Add(bottomBar);

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };

            Disposed += (s, e) => headerFont?.Dispose();
            Shown += (s, e) => { LayoutBottomBar(); AutoSizeColumns(); };

            ApplyTheme();
            UpdateApplyButton();
        }

        private void SetSelection(Func<PlannedRevertAction, bool> predicate)
        {
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Tag is PlannedRevertAction a)
                    row.Cells[0].Value = a.CanApply && predicate(a);
            }
            UpdateApplyButton();
        }

        private void UpdateApplyButton()
        {
            var count = 0;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Tag is PlannedRevertAction a && a.CanApply && row.Cells[0].Value is bool b && b)
                    count++;
            }
            btnApply.Text = $"Revert Checked ({count})";
            btnApply.Enabled = count > 0;
            LayoutBottomBar();
        }

        private void FormatActionCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var action = grid.Rows[e.RowIndex].Tag as PlannedRevertAction;
            if (action == null) return;
            var dark = AppTheme.IsDark;

            if (e.ColumnIndex == 1)
            {
                switch (action.ActionKind)
                {
                    case RevertActionKind.Delete:
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(236, 108, 108) : Color.FromArgb(196, 43, 28);
                        break;
                    case RevertActionKind.Rename:
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(182, 149, 248) : Color.FromArgb(116, 77, 169);
                        break;
                    case RevertActionKind.Restore:
                        e.CellStyle.ForeColor = AppTheme.AccentColor;
                        break;
                    case RevertActionKind.Recreate:
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(106, 209, 134) : Color.FromArgb(16, 124, 65);
                        break;
                    case RevertActionKind.Skipped:
                        e.CellStyle.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
                        break;
                }
            }
            else if (e.ColumnIndex == 5 && action.HasConflict)
            {
                e.CellStyle.ForeColor = dark ? Color.FromArgb(245, 195, 85) : Color.FromArgb(170, 95, 0);
            }
            else if (!action.CanApply)
            {
                e.CellStyle.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            }
        }

        private void ApplyTheme()
        {
            AppTheme.Apply(this);
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            lblIntro.BackColor = BackColor;
            lblIntro.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            bottomBar.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            btnSelectSafe.ApplyTheme();
            btnSelectAll.ApplyTheme();
            btnClear.ApplyTheme();
            btnCancel.ApplyTheme();
            btnApply.ApplyTheme();
            ModernUi.StyleGrid(grid, ref headerFont, minRowHeight: 26, minHeaderHeight: 28);
        }

        private void LayoutBottomBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = (bottomBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            var x = bottomBar.Padding.Left;
            btnSelectSafe.SetBounds(x, y, btnSelectSafe.PreferredWidth(), h);
            x = btnSelectSafe.Right + gap;
            btnSelectAll.SetBounds(x, y, btnSelectAll.PreferredWidth(), h);
            x = btnSelectAll.Right + gap;
            btnClear.SetBounds(x, y, btnClear.PreferredWidth(), h);

            var rightX = bottomBar.Width - bottomBar.Padding.Right;
            var applyW = btnApply.PreferredWidth();
            btnApply.SetBounds(rightX - applyW, y, applyW, h);
            rightX = btnApply.Left - gap;
            var cancelW = btnCancel.PreferredWidth();
            btnCancel.SetBounds(rightX - cancelW, y, cancelW, h);
        }

        private void AutoSizeColumns()
        {
            if (grid.IsDisposed || grid.Columns.Count == 0) return;
            var scale = DeviceDpi / 96.0;
            var padding = Math.Max(18, (int)Math.Round(22 * scale));
            var minW = Math.Max(56, (int)Math.Round(62 * scale));
            var cellFont = grid.DefaultCellStyle.Font ?? grid.Font;
            var hdrFont = grid.ColumnHeadersDefaultCellStyle.Font ?? grid.Font;
            var widths = new int[grid.Columns.Count];

            for (var c = 0; c < grid.Columns.Count; c++)
            {
                if (grid.Columns[c] is DataGridViewCheckBoxColumn)
                {
                    widths[c] = Math.Max(30, (int)Math.Round(32 * scale));
                    continue;
                }
                var best = TextRenderer.MeasureText(grid.Columns[c].HeaderText ?? "", hdrFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                for (var r = 0; r < Math.Min(grid.Rows.Count, 300); r++)
                {
                    var val = grid.Rows[r].Cells[c].Value?.ToString();
                    if (string.IsNullOrEmpty(val)) continue;
                    var w = TextRenderer.MeasureText(val, cellFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                    if (w > best) best = w;
                }
                var cap = c == grid.Columns.Count - 1 ? 540 : 240;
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
