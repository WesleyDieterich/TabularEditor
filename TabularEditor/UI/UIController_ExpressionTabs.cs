using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Utils;

namespace TabularEditor.UI
{
    public partial class UIController
    {
        private readonly List<ExpressionTab> expressionTabs = new List<ExpressionTab>();
        private readonly FlowLayoutPanel expressionTabStrip = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, WrapContents = false, AutoScroll = true, Visible = false, Height = AppTheme.SubTabBarHeight
        };
        private readonly ContextMenuStrip expressionTabMenu = new ContextMenuStrip();
        private ExpressionTab activeExpressionTab;
        private ExpressionTab expressionMenuTab;

        private void InitializeExpressionTabs()
        {
            UI.ExpressionEditor.Parent.Controls.Add(expressionTabStrip);
            expressionTabStrip.HandleCreated += (sender, args) => AppTheme.ApplyScrollBarTheme(expressionTabStrip);
            expressionTabStrip.SizeChanged += (sender, args) => SizeExpressionTabStrip();
            expressionTabStrip.Paint += (sender, args) =>
            {
                using (var pen = new Pen(AppTheme.DividerColor))
                    args.Graphics.DrawLine(pen, 0, expressionTabStrip.Height - 1, expressionTabStrip.Width - 1, expressionTabStrip.Height - 1);
            };
            UI.FormMain.Disposed += (sender, args) => expressionTabMenu.Dispose();
            var save = expressionTabMenu.Items.Add("Save", null, (sender, args) => SaveExpressionTabs(new[] { expressionMenuTab }));
            var saveAll = expressionTabMenu.Items.Add("Save all", null, (sender, args) => ApplyAllExpressionTabs());
            var rename = expressionTabMenu.Items.Add("Rename…", null, (sender, args) => RenameExpressionTab(expressionMenuTab));
            expressionTabMenu.Items.Add(new ToolStripSeparator());
            expressionTabMenu.Items.Add("Close tab", null, (sender, args) => CloseExpressionTab(expressionMenuTab));
            var closeOthers = expressionTabMenu.Items.Add("Close all other tabs", null, (sender, args) =>
                CloseExpressionTabs(expressionTabs.Where(tab => tab != expressionMenuTab).ToArray(),
                    expressionMenuTab, "Close all other expression tabs?"));
            expressionTabMenu.Items.Add("Close all tabs", null, (sender, args) =>
                CloseExpressionTabs(expressionTabs.ToArray(), null, "Close all expression tabs?"));
            expressionTabMenu.Opening += (sender, args) =>
            {
                var source = expressionTabMenu.SourceControl;
                expressionMenuTab = expressionTabs.FirstOrDefault(tab => source == tab.Header || source?.Parent == tab.Header);
                args.Cancel = expressionMenuTab == null;
                if (args.Cancel) return;
                save.Enabled = expressionMenuTab.IsDirty && !expressionMenuTab.Object.IsRemoved;
                saveAll.Enabled = expressionTabs.Any(tab => tab.IsDirty && !tab.Object.IsRemoved);
                rename.Enabled = CanRenameExpressionTab(expressionMenuTab);
                closeOthers.Enabled = expressionTabs.Count > 1;
            };
        }

        private void ApplyExpressionTabTheme()
        {
            expressionTabStrip.BackColor = AppTheme.SubtleBackColor;
            AppTheme.ApplyScrollBarTheme(expressionTabStrip);
            expressionTabStrip.Invalidate();
            AppTheme.ApplyContextMenu(expressionTabMenu);
            foreach (var tab in expressionTabs) UpdateExpressionTab(tab);
        }

        private ExpressionTab EnsureExpressionTab(IExpressionObject obj)
        {
            var tab = expressionTabs.FirstOrDefault(item => ReferenceEquals(item.Object, obj));
            if (tab == null)
            {
                tab = new ExpressionTab(obj);
                var target = tab;
                tab.Header.ContextMenuStrip = expressionTabMenu;
                tab.Title.ContextMenuStrip = expressionTabMenu;
                tab.DirtyIndicator.ContextMenuStrip = expressionTabMenu;
                tab.Close.ContextMenuStrip = expressionTabMenu;
                tab.Title.Click += (sender, args) => ExpressionEditor_Preview(target.Object);
                tab.DirtyIndicator.Click += (sender, args) => ExpressionEditor_Preview(target.Object);
                tab.Title.DoubleClick += (sender, args) => RenameExpressionTab(target);
                tab.Close.Click += (sender, args) => CloseExpressionTab(target);
                obj.PropertyChanged += ExpressionEditor_Current_PropertyChanged;
                expressionTabs.Add(tab);
                expressionTabStrip.Controls.Add(tab.Header);
                expressionTabStrip.Show();
            }
            return tab;
        }

