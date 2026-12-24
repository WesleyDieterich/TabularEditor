using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.Extensions;

namespace TabularEditor.UI.Dialogs
{
    internal sealed class DeleteImpactItem
    {
        public ITabularNamedObject Target { get; }
        public string Name { get; }
        public string ObjectKind { get; }
        public string ParentName { get; }
        public string Reason { get; }
        public bool CanDelete { get; }

        public DeleteImpactItem(
            ITabularNamedObject target,
            string name,
            string objectKind,
            string parentName,
            string reason,
            bool canDelete)
        {
            Target = target;
            Name = name ?? string.Empty;
            ObjectKind = objectKind ?? string.Empty;
            ParentName = parentName ?? string.Empty;
            Reason = reason ?? string.Empty;
            CanDelete = canDelete;
        }
    }

    internal static class DeleteImpactAnalyzer
    {
        public static List<DeleteImpactItem> Analyze(Model model, IEnumerable<ITabularNamedObject> targets)
        {
            var results = new List<DeleteImpactItem>();
            if (model == null || targets == null) return results;

            var initialTargets = targets.Where(t => t != null && !t.IsRemoved).Distinct().ToList();
            if (initialTargets.Count == 0) return results;

            // Expand target set with child objects that will automatically be deleted along with their parent
            // (so deleting a table does not report its own columns/measures as "external affected objects").
            var effectiveDeleted = new HashSet<ITabularNamedObject>(initialTargets);
            foreach (var t in initialTargets)
                AddOwnedChildren(t, effectiveDeleted);

            var reasonsByKey = new Dictionary<string, (ITabularNamedObject Target, string Name, string Kind, string Parent, bool CanDelete, List<string> Reasons)>(StringComparer.OrdinalIgnoreCase);

            void Record(ITabularNamedObject target, string keyOverride, string name, string kind, string parent, bool canDelete, string reason)
            {
                if (target != null && effectiveDeleted.Contains(target)) return;
                var key = keyOverride ?? $"{kind}|{parent}|{name}";
                if (!reasonsByKey.TryGetValue(key, out var entry))
                {
                    entry = (target, name, kind, parent, canDelete, new List<string>());
                    reasonsByKey[key] = entry;
                }
                if (!string.IsNullOrWhiteSpace(reason) && !entry.Reasons.Contains(reason, StringComparer.OrdinalIgnoreCase))
                    entry.Reasons.Add(reason);
            }

            // 1. Relationships referencing any deleted table or column
            foreach (var rel in model.Relationships.OfType<SingleColumnRelationship>())
            {
                if (effectiveDeleted.Contains(rel)) continue;
                var fromDeleted = (rel.FromTable != null && effectiveDeleted.Contains(rel.FromTable)) ||
                                  (rel.FromColumn != null && effectiveDeleted.Contains(rel.FromColumn));
                var toDeleted = (rel.ToTable != null && effectiveDeleted.Contains(rel.ToTable)) ||
                                (rel.ToColumn != null && effectiveDeleted.Contains(rel.ToColumn));
                if (!fromDeleted && !toDeleted) continue;

                var otherSide = fromDeleted
                    ? (rel.ToColumn?.DaxObjectFullName ?? rel.ToTable?.Name ?? string.Empty)
                    : (rel.FromColumn?.DaxObjectFullName ?? rel.FromTable?.Name ?? string.Empty);
                var deletedSide = fromDeleted
                    ? (rel.FromColumn?.DaxObjectFullName ?? rel.FromTable?.Name ?? string.Empty)
                    : (rel.ToColumn?.DaxObjectFullName ?? rel.ToTable?.Name ?? string.Empty);

                Record(
                    rel,
                    "REL|" + rel.MetadataIndex + "|" + rel.Name,
                    $"{rel.FromColumn?.DaxObjectFullName ?? rel.FromTable?.Name} → {rel.ToColumn?.DaxObjectFullName ?? rel.ToTable?.Name}",
                    "Relationship",
                    rel.FromTable?.Name ?? string.Empty,
                    rel.CanDelete(),
                    $"Uses deleted {deletedSide} (connected to {otherSide})");
            }

            // 2. DAX dependents (direct & transitive) of every deleted IDaxObject (including deleted table children)
            foreach (var deletedObj in effectiveDeleted.OfType<IDaxObject>().ToList())
            {
                if (deletedObj.ReferencedBy == null || deletedObj.ReferencedBy.Count == 0) continue;

                var directSet = new HashSet<IDaxDependantObject>(deletedObj.ReferencedBy);
                IEnumerable<IDaxDependantObject> allDependents;
                try
                {
                    allDependents = deletedObj.ReferencedBy.Deep();
                }
                catch
                {
                    allDependents = deletedObj.ReferencedBy;
                }

                var refLabel = deletedObj.DaxObjectFullName;
                if (string.IsNullOrWhiteSpace(refLabel))
                    refLabel = (deletedObj as ITabularNamedObject)?.Name ?? "deleted object";

                foreach (var dep in allDependents)
                {
                    if (dep == null) continue;
                    var isDirect = directSet.Contains(dep);
                    var prefix = isDirect ? "DAX references" : "Transitively depends on";

                    if (dep is TablePermission perm)
                    {
                        var permTable = perm.Table;
                        if (permTable != null && effectiveDeleted.Contains(permTable)) continue;
                        var roleName = perm.Role?.Name ?? "Role";
                        Record(
                            perm,
                            $"RLS|{roleName}|{permTable?.Name}",
                            $"{roleName} ({permTable?.Name})",
                            "RLS Filter",
                            permTable?.Name ?? string.Empty,
                            canDelete: perm.CanDelete(),
                            reason: $"{prefix} {refLabel}");
                        continue;
                    }

                    if (dep is ITabularNamedObject depNamed)
                    {
                        if (effectiveDeleted.Contains(depNamed)) continue;
                        if (depNamed is ITabularTableObject tableObj && tableObj.Table != null && effectiveDeleted.Contains(tableObj.Table))
                            continue;

                        var kind = GetObjectKind(depNamed);
                        var parent = (depNamed as ITabularTableObject)?.Table?.Name ?? string.Empty;
                        Record(
                            depNamed,
                            null,
                            depNamed.Name,
                            kind,
                            parent,
                            depNamed.CanDelete(),
                            $"{prefix} {refLabel}");
                    }
                }
            }

            // 3. SortByColumn references outside the deleted set
            foreach (var col in model.AllColumns)
            {
                if (effectiveDeleted.Contains(col) || (col.Table != null && effectiveDeleted.Contains(col.Table)))
                    continue;
                if (col.SortByColumn != null && effectiveDeleted.Contains(col.SortByColumn))
                {
                    Record(
                        col,
                        null,
                        col.Name,
                        GetObjectKind(col),
                        col.Table?.Name ?? string.Empty,
                        col.CanDelete(),
                        $"Sorted by deleted column {col.SortByColumn.DaxObjectFullName}");
                }
            }

            // 4. Hierarchy levels using a deleted column outside the deleted set
            foreach (var hier in model.AllHierarchies)
            {
                if (effectiveDeleted.Contains(hier) || (hier.Table != null && effectiveDeleted.Contains(hier.Table)))
                    continue;
                foreach (var level in hier.Levels)
                {
                    if (level.Column != null && effectiveDeleted.Contains(level.Column))
                    {
                        Record(
                            hier,
                            null,
                            hier.Name,
                            "Hierarchy",
                            hier.Table?.Name ?? string.Empty,
                            hier.CanDelete(),
                            $"Level \"{level.Name}\" uses deleted column {level.Column.DaxObjectFullName}");
                    }
                }
            }

            // 5. Shared Expressions referenced in M or Direct Lake Entity partitions of surviving tables
            var deletedExpressions = effectiveDeleted.OfType<NamedExpression>().ToList();
            if (deletedExpressions.Count > 0)
            {
                foreach (var table in model.Tables)
                {
                    if (effectiveDeleted.Contains(table)) continue;
                    foreach (var part in table.Partitions)
                    {
                        if (part is EntityPartition entityPart && entityPart.ExpressionSource != null &&
                            deletedExpressions.Contains(entityPart.ExpressionSource))
                        {
                            Record(
                                table,
                                null,
                                table.Name,
                                "Table",
                                string.Empty,
                                table.CanDelete(),
                                $"Direct Lake partition \"{part.Name}\" uses expression source '{entityPart.ExpressionSource.Name}'");
                            continue;
                        }

                        if (part is MPartition mPart && !string.IsNullOrWhiteSpace(mPart.Expression))
                        {
                            foreach (var shared in deletedExpressions)
                            {
                                if (string.IsNullOrWhiteSpace(shared.Name)) continue;
                                if (ContainsIdentifier(mPart.Expression, shared.Name))
                                {
                                    Record(
                                        table,
                                        null,
                                        table.Name,
                                        "Table",
                                        string.Empty,
                                        table.CanDelete(),
                                        $"Partition \"{part.Name}\" references shared expression '{shared.Name}'");
                                }
                            }
                        }
                    }
                }
            }

            // 6. Data Sources used by surviving partitions
            var deletedSources = new HashSet<DataSource>(effectiveDeleted.OfType<DataSource>());
            if (deletedSources.Count > 0)
            {
                foreach (var table in model.Tables)
                {
                    if (effectiveDeleted.Contains(table)) continue;
                    foreach (var part in table.Partitions)
                    {
                        if (part.DataSource != null && deletedSources.Contains(part.DataSource))
                        {
                            Record(
                                table,
                                null,
                                table.Name,
                                "Table",
                                string.Empty,
                                table.CanDelete(),
                                $"Partition \"{part.Name}\" uses data source '{part.DataSource.Name}'");
                        }
                    }
                }
            }

            // 7. RLS / OLS TablePermissions defined directly on a deleted table
            foreach (var role in model.Roles)
            {
                if (effectiveDeleted.Contains(role)) continue;
                foreach (var table in effectiveDeleted.OfType<Table>())
                {
                    var perm = role.TablePermissions.FirstOrDefault(tp => tp.Table == table);
                    if (perm != null && !perm.NoEffect)
                    {
                        Record(
                            perm,
                            $"RLS_ON|{role.Name}|{table.Name}",
                            $"{role.Name} ({table.Name})",
                            "RLS / OLS Rule",
                            table.Name,
                            canDelete: perm.CanDelete(),
                            reason: $"Role '{role.Name}' defines RLS/OLS permissions on deleted table '{table.Name}'");
                    }
                }
            }

            // 8. Variations referencing deleted columns, hierarchies, or relationships
            foreach (var col in model.AllColumns)
            {
                if (effectiveDeleted.Contains(col) || (col.Table != null && effectiveDeleted.Contains(col.Table)))
                    continue;
                foreach (var v in col.Variations)
                {
                    if (effectiveDeleted.Contains(v)) continue;
                    var affected = (v.DefaultColumn != null && effectiveDeleted.Contains(v.DefaultColumn)) ||
                                   (v.DefaultHierarchy != null && effectiveDeleted.Contains(v.DefaultHierarchy)) ||
                                   (v.Relationship != null && effectiveDeleted.Contains(v.Relationship));
                    if (!affected) continue;

                    Record(
                        v,
                        null,
                        v.Name,
                        "Variation",
                        col.DaxObjectFullName,
                        v.CanDelete(),
                        $"Variation on {col.DaxObjectFullName} uses deleted object");
                }
            }

            // 9. DAX USERELATIONSHIP(...) dependents when deleting a relationship directly
            foreach (var rel in effectiveDeleted.OfType<SingleColumnRelationship>())
            {
                if (rel.FromColumn == null || rel.ToColumn == null) continue;
                var candidates = new HashSet<IDaxDependantObject>();
                if (rel.FromColumn.ReferencedBy != null)
                    foreach (var d in rel.FromColumn.ReferencedBy) candidates.Add(d);
                if (rel.ToColumn.ReferencedBy != null)
                    foreach (var d in rel.ToColumn.ReferencedBy) candidates.Add(d);

                foreach (var dep in candidates)
                {
                    var expr = (dep as IExpressionObject)?.Expression;
                    if (string.IsNullOrWhiteSpace(expr) ||
                        expr.IndexOf("USERELATIONSHIP", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    var usesBoth = dep.DependsOn != null &&
                                   dep.DependsOn.ContainsKey(rel.FromColumn) &&
                                   dep.DependsOn.ContainsKey(rel.ToColumn);
                    if (!usesBoth) continue;

                    if (dep is ITabularNamedObject depNamed && !effectiveDeleted.Contains(depNamed))
                    {
                        Record(
                            depNamed,
                            null,
                            depNamed.Name,
                            GetObjectKind(depNamed),
                            (depNamed as ITabularTableObject)?.Table?.Name ?? string.Empty,
                            depNamed.CanDelete(),
                            $"DAX USERELATIONSHIP references deleted relationship ({rel.FromColumn.DaxObjectFullName} → {rel.ToColumn.DaxObjectFullName})");
                    }
                }
            }

            foreach (var entry in reasonsByKey.Values)
            {
                var summary = entry.Reasons.Count <= 2
                    ? string.Join("; ", entry.Reasons)
                    : $"{entry.Reasons[0]}; {entry.Reasons[1]} (+{entry.Reasons.Count - 2} more)";

                results.Add(new DeleteImpactItem(
                    entry.Target,
                    entry.Name,
                    entry.Kind,
                    entry.Parent,
                    summary,
                    entry.CanDelete));
            }

            results.Sort((a, b) =>
            {
                var kCmp = StringComparer.OrdinalIgnoreCase.Compare(a.ObjectKind, b.ObjectKind);
                if (kCmp != 0) return kCmp;
                var pCmp = StringComparer.OrdinalIgnoreCase.Compare(a.ParentName, b.ParentName);
                if (pCmp != 0) return pCmp;
                return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            });

            return results;
        }

        public static void ExecuteDeleteWithExtras(
            TabularModelHandler handler,
            IEnumerable<ITabularNamedObject> primaryTargets,
            IEnumerable<ITabularNamedObject> additionalTargets,
            string undoDescription)
        {
            if (handler == null) return;
            var allToDelete = new List<ITabularNamedObject>();
            var seen = new HashSet<ITabularNamedObject>();

            if (primaryTargets != null)
            {
                foreach (var obj in primaryTargets)
                {
                    if (obj != null && !obj.IsRemoved && seen.Add(obj))
                        allToDelete.Add(obj);
                }
            }
            if (additionalTargets != null)
            {
                foreach (var obj in additionalTargets)
                {
                    if (obj != null && !obj.IsRemoved && seen.Add(obj))
                        allToDelete.Add(obj);
                }
            }

            if (allToDelete.Count == 0) return;

            // Delete leaf/dependent objects (RLS permissions, relationships, variations, levels, measures, columns)
            // BEFORE root/parent objects (tables, data sources, shared expressions) so Undo restores parents first.
            allToDelete.Sort((a, b) => GetDeletePriority(a).CompareTo(GetDeletePriority(b)));

            handler.BeginUpdate(string.IsNullOrWhiteSpace(undoDescription) ? "delete objects" : undoDescription);
            try
            {
                foreach (var obj in allToDelete)
                {
                    if (obj.IsRemoved) continue;
                    if (!obj.CanDelete()) continue;
                    obj.Delete();
                }
            }
            finally
            {
                handler.EndUpdate();
            }
        }

        private static int GetDeletePriority(ITabularNamedObject obj)
        {
            if (obj is TablePermission) return 0;
            if (obj is Variation) return 1;
            if (obj is Relationship) return 2;
            if (obj is Level) return 3;
            if (obj is Hierarchy) return 4;
            if (obj is CalculationItem) return 5;
            if (obj is Measure || obj is Column || obj is Function) return 6;
            if (obj is Partition) return 7;
            if (obj is Table) return 8;
            return 9; // DataSource, NamedExpression, Role, etc.
        }

        private static void AddOwnedChildren(ITabularNamedObject obj, HashSet<ITabularNamedObject> set)
        {
            if (obj is Table table)
            {
                foreach (var c in table.Columns) set.Add(c);
                foreach (var m in table.Measures) set.Add(m);
                foreach (var h in table.Hierarchies)
                {
                    set.Add(h);
                    foreach (var l in h.Levels) set.Add(l);
                }
                foreach (var p in table.Partitions) set.Add(p);
                if (table is CalculationGroupTable cg)
                {
                    foreach (var ci in cg.CalculationItems) set.Add(ci);
                }
            }
            else if (obj is Hierarchy hier)
            {
                foreach (var l in hier.Levels) set.Add(l);
            }
        }

        private static string GetObjectKind(ITabularNamedObject obj)
        {
            if (obj is Measure) return "Measure";
            if (obj is CalculatedColumn) return "Calculated Column";
            if (obj is Column) return "Column";
            if (obj is CalculationGroupTable) return "Calculation Group";
            if (obj is CalculatedTable) return "Calculated Table";
            if (obj is Table) return "Table";
            if (obj is CalculationItem) return "Calculation Item";
            if (obj is Hierarchy) return "Hierarchy";
            if (obj is SingleColumnRelationship) return "Relationship";
            if (obj is Function) return "Function";
            if (obj is NamedExpression) return "Shared Expression";
            return obj?.ObjectType.ToString() ?? "Object";
        }

        private static bool ContainsIdentifier(string expression, string identifier)
        {
            if (string.IsNullOrWhiteSpace(expression) || string.IsNullOrWhiteSpace(identifier))
                return false;
            var quoted = "#\"" + identifier + "\"";
            if (expression.IndexOf(quoted, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            var pattern = @"(?<![\w])" + Regex.Escape(identifier) + @"(?![\w])";
            return Regex.IsMatch(expression, pattern, RegexOptions.IgnoreCase);
        }
    }

    internal sealed class DeleteImpactDialog : Form
    {
        private readonly int primaryCount;
        private readonly DataGridView impactGrid;
        private readonly ModernButton btnSelectAll;
        private readonly ModernButton btnClear;
        private readonly ModernButton btnCancel;
        private readonly ModernButton btnDeleteOnlySelected;
        private readonly ModernButton btnDeleteWithChecked;
        private readonly Panel footerPanel;
        private Font gridHeaderFont;

        public List<ITabularNamedObject> AdditionalObjectsToDelete { get; } = new List<ITabularNamedObject>();

        public DeleteImpactDialog(
            string selectionSummary,
            int primaryDeleteCount,
            List<DeleteImpactItem> impacts,
            string extraWarning = null)
        {
            primaryCount = primaryDeleteCount;

            Text = "Confirm Deletion — Affected Objects";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(820, 480);
            MinimumSize = new Size(640, 360);
            MaximizeBox = true;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;

            var lblHeader = new Label
            {
                Text = $"Deleting {selectionSummary} will affect {impacts.Count:N0} other object{(impacts.Count == 1 ? "" : "s")} in the model:",
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(0, 0, 0, 6),
                Font = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 10f)
            };

            var noteLines = new List<string>();
            if (!string.IsNullOrWhiteSpace(extraWarning))
                noteLines.Add(extraWarning.Trim());
            noteLines.Add("You can optionally check affected objects below to delete them together in a single undoable action (Ctrl+Z).");

            var lblNote = new Label
            {
                Text = string.Join(Environment.NewLine, noteLines),
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(8, 6, 8, 8)
            };

            impactGrid = new QueryResultGrid
            {
                Dock = DockStyle.Fill,
                ReadOnly = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                MultiSelect = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                AllowUserToResizeRows = false,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
                BorderStyle = BorderStyle.None
            };

            var checkCol = new DataGridViewCheckBoxColumn
            {
                Name = "Include",
                HeaderText = "",
                Width = 34,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                ReadOnly = false
            };
            impactGrid.Columns.Add(checkCol);
            impactGrid.Columns.Add("Object", "Affected Object");
            impactGrid.Columns.Add("Type", "Type");
            impactGrid.Columns.Add("Parent", "Table / Parent");
            impactGrid.Columns.Add("Impact", "Impact / Reason");
            for (var i = 0; i < impactGrid.Columns.Count; i++)
            {
                impactGrid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
                if (i > 0) impactGrid.Columns[i].ReadOnly = true;
            }

            foreach (var item in impacts)
            {
                var idx = impactGrid.Rows.Add(false, item.Name, item.ObjectKind, item.ParentName, item.Reason);
                var row = impactGrid.Rows[idx];
                row.Tag = item;
                if (!item.CanDelete)
                    row.Cells[0].ReadOnly = true;
            }

            impactGrid.CellContentClick += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == 0)
                {
                    if (impactGrid.Rows[e.RowIndex].Tag is DeleteImpactItem it && !it.CanDelete)
                        return;
                    impactGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
            impactGrid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == 0)
                    UpdateButtons();
            };
            impactGrid.SizeChanged += (s, e) => AutoSizeColumns();

            btnSelectAll = new ModernButton("Select All Affected", primary: false);
            btnClear = new ModernButton("Clear", primary: false) { IconKind = IconKind.Clear };
            btnCancel = new ModernButton("Cancel", primary: false);
            btnDeleteOnlySelected = new ModernButton($"Delete Only Selected ({primaryCount})", primary: false) { IconKind = IconKind.Delete };
            btnDeleteWithChecked = new ModernButton($"Delete Selected + Checked ({primaryCount})", primary: true) { Destructive = true, Enabled = false, IconKind = IconKind.Delete };

            btnSelectAll.Click += (s, e) => SetAllDeletableChecked(true);
            btnClear.Click += (s, e) => SetAllDeletableChecked(false);
            btnCancel.Click += (s, e) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            btnDeleteOnlySelected.Click += (s, e) =>
            {
                AdditionalObjectsToDelete.Clear();
                DialogResult = DialogResult.OK;
                Close();
            };
            btnDeleteWithChecked.Click += (s, e) =>
            {
                AdditionalObjectsToDelete.Clear();
                foreach (DataGridViewRow row in impactGrid.Rows)
                {
                    if (Equals(row.Cells[0].Value, true) && row.Tag is DeleteImpactItem item && item.CanDelete && item.Target != null)
                        AdditionalObjectsToDelete.Add(item.Target);
                }
                DialogResult = DialogResult.OK;
                Close();
            };

            var gridBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
            gridBorder.Controls.Add(impactGrid);

            var bodyHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(AppTheme.DialogPadding, AppTheme.DialogSectionSpacing, AppTheme.DialogPadding, 12)
            };
            bodyHost.Controls.Add(gridBorder);
            bodyHost.Controls.Add(lblNote);
            bodyHost.Controls.Add(lblHeader);

            footerPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 54,
                Padding = new Padding(AppTheme.DialogPadding, 0, AppTheme.DialogPadding, 0)
            };
            footerPanel.Controls.AddRange(new Control[]
            {
                btnSelectAll, btnClear, btnCancel, btnDeleteOnlySelected, btnDeleteWithChecked
            });
            footerPanel.Resize += (s, e) => LayoutFooter();

