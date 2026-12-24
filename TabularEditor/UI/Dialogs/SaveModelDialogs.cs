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
        SaveAndSync,
        Overwrite,
        SaveLocalCopy,
        ReloadFromService
    }

    internal enum SaveConflictKind
    {
        NoMetadataChanges,
        ExternalChangesNoConflict,
        RealConflict
    }

    internal sealed class SaveConflictAnalysis
    {
        public SaveConflictKind Kind { get; set; }
        public List<VersionObjectChange> ServiceChanges { get; set; } = new List<VersionObjectChange>();
        public List<VersionObjectChange> LocalChanges { get; set; } = new List<VersionObjectChange>();
        public List<VersionObjectChange> ConflictingServiceChanges { get; set; } = new List<VersionObjectChange>();
        public List<VersionObjectChange> ServiceVsLocalDiffs { get; set; } = new List<VersionObjectChange>();
        public HashSet<string> ConflictingObjectKeys { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    internal static class SaveConflictAnalyzer
    {
        public static SaveConflictAnalysis Analyze(
            ModelSnapshot baseSnapshot,
            ModelSnapshot serviceSnapshot,
            ModelSnapshot localSnapshot)
        {
            var serviceVsLocal = ModelSnapshotDiffer.Diff(serviceSnapshot, localSnapshot);

            if (baseSnapshot == null)
            {
                if (serviceVsLocal.Count == 0)
                {
                    return new SaveConflictAnalysis
                    {
                        Kind = SaveConflictKind.NoMetadataChanges,
                        ServiceVsLocalDiffs = serviceVsLocal
                    };
                }

                return new SaveConflictAnalysis
                {
                    Kind = SaveConflictKind.RealConflict,
                    ServiceChanges = serviceVsLocal,
                    ConflictingServiceChanges = serviceVsLocal,
                    ServiceVsLocalDiffs = serviceVsLocal,
                    ConflictingObjectKeys = new HashSet<string>(
                        serviceVsLocal.Select(c => c.ObjectKey).Where(k => !string.IsNullOrEmpty(k)),
                        StringComparer.OrdinalIgnoreCase)
                };
            }

            var serviceChanges = ModelSnapshotDiffer.Diff(baseSnapshot, serviceSnapshot);
            var localChanges = ModelSnapshotDiffer.Diff(baseSnapshot, localSnapshot);

            if (serviceChanges.Count == 0)
            {
                return new SaveConflictAnalysis
                {
                    Kind = SaveConflictKind.NoMetadataChanges,
                    ServiceChanges = serviceChanges,
                    LocalChanges = localChanges,
                    ServiceVsLocalDiffs = serviceVsLocal
                };
            }

            var localKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var localTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var localTouchedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var localDeletedOrRenamedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var lc in localChanges)
            {
                AddObjectIdentifiers(lc, localKeys, localTags);
                AddTouchedTables(lc, localTouchedTables);
                if (IsTableDeletedOrRenamed(lc))
                    AddTouchedTables(lc, localDeletedOrRenamedTables);
            }

            var serviceDeletedOrRenamedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sc in serviceChanges)
            {
                if (IsTableDeletedOrRenamed(sc))
                    AddTouchedTables(sc, serviceDeletedOrRenamedTables);
            }

            var conflictingService = new List<VersionObjectChange>();
            var conflictingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var sc in serviceChanges)
            {
                var isConflict = HasIdentifierOverlap(sc, localKeys, localTags);

                // Structural conflict: service deleted/renamed a table where local changed any object
                if (!isConflict && IsTableDeletedOrRenamed(sc) && HasTableOverlap(sc, localTouchedTables))
                    isConflict = true;

                // Structural conflict: local deleted/renamed a table where service changed any object
                if (!isConflict && localDeletedOrRenamedTables.Count > 0 && HasTableOverlap(sc, localDeletedOrRenamedTables))
                    isConflict = true;

                // Structural conflict: service changed an object inside a table that service also deleted/renamed and local touched
                if (!isConflict && serviceDeletedOrRenamedTables.Count > 0 && HasTableOverlap(sc, localTouchedTables) && HasTableOverlap(sc, serviceDeletedOrRenamedTables))
                    isConflict = true;

                if (isConflict)
                {
                    conflictingService.Add(sc);
                    if (!string.IsNullOrEmpty(sc.ObjectKey))
                        conflictingKeys.Add(sc.ObjectKey);
                }
            }

            return new SaveConflictAnalysis
            {
                Kind = conflictingService.Count > 0
                    ? SaveConflictKind.RealConflict
                    : SaveConflictKind.ExternalChangesNoConflict,
                ServiceChanges = serviceChanges,
                LocalChanges = localChanges,
                ConflictingServiceChanges = conflictingService,
                ServiceVsLocalDiffs = serviceVsLocal,
                ConflictingObjectKeys = conflictingKeys
            };
        }

        private static bool IsTableObject(VersionObjectChange c)
        {
            if (c == null) return false;
            return (c.ObjectKey != null && c.ObjectKey.StartsWith("table:", StringComparison.OrdinalIgnoreCase))
                || (c.Before?.ObjectKey != null && c.Before.ObjectKey.StartsWith("table:", StringComparison.OrdinalIgnoreCase))
                || (c.After?.ObjectKey != null && c.After.ObjectKey.StartsWith("table:", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsTableDeletedOrRenamed(VersionObjectChange c)
        {
            return IsTableObject(c) && (c.ChangeKind == VersionChangeKind.Deleted || c.ChangeKind == VersionChangeKind.Renamed);
        }

        private static void AddObjectIdentifiers(VersionObjectChange c, HashSet<string> keys, HashSet<string> tags)
        {
            if (c == null) return;
            if (!string.IsNullOrEmpty(c.ObjectKey)) keys.Add(c.ObjectKey);
            if (!string.IsNullOrEmpty(c.Before?.ObjectKey)) keys.Add(c.Before.ObjectKey);
            if (!string.IsNullOrEmpty(c.After?.ObjectKey)) keys.Add(c.After.ObjectKey);

            if (!string.IsNullOrEmpty(c.LineageTag)) tags.Add(c.LineageTag);
            if (!string.IsNullOrEmpty(c.Before?.LineageTag)) tags.Add(c.Before.LineageTag);
            if (!string.IsNullOrEmpty(c.After?.LineageTag)) tags.Add(c.After.LineageTag);
        }

        private static bool HasIdentifierOverlap(VersionObjectChange c, HashSet<string> keys, HashSet<string> tags)
        {
            if (c == null) return false;
            if (!string.IsNullOrEmpty(c.ObjectKey) && keys.Contains(c.ObjectKey)) return true;
            if (!string.IsNullOrEmpty(c.Before?.ObjectKey) && keys.Contains(c.Before.ObjectKey)) return true;
            if (!string.IsNullOrEmpty(c.After?.ObjectKey) && keys.Contains(c.After.ObjectKey)) return true;

            if (!string.IsNullOrEmpty(c.LineageTag) && tags.Contains(c.LineageTag)) return true;
            if (!string.IsNullOrEmpty(c.Before?.LineageTag) && tags.Contains(c.Before.LineageTag)) return true;
            if (!string.IsNullOrEmpty(c.After?.LineageTag) && tags.Contains(c.After.LineageTag)) return true;

            return false;
        }

        private static void AddTouchedTables(VersionObjectChange c, HashSet<string> tables)
        {
            if (c == null) return;
            if (!string.IsNullOrEmpty(c.TableName)) tables.Add(c.TableName);
            if (!string.IsNullOrEmpty(c.Before?.TableName)) tables.Add(c.Before.TableName);
            if (!string.IsNullOrEmpty(c.After?.TableName)) tables.Add(c.After.TableName);
            if (IsTableObject(c))
            {
                if (!string.IsNullOrEmpty(c.ObjectName)) tables.Add(c.ObjectName);
                if (!string.IsNullOrEmpty(c.OldObjectName)) tables.Add(c.OldObjectName);
            }
        }

        private static bool HasTableOverlap(VersionObjectChange c, HashSet<string> tables)
        {
            if (c == null || tables.Count == 0) return false;
            if (!string.IsNullOrEmpty(c.TableName) && tables.Contains(c.TableName)) return true;
            if (!string.IsNullOrEmpty(c.Before?.TableName) && tables.Contains(c.Before.TableName)) return true;
            if (!string.IsNullOrEmpty(c.After?.TableName) && tables.Contains(c.After.TableName)) return true;
            if (IsTableObject(c))
            {
                if (!string.IsNullOrEmpty(c.ObjectName) && tables.Contains(c.ObjectName)) return true;
                if (!string.IsNullOrEmpty(c.OldObjectName) && tables.Contains(c.OldObjectName)) return true;
            }
            return false;
        }
    }

    internal sealed class PendingChangeDisplayRow
    {
        public string Status { get; set; }      // "Accepted" or "Draft"
        public bool IsDraft { get; set; }
        public string Action { get; set; }
        public string ObjectName { get; set; }
        public string PropertyName { get; set; }
        public string Details { get; set; }
        public string OldValue { get; set; }
        public string NewValue { get; set; }
        public PendingChangeEntry SourceEntry { get; set; }
        public bool CanSelectiveUndo => !IsDraft && SourceEntry?.CanSelectiveUndo == true;
        public bool HasDiffValues => OldValue != null || NewValue != null;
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
                    ParseEntry(entry, out var action, out var objName, out var propName, out var details);
                    rows.Add(new PendingChangeDisplayRow
                    {
                        Status = "Accepted",
                        IsDraft = false,
                        Action = action,
                        ObjectName = objName,
                        PropertyName = propName,
                        Details = details,
                        OldValue = entry.OldValue,
                        NewValue = entry.NewValue,
                        SourceEntry = entry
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
                        PropertyName = draft.PropertyName ?? string.Empty,
                        Details = string.IsNullOrWhiteSpace(draft.ObjectType)
                            ? draft.Details
                            : $"{draft.ObjectType} — {draft.Details}",
                        OldValue = draft.OldValue,
                        NewValue = draft.NewValue
                    });
                }
            }

            return rows;
        }

        private static void ParseEntry(
            PendingChangeEntry entry,
            out string action,
            out string objName,
            out string propName,
            out string details)
        {
            var rawOp = (entry?.Operation ?? "Change").Trim();
            var rawSummary = (entry?.Summary ?? string.Empty).Trim();

            action = HumanizeOperation(rawOp);
            objName = entry?.ObjectName ?? string.Empty;
            propName = entry?.PropertyName ?? string.Empty;

            if (!string.IsNullOrEmpty(objName) && !string.IsNullOrEmpty(propName))
            {
                if (string.Equals(propName, "Object", StringComparison.OrdinalIgnoreCase))
                {
                    action = HumanizeOperation(rawOp);
                    details = !string.IsNullOrEmpty(rawSummary) ? rawSummary : $"{entry.ObjectType} · {action}";
                    return;
                }
                action = string.Equals(propName, "Expression", StringComparison.OrdinalIgnoreCase)
                    ? "Edited Expression"
                    : (string.Equals(propName, "Name", StringComparison.OrdinalIgnoreCase) ? "Renamed" : "Edited Property");
                var typePrefix = string.IsNullOrWhiteSpace(entry.ObjectType) ? string.Empty : $"{entry.ObjectType} · ";
                if (string.Equals(propName, "Name", StringComparison.OrdinalIgnoreCase))
                    details = $"{typePrefix}{entry.OldValue} → {entry.NewValue}";
                else
                    details = $"{typePrefix}Updated {propName}";
                return;
            }

            details = rawSummary;
            if (string.IsNullOrEmpty(rawSummary))
            {
                details = "Accepted in Model Explorer (ready to save)";
                return;
            }

            var quoteStart = rawSummary.IndexOf('\'');
            if (quoteStart >= 0)
            {
                var quoteEnd = rawSummary.IndexOf('\'', quoteStart + 1);
                if (quoteEnd > quoteStart + 1)
                {
                    if (string.IsNullOrEmpty(objName))
                        objName = rawSummary.Substring(quoteStart + 1, quoteEnd - quoteStart - 1);
                    return;
                }
            }

            if (string.IsNullOrEmpty(objName))
                objName = rawOp;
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

        public static DataGridView CreatePendingGrid(bool includeCheckColumn = false)
        {
            var grid = new QueryResultGrid
            {
                Dock = DockStyle.Fill,
                ReadOnly = !includeCheckColumn,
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

            if (includeCheckColumn)
            {
                grid.Columns.Add(new DataGridViewCheckBoxColumn
                {
                    Name = "Select",
                    HeaderText = "",
                    Width = 32,
                    Resizable = DataGridViewTriState.False,
                    SortMode = DataGridViewColumnSortMode.NotSortable
                });
            }

            grid.Columns.Add("Status", "Status");
            grid.Columns.Add("Action", "Action");
            grid.Columns.Add("Object", "Object");
            grid.Columns.Add("Property", "Property");
            grid.Columns.Add("Details", "Details");
            for (var i = includeCheckColumn ? 1 : 0; i < grid.Columns.Count; i++)
            {
                grid.Columns[i].ReadOnly = true;
                grid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
            }

            grid.CellFormatting += FormatStatusAndActionCell;
            return grid;
        }

        public static void PopulateGrid(DataGridView grid, IReadOnlyList<PendingChangeDisplayRow> rows, bool includeCheckColumn = false)
        {
            grid.Rows.Clear();
            if (rows == null) return;
            foreach (var r in rows)
            {
                int idx;
                if (includeCheckColumn)
                    idx = grid.Rows.Add(false, r.Status, r.Action, r.ObjectName, r.PropertyName ?? string.Empty, r.Details);
                else
                    idx = grid.Rows.Add(r.Status, r.Action, r.ObjectName, r.PropertyName ?? string.Empty, r.Details);
                grid.Rows[idx].Tag = r;
                if (includeCheckColumn && !r.CanSelectiveUndo)
                    grid.Rows[idx].Cells[0].ReadOnly = true;
            }
        }

        public static void FormatStatusAndActionCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var grid = sender as DataGridView;
            var row = grid?.Rows[e.RowIndex].Tag as PendingChangeDisplayRow;
            if (row == null) return;
            var dark = AppTheme.IsDark;
            var offset = grid.Columns.Count > 0 && grid.Columns[0] is DataGridViewCheckBoxColumn ? 1 : 0;

            if (e.ColumnIndex == offset)
            {
                e.CellStyle.ForeColor = row.IsDraft
                    ? (dark ? Color.FromArgb(245, 195, 85) : Color.FromArgb(170, 95, 0))
                    : (dark ? Color.FromArgb(106, 209, 134) : Color.FromArgb(16, 124, 65));
            }
            else if (e.ColumnIndex == offset + 1)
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
                if (grid.Columns[c] is DataGridViewCheckBoxColumn)
                {
                    widths[c] = Math.Max(30, (int)Math.Round(32 * dpiScale));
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

    internal sealed class PendingChangesInspector : UserControl
    {
        private readonly bool allowSelection;
        private readonly SplitContainer split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 5
        };
        private readonly DataGridView grid;
        public event EventHandler SelectionCountChanged;
        private readonly Panel diffHeaderBar = new Panel { Dock = DockStyle.Top, Height = 28 };
        private readonly Label lblDiffTitle = new Label { Text = "Code / Value Details (Before vs After)", AutoSize = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly ModernButton btnWrapDiff = new ModernButton("Wrap", primary: false);
        private readonly ModernButton btnExpandDiff = new ModernButton("Expand Diff", primary: false) { IconKind = IconKind.Expand };
        private readonly TableLayoutPanel diffColumns = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        private readonly Label lblBeforeHeader = new Label { Text = "Before", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 6, 0) };
        private readonly Label lblAfterHeader = new Label { Text = "After", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 6, 0) };
        private readonly Panel beforeHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(0, 0, 4, 0) };
        private readonly Panel afterHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(4, 0, 0, 0) };
        private readonly RichTextBox beforeBox = CreateDiffBox();
        private readonly RichTextBox afterBox = CreateDiffBox();

        private Font sectionFont;
        private Font diffFont;
        private Font diffBoldFont;
        private Font gridHeaderFont;
        private bool splitInitialized;
        private bool diffExpanded;
        private int savedSplitterDistance;
        private bool syncingScroll;

        private const int EM_GETFIRSTVISIBLELINE = 0x00CE;
        private const int EM_LINESCROLL = 0x00B6;

        [DllImport("user32.dll")]
        private static extern int SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public PendingChangesInspector(bool allowSelection = false)
        {
            this.allowSelection = allowSelection;
            grid = PendingChangeRowFormatter.CreatePendingGrid(allowSelection);
            Dock = DockStyle.Fill;

            sectionFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.0f);
            diffFont = FormMain.CreateWorkspaceFont("Cascadia Mono", "Consolas", 9.25f);
            diffBoldFont = new Font(diffFont, FontStyle.Bold);

            lblDiffTitle.Font = sectionFont;
            lblBeforeHeader.Font = sectionFont;
            lblAfterHeader.Font = sectionFont;
            beforeBox.Font = diffFont;
            afterBox.Font = diffFont;
            beforeBox.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(beforeBox);
            afterBox.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(afterBox);
            beforeBox.VScroll += (s, e) => SyncScroll(beforeBox, afterBox);
            afterBox.VScroll += (s, e) => SyncScroll(afterBox, beforeBox);

            diffColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            diffColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            diffColumns.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
            diffColumns.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            lblBeforeHeader.Margin = new Padding(0, 0, 4, 2);
            lblAfterHeader.Margin = new Padding(4, 0, 0, 2);
            beforeHost.Controls.Add(beforeBox);
            afterHost.Controls.Add(afterBox);
            diffColumns.Controls.Add(lblBeforeHeader, 0, 0);
            diffColumns.Controls.Add(lblAfterHeader, 1, 0);
            diffColumns.Controls.Add(beforeHost, 0, 1);
            diffColumns.Controls.Add(afterHost, 1, 1);

            btnWrapDiff.Click += (s, e) => ToggleWordWrap();
            btnExpandDiff.Click += (s, e) => ToggleExpandDiff();
            diffHeaderBar.Controls.Add(lblDiffTitle);
            diffHeaderBar.Controls.Add(btnWrapDiff);
            diffHeaderBar.Controls.Add(btnExpandDiff);
            diffHeaderBar.Resize += (s, e) => LayoutDiffHeader();

            grid.SelectionChanged += (s, e) => ShowSelectedRowDetails();
            grid.SizeChanged += (s, e) => PendingChangeRowFormatter.AutoSizeColumns(grid, DeviceDpi / 96.0);
            if (allowSelection)
            {
                grid.CurrentCellDirtyStateChanged += (s, e) =>
                {
                    if (grid.IsCurrentCellDirty && grid.CurrentCell?.ColumnIndex == 0)
                        grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                };
                grid.CellValueChanged += (s, e) =>
                {
                    if (e.ColumnIndex == 0 && e.RowIndex >= 0)
                        SelectionCountChanged?.Invoke(this, EventArgs.Empty);
                };
            }

            var gridBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
            gridBorder.Controls.Add(grid);
            split.Panel1.Controls.Add(gridBorder);
            split.Panel2.Controls.Add(diffColumns);
            split.Panel2.Controls.Add(diffHeaderBar);
            Controls.Add(split);

            SizeChanged += (s, e) => EnsureSplitterInitialized();
            Disposed += (s, e) =>
            {
                sectionFont?.Dispose();
                diffFont?.Dispose();
                diffBoldFont?.Dispose();
                gridHeaderFont?.Dispose();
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

        public void SetRows(IReadOnlyList<PendingChangeDisplayRow> rows)
        {
            PendingChangeRowFormatter.PopulateGrid(grid, rows, allowSelection);
            PendingChangeRowFormatter.AutoSizeColumns(grid, DeviceDpi / 96.0);
            if (grid.Rows.Count > 0)
                grid.Rows[0].Selected = true;
            ShowSelectedRowDetails();
            EnsureSplitterInitialized();
            if (allowSelection)
                SelectionCountChanged?.Invoke(this, EventArgs.Empty);
        }

        public List<PendingChangeEntry> GetSelectedEntries()
        {
            var selected = new List<PendingChangeEntry>();
            if (!allowSelection) return selected;
            foreach (DataGridViewRow r in grid.Rows)
            {
                if (r.Tag is PendingChangeDisplayRow row && row.CanSelectiveUndo && r.Cells[0].Value is bool b && b)
                    selected.Add(row.SourceEntry);
            }
            return selected;
        }

        public void RefreshLayout()
        {
            EnsureSplitterInitialized();
            LayoutDiffHeader();
            PendingChangeRowFormatter.AutoSizeColumns(grid, DeviceDpi / 96.0);
        }

        private void EnsureSplitterInitialized()
        {
            if (splitInitialized || split.Height < 220) return;
            splitInitialized = true;
            try
            {
                split.Panel1MinSize = 80;
                split.Panel2MinSize = 110;
                split.SplitterDistance = Math.Max(90, split.Height * 42 / 100);
            }
            catch { }
        }

        private void ToggleExpandDiff()
        {
            if (split.Height < 200) return;
            try
            {
                if (!diffExpanded)
                {
                    savedSplitterDistance = split.SplitterDistance;
                    split.Panel1Collapsed = true;
                    diffExpanded = true;
                    btnExpandDiff.Text = "Show List";
                }
                else
                {
                    split.Panel1Collapsed = false;
                    if (savedSplitterDistance >= split.Panel1MinSize && savedSplitterDistance <= split.Height - split.Panel2MinSize)
                        split.SplitterDistance = savedSplitterDistance;
                    diffExpanded = false;
                    btnExpandDiff.Text = "Expand Diff";
                }
                LayoutDiffHeader();
            }
            catch { }
        }

        private void ToggleWordWrap()
        {
            var wrap = !beforeBox.WordWrap;
            beforeBox.WordWrap = wrap;
            afterBox.WordWrap = wrap;
            btnWrapDiff.Text = wrap ? "No Wrap" : "Wrap";
            LayoutDiffHeader();
            ShowSelectedRowDetails();
        }

        private void LayoutDiffHeader()
        {
            var scale = DeviceDpi / 96.0;
            var bh = Math.Max(22, (int)Math.Round(24 * scale));
            var gap = Math.Max(6, (int)Math.Round(6 * scale));
            var bw = btnExpandDiff.PreferredWidth();
            btnExpandDiff.SetBounds(Math.Max(0, diffHeaderBar.Width - bw), (diffHeaderBar.Height - bh) / 2, bw, bh);
            var ww = btnWrapDiff.PreferredWidth();
            btnWrapDiff.SetBounds(Math.Max(0, btnExpandDiff.Left - gap - ww), (diffHeaderBar.Height - bh) / 2, ww, bh);
            lblDiffTitle.Location = new Point(0, (diffHeaderBar.Height - lblDiffTitle.Height) / 2);
        }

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
            finally { syncingScroll = false; }
        }

        private void ShowSelectedRowDetails()
        {
            var row = grid.CurrentRow?.Tag as PendingChangeDisplayRow
                ?? (grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as PendingChangeDisplayRow : null);

            var dark = AppTheme.IsDark;
            var defaultBg = dark ? AppTheme.Surface : AppTheme.LightSurface;
            var defaultFg = dark ? AppTheme.Text : SystemColors.WindowText;
            var mutedFg = dark ? AppTheme.Muted : AppTheme.LightMuted;
            var removedBg = dark ? Color.FromArgb(74, 30, 34) : Color.FromArgb(255, 226, 226);
            var removedFg = dark ? Color.FromArgb(255, 174, 174) : Color.FromArgb(148, 22, 22);
            var addedBg = dark ? Color.FromArgb(26, 66, 40) : Color.FromArgb(220, 248, 226);
            var addedFg = dark ? Color.FromArgb(142, 235, 168) : Color.FromArgb(14, 112, 46);
            var padBg = dark ? Color.FromArgb(34, 37, 43) : Color.FromArgb(245, 246, 248);

            beforeBox.SuspendLayout();
            afterBox.SuspendLayout();
            try
            {
                beforeBox.Clear();
                afterBox.Clear();

                if (row == null)
                {
                    lblDiffTitle.Text = "Code / Value Details (Before vs After)";
                    return;
                }

                var propPart = string.IsNullOrWhiteSpace(row.PropertyName) ? string.Empty : $" · {row.PropertyName}";
                lblDiffTitle.Text = $"[{row.Status}] {row.ObjectName}{propPart}";
                lblBeforeHeader.Text = row.IsDraft ? "Current in Model (Accepted)" : "Before";
                lblAfterHeader.Text = row.IsDraft ? "Draft in Expression Editor (Not Yet Applied)" : "After";

                if (!row.HasDiffValues)
                {
                    AppendLine(beforeBox, row.Details ?? "(No code diff available for this action)", mutedFg, defaultBg);
                    AppendLine(afterBox, row.Details ?? "(No code diff available for this action)", mutedFg, defaultBg);
                }
                else if (string.Equals(row.Action, "Deleted", StringComparison.OrdinalIgnoreCase))
                {
                    var leftLines = SplitLines(string.IsNullOrEmpty(row.OldValue) ? "(empty)" : row.OldValue);
                    var numWidth = Math.Max(2, leftLines.Length.ToString().Length);
                    var padTarget = beforeBox.WordWrap ? 0 : Math.Max(78, leftLines.Max(l => l.Length) + numWidth + 8);
                    for (var i = 0; i < leftLines.Length; i++)
                    {
                        AppendLine(beforeBox, FormatNumberedLine(i + 1, numWidth, '-', leftLines[i], padTarget), removedFg, removedBg);
                        var rightText = i == 0 ? FormatPadWithLabel(numWidth, "(deleted)", padTarget) : FormatPadLine(numWidth, padTarget);
                        AppendLine(afterBox, rightText, mutedFg, padBg);
                    }
                }
                else if (string.Equals(row.Action, "Added", StringComparison.OrdinalIgnoreCase))
                {
                    var rightLines = SplitLines(string.IsNullOrEmpty(row.NewValue) ? "(empty)" : row.NewValue);
                    var numWidth = Math.Max(2, rightLines.Length.ToString().Length);
                    var padTarget = beforeBox.WordWrap ? 0 : Math.Max(78, rightLines.Max(l => l.Length) + numWidth + 8);
                    for (var i = 0; i < rightLines.Length; i++)
                    {
                        var leftText = i == 0 ? FormatPadWithLabel(numWidth, "(new object)", padTarget) : FormatPadLine(numWidth, padTarget);
                        AppendLine(beforeBox, leftText, mutedFg, padBg);
                        AppendLine(afterBox, FormatNumberedLine(i + 1, numWidth, '+', rightLines[i], padTarget), addedFg, addedBg);
                    }
                }
                else
                {
                    var leftLines = SplitLines(string.IsNullOrEmpty(row.OldValue) ? "(empty)" : row.OldValue);
                    var rightLines = SplitLines(string.IsNullOrEmpty(row.NewValue) ? "(empty)" : row.NewValue);
                    var aligned = AlignLines(leftLines, rightLines);
                    var numWidth = Math.Max(2, Math.Max(leftLines.Length, rightLines.Length).ToString().Length);
                    var padTarget = beforeBox.WordWrap
                        ? 0
                        : Math.Max(78, aligned.Max(r => Math.Max(r.Left.Length, r.Right.Length)) + numWidth + 8);

                    var leftNum = 1;
                    var rightNum = 1;
                    foreach (var diffRow in aligned)
                    {
                        if (diffRow.Kind == 0)
                        {
                            var lText = FormatNumberedLine(leftNum++, numWidth, ' ', diffRow.Left, padTarget);
                            var rText = FormatNumberedLine(rightNum++, numWidth, ' ', diffRow.Right, padTarget);
                            AppendLine(beforeBox, lText, defaultFg, defaultBg);
                            AppendLine(afterBox, rText, defaultFg, defaultBg);
                        }
                        else if (diffRow.Kind == 1)
                        {
                            var lText = FormatNumberedLine(leftNum++, numWidth, '-', diffRow.Left, padTarget);
                            var rText = FormatNumberedLine(rightNum++, numWidth, '+', diffRow.Right, padTarget);
                            AppendLine(beforeBox, lText, removedFg, removedBg);
                            AppendLine(afterBox, rText, addedFg, addedBg);
                        }
                        else if (diffRow.Kind == 2)
                        {
                            var lText = FormatNumberedLine(leftNum++, numWidth, '-', diffRow.Left, padTarget);
                            var rText = FormatPadLine(numWidth, padTarget);
                            AppendLine(beforeBox, lText, removedFg, removedBg);
                            AppendLine(afterBox, rText, mutedFg, padBg);
                        }
                        else
                        {
                            var lText = FormatPadLine(numWidth, padTarget);
                            var rText = FormatNumberedLine(rightNum++, numWidth, '+', diffRow.Right, padTarget);
                            AppendLine(beforeBox, lText, mutedFg, padBg);
                            AppendLine(afterBox, rText, addedFg, addedBg);
                        }
                    }
                }

                beforeBox.SelectionStart = 0;
                beforeBox.SelectionLength = 0;
                afterBox.SelectionStart = 0;
                afterBox.SelectionLength = 0;
            }
            finally
            {
                beforeBox.ResumeLayout();
                afterBox.ResumeLayout();
            }
        }

        private static string[] SplitLines(string text) => (text ?? string.Empty).Replace("\r\n", "\n").Split('\n');

        private static string FormatNumberedLine(int lineNo, int numWidth, char marker, string content, int padTarget)
        {
            var line = $" {lineNo.ToString().PadLeft(numWidth)} │ {marker} {content}";
            return padTarget > line.Length ? line.PadRight(padTarget) : line;
        }

        private static string FormatPadLine(int numWidth, int padTarget)
        {
            var line = $" {new string(' ', numWidth)} │   ";
            return padTarget > line.Length ? line.PadRight(padTarget) : line;
        }

        private static string FormatPadWithLabel(int numWidth, string label, int padTarget)
        {
            var line = $" {new string(' ', numWidth)} │   {label}";
            return padTarget > line.Length ? line.PadRight(padTarget) : line;
        }

        private void AppendLine(RichTextBox box, string text, Color fg, Color bg)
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
            box.SelectionFont = diffFont;
            box.SelectionColor = fg;
            box.SelectionBackColor = bg;
            box.AppendText(string.IsNullOrEmpty(text) ? " " : text);
        }

        private static List<(int Kind, string Left, string Right)> AlignLines(string[] left, string[] right)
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

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            split.BackColor = AppTheme.DividerColor;
            split.Panel1.BackColor = BackColor;
            split.Panel2.BackColor = BackColor;
            if (split.Panel1.Controls.Count > 0)
                split.Panel1.Controls[0].BackColor = AppTheme.DividerColor;
            diffHeaderBar.BackColor = BackColor;
            lblDiffTitle.BackColor = BackColor;
            lblDiffTitle.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            btnWrapDiff.ApplyTheme();
            btnExpandDiff.ApplyTheme();
            diffColumns.BackColor = BackColor;
            lblBeforeHeader.BackColor = dark ? Color.FromArgb(52, 32, 36) : Color.FromArgb(252, 236, 236);
            lblBeforeHeader.ForeColor = dark ? Color.FromArgb(244, 152, 152) : Color.FromArgb(164, 34, 34);
            lblAfterHeader.BackColor = dark ? Color.FromArgb(28, 52, 36) : Color.FromArgb(232, 248, 236);
            lblAfterHeader.ForeColor = dark ? Color.FromArgb(132, 224, 156) : Color.FromArgb(16, 120, 52);
            beforeHost.BackColor = AppTheme.DividerColor;
            afterHost.BackColor = AppTheme.DividerColor;
            beforeBox.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            beforeBox.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
            afterBox.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            afterBox.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
            ModernUi.StyleGrid(grid, ref gridHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
            ShowSelectedRowDetails();
        }
    }

    internal sealed class SaveModelConfirmDialog : Form
    {
        private readonly Label lblHeader = new Label { Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false, Padding = new Padding(16, 12, 16, 6) };
        private readonly Label lblLegend = new Label { Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false, Padding = new Padding(16, 0, 16, 8) };
        private readonly Label lblDraftWarning = new Label { Dock = DockStyle.Top, AutoSize = false, UseMnemonic = false, Height = 42, Padding = new Padding(16, 6, 16, 6), Visible = false };
        private readonly PendingChangesInspector inspector = new PendingChangesInspector();
        private readonly Panel inspectorHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 10) };
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(16, 10, 16, 10) };
        private readonly ModernButton btnCancel = new ModernButton("Cancel", primary: false);
        private readonly ModernButton btnSave = new ModernButton("Save", primary: true) { IconKind = IconKind.Save };
        private readonly ModernButton btnApplyAndSave = new ModernButton("Apply Drafts & Save", primary: true) { Visible = false, IconKind = IconKind.Save };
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
            MinimumSize = new Size(760, 480);
            Size = new Size(980, 620);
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

            inspector.SetRows(rows);

            btnCancel.Click += (s, e) => { Choice = SaveConfirmChoice.Cancel; DialogResult = DialogResult.Cancel; Close(); };
            btnSave.Click += (s, e) => { Choice = SaveConfirmChoice.Save; DialogResult = DialogResult.OK; Close(); };
            btnApplyAndSave.Click += (s, e) => { Choice = SaveConfirmChoice.ApplyDraftsAndSave; DialogResult = DialogResult.OK; Close(); };

            bottomBar.Controls.AddRange(new Control[] { btnCancel, btnSave, btnApplyAndSave });
            bottomBar.Resize += (s, e) => LayoutBottomBar();

            inspectorHost.Controls.Add(inspector);

            Controls.Add(inspectorHost);
            Controls.Add(lblDraftWarning);
            Controls.Add(lblLegend);
            Controls.Add(lblHeader);
            Controls.Add(bottomBar);

            AcceptButton = btnApplyAndSave.Visible ? btnApplyAndSave : btnSave;
            CancelButton = btnCancel;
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

            Disposed += (s, e) => titleFont?.Dispose();

            Shown += (s, e) =>
            {
                LayoutBottomBar();
                inspector.RefreshLayout();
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
            inspectorHost.BackColor = BackColor;
            inspector.ApplyTheme();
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
        private readonly SaveConflictAnalysis analysis;
        private readonly Func<Task<List<VersionObjectChange>>> loadDifferencesAsync;
        private readonly bool isRealConflict;

        private readonly Label lblTitle = new Label { Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false, Padding = new Padding(16, 12, 16, 4) };
        private readonly Label lblSubtitle = new Label { Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false, Padding = new Padding(16, 0, 16, 8) };
        private readonly Label lblListHeader = new Label { Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false, Padding = new Padding(16, 2, 16, 6) };
        private readonly Panel gridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 10) };
        private readonly Panel gridBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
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
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(14, 10, 14, 10) };
        private readonly ModernButton btnCompare = new ModernButton("Compare Differences…", primary: false) { IconKind = IconKind.Compare };
        private readonly ModernButton btnPrimary = new ModernButton("Overwrite Service", primary: true);
        private readonly ModernButton btnSaveLocal = new ModernButton("Save Local Copy (.bim)…", primary: false) { IconKind = IconKind.Save };
        private readonly ModernButton btnReload = new ModernButton("Reload from Service", primary: false) { IconKind = IconKind.Refresh };
        private readonly ModernButton btnCancel = new ModernButton("Cancel", primary: false);

        private Font titleFont;
        private Font sectionFont;
        private Font gridHeaderFont;

        public SaveConflictChoice Choice { get; private set; } = SaveConflictChoice.Cancel;

        public SaveConflictDialog(
            long serviceVersion,
            DateTime serviceLastUpdate,
            long loadedVersion,
            Func<Task<List<VersionObjectChange>>> loadDifferencesAsync = null,
            SaveConflictAnalysis analysis = null)
        {
            this.analysis = analysis;
            this.loadDifferencesAsync = loadDifferencesAsync;
            isRealConflict = analysis == null || analysis.Kind == SaveConflictKind.RealConflict;
            btnPrimary.Destructive = isRealConflict;

            Text = isRealConflict ? "Change Conflict" : "External Changes on Service (No Conflict)";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(740, 380);
            Size = new Size(880, 500);
            ShowIcon = false;
            ShowInTaskbar = false;

            titleFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.75f);
            sectionFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.0f);
            lblTitle.Font = titleFont;
            lblListHeader.Font = sectionFont;

            var serviceChanges = analysis?.ServiceChanges ?? new List<VersionObjectChange>();
            var conflictCount = analysis?.ConflictingServiceChanges?.Count ?? 0;

            if (!isRealConflict)
            {
                lblTitle.Text =
                    $"The semantic model on the service was updated externally ({serviceChanges.Count:N0} object{(serviceChanges.Count == 1 ? "" : "s")}), but none conflict with your local changes.";
                lblSubtitle.Text =
                    $"Service version: {serviceVersion} (updated {serviceLastUpdate.ToLocalTime():G})   ·   Opened version: {loadedVersion}\n" +
                    "Choose \"Save & Sync\" to save your changes without overwriting external edits and sync the service updates into Tabular Editor.";
                lblListHeader.Text = "Objects changed on the destination (service):";
                btnPrimary.Text = "Save & Sync";
            }
            else if (conflictCount > 0)
            {
                lblTitle.Text =
                    $"Real conflict detected: {conflictCount:N0} object{(conflictCount == 1 ? "" : "s")} were modified both on the service and locally.";
                lblSubtitle.Text =
                    $"Service version: {serviceVersion} (updated {serviceLastUpdate.ToLocalTime():G})   ·   Opened version: {loadedVersion}\n" +
                    "Inspect the differences before overwriting, or save a local copy / reload from the service.";
                lblListHeader.Text = $"Objects changed on the destination ({conflictCount:N0} conflicting, {Math.Max(0, serviceChanges.Count - conflictCount):N0} non-conflicting):";
                btnPrimary.Text = "Overwrite Service";
            }
            else
            {
                lblTitle.Text = "The semantic model on the service changed after you opened it in Tabular Editor.";
                lblSubtitle.Text =
                    $"Service version: {serviceVersion} (updated {serviceLastUpdate.ToLocalTime():G})   ·   Opened version: {loadedVersion}\n" +
                    "You can compare the exact object differences between the service and your local model before deciding how to proceed.";
                lblListHeader.Text = "Objects changed on the destination (service):";
                btnPrimary.Text = "Overwrite Service";
            }

            changesGrid.Columns.Add("Status", "Status");
            changesGrid.Columns.Add("Change", "Change");
            changesGrid.Columns.Add("Object", "Object");
            changesGrid.Columns.Add("Type", "Type");
            changesGrid.Columns.Add("Table", "Table");
            changesGrid.Columns.Add("Properties", "Changed Properties");
            foreach (DataGridViewColumn col in changesGrid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
            changesGrid.CellFormatting += FormatGridCell;
            changesGrid.SizeChanged += (s, e) => PendingChangeRowFormatter.AutoSizeColumns(changesGrid, DeviceDpi / 96.0);
            changesGrid.CellDoubleClick += async (s, e) =>
            {
                if (e.RowIndex >= 0) await OpenCompareDialogAsync();
            };

            PopulateDestinationGrid(serviceChanges);

            gridBorder.Controls.Add(changesGrid);
            gridHost.Controls.Add(gridBorder);

            btnCompare.Visible = loadDifferencesAsync != null || analysis != null;
            btnCompare.Click += async (s, e) => await OpenCompareDialogAsync();
            btnPrimary.Click += (s, e) =>
            {
                Choice = isRealConflict ? SaveConflictChoice.Overwrite : SaveConflictChoice.SaveAndSync;
                DialogResult = DialogResult.OK;
                Close();
            };
            btnSaveLocal.Click += (s, e) => { Choice = SaveConflictChoice.SaveLocalCopy; DialogResult = DialogResult.OK; Close(); };
            btnReload.Click += (s, e) => { Choice = SaveConflictChoice.ReloadFromService; DialogResult = DialogResult.OK; Close(); };
            btnCancel.Click += (s, e) => { Choice = SaveConflictChoice.Cancel; DialogResult = DialogResult.Cancel; Close(); };

            bottomBar.Controls.AddRange(new Control[] { btnCompare, btnReload, btnSaveLocal, btnCancel, btnPrimary });
            bottomBar.Resize += (s, e) => LayoutBottomBar();

            Controls.Add(gridHost);
            Controls.Add(lblListHeader);
            Controls.Add(lblSubtitle);
            Controls.Add(lblTitle);
            Controls.Add(bottomBar);

            CancelButton = btnCancel;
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

            Disposed += (s, e) =>
            {
                titleFont?.Dispose();
                sectionFont?.Dispose();
                gridHeaderFont?.Dispose();
            };

            Shown += (s, e) =>
            {
                LayoutBottomBar();
                PendingChangeRowFormatter.AutoSizeColumns(changesGrid, DeviceDpi / 96.0);
            };
            ApplyTheme();
        }

        private void PopulateDestinationGrid(List<VersionObjectChange> serviceChanges)
        {
            changesGrid.Rows.Clear();
            var conflictKeys = analysis?.ConflictingObjectKeys ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var ordered = serviceChanges
                .OrderByDescending(c => !string.IsNullOrEmpty(c.ObjectKey) && conflictKeys.Contains(c.ObjectKey))
                .ThenBy(c => c.TableName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.ObjectName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var c in ordered)
            {
                var isItemConflict = !string.IsNullOrEmpty(c.ObjectKey) && conflictKeys.Contains(c.ObjectKey);
                var status = isItemConflict ? "Conflict" : "External";
                var objName = c.ChangeKind == VersionChangeKind.Renamed && !string.IsNullOrWhiteSpace(c.OldObjectName)
                    ? $"{c.OldObjectName} → {c.ObjectName}"
                    : c.ObjectName;
                var props = c.PropertyDiffs != null && c.PropertyDiffs.Count > 0
                    ? string.Join(", ", c.PropertyDiffs.Select(p => p.Property))
                    : string.Empty;
                var idx = changesGrid.Rows.Add(status, c.ChangeKind.ToString(), objName ?? string.Empty, c.ObjectKind ?? string.Empty, c.TableName ?? string.Empty, props);
                changesGrid.Rows[idx].Tag = c;
            }
        }

        private void FormatGridCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.Value == null) return;
            var dark = AppTheme.IsDark;
            var text = e.Value.ToString();

            if (e.ColumnIndex == 0)
            {
                if (string.Equals(text, "Conflict", StringComparison.OrdinalIgnoreCase))
                    e.CellStyle.ForeColor = dark ? Color.FromArgb(245, 118, 118) : Color.FromArgb(196, 43, 28);
                else
                    e.CellStyle.ForeColor = AppTheme.AccentColor;
            }
            else if (e.ColumnIndex == 1)
            {
                switch (text)
                {
                    case "Added":
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(118, 212, 132) : Color.FromArgb(16, 124, 16);
                        break;
                    case "Deleted":
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(236, 108, 108) : Color.FromArgb(196, 43, 28);
                        break;
                    case "Renamed":
                        e.CellStyle.ForeColor = dark ? Color.FromArgb(182, 149, 248) : Color.FromArgb(116, 77, 169);
                        break;
                    default:
                        e.CellStyle.ForeColor = AppTheme.AccentColor;
                        break;
                }
            }
        }

        private async Task OpenCompareDialogAsync()
        {
            if (analysis == null && loadDifferencesAsync == null) return;
            var origText = btnCompare.Text;
            btnCompare.Enabled = false;
            btnCompare.Text = "Loading diff…";
            LayoutBottomBar();
            try
            {
                List<VersionObjectChange> diffs;
                string dialogTitle;
                string leftHeader;
                string rightHeader;

                if (analysis != null && !isRealConflict)
                {
                    diffs = analysis.ServiceChanges;
                    dialogTitle = "External Changes on Service";
                    leftHeader = "Opened Version (Base)";
                    rightHeader = "Service (Current)";
                }
                else if (analysis != null && analysis.ServiceVsLocalDiffs != null)
                {
                    diffs = analysis.ServiceVsLocalDiffs;
                    dialogTitle = "Compare Service vs Local Model";
                    leftHeader = "Service (Current)";
                    rightHeader = "Local (Your Changes)";
                }
                else
                {
                    diffs = await loadDifferencesAsync();
                    dialogTitle = "Compare Service vs Local Model";
                    leftHeader = "Service (Current)";
                    rightHeader = "Local (Your Changes)";
                }

                using (var diffDlg = new ModelDiffDialog(dialogTitle, leftHeader, rightHeader, diffs))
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
            lblTitle.BackColor = BackColor;
            lblTitle.ForeColor = isRealConflict
                ? (dark ? Color.FromArgb(245, 195, 85) : Color.FromArgb(156, 72, 0))
                : (dark ? AppTheme.Text : SystemColors.ControlText);
            lblSubtitle.BackColor = BackColor;
            lblSubtitle.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblListHeader.BackColor = BackColor;
            lblListHeader.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            gridHost.BackColor = BackColor;
            gridBorder.BackColor = AppTheme.DividerColor;
            ModernUi.StyleGrid(changesGrid, ref gridHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
            bottomBar.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            btnCompare.ApplyTheme();
            btnPrimary.ApplyTheme();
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
            var primaryW = btnPrimary.PreferredWidth();
            btnPrimary.SetBounds(rightX - primaryW, y, primaryW, h);
            rightX = btnPrimary.Left - gap;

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

            AcceptButton = btnClose;
            CancelButton = btnClose;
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

        private static string FormatNumberedLine(int lineNo, int numWidth, char marker, string content, int padTarget)
        {
            var line = $" {lineNo.ToString().PadLeft(numWidth)} │ {marker} {content}";
            return padTarget > line.Length ? line.PadRight(padTarget) : line;
        }

        private static string FormatPadLine(int numWidth, int padTarget)
        {
            var line = $" {new string(' ', numWidth)} │   ";
            return padTarget > line.Length ? line.PadRight(padTarget) : line;
        }

        private static string FormatPadWithLabel(int numWidth, string label, int padTarget)
        {
            var line = $" {new string(' ', numWidth)} │   {label}";
            return padTarget > line.Length ? line.PadRight(padTarget) : line;
        }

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
        private readonly ModernButton btnRetry = new ModernButton("Retry", primary: true) { IconKind = IconKind.Refresh };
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

            AcceptButton = btnRetry;
            CancelButton = btnClose;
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

    internal enum PendingRefreshChoice
    {
        Skip,
        CalculateOnly,
        CalculateAndData
    }

    internal sealed class PendingRefreshDialog : Form
    {
        private readonly Label lblHeader = new Label { Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false, Padding = new Padding(16, 14, 16, 8) };
        private readonly Panel contentHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 10) };
        private readonly Panel contentBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        private readonly RichTextBox rtbTables = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            WordWrap = true,
            BorderStyle = BorderStyle.None,
            ScrollBars = RichTextBoxScrollBars.Vertical
        };
        private readonly Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(16, 10, 16, 10) };
        private readonly ModernButton btnSkip = new ModernButton("Skip", primary: false);
        private readonly ModernButton btnCalculateOnly;
        private readonly ModernButton btnCalculateAndData;

        private readonly string[] calcTables;
        private readonly string[] dataTables;
        private Font headerFont;
        private Font sectionFont;
        private Font itemFont;

        public PendingRefreshChoice Choice { get; private set; } = PendingRefreshChoice.Skip;

        public PendingRefreshDialog(string[] calcTables, string[] dataTables)
        {
            this.calcTables = calcTables ?? Array.Empty<string>();
            this.dataTables = dataTables ?? Array.Empty<string>();

            var hasCalc = this.calcTables.Length > 0;
            var hasData = this.dataTables.Length > 0;

            Text = "Refresh Affected Tables";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(500, 300);
            Size = new Size(560, Math.Min(500, 220 + (this.calcTables.Length + this.dataTables.Length) * 20));
            ShowIcon = false;
            ShowInTaskbar = false;

            headerFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.75f);
            sectionFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.25f);
            itemFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 9.25f);

            lblHeader.Font = headerFont;
            lblHeader.Text = "Changes were saved. Choose how to refresh the pending tables:";

            btnCalculateAndData = new ModernButton("Calculate + Data", primary: hasData);
            btnCalculateOnly = new ModernButton("Calculate Only", primary: !hasData);
            btnCalculateOnly.Enabled = hasCalc;

            btnCalculateAndData.Click += (s, e) =>
            {
                Choice = PendingRefreshChoice.CalculateAndData;
                DialogResult = DialogResult.OK;
                Close();
            };
            btnCalculateOnly.Click += (s, e) =>
            {
                Choice = PendingRefreshChoice.CalculateOnly;
                DialogResult = DialogResult.OK;
                Close();
            };
            btnSkip.Click += (s, e) =>
            {
                Choice = PendingRefreshChoice.Skip;
                DialogResult = DialogResult.Cancel;
                Close();
            };

            AcceptButton = hasData ? btnCalculateAndData : btnCalculateOnly;
            CancelButton = btnSkip;
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Choice = PendingRefreshChoice.Skip;
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };

            contentBorder.Controls.Add(rtbTables);
            contentHost.Controls.Add(contentBorder);
            bottomBar.Controls.Add(btnSkip);
            bottomBar.Controls.Add(btnCalculateOnly);
            bottomBar.Controls.Add(btnCalculateAndData);

            Controls.Add(contentHost);
            Controls.Add(lblHeader);
            Controls.Add(bottomBar);

            rtbTables.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(rtbTables);
            bottomBar.Resize += (s, e) => LayoutBottomBar();
            Shown += (s, e) => LayoutBottomBar();

            ApplyTheme();
            PopulateTableList();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                headerFont?.Dispose();
                sectionFont?.Dispose();
                itemFont?.Dispose();
            }
            base.Dispose(disposing);
        }

        private void ApplyTheme()
        {
            AppTheme.Apply(this);
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            lblHeader.BackColor = BackColor;
            lblHeader.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            contentHost.BackColor = BackColor;
            contentBorder.BackColor = dark ? AppTheme.Border : AppTheme.LightBorder;
            rtbTables.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            rtbTables.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            bottomBar.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            btnSkip.ApplyTheme();
            btnCalculateOnly.ApplyTheme();
            btnCalculateAndData.ApplyTheme();
            AppTheme.ApplyScrollBarTheme(rtbTables);
        }

        private void PopulateTableList()
        {
            rtbTables.Clear();
            var dark = AppTheme.IsDark;
            var textColor = dark ? AppTheme.Text : SystemColors.ControlText;
            var calcAccent = dark ? Color.FromArgb(120, 185, 255) : Color.FromArgb(0, 95, 184);
            var dataAccent = dark ? Color.FromArgb(245, 185, 90) : Color.FromArgb(180, 95, 0);

            if (calcTables.Length > 0)
            {
                AppendStyled($"Needs recalculation ({calcTables.Length}):\n", sectionFont, calcAccent);
                foreach (var t in calcTables)
                    AppendStyled($"  • {t}\n", itemFont, textColor);
            }

            if (dataTables.Length > 0)
            {
                if (calcTables.Length > 0)
                    AppendStyled("\n", itemFont, textColor);

                AppendStyled($"Needs data load ({dataTables.Length}):\n", sectionFont, dataAccent);
                foreach (var t in dataTables)
                    AppendStyled($"  • {t}\n", itemFont, textColor);
            }

            rtbTables.SelectionStart = 0;
            rtbTables.SelectionLength = 0;
        }

        private void AppendStyled(string text, Font font, Color color)
        {
            rtbTables.SelectionStart = rtbTables.TextLength;
            rtbTables.SelectionLength = 0;
            rtbTables.SelectionFont = font;
            rtbTables.SelectionColor = color;
            rtbTables.AppendText(text);
        }

        private void LayoutBottomBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(30 * scale));
            var y = (bottomBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            var rightX = bottomBar.Width - bottomBar.Padding.Right;

            var calcDataW = btnCalculateAndData.PreferredWidth();
            btnCalculateAndData.SetBounds(rightX - calcDataW, y, calcDataW, h);
            rightX = btnCalculateAndData.Left - gap;

            var calcOnlyW = btnCalculateOnly.PreferredWidth();
            btnCalculateOnly.SetBounds(rightX - calcOnlyW, y, calcOnlyW, h);
            rightX = btnCalculateOnly.Left - gap;

            var skipW = btnSkip.PreferredWidth();
            btnSkip.SetBounds(rightX - skipW, y, skipW, h);
        }
    }
}