        private void OpenExpressionTab(IExpressionObject obj)
        {
            var tab = EnsureExpressionTab(obj);
            SelectExpressionTab(tab);
        }

        internal void OpenExpressionTabInBackground(IExpressionObject obj)
        {
            if (obj == null) return;
            var tab = EnsureExpressionTab(obj);
            if (activeExpressionTab == null)
            {
                SelectExpressionTab(tab);
            }
            else
            {
                UpdateExpressionTab(tab);
                SizeExpressionTabStrip();
            }
        }

        private void SelectExpressionTab(ExpressionTab tab)
        {
            var previous = activeExpressionTab;
            if (previous != tab)
            {
                FlushActiveExpressionDraft();
                LoadExpressionTab(tab);
                if (previous != null) UpdateExpressionTab(previous);
            }
            if (tab != null)
            {
                UpdateExpressionTab(tab);
                SizeExpressionTabStrip();
                expressionTabStrip.ScrollControlIntoView(tab.Header);
            }
        }

        private void UpdateExpressionTab(ExpressionTab tab)
        {
            var selected = tab == activeExpressionTab;
            tab.Header.Tag = selected;
            tab.Header.BackColor = DaxQueryTabs.TabBackColor(selected);
            tab.Title.Text = tab.Name;
            tab.Title.AccessibleName = tab.Name;
            DaxQueryTabs.StyleButton(tab.Title, selected);
            DaxQueryTabs.StyleButton(tab.Close, selected);
            DaxQueryTabs.StyleDirtyIndicator(tab.DirtyIndicator, selected);
            var wasVisible = tab.DirtyIndicator.Visible;
            tab.DirtyIndicator.Visible = tab.IsDirty;
            tab.Header.Invalidate();
            if (tab.DirtyIndicator.Visible != wasVisible) SizeExpressionTabStrip();
        }

        private void SizeExpressionTabStrip()
        {
            if (expressionTabStrip.Width < 1) return;
            var baseHeight = (int)Math.Round(AppTheme.SubTabBarHeight * expressionTabStrip.DeviceDpi / 96.0);
            var overflow = expressionTabs.Sum(tab => tab.Header.Width + tab.Header.Margin.Horizontal) > expressionTabStrip.Width;
            expressionTabStrip.Height = Math.Max(AppTheme.SubTabBarHeight, baseHeight) + (overflow ? SystemInformation.HorizontalScrollBarHeight : 0);
        }

        private bool CanRenameExpressionTab(ExpressionTab tab) =>
            !tab.Object.IsRemoved && Handler.PowerBIGovernance.AllowEditProperty(tab.Object.ObjectType, nameof(ITabularNamedObject.Name));

        private void RenameExpressionTab(ExpressionTab tab)
        {
            if (!CanRenameExpressionTab(tab)) return;
            var name = DaxQueryTabs.PromptForName(UI.FormMain, "Rename " + tab.Object.ObjectType, tab.Name);
            if (name == null) return;
            tab.NewName = name == tab.Object.Name ? null : name;
            UpdateExpressionTab(tab);
            SizeExpressionTabStrip();
        }

