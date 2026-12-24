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
            public bool IsSelected { get; set; }

            public string DisplayName => Target.Name ?? string.Empty;

            public LineageTab(ITabularNamedObject target)
            {
                Target = target;
                Header = new Panel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Height = AppTheme.SubTabBarHeight - 1,
                    Margin = new Padding(0, 0, 1, 0),
                    Padding = new Padding(8, 0, 4, 2)
                };
                Header.Paint += (s, e) =>
                {
                    if (!IsSelected) return;
                    using (var brush = new SolidBrush(AppTheme.AccentColor))
                        e.Graphics.FillRectangle(brush, 0, Header.Height - 2, Header.Width, 2);
                };
                Title = new Button
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlatStyle = FlatStyle.Flat,
                    Height = AppTheme.SubTabBarHeight - 3,
                    Padding = new Padding(0, 0, 4, 0),
                    Margin = Padding.Empty,
                    Cursor = Cursors.Hand,
                    Text = DisplayName,
                    TabStop = false
                };
                Title.FlatAppearance.BorderSize = 0;

                Close = new Button
                {
                    Text = "×",
                    FlatStyle = FlatStyle.Flat,
                    Width = 22,
                    Height = AppTheme.SubTabBarHeight - 3,
                    Margin = Padding.Empty,
                    Cursor = Cursors.Hand,
                    TabStop = false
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

        private readonly ModernCommandBar toolbar;
        private readonly Label lblDir;
        private readonly ModernDropdown cmbDirection;
        private readonly Label lblDepth;
        private readonly ModernDropdown cmbDepth;
        private readonly ModernButton btnFit;
        private readonly ModernButton btnRefresh;
        private readonly Label lblStats;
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
                Height = AppTheme.SubTabBarHeight,
                Padding = new Padding(6, 0, 6, 1)
            };
            tabStrip.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(tabStrip);
            tabStrip.SizeChanged += (s, e) => SizeTabStrip();
            tabStrip.Paint += (s, e) =>
            {
                using (var pen = new Pen(AppTheme.DividerColor))
                    e.Graphics.DrawLine(pen, 0, tabStrip.Height - 1, tabStrip.Width - 1, tabStrip.Height - 1);
            };

            InitTabMenu();

            toolbar = new ModernCommandBar();

            lblDir = new Label { Text = "Direction", AutoSize = true };
            cmbDirection = new ModernDropdown();
            cmbDirection.SetItems(new[] { "Both", "Upstream", "Downstream" }, 0);
            cmbDirection.SelectedIndexChanged += (s, e) =>
            {
                if (syncingToolbar || activeTab == null) return;
                activeTab.Direction = SelectedDirection;
                RebuildActiveTabGraph();
            };

            lblDepth = new Label { Text = "Depth", AutoSize = true };
            cmbDepth = new ModernDropdown();
            cmbDepth.SetItems(new[] { "Full", "1 level", "2 levels", "3 levels" }, 0);
            cmbDepth.SelectedIndexChanged += (s, e) =>
            {
                if (syncingToolbar || activeTab == null) return;
                activeTab.MaxDepth = SelectedMaxDepth;
                RebuildActiveTabGraph();
            };

            btnFit = new ModernButton("Fit", primary: false) { IconKind = IconKind.FitView };
            btnFit.Click += (s, e) => canvas.FitToView();
            btnRefresh = new ModernButton("Refresh", primary: false) { IconKind = IconKind.Refresh };
            btnRefresh.Click += (s, e) => RebuildActiveTabGraph();

            lblStats = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight };

            toolbar.Controls.AddRange(new Control[]
            {
                lblDir, cmbDirection, lblDepth, cmbDepth, btnFit, btnRefresh, lblStats
            });
            toolbar.Resize += (s, e) => LayoutToolbar();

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

            LayoutToolbar();
            ApplyTheme();
        }

        private void LayoutToolbar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(24, (int)Math.Round(26 * scale));
            var y = (toolbar.Height - h) / 2;
            var x = toolbar.Padding.Left;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            var dirSize = lblDir.PreferredSize;
            lblDir.Location = new Point(x, (toolbar.Height - dirSize.Height) / 2);
            x = lblDir.Right + 6;
            cmbDirection.SetBounds(x, y, Math.Max(104, (int)Math.Round(112 * scale)), h);
            x = cmbDirection.Right + gap * 2;

            var depthSize = lblDepth.PreferredSize;
            lblDepth.Location = new Point(x, (toolbar.Height - depthSize.Height) / 2);
            x = lblDepth.Right + 6;
            cmbDepth.SetBounds(x, y, Math.Max(88, (int)Math.Round(94 * scale)), h);
            x = cmbDepth.Right + gap * 2;

            btnFit.SetBounds(x, y, btnFit.PreferredWidth(), h);
            x = btnFit.Right + gap;
            btnRefresh.SetBounds(x, y, btnRefresh.PreferredWidth(), h);

            var statsSize = lblStats.PreferredSize;
            lblStats.Location = new Point(
                Math.Max(btnRefresh.Right + gap, toolbar.Width - toolbar.Padding.Right - statsSize.Width),
                (toolbar.Height - statsSize.Height) / 2);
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
            tab.IsSelected = selected;
            var back = selected ? AppTheme.SurfaceBackColor : AppTheme.SubtleBackColor;
            var fore = selected ? AppTheme.TextPrimaryColor : AppTheme.TextSecondaryColor;
            tab.Header.BackColor = back;
            tab.Title.Text = tab.DisplayName;
            tab.Title.BackColor = back;
            tab.Title.ForeColor = fore;
            tab.Title.FlatAppearance.MouseOverBackColor = selected ? back : AppTheme.HoverBackColor;
            tab.Title.FlatAppearance.MouseDownBackColor = AppTheme.SelectionBackColor;
            tab.Close.BackColor = back;
            tab.Close.ForeColor = AppTheme.TextMutedColor;
            tab.Close.FlatAppearance.MouseOverBackColor = AppTheme.HoverBackColor;
            tab.Close.FlatAppearance.MouseDownBackColor = AppTheme.SelectionBackColor;
            tab.Header.Invalidate();
        }

        private void SizeTabStrip()
        {
            if (tabStrip.Width < 1) return;
            var baseHeight = Math.Max(28, (int)Math.Round(AppTheme.SubTabBarHeight * DeviceDpi / 96.0));
            var overflow = tabs.Sum(t => t.Header.Width + t.Header.Margin.Horizontal) > tabStrip.Width;
            tabStrip.Height = baseHeight + (overflow ? SystemInformation.HorizontalScrollBarHeight : 0);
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
            BackColor = AppTheme.SurfaceBackColor;
            tabStrip.BackColor = AppTheme.SubtleBackColor;
            AppTheme.ApplyScrollBarTheme(tabStrip);
            tabStrip.Invalidate();
            toolbar.ApplyTheme();
            lblDir.BackColor = toolbar.BackColor;
            lblDir.ForeColor = AppTheme.TextSecondaryColor;
            lblDepth.BackColor = toolbar.BackColor;
            lblDepth.ForeColor = AppTheme.TextSecondaryColor;
            lblStats.BackColor = toolbar.BackColor;
            lblStats.ForeColor = AppTheme.TextMutedColor;
            cmbDirection.ApplyTheme();
            cmbDepth.ApplyTheme();
            btnFit.ApplyTheme();
            btnRefresh.ApplyTheme();
            AppTheme.ApplyContextMenu(tabMenu);
            foreach (var tab in tabs) UpdateTabVisual(tab);
            canvas.ApplyTheme();
            LayoutToolbar();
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
            LayoutToolbar();
            canvas.SetGraph(graph, fitToView: true);
        }
    }
}
