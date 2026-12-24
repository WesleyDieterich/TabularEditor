using Aga.Controls.Tree;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Serialization;
using TabularEditor.TOMWrapper.Utils;
using TabularEditor.UI.Actions;
using TabularEditor.UI.Tree;
using TabularEditor.UIServices;

namespace TabularEditor.UI
{
    public partial class UIController
    {
        TabularNodeTextBox TreeView_NameCol;

        /// <summary>
        /// Raised after the selection in the model tree changes, for views that mirror it.
        /// </summary>
        public event EventHandler SelectionChanged;

        public void Goto(ITabularNamedObject obj) => Goto(obj, focusTree: true);

        /// <summary>
        /// Selects the object in the model tree. With focusTree false, keyboard focus stays where
        /// it is, so a view such as the model diagram can drive the selection.
        /// </summary>
        public void Goto(ITabularNamedObject obj, bool focusTree)
        {
            var node = UI.TreeView.FindNodeByTag(obj);
            if(node == null)
            {
                TreeModel.BeginUpdate();
                var options = TreeModel.Options;

                // Adjust the LogicalTreeOptions based on the object itself. For example, if the object is hidden,
                // make sure the tree displays hidden objects, etc.:
                if ((obj is IHideableObject) && (obj as IHideableObject).IsHidden) options = options | LogicalTreeOptions.ShowHidden;
                if ((obj is Column)) options = options | LogicalTreeOptions.Columns;
                else if ((obj is Measure)) options = options | LogicalTreeOptions.Measures;
                else if ((obj is Hierarchy)) options = options | LogicalTreeOptions.Hierarchies;
                else if ((obj is Table) || (obj is Model)) { /* Do nothing */ }
                else options = options | LogicalTreeOptions.AllObjectTypes;

                TreeModel.Options = options;

                //InternalApplyFilter("");
                UI.FormMain.UpdateTreeUIButtons();
                TreeModel.EndUpdate();
                node = UI.TreeView.FindNodeByTag(obj);
            }

            if (node != null)
            {
                UI.TreeView.EnsureVisible(node);
                UI.TreeView.SelectedNode = node;
                if (focusTree)
                {
                    UI.FormMain.Activate();
                    UI.TreeView.Focus();
                }
            }
        }

        private Stack<IExpressionObject> Back;
        private Stack<IExpressionObject> Forward;

        public bool CanNavigateForward => Forward != null && Forward.Count > 0;
        public bool CanNavigateBack => Back != null && Back.Count > 0;
        private bool IsNavigatingBack = false;

        public void Tree_NavigateForward()
        {
            if (!CanNavigateForward) return;

            while (Forward.Count > 0)
            {
                var nav = Forward.Pop();
                if (nav == null || nav.IsRemoved) continue;

                UI.FormMain.Activate();
                var node = UI.TreeView.FindNodeByTag(nav);
                if (node != null)
                {
                    UI.TreeView.EnsureVisible(node);
                    UI.TreeView.SelectedNode = node;
                    ExpressionEditor_Preview(nav);
                    UI.TreeView.Focus();
                }
                else
                {
                    UI.TreeView.SelectedNode = null;
                    ExpressionEditor_Preview(nav);
                    PropertyGrid_UpdateFromObject(nav);
                    UI.ExpressionEditor.SelectAll();
                    UI.ExpressionEditor.Focus();
                }
                break;
            }
        }

        public void Tree_NavigateBack()
        {
            if (!CanNavigateBack) return;

            IsNavigatingBack = true;
            while (Back.Count > 0)
            {
                var nav = Back.Pop();
                if (nav == null || nav.IsRemoved) continue;

                UI.FormMain.Activate();
                var node = UI.TreeView.FindNodeByTag(nav);
                if (node != null)
                {
                    UI.TreeView.EnsureVisible(node);
                    UI.TreeView.SelectedNode = node;
                    ExpressionEditor_Preview(nav);
                    UI.TreeView.Focus();
                }
                else
                {
                    UI.TreeView.SelectedNode = null;
                    ExpressionEditor_Preview(nav);
                    PropertyGrid_UpdateFromObject(nav);
                    UI.ExpressionEditor.SelectAll();
                    UI.ExpressionEditor.Focus();
                }
                break;
            }
            IsNavigatingBack = false;
        }

