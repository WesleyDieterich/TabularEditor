using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.Extensions;
using TabularEditor.UIServices;

namespace TabularEditor.UI.ModelOverview
{
    internal sealed class ModelOverviewView : UserControl
    {
        private readonly PowerBiWorkspaceService powerBiService;
        private readonly Func<TabularModelHandler> getHandler;

        private readonly ModernCommandBar headerBar = new ModernCommandBar();
        private readonly ModernButton refreshButton = new ModernButton("Refresh", primary: false) { Enabled = false };
        private readonly ModernButton scanButton = new ModernButton("Scan Reports & Usage", primary: true) { Enabled = false };
        private readonly ModernButton cancelButton = new ModernButton("Cancel", primary: false) { Visible = false };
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
        private readonly TabPage pgSummary = new TabPage("Overview & Data Sources") { Padding = new Padding(10) };
        private readonly TabPage pgReports = new TabPage("Connected Reports") { Padding = new Padding(10) };
        private readonly TabPage pgUsage = new TabPage("Usage Analysis") { Padding = new Padding(10) };

        private readonly FlowLayoutPanel metricsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 10),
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
        private readonly TextBox txtUsageSearch = new TextBox { BorderStyle = BorderStyle.FixedSingle };
        private readonly Label lblUsageCounts = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight };

        private readonly Panel usageActionBar = new Panel { Dock = DockStyle.Bottom, Height = 38, Padding = new Padding(0, 5, 0, 4) };
        private readonly ModernButton btnSelectAllVisible = new ModernButton("Select Visible", primary: false) { Enabled = false };
        private readonly ModernButton btnClearSelection = new ModernButton("Clear", primary: false) { Enabled = false };
        private readonly ModernButton btnHideSelected = new ModernButton("Hide Selected (0)", primary: false) { Enabled = false };
        private readonly ModernButton btnDeleteSelected = new ModernButton("Delete Selected (0)", primary: false) { Enabled = false };
        private readonly ModernButton btnGoToObject = new ModernButton("Go to Object", primary: false) { Enabled = false };
        private readonly ModernButton btnObjectLineage = new ModernButton("Object Lineage", primary: false) { Enabled = false };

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
            lblDataSources.Font = sectionFont;

            refreshButton.Click += async (s, e) => await ReloadOverviewAsync();
            scanButton.Click += async (s, e) => await ScanReportsAndUsageAsync();
            cancelButton.Click += (s, e) => CancelActiveWork();
            headerBar.Controls.AddRange(new Control[] { refreshButton, scanButton, cancelButton, summaryLabel });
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
            pgSummary.Controls.Add(metricsPanel);

            reportsGrid.Columns.Add("Report", "Report");
            reportsGrid.Columns.Add("Type", "Type");
            reportsGrid.Columns.Add("Workspace", "Workspace");
            reportsGrid.Columns.Add("Status", "Status");
            foreach (DataGridViewColumn col in reportsGrid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;

            pgReports.Controls.Add(reportsGrid);
            pgReports.Controls.Add(lblReportsInfo);

            // Usage Analysis tab setup
            cmbStatusFilter.SetItems(new[] { "All", "Unused", "Direct", "Indirect" }, 0);
            cmbStatusFilter.SelectedIndexChanged += (s, e) => PopulateUsageGrid();
            cmbTypeFilter.SetItems(new[] { "All", "Table", "Column", "Measure" }, 0);
            cmbTypeFilter.SelectedIndexChanged += (s, e) => PopulateUsageGrid();
            txtUsageSearch.TextChanged += (s, e) => PopulateUsageGrid();

            usageFilterBar.Controls.AddRange(new Control[]
            {
                lblStatusFilter, cmbStatusFilter, lblTypeFilter, cmbTypeFilter, txtUsageSearch, lblUsageCounts
            });
            usageFilterBar.Resize += (s, e) => LayoutUsageFilterBar();

            btnSelectAllVisible.Click += (s, e) => SetAllVisibleChecked(true);
            btnClearSelection.Click += (s, e) => SetAllVisibleChecked(false);
            btnHideSelected.Click += (s, e) => ExecuteUsageAction(isDelete: false);
            btnDeleteSelected.Click += (s, e) => ExecuteUsageAction(isDelete: true);
            btnGoToObject.Click += (s, e) => NavigateToSelectedUsageObject();
            btnObjectLineage.Click += (s, e) => OpenSelectedUsageObjectLineage();

            usageActionBar.Controls.AddRange(new Control[]
            {
                btnSelectAllVisible, btnClearSelection, btnHideSelected, btnDeleteSelected, btnGoToObject, btnObjectLineage
            });
            usageActionBar.Resize += (s, e) => LayoutUsageActionBar();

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
            usageGrid.CellFormatting += FormatUsageStatusCell;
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

            pgUsage.Controls.Add(usageGrid);
            pgUsage.Controls.Add(usageFilterBar);
            pgUsage.Controls.Add(lblUsageWarning);
            pgUsage.Controls.Add(usageActionBar);

            sectionTabs.TabPages.Add(pgSummary);
            sectionTabs.TabPages.Add(pgReports);
            sectionTabs.TabPages.Add(pgUsage);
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
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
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
                using (var pen = new Pen(AppTheme.DividerColor))
                    e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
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
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            contentHost.BackColor = BackColor;
            pgSummary.BackColor = BackColor;
            pgReports.BackColor = BackColor;
            pgUsage.BackColor = BackColor;
            metricsPanel.BackColor = BackColor;
            usageFilterBar.BackColor = BackColor;
            usageActionBar.BackColor = BackColor;
            emptyStateLabel.BackColor = BackColor;
            emptyStateLabel.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblDataSources.BackColor = BackColor;
            lblDataSources.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            lblReportsInfo.BackColor = BackColor;
            lblReportsInfo.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblStatusFilter.BackColor = BackColor;
            lblStatusFilter.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblTypeFilter.BackColor = BackColor;
            lblTypeFilter.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblUsageCounts.BackColor = BackColor;
            lblUsageCounts.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblUsageWarning.BackColor = dark ? Color.FromArgb(62, 48, 22) : Color.FromArgb(255, 244, 206);
            lblUsageWarning.ForeColor = dark ? Color.FromArgb(245, 200, 95) : Color.FromArgb(128, 72, 0);

            txtUsageSearch.BackColor = dark ? AppTheme.Surface : SystemColors.Window;
            txtUsageSearch.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
            txtUsageSearch.SetCueBanner("Filter by name or table...");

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
            btnGoToObject.ApplyTheme();
            btnObjectLineage.ApplyTheme();
            sectionTabs.Invalidate();

            summaryLabel.BackColor = headerBar.BackColor;
            summaryLabel.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            statusBanner.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            statusBanner.ForeColor = dark ? Color.FromArgb(240, 190, 90) : Color.FromArgb(157, 93, 0);

            var cardBg = dark ? AppTheme.Surface : AppTheme.LightSurface;
            var valFg = dark ? AppTheme.Text : SystemColors.ControlText;
            var capFg = dark ? AppTheme.Muted : AppTheme.LightMuted;
            foreach (var (card, val, cap) in metricCards)
            {
                card.BackColor = cardBg;
                val.BackColor = cardBg;
                val.ForeColor = valFg;
                cap.BackColor = cardBg;
                cap.ForeColor = capFg;
                card.Invalidate();
            }

            ModernUi.StyleGrid(dataSourcesGrid, ref dataSourcesHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
            ModernUi.StyleGrid(reportsGrid, ref reportsHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
            ModernUi.StyleGrid(usageGrid, ref usageHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
            LayoutHeaderBar();
            LayoutUsageFilterBar();
            LayoutUsageActionBar();
        }

        private void LayoutHeaderBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(26, (int)Math.Round(28 * scale));
            var y = (headerBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));
            var x = headerBar.Padding.Left;

            refreshButton.SetBounds(x, y, refreshButton.PreferredWidth(), h);
            x = refreshButton.Right + gap;
            scanButton.SetBounds(x, y, scanButton.PreferredWidth(), h);
            x = scanButton.Right + gap;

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

            txtUsageSearch.SetBounds(x, y + 1, (int)Math.Round(210 * scale), Math.Max(22, h - 2));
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

            var lineageW = btnObjectLineage.PreferredWidth();
            var gotoW = btnGoToObject.PreferredWidth();
            var rightX = Math.Max(btnDeleteSelected.Right + gap * 2, usageActionBar.Width - lineageW - gotoW - gap);
            btnGoToObject.SetBounds(rightX, y, gotoW, h);
            btnObjectLineage.SetBounds(btnGoToObject.Right + gap, y, lineageW, h);
        }

        private void FormatUsageStatusCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex != 5 || e.RowIndex < 0 || !(e.Value is string status)) return;
            var dark = AppTheme.IsDark;
            switch (status)
            {
                case "Direct":
                    e.CellStyle.ForeColor = dark ? Color.FromArgb(106, 209, 134) : Color.FromArgb(16, 124, 65);
                    break;
                case "Indirect":
                    e.CellStyle.ForeColor = AppTheme.AccentColor;
                    break;
                case "Unused":
                    e.CellStyle.ForeColor = dark ? Color.FromArgb(240, 190, 90) : Color.FromArgb(157, 93, 0);
                    break;
            }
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

                // 1. Discover connected normal & paginated reports across accessible shared workspaces
                var discovery = await powerBiService.DiscoverConnectedReportsAsync(
                    context.WorkspaceName,
                    context.DatasetId,
                    context.ModelName,
                    msg => ReportProgressOnUi(gen, msg),
                    cts.Token);

                if (IsDisposed || gen != loadGeneration || cts.IsCancellationRequested) return;

                discoveredReports = discovery.Reports;
                var allWarnings = new List<string>(discovery.Warnings);
                var allDirectRefs = new List<ReportObjectReference>();
                var reportStatuses = new Dictionary<PowerBiReportItem, string>();

                // 2. Export & parse each matched report (bounded concurrency = 3)
                var concurrency = new SemaphoreSlim(3);
                var sync = new object();
                var analyzedCount = 0;

                var exportTasks = discoveredReports.Select(async report =>
                {
                    await concurrency.WaitAsync(cts.Token).ConfigureAwait(false);
                    try
                    {
                        cts.Token.ThrowIfCancellationRequested();
                        var exported = await powerBiService.ExportReportAsync(report, cancellation: cts.Token).ConfigureAwait(false);
                        if (!exported.Succeeded)
                        {
                            lock (sync)
                            {
                                reportStatuses[report] = "Failed: " + exported.FailureReason;
                                allWarnings.Add($"Report \"{report.Name}\" ({report.WorkspaceName}): {exported.FailureReason}");
                            }
                            return;
                        }

                        string parseError;
                        var refs = report.IsPaginated
                            ? RdlReportParser.ParseRdlBytes(exported.Bytes, report.Name, report.WorkspaceName, out parseError)
                            : PbixLayoutParser.ParsePbixBytes(exported.Bytes, report.Name, report.WorkspaceName, out parseError);

                        lock (sync)
                        {
                            if (!string.IsNullOrEmpty(parseError))
                            {
                                reportStatuses[report] = "Failed: " + parseError;
                                allWarnings.Add($"Report \"{report.Name}\" ({report.WorkspaceName}): {parseError}");
                            }
                            else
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

                if (discoveredReports.Count == 0)
                {
                    lblReportsInfo.Text = $"No connected reports found in accessible workspaces ({discovery.WorkspacesScanned:N0} shared workspace(s) scanned; My Workspace excluded).";
                    allWarnings.Add("No connected reports were found in accessible workspaces — Unused counts reflect only scanned workspaces.");
                }
                else
                {
                    var normalCount = discoveredReports.Count(r => !r.IsPaginated);
                    var paginatedCount = discoveredReports.Count(r => r.IsPaginated);
                    var wsCount = discoveredReports.Select(r => r.WorkspaceId).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    lblReportsInfo.Text = $"Found {discoveredReports.Count:N0} connected report(s) ({normalCount:N0} Power BI, {paginatedCount:N0} Paginated) across {wsCount:N0} workspace(s).";
                }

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

                PopulateUsageGrid();
                sectionTabs.SelectedTab = pgUsage;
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
            LayoutUsageFilterBar();
            UpdateUsageActionButtons();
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
            var focused = usageGrid.CurrentRow?.Tag as ModelObjectUsage;
            var validFocus = focused?.Target != null && !focused.Target.IsRemoved;
            btnGoToObject.Enabled = validFocus;
            btnObjectLineage.Enabled = validFocus && (focused.Target is IDaxObject || focused.Target is NamedExpression);

            var hasRows = usageGrid.Rows.Count > 0;
            btnSelectAllVisible.Enabled = hasRows;
            btnClearSelection.Enabled = checkedUsageObjects.Count > 0;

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
            using (var dlg = new UsageActionConfirmDialog(isDelete, preview, currentUsage.IsComplete, hasUsedSelection))
            {
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK)
                    return;
            }

            if (isDelete)
                ModelUsageActions.ApplyDelete(handler, preview);
            else
                ModelUsageActions.ApplyHide(handler, preview);

            checkedUsageObjects.RemoveWhere(o => o.IsRemoved);
            RenderLocalSummary();
            PopulateUsageGrid();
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
                var dark = AppTheme.IsDark;
                if (isDelete && (!analysisComplete || hasUsedSelection))
                {
                    lblNote.BackColor = dark ? Color.FromArgb(62, 48, 22) : Color.FromArgb(255, 244, 206);
                    lblNote.ForeColor = dark ? Color.FromArgb(245, 200, 95) : Color.FromArgb(128, 72, 0);
                }
                else
                {
                    lblNote.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
                }
                ModernUi.StyleGrid(listGrid, ref gridHeaderFont, minRowHeight: 24, minHeaderHeight: 26);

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
