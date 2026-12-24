using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.Dialogs;
using TabularEditor.UI.Extensions;
using TabularEditor.UIServices;

namespace TabularEditor.UI.ModelOverview
{
    internal sealed class ModelOverviewView : UserControl
    {
        private readonly PowerBiWorkspaceService powerBiService;
        private readonly Func<TabularModelHandler> getHandler;

        private readonly ModernCommandBar headerBar = new ModernCommandBar();
        private readonly ModernButton refreshButton = new ModernButton("Refresh", primary: false) { Enabled = false, IconKind = IconKind.Refresh };
        private readonly ModernButton scanButton = new ModernButton("Scan Reports & Usage", primary: true) { Enabled = false, IconKind = IconKind.Scan };
        private readonly CheckBox chkScanMyWorkspace = new CheckBox { Text = "Scan My Workspace", AutoSize = true, Checked = false, Enabled = false };
        private readonly ModernButton cancelButton = new ModernButton("Cancel", primary: false) { Visible = false, IconKind = IconKind.Cancel };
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
        private readonly ThemedTabControl sectionTabs = new ThemedTabControl { Dock = DockStyle.Fill };
        private readonly TabPage pgSummary = new TabPage("Overview & Data Sources") { Padding = new Padding(10), UseVisualStyleBackColor = false };
        private readonly TabPage pgReports = new TabPage("Connected Reports") { Padding = new Padding(10), UseVisualStyleBackColor = false };
        private readonly TabPage pgUsage = new TabPage("Usage Analysis") { Padding = new Padding(10), UseVisualStyleBackColor = false };