        private void Tree_Init()
        {
            FilterMode = (FilterMode)Preferences.Current.View_SearchResults;
            FuzzySearch = Preferences.Current.View_FuzzySearch;
            SearchScope = Preferences.Current.View_SearchScope;

            // Set up custom node controls:
            UI.TreeView.NodeControls.Insert(0, new TreeViewAdvExtension.NodeArrow { ParentColumn = UI.TreeView.Columns[0] });
            UI.TreeView.NodeControls.Insert(1, new TabularIcon { Images = FormMain.Singleton.tabularTreeImages.Images, ParentColumn = UI.TreeView.Columns[0] });
            TreeView_NameCol = new TabularNodeTextBox(this) { DataPropertyName = "LocalName", IncrementalSearchEnabled = true, ParentColumn = UI.TreeView.Columns[0], Trimming = StringTrimming.EllipsisCharacter, EditEnabled = true, EditOnSlowClick = false, UseCompatibleTextRendering = true };
            UI.TreeView.NodeControls.Insert(2, TreeView_NameCol);

            TreeView_NameCol.ChangesApplied += TvName_ChangesApplied;

            // Hook up events:
            UI.TreeView.SelectionChanged += TreeView_SelectionChanged;
            UI.TreeView.DragDrop += TreeView_DragDrop;
            UI.TreeView.ItemDrag += TreeView_ItemDrag;
            UI.TreeView.DragOver += TreeView_DragOver;
            UI.TreeView.DragEnter += TreeView_DragEnter;
            UI.TreeView.Expanded += TreeView_Expanded;
            UI.TreeView.Collapsed += (s, e) => ScheduleAutoSizeTreeColumns();
            UI.TreeView.Leave += TreeView_Leave;
            UI.TreeView.NodeMouseDoubleClick += TreeView_NodeMouseDoubleClick;
            UI.TreeView.KeyDown += TreeView_KeyDown;
            UI.TreeView.BeforeMultiSelect += TreeView_BeforeMultiSelect;
            // Columns may be Ctrl+click-selected across tables and display folders (e.g. for a filter dump measure):
            UI.TreeView.AllowCrossParentSelection = node =>
                node.Tag is Column && UI.TreeView.SelectedNodes.All(n => n.Tag is Column);
            TreeView_NameCol.EditorShowing += TvName_EditorShowing;

            UI.TreeView.DragLeave += TreeView_DragLeave;

            // Set up context menu:
            var menu = new ContextMenuStrip();
            AppTheme.ApplyContextMenu(menu);
            menu.Opening += ContextMenu_Opening;
            UI.TreeView.ContextMenuStrip = menu;
            UI.ToolsMenu.DropDown.Opening += ToolsMenu_Opening;
            UI.ModelMenu.DropDown.Opening += ModelMenu_Opening;
            UI.DynamicMenu.DropDown.Opening += DynamicMenu_Opening;
        }

        private void TreeView_Expanded(object sender, TreeViewAdvEventArgs e)
        {
            if(e.Node.Tag is CalculationGroupTable)
            {
                e.Node.ExpandAll();
            }
            ScheduleAutoSizeTreeColumns();
        }

        private void TvName_EditorShowing(object sender, CancelEventArgs e)
        {
            if(UI.TreeView.SelectedNode != null && UI.TreeView.SelectedNode.Tag is ITabularNamedObject tno)
            {
                e.Cancel = !tno.CanEditName();
            }
        }

        private void TreeView_BeforeMultiSelect(object sender, TreeViewAdvCancelEventArgs e)
        {
            if (e.Node.Tag is LogicalGroup) e.Cancel = true;
        }

