using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace TabularEditor.UI
{
    internal sealed class WorkspaceTabLayout
    {
        private readonly List<string> defaultOrder;
        private readonly HashSet<string> allowed;
        private readonly List<string> order = new List<string>();
        private readonly HashSet<string> hidden = new HashSet<string>(StringComparer.Ordinal);

        public WorkspaceTabLayout(IEnumerable<string> defaultOrder)
        {
            this.defaultOrder = (defaultOrder ?? Enumerable.Empty<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            allowed = new HashSet<string>(this.defaultOrder, StringComparer.Ordinal);
            Reset();
        }

        public IReadOnlyList<string> Order => order;
        public IReadOnlyList<string> VisibleIds => order.Where(id => !hidden.Contains(id)).ToList();
        public IReadOnlyList<string> HiddenIds => order.Where(id => hidden.Contains(id)).ToList();

        public void Load(IEnumerable<string> savedOrder, IEnumerable<string> savedHidden)
        {
            order.Clear();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (savedOrder != null)
            {
                foreach (var id in savedOrder)
                {
                    if (id != null && allowed.Contains(id) && seen.Add(id))
                        order.Add(id);
                }
            }
            for (var i = 0; i < defaultOrder.Count; i++)
            {
                var id = defaultOrder[i];
                if (!seen.Add(id)) continue;

                // Insert newly introduced tabs right after their nearest existing predecessor in defaultOrder
                // so new tabs land in their natural default position instead of always at the far right.
                var insertAt = -1;
                for (var prev = i - 1; prev >= 0; prev--)
                {
                    var prevIdx = order.IndexOf(defaultOrder[prev]);
                    if (prevIdx >= 0)
                    {
                        insertAt = prevIdx + 1;
                        break;
                    }
                }

                if (insertAt >= 0 && insertAt <= order.Count)
                    order.Insert(insertAt, id);
                else
                    order.Add(id);
            }

            hidden.Clear();
            if (savedHidden != null)
            {
                foreach (var id in savedHidden)
                {
                    if (id != null && allowed.Contains(id))
                        hidden.Add(id);
                }
            }

            if (order.Count > 0 && order.All(id => hidden.Contains(id)))
                hidden.Remove(order[0]);
        }

        public bool IsHidden(string id) => id != null && hidden.Contains(id);

        public bool CanHide(string id) =>
            id != null && allowed.Contains(id) && !hidden.Contains(id) && VisibleIds.Count > 1;

        public bool Hide(string id)
        {
            if (!CanHide(id)) return false;
            return hidden.Add(id);
        }

        public bool Show(string id)
        {
            if (id == null || !allowed.Contains(id)) return false;
            return hidden.Remove(id);
        }

        public bool MoveVisible(string movedId, int targetVisibleIndex)
        {
            if (movedId == null || !allowed.Contains(movedId) || hidden.Contains(movedId))
                return false;

            var visible = VisibleIds;
            var currentVisibleIndex = -1;
            for (var i = 0; i < visible.Count; i++)
            {
                if (string.Equals(visible[i], movedId, StringComparison.Ordinal))
                {
                    currentVisibleIndex = i;
                    break;
                }
            }
            if (currentVisibleIndex < 0) return false;

            var clampedTarget = Math.Max(0, Math.Min(visible.Count - 1, targetVisibleIndex));
            if (clampedTarget == currentVisibleIndex) return false;

            var visibleWithoutMoved = visible.Where(id => !string.Equals(id, movedId, StringComparison.Ordinal)).ToList();
            order.Remove(movedId);

            if (clampedTarget >= visibleWithoutMoved.Count)
            {
                order.Add(movedId);
            }
            else
            {
                var anchorId = visibleWithoutMoved[clampedTarget];
                var insertAt = order.IndexOf(anchorId);
                if (insertAt < 0) order.Add(movedId);
                else order.Insert(insertAt, movedId);
            }

            return true;
        }

        public void Reset()
        {
            order.Clear();
            order.AddRange(defaultOrder);
            hidden.Clear();
        }
    }

    internal sealed class WorkspaceTabManager
    {
        private readonly ThemedTabControl tabControl;
        private readonly Dictionary<string, TabPage> pagesById = new Dictionary<string, TabPage>(StringComparer.Ordinal);
        private readonly Dictionary<TabPage, string> idsByPage = new Dictionary<TabPage, string>();
        private readonly WorkspaceTabLayout layout;
        private readonly Action<WorkspaceTabLayout> onChanged;
        private readonly ContextMenuStrip contextMenu = new ContextMenuStrip();

        public WorkspaceTabManager(
            ThemedTabControl tabControl,
            IEnumerable<(string Id, TabPage Page)> tabs,
            IEnumerable<string> savedOrder,
            IEnumerable<string> savedHidden,
            Action<WorkspaceTabLayout> onChanged)
        {
            this.tabControl = tabControl;
            this.onChanged = onChanged;

            var defaultOrder = new List<string>();
            foreach (var entry in tabs)
            {
                defaultOrder.Add(entry.Id);
                pagesById[entry.Id] = entry.Page;
                idsByPage[entry.Page] = entry.Id;
            }

            layout = new WorkspaceTabLayout(defaultOrder);
            layout.Load(savedOrder, savedHidden);

            this.tabControl.AllowTabReordering = true;
            this.tabControl.TabReordered += OnTabReordered;
            this.tabControl.MouseUp += OnTabControlMouseUp;
            this.tabControl.KeyDown += OnTabControlKeyDown;
            this.tabControl.HandleCreated += (sender, args) =>
                SyncTabPages(preferredSelection: this.tabControl.SelectedTab, forceRebuild: true);
            this.tabControl.Disposed += (sender, args) =>
            {
                contextMenu.Dispose();
                foreach (var page in pagesById.Values)
                {
                    if (!page.IsDisposed && page.Parent == null)
                        page.Dispose();
                }
            };

            SyncTabPages(preferredSelection: this.tabControl.SelectedTab);
            ApplyTheme();
        }

        public void ApplyTheme()
        {
            AppTheme.ApplyContextMenu(contextMenu);
            foreach (var id in layout.HiddenIds)
            {
                if (pagesById.TryGetValue(id, out var page) && !page.IsDisposed)
                    AppTheme.ApplyWorkspaceControl(page);
            }
            if (!tabControl.IsDisposed)
                tabControl.Invalidate();
        }

        public void EnsureVisibleAndSelect(TabPage page)
        {
            if (page == null || !idsByPage.TryGetValue(page, out var id)) return;
            if (layout.Show(id))
            {
                SyncTabPages(preferredSelection: page);
                onChanged?.Invoke(layout);
                return;
            }
            if (tabControl.TabPages.Contains(page))
                tabControl.SelectedTab = page;
        }

        private void OnTabReordered(TabPage movedPage, int targetVisibleIndex)
        {
            if (!idsByPage.TryGetValue(movedPage, out var id)) return;
            if (!layout.MoveVisible(id, targetVisibleIndex)) return;
            SyncTabPages(preferredSelection: movedPage);
            onChanged?.Invoke(layout);
        }

        private void OnTabControlMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            var hitIndex = tabControl.HitTestTab(e.Location);
            if (hitIndex >= 0)
            {
                ShowTabContextMenu(tabControl.TabPages[hitIndex], e.Location);
                return;
            }
            if (tabControl.IsPointOnTabStrip(e.Location))
                ShowBarContextMenu(e.Location);
        }

        private void OnTabControlKeyDown(object sender, KeyEventArgs e)
        {
            if (tabControl.SelectedTab == null) return;
            var currentIndex = tabControl.SelectedIndex;
            if (e.KeyCode == Keys.Apps || (e.Shift && e.KeyCode == Keys.F10))
            {
                var rect = currentIndex >= 0 && currentIndex < tabControl.TabCount
                    ? tabControl.GetTabRect(currentIndex)
                    : new System.Drawing.Rectangle(0, 0, 1, 1);
                ShowTabContextMenu(tabControl.SelectedTab, new System.Drawing.Point(rect.Left + rect.Width / 2, rect.Bottom));
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.Control && e.Shift && e.KeyCode == Keys.Left && currentIndex > 0)
            {
                OnTabReordered(tabControl.SelectedTab, currentIndex - 1);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.Control && e.Shift && e.KeyCode == Keys.Right && currentIndex >= 0 && currentIndex < tabControl.TabCount - 1)
            {
                OnTabReordered(tabControl.SelectedTab, currentIndex + 1);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void ShowTabContextMenu(TabPage clickedPage, System.Drawing.Point clientPoint)
        {
            if (!idsByPage.TryGetValue(clickedPage, out var clickedId)) return;

            contextMenu.Items.Clear();

            var currentIndex = tabControl.TabPages.IndexOf(clickedPage);
            var moveLeftItem = new ToolStripMenuItem("Move Left", ModernIcons.Get(IconKind.Back), (s, a) => OnTabReordered(clickedPage, currentIndex - 1))
            {
                Enabled = currentIndex > 0,
                ShortcutKeyDisplayString = "Ctrl+Shift+Left"
            };
            var moveRightItem = new ToolStripMenuItem("Move Right", ModernIcons.Get(IconKind.Forward), (s, a) => OnTabReordered(clickedPage, currentIndex + 1))
            {
                Enabled = currentIndex >= 0 && currentIndex < tabControl.TabCount - 1,
                ShortcutKeyDisplayString = "Ctrl+Shift+Right"
            };
            contextMenu.Items.Add(moveLeftItem);
            contextMenu.Items.Add(moveRightItem);
            contextMenu.Items.Add(new ToolStripSeparator());

            var hideItem = new ToolStripMenuItem("Hide", ModernIcons.Get(IconKind.Hidden), (s, a) => HideTab(clickedPage));
            hideItem.Enabled = layout.CanHide(clickedId);
            contextMenu.Items.Add(hideItem);

            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(BuildShowSubMenu());
            contextMenu.Items.Add(new ToolStripMenuItem("Reset tabs", ModernIcons.Get(IconKind.Refresh), (s, a) => ResetTabs()));

            AppTheme.ApplyContextMenu(contextMenu);
            contextMenu.Show(tabControl, clientPoint);
        }

        private void ShowBarContextMenu(System.Drawing.Point clientPoint)
        {
            contextMenu.Items.Clear();
            contextMenu.Items.Add(BuildShowSubMenu());
            contextMenu.Items.Add(new ToolStripMenuItem("Reset tabs", null, (s, a) => ResetTabs()));

            AppTheme.ApplyContextMenu(contextMenu);
            contextMenu.Show(tabControl, clientPoint);
        }

        private ToolStripMenuItem BuildShowSubMenu()
        {
            var showItem = new ToolStripMenuItem("Show");
            var hiddenIds = layout.HiddenIds;
            if (hiddenIds.Count == 0)
            {
                showItem.Enabled = false;
                return showItem;
            }

            foreach (var id in hiddenIds)
            {
                if (!pagesById.TryGetValue(id, out var page)) continue;
                var targetPage = page;
                showItem.DropDownItems.Add(new ToolStripMenuItem(page.Text, null, (s, a) => ShowTab(targetPage)));
            }

            return showItem;
        }

        private void HideTab(TabPage page)
        {
            if (!idsByPage.TryGetValue(page, out var id)) return;
            var previousIndex = tabControl.TabPages.IndexOf(page);
            var wasSelected = tabControl.SelectedTab == page;
            if (!layout.Hide(id)) return;

            TabPage nextSelection = wasSelected ? null : tabControl.SelectedTab;
            SyncTabPages(preferredSelection: nextSelection, fallbackIndex: previousIndex);
            onChanged?.Invoke(layout);
        }

        private void ShowTab(TabPage page)
        {
            if (!idsByPage.TryGetValue(page, out var id)) return;
            if (!layout.Show(id)) return;
            SyncTabPages(preferredSelection: page);
            onChanged?.Invoke(layout);
        }

        private void ResetTabs()
        {
            var current = tabControl.SelectedTab;
            layout.Reset();
            SyncTabPages(preferredSelection: current);
            onChanged?.Invoke(layout);
        }

        private void SyncTabPages(TabPage preferredSelection = null, int fallbackIndex = 0, bool forceRebuild = false)
        {
            var visiblePages = layout.VisibleIds
                .Where(id => pagesById.ContainsKey(id))
                .Select(id => pagesById[id])
                .ToList();

            tabControl.SuspendLayout();
            try
            {
                var matches = !forceRebuild && tabControl.TabCount == visiblePages.Count;
                if (matches)
                {
                    for (var i = 0; i < visiblePages.Count; i++)
                    {
                        if (tabControl.TabPages[i] != visiblePages[i])
                        {
                            matches = false;
                            break;
                        }
                    }
                }

                if (!matches)
                {
                    tabControl.TabPages.Clear();
                    foreach (var page in visiblePages)
                        tabControl.TabPages.Add(page);
                }

                if (visiblePages.Count > 0)
                {
                    if (preferredSelection != null && visiblePages.Contains(preferredSelection))
                        tabControl.SelectedTab = preferredSelection;
                    else
                        tabControl.SelectedIndex = Math.Max(0, Math.Min(visiblePages.Count - 1, fallbackIndex));
                }
            }
            finally
            {
                tabControl.ResumeLayout();
                tabControl.Invalidate();
            }
        }
    }
}
