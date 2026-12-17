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
        private readonly Label summaryLabel = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight };
        private readonly Label statusBanner = new Label { Dock = DockStyle.Bottom, AutoSize = true, Visible = false, Padding = new Padding(12, 4, 12, 4) };

        private readonly Label emptyStateLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = "No model loaded",
            TextAlign = ContentAlignment.MiddleCenter,
            Visible = true
        };

        private readonly Panel contentHost = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(12) };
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

        private readonly DataGridView dataSourcesGrid = new QueryResultGrid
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

        private readonly List<(Panel Card, Label Value, Label Caption)> metricCards = new List<(Panel, Label, Label)>();
        private Font metricValueFont;
        private Font metricCaptionFont;
        private Font sectionFont;
        private Font gridHeaderFont;

        private ModelContext currentContext;
        private ModelOverviewSummary currentSummary;
        private CancellationTokenSource activeCts;
        private int loadGeneration;
        private bool isLoading;

        public ModelOverviewView(PowerBiWorkspaceService powerBiService, Func<TabularModelHandler> getHandler)
        {
            this.powerBiService = powerBiService;
            this.getHandler = getHandler;
            Dock = DockStyle.Fill;

            metricValueFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 15f);
            metricCaptionFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 8.5f);
            sectionFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.75f);
            lblDataSources.Font = sectionFont;

            refreshButton.Click += async (s, e) => await ReloadAsync();
            headerBar.Controls.AddRange(new Control[] { refreshButton, summaryLabel });
            headerBar.Resize += (s, e) => LayoutHeaderBar();

            foreach (var caption in new[] { "Tables", "Columns", "Measures", "Relationships", "Calc. Groups", "Shared Expr.", "Roles", "Partitions" })
                AddMetricCard(caption);

            dataSourcesGrid.Columns.Add("Name", "Name");
            dataSourcesGrid.Columns.Add("Kind", "Type");
            dataSourcesGrid.Columns.Add("Origin", "Origin");
            dataSourcesGrid.Columns.Add("Details", "Connection / Expression");
            foreach (DataGridViewColumn col in dataSourcesGrid.Columns)
                col.SortMode = DataGridViewColumnSortMode.NotSortable;

            contentHost.Controls.Add(dataSourcesGrid);
            contentHost.Controls.Add(lblDataSources);
            contentHost.Controls.Add(metricsPanel);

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
                gridHeaderFont?.Dispose();
            };

            UpdateHeader();
            LayoutHeaderBar();
            ApplyTheme();
        }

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
            metricsPanel.BackColor = BackColor;
            emptyStateLabel.BackColor = BackColor;
            emptyStateLabel.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            lblDataSources.BackColor = BackColor;
            lblDataSources.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;

            headerBar.ApplyTheme();
            refreshButton.ApplyTheme();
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

            ModernUi.StyleGrid(dataSourcesGrid, ref gridHeaderFont, minRowHeight: 26, minHeaderHeight: 28);
            LayoutHeaderBar();
        }

        private void LayoutHeaderBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(26, (int)Math.Round(28 * scale));
            var y = (headerBar.Height - h) / 2;
            var x = headerBar.Padding.Left;

            refreshButton.SetBounds(x, y, refreshButton.PreferredWidth(), h);
            var sumSize = summaryLabel.PreferredSize;
            summaryLabel.Location = new Point(
                Math.Max(refreshButton.Right + 12, headerBar.Width - headerBar.Padding.Right - sumSize.Width),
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

            RenderLocalSummary();
            if (powerBiService != null && powerBiService.IsSignedIn)
            {
                ClearBanner();
                if (isTabVisible)
                    _ = ReloadAsync();
            }
            else
            {
                ShowBanner("Sign in to Power BI to load service data sources and connected reports.");
            }
            UpdateHeader();
        }

        public void OnTabActivated()
        {
            if (currentContext == null) return;
            RenderLocalSummary();
            if (currentContext.IsPowerBiService && powerBiService?.IsSignedIn == true && !isLoading)
                _ = ReloadAsync();
        }

        private void ApplyModelContext(ModelContext next, bool loadImmediately)
        {
            CancelActiveWork();
            loadGeneration++;
            isLoading = false;
            currentContext = next;
            currentSummary = null;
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

            if (currentContext.IsPowerBiService && (powerBiService == null || !powerBiService.IsSignedIn))
                ShowBanner("Sign in to Power BI to load service data sources and connected reports.");

            UpdateHeader();
            if (loadImmediately && currentContext.IsPowerBiService && powerBiService?.IsSignedIn == true)
                _ = ReloadAsync();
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

        public async Task ReloadAsync()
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
            ClearBanner();
            UpdateHeader();

            try
            {
                if (string.IsNullOrWhiteSpace(context.DatasetId))
                {
                    var resolved = await powerBiService.ResolveSemanticModelAsync(
                        context.ServerConnection, context.DatabaseId, context.DatabaseName);
                    if (IsDisposed || gen != loadGeneration || cts.IsCancellationRequested) return;

                    if (resolved != null)
                    {
                        context.WorkspaceId = resolved.Value.Workspace.Id;
                        context.WorkspaceName = resolved.Value.Workspace.Name;
                        context.DatasetId = resolved.Value.Model.Id;
                        context.ModelName = resolved.Value.Model.Name;
                    }
                }

                if (!string.IsNullOrWhiteSpace(context.DatasetId))
                {
                    var serviceSources = await powerBiService.GetDatasetDatasourcesAsync(
                        context.WorkspaceId, context.DatasetId, cts.Token);
                    if (IsDisposed || gen != loadGeneration || cts.IsCancellationRequested) return;

                    if (currentSummary != null)
                    {
                        currentSummary = currentSummary.WithServiceDatasources(serviceSources);
                        DisplaySummary(currentSummary);
                    }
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
                    UpdateHeader();
                }
            }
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
            else if (isLoading)
                summaryLabel.Text = $"{currentContext.ModelName} · Loading overview…";
            else
                summaryLabel.Text = string.IsNullOrWhiteSpace(currentContext.WorkspaceName)
                    ? currentContext.ModelName
                    : $"{currentContext.WorkspaceName} / {currentContext.ModelName}";

            refreshButton.Enabled = currentContext != null && !isLoading;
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
