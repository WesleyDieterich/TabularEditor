using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;

namespace TabularEditor.UI.Lineage
{
    internal sealed class LineageView : UserControl
    {
        private sealed class LineageTab
        {
            public ITabularNamedObject Target { get; }
            public LineageDirection Direction { get; set; } = LineageDirection.Both;
            public int MaxDepth { get; set; } = 0; // 0 = Full
            public LineageGraph Graph { get; set; }
            public Panel Header { get; }
            public Button Title { get; }
            public Button Close { get; }

            public string DisplayName => Target.Name ?? string.Empty;

            public LineageTab(ITabularNamedObject target)
            {
                Target = target;
                Header = new Panel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Height = 30,
                    Margin = new Padding(0, 0, 1, 0),
                    Padding = new Padding(8, 0, 4, 0)
                };
                Title = new Button
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlatStyle = FlatStyle.Flat,
                    Height = 30,
                    Padding = new Padding(0, 0, 4, 0),
                    Margin = Padding.Empty,
                    Cursor = Cursors.Hand,
                    Text = DisplayName
                };
                Title.FlatAppearance.BorderSize = 0;

                Close = new Button
                {
                    Text = "×",
                    FlatStyle = FlatStyle.Flat,
                    Width = 22,
                    Height = 30,
                    Margin = Padding.Empty,
                    Cursor = Cursors.Hand
                };
                Close.FlatAppearance.BorderSize = 0;