            Controls.Add(bodyHost);
            Controls.Add(footerPanel);

            CancelButton = btnCancel;
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };

            AppTheme.Apply(this);
            BackColor = AppTheme.ElevatedBackColor;
            bodyHost.BackColor = BackColor;
            lblHeader.BackColor = BackColor;
            lblHeader.ForeColor = AppTheme.TextPrimaryColor;
            gridBorder.BackColor = AppTheme.DividerColor;
            lblNote.BackColor = AppTheme.WarningBackColor;
            lblNote.ForeColor = AppTheme.WarningTextColor;
            AppTheme.ApplyDialogFooter(footerPanel);
            btnSelectAll.ApplyTheme();
            btnClear.ApplyTheme();
            btnCancel.ApplyTheme();
            btnDeleteOnlySelected.ApplyTheme();
            btnDeleteWithChecked.ApplyTheme();
            ModernUi.StyleGrid(impactGrid, ref gridHeaderFont, minRowHeight: 26, minHeaderHeight: 28);

            UpdateButtons();
            LayoutFooter();
            Shown += (s, e) => AutoSizeColumns();
            Disposed += (s, e) => gridHeaderFont?.Dispose();
        }

        private void SetAllDeletableChecked(bool isChecked)
        {
            foreach (DataGridViewRow row in impactGrid.Rows)
            {
                if (row.Tag is DeleteImpactItem item && item.CanDelete)
                    row.Cells[0].Value = isChecked;
            }
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            var deletableCount = 0;
            var checkedCount = 0;
            foreach (DataGridViewRow row in impactGrid.Rows)
            {
                if (row.Tag is DeleteImpactItem item && item.CanDelete)
                {
                    deletableCount++;
                    if (Equals(row.Cells[0].Value, true))
                        checkedCount++;
                }
            }

            btnSelectAll.Enabled = deletableCount > 0 && checkedCount < deletableCount;
            btnClear.Enabled = checkedCount > 0;
            btnDeleteWithChecked.Enabled = checkedCount > 0;
            btnDeleteWithChecked.Text = $"Delete Selected + Checked ({primaryCount + checkedCount})";
            LayoutFooter();
        }

        private void LayoutFooter()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(28, (int)Math.Round(AppTheme.InputHeight * scale));
            var y = (footerPanel.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            var x = footerPanel.Padding.Left;
            btnSelectAll.SetBounds(x, y, btnSelectAll.PreferredWidth(), h);
            x = btnSelectAll.Right + gap;
            btnClear.SetBounds(x, y, btnClear.PreferredWidth(), h);

            var withCheckedW = btnDeleteWithChecked.PreferredWidth();
            var onlySelectedW = btnDeleteOnlySelected.PreferredWidth();
            var cancelW = btnCancel.PreferredWidth();

            var rx = footerPanel.Width - footerPanel.Padding.Right - withCheckedW;
            btnDeleteWithChecked.SetBounds(rx, y, withCheckedW, h);
            rx -= gap + onlySelectedW;
            btnDeleteOnlySelected.SetBounds(rx, y, onlySelectedW, h);
            rx -= gap + cancelW;
            btnCancel.SetBounds(rx, y, cancelW, h);
        }

        private void AutoSizeColumns()
        {
            if (impactGrid == null || impactGrid.IsDisposed || impactGrid.Columns.Count == 0) return;

            var scale = DeviceDpi / 96.0;
            var padding = Math.Max(18, (int)Math.Round(22 * scale));
            var minW = Math.Max(60, (int)Math.Round(66 * scale));
            var checkW = Math.Max(32, (int)Math.Round(34 * scale));
            var cellFont = impactGrid.DefaultCellStyle.Font ?? impactGrid.Font;
            var headerFont = impactGrid.ColumnHeadersDefaultCellStyle.Font ?? impactGrid.Font;
            var widths = new int[impactGrid.Columns.Count];

            for (var c = 0; c < impactGrid.Columns.Count; c++)
            {
                if (c == 0)
                {
                    widths[c] = checkW;
                    continue;
                }
                var best = TextRenderer.MeasureText(impactGrid.Columns[c].HeaderText ?? "", headerFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                for (var r = 0; r < Math.Min(impactGrid.Rows.Count, 400); r++)
                {
                    var val = impactGrid.Rows[r].Cells[c].Value?.ToString();
                    if (string.IsNullOrEmpty(val)) continue;
                    var w = TextRenderer.MeasureText(val, cellFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                    if (w > best) best = w;
                }
                var maxCap = c == impactGrid.Columns.Count - 1 ? 520 : 320;
                widths[c] = Math.Max(minW, Math.Min(maxCap, best));
            }

            var available = impactGrid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4;
            var total = widths.Sum();
            if (available > total)
                widths[widths.Length - 1] += available - total;

            for (var c = 0; c < impactGrid.Columns.Count; c++)
                impactGrid.Columns[c].Width = widths[c];
        }
    }
}
