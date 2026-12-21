using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.TOMWrapper.Undo;
using TabularEditor.UI.Extensions;
using TabularEditor.UI.VersionControl;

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

    internal sealed class PendingChangeDisplayRow
    {
        public string Status { get; set; }      // "Accepted" or "Draft"
        public bool IsDraft { get; set; }
        public string Action { get; set; }
        public string ObjectName { get; set; }
        public string Details { get; set; }
    }

    internal static class PendingChangeRowFormatter
    {
        public static List<PendingChangeDisplayRow> BuildRows(
            IReadOnlyList<PendingChangeEntry> acceptedChanges,
            IReadOnlyList<UIController.PendingDraftInfo> drafts)
        {
            var rows = new List<PendingChangeDisplayRow>();

            if (acceptedChanges != null)
            {
                foreach (var entry in acceptedChanges)
                {
                    ParseEntry(entry, out var action, out var objName, out var details);
                    rows.Add(new PendingChangeDisplayRow
                    {
                        Status = "Accepted",
                        IsDraft = false,
                        Action = action,
                        ObjectName = objName,
                        Details = details
                    });
                }
            }

            if (drafts != null)
            {
                foreach (var draft in drafts)
                {
                    rows.Add(new PendingChangeDisplayRow
                    {
                        Status = "Draft",
                        IsDraft = true,
                        Action = "Unapplied Edit",
                        ObjectName = draft.ObjectName ?? string.Empty,
                        Details = string.IsNullOrWhiteSpace(draft.ObjectType)
                            ? draft.Details
                            : $"{draft.ObjectType} — {draft.Details}"
                    });
                }
            }

            return rows;
        }

        private static void ParseEntry(PendingChangeEntry entry, out string action, out string objName, out string details)
        {
            var rawOp = (entry?.Operation ?? "Change").Trim();
            var rawSummary = (entry?.Summary ?? string.Empty).Trim();

            action = HumanizeOperation(rawOp);
            objName = string.Empty;
            details = rawSummary;

            if (string.IsNullOrEmpty(rawSummary))
            {
                details = "Accepted in Model Explorer (ready to save)";
                return;
            }

            // Common TOMWrapper summary patterns:
            //   "Set 'Expression' on Measure 'Total'"
            //   "Add Measure 'Margin' to Table 'Sales'"
            //   "Delete Measure 'Old' from Table 'Sales'"
            //   "Total (Expression)" or "Table 'Sales': ..."
            var onIdx = rawSummary.IndexOf(" on ", StringComparison.OrdinalIgnoreCase);
            if (onIdx > 0 && rawSummary.StartsWith("Set ", StringComparison.OrdinalIgnoreCase))
            {
                var propPart = rawSummary.Substring(4, onIdx - 4).Trim('\'', '"', ' ');
                objName = rawSummary.Substring(onIdx + 4).Trim();
                action = string.Equals(propPart, "Expression", StringComparison.OrdinalIgnoreCase)
                    ? "Edited Expression"
                    : (string.Equals(propPart, "Name", StringComparison.OrdinalIgnoreCase) ? "Renamed" : "Edited Property");
                details = $"Updated {propPart} (accepted in model)";
                return;
            }

            var colonIdx = rawSummary.IndexOf(':');
            if (colonIdx > 0 && colonIdx < 60)
            {
                objName = rawSummary.Substring(0, colonIdx).Trim();
                details = rawSummary.Substring(colonIdx + 1).Trim();
                return;
            }

            var quoteStart = rawSummary.IndexOf('\'');
            if (quoteStart >= 0)
            {
                var quoteEnd = rawSummary.IndexOf('\'', quoteStart + 1);
                if (quoteEnd > quoteStart + 1)
                {
                    objName = rawSummary.Substring(quoteStart + 1, quoteEnd - quoteStart - 1);
                    details = rawSummary;
                    return;
                }
            }

            objName = rawOp;
            details = rawSummary;
        }

        private static string HumanizeOperation(string op)
        {
            if (string.IsNullOrWhiteSpace(op)) return "Modified";
            if (op.IndexOf("add", StringComparison.OrdinalIgnoreCase) >= 0 ||
                op.IndexOf("create", StringComparison.OrdinalIgnoreCase) >= 0) return "Added";
            if (op.IndexOf("delete", StringComparison.OrdinalIgnoreCase) >= 0 ||
                op.IndexOf("remove", StringComparison.OrdinalIgnoreCase) >= 0) return "Deleted";
            if (op.IndexOf("rename", StringComparison.OrdinalIgnoreCase) >= 0) return "Renamed";
            if (op.IndexOf("revert", StringComparison.OrdinalIgnoreCase) >= 0) return "Reverted";
            if (op.IndexOf("property", StringComparison.OrdinalIgnoreCase) >= 0 ||
                op.IndexOf("set ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                op.IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0) return "Modified";
            return op;
        }

        public static DataGridView CreatePendingGrid()
        {
            var grid = new QueryResultGrid
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BorderStyle = BorderStyle.None,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single
            };

            grid.Columns.Add("Status", "Status");
            grid.Columns.Add("Action", "Action");
            grid.Columns.Add("Object", "Object");
            grid.Columns.Add("Details", "Details");
            foreach (DataGridViewColumn col in grid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;

            grid.CellFormatting += FormatStatusAndActionCell;
            return grid;
        }

        public static void PopulateGrid(DataGridView grid, IReadOnlyList<PendingChangeDisplayRow> rows)
        {
            grid.Rows.Clear();
            if (rows == null) return;
            foreach (var r in rows)
            {
                var idx = grid.Rows.Add(r.Status, r.Action, r.ObjectName, r.Details);
                grid.Rows[idx].Tag = r;
            }
        }

        public static void FormatStatusAndActionCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var grid = sender as DataGridView;
            var row = grid?.Rows[e.RowIndex].Tag as PendingChangeDisplayRow;
            if (row == null) return;
            var dark = AppTheme.IsDark;

            if (e.ColumnIndex == 0)
            {
                e.CellStyle.ForeColor = row.IsDraft
                    ? (dark ? Color.FromArgb(245, 195, 85) : Color.FromArgb(170, 95, 0))
                    : (dark ? Color.FromArgb(106, 209, 134) : Color.FromArgb(16, 124, 65));
            }
            else if (e.ColumnIndex == 1)
            {
                switch (row.Action)
                {
                    case "Added":
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(106, 209, 134) : Color.FromArgb(16, 124, 65);
                        break;
                    case "Deleted":
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(236, 108, 108) : Color.FromArgb(196, 43, 28);
                        break;
                    case "Renamed":
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(182, 149, 248) : Color.FromArgb(116, 77, 169);
                        break;
                    case "Unapplied Edit":
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(245, 195, 85) : Color.FromArgb(170, 95, 0);
                        break;
                    default:
                        e.CellStyle.ForeColor = AppTheme.AccentColor;
                        break;
                }
            }
        }

        public static void AutoSizeColumns(DataGridView grid, double dpiScale)
        {
            if (grid == null || grid.IsDisposed || grid.Columns.Count == 0) return;
            var padding = Math.Max(18, (int)Math.Round(22 * dpiScale));
            var minW = Math.Max(64, (int)Math.Round(68 * dpiScale));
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
                var cap = c == grid.Columns.Count - 1 ? 560 : 240;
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

    internal sealed class SaveModelConfirmDialog : Form
    {
        private readonly Label lblHeader = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(16, 12, 16, 6) };
        private readonly Label lblLegend = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(16, 0, 16, 8) };
        private readonly Label lblDraftWarning = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 42, Padding = new Padding(16, 6, 16, 6), Visible = false };
        private readonly DataGridView grid = PendingChangeRowFormatter.CreatePendingGrid();
        private readonly Panel gridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 10) };
        private readonly Panel gridBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(16, 10, 16, 10) };
        private readonly ModernButton btnCancel = new ModernButton("Cancel", primary: false);
        private readonly ModernButton btnSave = new ModernButton("Save", primary: true);
        private readonly ModernButton btnApplyAndSave = new ModernButton("Apply Drafts & Save", primary: true) { Visible = false };
        private Font headerFont;
        private Font titleFont;

        public SaveConfirmChoice Choice { get; private set; } = SaveConfirmChoice.Cancel;

        public SaveModelConfirmDialog(
            string destination,
            IReadOnlyList<PendingChangeEntry> pendingChanges,
            IReadOnlyList<UIController.PendingDraftInfo> unappliedDrafts)
        {
            var acceptedCount = pendingChanges?.Count ?? 0;
            var draftCount = unappliedDrafts?.Count ?? 0;
            var rows = PendingChangeRowFormatter.BuildRows(pendingChanges, unappliedDrafts);

            Text = "Save Model";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(640, 340);
            Size = new Size(800, rows.Count > 0 ? 460 : 280);
            ShowIcon = false;
            ShowInTaskbar = false;

            titleFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.75f);
            lblHeader.Font = titleFont;

            var parts = new List<string>();
            if (acceptedCount > 0) parts.Add($"{acceptedCount:N0} accepted change{(acceptedCount == 1 ? "" : "s")} ready to save");
            if (draftCount > 0) parts.Add($"{draftCount:N0} unapplied draft{(draftCount == 1 ? "" : "s")} in Expression Editor");
            lblHeader.Text = parts.Count > 0
                ? $"Review changes before saving to {destination} ({string.Join(" · ", parts)}):"
                : $"Save changes to {destination}?";

            lblLegend.Text = "Status:  Accepted = applied to model in memory (will be saved)   ·   Draft = edited in Expression Editor only (not yet applied)";

            if (draftCount > 0)
            {
                lblDraftWarning.Visible = true;
                lblDraftWarning.Text = draftCount == 1
                    ? "1 Expression Editor tab has unapplied edits (marked as Draft below). Choose \"Apply Drafts & Save\" to include it, or \"Save Without Drafts\"."
                    : $"{draftCount} Expression Editor tabs have unapplied edits (marked as Draft below). Choose \"Apply Drafts & Save\" to include them, or \"Save Without Drafts\".";
                btnApplyAndSave.Visible = true;
                btnSave.Text = "Save Without Drafts";
            }

            PendingChangeRowFormatter.PopulateGrid(grid, rows);
            grid.SizeChanged += (s, e) => PendingChangeRowFormatter.AutoSizeColumns(grid, DeviceDpi / 96.0);

            btnCancel.Click += (s, e) => { Choice = SaveConfirmChoice.Cancel; DialogResult = DialogResult.Cancel; Close(); };
            btnSave.Click += (s, e) => { Choice = SaveConfirmChoice.Save; DialogResult = DialogResult.OK; Close(); };
            btnApplyAndSave.Click += (s, e) => { Choice = SaveConfirmChoice.ApplyDraftsAndSave; DialogResult = DialogResult.OK; Close(); };

            bottomBar.Controls.AddRange(new Control[] { btnCancel, btnSave, btnApplyAndSave });
            bottomBar.Resize += (s, e) => LayoutBottomBar();

            gridBorder.Controls.Add(grid);
            gridHost.Controls.Add(gridBorder);

            Controls.Add(gridHost);
            Controls.Add(lblDraftWarning);
            Controls.Add(lblLegend);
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

            Disposed += (s, e) =>
            {
                headerFont?.Dispose();
                titleFont?.Dispose();
            };

            Shown += (s, e) =>
            {
                LayoutBottomBar();
                PendingChangeRowFormatter.AutoSizeColumns(grid, DeviceDpi / 96.0);
            };

            ApplyTheme();
        }

        private void ApplyTheme()
        {
            AppTheme.Apply(this);
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            lblHeader.BackColor = BackColor;
            lblHeader.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            lblLegend.BackColor = BackColor;
            lblLegend.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblDraftWarning.BackColor = dark ? Color.FromArgb(62, 48, 22) : Color.FromArgb(255, 244, 206);
            lblDraftWarning.ForeColor = dark ? Color.FromArgb(245, 200, 95) : Color.FromArgb(128, 72, 0);
            gridHost.BackColor = BackColor;
            gridBorder.BackColor = AppTheme.DividerColor;
            bottomBar.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            btnCancel.ApplyTheme();
            btnSave.ApplyTheme();
            btnApplyAndSave.ApplyTheme();
            ModernUi.StyleGrid(grid, ref headerFont, minRowHeight: 26, minHeaderHeight: 28);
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
        private readonly Func<Task<List<VersionObjectChange>>> loadDifferencesAsync;
        private readonly Label lblMessage = new Label { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 10) };
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(14, 10, 14, 10) };
        private readonly ModernButton btnCompare = new ModernButton("Compare Differences…", primary: false);
        private readonly ModernButton btnOverwrite = new ModernButton("Overwrite Service", primary: true);
        private readonly ModernButton btnSaveLocal = new ModernButton("Save Local Copy (.bim)…", primary: false);
        private readonly ModernButton btnReload = new ModernButton("Reload from Service", primary: false);
        private readonly ModernButton btnCancel = new ModernButton("Cancel", primary: false);

        public SaveConflictChoice Choice { get; private set; } = SaveConflictChoice.Cancel;

        public SaveConflictDialog(
            long serviceVersion,
            DateTime serviceLastUpdate,
            long loadedVersion,
            Func<Task<List<VersionObjectChange>>> loadDifferencesAsync = null)
        {
            this.loadDifferencesAsync = loadDifferencesAsync;

            Text = "Change Conflict";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            Size = new Size(760, 250);

            lblMessage.Text =
                "The semantic model on the service changed after you opened it in Tabular Editor.\n\n" +
                $"• Service version: {serviceVersion} (updated {serviceLastUpdate.ToLocalTime():G})\n" +
                $"• Version opened in Tabular Editor: {loadedVersion}\n\n" +
                "You can compare the exact object differences between the service and your local model before deciding how to proceed.";

            btnCompare.Visible = loadDifferencesAsync != null;
            btnCompare.Click += async (s, e) => await OpenCompareDialogAsync();
            btnOverwrite.Click += (s, e) => { Choice = SaveConflictChoice.Overwrite; DialogResult = DialogResult.OK; Close(); };
            btnSaveLocal.Click += (s, e) => { Choice = SaveConflictChoice.SaveLocalCopy; DialogResult = DialogResult.OK; Close(); };
            btnReload.Click += (s, e) => { Choice = SaveConflictChoice.ReloadFromService; DialogResult = DialogResult.OK; Close(); };
            btnCancel.Click += (s, e) => { Choice = SaveConflictChoice.Cancel; DialogResult = DialogResult.Cancel; Close(); };

            bottomBar.Controls.AddRange(new Control[] { btnCompare, btnReload, btnSaveLocal, btnCancel, btnOverwrite });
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

        private async Task OpenCompareDialogAsync()
        {
            if (loadDifferencesAsync == null) return;
            var origText = btnCompare.Text;
            btnCompare.Enabled = false;
            btnCompare.Text = "Loading diff…";
            LayoutBottomBar();
            try
            {
                var diffs = await loadDifferencesAsync();
                using (var diffDlg = new ModelDiffDialog(
                    "Compare Service vs Local Model",
                    "Service (Current)",
                    "Local (Your Changes)",
                    diffs))
                {
                    diffDlg.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                AppMessageBox.Show(this, "Could not load service model differences:\n\n" + ex.Message, "Compare Differences", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnCompare.Text = origText;
                btnCompare.Enabled = true;
                LayoutBottomBar();
            }
        }

        private void ApplyTheme()
        {
            AppTheme.Apply(this);
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            lblMessage.BackColor = BackColor;
            lblMessage.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            bottomBar.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            btnCompare.ApplyTheme();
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
            if (btnCompare.Visible)
            {
                var cmpW = btnCompare.PreferredWidth();
                btnCompare.SetBounds(x, y, cmpW, h);
                x = btnCompare.Right + gap;
            }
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

    internal sealed class ModelDiffDialog : Form
    {
        private readonly string leftLabel;
        private readonly string rightLabel;
        private readonly List<VersionObjectChange> changes;

        private readonly Label lblSummary = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(14, 10, 14, 8) };
        private readonly SplitContainer mainSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5 };
        private readonly DataGridView changesGrid = new QueryResultGrid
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

        private readonly Label lblDiffTitle = new Label { Text = "Object Diff", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 4, 0, 5) };
        private readonly TableLayoutPanel diffColumns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
        private readonly Label lblLeftHeader = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 6, 0) };
        private readonly Label lblRightHeader = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 6, 0) };
        private readonly Panel leftHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(0, 0, 4, 0) };
        private readonly Panel rightHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(4, 0, 0, 0) };
        private readonly RichTextBox leftBox = CreateDiffBox();
        private readonly RichTextBox rightBox = CreateDiffBox();

        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(14, 8, 14, 8) };
        private readonly ModernButton btnClose = new ModernButton("Close", primary: true);

        private Font sectionFont;
        private Font diffFont;
        private Font diffBoldFont;
        private Font gridHeaderFont;
        private bool syncingScroll;
        private bool splitInitialized;

        private const int EM_GETFIRSTVISIBLELINE = 0x00CE;
        private const int EM_LINESCROLL = 0x00B6;

        [DllImport("user32.dll")]
        private static extern int SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public ModelDiffDialog(string title, string leftHeader, string rightHeader, List<VersionObjectChange> objectChanges)
        {
            leftLabel = leftHeader;
            rightLabel = rightHeader;
            changes = objectChanges ?? new List<VersionObjectChange>();

            Text = title;
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(820, 520);
            Size = new Size(1040, 660);
            ShowIcon = false;
            ShowInTaskbar = false;

            sectionFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.25f);
            diffFont = FormMain.CreateWorkspaceFont("Cascadia Mono", "Consolas", 9.25f);
            diffBoldFont = new Font(diffFont, FontStyle.Bold);

            lblSummary.Font = sectionFont;
            lblSummary.Text = changes.Count == 0
                ? $"No object differences found between {leftLabel} and {rightLabel}."
                : $"{changes.Count:N0} object difference{(changes.Count == 1 ? "" : "s")} found ({leftLabel} → {rightLabel}):";

            lblDiffTitle.Font = sectionFont;
            lblLeftHeader.Font = sectionFont;
            lblRightHeader.Font = sectionFont;
            lblLeftHeader.Text = leftLabel;
            lblRightHeader.Text = rightLabel;
            leftBox.Font = diffFont;
            rightBox.Font = diffFont;
            leftBox.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(leftBox);
            rightBox.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(rightBox);
            leftBox.VScroll += (s, e) => SyncScroll(leftBox, rightBox);
            rightBox.VScroll += (s, e) => SyncScroll(rightBox, leftBox);

            diffColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            diffColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            diffColumns.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
            diffColumns.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            lblLeftHeader.Margin = new Padding(0, 0, 4, 2);
            lblRightHeader.Margin = new Padding(4, 0, 0, 2);
            leftHost.Controls.Add(leftBox);
            rightHost.Controls.Add(rightBox);
            diffColumns.Controls.Add(lblLeftHeader, 0, 0);
            diffColumns.Controls.Add(lblRightHeader, 1, 0);
            diffColumns.Controls.Add(leftHost, 0, 1);
            diffColumns.Controls.Add(rightHost, 1, 1);

            changesGrid.Columns.Add("Change", "Change");
            changesGrid.Columns.Add("Object", "Object");
            changesGrid.Columns.Add("Type", "Type");
            changesGrid.Columns.Add("Table", "Table");
            changesGrid.Columns.Add("Properties", "Changed Properties");
            foreach (DataGridViewColumn col in changesGrid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
            changesGrid.CellFormatting += FormatChangeKindCell;
            changesGrid.SelectionChanged += (s, e) => ShowSelectedDiff();
            changesGrid.SizeChanged += (s, e) => PendingChangeRowFormatter.AutoSizeColumns(changesGrid, DeviceDpi / 96.0);

            foreach (var c in changes)
            {
                var objName = c.ChangeKind == VersionChangeKind.Renamed && !string.IsNullOrWhiteSpace(c.OldObjectName)
                    ? $"{c.OldObjectName} → {c.ObjectName}"
                    : c.ObjectName;
                var props = c.PropertyDiffs != null && c.PropertyDiffs.Count > 0
                    ? string.Join(", ", c.PropertyDiffs.Select(p => p.Property))
                    : string.Empty;
                var idx = changesGrid.Rows.Add(c.ChangeKind.ToString(), objName, c.ObjectKind ?? string.Empty, c.TableName ?? string.Empty, props);
                changesGrid.Rows[idx].Tag = c;
            }

            mainSplit.Panel1.Controls.Add(changesGrid);
            mainSplit.Panel2.Controls.Add(diffColumns);
            mainSplit.Panel2.Controls.Add(lblDiffTitle);

            var bodyHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 0, 14, 6) };
            bodyHost.Controls.Add(mainSplit);

            btnClose.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            bottomBar.Controls.Add(btnClose);
            bottomBar.Resize += (s, e) => LayoutBottomBar();

            Controls.Add(bodyHost);
            Controls.Add(lblSummary);
            Controls.Add(bottomBar);

            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

            Disposed += (s, e) =>
            {
                sectionFont?.Dispose();
                diffFont?.Dispose();
                diffBoldFont?.Dispose();
                gridHeaderFont?.Dispose();
            };

            Shown += (s, e) =>
            {
                if (!splitInitialized && mainSplit.Height >= 260)
                {
                    splitInitialized = true;
                    try
                    {
                        mainSplit.Panel1MinSize = 110;
                        mainSplit.Panel2MinSize = 150;
                        mainSplit.SplitterDistance = Math.Max(110, mainSplit.Height * 42 / 100);
                    }
                    catch { }
                }
                LayoutBottomBar();
                PendingChangeRowFormatter.AutoSizeColumns(changesGrid, DeviceDpi / 96.0);
                if (changesGrid.Rows.Count > 0) changesGrid.Rows[0].Selected = true;
                ShowSelectedDiff();
            };

            ApplyTheme();
        }

        private static RichTextBox CreateDiffBox() => new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            WordWrap = false,
            DetectUrls = false,
            ScrollBars = RichTextBoxScrollBars.Both,
            BorderStyle = BorderStyle.None
        };

        private void SyncScroll(RichTextBox source, RichTextBox target)
        {
            if (syncingScroll || !source.IsHandleCreated || !target.IsHandleCreated) return;
            syncingScroll = true;
            try
            {
                var delta = SendMessage(source.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero)
                          - SendMessage(target.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
                if (delta != 0)
                    SendMessage(target.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)delta);
            }
            finally
            {
                syncingScroll = false;
            }
        }

        private void FormatChangeKindCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex != 0 || e.RowIndex < 0 || !(e.Value is string kind)) return;
            var dark = AppTheme.IsDark;
            switch (kind)
            {
                case "Added": e.CellStyle.ForeColor = dark ? Color.FromArgb(106, 209, 134) : Color.FromArgb(16, 124, 65); break;
                case "Modified": e.CellStyle.ForeColor = AppTheme.AccentColor; break;
                case "Renamed": e.CellStyle.ForeColor = dark ? Color.FromArgb(182, 149, 248) : Color.FromArgb(116, 77, 169); break;
                case "Deleted": e.CellStyle.ForeColor = dark ? Color.FromArgb(236, 108, 108) : Color.FromArgb(196, 43, 28); break;
            }
        }

        private void ShowSelectedDiff()
        {
            var change = changesGrid.CurrentRow?.Tag as VersionObjectChange
                ?? (changesGrid.SelectedRows.Count > 0 ? changesGrid.SelectedRows[0].Tag as VersionObjectChange : null);
            if (change == null)
            {
                leftBox.Clear();
                rightBox.Clear();
                return;
            }

            var objTitle = change.ChangeKind == VersionChangeKind.Renamed && !string.IsNullOrWhiteSpace(change.OldObjectName)
                ? $"{change.OldObjectName} → {change.ObjectName}"
                : change.ObjectName;
            lblDiffTitle.Text = $"[{change.ChangeKind}] {change.ObjectKind}: {objTitle}";

            var dark = AppTheme.IsDark;
            var defaultBg = dark ? AppTheme.Surface : AppTheme.LightSurface;
            var defaultFg = dark ? AppTheme.Text : SystemColors.WindowText;
            var mutedFg = dark ? AppTheme.Muted : AppTheme.LightMuted;
            var headerBg = dark ? Color.FromArgb(44, 50, 62) : Color.FromArgb(234, 240, 248);
            var headerFg = AppTheme.AccentColor;
            var removedBg = dark ? Color.FromArgb(74, 30, 34) : Color.FromArgb(255, 226, 226);
            var removedFg = dark ? Color.FromArgb(255, 174, 174) : Color.FromArgb(148, 22, 22);
            var addedBg = dark ? Color.FromArgb(26, 66, 40) : Color.FromArgb(220, 248, 226);
            var addedFg = dark ? Color.FromArgb(142, 235, 168) : Color.FromArgb(14, 112, 46);
            var padBg = dark ? Color.FromArgb(34, 37, 43) : Color.FromArgb(245, 246, 248);

            leftBox.SuspendLayout();
            rightBox.SuspendLayout();
            try
            {
                leftBox.Clear();
                rightBox.Clear();

                if (change.PropertyDiffs == null || change.PropertyDiffs.Count == 0)
                {
                    AppendLine(leftBox, "(No property differences recorded)", mutedFg, defaultBg, false);
                    AppendLine(rightBox, "(No property differences recorded)", mutedFg, defaultBg, false);
                }
                else
                {
                    for (var i = 0; i < change.PropertyDiffs.Count; i++)
                    {
                        var pd = change.PropertyDiffs[i];
                        if (i > 0)
                        {
                            AppendLine(leftBox, string.Empty, defaultFg, defaultBg, false);
                            AppendLine(rightBox, string.Empty, defaultFg, defaultBg, false);
                        }
                        var propHeader = $"Property: {pd.Property}";
                        AppendLine(leftBox, propHeader, headerFg, headerBg, true);
                        AppendLine(rightBox, propHeader, headerFg, headerBg, true);

                        if (change.ChangeKind == VersionChangeKind.Added)
                        {
                            var lines = SplitLines(string.IsNullOrEmpty(pd.NewValue) ? "(empty)" : pd.NewValue);
                            for (var ln = 0; ln < lines.Length; ln++)
                            {
                                AppendLine(leftBox, ln == 0 ? "  (not on service)" : string.Empty, mutedFg, padBg, false);
                                AppendLine(rightBox, "+ " + lines[ln], addedFg, addedBg, false);
                            }
                        }
                        else if (change.ChangeKind == VersionChangeKind.Deleted)
                        {
                            var lines = SplitLines(string.IsNullOrEmpty(pd.OldValue) ? "(empty)" : pd.OldValue);
                            for (var ln = 0; ln < lines.Length; ln++)
                            {
                                AppendLine(leftBox, "- " + lines[ln], removedFg, removedBg, false);
                                AppendLine(rightBox, ln == 0 ? "  (removed locally)" : string.Empty, mutedFg, padBg, false);
                            }
                        }
                        else
                        {
                            var leftLines = SplitLines(string.IsNullOrEmpty(pd.OldValue) ? "(empty)" : pd.OldValue);
                            var rightLines = SplitLines(string.IsNullOrEmpty(pd.NewValue) ? "(empty)" : pd.NewValue);
                            foreach (var row in AlignSideBySide(leftLines, rightLines))
                            {
                                if (row.Kind == 0)
                                {
                                    AppendLine(leftBox, "  " + row.Left, defaultFg, defaultBg, false);
                                    AppendLine(rightBox, "  " + row.Right, defaultFg, defaultBg, false);
                                }
                                else if (row.Kind == 1)
                                {
                                    AppendLine(leftBox, "- " + row.Left, removedFg, removedBg, false);
                                    AppendLine(rightBox, "+ " + row.Right, addedFg, addedBg, false);
                                }
                                else if (row.Kind == 2)
                                {
                                    AppendLine(leftBox, "- " + row.Left, removedFg, removedBg, false);
                                    AppendLine(rightBox, string.Empty, mutedFg, padBg, false);
                                }
                                else
                                {
                                    AppendLine(leftBox, string.Empty, mutedFg, padBg, false);
                                    AppendLine(rightBox, "+ " + row.Right, addedFg, addedBg, false);
                                }
                            }
                        }
                    }
                }

                leftBox.SelectionStart = 0;
                leftBox.SelectionLength = 0;
                rightBox.SelectionStart = 0;
                rightBox.SelectionLength = 0;
            }
            finally
            {
                leftBox.ResumeLayout();
                rightBox.ResumeLayout();
            }
        }

        private static string[] SplitLines(string text) => (text ?? string.Empty).Replace("\r\n", "\n").Split('\n');

        private void AppendLine(RichTextBox box, string text, Color fg, Color bg, bool bold)
        {
            if (box.TextLength > 0)
            {
                box.SelectionStart = box.TextLength;
                box.SelectionLength = 0;
                box.SelectionBackColor = box.BackColor;
                box.AppendText("\n");
            }
            box.SelectionStart = box.TextLength;
            box.SelectionLength = 0;
            box.SelectionFont = bold ? diffBoldFont : diffFont;
            box.SelectionColor = fg;
            box.SelectionBackColor = bg;
            box.AppendText(string.IsNullOrEmpty(text) ? " " : text);
        }

        private static List<(int Kind, string Left, string Right)> AlignSideBySide(string[] left, string[] right)
        {
            var result = new List<(int, string, string)>();
            var n = left.Length;
            var m = right.Length;
            if (n * m > 120000)
            {
                var max = Math.Max(n, m);
                for (var i = 0; i < max; i++)
                {
                    if (i < n && i < m) result.Add((string.Equals(left[i], right[i], StringComparison.Ordinal) ? 0 : 1, left[i], right[i]));
                    else if (i < n) result.Add((2, left[i], string.Empty));
                    else result.Add((3, string.Empty, right[i]));
                }
                return result;
            }

            var lcs = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    lcs[i, j] = string.Equals(left[i], right[j], StringComparison.Ordinal)
                        ? lcs[i + 1, j + 1] + 1
                        : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

            int li = 0, ri = 0;
            var rem = new List<string>();
            var add = new List<string>();
            void Flush()
            {
                var paired = Math.Min(rem.Count, add.Count);
                for (var k = 0; k < paired; k++) result.Add((1, rem[k], add[k]));
                for (var k = paired; k < rem.Count; k++) result.Add((2, rem[k], string.Empty));
                for (var k = paired; k < add.Count; k++) result.Add((3, string.Empty, add[k]));
                rem.Clear();
                add.Clear();
            }

            while (li < n && ri < m)
            {
                if (string.Equals(left[li], right[ri], StringComparison.Ordinal))
                {
                    Flush();
                    result.Add((0, left[li++], right[ri++]));
                }
                else if (lcs[li + 1, ri] >= lcs[li, ri + 1]) rem.Add(left[li++]);
                else add.Add(right[ri++]);
            }
            while (li < n) rem.Add(left[li++]);
            while (ri < m) add.Add(right[ri++]);
            Flush();
            return result;
        }

        private void ApplyTheme()
        {
            AppTheme.Apply(this);
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            lblSummary.BackColor = BackColor;
            lblSummary.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            mainSplit.BackColor = AppTheme.DividerColor;
            mainSplit.Panel1.BackColor = BackColor;
            mainSplit.Panel2.BackColor = BackColor;
            lblDiffTitle.BackColor = BackColor;
            lblDiffTitle.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            diffColumns.BackColor = BackColor;
            lblLeftHeader.BackColor = dark ? Color.FromArgb(52, 32, 36) : Color.FromArgb(252, 236, 236);
            lblLeftHeader.ForeColor = dark ? Color.FromArgb(244, 152, 152) : Color.FromArgb(164, 34, 34);
            lblRightHeader.BackColor = dark ? Color.FromArgb(28, 52, 36) : Color.FromArgb(232, 248, 236);
            lblRightHeader.ForeColor = dark ? Color.FromArgb(132, 224, 156) : Color.FromArgb(16, 120, 52);
            leftHost.BackColor = AppTheme.DividerColor;
            rightHost.BackColor = AppTheme.DividerColor;
            leftBox.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            leftBox.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
            rightBox.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            rightBox.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
            bottomBar.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            btnClose.ApplyTheme();
            ModernUi.StyleGrid(changesGrid, ref gridHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
        }

        private void LayoutBottomBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = (bottomBar.Height - h) / 2;
            var w = btnClose.PreferredWidth();
            btnClose.SetBounds(bottomBar.Width - bottomBar.Padding.Right - w, y, w, h);
        }
    }

    internal enum ConnectionErrorChoice
    {
        Close,
        Retry,
        SignInAgain
    }

    internal sealed class ConnectionErrorDialog : Form
    {
        private readonly Label lblMessage = new Label { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 10) };
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(14, 10, 14, 10) };
        private readonly ModernButton btnSignInAgain = new ModernButton("Sign in again", primary: false);
        private readonly ModernButton btnRetry = new ModernButton("Retry", primary: true);
        private readonly ModernButton btnClose = new ModernButton("Close", primary: false);

        public ConnectionErrorChoice Choice { get; private set; } = ConnectionErrorChoice.Close;

        public ConnectionErrorDialog(string title, string message, bool offerSignInAgain)
        {
            Text = title;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            Size = new Size(560, 240);

            lblMessage.Text = message;
            btnSignInAgain.Visible = offerSignInAgain;

            btnSignInAgain.Click += (s, e) => { Choice = ConnectionErrorChoice.SignInAgain; DialogResult = DialogResult.OK; Close(); };
            btnRetry.Click += (s, e) => { Choice = ConnectionErrorChoice.Retry; DialogResult = DialogResult.OK; Close(); };
            btnClose.Click += (s, e) => { Choice = ConnectionErrorChoice.Close; DialogResult = DialogResult.Cancel; Close(); };

            bottomBar.Controls.AddRange(new Control[] { btnSignInAgain, btnClose, btnRetry });
            bottomBar.Resize += (s, e) => LayoutBottomBar();

            Controls.Add(lblMessage);
            Controls.Add(bottomBar);

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Choice = ConnectionErrorChoice.Close;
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
            btnSignInAgain.ApplyTheme();
            btnRetry.ApplyTheme();
            btnClose.ApplyTheme();
        }

        private void LayoutBottomBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = (bottomBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            if (btnSignInAgain.Visible)
            {
                var signInW = btnSignInAgain.PreferredWidth();
                btnSignInAgain.SetBounds(bottomBar.Padding.Left, y, signInW, h);
            }

            var rightX = bottomBar.Width - bottomBar.Padding.Right;
            var retryW = btnRetry.PreferredWidth();
            btnRetry.SetBounds(rightX - retryW, y, retryW, h);
            rightX = btnRetry.Left - gap;

            var closeW = btnClose.PreferredWidth();
            btnClose.SetBounds(rightX - closeW, y, closeW, h);
        }
    }
}
