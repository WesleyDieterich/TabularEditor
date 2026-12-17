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

        private readonly List<(Panel Card, Label Value, Label Caption)> metricCards = new List<(Panel, Label, Label)>();
        private Font metricValueFont;
        private Font metricCaptionFont;
        private Font sectionFont;
        private Font dataSourcesHeaderFont;
        private Font reportsHeaderFont;

        private ModelContext currentContext;
        private ModelOverviewSummary currentSummary;
        private List<PowerBiReportItem> discoveredReports = new List<PowerBiReportItem>();
        private List<string> scanWarnings = new List<string>();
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
            scanButton.Click += async (s, e) => await ScanReportsAsync();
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

            sectionTabs.TabPages.Add(pgSummary);
            sectionTabs.TabPages.Add(pgReports);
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
            };

            UpdateHeader();
            LayoutHeaderBar();
            ApplyTheme();
        }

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
            metricsPanel.BackColor = BackColor;
            emptyStateLabel.BackColor = BackColor;
            emptyStateLabel.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblDataSources.BackColor = BackColor;
            lblDataSources.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            lblReportsInfo.BackColor = BackColor;
            lblReportsInfo.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;

            headerBar.ApplyTheme();
            refreshButton.ApplyTheme();
            scanButton.ApplyTheme();
            cancelButton.ApplyTheme();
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
            LayoutHeaderBar();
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
            discoveredReports.Clear();
            scanWarnings.Clear();
            reportsGrid.Rows.Clear();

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
            if (currentContext.IsPowerBiService && powerBiService?.IsSignedIn == true && !isLoading)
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
            discoveredReports.Clear();
            scanWarnings.Clear();
            reportsGrid.Rows.Clear();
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

        public async Task ScanReportsAsync()
        {
            var context = currentContext;
            if (context == null || !context.IsPowerBiService || powerBiService == null || !powerBiService.IsSignedIn)
                return;

            CancelActiveWork();
            var cts = new CancellationTokenSource();
            activeCts = cts;
            var gen = ++loadGeneration;
            isLoading = true;
            progressText = "Starting scan…";
            discoveredReports.Clear();
            scanWarnings.Clear();
            reportsGrid.Rows.Clear();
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

                // Also refresh service data sources alongside report discovery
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

                var discovery = await powerBiService.DiscoverConnectedReportsAsync(
                    context.WorkspaceName,
                    context.DatasetId,
                    context.ModelName,
                    msg => ReportProgressOnUi(gen, msg),
                    cts.Token);

                if (IsDisposed || gen != loadGeneration || cts.IsCancellationRequested) return;

                discoveredReports = discovery.Reports;
                scanWarnings = discovery.Warnings;

                reportsGrid.Rows.Clear();
                foreach (var r in discoveredReports)
                {
                    reportsGrid.Rows.Add(
                        r.Name,
                        r.IsPaginated ? "Paginated Report" : "Power BI Report",
                        r.WorkspaceName,
                        "Discovered");
                }

                if (discoveredReports.Count == 0)
                {
                    lblReportsInfo.Text = $"No connected reports found across {discovery.WorkspacesScanned:N0} accessible shared workspace(s) (My Workspace excluded).";
                }
                else
                {
                    var normalCount = discoveredReports.Count(r => !r.IsPaginated);
                    var paginatedCount = discoveredReports.Count(r => r.IsPaginated);
                    var wsCount = discoveredReports.Select(r => r.WorkspaceId).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    lblReportsInfo.Text = $"Found {discoveredReports.Count:N0} connected report(s) ({normalCount:N0} Power BI, {paginatedCount:N0} Paginated) across {wsCount:N0} workspace(s).";
                }

                if (scanWarnings.Count > 0)
                {
                    ShowBanner($"Incomplete scan: {scanWarnings.Count:N0} workspace(s)/report(s) could not be inspected ({scanWarnings[0]}).");
                }

                sectionTabs.SelectedTab = pgReports;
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