        TreeNodeAdv[] draggedNodes = null;

        /// <summary>
        /// The objects being dragged out of the model tree, while a drag is in progress; empty
        /// otherwise. Other drop targets (such as the model diagram) should use this rather than
        /// the drag data, because <see cref="TreeView_DragLeave"/> removes the tree nodes from
        /// the drag data as soon as the mouse leaves the tree.
        /// </summary>
        public IReadOnlyList<ITabularNamedObject> TreeDragObjects { get; private set; } = new ITabularNamedObject[0];

        private void TreeView_DragLeave(object sender, EventArgs e)
        {
            if (Handler == null) return;

            if (draggedNodes != null && Tree_CurrentDragObject != null && Tree_CurrentDragObject.GetDataPresent(typeof(TreeNodeAdv[])))
            {
                draggedNodes = Tree_CurrentDragObject.GetData(typeof(TreeNodeAdv[])) as TreeNodeAdv[];
                Tree_CurrentDragObject.SetData(typeof(TreeNodeAdv[]), null);
            }
        }

        private void TreeView_DragEnter(object sender, DragEventArgs e)
        {
            if (Handler == null) return;

            if (draggedNodes != null)
            {
                e.Data.SetData("Aga.Controls.Tree.TreeNodeAdv[]", draggedNodes);
            } else if (e.Data.GetDataPresent("Aga.Controls.Tree.TreeNodeAdv[]"))
            {
                // Disabled below with build v. 2.6 as drag/drop between instances is buggy. Use CTRL+C / CTRL+V instead.

                // If the draggedNodes array is null, but the data object is supposed to contain tree nodes,
                // it means that nodes are being dragged from another instance of Tabular Editor. In this case,
                // we cannot deserialize the nodes on the data object, but will try to reconstruct them from
                // the serialized string value:
                //if (e.Data.GetDataPresent("Text"))
                //{
                //    var objects = Serializer.DeserializeObjects(e.Data.GetData("Text") as string);
                //    draggedNodes = objects.Select(obj => new TreeNodeAdv(obj)).ToArray();
                //}
            }
        }

        private void TreeView_KeyDown(object sender, KeyEventArgs e)
        {
            if (Handler == null) return;

            if (e.KeyCode == Keys.Enter)
            {
                var node = UI.TreeView.SelectedNode;
                if (node == null || UI.TreeView.CurrentEditor != null) return;

                if (node.Tag is IExpressionObject expressionObject && CanOpenExpressionFromTree(expressionObject))
                    ExpressionEditor_Edit(expressionObject);
                else if (!node.IsLeaf) if (node.IsExpanded) node.Collapse(); else node.Expand();
                e.Handled = true;
            }
            if(e.KeyCode == Keys.F && e.Modifiers.HasFlag(Keys.Control))
            {
                UI.FormMain.FocusFilter();
                e.Handled = true;
            }
            if (e.KeyCode == Keys.F2 && e.Modifiers == Keys.None)
            {
                if (UI.TreeView.CurrentEditor == null && UI.TreeView.SelectedNodes.Count == 1 && UI.TreeView.SelectedNode != null)
                {
                    TreeView_NameCol.BeginEdit();
                    e.Handled = true;
                }
            }
            if (e.KeyCode == Keys.Delete && Actions.Delete.Enabled(null))
            {
                Actions.Delete.Execute(null);
                e.Handled = true;
            }
            if (e.Modifiers.HasFlag(Keys.Alt) && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right))
            {
                e.Handled = true; return;
            }
        }