                var layout = new FlowLayoutPanel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false,
                    Margin = Padding.Empty,
                    Padding = Padding.Empty
                };
                layout.Controls.Add(Title);
                layout.Controls.Add(Close);
                Header.Controls.Add(layout);
            }
        }

        private readonly Func<TabularModelHandler> getHandler;
        private readonly FlowLayoutPanel tabStrip;
        private readonly ContextMenuStrip tabMenu = new ContextMenuStrip();
        private readonly List<LineageTab> tabs = new List<LineageTab>();
        private LineageTab activeTab;
        private LineageTab menuTab;
        private bool syncingToolbar;

        private readonly ToolStrip toolbar;
        private readonly ToolStripComboBox cmbDirection;
        private readonly ToolStripComboBox cmbDepth;
        private readonly ToolStripButton btnFit;
        private readonly ToolStripButton btnRefresh;
        private readonly ToolStripLabel lblStats;
        private readonly LineageCanvas canvas;

        public LineageView(Func<TabularModelHandler> getHandler)
        {
            this.getHandler = getHandler;
            Dock = DockStyle.Fill;

            tabStrip = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                WrapContents = false,
                AutoScroll = true,
                Visible = false,
                Height = 34,
                Padding = new Padding(3, 3, 3, 0)
            };
            tabStrip.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(tabStrip);
            tabStrip.SizeChanged += (s, e) => SizeTabStrip();
            tabStrip.Paint += (s, e) =>
            {
                using (var pen = new Pen(AppTheme.DividerColor))
                    e.Graphics.DrawLine(pen, 0, tabStrip.Height - 1, tabStrip.Width - 1, tabStrip.Height - 1);
            };

            InitTabMenu();

            toolbar = new AppTheme.BorderlessToolStrip
            {
                Dock = DockStyle.Top,
                GripStyle = ToolStripGripStyle.Hidden,
                Padding = new Padding(8, 3, 8, 3)
            };

            var lblDir = new ToolStripLabel("Direction:") { Margin = new Padding(0, 1, 4, 1) };
            cmbDirection = new ToolStripComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 105,
                Margin = new Padding(0, 1, 8, 1)
            };
            cmbDirection.Items.AddRange(new object[] { "Both", "Upstream", "Downstream" });
            cmbDirection.SelectedIndex = 0;
            cmbDirection.SelectedIndexChanged += (s, e) =>
            {
                if (syncingToolbar || activeTab == null) return;
                activeTab.Direction = SelectedDirection;
                RebuildActiveTabGraph();
            };

            var lblDepth = new ToolStripLabel("Depth:") { Margin = new Padding(4, 1, 4, 1) };
            cmbDepth = new ToolStripComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 86,
                Margin = new Padding(0, 1, 8, 1)
            };
            cmbDepth.Items.AddRange(new object[] { "Full", "1 level", "2 levels", "3 levels" });
            cmbDepth.SelectedIndex = 0;
            cmbDepth.SelectedIndexChanged += (s, e) =>
            {
                if (syncingToolbar || activeTab == null) return;
                activeTab.MaxDepth = SelectedMaxDepth;
                RebuildActiveTabGraph();
            };

            btnFit = new ToolStripButton("Fit to View", null, (s, e) => canvas.FitToView())
            {
                Padding = new Padding(6, 2, 6, 2),
                Margin = new Padding(4, 1, 4, 1)
            };
            btnRefresh = new ToolStripButton("Refresh", null, (s, e) => RebuildActiveTabGraph())
            {
                Padding = new Padding(6, 2, 6, 2),
                Margin = new Padding(4, 1, 4, 1)
            };

            lblStats = new ToolStripLabel(string.Empty)
            {
                Alignment = ToolStripItemAlignment.Right,
                Margin = new Padding(0, 1, 4, 1)
            };

            toolbar.Items.AddRange(new ToolStripItem[]
            {
                lblDir, cmbDirection,
                new ToolStripSeparator(),
                lblDepth, cmbDepth,
                new ToolStripSeparator(),
                btnFit,
                new ToolStripSeparator(),
                btnRefresh,
                lblStats
            });

            canvas = new LineageCanvas();
            canvas.FocusObjectRequested += obj => ShowLineage(obj);
            canvas.EditObjectRequested += obj => UIController.Current?.ExpressionEditor_Edit(obj);
            canvas.ObjectsDropped += objs =>
            {
                foreach (var obj in objs)
                    ShowLineage(obj);
            };

            Controls.Add(canvas);
            Controls.Add(toolbar);
            Controls.Add(tabStrip);

            Disposed += (s, e) => tabMenu.Dispose();

            ApplyTheme();
        }

        private void InitTabMenu()
        {
            var miClose = tabMenu.Items.Add("Close tab", null, (s, e) => CloseTab(menuTab));
            var miCloseOthers = tabMenu.Items.Add("Close all other tabs", null, (s, e) =>
            {
                if (menuTab == null) return;
                foreach (var t in tabs.Where(x => x != menuTab).ToArray())
                    CloseTab(t);
            });
            tabMenu.Items.Add("Close all tabs", null, (s, e) =>
            {
                foreach (var t in tabs.ToArray())
                    CloseTab(t);
            });

            tabMenu.Opening += (s, e) =>
            {
                var src = tabMenu.SourceControl;
                menuTab = tabs.FirstOrDefault(t => src == t.Header || src?.Parent == t.Header || src?.Parent?.Parent == t.Header);
                e.Cancel = menuTab == null;
                if (e.Cancel) return;
                miClose.Enabled = true;
                miCloseOthers.Enabled = tabs.Count > 1;
                AppTheme.ApplyContextMenu(tabMenu);
            };
        }

        public void ShowLineage(ITabularNamedObject target)
        {
            if (target == null || target.IsRemoved || getHandler()?.Model == null) return;

            var existing = tabs.FirstOrDefault(t => ReferenceEquals(t.Target, target));
            if (existing != null)
            {
                SelectTab(existing);
                return;
            }

            var tab = new LineageTab(target);
            tab.Header.ContextMenuStrip = tabMenu;
            tab.Title.ContextMenuStrip = tabMenu;
            tab.Close.ContextMenuStrip = tabMenu;
            tab.Title.Click += (s, e) => SelectTab(tab);
            tab.Close.Click += (s, e) => CloseTab(tab);

            tabs.Add(tab);
            tabStrip.Controls.Add(tab.Header);
            tabStrip.Visible = true;
            SelectTab(tab);
        }

        private void SelectTab(LineageTab tab)
        {
            var prev = activeTab;
            activeTab = tab;

            if (prev != null && prev != tab)
                UpdateTabVisual(prev);

            if (tab == null)
            {
                lblStats.Text = string.Empty;
                canvas.SetGraph(null);
                return;
            }

            if (tab.Target.IsRemoved)
            {
                CloseTab(tab);
                return;
            }

            syncingToolbar = true;
            try
            {
                cmbDirection.SelectedIndex = tab.Direction == LineageDirection.Upstream ? 1 : tab.Direction == LineageDirection.Downstream ? 2 : 0;
                cmbDepth.SelectedIndex = tab.MaxDepth == 1 ? 1 : tab.MaxDepth == 2 ? 2 : tab.MaxDepth == 3 ? 3 : 0;
            }
            finally
            {
                syncingToolbar = false;
            }

            if (tab.Graph == null)
                RebuildActiveTabGraph();
            else
                DisplayGraph(tab);

            UpdateTabVisual(tab);
            SizeTabStrip();
            tabStrip.ScrollControlIntoView(tab.Header);
        }

        private void CloseTab(LineageTab tab)
        {
            if (tab == null) return;
            var idx = tabs.IndexOf(tab);
            if (idx < 0) return;

            tabs.RemoveAt(idx);
            tabStrip.Controls.Remove(tab.Header);
            tab.Header.Dispose();

            if (tabs.Count == 0)
            {
                tabStrip.Visible = false;
                SelectTab(null);
            }
            else if (activeTab == tab)
            {
                var next = tabs[Math.Min(idx, tabs.Count - 1)];
                SelectTab(next);
            }
            SizeTabStrip();
        }

        private void UpdateTabVisual(LineageTab tab)
        {
            var selected = tab == activeTab;
            tab.Header.BackColor = DaxQueryTabs.TabBackColor(selected);
            tab.Title.Text = tab.DisplayName;
            DaxQueryTabs.StyleButton(tab.Title, selected);
            DaxQueryTabs.StyleButton(tab.Close, selected);
            tab.Header.Invalidate();
        }

        private void SizeTabStrip()
        {
            if (tabStrip.Width < 1) return;
            var overflow = tabs.Sum(t => t.Header.Width + t.Header.Margin.Horizontal) > tabStrip.Width;
            tabStrip.Height = 34 + (overflow ? SystemInformation.HorizontalScrollBarHeight : 0);
        }

        public void ResetModel()
        {
            foreach (var tab in tabs.ToArray())
            {
                tabStrip.Controls.Remove(tab.Header);
                tab.Header.Dispose();
            }
            tabs.Clear();
            activeTab = null;
            tabStrip.Visible = false;
            lblStats.Text = string.Empty;
            canvas.SetGraph(null);
        }

        public void ApplyTheme()
        {
            BackColor = AppTheme.IsDark ? AppTheme.Window : SystemColors.Control;
            tabStrip.BackColor = DaxQueryTabs.TabBackColor(false);
            AppTheme.ApplyScrollBarTheme(tabStrip);
            tabStrip.Invalidate();
            if (!AppTheme.IsDark)
                toolbar.Renderer = AppTheme.LightWorkspaceRenderer;
            AppTheme.ApplyWorkspaceControl(this);
            AppTheme.ApplyContextMenu(tabMenu);
            foreach (var tab in tabs) UpdateTabVisual(tab);
            canvas.ApplyTheme();
        }

        private LineageDirection SelectedDirection
        {
            get
            {
                switch (cmbDirection.SelectedIndex)
                {
                    case 1: return LineageDirection.Upstream;
                    case 2: return LineageDirection.Downstream;
                    default: return LineageDirection.Both;
                }
            }
        }

        private int SelectedMaxDepth
        {
            get
            {
                switch (cmbDepth.SelectedIndex)
                {
                    case 1: return 1;
                    case 2: return 2;
                    case 3: return 3;
                    default: return 0; // Full
                }
            }
        }

        private void RebuildActiveTabGraph()
        {
            if (activeTab == null || activeTab.Target.IsRemoved || getHandler()?.Model == null)
            {
                if (activeTab != null) CloseTab(activeTab);
                return;
            }

            activeTab.Graph = LineageGraph.Build(activeTab.Target, activeTab.Direction, activeTab.MaxDepth);
            if (activeTab.Graph == null)
            {
                CloseTab(activeTab);
                return;
            }

            DisplayGraph(activeTab);
        }

        private void DisplayGraph(LineageTab tab)
        {
            var graph = tab.Graph;
            lblStats.Text = $"{graph.Nodes.Count} object{(graph.Nodes.Count == 1 ? "" : "s")} · {graph.Edges.Count} link{(graph.Edges.Count == 1 ? "" : "s")}" +
                (graph.Truncated ? " (truncated)" : "");
            canvas.SetGraph(graph, fitToView: true);
        }
    }
}