        /// <returns>False when the drafts could not be applied (an error was shown).</returns>
        private bool SaveExpressionTabs(ExpressionTab[] candidates)
        {
            FlushActiveExpressionDraft();
            var pending = candidates.Where(tab => tab.IsDirty).ToArray();
            if (pending.Length == 0) return true;

            try
            {
                foreach (var tab in pending)
                {
                    if (tab.Object.IsRemoved)
                        throw new InvalidOperationException($"“{tab.Name}” no longer exists in the model.");
                    foreach (var property in tab.Drafts.Keys)
                        if (!Handler.PowerBIGovernance.AllowEditProperty(tab.Object.ObjectType, GetProperty(tab.Object, property)))
                            throw new InvalidOperationException($"The expression for “{tab.Name}” is read-only.");
                    if (tab.NewName != null && !Handler.PowerBIGovernance.AllowEditProperty(
                        tab.Object.ObjectType, nameof(ITabularNamedObject.Name)))
                        throw new InvalidOperationException($"“{tab.Name}” cannot be renamed.");
                }

                Handler.BeginUpdate("Save expressions");
                var saved = false;
                try
                {
                    foreach (var tab in pending)
                        foreach (var draft in tab.Drafts)
                            WriteExpression(tab.Object, draft.Key, draft.Value);

                    // Renames use the dependency tree before this batch ends.
                    if (Handler.Settings.AutoFixup && pending.Any(tab => tab.NewName != null))
                        foreach (var tab in pending.Where(tab => tab.Drafts.Count != 0))
                            if (tab.Object is IDaxDependantObject expression)
                                FormulaFixup.BuildDependencyTree(expression, force: true);

                    foreach (var tab in pending)
                        if (tab.NewName != null) tab.Object.Name = tab.NewName;
                    saved = true;
                }
                finally { Handler.EndUpdate(rollback: !saved); }
            }
            catch (Exception error)
            {
                AppMessageBox.Show(UI.FormMain, error.Message, "Save expressions failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            foreach (var tab in pending)
            {
                tab.Drafts.Clear();
                tab.HasPendingEdit = false;
                tab.NewName = null;
                UpdateExpressionTab(tab);
            }
            ExpressionEditor_IsEditing = activeExpressionTab?.IsDirty == true;
            if (pending.Contains(activeExpressionTab)) ExpressionEditor_SetText();
            SizeExpressionTabStrip();
            UI.StatusLabel.Text = "Expressions applied to the model.";
            return true;
        }

        /// <summary>
        /// Applies the drafts of every expression tab whose object still exists. Tabs of deleted objects are
        /// skipped so one stale tab cannot block the rest.
        /// </summary>
        /// <returns>False when the drafts could not be applied (an error was shown).</returns>
        internal bool ApplyAllExpressionTabs() =>
            SaveExpressionTabs(expressionTabs.Where(tab => !tab.Object.IsRemoved).ToArray());

        /// <summary>Expression tabs with edits that a model save would leave out.</summary>
        internal int UnappliedExpressionTabCount
        {
            get
            {
                FlushActiveExpressionDraft();
                return expressionTabs.Count(tab => tab.IsDirty && !tab.Object.IsRemoved);
            }
        }

        internal sealed class PendingDraftInfo
        {
            public string ObjectName { get; set; }
            public string ObjectType { get; set; }
            public string TableName { get; set; }
            public string PropertyName { get; set; }
            public string OldValue { get; set; }
            public string NewValue { get; set; }
            public string Details { get; set; }
        }

        internal List<PendingDraftInfo> GetUnappliedExpressionDrafts()
        {
            FlushActiveExpressionDraft();
            var list = new List<PendingDraftInfo>();
            foreach (var tab in expressionTabs)
            {
                if (!tab.IsDirty || tab.Object == null || tab.Object.IsRemoved) continue;
                var tblName = (tab.Object as ITabularTableObject)?.Table?.Name;
                var objName = !string.IsNullOrEmpty(tblName) && !string.Equals(tblName, tab.Name, StringComparison.OrdinalIgnoreCase)
                    ? $"{tblName}[{tab.Name}]"
                    : tab.Name;
                var objType = (tab.Object as TabularNamedObject)?.ObjectTypeName ?? tab.Object.GetType().Name;

                if (tab.Drafts.Count > 0)
                {
                    foreach (var kv in tab.Drafts)
                    {
                        var propName = kv.Key.ToString();
                        string currentVal = string.Empty;
                        try
                        {
                            currentVal = (tab.Object as IDaxDependantObject)?.GetDAX(kv.Key) ?? tab.Object.Expression ?? string.Empty;
                        }
                        catch { currentVal = tab.Object.Expression ?? string.Empty; }

                        list.Add(new PendingDraftInfo
                        {
                            ObjectName = objName,
                            ObjectType = objType,
                            TableName = tblName ?? string.Empty,
                            PropertyName = propName,
                            OldValue = currentVal,
                            NewValue = kv.Value ?? string.Empty,
                            Details = $"Unapplied {propName} edit in Expression Editor tab"
                        });
                    }
                }
                else
                {
                    list.Add(new PendingDraftInfo
                    {
                        ObjectName = objName,
                        ObjectType = objType,
                        TableName = tblName ?? string.Empty,
                        PropertyName = tab.NewName != null ? "Name" : tab.Property.ToString(),
                        OldValue = tab.NewName != null ? tab.Object.Name : (tab.Object.Expression ?? string.Empty),
                        NewValue = tab.NewName ?? (tab.Object.Expression ?? string.Empty),
                        Details = tab.NewName != null
                            ? $"Pending rename in Expression Editor tab ({tab.Object.Name} → {tab.NewName})"
                            : "Unapplied edit in Expression Editor tab"
                    });
                }
            }
            return list;
        }

        internal void ReloadOpenExpressionTabsFromModel()
        {
            foreach (var tab in expressionTabs.ToList())
            {
                var oldObj = tab.Object;
                var freshObj = ResolveFreshExpressionObject(oldObj);
                if (freshObj == null || freshObj.IsRemoved)
                {
                    if (oldObj != null) oldObj.PropertyChanged -= ExpressionEditor_Current_PropertyChanged;
                    expressionTabs.Remove(tab);
                    tab.Header.Dispose();
                    continue;
                }
                if (!ReferenceEquals(oldObj, freshObj))
                {
                    if (oldObj != null) oldObj.PropertyChanged -= ExpressionEditor_Current_PropertyChanged;
                    tab.Object = freshObj;
                    freshObj.PropertyChanged += ExpressionEditor_Current_PropertyChanged;
                }
                tab.NewName = null;
                tab.HasPendingEdit = false;
                tab.Drafts.Clear();
                tab.DirtyIndicator.Visible = false;
                tab.Title.Text = tab.Name;
            }
            if (activeExpressionTab != null && !expressionTabs.Contains(activeExpressionTab))
                activeExpressionTab = expressionTabs.FirstOrDefault();
            expressionTabStrip.Visible = expressionTabs.Count != 0;
            ExpressionEditor_IsEditing = false;
            LoadExpressionTab(activeExpressionTab);
            foreach (var tab in expressionTabs) UpdateExpressionTab(tab);
            SizeExpressionTabStrip();
        }

        private IExpressionObject ResolveFreshExpressionObject(IExpressionObject oldObj)
        {
            if (oldObj == null || Handler?.Model == null) return null;
            var model = Handler.Model;

            if (oldObj is Measure oldM)
            {
                var table = model.Tables.FirstOrDefault(t => string.Equals(t.Name, oldM.Table?.Name, StringComparison.OrdinalIgnoreCase));
                return table?.Measures.FirstOrDefault(m => string.Equals(m.Name, oldM.Name, StringComparison.OrdinalIgnoreCase))
                    ?? model.AllMeasures.FirstOrDefault(m => string.Equals(m.Name, oldM.Name, StringComparison.OrdinalIgnoreCase));
            }
            if (oldObj is CalculatedColumn oldCc)
            {
                var table = model.Tables.FirstOrDefault(t => string.Equals(t.Name, oldCc.Table?.Name, StringComparison.OrdinalIgnoreCase));
                return table?.Columns.OfType<CalculatedColumn>().FirstOrDefault(c => string.Equals(c.Name, oldCc.Name, StringComparison.OrdinalIgnoreCase));
            }
            if (oldObj is CalculationItem oldCi)
            {
                var cg = model.Tables.OfType<CalculationGroupTable>().FirstOrDefault(t => string.Equals(t.Name, oldCi.CalculationGroupTable?.Name, StringComparison.OrdinalIgnoreCase));
                return cg?.CalculationItems.FirstOrDefault(i => string.Equals(i.Name, oldCi.Name, StringComparison.OrdinalIgnoreCase));
            }
            if (oldObj is Partition oldP)
            {
                var table = model.Tables.FirstOrDefault(t => string.Equals(t.Name, oldP.Table?.Name, StringComparison.OrdinalIgnoreCase));
                return table?.Partitions.FirstOrDefault(p => string.Equals(p.Name, oldP.Name, StringComparison.OrdinalIgnoreCase));
            }
            if (oldObj is Table oldT)
            {
                return model.Tables.FirstOrDefault(t => string.Equals(t.Name, oldT.Name, StringComparison.OrdinalIgnoreCase)) as IExpressionObject;
            }
            if (oldObj is NamedExpression oldExpr)
            {
                return model.Expressions.FirstOrDefault(e => string.Equals(e.Name, oldExpr.Name, StringComparison.OrdinalIgnoreCase));
            }
            if (oldObj is Function oldFn)
            {
                return model.Functions.FirstOrDefault(f => string.Equals(f.Name, oldFn.Name, StringComparison.OrdinalIgnoreCase));
            }
            return oldObj.IsRemoved ? null : oldObj;
        }

        internal void CloseActiveExpressionTab()
        {
            if (activeExpressionTab != null) CloseExpressionTab(activeExpressionTab);
        }

        private void CloseExpressionTab(ExpressionTab tab)
        {
            if (tab == activeExpressionTab) FlushActiveExpressionDraft();
            if (tab.IsDirty && AppMessageBox.Show(UI.FormMain, $"Close “{tab.Name}” without saving?",
                "Close expression", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            var index = expressionTabs.IndexOf(tab);
            var keep = tab == activeExpressionTab
                ? expressionTabs.Skip(index + 1).FirstOrDefault() ?? expressionTabs.Take(index).LastOrDefault()
                : activeExpressionTab;
            RemoveExpressionTabs(new[] { tab }, keep);
        }

        private void CloseExpressionTabs(ExpressionTab[] closing, ExpressionTab keep, string prompt)
        {
            FlushActiveExpressionDraft();
            if (closing.Length == 0) return;
            if (closing.Any(tab => tab.IsDirty)) prompt += "\r\n\r\nUnsaved changes will be lost.";
            if (AppMessageBox.Show(UI.FormMain, prompt, "Close expressions", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                RemoveExpressionTabs(closing, keep);
        }

        private void RemoveExpressionTabs(ExpressionTab[] closing, ExpressionTab keep)
        {
            SelectExpressionTab(keep);
            foreach (var tab in closing)
            {
                tab.Object.PropertyChanged -= ExpressionEditor_Current_PropertyChanged;
                expressionTabs.Remove(tab);
                tab.Header.Dispose();
            }
            expressionTabStrip.Visible = expressionTabs.Count != 0;
            SizeExpressionTabStrip();
        }

        private void ResetExpressionTabs()
        {
            RemoveExpressionTabs(expressionTabs.ToArray(), null);
            // The editor starts empty even when no expression was opened in the previous model.
            LoadExpressionTab(null);
        }

        internal bool CancelDiscardingExpressionDrafts()
        {
            FlushActiveExpressionDraft();
            return expressionTabs.Any(tab => tab.IsDirty) &&
                AppMessageBox.Show(UI.FormMain, "Continue without saving the changes in your expression tabs?",
                    "Unsaved expressions", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) == DialogResult.Cancel;
        }

        private sealed class ExpressionTab
        {
            public IExpressionObject Object { get; set; }
            public FlowLayoutPanel Header { get; } = DaxQueryTabs.CreateTabHeader();
            public Button Title { get; }
            public Label DirtyIndicator { get; } = DaxQueryTabs.CreateDirtyIndicator();
            public Button Close { get; } = DaxQueryTabs.HeaderButton("×", "Close expression");
            public DAXProperty Property { get; set; }
            public string NewName { get; set; }
            public Dictionary<DAXProperty, string> Drafts { get; } = new Dictionary<DAXProperty, string>();
            public bool HasPendingEdit { get; set; }
            public string Name => NewName ?? Object.Name;
            public bool IsDirty => NewName != null || HasPendingEdit || Drafts.Count != 0;

            public ExpressionTab(IExpressionObject obj)
            {
                Object = obj;
                Property = (obj as IDaxDependantObject)?.GetDefaultDAXProperty() ?? DAXProperty.Expression;
                Title = DaxQueryTabs.CreateTabTitle(obj.Name);
                Title.FlatAppearance.BorderSize = 0;
                Close.FlatAppearance.BorderSize = 0;
                Header.Controls.Add(Title);
                Header.Controls.Add(DirtyIndicator);
                Header.Controls.Add(Close);
            }
        }
    }
}