        /// <summary>
        /// This method toggles Explorer Tree options in a way suitable to show the given item.
        /// For example, of a filter is currently specified, but the given item does not fulfill
        /// the filter criteria, Filtering will be toggled off in the UI.
        /// </summary>
        /// <param name="item"></param>
        public TreeNodeAdv EnsureNodeVisible(ITabularNamedObject item)
        {
            var node = UI.TreeView.FindNode(TreeModel.GetPath(item)) ?? UI.TreeView.FindNodeByTag(item);
            if (node != null) return node;

            LogicalTreeOptions optionsToApply = 0;

            if((item as IHideableObject)?.IsHidden ?? false && !TreeModel.Options.HasFlag(LogicalTreeOptions.ShowHidden))
            {
                // If the object is hidden, make sure the tree is set up to show hidden objects:
                optionsToApply |= LogicalTreeOptions.ShowHidden;
                UI.FormMain.actToggleHidden.Checked = true;
            }

            switch(item.ObjectType)
            {
                case ObjectType.Table:
                    // Tables will always be visible
                case ObjectType.Column:
                case ObjectType.Measure:
                case ObjectType.Hierarchy:
                case ObjectType.Level:
                case ObjectType.KPI:
                default:
                    break;
            }

            return null;
        }

        private Measure pendingFocusNewMeasure;

        internal void OpenNewlyCreatedMeasureInExpressionEditor(Measure measure)
        {
            if (measure == null) return;
            pendingFocusNewMeasure = measure;
            UI.FormMain.SelectExpressionEditorTab();
            ExpressionEditor_Preview(measure);
        }

        public void EditName(ITabularNamedObject item)
        {
            var node = EnsureNodeVisible(item);

            if (node != null)
            {
                UI.TreeView.SelectedNode = node;
                TreeView_NameCol.BeginEdit();
            }
            else if (item is Measure measure)
            {
                pendingFocusNewMeasure = null;
                ExpressionEditor_Edit(measure, switchToTab: true);
            }
        }

        public void ExpandItem(ITabularNamedObject item)
        {
            var treePath = TreeModel.GetPath(item);
            var node = UI.TreeView.FindNode(treePath);
            //var node = UI.TreeView.FindNodeByTag(item);
            if (node != null) node.Expand();
        }

        private bool infoColumnsRequested;

        public void SetInfoColumns(bool showInfoColumns)
        {
            infoColumnsRequested = showInfoColumns;
            RefreshInfoColumnsVisibility();
        }

        internal void RefreshInfoColumnsVisibility()
        {
            var effectiveShow = infoColumnsRequested && UI.TreeView.Model != null && Handler?.Model != null;

            for (int i = 1; i < UI.TreeView.Columns.Count; i++)
            {
                UI.TreeView.Columns[i].IsVisible = effectiveShow &&
                    (UI.TreeView.Columns[i] != UI.FormMain._colTable || IsFlatFilterActive);
            }

            if (UI.TreeView.UseColumns == effectiveShow) return;

            UI.TreeView.UseColumns = effectiveShow;
            UI.TreeView.FullRowSelect = effectiveShow;
            if (effectiveShow)
                ScheduleAutoSizeTreeColumns();
        }

        private bool autoSizeColumnsPending;

        internal void ScheduleAutoSizeTreeColumns()
        {
            if (!UI.TreeView.UseColumns || UI.FormMain.IsDisposed || autoSizeColumnsPending)
                return;
            if (!UI.TreeView.IsHandleCreated)
                return;

            autoSizeColumnsPending = true;
            UI.TreeView.BeginInvoke(new System.Action(() =>
            {
                autoSizeColumnsPending = false;
                AutoSizeTreeColumns();
            }));
        }