        private readonly FlowLayoutPanel metricsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 6),
            Margin = Padding.Empty
        };

        private readonly UsageOverviewVisualPanel usageVisualPanel = new UsageOverviewVisualPanel
        {
            Dock = DockStyle.Top,
            Margin = Padding.Empty
        };

        private readonly Label lblDataSources = new Label
        {
            Text = "Data Sources",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(0, 4, 0, 6)
        };

        private readonly DataGridView dataSourcesGrid = CreateReadOnlyGrid();

        private readonly Label lblReportsInfo = new Label
        {
            Text = "Click \"Scan Reports & Usage\" to discover normal and paginated Power BI reports pointing to this semantic model.",
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(0, 0, 0, 8)
        };

        private readonly DataGridView reportsGrid = CreateReadOnlyGrid();

        // Usage Analysis controls
        private readonly Label lblUsageWarning = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Visible = false,
            Padding = new Padding(10, 6, 10, 6)
        };
        private readonly Panel usageFilterBar = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(0, 4, 0, 4) };
        private readonly Label lblStatusFilter = new Label { Text = "Usage:", AutoSize = true };
        private readonly ModernDropdown cmbStatusFilter = new ModernDropdown();
        private readonly Label lblTypeFilter = new Label { Text = "Type:", AutoSize = true };
        private readonly ModernDropdown cmbTypeFilter = new ModernDropdown();
        private readonly ModernSearchBox txtUsageSearch = new ModernSearchBox("Filter by name or table...");
        private readonly Label lblUsageCounts = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight };

        private readonly Panel usageActionBar = new Panel { Dock = DockStyle.Bottom, Height = 38, Padding = new Padding(0, 5, 0, 4) };
        private readonly ModernButton btnSelectAllVisible = new ModernButton("Select Visible", primary: false) { Enabled = false };
        private readonly ModernButton btnClearSelection = new ModernButton("Clear", primary: false) { Enabled = false, IconKind = IconKind.Clear };
        private readonly ModernButton btnHideSelected = new ModernButton("Hide Selected (0)", primary: false) { Enabled = false, IconKind = IconKind.Hidden };
        private readonly ModernButton btnDeleteSelected = new ModernButton("Delete Selected (0)", primary: false) { Enabled = false, Destructive = true, IconKind = IconKind.Delete };

        private readonly SplitContainer usageSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
            Size = new Size(900, 500),
            Panel1MinSize = 160,
            Panel2MinSize = 160,
            Panel2Collapsed = false
        };
        private readonly Panel usageDetailsPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 0, 0) };
        private readonly Panel detailsHeaderCard = new Panel { Dock = DockStyle.Top, Height = 54, Padding = new Padding(12, 8, 12, 8) };
        private readonly Label lblDetailsObjectName = new Label { AutoSize = true, UseMnemonic = false };
        private readonly Label lblDetailsObjectKind = new Label { AutoSize = true, UseMnemonic = false };
        private readonly Label lblDetailsBadge = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(8, 3, 8, 3), UseMnemonic = false };
        private readonly SplitContainer detailsInnerSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
            Size = new Size(400, 400),
            Panel1MinSize = 80,
            Panel2MinSize = 70
        };
        private readonly Label lblDetailsReportsHeader = new Label { Text = "Reports & Pages", Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(0, 4, 0, 2) };
        private readonly DataGridView detailsLocationsGrid = CreateReadOnlyGrid();
        private readonly Label lblDetailsNoLocations = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false, Text = "Not directly referenced by any report visual or filter." };
        private readonly Label lblDetailsReasonsHeader = new Label { Text = "Internal References (DAX & Relationships)", Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(0, 4, 0, 2) };
        private readonly DataGridView detailsReasonsGrid = CreateReadOnlyGrid();
        private readonly Label lblDetailsNoReasons = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false, Text = "No internal DAX or relationship references." };
        private bool usageSplitInitialized;
        private bool detailsInnerSplitInitialized;
        private Font detailsLocationsHeaderFont;
        private Font detailsReasonsHeaderFont;
        private Font detailsTitleFont;
        private Font statusBadgeFont;

        private readonly DataGridView usageGrid = CreateUsageGrid();
        private readonly HashSet<ITabularNamedObject> checkedUsageObjects = new HashSet<ITabularNamedObject>();

        private readonly List<(Panel Card, Label Value, Label Caption)> metricCards = new List<(Panel, Label, Label)>();
        private Font metricValueFont;
        private Font metricCaptionFont;
        private Font sectionFont;
        private Font dataSourcesHeaderFont;
        private Font reportsHeaderFont;
        private Font usageHeaderFont;

        private ModelContext currentContext;
        private ModelOverviewSummary currentSummary;
        private List<PowerBiReportItem> discoveredReports = new List<PowerBiReportItem>();
        private UsageAnalysisResult currentUsage;
        private CancellationTokenSource activeCts;
        private int loadGeneration;
        private bool isLoading;
        private string progressText;

        public ModelOverviewView(PowerBiWorkspaceService powerBiService, Func<TabularModelHandler> getHandler)
        {
            this.powerBiService = powerBiService;
            this.getHandler = getHandler;
            Dock = DockStyle.Fill;

            metricValueFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 15f);
            metricCaptionFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 8.5f);
            sectionFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.75f);
            statusBadgeFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 8.25f);
            lblDataSources.Font = sectionFont;

            refreshButton.Click += async (s, e) => await ReloadOverviewAsync();
            scanButton.Click += async (s, e) => await ScanReportsAndUsageAsync();
            cancelButton.Click += (s, e) => CancelActiveWork();
            headerBar.Controls.AddRange(new Control[] { refreshButton, scanButton, chkScanMyWorkspace, cancelButton, summaryLabel });
            headerBar.Resize += (s, e) => LayoutHeaderBar();

            foreach (var caption in new[] { "Tables", "Columns", "Measures", "Relationships", "Calc. Groups", "Shared Expr.", "Roles", "Partitions" })
                AddMetricCard(caption);

            dataSourcesGrid.Columns.Add("Name", "Name");
            dataSourcesGrid.Columns.Add("Kind", "Type");
            dataSourcesGrid.Columns.Add("Origin", "Origin");
            dataSourcesGrid.Columns.Add("Details", "Connection / Expression");
            foreach (DataGridViewColumn col in dataSourcesGrid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;

            pgSummary.Controls.Add(dataSourcesGrid);
            pgSummary.Controls.Add(lblDataSources);
            pgSummary.Controls.Add(usageVisualPanel);
            pgSummary.Controls.Add(metricsPanel);

            usageVisualPanel.FilterRequested += (statusFilter, typeFilter) =>
            {
                SelectUsageFiltersAndOpen(statusFilter, typeFilter);
            };

            reportsGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            reportsGrid.Columns.Add("Report", "Report");
            reportsGrid.Columns.Add("Type", "Type");
            reportsGrid.Columns.Add("Workspace", "Workspace");
            reportsGrid.Columns.Add("Status", "Status");
            foreach (DataGridViewColumn col in reportsGrid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;
            reportsGrid.SizeChanged += (s, e) => AutoSizeGridColumns(reportsGrid, hasCheckboxColumn: false);
            reportsGrid.CellPainting += PaintReportStatusCell;

            pgReports.Controls.Add(reportsGrid);
            pgReports.Controls.Add(lblReportsInfo);

            // Usage Analysis tab setup
            cmbStatusFilter.SetItems(new[] { "All", "Unused", "Direct", "Indirect" }, 1);
            cmbStatusFilter.SelectedIndexChanged += (s, e) => PopulateUsageGrid();
            cmbTypeFilter.SetItems(new[] { "All", "Table", "Column", "Measure" }, 3);
            cmbTypeFilter.SelectedIndexChanged += (s, e) => PopulateUsageGrid();
            txtUsageSearch.TextChanged += (s, e) => PopulateUsageGrid();
            txtUsageSearch.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape && !string.IsNullOrEmpty(txtUsageSearch.Text))
                {
                    txtUsageSearch.Text = string.Empty;
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };

            usageFilterBar.Controls.AddRange(new Control[]
            {
                lblStatusFilter, cmbStatusFilter, lblTypeFilter, cmbTypeFilter, txtUsageSearch, lblUsageCounts
            });
            usageFilterBar.Resize += (s, e) => LayoutUsageFilterBar();

            btnSelectAllVisible.Click += (s, e) => SetAllVisibleChecked(true);
            btnClearSelection.Click += (s, e) => SetAllVisibleChecked(false);
            btnHideSelected.Click += (s, e) => ExecuteUsageAction(isDelete: false);
            btnDeleteSelected.Click += (s, e) => ExecuteUsageAction(isDelete: true);

            usageActionBar.Controls.AddRange(new Control[]
            {
                btnSelectAllVisible, btnClearSelection, btnHideSelected, btnDeleteSelected
            });
            usageActionBar.Resize += (s, e) => LayoutUsageActionBar();

            // Usage Details right-hand panel setup (always visible)
            detailsTitleFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.75f);
            lblDetailsObjectName.Font = detailsTitleFont;
            lblDetailsBadge.Font = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 8.5f);
            lblDetailsReportsHeader.Font = sectionFont;
            lblDetailsReasonsHeader.Font = sectionFont;

            detailsHeaderCard.Controls.Add(lblDetailsObjectName);
            detailsHeaderCard.Controls.Add(lblDetailsObjectKind);
            detailsHeaderCard.Controls.Add(lblDetailsBadge);
            detailsHeaderCard.Resize += (s, e) => LayoutDetailsHeaderCard();

            detailsLocationsGrid.Columns.Add("Workspace", "Workspace");
            detailsLocationsGrid.Columns.Add("Report", "Report");
            detailsLocationsGrid.Columns.Add("Page", "Page");
            detailsLocationsGrid.Columns.Add("Visual", "Visual");
            detailsLocationsGrid.Columns.Add("Context", "Context");
            for (var i = 0; i < detailsLocationsGrid.Columns.Count; i++)
                detailsLocationsGrid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
            detailsLocationsGrid.SizeChanged += (s, e) => AutoSizeGridColumns(detailsLocationsGrid, hasCheckboxColumn: false);

            detailsReasonsGrid.Columns.Add("Reference", "Object / Dependency");
            detailsReasonsGrid.Columns.Add("Context", "Reference Type");
            for (var i = 0; i < detailsReasonsGrid.Columns.Count; i++)
                detailsReasonsGrid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
            detailsReasonsGrid.SizeChanged += (s, e) => AutoSizeGridColumns(detailsReasonsGrid, hasCheckboxColumn: false);

            detailsInnerSplit.Panel1.Controls.Add(detailsLocationsGrid);
            detailsInnerSplit.Panel1.Controls.Add(lblDetailsNoLocations);
            detailsInnerSplit.Panel1.Controls.Add(lblDetailsReportsHeader);
            detailsInnerSplit.Panel2.Controls.Add(detailsReasonsGrid);
            detailsInnerSplit.Panel2.Controls.Add(lblDetailsNoReasons);
            detailsInnerSplit.Panel2.Controls.Add(lblDetailsReasonsHeader);

            usageDetailsPanel.Controls.Add(detailsInnerSplit);
            usageDetailsPanel.Controls.Add(detailsHeaderCard);

            usageSplit.Panel1.Controls.Add(usageGrid);
            usageSplit.Panel2.Controls.Add(usageDetailsPanel);
            usageSplit.SizeChanged += (s, e) => EnsureUsageSplitInitialized();
            detailsInnerSplit.SizeChanged += (s, e) => EnsureUsageSplitInitialized();

            var selectCol = new DataGridViewCheckBoxColumn
            {
                Name = "Select",
                HeaderText = "",
                Width = 34,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                ReadOnly = false
            };
            usageGrid.Columns.Add(selectCol);
            usageGrid.Columns.Add("Name", "Name");
            usageGrid.Columns.Add("Type", "Type");
            usageGrid.Columns.Add("Table", "Table");
            usageGrid.Columns.Add("Hidden", "Hidden");
            usageGrid.Columns.Add("Usage", "Usage");
            usageGrid.Columns.Add("Details", "Reports / Dependency Reason");
            for (var i = 0; i < usageGrid.Columns.Count; i++)
            {
                usageGrid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
                if (i > 0) usageGrid.Columns[i].ReadOnly = true;
            }
            usageGrid.CellPainting += PaintUsageStatusCell;
            usageGrid.SelectionChanged += (s, e) => UpdateUsageActionButtons();
            usageGrid.CellContentClick += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex == 0)
                    usageGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            usageGrid.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
                if (usageGrid.Rows[e.RowIndex].Tag is ModelObjectUsage item && item.Target != null)
                {
                    var isChecked = Equals(usageGrid.Rows[e.RowIndex].Cells[0].Value, true);
                    if (isChecked) checkedUsageObjects.Add(item.Target);
                    else checkedUsageObjects.Remove(item.Target);
                    UpdateUsageActionButtons();
                }
            };
            usageGrid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex > 0) NavigateToSelectedUsageObject();
            };
            usageGrid.SizeChanged += (s, e) => AutoSizeGridColumns(usageGrid, hasCheckboxColumn: true);

            pgUsage.Controls.Add(usageSplit);
            pgUsage.Controls.Add(usageFilterBar);
            pgUsage.Controls.Add(lblUsageWarning);
            pgUsage.Controls.Add(usageActionBar);

            sectionTabs.TabPages.Add(pgSummary);
            sectionTabs.TabPages.Add(pgReports);
            sectionTabs.TabPages.Add(pgUsage);
            sectionTabs.UseEditorTabStyle();
            contentHost.Controls.Add(sectionTabs);

            Controls.Add(contentHost);
            Controls.Add(emptyStateLabel);
            Controls.Add(headerBar);
            Controls.Add(statusBanner);

            Disposed += (s, e) =>
            {
                CancelActiveWork();
                metricValueFont?.Dispose();
                metricCaptionFont?.Dispose();
                sectionFont?.Dispose();
                dataSourcesHeaderFont?.Dispose();
                reportsHeaderFont?.Dispose();
                usageHeaderFont?.Dispose();
                detailsLocationsHeaderFont?.Dispose();
                detailsReasonsHeaderFont?.Dispose();
                detailsTitleFont?.Dispose();
                statusBadgeFont?.Dispose();
            };

            UpdateHeader();
            LayoutHeaderBar();
            LayoutUsageFilterBar();
            LayoutUsageActionBar();
            ApplyTheme();
        }

        private static DataGridView CreateUsageGrid() => new QueryResultGrid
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
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BorderStyle = BorderStyle.None
        };

        private void AddMetricCard(string caption)
        {
            var card = new Panel
            {
                Size = new Size(118, 60),
                Margin = new Padding(0, 0, 8, 8),
                Padding = new Padding(10, 8, 10, 6)
            };
            card.Paint += (s, e) =>
            {
                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(new Rectangle(0, 0, card.Width - 1, card.Height - 1), AppTheme.CornerRadiusMedium))
                    using (var pen = new Pen(AppTheme.ControlBorderColor))
                        e.Graphics.DrawPath(pen, path);
                }
                finally
                {
                    e.Graphics.SmoothingMode = prev;
                }
            };

            var val = new Label
            {
                Text = "0",
                Font = metricValueFont,
                Dock = DockStyle.Top,
                Height = 26,
                TextAlign = ContentAlignment.BottomLeft
            };
            var cap = new Label
            {
                Text = caption,
                Font = metricCaptionFont,
                Dock = DockStyle.Bottom,
                Height = 18,
                TextAlign = ContentAlignment.TopLeft
            };

            card.Controls.Add(val);
            card.Controls.Add(cap);
            metricsPanel.Controls.Add(card);
            metricCards.Add((card, val, cap));
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            BackColor = AppTheme.SurfaceBackColor;
            contentHost.BackColor = BackColor;
            pgSummary.BackColor = BackColor;
            pgReports.BackColor = BackColor;
            pgUsage.BackColor = BackColor;
            metricsPanel.BackColor = BackColor;
            usageFilterBar.BackColor = BackColor;
            usageActionBar.BackColor = BackColor;
            emptyStateLabel.BackColor = BackColor;
            emptyStateLabel.ForeColor = AppTheme.TextMutedColor;
            lblDataSources.BackColor = BackColor;
            lblDataSources.ForeColor = AppTheme.TextPrimaryColor;
            lblReportsInfo.BackColor = BackColor;
            lblReportsInfo.ForeColor = AppTheme.TextMutedColor;
            lblStatusFilter.BackColor = BackColor;
            lblStatusFilter.ForeColor = AppTheme.TextSecondaryColor;
            lblTypeFilter.BackColor = BackColor;
            lblTypeFilter.ForeColor = AppTheme.TextSecondaryColor;
            lblUsageCounts.BackColor = BackColor;
            lblUsageCounts.ForeColor = AppTheme.TextMutedColor;
            lblUsageWarning.BackColor = AppTheme.WarningBackColor;
            lblUsageWarning.ForeColor = AppTheme.WarningTextColor;

            txtUsageSearch.ApplyTheme();
            usageVisualPanel.ApplyTheme();

            headerBar.ApplyTheme();
            refreshButton.ApplyTheme();
            scanButton.ApplyTheme();
            cancelButton.ApplyTheme();
            cmbStatusFilter.ApplyTheme();
            cmbTypeFilter.ApplyTheme();
            btnSelectAllVisible.ApplyTheme();
            btnClearSelection.ApplyTheme();
            btnHideSelected.ApplyTheme();
            btnDeleteSelected.ApplyTheme();
            sectionTabs.DrawDarkBackground = dark;
            sectionTabs.Invalidate();

            usageSplit.BackColor = AppTheme.DividerColor;
            usageSplit.Panel1.BackColor = BackColor;
            usageSplit.Panel2.BackColor = BackColor;
            usageDetailsPanel.BackColor = BackColor;
            detailsInnerSplit.BackColor = AppTheme.DividerColor;
            detailsInnerSplit.Panel1.BackColor = BackColor;
            detailsInnerSplit.Panel2.BackColor = BackColor;
            detailsHeaderCard.BackColor = AppTheme.SubtleBackColor;
            lblDetailsObjectName.BackColor = detailsHeaderCard.BackColor;
            lblDetailsObjectName.ForeColor = AppTheme.TextPrimaryColor;
            lblDetailsObjectKind.BackColor = detailsHeaderCard.BackColor;
            lblDetailsObjectKind.ForeColor = AppTheme.TextMutedColor;
            lblDetailsReportsHeader.BackColor = BackColor;
            lblDetailsReportsHeader.ForeColor = AppTheme.TextPrimaryColor;
            lblDetailsReasonsHeader.BackColor = BackColor;
            lblDetailsReasonsHeader.ForeColor = AppTheme.TextPrimaryColor;
            lblDetailsNoLocations.BackColor = AppTheme.SubtleBackColor;
            lblDetailsNoLocations.ForeColor = AppTheme.TextMutedColor;
            lblDetailsNoReasons.BackColor = AppTheme.SubtleBackColor;
            lblDetailsNoReasons.ForeColor = AppTheme.TextMutedColor;

            summaryLabel.BackColor = headerBar.BackColor;
            summaryLabel.ForeColor = AppTheme.TextMutedColor;
            chkScanMyWorkspace.BackColor = headerBar.BackColor;
            AppTheme.ApplyCheckBoxTheme(chkScanMyWorkspace);
            statusBanner.BackColor = AppTheme.WarningBackColor;
            statusBanner.ForeColor = AppTheme.WarningTextColor;

            var cardBg = AppTheme.SubtleBackColor;
            var valFg = AppTheme.TextPrimaryColor;
            var capFg = AppTheme.TextMutedColor;
            foreach (var (card, val, cap) in metricCards)
            {
                card.BackColor = cardBg;
                val.BackColor = cardBg;
                val.ForeColor = valFg;
                cap.BackColor = cardBg;
                cap.ForeColor = capFg;
                card.Invalidate();
            }

            ModernUi.StyleGrid(dataSourcesGrid, ref dataSourcesHeaderFont, minRowHeight: AppTheme.RowHeight, minHeaderHeight: 28);
            ModernUi.StyleGrid(reportsGrid, ref reportsHeaderFont, minRowHeight: AppTheme.RowHeight + 2, minHeaderHeight: 28);
            ModernUi.StyleGrid(usageGrid, ref usageHeaderFont, minRowHeight: AppTheme.RowHeight + 2, minHeaderHeight: 28);
            ModernUi.StyleGrid(detailsLocationsGrid, ref detailsLocationsHeaderFont, minRowHeight: AppTheme.RowHeight, minHeaderHeight: 26);
            ModernUi.StyleGrid(detailsReasonsGrid, ref detailsReasonsHeaderFont, minRowHeight: AppTheme.RowHeight, minHeaderHeight: 26);
            AutoSizeGridColumns(reportsGrid, hasCheckboxColumn: false);
            AutoSizeGridColumns(usageGrid, hasCheckboxColumn: true);
            AutoSizeGridColumns(detailsLocationsGrid, hasCheckboxColumn: false);
            AutoSizeGridColumns(detailsReasonsGrid, hasCheckboxColumn: false);
            UpdateUsageDetailsPanel();
            LayoutHeaderBar();
            LayoutUsageFilterBar();
            LayoutUsageActionBar();
        }

        private void LayoutHeaderBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(24, (int)Math.Round(26 * scale));
            var y = (headerBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));
            var x = headerBar.Padding.Left;

            refreshButton.SetBounds(x, y, refreshButton.PreferredWidth(), h);
            x = refreshButton.Right + gap;
            scanButton.SetBounds(x, y, scanButton.PreferredWidth(), h);
            x = scanButton.Right + gap + 4;

            var chkSize = chkScanMyWorkspace.PreferredSize;
            chkScanMyWorkspace.Location = new Point(x, (headerBar.Height - chkSize.Height) / 2);
            x = chkScanMyWorkspace.Right + gap;

            if (cancelButton.Visible)
            {
                cancelButton.SetBounds(x, y, cancelButton.PreferredWidth(), h);
                x = cancelButton.Right + gap;
            }

            var sumSize = summaryLabel.PreferredSize;
            summaryLabel.Location = new Point(
                Math.Max(x + 6, headerBar.Width - headerBar.Padding.Right - sumSize.Width),
                (headerBar.Height - sumSize.Height) / 2);
        }

        private void LayoutUsageFilterBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(24, (int)Math.Round(26 * scale));
            var y = (usageFilterBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));
            var x = 0;

            lblStatusFilter.Location = new Point(x, (usageFilterBar.Height - lblStatusFilter.Height) / 2);
            x = lblStatusFilter.Right + 4;
            cmbStatusFilter.SetBounds(x, y, (int)Math.Round(96 * scale), h);
            x = cmbStatusFilter.Right + gap;

            lblTypeFilter.Location = new Point(x, (usageFilterBar.Height - lblTypeFilter.Height) / 2);
            x = lblTypeFilter.Right + 4;
            cmbTypeFilter.SetBounds(x, y, (int)Math.Round(94 * scale), h);
            x = cmbTypeFilter.Right + gap;

            txtUsageSearch.SetBounds(x, y, (int)Math.Round(240 * scale), h);
            x = txtUsageSearch.Right + gap;

            var countSize = lblUsageCounts.PreferredSize;
            lblUsageCounts.Location = new Point(
                Math.Max(x + 4, usageFilterBar.Width - countSize.Width),
                (usageFilterBar.Height - countSize.Height) / 2);
        }

        private void LayoutUsageActionBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(26, (int)Math.Round(28 * scale));
            var y = (usageActionBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));
            var x = 0;

            btnSelectAllVisible.SetBounds(x, y, btnSelectAllVisible.PreferredWidth(), h);
            x = btnSelectAllVisible.Right + gap;
            btnClearSelection.SetBounds(x, y, btnClearSelection.PreferredWidth(), h);
            x = btnClearSelection.Right + gap * 2;
            btnHideSelected.SetBounds(x, y, btnHideSelected.PreferredWidth(), h);
            x = btnHideSelected.Right + gap;
            btnDeleteSelected.SetBounds(x, y, btnDeleteSelected.PreferredWidth(), h);
        }

        private void EnsureUsageSplitInitialized()
        {
            if (!usageSplitInitialized && usageSplit.Width > usageSplit.Panel1MinSize + usageSplit.Panel2MinSize + usageSplit.SplitterWidth)
            {
                usageSplitInitialized = true;
                var maxDist = usageSplit.Width - usageSplit.Panel2MinSize - usageSplit.SplitterWidth;
                usageSplit.SplitterDistance = Math.Max(usageSplit.Panel1MinSize, Math.Min(maxDist, (int)(usageSplit.Width * 0.54)));
            }
            if (!detailsInnerSplitInitialized && detailsInnerSplit.Height > detailsInnerSplit.Panel1MinSize + detailsInnerSplit.Panel2MinSize + detailsInnerSplit.SplitterWidth)
            {
                detailsInnerSplitInitialized = true;
                var maxInner = detailsInnerSplit.Height - detailsInnerSplit.Panel2MinSize - detailsInnerSplit.SplitterWidth;
                detailsInnerSplit.SplitterDistance = Math.Max(detailsInnerSplit.Panel1MinSize, Math.Min(maxInner, (int)(detailsInnerSplit.Height * 0.62)));
            }
        }

        private void LayoutDetailsHeaderCard()
        {
            var pad = detailsHeaderCard.Padding;
            lblDetailsBadge.Location = new Point(
                Math.Max(pad.Left, detailsHeaderCard.Width - pad.Right - lblDetailsBadge.Width),
                (detailsHeaderCard.Height - lblDetailsBadge.Height) / 2);
            lblDetailsObjectName.Location = new Point(pad.Left, pad.Top);
            lblDetailsObjectKind.Location = new Point(pad.Left, lblDetailsObjectName.Bottom + 2);
        }

        private void UpdateUsageDetailsPanel()
        {
            var item = usageGrid.CurrentRow?.Tag as ModelObjectUsage;
            var dark = AppTheme.IsDark;

            detailsLocationsGrid.Rows.Clear();
            detailsReasonsGrid.Rows.Clear();

            if (item == null)
            {
                lblDetailsObjectName.Text = "Select an object to inspect";
                lblDetailsObjectKind.Text = string.Empty;
                lblDetailsBadge.Visible = false;
                detailsLocationsGrid.Visible = false;
                lblDetailsNoLocations.Visible = true;
                lblDetailsNoLocations.Text = "Select a table, column, or measure on the left.";
                detailsReasonsGrid.Visible = false;
                lblDetailsNoReasons.Visible = true;
                lblDetailsNoReasons.Text = "No internal DAX or relationship references.";
                LayoutDetailsHeaderCard();
                return;
            }

            lblDetailsObjectName.Text = string.Equals(item.ObjectKind, "Table", StringComparison.OrdinalIgnoreCase)
                ? item.Name
                : $"{item.TableName}[{item.Name}]";
            lblDetailsObjectKind.Text = item.IsHidden ? $"{item.ObjectKind} (Hidden)" : item.ObjectKind;
            lblDetailsBadge.Visible = true;

            if (item.Status == UsageStatus.Direct)
            {
                var repCount = item.DirectReports.Count;
                var pageCount = item.UsageLocations
                    .Select(l => $"{l.WorkspaceName}|{l.ReportName}|{l.PageName}")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();
                lblDetailsBadge.Text = pageCount > 0
                    ? $"Direct ({repCount} rep. · {pageCount} pg.)"
                    : $"Direct ({repCount} rep.)";
                lblDetailsBadge.BackColor = AppTheme.SuccessBackColor;
                lblDetailsBadge.ForeColor = AppTheme.SuccessTextColor;
            }
            else if (item.Status == UsageStatus.Indirect)
            {
                lblDetailsBadge.Text = "Indirect";
                lblDetailsBadge.BackColor = AppTheme.InfoBackColor;
                lblDetailsBadge.ForeColor = AppTheme.InfoTextColor;
            }
            else
            {
                lblDetailsBadge.Text = "Unused";
                lblDetailsBadge.BackColor = AppTheme.WarningBackColor;
                lblDetailsBadge.ForeColor = AppTheme.WarningTextColor;
            }
            LayoutDetailsHeaderCard();

            if (item.UsageLocations.Count > 0)
            {
                lblDetailsNoLocations.Visible = false;
                detailsLocationsGrid.Visible = true;
                detailsLocationsGrid.SuspendLayout();
                try
                {
                    foreach (var loc in item.UsageLocations)
                    {
                        detailsLocationsGrid.Rows.Add(
                            loc.WorkspaceName,
                            loc.ReportDisplayName,
                            loc.PageName,
                            loc.VisualType,
                            loc.Context);
                    }
                }
                finally
                {
                    detailsLocationsGrid.ResumeLayout();
                }
                AutoSizeGridColumns(detailsLocationsGrid, hasCheckboxColumn: false);
            }
            else
            {
                detailsLocationsGrid.Visible = false;
                lblDetailsNoLocations.Visible = true;
                lblDetailsNoLocations.Text = "Not directly referenced by any report visual or filter.";
            }

            if (item.Reasons.Count > 0)
            {
                lblDetailsNoReasons.Visible = false;
                detailsReasonsGrid.Visible = true;
                detailsReasonsGrid.SuspendLayout();
                try
                {
                    foreach (var reason in item.Reasons)
                    {
                        var (target, refType) = ParseInternalReference(reason);
                        detailsReasonsGrid.Rows.Add(target, refType);
                    }
                }
                finally
                {
                    detailsReasonsGrid.ResumeLayout();
                }
                AutoSizeGridColumns(detailsReasonsGrid, hasCheckboxColumn: false);
            }
            else
            {
                detailsReasonsGrid.Visible = false;
                lblDetailsNoReasons.Visible = true;
                lblDetailsNoReasons.Text = "No internal DAX or relationship references.";
            }
        }

        private static (string Target, string RefType) ParseInternalReference(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) return ("—", "Internal Reference");
            var r = reason.Trim();

            if (r.StartsWith("DAX dependency of ", StringComparison.OrdinalIgnoreCase))
                return (r.Substring("DAX dependency of ".Length).Trim(), "Referenced in DAX");
            if (r.StartsWith("Relationship: ", StringComparison.OrdinalIgnoreCase))
                return (r.Substring("Relationship: ".Length).Trim().Replace("->", "→"), "Relationship");
            if (r.StartsWith("Hierarchy: ", StringComparison.OrdinalIgnoreCase))
                return (r.Substring("Hierarchy: ".Length).Trim(), "Hierarchy");
            if (r.StartsWith("SortByColumn of ", StringComparison.OrdinalIgnoreCase))
                return (r.Substring("SortByColumn of ".Length).Trim(), "Sort By Column");
            if (r.StartsWith("Calculation item: ", StringComparison.OrdinalIgnoreCase))
                return (r.Substring("Calculation item: ".Length).Trim(), "Calculation Item");
            if (r.StartsWith("RLS role: ", StringComparison.OrdinalIgnoreCase))
                return (r.Substring("RLS role: ".Length).Trim(), "RLS Security Role");
            if (r.StartsWith("Contains used measure ", StringComparison.OrdinalIgnoreCase))
                return (r.Substring("Contains used measure ".Length).Trim(), "Used Measure in Table");
            if (r.StartsWith("Contains used column ", StringComparison.OrdinalIgnoreCase))
                return (r.Substring("Contains used column ".Length).Trim(), "Used Column in Table");
            if (r.IndexOf("Bridge table", StringComparison.OrdinalIgnoreCase) >= 0)
                return ("Bridge table", "Relationship Path");

            return (r, "Internal Reference");
        }

        private void PaintUsageStatusCell(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.ColumnIndex != 5 || e.RowIndex < 0) return;
            var status = e.Value as string ?? string.Empty;
            var selected = (e.State & DataGridViewElementStates.Selected) != 0;
            var rowBg = selected
                ? usageGrid.DefaultCellStyle.SelectionBackColor
                : (e.RowIndex % 2 == 1 ? usageGrid.AlternatingRowsDefaultCellStyle.BackColor : usageGrid.DefaultCellStyle.BackColor);

            using (var bgBrush = new SolidBrush(rowBg))
                e.Graphics.FillRectangle(bgBrush, e.CellBounds);
            using (var linePen = new Pen(AppTheme.GridLineColor))
                e.Graphics.DrawLine(linePen, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);

            var tone = status == "Direct" ? StatusTone.Success
                : status == "Indirect" ? StatusTone.Info
                : status == "Unused" ? StatusTone.Warning
                : StatusTone.Neutral;
            AppTheme.DrawStatusBadge(e.Graphics, e.CellBounds, status, statusBadgeFont ?? usageGrid.Font, tone);
            e.Handled = true;
        }

        private void PaintReportStatusCell(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.ColumnIndex != 3 || e.RowIndex < 0) return;
            var status = e.Value as string ?? string.Empty;
            if (string.IsNullOrWhiteSpace(status)) return;

            var selected = (e.State & DataGridViewElementStates.Selected) != 0;
            var rowBg = selected
                ? reportsGrid.DefaultCellStyle.SelectionBackColor
                : (e.RowIndex % 2 == 1 ? reportsGrid.AlternatingRowsDefaultCellStyle.BackColor : reportsGrid.DefaultCellStyle.BackColor);

            using (var bgBrush = new SolidBrush(rowBg))
                e.Graphics.FillRectangle(bgBrush, e.CellBounds);
            using (var linePen = new Pen(AppTheme.GridLineColor))
                e.Graphics.DrawLine(linePen, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);

            var tone = status.IndexOf("Analyzed", StringComparison.OrdinalIgnoreCase) >= 0 ? StatusTone.Success
                : (status.IndexOf("Failed", StringComparison.OrdinalIgnoreCase) >= 0 || status.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0) ? StatusTone.Error
                : (status.IndexOf("Scanning", StringComparison.OrdinalIgnoreCase) >= 0 || status.IndexOf("Pending", StringComparison.OrdinalIgnoreCase) >= 0) ? StatusTone.Info
                : status.IndexOf("Partial", StringComparison.OrdinalIgnoreCase) >= 0 ? StatusTone.Warning
                : StatusTone.Neutral;
            AppTheme.DrawStatusBadge(e.Graphics, e.CellBounds, status, statusBadgeFont ?? reportsGrid.Font, tone);
            e.Handled = true;
        }

        public void SetModelContext(PowerBiWorkspaceItem workspace, PowerBiSemanticModelItem model, TabularModelHandler handler, bool loadImmediately)
        {
            var serverConnection = handler?.Database?.Server?.ConnectionString ?? handler?.ConnectionInfo;
            var next = ModelContext.FromPowerBi(workspace, model, serverConnection, handler?.Database?.ID, handler?.Database?.Name);
            ApplyModelContext(next, loadImmediately);
        }

        public void SetModelContextFromHandler(TabularModelHandler handler, bool loadImmediately)
        {
            var next = ModelContext.FromHandler(handler);
            ApplyModelContext(next, loadImmediately);
        }

        public void ClearModelContext()
        {
            ApplyModelContext(null, loadImmediately: false);
        }

        public void OnPowerBiAuthChanged(bool isTabVisible)
        {
            if (currentContext == null || !currentContext.IsPowerBiService) return;
            CancelActiveWork();
            loadGeneration++;
            isLoading = false;
            progressText = null;
            ResetScanResults();

            RenderLocalSummary();
            if (powerBiService != null && powerBiService.IsSignedIn)
            {
                ClearBanner();
                lblReportsInfo.Text = "Click \"Scan Reports & Usage\" to discover normal and paginated Power BI reports pointing to this semantic model.";
                if (isTabVisible)
                    _ = ReloadOverviewAsync();
            }
            else
            {
                lblReportsInfo.Text = "Sign in to Power BI to discover connected reports and analyze usage.";
                ShowBanner("Sign in to Power BI to load service data sources and connected reports.");
            }
            UpdateHeader();
        }

        public void OnTabActivated()
        {
            if (currentContext == null) return;
            RenderLocalSummary();
            if (currentContext.IsPowerBiService && powerBiService?.IsSignedIn == true && !isLoading && currentUsage == null)
                _ = ReloadOverviewAsync();
        }

        private void ApplyModelContext(ModelContext next, bool loadImmediately)
        {
            CancelActiveWork();
            loadGeneration++;
            isLoading = false;
            progressText = null;
            currentContext = next;
            currentSummary = null;
            ResetScanResults();
            ClearBanner();

            if (currentContext == null)
            {
                emptyStateLabel.Visible = true;
                contentHost.Visible = false;
                dataSourcesGrid.Rows.Clear();
                UpdateHeader();
                return;
            }

            emptyStateLabel.Visible = false;
            contentHost.Visible = true;
            RenderLocalSummary();

            if (!currentContext.IsPowerBiService)
            {
                lblReportsInfo.Text = "Connect to a Power BI Service semantic model to discover connected reports and analyze usage.";
                ShowBanner("Local or non-Power BI Service model: showing model summary and metadata data sources only.");
            }
            else if (powerBiService == null || !powerBiService.IsSignedIn)
            {
                lblReportsInfo.Text = "Sign in to Power BI to discover connected reports and analyze usage.";
                ShowBanner("Sign in to Power BI to load service data sources and connected reports.");
            }
            else
            {
                lblReportsInfo.Text = "Click \"Scan Reports & Usage\" to discover normal and paginated Power BI reports pointing to this semantic model.";
            }

            UpdateHeader();
            if (loadImmediately && currentContext.IsPowerBiService && powerBiService?.IsSignedIn == true)
                _ = ReloadOverviewAsync();
        }

        private void ResetScanResults()
        {
            discoveredReports.Clear();
            checkedUsageObjects.Clear();
            currentUsage = null;
            reportsGrid.Rows.Clear();
            usageGrid.Rows.Clear();
            lblUsageWarning.Visible = false;
            lblUsageWarning.Text = string.Empty;
            lblUsageCounts.Text = string.Empty;
            usageVisualPanel.SetData(null, null);
            UpdateUsageActionButtons();
        }

        private void RenderLocalSummary()
        {
            var handler = getHandler?.Invoke();
            var summary = ModelOverviewSummary.FromModel(handler?.Model, currentContext?.ModelName);
            currentSummary = summary;
            DisplaySummary(summary);
        }

        private void DisplaySummary(ModelOverviewSummary summary)
        {
            if (summary == null)
            {
                foreach (var (_, val, _) in metricCards) val.Text = "0";
                dataSourcesGrid.Rows.Clear();
                return;
            }

            var values = new[]
            {
                summary.TableCount,
                summary.ColumnCount,
                summary.MeasureCount,
                summary.RelationshipCount,
                summary.CalculationGroupCount,
                summary.SharedExpressionCount,
                summary.RoleCount,
                summary.PartitionCount
            };

            for (var i = 0; i < Math.Min(values.Length, metricCards.Count); i++)
                metricCards[i].Value.Text = values[i].ToString("N0");

            dataSourcesGrid.Rows.Clear();
            foreach (var ds in summary.DataSources)
                dataSourcesGrid.Rows.Add(ds.Name, ds.Kind, ds.Origin, ds.Details);
        }

        public async Task ReloadOverviewAsync()
        {
            var context = currentContext;
            if (context == null) return;

            RenderLocalSummary();
            if (!context.IsPowerBiService || powerBiService == null || !powerBiService.IsSignedIn)
            {
                UpdateHeader();
                return;
            }

            CancelActiveWork();
            var cts = new CancellationTokenSource();
            activeCts = cts;
            var gen = ++loadGeneration;
            isLoading = true;
            progressText = "Loading Power BI Service data sources…";
            ClearBanner();
            UpdateHeader();

            try
            {
                if (!await EnsureResolvedContextAsync(context, gen, cts.Token))
                    return;

                var serviceSources = await powerBiService.GetDatasetDatasourcesAsync(
                    context.WorkspaceId, context.DatasetId, cts.Token);
                if (IsDisposed || gen != loadGeneration || cts.IsCancellationRequested) return;

                if (currentSummary != null)
                {
                    currentSummary = currentSummary.WithServiceDatasources(serviceSources);
                    DisplaySummary(currentSummary);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!IsDisposed && gen == loadGeneration)
                    ShowBanner("Could not load Power BI Service data sources: " + ex.Message);
            }
            finally
            {
                if (!IsDisposed && gen == loadGeneration)
                {
                    isLoading = false;
                    progressText = null;
                    UpdateHeader();
                }
            }
        }

        public async Task ScanReportsAndUsageAsync()
        {
            var context = currentContext;
            var handler = getHandler?.Invoke();
            if (context == null || handler?.Model == null || !context.IsPowerBiService || powerBiService == null || !powerBiService.IsSignedIn)
                return;

            CancelActiveWork();
            var cts = new CancellationTokenSource();
            activeCts = cts;
            var gen = ++loadGeneration;
            isLoading = true;
            progressText = "Starting scan…";
            ResetScanResults();
            ClearBanner();
            UpdateHeader();

            try
            {
                RenderLocalSummary();
                if (!await EnsureResolvedContextAsync(context, gen, cts.Token))
                {
                    ShowBanner("Could not resolve this semantic model in Power BI Service.");
                    return;
                }

                // Refresh Power BI Service data sources
                try
                {
                    var serviceSources = await powerBiService.GetDatasetDatasourcesAsync(
                        context.WorkspaceId, context.DatasetId, cts.Token);
                    if (!IsDisposed && gen == loadGeneration && currentSummary != null)
                    {
                        currentSummary = currentSummary.WithServiceDatasources(serviceSources);
                        DisplaySummary(currentSummary);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { }

                // 1. Discover connected normal & paginated reports across accessible workspaces
                var includeMyWorkspace = chkScanMyWorkspace.Checked;
                var discovery = await powerBiService.DiscoverConnectedReportsAsync(
                    context.WorkspaceName,
                    context.DatasetId,
                    context.ModelName,
                    msg => ReportProgressOnUi(gen, msg),
                    cts.Token,
                    includeMyWorkspace: includeMyWorkspace);

                if (IsDisposed || gen != loadGeneration || cts.IsCancellationRequested) return;

                discoveredReports = discovery.Reports;
                var allWarnings = new List<string>(discovery.Warnings);

                // Let the user choose which discovered workspaces to analyze before downloading report definitions.
                if (discoveredReports.Count > 0)
                {
                    var groups = discoveredReports
                        .GroupBy(r => (Id: r.WorkspaceId ?? string.Empty, Name: string.IsNullOrWhiteSpace(r.WorkspaceName) ? "My Workspace" : r.WorkspaceName))
                        .OrderBy(g => g.Key.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(g => new WorkspaceScanChoice(g.Key.Id, g.Key.Name, g.ToList()))
                        .ToList();

                    ReportProgressOnUi(gen, "Waiting for workspace selection…");
                    using (var wsDlg = new SelectWorkspacesToScanDialog(groups))
                    {
                        if (wsDlg.ShowDialog(FindForm()) != DialogResult.OK)
                        {
                            ShowBanner("Report scan cancelled.");
                            return;
                        }

                        var selectedIds = new HashSet<string>(wsDlg.SelectedWorkspaceKeys, StringComparer.OrdinalIgnoreCase);
                        foreach (var g in groups)
                        {
                            if (!selectedIds.Contains(g.Key))
                                allWarnings.Add($"Excluded workspace \"{g.WorkspaceName}\" ({g.Reports.Count:N0} report{(g.Reports.Count == 1 ? "" : "s")} skipped by user)");
                        }

                        discoveredReports = groups
                            .Where(g => selectedIds.Contains(g.Key))
                            .SelectMany(g => g.Reports)
                            .ToList();
                    }
                }

                var allDirectRefs = new List<ReportObjectReference>();
                var reportStatuses = new Dictionary<PowerBiReportItem, string>();

                // 2. Export & parse each matched report (bounded concurrency = 6)
                var concurrency = new SemaphoreSlim(6);
                var sync = new object();
                var analyzedCount = 0;

                var exportTasks = discoveredReports.Select(async report =>
                {
                    await concurrency.WaitAsync(cts.Token).ConfigureAwait(false);
                    try
                    {
                        cts.Token.ThrowIfCancellationRequested();
                        List<ReportObjectReference> refs = null;
                        string parseError = null;
                        string failureReason = null;

                        if (report.IsPaginated)
                        {
                            var exported = await powerBiService.ExportReportAsync(report, cancellation: cts.Token).ConfigureAwait(false);
                            if (exported.Succeeded)
                                refs = RdlReportParser.ParseRdlBytes(exported.Bytes, report.Name, report.WorkspaceName, out parseError);
                            else
                                failureReason = exported.FailureReason;
                        }
                        else
                        {
                            // Prefer Fabric Get Report Definition (supports PBIR, PBIR-Legacy, Direct Lake,
                            // Git-integrated, browser-created, and rebound live-connected reports without downloading DataModel).
                            var fabricDef = await powerBiService.GetFabricReportDefinitionAsync(report, cancellation: cts.Token).ConfigureAwait(false);
                            if (fabricDef.Succeeded)
                            {
                                refs = PbixLayoutParser.ParseFabricDefinitionParts(fabricDef.Parts, report.Name, report.WorkspaceName, out parseError);
                            }
                            else if (!cts.Token.IsCancellationRequested)
                            {
                                // Fall back to legacy Power BI Export API (e.g. non-Fabric Pro workspaces).
                                var exported = await powerBiService.ExportReportAsync(report, cancellation: cts.Token).ConfigureAwait(false);
                                if (exported.Succeeded)
                                    refs = PbixLayoutParser.ParsePbixBytes(exported.Bytes, report.Name, report.WorkspaceName, out parseError);
                                else
                                    failureReason = $"{fabricDef.FailureReason}; PBIX export fallback: {exported.FailureReason}";
                            }
                        }

                        if (!string.IsNullOrEmpty(failureReason))
                        {
                            lock (sync)
                            {
                                reportStatuses[report] = "Failed: " + failureReason;
                                allWarnings.Add($"Report \"{report.Name}\" ({report.WorkspaceName}): {failureReason}");
                            }
                            return;
                        }

                        lock (sync)
                        {
                            if (!string.IsNullOrEmpty(parseError))
                            {
                                reportStatuses[report] = "Failed: " + parseError;
                                allWarnings.Add($"Report \"{report.Name}\" ({report.WorkspaceName}): {parseError}");
                            }
                            else if (refs != null)
                            {
                                allDirectRefs.AddRange(refs);
                                reportStatuses[report] = $"Analyzed ({refs.Count:N0} ref{(refs.Count == 1 ? "" : "s")})";
                            }
                        }
                    }
                    finally
                    {
                        var done = Interlocked.Increment(ref analyzedCount);
                        ReportProgressOnUi(gen, $"Analyzing reports ({done}/{discoveredReports.Count})...");
                        concurrency.Release();
                    }
                }).ToList();

                await Task.WhenAll(exportTasks);
                if (IsDisposed || gen != loadGeneration || cts.IsCancellationRequested) return;

                // 3. Populate Connected Reports grid (including discovery warnings so every failed workspace/report is visible)
                reportsGrid.Rows.Clear();
                foreach (var r in discoveredReports)
                {
                    var st = reportStatuses.TryGetValue(r, out var s) ? s : "Unknown";
                    reportsGrid.Rows.Add(
                        r.Name,
                        r.IsPaginated ? "Paginated Report" : "Power BI Report",
                        r.WorkspaceName,
                        st);
                }
                foreach (var dw in discovery.Warnings)
                {
                    reportsGrid.Rows.Add("(Discovery warning)", "Workspace / Report", "—", dw);
                }

                var myWsNote = includeMyWorkspace ? "My Workspace included" : "My Workspace excluded";
                if (discoveredReports.Count == 0)
                {
                    lblReportsInfo.Text = $"No connected reports found ({discovery.WorkspacesScanned:N0} workspace(s) and {discovery.PaginatedReportsChecked:N0} paginated report(s) inspected; {myWsNote}).";
                    allWarnings.Add("No connected reports were found in accessible workspaces — Unused counts reflect only scanned workspaces.");
                }
                else
                {
                    var normalCount = discoveredReports.Count(r => !r.IsPaginated);
                    var paginatedCount = discoveredReports.Count(r => r.IsPaginated);
                    var wsCount = discoveredReports.Select(r => r.WorkspaceId ?? string.Empty).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    lblReportsInfo.Text = $"Found {discoveredReports.Count:N0} connected report(s) ({normalCount:N0} Power BI, {paginatedCount:N0} Paginated) across {wsCount:N0} workspace(s) · {discovery.WorkspacesScanned:N0} workspace(s) & {discovery.PaginatedReportsChecked:N0} paginated report(s) inspected ({myWsNote}).";
                }
                AutoSizeGridColumns(reportsGrid, hasCheckboxColumn: false);

                // 4. Run Direct / Indirect / Unused analysis on the active model
                ReportProgressOnUi(gen, "Computing indirect dependencies…");
                var currentModel = getHandler?.Invoke()?.Model;
                if (currentModel == null || IsDisposed || gen != loadGeneration) return;

                currentUsage = ModelUsageAnalyzer.Analyze(currentModel, allDirectRefs, allWarnings);

                if (!currentUsage.IsComplete)
                {
                    var allWarningLines = string.Join(Environment.NewLine, currentUsage.Warnings.Select(w => "• " + w));
                    var warnMsg = $"Incomplete analysis ({currentUsage.Warnings.Count:N0} warning{(currentUsage.Warnings.Count == 1 ? "" : "s")}) — objects marked Unused may still be used in skipped workspaces/reports:" +
                        Environment.NewLine + allWarningLines;
                    lblUsageWarning.Text = warnMsg;
                    lblUsageWarning.Visible = true;
                    ShowBanner($"Incomplete analysis ({currentUsage.Warnings.Count:N0} warning{(currentUsage.Warnings.Count == 1 ? "" : "s")}): " + string.Join(" | ", currentUsage.Warnings));
                }
                else
                {
                    lblUsageWarning.Visible = false;
                    ClearBanner();
                }

                usageVisualPanel.SetData(currentUsage, discoveredReports);
                PopulateUsageGrid();
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed && gen == loadGeneration)
                    ShowBanner("Report scan cancelled.");
            }
            catch (Exception ex)
            {
                if (!IsDisposed && gen == loadGeneration)
                    ShowBanner("Could not scan Power BI reports: " + ex.Message);
            }
            finally
            {
                if (!IsDisposed && gen == loadGeneration)
                {
                    isLoading = false;
                    progressText = null;
                    UpdateHeader();
                }
            }
        }

        private void PopulateUsageGrid()
        {
            usageGrid.Rows.Clear();
            if (currentUsage == null)
            {
                lblUsageCounts.Text = string.Empty;
                UpdateUsageActionButtons();
                return;
            }

            var statusFilter = cmbStatusFilter.SelectedIndex; // 0=All, 1=Unused, 2=Direct, 3=Indirect
            var typeFilter = cmbTypeFilter.SelectedIndex;     // 0=All, 1=Table, 2=Column, 3=Measure
            var search = (txtUsageSearch.Text ?? string.Empty).Trim();

            var filtered = currentUsage.Items.Where(item =>
            {
                if (item.Target == null || item.Target.IsRemoved) return false;
                if (statusFilter == 1 && item.Status != UsageStatus.Unused) return false;
                if (statusFilter == 2 && item.Status != UsageStatus.Direct) return false;
                if (statusFilter == 3 && item.Status != UsageStatus.Indirect) return false;

                if (typeFilter == 1 && item.ObjectKind != "Table") return false;
                if (typeFilter == 2 && item.ObjectKind != "Column") return false;
                if (typeFilter == 3 && item.ObjectKind != "Measure") return false;

                if (!string.IsNullOrEmpty(search) &&
                    item.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    item.TableName.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                    return false;

                return true;
            }).ToList();

            usageGrid.SuspendLayout();
            try
            {
                foreach (var item in filtered)
                {
                    var isHidden = (item.Target as IHideableObject)?.IsHidden ?? item.IsHidden;
                    var isChecked = checkedUsageObjects.Contains(item.Target);
                    var idx = usageGrid.Rows.Add(
                        isChecked,
                        item.Name,
                        item.ObjectKind,
                        item.TableName,
                        isHidden ? "Yes" : "No",
                        item.Status.ToString(),
                        item.SummaryText);
                    usageGrid.Rows[idx].Tag = item;
                }
            }
            finally
            {
                usageGrid.ResumeLayout();
            }

            lblUsageCounts.Text = $"{filtered.Count:N0} shown · Direct: {currentUsage.DirectCount:N0} · Indirect: {currentUsage.IndirectCount:N0} · Unused: {currentUsage.UnusedCount:N0}";
            AutoSizeGridColumns(usageGrid, hasCheckboxColumn: true);
            LayoutUsageFilterBar();
            UpdateUsageActionButtons();
        }

        private void AutoSizeGridColumns(DataGridView grid, bool hasCheckboxColumn)
        {
            if (grid == null || grid.IsDisposed || grid.Columns.Count == 0) return;

            var scale = DeviceDpi / 96.0;
            var padding = Math.Max(18, (int)Math.Round(22 * scale));
            var minColWidth = Math.Max(54, (int)Math.Round(60 * scale));
            var maxMidColWidth = Math.Max(320, (int)Math.Round(420 * scale));
            var maxLastColWidth = Math.Max(420, (int)Math.Round(680 * scale));
            var checkColWidth = Math.Max(32, (int)Math.Round(34 * scale));

            var cellFont = grid.DefaultCellStyle.Font ?? grid.Font;
            var headerFont = grid.ColumnHeadersDefaultCellStyle.Font ?? grid.Font;
            var widths = new int[grid.Columns.Count];

            // Cap measurement sample to keep large grids instantaneous while still covering visible + representative rows.
            var rowCount = grid.Rows.Count;
            var maxRowsToMeasure = Math.Min(rowCount, 600);

            for (var c = 0; c < grid.Columns.Count; c++)
            {
                if (hasCheckboxColumn && c == 0)
                {
                    widths[c] = checkColWidth;
                    continue;
                }

                var headerText = grid.Columns[c].HeaderText ?? string.Empty;
                var best = TextRenderer.MeasureText(headerText, headerFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;

                for (var r = 0; r < maxRowsToMeasure; r++)
                {
                    var val = grid.Rows[r].Cells[c].Value?.ToString();
                    if (string.IsNullOrEmpty(val)) continue;
                    var w = TextRenderer.MeasureText(val, cellFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                    if (w > best) best = w;
                }

                var isLast = c == grid.Columns.Count - 1;
                var cap = isLast ? maxLastColWidth : maxMidColWidth;
                widths[c] = Math.Max(minColWidth, Math.Min(cap, best));
            }

            // If total width is narrower than the grid's visible client area, let the last column absorb the remaining space cleanly.
            var scrollbarReserve = SystemInformation.VerticalScrollBarWidth + 4;
            var available = grid.ClientSize.Width - scrollbarReserve;
            var total = widths.Sum();
            if (available > total && widths.Length > 0)
            {
                var lastIdx = widths.Length - 1;
                if (!hasCheckboxColumn || lastIdx > 0)
                    widths[lastIdx] += available - total;
            }

            for (var c = 0; c < grid.Columns.Count; c++)
            {
                if (grid.Columns[c].Width != widths[c])
                    grid.Columns[c].Width = widths[c];
            }
        }

        private List<ModelObjectUsage> GetSelectedUsageItems()
        {
            if (currentUsage == null) return new List<ModelObjectUsage>();
            if (checkedUsageObjects.Count > 0)
            {
                return currentUsage.Items
                    .Where(i => i.Target != null && !i.Target.IsRemoved && checkedUsageObjects.Contains(i.Target))
                    .ToList();
            }

            return usageGrid.SelectedRows
                .Cast<DataGridViewRow>()
                .Select(r => r.Tag as ModelObjectUsage)
                .Where(i => i?.Target != null && !i.Target.IsRemoved)
                .ToList();
        }

        private void SetAllVisibleChecked(bool isChecked)
        {
            foreach (DataGridViewRow row in usageGrid.Rows)
            {
                if (row.Tag is ModelObjectUsage item && item.Target != null)
                {
                    row.Cells[0].Value = isChecked;
                    if (isChecked) checkedUsageObjects.Add(item.Target);
                    else checkedUsageObjects.Remove(item.Target);
                }
            }
            UpdateUsageActionButtons();
        }

        private void UpdateUsageActionButtons()
        {
            var hasRows = usageGrid.Rows.Count > 0;
            btnSelectAllVisible.Enabled = hasRows;
            btnClearSelection.Enabled = checkedUsageObjects.Count > 0;
            UpdateUsageDetailsPanel();

            var selected = GetSelectedUsageItems();
            var handler = getHandler?.Invoke();
            var canHide = handler != null && ModelUsageActions.PrepareHide(handler, selected).Any(p => p.CanApply);
            var canDelete = handler != null && ModelUsageActions.PrepareDelete(handler, selected).Any(p => p.CanApply);

            btnHideSelected.Text = $"Hide Selected ({selected.Count})";
            btnDeleteSelected.Text = $"Delete Selected ({selected.Count})";
            btnHideSelected.Enabled = canHide;
            btnDeleteSelected.Enabled = canDelete;
            LayoutUsageActionBar();
        }

        private void ExecuteUsageAction(bool isDelete)
        {
            var handler = getHandler?.Invoke();
            if (handler == null || currentUsage == null) return;

            var selected = GetSelectedUsageItems();
            if (selected.Count == 0) return;

            var preview = isDelete
                ? ModelUsageActions.PrepareDelete(handler, selected)
                : ModelUsageActions.PrepareHide(handler, selected);
            if (!preview.Any(p => p.CanApply)) return;

            var hasUsedSelection = selected.Any(s => s.Status == UsageStatus.Direct || s.Status == UsageStatus.Indirect);
            List<ITabularNamedObject> extraDeletes = null;

            if (isDelete)
            {
                var applicableTargets = preview
                    .Where(p => p.CanApply && p.Usage?.Target != null && !p.Usage.Target.IsRemoved)
                    .Select(p => p.Usage.Target)
                    .ToList();

                var impacts = DeleteImpactAnalyzer.Analyze(handler.Model, applicableTargets);
                if (impacts.Count > 0)
                {
                    var warnLines = new List<string>();
                    if (!currentUsage.IsComplete)
                        warnLines.Add("Warning: Report analysis was incomplete — some objects marked Unused may still be used in skipped reports.");
                    if (hasUsedSelection)
                        warnLines.Add("Warning: One or more selected objects are currently classified as Direct or Indirect.");
                    var skippedCount = preview.Count - applicableTargets.Count;
                    if (skippedCount > 0)
                        warnLines.Add($"{skippedCount} selected object(s) cannot be deleted and will be skipped.");

                    var summary = applicableTargets.Count == 1
                        ? $"\"{applicableTargets[0].Name}\""
                        : $"{applicableTargets.Count} selected objects";

                    using (var impactDlg = new DeleteImpactDialog(summary, applicableTargets.Count, impacts, string.Join(Environment.NewLine, warnLines)))
                    {
                        if (impactDlg.ShowDialog(FindForm()) != DialogResult.OK)
                            return;
                        extraDeletes = impactDlg.AdditionalObjectsToDelete;
                    }
                }
                else
                {
                    using (var dlg = new UsageActionConfirmDialog(isDelete: true, preview, currentUsage.IsComplete, hasUsedSelection))
                    {
                        if (dlg.ShowDialog(FindForm()) != DialogResult.OK)
                            return;
                    }
                }
            }
            else
            {
                using (var dlg = new UsageActionConfirmDialog(isDelete: false, preview, currentUsage.IsComplete, hasUsedSelection))
                {
                    if (dlg.ShowDialog(FindForm()) != DialogResult.OK)
                        return;
                }
            }

            if (isDelete)
            {
                if (extraDeletes != null && extraDeletes.Count > 0)
                {
                    var primaryTargets = preview
                        .Where(p => p.CanApply && p.Usage?.Target != null && !p.Usage.Target.IsRemoved)
                        .Select(p => p.Usage.Target);
                    DeleteImpactAnalyzer.ExecuteDeleteWithExtras(handler, primaryTargets, extraDeletes, "Delete unused objects");
                }
                else
                {
                    ModelUsageActions.ApplyDelete(handler, preview);
                }
            }
            else
            {
                ModelUsageActions.ApplyHide(handler, preview);
            }

            checkedUsageObjects.RemoveWhere(o => o.IsRemoved);
            RenderLocalSummary();
            usageVisualPanel.SetData(currentUsage, discoveredReports);
            PopulateUsageGrid();
        }

        private void SelectUsageFiltersAndOpen(string statusFilter, string typeFilter)
        {
            var statusItems = new[] { "All", "Unused", "Direct", "Indirect" };
            var statusIdx = Array.FindIndex(statusItems, s => string.Equals(s, statusFilter, StringComparison.OrdinalIgnoreCase));
            cmbStatusFilter.SelectedIndex = statusIdx >= 0 ? statusIdx : 0;

            var typeItems = new[] { "All", "Table", "Column", "Measure" };
            var typeIdx = Array.FindIndex(typeItems, s => string.Equals(s, typeFilter, StringComparison.OrdinalIgnoreCase));
            cmbTypeFilter.SelectedIndex = typeIdx >= 0 ? typeIdx : 0;

            PopulateUsageGrid();
            sectionTabs.SelectedTab = pgUsage;
        }

        private void NavigateToSelectedUsageObject()
        {
            var selected = usageGrid.CurrentRow?.Tag as ModelObjectUsage;
            if (selected?.Target != null && !selected.Target.IsRemoved)
                UIController.Current?.Goto(selected.Target);
        }

        private void OpenSelectedUsageObjectLineage()
        {
            var selected = usageGrid.CurrentRow?.Tag as ModelObjectUsage;
            if (selected?.Target != null && !selected.Target.IsRemoved)
                FormMain.Singleton?.ShowLineage(selected.Target);
        }

        private async Task<bool> EnsureResolvedContextAsync(ModelContext context, int gen, CancellationToken cancellation)
        {
            if (!string.IsNullOrWhiteSpace(context.DatasetId))
                return true;

            var resolved = await powerBiService.ResolveSemanticModelAsync(
                context.ServerConnection, context.DatabaseId, context.DatabaseName);
            cancellation.ThrowIfCancellationRequested();
            if (IsDisposed || gen != loadGeneration) return false;

            if (resolved == null) return false;
            context.WorkspaceId = resolved.Value.Workspace.Id;
            context.WorkspaceName = resolved.Value.Workspace.Name;
            context.DatasetId = resolved.Value.Model.Id;
            context.ModelName = resolved.Value.Model.Name;
            return true;
        }

        private void ReportProgressOnUi(int gen, string message)
        {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => ReportProgressOnUi(gen, message))); } catch { }
                return;
            }
            if (gen != loadGeneration) return;
            progressText = message;
            UpdateHeader();
        }

        private void CancelActiveWork()
        {
            if (activeCts != null)
            {
                try { activeCts.Cancel(); } catch { }
                activeCts.Dispose();
                activeCts = null;
            }
        }

        private void UpdateHeader()
        {
            if (currentContext == null)
                summaryLabel.Text = "No model loaded";
            else if (isLoading && !string.IsNullOrWhiteSpace(progressText))
                summaryLabel.Text = $"{currentContext.ModelName} · {progressText}";
            else
                summaryLabel.Text = string.IsNullOrWhiteSpace(currentContext.WorkspaceName)
                    ? currentContext.ModelName
                    : $"{currentContext.WorkspaceName} / {currentContext.ModelName}";

            var canScan = !isLoading && currentContext != null && currentContext.IsPowerBiService && powerBiService?.IsSignedIn == true;
            refreshButton.Enabled = !isLoading && currentContext != null;
            scanButton.Enabled = canScan;
            chkScanMyWorkspace.Enabled = canScan;
            cancelButton.Visible = isLoading;
            cancelButton.Enabled = isLoading;
            LayoutHeaderBar();
        }

        private void ShowBanner(string message)
        {
            if (IsDisposed || Disposing) return;
            statusBanner.Text = message;
            statusBanner.Visible = !string.IsNullOrWhiteSpace(message);
        }

        private void ClearBanner()
        {
            if (IsDisposed || Disposing) return;
            statusBanner.Text = string.Empty;
            statusBanner.Visible = false;
        }

        private sealed class UsageOverviewVisualPanel : Panel
        {
            private sealed class HitRegion
            {
                public Rectangle Bounds;
                public string StatusFilter;
                public string TypeFilter;
            }

            private UsageAnalysisResult usage;
            private List<PowerBiReportItem> reports = new List<PowerBiReportItem>();
            private readonly List<HitRegion> hitRegions = new List<HitRegion>();
            private HitRegion hoveredRegion;

            private Font titleFont;
            private Font bigPctFont;
            private Font labelFont;
            private Font mutedFont;

            public event Action<string, string> FilterRequested;

            public UsageOverviewVisualPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

                titleFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.5f);
                bigPctFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 16f);
                labelFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 8.75f);
                mutedFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 8.25f);

                UpdateHeight();
                MouseMove += OnPanelMouseMove;
                MouseLeave += (s, e) =>
                {
                    if (hoveredRegion != null)
                    {
                        hoveredRegion = null;
                        Cursor = Cursors.Default;
                        Invalidate();
                    }
                };
                MouseClick += OnPanelMouseClick;
                Disposed += (s, e) =>
                {
                    titleFont?.Dispose();
                    bigPctFont?.Dispose();
                    labelFont?.Dispose();
                    mutedFont?.Dispose();
                };
            }

            public void SetData(UsageAnalysisResult usageResult, List<PowerBiReportItem> connectedReports)
            {
                usage = usageResult;
                reports = connectedReports != null ? new List<PowerBiReportItem>(connectedReports) : new List<PowerBiReportItem>();
                hoveredRegion = null;
                UpdateHeight();
                Invalidate();
            }

            public void ApplyTheme()
            {
                BackColor = AppTheme.IsDark ? AppTheme.Window : SystemColors.Window;
                Invalidate();
            }

            private void UpdateHeight()
            {
                var scale = DeviceDpi / 96.0;
                Height = usage == null
                    ? Math.Max(46, (int)Math.Round(52 * scale))
                    : Math.Max(148, (int)Math.Round(160 * scale));
            }

            private void OnPanelMouseMove(object sender, MouseEventArgs e)
            {
                HitRegion found = null;
                foreach (var r in hitRegions)
                {
                    if (r.Bounds.Contains(e.Location))
                    {
                        found = r;
                        break;
                    }
                }
                if (found != hoveredRegion)
                {
                    hoveredRegion = found;
                    Cursor = found != null ? Cursors.Hand : Cursors.Default;
                    Invalidate();
                }
            }

            private void OnPanelMouseClick(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                foreach (var r in hitRegions)
                {
                    if (r.Bounds.Contains(e.Location))
                    {
                        FilterRequested?.Invoke(r.StatusFilter, r.TypeFilter);
                        return;
                    }
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var dark = AppTheme.IsDark;
                var bg = dark ? AppTheme.Window : SystemColors.Window;
                var cardBg = dark ? AppTheme.Surface : AppTheme.LightSurface;
                var hoverBg = dark ? AppTheme.Raised : Color.FromArgb(236, 240, 246);
                var borderCol = AppTheme.DividerColor;
                var textCol = dark ? AppTheme.Text : SystemColors.ControlText;
                var mutedCol = dark ? AppTheme.Muted : AppTheme.LightMuted;
                var directCol = dark ? Color.FromArgb(106, 209, 134) : Color.FromArgb(16, 124, 65);
                var indirectCol = AppTheme.AccentColor;
                var unusedCol = dark ? Color.FromArgb(240, 190, 90) : Color.FromArgb(157, 93, 0);
                var trackCol = dark ? Color.FromArgb(46, 52, 62) : Color.FromArgb(228, 232, 238);

                g.Clear(bg);
                hitRegions.Clear();

                var scale = (float)(DeviceDpi / 96.0);
                var padBottom = (int)Math.Round(10 * scale);
                var fullRect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - padBottom - 1));

                if (usage == null)
                {
                    DrawRoundedCard(g, fullRect, cardBg, borderCol);
                    var textRect = new Rectangle(fullRect.X + 12, fullRect.Y, Math.Max(1, fullRect.Width - 24), fullRect.Height);
                    TextRenderer.DrawText(
                        g,
                        "Report Usage & Cleanup Summary — Click \"Scan Reports & Usage\" to analyze connected reports and identify unused tables, columns, and measures.",
                        labelFont,
                        textRect,
                        mutedCol,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    return;
                }

                var activeItems = usage.Items.Where(i => i.Target == null || !i.Target.IsRemoved).ToList();
                var total = activeItems.Count;
                var direct = activeItems.Count(i => i.Status == UsageStatus.Direct);
                var indirect = activeItems.Count(i => i.Status == UsageStatus.Indirect);
                var unused = activeItems.Count(i => i.Status == UsageStatus.Unused);
                var used = direct + indirect;
                var usedPct = total > 0 ? (used * 100.0 / total) : 0.0;

                var gap = (int)Math.Round(10 * scale);
                var leftW = Math.Max(220, (fullRect.Width - gap) * 46 / 100);
                var leftCard = new Rectangle(fullRect.X, fullRect.Y, leftW, fullRect.Height);
                var rightCard = new Rectangle(leftCard.Right + gap, fullRect.Y, Math.Max(200, fullRect.Right - leftCard.Right - gap), fullRect.Height);

                // --- Left Card: Overall Usage Coverage ---
                DrawRoundedCard(g, leftCard, cardBg, borderCol);
                var pad = (int)Math.Round(12 * scale);
                var innerLeft = leftCard.X + pad;
                var innerWidth = Math.Max(40, leftCard.Width - pad * 2);

                var normalCount = reports.Count(r => !r.IsPaginated);
                var paginatedCount = reports.Count(r => r.IsPaginated);
                var reportBadge = $"{reports.Count:N0} report{(reports.Count == 1 ? "" : "s")} ({normalCount:N0} PBI, {paginatedCount:N0} Paginated)";

                TextRenderer.DrawText(g, "Model Usage Coverage", titleFont, new Rectangle(innerLeft, leftCard.Y + 8, innerWidth, 20), textCol, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, reportBadge, mutedFont, new Rectangle(innerLeft, leftCard.Y + 9, innerWidth, 20), mutedCol, TextFormatFlags.Right | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                var pctText = $"{usedPct:0.#}% Used";
                var pctSize = TextRenderer.MeasureText(g, pctText, bigPctFont, new Size(innerWidth, 32), TextFormatFlags.NoPadding);
                var pctY = leftCard.Y + (int)Math.Round(32 * scale);
                TextRenderer.DrawText(g, pctText, bigPctFont, new Point(innerLeft, pctY), textCol, TextFormatFlags.NoPadding);

                var subStat = $"{used:N0} used · {unused:N0} unused of {total:N0} objects";
                if (!usage.IsComplete) subStat += " (incomplete)";
                TextRenderer.DrawText(
                    g,
                    subStat,
                    mutedFont,
                    new Rectangle(innerLeft + pctSize.Width + 8, pctY + 7, Math.Max(20, innerWidth - pctSize.Width - 8), 20),
                    usage.IsComplete ? mutedCol : unusedCol,
                    TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                var barY = leftCard.Y + (int)Math.Round(68 * scale);
                var barH = Math.Max(10, (int)Math.Round(12 * scale));
                var mainBarRect = new Rectangle(innerLeft, barY, innerWidth, barH);
                DrawStackedBar(g, mainBarRect, direct, indirect, unused, directCol, indirectCol, unusedCol, trackCol);

                // Interactive legend chips underneath
                var legendY = barY + barH + (int)Math.Round(14 * scale);
                var legendH = (int)Math.Round(24 * scale);
                var chipW = Math.Max(60, (innerWidth - 12) / 3);
                var legends = new[]
                {
                    (Label: "Direct", Count: direct, Color: directCol, Status: "Direct"),
                    (Label: "Indirect", Count: indirect, Color: indirectCol, Status: "Indirect"),
                    (Label: "Unused", Count: unused, Color: unusedCol, Status: "Unused")
                };

                for (var i = 0; i < legends.Length; i++)
                {
                    var chipRect = new Rectangle(innerLeft + i * (chipW + 6), legendY, chipW, legendH);
                    var region = new HitRegion { Bounds = chipRect, StatusFilter = legends[i].Status, TypeFilter = "All" };
                    hitRegions.Add(region);

                    if (hoveredRegion != null && hoveredRegion.Bounds == chipRect)
                    {
                        using (var path = AppTheme.CreateRoundedRect(chipRect, 4))
                        using (var b = new SolidBrush(hoverBg))
                            g.FillPath(b, path);
                    }

                    var dotSize = (int)Math.Round(8 * scale);
                    var dotRect = new Rectangle(chipRect.X + 4, chipRect.Y + (chipRect.Height - dotSize) / 2, dotSize, dotSize);
                    using (var b = new SolidBrush(legends[i].Color))
                        g.FillEllipse(b, dotRect);

                    var pct = total > 0 ? (int)Math.Round(legends[i].Count * 100.0 / total) : 0;
                    var legText = $"{legends[i].Label}: {legends[i].Count:N0} ({pct}%)";
                    TextRenderer.DrawText(
                        g,
                        legText,
                        mutedFont,
                        new Rectangle(dotRect.Right + 5, chipRect.Y, Math.Max(10, chipRect.Width - dotSize - 10), chipRect.Height),
                        textCol,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }

                // --- Right Card: Unused Breakdown by Object Type ---
                DrawRoundedCard(g, rightCard, cardBg, borderCol);
                var rLeft = rightCard.X + pad;
                var rWidth = Math.Max(40, rightCard.Width - pad * 2);

                TextRenderer.DrawText(g, "Unused by Object Type", titleFont, new Rectangle(rLeft, rightCard.Y + 8, rWidth, 20), textCol, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, "Click a row to inspect unused objects", mutedFont, new Rectangle(rLeft, rightCard.Y + 9, rWidth, 20), mutedCol, TextFormatFlags.Right | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                var kinds = new[]
                {
                    (Title: "Tables", Kind: "Table"),
                    (Title: "Measures", Kind: "Measure"),
                    (Title: "Columns", Kind: "Column")
                };

                var rowStartY = rightCard.Y + (int)Math.Round(36 * scale);
                var rowH = Math.Max(28, (int)Math.Round(34 * scale));
                var labelW = (int)Math.Round(70 * scale);
                var statW = (int)Math.Round(124 * scale);

                for (var i = 0; i < kinds.Length; i++)
                {
                    var rowRect = new Rectangle(rLeft - 4, rowStartY + i * rowH, rWidth + 8, rowH - 4);
                    var region = new HitRegion { Bounds = rowRect, StatusFilter = "Unused", TypeFilter = kinds[i].Kind };
                    hitRegions.Add(region);

                    if (hoveredRegion != null && hoveredRegion.Bounds == rowRect)
                    {
                        using (var path = AppTheme.CreateRoundedRect(rowRect, 4))
                        using (var b = new SolidBrush(hoverBg))
                            g.FillPath(b, path);
                    }

                    var kindItems = activeItems.Where(x => string.Equals(x.ObjectKind, kinds[i].Kind, StringComparison.OrdinalIgnoreCase)).ToList();
                    var kDirect = kindItems.Count(x => x.Status == UsageStatus.Direct);
                    var kIndirect = kindItems.Count(x => x.Status == UsageStatus.Indirect);
                    var kUnused = kindItems.Count(x => x.Status == UsageStatus.Unused);
                    var kTotal = kindItems.Count;

                    TextRenderer.DrawText(
                        g,
                        kinds[i].Title,
                        labelFont,
                        new Rectangle(rLeft, rowRect.Y, labelW, rowRect.Height),
                        textCol,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);

                    var kBarX = rLeft + labelW + 4;
                    var kBarW = Math.Max(30, rWidth - labelW - statW - 12);
                    var kBarH = Math.Max(8, (int)Math.Round(10 * scale));
                    var kBarRect = new Rectangle(kBarX, rowRect.Y + (rowRect.Height - kBarH) / 2, kBarW, kBarH);
                    DrawStackedBar(g, kBarRect, kDirect, kIndirect, kUnused, directCol, indirectCol, unusedCol, trackCol);

                    var statText = kTotal == 0
                        ? "0 / 0"
                        : $"{kUnused:N0} unused / {kTotal:N0}";
                    var statColor = kUnused > 0 ? unusedCol : directCol;
                    TextRenderer.DrawText(
                        g,
                        statText,
                        mutedFont,
                        new Rectangle(kBarRect.Right + 8, rowRect.Y, statW, rowRect.Height),
                        statColor,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }

            private static void DrawRoundedCard(Graphics g, Rectangle rect, Color fill, Color border)
            {
                using (var path = AppTheme.CreateRoundedRect(rect, AppTheme.CornerRadiusMedium))
                {
                    using (var b = new SolidBrush(fill))
                        g.FillPath(b, path);
                    using (var p = new Pen(border))
                        g.DrawPath(p, path);
                }
            }

            private static void DrawStackedBar(
                Graphics g,
                Rectangle rect,
                int direct,
                int indirect,
                int unused,
                Color directCol,
                Color indirectCol,
                Color unusedCol,
                Color trackCol)
            {
                var radius = Math.Max(2, rect.Height / 2);
                using (var clipPath = AppTheme.CreateRoundedRect(rect, radius))
                {
                    using (var trackBrush = new SolidBrush(trackCol))
                        g.FillPath(trackBrush, clipPath);

                    var total = direct + indirect + unused;
                    if (total <= 0) return;

                    var prevClip = g.Clip;
                    g.SetClip(clipPath, CombineMode.Intersect);
                    try
                    {
                        var x = rect.X;
                        var wDirect = (int)Math.Round(rect.Width * (direct / (double)total));
                        var wIndirect = (int)Math.Round(rect.Width * (indirect / (double)total));
                        if (direct > 0 && wDirect == 0) wDirect = 2;
                        if (indirect > 0 && wIndirect == 0) wIndirect = 2;

                        if (wDirect > 0)
                        {
                            using (var b = new SolidBrush(directCol))
                                g.FillRectangle(b, x, rect.Y, wDirect, rect.Height);
                            x += wDirect;
                        }
                        if (wIndirect > 0)
                        {
                            using (var b = new SolidBrush(indirectCol))
                                g.FillRectangle(b, x, rect.Y, Math.Min(wIndirect, rect.Right - x), rect.Height);
                            x += wIndirect;
                        }
                        if (unused > 0 && x < rect.Right)
                        {
                            using (var b = new SolidBrush(unusedCol))
                                g.FillRectangle(b, x, rect.Y, rect.Right - x, rect.Height);
                        }
                    }
                    finally
                    {
                        g.Clip = prevClip;
                    }
                }
            }
        }

        private sealed class WorkspaceScanChoice
        {
            public string WorkspaceId { get; }
            public string WorkspaceName { get; }
            public List<PowerBiReportItem> Reports { get; }
            public string Key => (WorkspaceId ?? string.Empty) + "|" + (WorkspaceName ?? string.Empty);

            public WorkspaceScanChoice(string workspaceId, string workspaceName, List<PowerBiReportItem> reports)
            {
                WorkspaceId = workspaceId ?? string.Empty;
                WorkspaceName = workspaceName ?? string.Empty;
                Reports = reports ?? new List<PowerBiReportItem>();
            }
        }

        private sealed class SelectWorkspacesToScanDialog : Form
        {
            private readonly DataGridView wsGrid;
            private readonly ModernButton btnSelectAll;
            private readonly ModernButton btnClear;
            private readonly ModernButton btnCancel;
            private readonly ModernButton btnAnalyze;
            private readonly Panel footerPanel;
            private Font gridHeaderFont;

            public List<string> SelectedWorkspaceKeys { get; } = new List<string>();

            public SelectWorkspacesToScanDialog(List<WorkspaceScanChoice> workspaces)
            {
                var totalReports = workspaces.Sum(w => w.Reports.Count);
                Text = "Select Workspaces to Analyze";
                StartPosition = FormStartPosition.CenterParent;
                ClientSize = new Size(760, 420);
                MinimumSize = new Size(560, 320);
                MaximizeBox = true;
                MinimizeBox = false;
                ShowInTaskbar = false;
                AutoScaleMode = AutoScaleMode.Dpi;
                Padding = new Padding(14);

                var lblHeader = new Label
                {
                    Text = $"Found {totalReports:N0} connected report{(totalReports == 1 ? "" : "s")} across {workspaces.Count:N0} workspace{(workspaces.Count == 1 ? "" : "s")}. Choose which workspaces to analyze:",
                    Dock = DockStyle.Top,
                    AutoSize = true,
                    Padding = new Padding(0, 0, 0, 8),
                    Font = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.75f)
                };

                wsGrid = CreateUsageGrid();
                var checkCol = new DataGridViewCheckBoxColumn
                {
                    Name = "Select",
                    HeaderText = "",
                    Width = 34,
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                    ReadOnly = false
                };
                wsGrid.Columns.Add(checkCol);
                wsGrid.Columns.Add("Workspace", "Workspace");
                wsGrid.Columns.Add("Count", "Reports");
                wsGrid.Columns.Add("Preview", "Report Names");
                for (var i = 0; i < wsGrid.Columns.Count; i++)
                {
                    wsGrid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
                    if (i > 0) wsGrid.Columns[i].ReadOnly = true;
                }

                foreach (var ws in workspaces)
                {
                    var pbi = ws.Reports.Count(r => !r.IsPaginated);
                    var pag = ws.Reports.Count(r => r.IsPaginated);
                    var countText = pag > 0
                        ? $"{ws.Reports.Count:N0} ({pbi:N0} PBI, {pag:N0} Paginated)"
                        : $"{ws.Reports.Count:N0} Power BI";
                    var names = ws.Reports.Select(r => r.Name).Take(5).ToList();
                    var preview = string.Join(", ", names) + (ws.Reports.Count > 5 ? $" (+{ws.Reports.Count - 5} more)" : "");

                    var idx = wsGrid.Rows.Add(true, ws.WorkspaceName, countText, preview);
                    wsGrid.Rows[idx].Tag = ws;
                }

                wsGrid.CellContentClick += (s, e) =>
                {
                    if (e.RowIndex >= 0 && e.ColumnIndex == 0)
                        wsGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                };
                wsGrid.CellValueChanged += (s, e) =>
                {
                    if (e.RowIndex >= 0 && e.ColumnIndex == 0)
                        UpdateButtons();
                };
                wsGrid.SizeChanged += (s, e) => AutoSizeColumns();

                btnSelectAll = new ModernButton("Select All", primary: false);
                btnClear = new ModernButton("Clear", primary: false) { IconKind = IconKind.Clear };
                btnCancel = new ModernButton("Cancel", primary: false);
                btnAnalyze = new ModernButton($"Analyze Selected ({totalReports:N0})", primary: true) { IconKind = IconKind.Scan };

                btnSelectAll.Click += (s, e) => SetAllChecked(true);
                btnClear.Click += (s, e) => SetAllChecked(false);
                btnCancel.Click += (s, e) =>
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                };
                btnAnalyze.Click += (s, e) =>
                {
                    SelectedWorkspaceKeys.Clear();
                    foreach (DataGridViewRow row in wsGrid.Rows)
                    {
                        if (Equals(row.Cells[0].Value, true) && row.Tag is WorkspaceScanChoice choice)
                            SelectedWorkspaceKeys.Add(choice.Key);
                    }
                    DialogResult = DialogResult.OK;
                    Close();
                };

                footerPanel = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(0, 8, 0, 0) };
                footerPanel.Controls.AddRange(new Control[] { btnSelectAll, btnClear, btnCancel, btnAnalyze });
                footerPanel.Resize += (s, e) => LayoutFooter();

                Controls.Add(wsGrid);
                Controls.Add(lblHeader);
                Controls.Add(footerPanel);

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
                AppTheme.ApplyDialogFooter(footerPanel);
                btnSelectAll.ApplyTheme();
                btnClear.ApplyTheme();
                btnCancel.ApplyTheme();
                btnAnalyze.ApplyTheme();
                ModernUi.StyleGrid(wsGrid, ref gridHeaderFont, minRowHeight: AppTheme.RowHeight, minHeaderHeight: 28);

                UpdateButtons();
                LayoutFooter();
                Shown += (s, e) => AutoSizeColumns();
                Disposed += (s, e) => gridHeaderFont?.Dispose();
            }

            private void SetAllChecked(bool isChecked)
            {
                foreach (DataGridViewRow row in wsGrid.Rows)
                    row.Cells[0].Value = isChecked;
                UpdateButtons();
            }

            private void UpdateButtons()
            {
                var checkedWs = 0;
                var checkedReports = 0;
                foreach (DataGridViewRow row in wsGrid.Rows)
                {
                    if (Equals(row.Cells[0].Value, true) && row.Tag is WorkspaceScanChoice choice)
                    {
                        checkedWs++;
                        checkedReports += choice.Reports.Count;
                    }
                }

                btnSelectAll.Enabled = checkedWs < wsGrid.Rows.Count;
                btnClear.Enabled = checkedWs > 0;
                btnAnalyze.Enabled = checkedReports > 0;
                btnAnalyze.Text = $"Analyze Selected ({checkedReports:N0} report{(checkedReports == 1 ? "" : "s")})";
                LayoutFooter();
            }

            private void LayoutFooter()
            {
                var scale = DeviceDpi / 96.0;
                var h = Math.Max(28, (int)Math.Round(30 * scale));
                var y = Math.Max(4, (footerPanel.Height - h) / 2 + 2);
                var gap = Math.Max(6, (int)Math.Round(8 * scale));

                var x = 0;
                btnSelectAll.SetBounds(x, y, btnSelectAll.PreferredWidth(), h);
                x = btnSelectAll.Right + gap;
                btnClear.SetBounds(x, y, btnClear.PreferredWidth(), h);

                var analyzeW = btnAnalyze.PreferredWidth();
                var cancelW = btnCancel.PreferredWidth();
                var rx = footerPanel.Width - analyzeW;
                btnAnalyze.SetBounds(rx, y, analyzeW, h);
                rx -= gap + cancelW;
                btnCancel.SetBounds(rx, y, cancelW, h);
            }

            private void AutoSizeColumns()
            {
                if (wsGrid == null || wsGrid.IsDisposed || wsGrid.Columns.Count == 0) return;

                var scale = DeviceDpi / 96.0;
                var padding = Math.Max(18, (int)Math.Round(22 * scale));
                var minW = Math.Max(60, (int)Math.Round(66 * scale));
                var checkW = Math.Max(32, (int)Math.Round(34 * scale));
                var cellFont = wsGrid.DefaultCellStyle.Font ?? wsGrid.Font;
                var headerFont = wsGrid.ColumnHeadersDefaultCellStyle.Font ?? wsGrid.Font;
                var widths = new int[wsGrid.Columns.Count];

                for (var c = 0; c < wsGrid.Columns.Count; c++)
                {
                    if (c == 0)
                    {
                        widths[c] = checkW;
                        continue;
                    }
                    var best = TextRenderer.MeasureText(wsGrid.Columns[c].HeaderText ?? "", headerFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                    for (var r = 0; r < wsGrid.Rows.Count; r++)
                    {
                        var val = wsGrid.Rows[r].Cells[c].Value?.ToString();
                        if (string.IsNullOrEmpty(val)) continue;
                        var w = TextRenderer.MeasureText(val, cellFont, Size.Empty, TextFormatFlags.NoPrefix).Width + padding;
                        if (w > best) best = w;
                    }
                    widths[c] = Math.Max(minW, Math.Min(c == wsGrid.Columns.Count - 1 ? 460 : 280, best));
                }

                var available = wsGrid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4;
                var total = widths.Sum();
                if (available > total)
                    widths[widths.Length - 1] += available - total;

                for (var c = 0; c < wsGrid.Columns.Count; c++)
                    wsGrid.Columns[c].Width = widths[c];
            }
        }

        private sealed class UsageActionConfirmDialog : Form
        {
            private Font gridHeaderFont;

            public UsageActionConfirmDialog(
                bool isDelete,
                List<UsageActionPreviewItem> items,
                bool analysisComplete,
                bool hasUsedSelection)
            {
                var actionName = isDelete ? "Delete" : "Hide";
                var applicableCount = items.Count(i => i.CanApply);
                var skippedCount = items.Count - applicableCount;

                Text = $"Confirm {actionName} ({applicableCount} object{(applicableCount == 1 ? "" : "s")})";
                StartPosition = FormStartPosition.CenterParent;
                ClientSize = new Size(720, 460);
                MinimumSize = new Size(540, 360);
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                AutoScaleMode = AutoScaleMode.Dpi;
                Padding = new Padding(14);

                var headerText = isDelete
                    ? $"The following {applicableCount} object{(applicableCount == 1 ? "" : "s")} will be deleted from Model Explorer" +
                      (skippedCount > 0 ? $" ({skippedCount} skipped)" : "") + ":"
                    : $"The following {applicableCount} object{(applicableCount == 1 ? "" : "s")} will be hidden in Model Explorer" +
                      (skippedCount > 0 ? $" ({skippedCount} skipped)" : "") + ":";

                var lblHeader = new Label { Text = headerText, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 8) };

                var warnings = new List<string>();
                if (isDelete && !analysisComplete)
                    warnings.Add("Warning: Report analysis was incomplete — some objects marked Unused may still be used in reports that could not be analyzed.");
                if (isDelete && hasUsedSelection)
                    warnings.Add("Warning: One or more selected objects are currently classified as Direct or Indirect.");
                warnings.Add("Changes are applied only in Model Explorer (undoable with Ctrl+Z) and will NOT be saved to the semantic model until you press Ctrl+S or Ctrl+Shift+S.");

                var lblNote = new Label
                {
                    Text = string.Join(Environment.NewLine, warnings),
                    Dock = DockStyle.Top,
                    AutoSize = true,
                    Padding = new Padding(8, 6, 8, 8)
                };

                var listGrid = CreateReadOnlyGrid();
                listGrid.Columns.Add("Name", "Name");
                listGrid.Columns.Add("Type", "Type");
                listGrid.Columns.Add("Table", "Table");
                listGrid.Columns.Add("Usage", "Usage");
                listGrid.Columns.Add("Result", "Action / Reason");
                foreach (DataGridViewColumn col in listGrid.Columns)
                    col.SortMode = DataGridViewColumnSortMode.NotSortable;

                foreach (var item in items)
                {
                    listGrid.Rows.Add(
                        item.Usage.Name,
                        item.Usage.ObjectKind,
                        item.Usage.TableName,
                        item.Usage.Status.ToString(),
                        item.CanApply ? actionName : $"Skipped: {item.BlockReason}");
                }

                var btnCancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
                var btnConfirm = new Button
                {
                    Text = $"{actionName} {applicableCount} object{(applicableCount == 1 ? "" : "s")}",
                    AutoSize = true,
                    DialogResult = DialogResult.OK,
                    Enabled = applicableCount > 0
                };
                var footer = new FlowLayoutPanel
                {
                    Dock = DockStyle.Bottom,
                    AutoSize = true,
                    FlowDirection = FlowDirection.RightToLeft,
                    Padding = new Padding(0, 10, 0, 0)
                };
                footer.Controls.Add(btnCancel);
                footer.Controls.Add(btnConfirm);

                Controls.Add(listGrid);
                Controls.Add(lblNote);
                Controls.Add(lblHeader);
                Controls.Add(footer);
                CancelButton = btnCancel;

                AppTheme.Apply(this);
                AppTheme.ApplyDialogFooter(footer);
                if (isDelete && (!analysisComplete || hasUsedSelection))
                {
                    lblNote.BackColor = AppTheme.WarningBackColor;
                    lblNote.ForeColor = AppTheme.WarningTextColor;
                }
                else
                {
                    lblNote.ForeColor = AppTheme.TextMutedColor;
                }
                ModernUi.StyleGrid(listGrid, ref gridHeaderFont, minRowHeight: AppTheme.RowHeight, minHeaderHeight: 28);

                Disposed += (s, e) => gridHeaderFont?.Dispose();
            }
        }

        internal sealed class ModelContext
        {
            public string ModelName { get; set; }
            public string WorkspaceId { get; set; }
            public string WorkspaceName { get; set; }
            public string DatasetId { get; set; }
            public string ServerConnection { get; set; }
            public string DatabaseId { get; set; }
            public string DatabaseName { get; set; }
            public bool IsConnected { get; set; }

            public bool IsPowerBiService =>
                !string.IsNullOrWhiteSpace(DatasetId) ||
                !string.IsNullOrWhiteSpace(PowerBiWorkspaceService.TryExtractWorkspaceNameFromXmla(ServerConnection));

            public static ModelContext FromPowerBi(
                PowerBiWorkspaceItem workspace,
                PowerBiSemanticModelItem model,
                string serverConnection,
                string databaseId,
                string databaseName)
            {
                if (model == null) return null;
                return new ModelContext
                {
                    ModelName = model.Name,
                    WorkspaceId = workspace?.Id,
                    WorkspaceName = workspace?.Name,
                    DatasetId = model.Id,
                    ServerConnection = serverConnection,
                    DatabaseId = databaseId,
                    DatabaseName = databaseName ?? model.Name,
                    IsConnected = true
                };
            }

            public static ModelContext FromHandler(TabularModelHandler handler)
            {
                if (handler?.Model == null) return null;
                var serverConnection = handler.IsConnected
                    ? (handler.Database?.Server?.ConnectionString ?? handler.ConnectionInfo)
                    : null;
                return new ModelContext
                {
                    ModelName = handler.Database?.Name ?? handler.Model.Name ?? "(Model)",
                    WorkspaceName = PowerBiWorkspaceService.TryExtractWorkspaceNameFromXmla(serverConnection),
                    ServerConnection = serverConnection,
                    DatabaseId = handler.Database?.ID,
                    DatabaseName = handler.Database?.Name,
                    IsConnected = handler.IsConnected
                };
            }
        }
    }
}