        internal void AutoSizeTreeColumns()
        {
            var tv = UI.TreeView;
            if (tv == null || tv.IsDisposed || !tv.UseColumns || tv.Columns.Count == 0)
                return;

            var visibleColumns = tv.Columns.Where(c => c.IsVisible).ToList();
            if (visibleColumns.Count == 0)
                return;

            var scale = tv.DeviceDpi / 96.0;
            var headerPad = (int)Math.Round(22 * scale);
            var cellPad = (int)Math.Round(14 * scale);
            var plusMinusWidth = tv.ShowPlusMinus ? (int)Math.Round(18 * scale) : 0;

            var maxWidths = new Dictionary<TreeColumn, int>();
            foreach (var col in visibleColumns)
            {
                var headerWidth = TextRenderer.MeasureText(col.Header ?? string.Empty, tv.Font, Size.Empty, TextFormatFlags.NoPrefix).Width + headerPad;
                maxWidths[col] = Math.Max((int)Math.Round(56 * scale), headerWidth);
            }

            var controlsByCol = visibleColumns.ToDictionary(
                col => col,
                col => tv.NodeControls.Where(nc => nc.ParentColumn == col).ToList());

            using (var bmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(bmp))
            {
                var context = new DrawContext
                {
                    Graphics = g,
                    Font = tv.Font
                };

                var count = 0;
                const int maxSampleRows = 500;
                foreach (var node in tv.AllNodes)
                {
                    if (!IsNodeExpandedToRoot(node)) continue;
                    if (++count > maxSampleRows) break;

                    foreach (var col in visibleColumns)
                    {
                        var controls = controlsByCol[col];
                        if (controls.Count == 0) continue;

                        var w = 0;
                        if (col == tv.Columns[0])
                            w += node.Level * tv.Indent + 7 + plusMinusWidth;

                        foreach (var nc in controls)
                            w += nc.GetActualSize(node, context).Width;

                        w += cellPad;
                        if (w > maxWidths[col])
                            maxWidths[col] = w;
                    }
                }
            }

            var changed = false;
            foreach (var col in visibleColumns)
            {
                int cap;
                if (col == tv.Columns[0]) cap = (int)Math.Round(360 * scale);
                else if (col == UI.FormMain._colTable) cap = (int)Math.Round(260 * scale);
                else if (string.Equals(col.Header, "Source", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(col.Header, "Description", StringComparison.OrdinalIgnoreCase))
                    cap = (int)Math.Round(280 * scale);
                else cap = (int)Math.Round(200 * scale);

                var target = Math.Min(maxWidths[col], cap);
                if (col.Width != target)
                {
                    col.Width = target;
                    changed = true;
                }
            }

            if (changed)
                tv.Invalidate();
        }

        private static bool IsNodeExpandedToRoot(TreeNodeAdv node)
        {
            var p = node?.Parent;
            while (p != null && p.Parent != null)
            {
                if (!p.IsExpanded) return false;
                p = p.Parent;
            }
            return true;
        }

        #region TreeView events
        private void TreeView_SelectionChanged(object sender, EventArgs e)
        {
            SelectionInvalid = true;
            PropertyGrid_UpdateFromSelection();

            ScriptEditor_HideErrors();

            if (UI.TreeView.SelectedNode != null || ShowSelectionStatus)
            {
                UI.StatusLabel.Text = Selection.Summary(true) + " selected.";
                ShowSelectionStatus = true;
            }

            DynamicMenu_Update();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        bool ShowSelectionStatus = false;

        #endregion
        
        private void TreeView_Leave(object sender, EventArgs e)
        {
            if (UI.TreeView.CurrentEditor != null)
            {
                UI.TreeView.HideEditor(false);
                UI.TreeView.Refresh();
            }
        }

        private void TreeView_NodeMouseDoubleClick(object sender, TreeNodeAdvMouseEventArgs e)
        {
            if (e.Node.Tag is IExpressionObject obj && CanOpenExpressionFromTree(obj))
                ExpressionEditor_Edit(obj);
        }

        // Regular tables support Default Detail Rows Expression from compatibility level 1400.
        internal bool CanOpenExpressionFromTree(IExpressionObject obj) =>
            !(obj is Table) || obj is CalculatedTable || Handler.CompatibilityLevel >= 1400;

        private void TreeView_ItemDrag(object sender, ItemDragEventArgs e)
        {
            Tree_CurrentDragObject = new DataObject();

            draggedNodes = UI.TreeView.SelectedNodes.Contains(UI.TreeView.CurrentNode) ? UI.TreeView.SelectedNodes.ToArray() : new[] { UI.TreeView.CurrentNode };

            var scriptableObjects = new HashSet<ObjectType>() { ObjectType.Table, ObjectType.Role, ObjectType.DataSource, ObjectType.Partition };

            // Only generate TMSL script when dragging a single object:
            if (draggedNodes.Length == 1 && UI.TreeView.CurrentNode.Tag is Model) Tree_CurrentDragObject.SetData(Scripter.ScriptCreateOrReplace());
            else if (draggedNodes.Length == 1 && UI.TreeView.CurrentNode.Tag is LogicalGroup)
            {
                Tree_CurrentDragObject.SetData(Serializer.SerializeObjects(UI.TreeView.CurrentNode.Children.Select(n => n.Tag).OfType<TabularObject>()));
            }
            else if (draggedNodes.Length == 1 && UI.TreeView.CurrentNode.Tag is TabularNamedObject && scriptableObjects.Contains((UI.TreeView.CurrentNode.Tag as TabularNamedObject).ObjectType))
                Tree_CurrentDragObject.SetData(Scripter.ScriptCreateOrReplace(UI.TreeView.CurrentNode.Tag as TabularNamedObject));
            else Tree_CurrentDragObject.SetData(Serializer.SerializeObjects(Selection.OfType<TabularObject>()));

            Tree_CurrentDragObject.SetData(draggedNodes);
            TreeDragObjects = draggedNodes.Select(n => n.Tag).OfType<ITabularNamedObject>().ToList();
            try
            {
                UI.TreeView.DoDragDrop(Tree_CurrentDragObject, DragDropEffects.Move | DragDropEffects.Copy);
            }
            finally
            {
                TreeDragObjects = new ITabularNamedObject[0];
            }
            draggedNodes = null;
        }

        private void TreeView_DragOver(object sender, DragEventArgs e)
        {
            if (Handler == null) return;

            e.Effect = DragDropEffects.None;

            if (draggedNodes != null && UI.TreeView.DropPosition.Node != null)
            {
                TreeNodeAdv dropTarget = UI.TreeView.DropPosition.Node;

                if (TreeModel.CanDrop(draggedNodes, dropTarget, UI.TreeView.DropPosition.Position)) e.Effect = DragDropEffects.Move;
            }
        }

        private void TreeView_DragDrop(object sender, DragEventArgs e)
        {
            if (Handler == null) return;

            if (draggedNodes != null && UI.TreeView.DropPosition.Node != null)
            {
                // TODO: Handle this through actions
                TreeNodeAdv dropTarget = UI.TreeView.DropPosition.Node;
                if (!dropTarget.IsLeaf) dropTarget.Expand();
                var draggedObjects = draggedNodes.Select(n => n.Tag).OfType<ITabularObject>().ToList();
                TreeModel.DoDrop(draggedNodes, dropTarget, UI.TreeView.DropPosition.Position);

                /*if (newNodes.Length > 0)
                {
                    UI.TreeView.SuspendSelectionEvent = true;
                    UI.TreeView.ClearSelectionInternal();
                    UI.TreeView.Selection.AddRange(newNodes);
                    UI.TreeView.SuspendSelectionEvent = false;
                }*/
            }

            Tree_CurrentDragObject = null;
            Tree_DragBackup = null;
            draggedNodes = null;
        }

        private void TvName_ChangesApplied(object sender, EventArgs e)
        {
            UI.PropertyGrid.Refresh();
            var measureToFocus = pendingFocusNewMeasure;
            pendingFocusNewMeasure = null;
            if (measureToFocus != null && !measureToFocus.IsRemoved && !UI.FormMain.IsDisposed)
            {
                UI.FormMain.BeginInvoke(new System.Action(() =>
                {
                    if (!measureToFocus.IsRemoved && !UI.FormMain.IsDisposed)
                        ExpressionEditor_Edit(measureToFocus, switchToTab: true);
                }));
            }
        }

        private LogicalTreeOptions CurrentOptions = LogicalTreeOptions.Default;

        /*public void ApplyFilter(string filter)
        {
            UI.FormMain.txtFilter.Text = filter;
            UI.FormMain.actToggleFilter.Checked = !string.IsNullOrEmpty(filter);
            InternalApplyFilter(filter);
        }


        private string CurrentFilter;*/

        public bool IsFlatFilterActive => FilterEnabled && (FilterMode == FilterMode.Flat || TreeModel?.IsRankedSearch == true);

        public void SetFilterMode(FilterMode mode)
        {
            FilterMode = mode;
            if (TreeModel == null) return;
            TreeModel.FilterMode = mode;
            if (FilterEnabled)
            {
                TreeModel.OnStructureChanged();
                if (!TreeModel.IsRankedSearch && (TreeModel.FilterMode == FilterMode.Child || TreeModel.FilterMode == FilterMode.All))
                    UI.TreeView.ExpandAll();

                UI.FormMain._colTable.IsVisible = IsFlatFilterActive && UI.TreeView.UseColumns;
                ScheduleAutoSizeTreeColumns();
            }
            else
            {
                UI.FormMain._colTable.IsVisible = false;
            }
        }

        public void SetFuzzySearch(bool enabled)
        {
            if (FuzzySearch == enabled) return;
            FuzzySearch = enabled;
            if (TreeModel != null)
            {
                TreeModel.FuzzySearch = enabled;
                if (FilterEnabled)
                {
                    TreeModel.OnStructureChanged();
                    if (!TreeModel.IsRankedSearch && (TreeModel.FilterMode == FilterMode.Child || TreeModel.FilterMode == FilterMode.All))
                        UI.TreeView.ExpandAll();
                    ScheduleAutoSizeTreeColumns();
                }
            }
        }

        public void SetSearchScope(SearchScope scope)
        {
            if (SearchScope == scope) return;
            SearchScope = scope;
            if (TreeModel != null)
            {
                TreeModel.SearchScope = scope;
                if (FilterEnabled)
                {
                    TreeModel.OnStructureChanged();
                    if (!TreeModel.IsRankedSearch && (TreeModel.FilterMode == FilterMode.Child || TreeModel.FilterMode == FilterMode.All))
                        UI.TreeView.ExpandAll();
                    ScheduleAutoSizeTreeColumns();
                }
            }
        }

        public bool FuzzySearch;
        public SearchScope SearchScope = SearchScope.All;
        public FilterMode FilterMode = FilterMode.All;
        public bool FilterEnabled;
        private HashSet<object> expandedBeforeFilter;

        internal bool Tree_HasExpandableSelection =>
            UI.TreeView.SelectedNodes.Any(n => !n.IsLeaf);

        internal void Tree_ExpandSelected()
        {
            UI.TreeView.BeginUpdate();
            try
            {
                foreach (var n in UI.TreeView.SelectedNodes)
                    n.ExpandAll();
            }
            finally
            {
                UI.TreeView.EndUpdate();
            }
            if (UI.TreeView.SelectedNode != null) UI.TreeView.ScrollTo(UI.TreeView.SelectedNode);
        }

        internal void Tree_CollapseSelected()
        {
            UI.TreeView.BeginUpdate();
            try
            {
                foreach (var n in UI.TreeView.SelectedNodes)
                    n.CollapseAll();
            }
            finally
            {
                UI.TreeView.EndUpdate();
            }
            if (UI.TreeView.SelectedNode != null) UI.TreeView.ScrollTo(UI.TreeView.SelectedNode);
        }

        internal void Tree_ExpandAll()
        {
            UI.TreeView.ExpandAll();
            if (UI.TreeView.SelectedNode != null) UI.TreeView.ScrollTo(UI.TreeView.SelectedNode);
        }

        internal void Tree_CollapseAll()
        {
            UI.TreeView.CollapseAll();
            if (UI.TreeView.Root.Children.Count > 0 && UI.TreeView.Root.Children[0].Tag is Model)
                UI.TreeView.Root.Children[0].Expand();
            if (UI.TreeView.SelectedNode != null) UI.TreeView.ScrollTo(UI.TreeView.SelectedNode);
        }

        private HashSet<object> CaptureExpandedTags()
        {
            var set = new HashSet<object>();
            void Walk(TreeNodeAdv node)
            {
                foreach (var child in node.Children)
                {
                    if (child.IsExpanded && child.Tag != null)
                    {
                        set.Add(child.Tag);
                        Walk(child);
                    }
                }
            }
            Walk(UI.TreeView.Root);
            return set;
        }

        private void RestoreExpandedTags(HashSet<object> tags)
        {
            void Walk(TreeNodeAdv node)
            {
                foreach (var child in node.Children)
                {
                    if (child.Tag != null && tags.Contains(child.Tag))
                    {
                        child.Expand();
                        Walk(child);
                    }
                }
            }
            UI.TreeView.BeginUpdate();
            try
            {
                UI.TreeView.CollapseAll();
                if (tags != null && tags.Count > 0)
                    Walk(UI.TreeView.Root);
                else if (UI.TreeView.Root.Children.Count > 0 && UI.TreeView.Root.Children[0].Tag is Model)
                    UI.TreeView.Root.Children[0].Expand();
            }
            finally
            {
                UI.TreeView.EndUpdate();
            }
        }

        private void InternalApplyFilter(string filter)
        {
            var wasFilterEnabled = FilterEnabled;
            var willEnable = !string.IsNullOrEmpty(filter);

            if (!wasFilterEnabled && willEnable)
                expandedBeforeFilter = CaptureExpandedTags();

            FilterEnabled = willEnable;
            if (UI.FormMain._colTable.IsVisible) UI.FormMain._colTable.IsVisible = false;
            TreeModel.FuzzySearch = FuzzySearch;
            TreeModel.SearchScope = SearchScope;
            TreeModel.Filter = filter;
            if (TreeModel.Filter == null)
            {
                FilterEnabled = false;
                UI.FormMain.actToggleFilter.Checked = false;
            }
            TreeModel.FilterMode = FilterMode;
            UI.FormMain._colTable.IsVisible = IsFlatFilterActive && UI.TreeView.UseColumns;
            TreeModel.OnStructureChanged();

            if (FilterEnabled && !TreeModel.IsRankedSearch && (TreeModel.FilterMode == FilterMode.Child || TreeModel.FilterMode == FilterMode.All))
            {
                UI.TreeView.ExpandAll();
            }
            else if (wasFilterEnabled && !FilterEnabled)
            {
                RestoreExpandedTags(expandedBeforeFilter);
                expandedBeforeFilter = null;
            }

            ScheduleAutoSizeTreeColumns();
        }

        public void SetDisplayOptions(bool showHidden, bool showDisplayFolders, bool showColumns, 
            bool showMeasures, bool showHierarchies, bool showPartitions, bool showCalendars, bool showAllObjectTypes, bool orderByName, string filter = null)
        {
            CurrentOptions = 
                (showHidden ? LogicalTreeOptions.ShowHidden : 0) |
                (showDisplayFolders ? LogicalTreeOptions.DisplayFolders : 0) |
                (showColumns ? LogicalTreeOptions.Columns : 0) |
                (showMeasures ? LogicalTreeOptions.Measures : 0) |
                (showHierarchies ? LogicalTreeOptions.Hierarchies : 0) |
                (showPartitions ? LogicalTreeOptions.Partitions : 0) |
                (showCalendars ? LogicalTreeOptions.Calendars : 0) |
                (showAllObjectTypes ? LogicalTreeOptions.AllObjectTypes : 0) |
                (orderByName ? LogicalTreeOptions.OrderByName : 0) |
                LogicalTreeOptions.ShowRoot;

            if (TreeModel == null) return;

            TreeModel.Options = CurrentOptions;

            InternalApplyFilter(filter);
        }
    }
}
