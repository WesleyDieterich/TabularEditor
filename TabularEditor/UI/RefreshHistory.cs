using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.Extensions;
using TabularEditor.UIServices;
using Database = TabularEditor.TOMWrapper.Database;
using Timer = System.Windows.Forms.Timer;
using XmlaError = Microsoft.AnalysisServices.XmlaError;
using XmlaWarning = Microsoft.AnalysisServices.XmlaWarning;

namespace TabularEditor.UI
{
    internal sealed class RefreshHistory : UserControl
    {
        private readonly PowerBiWorkspaceService powerBiService;
        private readonly Func<TabularModelHandler> getHandler;
        private readonly ModernCommandBar headerBar = new ModernCommandBar();
        private readonly ModernButton refreshButton = new ModernButton("Refresh", primary: false) { Enabled = false, IconKind = IconKind.Refresh };
        private readonly ModernButton detailsButton = new ModernButton("View details", primary: false) { Enabled = false, IconKind = IconKind.Details };
        private readonly Label summaryLabel = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight };
        private readonly DataGridView grid = new QueryResultGrid
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false,
            AllowUserToResizeRows = false, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None
        };
        private Font gridHeaderFont;
        private Font statusBadgeFont;
        private int hoveredDetailsRow = -1;
        private int pressedDetailsRow = -1;
        private readonly Label statusBanner = new Label { Dock = DockStyle.Bottom, AutoSize = true, Visible = false, Padding = new Padding(12, 4, 12, 4) };
        private readonly Timer timer = new Timer { Interval = 500 };
        private readonly SemaphoreSlim queue = new SemaphoreSlim(1);

        private readonly List<Entry> sessionEntries = new List<Entry>();
        private List<Entry> serviceEntries = new List<Entry>();
        private ModelContext currentContext;
        private int loadGeneration;
        private bool isLoading;

        public RefreshHistory(PowerBiWorkspaceService powerBiService, Func<TabularModelHandler> getHandler = null)
        {
            this.powerBiService = powerBiService;
            this.getHandler = getHandler;
            Dock = DockStyle.Fill;

            grid.Columns.Add("Type", "Type");
            grid.Columns.Add("Scope", "Scope");
            grid.Columns.Add("Status", "Status");
            grid.Columns.Add("Started", "Started");
            grid.Columns.Add("Finished", "Finished");
            grid.Columns.Add("Duration", "Duration");
            var detailsColumn = new DataGridViewTextBoxColumn
            {
                Name = "Details",
                HeaderText = "",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                Width = 96,
                ReadOnly = true
            };
            grid.Columns.Add(detailsColumn);
            foreach (DataGridViewColumn column in grid.Columns)
                column.SortMode = DataGridViewColumnSortMode.NotSortable;

            statusBadgeFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 8.25f);

            refreshButton.Click += async (sender, args) => await ReloadAsync();
            detailsButton.Click += (sender, args) =>
            {
                if (grid.CurrentRow != null) ShowDetails(grid.CurrentRow.Index);
            };
            headerBar.Controls.AddRange(new Control[] { refreshButton, detailsButton, summaryLabel });
            headerBar.Resize += (s, e) => LayoutHeaderBar();

            grid.SelectionChanged += (sender, args) => detailsButton.Enabled = grid.CurrentRow != null;
            grid.CellPainting += PaintCustomCells;
            grid.CellMouseMove += (sender, args) =>
            {
                var next = args.RowIndex >= 0 && args.ColumnIndex == detailsColumn.Index ? args.RowIndex : -1;
                if (next != hoveredDetailsRow)
                {
                    var prev = hoveredDetailsRow;
                    hoveredDetailsRow = next;
                    grid.Cursor = next >= 0 ? Cursors.Hand : Cursors.Default;
                    if (prev >= 0 && prev < grid.Rows.Count) grid.InvalidateCell(detailsColumn.Index, prev);
                    if (next >= 0 && next < grid.Rows.Count) grid.InvalidateCell(detailsColumn.Index, next);
                }
            };
            grid.CellMouseLeave += (sender, args) =>
            {
                if (hoveredDetailsRow >= 0)
                {
                    var prev = hoveredDetailsRow;
                    hoveredDetailsRow = -1;
                    pressedDetailsRow = -1;
                    grid.Cursor = Cursors.Default;
                    if (prev < grid.Rows.Count) grid.InvalidateCell(detailsColumn.Index, prev);
                }
            };
            grid.CellMouseDown += (sender, args) =>
            {
                if (args.Button == MouseButtons.Left && args.RowIndex >= 0 && args.ColumnIndex == detailsColumn.Index)
                {
                    pressedDetailsRow = args.RowIndex;
                    grid.InvalidateCell(detailsColumn.Index, args.RowIndex);
                }
            };
            grid.CellMouseUp += (sender, args) =>
            {
                if (pressedDetailsRow >= 0)
                {
                    var prev = pressedDetailsRow;
                    pressedDetailsRow = -1;
                    if (prev < grid.Rows.Count) grid.InvalidateCell(detailsColumn.Index, prev);
                }
            };
            grid.CellClick += (sender, args) =>
            {
                if (args.RowIndex >= 0 && args.ColumnIndex == detailsColumn.Index) ShowDetails(args.RowIndex);
            };
            grid.CellDoubleClick += (sender, args) =>
            {
                if (args.RowIndex >= 0 && args.ColumnIndex != detailsColumn.Index) ShowDetails(args.RowIndex);
            };
            grid.KeyDown += (sender, args) =>
            {
                if (args.KeyCode != Keys.Enter || grid.CurrentRow == null) return;
                ShowDetails(grid.CurrentRow.Index);
                args.SuppressKeyPress = true;
            };
            timer.Tick += (sender, args) => UpdateRunningDurations();
            Controls.Add(grid);
            Controls.Add(headerBar);
            Controls.Add(statusBanner);
            Disposed += (sender, args) =>
            {
                timer.Dispose();
                gridHeaderFont?.Dispose();
                statusBadgeFont?.Dispose();
            };

            UpdateSummary();
            LayoutHeaderBar();
            ApplyTheme();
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
            detailsButton.SetBounds(x, y, detailsButton.PreferredWidth(), h);

            var sumSize = summaryLabel.PreferredSize;
            summaryLabel.Location = new Point(
                Math.Max(detailsButton.Right + 12, headerBar.Width - headerBar.Padding.Right - sumSize.Width),
                (headerBar.Height - sumSize.Height) / 2);
        }

        private void UpdateSummary()
        {
            var count = grid.Rows.Count;
            if (currentContext == null)
            {
                summaryLabel.Text = "No model loaded";
            }
            else if (isLoading)
            {
                summaryLabel.Text = $"{currentContext.ModelName} · Loading refresh history…";
            }
            else
            {
                var countText = count == 0 ? "No refreshes"
                    : count == 1 ? "1 refresh" : $"{count:N0} refreshes";
                summaryLabel.Text = $"{currentContext.ModelName} · {countText}";
            }

            refreshButton.Enabled = !isLoading && currentContext != null && currentContext.IsPowerBiService && powerBiService != null;
            detailsButton.Enabled = grid.CurrentRow != null;
            LayoutHeaderBar();
        }

        private static StatusTone GetStatusTone(string status)
        {
            switch (status)
            {
                case "Completed":
                    return StatusTone.Success;
                case "Failed":
                    return StatusTone.Error;
                case "Completed with warnings":
                case "Cancelled":
                case "Disabled":
                    return StatusTone.Warning;
                case "Running":
                case "In progress":
                case "Queued":
                    return StatusTone.Info;
                default:
                    return StatusTone.Neutral;
            }
        }

        private void PaintCustomCells(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            if (e.ColumnIndex != 2 && e.ColumnIndex != 6) return;

            var selected = (e.State & DataGridViewElementStates.Selected) != 0;
            var rowBg = selected
                ? grid.DefaultCellStyle.SelectionBackColor
                : (e.RowIndex % 2 == 1 ? grid.AlternatingRowsDefaultCellStyle.BackColor : grid.DefaultCellStyle.BackColor);

            using (var bgBrush = new SolidBrush(rowBg))
                e.Graphics.FillRectangle(bgBrush, e.CellBounds);
            using (var linePen = new Pen(AppTheme.GridLineColor))
                e.Graphics.DrawLine(linePen, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);

            if (e.ColumnIndex == 2)
            {
                var statusText = e.Value as string ?? string.Empty;
                AppTheme.DrawStatusBadge(e.Graphics, e.CellBounds, statusText, statusBadgeFont ?? grid.Font, GetStatusTone(statusText));
            }
            else if (e.ColumnIndex == 6)
            {
                var hovered = e.RowIndex == hoveredDetailsRow;
                var pressed = e.RowIndex == pressedDetailsRow;
                AppTheme.DrawSubtlePillButton(e.Graphics, e.CellBounds, "Details…", grid.Font, hovered, pressed);
            }

            e.Handled = true;
        }

        public void ApplyTheme()
        {
            BackColor = AppTheme.SurfaceBackColor;
            headerBar.ApplyTheme();
            refreshButton.ApplyTheme();
            detailsButton.ApplyTheme();
            summaryLabel.BackColor = headerBar.BackColor;
            summaryLabel.ForeColor = AppTheme.TextMutedColor;
            statusBanner.BackColor = AppTheme.WarningBackColor;
            statusBanner.ForeColor = AppTheme.WarningTextColor;
            ModernUi.StyleGrid(grid, ref gridHeaderFont, minRowHeight: AppTheme.RowHeight + 4, minHeaderHeight: 28);
            LayoutHeaderBar();
        }

        public static string ModeName(RefreshType type)
        {
            switch (type)
            {
                case RefreshType.DataOnly: return "Only Data";
                case RefreshType.ClearValues: return "Clear Values";
                default: return type.ToString();
            }
        }

        internal static string FriendlyRefreshType(string rawType)
        {
            if (string.IsNullOrWhiteSpace(rawType)) return "Unknown";
            switch (rawType)
            {
                case "Scheduled": return "Scheduled";
                case "OnDemand": return "On-demand";
                case "ViaApi": return "API";
                case "ViaEnhancedApi": return "Enhanced API";
                case "ViaXmlaEndpoint": return "XMLA endpoint";
                case "OnDemandTraining": return "On-demand training";
                default: return rawType;
            }
        }

        internal static string FriendlyStatus(string rawStatus, string extendedStatus)
        {
            var status = !string.IsNullOrWhiteSpace(extendedStatus) ? extendedStatus : rawStatus;
            if (string.IsNullOrWhiteSpace(status)) return "Unknown";
            switch (status)
            {
                case "Unknown": return "In progress";
                case "InProgress": return "In progress";
                case "NotStarted": return "Queued";
                case "TimedOut": return "Failed";
                default: return status;
            }
        }

        public void SetModelContext(PowerBiWorkspaceItem workspace, PowerBiSemanticModelItem model, TabularModelHandler handler, bool loadImmediately)
        {
            var serverConnection = handler?.Database?.Server?.ConnectionString ?? handler?.ConnectionInfo;
            var databaseId = handler?.Database?.ID;
            var databaseName = handler?.Database?.Name;

            var next = ModelContext.FromPowerBi(workspace, model, serverConnection, databaseId, databaseName);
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
            if (powerBiService != null && powerBiService.IsSignedIn)
            {
                ClearBanner();
                if (isTabVisible)
                    _ = ReloadAsync();
            }
            else
            {
                loadGeneration++;
                isLoading = false;
                serviceEntries = new List<Entry>();
                RebuildGrid();
                ShowBanner("Sign in to Power BI to load refresh history for this semantic model.");
                UpdateSummary();
            }
        }

        public void OnTabActivated()
        {
            if (currentContext == null) return;
            if (currentContext.IsPowerBiService && !isLoading)
                _ = ReloadAsync();
        }

        private void ApplyModelContext(ModelContext next, bool loadImmediately)
        {
            loadGeneration++;
            isLoading = false;
            currentContext = next;
            serviceEntries = new List<Entry>();
            ClearBanner();
            RebuildGrid();

            if (currentContext == null)
            {
                UpdateSummary();
                return;
            }

            if (!currentContext.IsPowerBiService)
            {
                if (currentContext.IsConnected)
                    ShowBanner("Connected to a local or non-Power BI Service model. Only refreshes started during this session are shown.");
                else
                    ShowBanner("Connect to a Power BI semantic model to view service refresh history.");
                UpdateSummary();
                return;
            }

            if (powerBiService == null || !powerBiService.IsSignedIn)
            {
                ShowBanner("Sign in to Power BI to load refresh history for this semantic model.");
                UpdateSummary();
                return;
            }

            UpdateSummary();
            if (loadImmediately)
                _ = ReloadAsync();
        }

        public async Task ReloadAsync()
        {
            var context = currentContext;
            if (context == null || !context.IsPowerBiService || powerBiService == null)
                return;

            if (!powerBiService.IsSignedIn)
            {
                ShowBanner("Sign in to Power BI to load refresh history for this semantic model.");
                UpdateSummary();
                return;
            }

            var gen = ++loadGeneration;
            isLoading = true;
            ClearBanner();
            UpdateSummary();

            try
            {
                if (string.IsNullOrWhiteSpace(context.DatasetId))
                {
                    var resolved = await powerBiService.ResolveSemanticModelAsync(
                        context.ServerConnection, context.DatabaseId, context.DatabaseName);
                    if (IsDisposed || gen != loadGeneration) return;

                    if (resolved == null)
                    {
                        serviceEntries = new List<Entry>();
                        ShowBanner("Could not match this model to a Power BI workspace/dataset. Only refreshes started during this session are shown.");
                        RebuildGrid();
                        return;
                    }

                    context.WorkspaceId = resolved.Value.Workspace.Id;
                    context.WorkspaceName = resolved.Value.Workspace.Name;
                    context.DatasetId = resolved.Value.Model.Id;
                    context.ModelName = resolved.Value.Model.Name;
                }

                var rawEntries = await powerBiService.GetRefreshHistoryAsync(context.WorkspaceId, context.DatasetId);
                if (IsDisposed || gen != loadGeneration) return;

                serviceEntries = rawEntries
                    .Select(e => Entry.FromPowerBi(context, e))
                    .ToList();
                ClearBanner();
                RebuildGrid();
            }
            catch (Exception error)
            {
                if (IsDisposed || gen != loadGeneration) return;
                ShowBanner("Could not load refresh history from Power BI: " + error.Message);
            }
            finally
            {
                if (!IsDisposed && gen == loadGeneration)
                {
                    isLoading = false;
                    UpdateSummary();
                }
            }
        }

        public async Task RunAsync(string model, string[] targets, RefreshType type, string origin, string command,
            Func<Database.RefreshResult> execute)
        {
            var modelKey = currentContext?.ModelKey ?? model ?? string.Empty;
            var entry = Entry.CreateSession(modelKey, model, targets, ModeName(type), origin, command);
            sessionEntries.Insert(0, entry);
            RebuildGrid();
            SelectEntry(entry);

            await queue.WaitAsync();
            try
            {
                if (IsDisposed || Disposing) return;
                entry.StartTime = DateTime.Now;
                entry.QueueDuration = entry.Clock.Elapsed;
                entry.Clock.Restart();
                entry.Status = "Running";
                UpdateEntryRow(entry);
                timer.Start();

                try
                {
                    var result = await Task.Run(execute);
                    entry.Messages = FormatMessages(result);
                    entry.Status = !result.Succeeded ? "Failed"
                        : result.Messages.OfType<XmlaWarning>().Any() ? "Completed with warnings" : "Completed";
                }
                catch (Exception error)
                {
                    entry.Messages = "Client error" + Environment.NewLine + NormalizeLines(error.Message);
                    entry.Status = "Failed";
                }
                finally
                {
                    entry.Clock.Stop();
                    entry.ExecutionDuration = entry.Clock.Elapsed;
                    entry.EndTime = DateTime.Now;
                    if (!IsDisposed && !Disposing)
                    {
                        UpdateEntryRow(entry);
                        if (!HasActiveSessionRefreshes())
                            timer.Stop();
                    }
                }
            }
            finally { queue.Release(); }

            if (!IsDisposed && !Disposing && currentContext != null &&
                string.Equals(currentContext.ModelKey, modelKey, StringComparison.OrdinalIgnoreCase) &&
                currentContext.IsPowerBiService && powerBiService?.IsSignedIn == true)
            {
                await ReloadAsync();
            }
        }

        private bool HasActiveSessionRefreshes() =>
            sessionEntries.Any(e => e.Clock.IsRunning);

        private void RebuildGrid()
        {
            var selected = grid.CurrentRow?.Tag as Entry;
            var merged = BuildMergedEntries(currentContext, serviceEntries, sessionEntries);

            grid.SuspendLayout();
            try
            {
                grid.Rows.Clear();
                foreach (var entry in merged)
                    AddRow(entry, grid.Rows.Count);
            }
            finally
            {
                grid.ResumeLayout();
            }

            if (selected != null)
                SelectEntry(selected);
            else if (grid.Rows.Count > 0)
                grid.CurrentCell = grid.Rows[0].Cells[0];

            UpdateSummary();
        }

        private void SelectEntry(Entry entry)
        {
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (ReferenceEquals(row.Tag, entry) ||
                    (row.Tag is Entry other && !string.IsNullOrEmpty(entry.RequestId) &&
                     string.Equals(other.RequestId, entry.RequestId, StringComparison.OrdinalIgnoreCase)))
                {
                    grid.CurrentCell = row.Cells[0];
                    return;
                }
            }
        }

        internal static List<Entry> BuildMergedEntries(ModelContext context, List<Entry> apiEntries, List<Entry> allSessionEntries)
        {
            if (context == null) return new List<Entry>();

            var result = new List<Entry>();
            var clonedApi = (apiEntries ?? new List<Entry>()).Select(e => e.CloneForDisplay()).ToList();
            var matchedApiIndices = new HashSet<int>();

            var matchingSession = (allSessionEntries ?? new List<Entry>())
                .Where(e => string.Equals(e.ModelKey, context.ModelKey, StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var session in matchingSession)
            {
                var matchedIdx = FindMatchingApiEntryIndex(clonedApi, matchedApiIndices, session);
                if (matchedIdx >= 0)
                {
                    matchedApiIndices.Add(matchedIdx);
                    if (session.IsActive)
                    {
                        // Keep live session entry while running so stopwatch & live status update smoothly.
                        result.Add(session);
                    }
                    else
                    {
                        var apiEntry = clonedApi[matchedIdx];
                        apiEntry.MergeSessionMetadata(session);
                        result.Add(apiEntry);
                    }
                }
                else
                {
                    result.Add(session);
                }
            }

            for (var i = 0; i < clonedApi.Count; i++)
            {
                if (!matchedApiIndices.Contains(i))
                    result.Add(clonedApi[i]);
            }

            return result
                .OrderByDescending(e => e.IsActive)
                .ThenByDescending(e => e.SortTime)
                .ToList();
        }

        private static int FindMatchingApiEntryIndex(List<Entry> apiEntries, HashSet<int> usedIndices, Entry session)
        {
            var sessionTime = session.StartTime ?? session.QueuedAt;
            var bestIdx = -1;
            var bestDelta = TimeSpan.FromSeconds(60);

            for (var i = 0; i < apiEntries.Count; i++)
            {
                if (usedIndices.Contains(i)) continue;
                var api = apiEntries[i];
                if (!string.Equals(api.RawRefreshType, "ViaXmlaEndpoint", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!api.StartTime.HasValue) continue;

                var delta = (api.StartTime.Value - sessionTime).Duration();
                if (delta <= bestDelta)
                {
                    bestDelta = delta;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }

        private DataGridViewRow AddRow(Entry entry, int index)
        {
            grid.Rows.Insert(index,
                entry.TypeDisplay,
                entry.ScopeDisplay,
                entry.Status,
                entry.StartTime?.ToString("g") ?? "",
                entry.EndTime?.ToString("g") ?? "",
                entry.Duration);
            var row = grid.Rows[index];
            row.Tag = entry;
            return row;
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

        private void UpdateRunningDurations()
        {
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Tag is Entry entry && entry.Clock.IsRunning) UpdateRow(row);
        }

        private void UpdateEntryRow(Entry entry)
        {
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (ReferenceEquals(row.Tag, entry))
                {
                    UpdateRow(row);
                    return;
                }
            }
        }

        private static void UpdateRow(DataGridViewRow row)
        {
            var entry = (Entry)row.Tag;
            row.Cells[0].Value = entry.TypeDisplay;
            row.Cells[1].Value = entry.ScopeDisplay;
            row.Cells[2].Value = entry.Status;
            row.Cells[3].Value = entry.StartTime?.ToString("g") ?? "";
            row.Cells[4].Value = entry.EndTime?.ToString("g") ?? "";
            row.Cells[5].Value = entry.Duration;
            entry.NotifyChanged();
        }

        private void ShowDetails(int rowIndex)
        {
            if (!(grid.Rows[rowIndex].Tag is Entry entry)) return;
            using (var dialog = new RefreshDetailsDialog(entry, powerBiService, getHandler?.Invoke()))
                dialog.ShowDialog(FindForm());
        }

        internal sealed class PartitionRefreshSnapshot
        {
            public string TableName { get; }
            public string PartitionName { get; }
            public string State { get; }
            public DateTime? RefreshedTimeLocal { get; }

            public PartitionRefreshSnapshot(string tableName, string partitionName, string state, DateTime? refreshedTimeLocal)
            {
                TableName = tableName ?? string.Empty;
                PartitionName = partitionName ?? string.Empty;
                State = state ?? string.Empty;
                RefreshedTimeLocal = refreshedTimeLocal;
            }
        }

        internal static List<PartitionRefreshSnapshot> MatchPartitionsToRefreshWindow(
            IEnumerable<PartitionRefreshSnapshot> partitions,
            DateTime? startTime,
            DateTime? endTime)
        {
            if (partitions == null || !startTime.HasValue)
                return new List<PartitionRefreshSnapshot>();

            var windowStart = startTime.Value.AddSeconds(-5);
            var windowEnd = (endTime ?? DateTime.Now).AddSeconds(15);

            return partitions
                .Where(p => p.RefreshedTimeLocal.HasValue &&
                            p.RefreshedTimeLocal.Value >= windowStart &&
                            p.RefreshedTimeLocal.Value <= windowEnd)
                .OrderBy(p => p.TableName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(p => p.PartitionName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static List<PartitionRefreshSnapshot> LoadLivePartitionSnapshots(TabularModelHandler handler, CancellationToken cancellation)
        {
            if (handler?.Model == null)
                return new List<PartitionRefreshSnapshot>();

            if (handler.IsConnected && handler.Database != null)
            {
                try
                {
                    var connectionString = handler.GetQueryConnectionString(handler.Database.Name);
                    var tokenProvider = handler.AccessTokenProvider;
                    var tablesDs = Database.ExecuteDax(
                        connectionString,
                        "SELECT [ID], [Name] FROM $SYSTEM.TMSCHEMA_TABLES",
                        cancellation,
                        tokenProvider);
                    var partitionsDs = Database.ExecuteDax(
                        connectionString,
                        "SELECT [TableID], [Name], [State], [RefreshedTime] FROM $SYSTEM.TMSCHEMA_PARTITIONS",
                        cancellation,
                        tokenProvider);

                    var tableNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (tablesDs?.Tables.Count > 0)
                    {
                        foreach (DataRow row in tablesDs.Tables[0].Rows)
                        {
                            var id = row["ID"]?.ToString();
                            var name = row["Name"]?.ToString();
                            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
                                tableNames[id] = name;
                        }
                    }

                    var snapshots = new List<PartitionRefreshSnapshot>();
                    if (partitionsDs?.Tables.Count > 0)
                    {
                        foreach (DataRow row in partitionsDs.Tables[0].Rows)
                        {
                            var tableId = row["TableID"]?.ToString() ?? string.Empty;
                            var tableName = tableNames.TryGetValue(tableId, out var found) ? found : tableId;
                            var partName = row["Name"]?.ToString() ?? string.Empty;
                            var state = FormatPartitionState(row["State"]);
                            var refreshed = ParseDmvDateTimeLocal(row["RefreshedTime"]);
                            snapshots.Add(new PartitionRefreshSnapshot(tableName, partName, state, refreshed));
                        }
                    }

                    if (snapshots.Count > 0)
                        return snapshots;
                }
                catch
                {
                    // Fall back to in-memory TOM metadata below.
                }
            }

            var fallback = new List<PartitionRefreshSnapshot>();
            foreach (var table in handler.Model.Tables)
            {
                foreach (var partition in table.Partitions)
                {
                    DateTime? refreshed = null;
                    if (partition.RefreshedTime.Year > 1900)
                    {
                        var dt = partition.RefreshedTime;
                        refreshed = dt.Kind == DateTimeKind.Utc ? dt.ToLocalTime()
                            : dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc).ToLocalTime()
                            : dt;
                    }
                    fallback.Add(new PartitionRefreshSnapshot(table.Name, partition.Name, partition.State.ToString(), refreshed));
                }
            }
            return fallback;
        }

        private static string FormatPartitionState(object value)
        {
            if (value == null || value == DBNull.Value) return string.Empty;
            if (int.TryParse(value.ToString(), out var code))
            {
                switch (code)
                {
                    case 1: return "Ready";
                    case 3: return "NoData";
                    case 4: return "CalculationNeeded";
                    case 5: return "SemanticError";
                    case 7: return "EvaluationError";
                    case 8: return "DependencyError";
                    case 9: return "Incomplete";
                    case 10: return "SyntaxError";
                }
            }
            return value.ToString();
        }

        private static DateTime? ParseDmvDateTimeLocal(object value)
        {
            if (value == null || value == DBNull.Value) return null;
            DateTime dt;
            if (value is DateTime direct)
                dt = direct;
            else if (!DateTime.TryParse(value.ToString(), out dt))
                return null;

            if (dt.Year <= 1900) return null;
            return dt.Kind == DateTimeKind.Local
                ? dt
                : DateTime.SpecifyKind(dt, DateTimeKind.Utc).ToLocalTime();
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

            public string ModelKey
            {
                get
                {
                    if (!string.IsNullOrWhiteSpace(DatasetId))
                        return $"pbi:{WorkspaceId ?? ""}:{DatasetId}";
                    if (IsConnected)
                        return $"db:{ServerConnection ?? ""}:{DatabaseId ?? DatabaseName ?? ModelName ?? ""}";
                    return $"file:{ModelName ?? ""}";
                }
            }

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

        internal sealed class Entry
        {
            public string ModelKey { get; private set; }
            public string Model { get; private set; }
            public string WorkspaceId { get; private set; }
            public string WorkspaceName { get; private set; }
            public string DatasetId { get; private set; }
            public string RequestId { get; private set; }
            public string RefreshId { get; private set; }
            public string RawRefreshType { get; private set; }
            public string TypeDisplay { get; private set; }
            public string[] Targets { get; set; }
            public string Mode { get; set; }
            public string CommitMode { get; set; }
            public string Origin { get; private set; }
            public string Command { get; private set; }
            public bool IsFromPowerBiService { get; private set; }
            public DateTime QueuedAt { get; private set; }
            public DateTime? StartTime { get; set; }
            public DateTime? EndTime { get; set; }
            public string Status { get; set; }
            public string ExtendedStatus { get; private set; }
            public string Messages { get; set; }
            public TimeSpan? QueueDuration { get; set; }
            public TimeSpan? ExecutionDuration { get; set; }
            public List<PowerBiRefreshAttempt> RefreshAttempts { get; private set; } = new List<PowerBiRefreshAttempt>();
            public readonly Stopwatch Clock = new Stopwatch();

            public bool IsActive =>
                Clock.IsRunning ||
                string.Equals(Status, "Running", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Status, "Queued", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Status, "In progress", StringComparison.OrdinalIgnoreCase);

            public DateTime SortTime => StartTime ?? QueuedAt;

            public string ScopeDisplay
            {
                get
                {
                    if (Targets == null || Targets.Length == 0)
                        return "Semantic model";
                    return Targets.Length == 1 ? Targets[0] : $"{Targets.Length:N0} tables";
                }
            }

            public TimeSpan? Elapsed
            {
                get
                {
                    if (Clock.IsRunning) return Clock.Elapsed;
                    if (ExecutionDuration.HasValue) return ExecutionDuration.Value;
                    if (StartTime.HasValue && EndTime.HasValue && EndTime.Value >= StartTime.Value)
                        return EndTime.Value - StartTime.Value;
                    return null;
                }
            }

            public string Duration => Elapsed is TimeSpan elapsed ? FormatShortDuration(elapsed) : "";

            public event Action Changed;
            public void NotifyChanged() => Changed?.Invoke();

            public static Entry CreateSession(string modelKey, string model, string[] targets, string mode, string origin, string command)
            {
                var entry = new Entry
                {
                    ModelKey = modelKey ?? string.Empty,
                    Model = model ?? string.Empty,
                    TypeDisplay = "Tabular Editor",
                    Targets = targets ?? Array.Empty<string>(),
                    Mode = mode ?? string.Empty,
                    Origin = origin ?? "Manual",
                    Command = command,
                    IsFromPowerBiService = false,
                    QueuedAt = DateTime.Now,
                    Status = "Queued"
                };
                entry.Clock.Start();
                return entry;
            }

            public static Entry FromPowerBi(ModelContext context, PowerBiRefreshEntry api)
            {
                var messages = PowerBiWorkspaceService.FormatServiceException(api.ServiceExceptionJson);
                if (string.IsNullOrWhiteSpace(messages) && api.RefreshAttempts != null)
                {
                    var attemptErrors = api.RefreshAttempts
                        .Select(a => PowerBiWorkspaceService.FormatServiceException(a.ServiceExceptionJson))
                        .Where(m => !string.IsNullOrWhiteSpace(m))
                        .Distinct()
                        .ToList();
                    if (attemptErrors.Count > 0)
                        messages = string.Join(Environment.NewLine + Environment.NewLine, attemptErrors);
                }

                return new Entry
                {
                    ModelKey = context?.ModelKey ?? string.Empty,
                    Model = context?.ModelName ?? string.Empty,
                    WorkspaceId = context?.WorkspaceId,
                    WorkspaceName = context?.WorkspaceName,
                    DatasetId = context?.DatasetId,
                    RequestId = api.RequestId,
                    RefreshId = api.Id,
                    RawRefreshType = api.RefreshType,
                    TypeDisplay = FriendlyRefreshType(api.RefreshType),
                    Targets = Array.Empty<string>(),
                    Mode = string.Empty,
                    Origin = FriendlyRefreshType(api.RefreshType),
                    IsFromPowerBiService = true,
                    QueuedAt = api.StartTime ?? DateTime.MinValue,
                    StartTime = api.StartTime,
                    EndTime = api.EndTime,
                    Status = FriendlyStatus(api.Status, api.ExtendedStatus),
                    ExtendedStatus = api.ExtendedStatus,
                    Messages = messages,
                    RefreshAttempts = api.RefreshAttempts?.ToList() ?? new List<PowerBiRefreshAttempt>()
                };
            }

            public Entry CloneForDisplay()
            {
                return new Entry
                {
                    ModelKey = ModelKey,
                    Model = Model,
                    WorkspaceId = WorkspaceId,
                    WorkspaceName = WorkspaceName,
                    DatasetId = DatasetId,
                    RequestId = RequestId,
                    RefreshId = RefreshId,
                    RawRefreshType = RawRefreshType,
                    TypeDisplay = TypeDisplay,
                    Targets = Targets?.ToArray() ?? Array.Empty<string>(),
                    Mode = Mode,
                    CommitMode = CommitMode,
                    Origin = Origin,
                    Command = Command,
                    IsFromPowerBiService = IsFromPowerBiService,
                    QueuedAt = QueuedAt,
                    StartTime = StartTime,
                    EndTime = EndTime,
                    Status = Status,
                    ExtendedStatus = ExtendedStatus,
                    Messages = Messages,
                    QueueDuration = QueueDuration,
                    ExecutionDuration = ExecutionDuration,
                    RefreshAttempts = RefreshAttempts?.ToList() ?? new List<PowerBiRefreshAttempt>()
                };
            }

            public void MergeSessionMetadata(Entry session)
            {
                if (session == null) return;
                if (session.Targets != null && session.Targets.Length > 0)
                    Targets = session.Targets;
                if (!string.IsNullOrWhiteSpace(session.Mode))
                    Mode = session.Mode;
                if (!string.IsNullOrWhiteSpace(session.Command))
                    Command = session.Command;
                if (!string.IsNullOrWhiteSpace(session.Origin))
                    Origin = $"Tabular Editor ({session.Origin})";
                if (session.QueueDuration.HasValue)
                    QueueDuration = session.QueueDuration;
                if (string.IsNullOrWhiteSpace(Messages) && !string.IsNullOrWhiteSpace(session.Messages))
                    Messages = session.Messages;
                if (session.Status == "Completed with warnings" && Status == "Completed")
                    Status = session.Status;
            }
        }

        private static string FormatShortDuration(TimeSpan elapsed)
        {
            if (elapsed.TotalSeconds < 60)
                return $"{elapsed.TotalSeconds:N1} s";
            if (elapsed.TotalHours < 1)
                return $"{(int)elapsed.TotalMinutes}m {elapsed.Seconds:00}s";
            return $"{(int)elapsed.TotalHours}h {elapsed.Minutes:00}m {elapsed.Seconds:00}s";
        }

        private sealed class RefreshDetailsDialog : Form
        {
            private readonly Entry entry;
            private readonly PowerBiWorkspaceService powerBiService;
            private readonly TabularModelHandler handler;
            private readonly CancellationTokenSource cts = new CancellationTokenSource();

            private readonly Label modeValue = ValueLabel("—");
            private readonly Label commitModeValue = ValueLabel("—");
            private readonly Label attemptsValue = ValueLabel("—");
            private readonly Label status = ValueLabel();
            private readonly Label started = ValueLabel();
            private readonly Label finished = ValueLabel();
            private readonly Label waiting = ValueLabel();
            private readonly Label duration = ValueLabel();

            private readonly GroupBox attemptsBox = new GroupBox { Text = "Refresh attempts", Dock = DockStyle.Fill, Padding = new Padding(8) };
            private readonly DataGridView attemptsGrid = CreateReadOnlyGrid();
            private Font attemptsHeaderFont;

            private readonly Label tablesNote = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 8) };
            private readonly DataGridView tablesGrid = CreateReadOnlyGrid();
            private Font tablesHeaderFont;

            private readonly TextBox messages = DetailTextBox("Refresh messages", true);
            private readonly Button copyMessages = new Button { Text = "Copy messages", AutoSize = true };

            public RefreshDetailsDialog(Entry entry, PowerBiWorkspaceService powerBiService, TabularModelHandler handler)
            {
                this.entry = entry;
                this.powerBiService = powerBiService;
                this.handler = handler;

                Text = "Refresh details";
                StartPosition = FormStartPosition.CenterParent;
                ClientSize = new Size(760, 540);
                MinimumSize = new Size(560, 420);
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                AutoScaleMode = AutoScaleMode.Dpi;

                var tabs = new ThemedTabControl { Dock = DockStyle.Fill };
                tabs.UseEditorTabStyle();

                // --- Overview tab ---
                var summary = new TabPage("Overview") { Padding = new Padding(14) };
                var facts = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true };
                facts.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                facts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

                AddFact(facts, "Model", ValueLabel(entry.Model));
                if (!string.IsNullOrWhiteSpace(entry.WorkspaceName))
                    AddFact(facts, "Workspace", ValueLabel(entry.WorkspaceName));
                AddFact(facts, "Type", ValueLabel(entry.TypeDisplay));

                modeValue.Text = !string.IsNullOrWhiteSpace(entry.Mode)
                    ? entry.Mode
                    : CanQueryExecutionDetails() ? "Loading…" : "—";
                AddFact(facts, "Mode", modeValue);

                commitModeValue.Text = !string.IsNullOrWhiteSpace(entry.CommitMode)
                    ? entry.CommitMode
                    : CanQueryExecutionDetails() ? "Loading…" : "—";
                if (!string.IsNullOrWhiteSpace(entry.CommitMode) || CanQueryExecutionDetails())
                    AddFact(facts, "Commit mode", commitModeValue);

                if (!string.IsNullOrWhiteSpace(entry.Origin) &&
                    !string.Equals(entry.Origin, entry.TypeDisplay, StringComparison.OrdinalIgnoreCase))
                {
                    AddFact(facts, "Requested from", ValueLabel(entry.Origin));
                }
                if (!string.IsNullOrWhiteSpace(entry.RefreshId))
                    AddFact(facts, "Refresh ID", ValueLabel(entry.RefreshId));
                if (!string.IsNullOrWhiteSpace(entry.RequestId))
                    AddFact(facts, "Request ID", ValueLabel(entry.RequestId));

                AddFact(facts, "Status", status);
                AddFact(facts, "Started at", started);
                AddFact(facts, "Finished at", finished);
                if (entry.QueueDuration.HasValue || !entry.IsFromPowerBiService)
                    AddFact(facts, "Time in queue", waiting);
                AddFact(facts, "Duration", duration);
                AddFact(facts, "Attempts", attemptsValue);

                attemptsGrid.Columns.Add("Attempt", "#");
                attemptsGrid.Columns["Attempt"].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                attemptsGrid.Columns["Attempt"].Width = 48;
                attemptsGrid.Columns.Add("Type", "Type");
                attemptsGrid.Columns.Add("Started", "Started");
                attemptsGrid.Columns.Add("Finished", "Finished");
                attemptsGrid.Columns.Add("Duration", "Duration");
                attemptsGrid.Columns.Add("Status", "Status");
                foreach (DataGridViewColumn col in attemptsGrid.Columns)
                    col.SortMode = DataGridViewColumnSortMode.NotSortable;

                attemptsBox.Controls.Add(attemptsGrid);
                summary.Controls.Add(attemptsBox);
                summary.Controls.Add(facts);
                tabs.TabPages.Add(summary);

                // --- Tables tab ---
                var tablesPage = new TabPage("Tables") { Padding = new Padding(14) };
                tablesGrid.Columns.Add("Table", "Table");
                tablesGrid.Columns.Add("Partition", "Partition");
                tablesGrid.Columns.Add("Status", "Status");
                tablesGrid.Columns.Add("RefreshedAt", "Refreshed at");
                foreach (DataGridViewColumn col in tablesGrid.Columns)
                    col.SortMode = DataGridViewColumnSortMode.NotSortable;

                tablesPage.Controls.Add(tablesGrid);
                tablesPage.Controls.Add(tablesNote);
                tabs.TabPages.Add(tablesPage);

                // --- Messages tab ---
                tabs.TabPages.Add(TextPage("Messages", messages, copyMessages, () => messages.Text));

                // --- TMSL tab ---
                if (!string.IsNullOrWhiteSpace(entry.Command))
                {
                    var command = DetailTextBox("TMSL command", false);
                    command.Text = NormalizeLines(entry.Command);
                    var codeFont = new Font(FontFamily.GenericMonospace, command.Font.Size);
                    command.Font = codeFont;
                    Disposed += (sender, args) => codeFont.Dispose();
                    var copyCommand = new Button { Text = "Copy TMSL", AutoSize = true };
                    tabs.TabPages.Add(TextPage("TMSL", command, copyCommand, () => entry.Command));
                }

                var close = new ModernButton("Close", primary: false) { Width = 84, DialogResult = DialogResult.Cancel };
                var actions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft,
                    Padding = new Padding(AppTheme.DialogPadding, 9, AppTheme.DialogPadding, 9),
                    WrapContents = false
                };
                actions.Controls.Add(close);
                Controls.Add(tabs);
                Controls.Add(actions);
                CancelButton = close;

                AppTheme.Apply(this);
                tabs.DrawDarkBackground = AppTheme.IsDark;
                AppTheme.ApplyDialogFooter(actions);
                close.ApplyTheme();
                tablesNote.ForeColor = AppTheme.TextMutedColor;
                ModernUi.StyleGrid(attemptsGrid, ref attemptsHeaderFont, minRowHeight: AppTheme.RowHeight, minHeaderHeight: 28);
                ModernUi.StyleGrid(tablesGrid, ref tablesHeaderFont, minRowHeight: AppTheme.RowHeight, minHeaderHeight: 28);

                entry.Changed += UpdateContent;
                Disposed += (sender, args) =>
                {
                    entry.Changed -= UpdateContent;
                    cts.Cancel();
                    cts.Dispose();
                    attemptsHeaderFont?.Dispose();
                    tablesHeaderFont?.Dispose();
                };

                PopulateAttemptsGrid();
                PopulateInitialTablesGrid();
                UpdateContent();

                Shown += async (s, e) => await LoadAdditionalDetailsAsync();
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

            private bool CanQueryExecutionDetails() =>
                powerBiService != null &&
                powerBiService.IsSignedIn &&
                entry.IsFromPowerBiService &&
                !string.IsNullOrWhiteSpace(entry.DatasetId) &&
                !string.IsNullOrWhiteSpace(entry.RequestId);

            private void PopulateAttemptsGrid()
            {
                attemptsGrid.Rows.Clear();
                var list = entry.RefreshAttempts ?? new List<PowerBiRefreshAttempt>();
                attemptsValue.Text = list.Count > 0 ? list.Count.ToString() : "—";
                attemptsBox.Visible = list.Count > 0;

                foreach (var attempt in list)
                {
                    var dur = attempt.StartTime.HasValue && attempt.EndTime.HasValue && attempt.EndTime.Value >= attempt.StartTime.Value
                        ? FormatShortDuration(attempt.EndTime.Value - attempt.StartTime.Value)
                        : "—";
                    var attemptStatus = !string.IsNullOrWhiteSpace(attempt.ServiceExceptionJson)
                        ? "Failed"
                        : attempt.EndTime.HasValue ? "Completed" : "In progress";
                    attemptsGrid.Rows.Add(
                        attempt.AttemptId > 0 ? attempt.AttemptId.ToString() : "—",
                        string.IsNullOrWhiteSpace(attempt.Type) ? "—" : attempt.Type,
                        attempt.StartTime?.ToString("G") ?? "—",
                        attempt.EndTime?.ToString("G") ?? "—",
                        dur,
                        attemptStatus);
                }
            }

            private void PopulateInitialTablesGrid()
            {
                tablesGrid.Rows.Clear();
                if (entry.Targets != null && entry.Targets.Length > 0 &&
                    !(entry.Targets.Length == 1 && string.Equals(entry.Targets[0], "Entire model", StringComparison.OrdinalIgnoreCase)))
                {
                    tablesNote.Text = entry.IsFromPowerBiService
                        ? "Refreshed objects:"
                        : "Objects requested from Tabular Editor:";
                    foreach (var target in entry.Targets)
                    {
                        var (table, partition) = ParseTargetLabel(target);
                        tablesGrid.Rows.Add(table, partition, entry.Status, entry.EndTime?.ToString("G") ?? "—");
                    }
                }
                else
                {
                    tablesNote.Text = "Loading table and partition details…";
                }
            }

            private static (string Table, string Partition) ParseTargetLabel(string label)
            {
                if (string.IsNullOrWhiteSpace(label)) return ("Semantic model", "—");
                if (label.StartsWith("Partition: ", StringComparison.OrdinalIgnoreCase))
                {
                    var rest = label.Substring("Partition: ".Length);
                    var sep = rest.IndexOf(" / ", StringComparison.Ordinal);
                    if (sep > 0)
                        return (rest.Substring(0, sep), rest.Substring(sep + 3));
                    return (rest, "—");
                }
                if (label.StartsWith("Table: ", StringComparison.OrdinalIgnoreCase))
                    return (label.Substring("Table: ".Length), "All partitions");
                return (label, "—");
            }

            private async Task LoadAdditionalDetailsAsync()
            {
                PowerBiRefreshExecutionDetails details = null;
                if (CanQueryExecutionDetails())
                {
                    details = await powerBiService.TryGetRefreshExecutionDetailsAsync(
                        entry.WorkspaceId, entry.DatasetId, entry.RequestId);
                    if (IsDisposed) return;

                    if (details != null)
                    {
                        if (!string.IsNullOrWhiteSpace(details.Type))
                            entry.Mode = details.Type;
                        if (!string.IsNullOrWhiteSpace(details.CommitMode))
                            entry.CommitMode = details.CommitMode;
                        if (details.RefreshAttempts.Count > 0 && (entry.RefreshAttempts == null || entry.RefreshAttempts.Count == 0))
                        {
                            entry.RefreshAttempts.AddRange(details.RefreshAttempts);
                            PopulateAttemptsGrid();
                        }
                        if (details.NumberOfAttempts.HasValue && (entry.RefreshAttempts == null || entry.RefreshAttempts.Count == 0))
                            attemptsValue.Text = details.NumberOfAttempts.Value.ToString();

                        if (details.Messages.Count > 0)
                        {
                            var combined = string.Join(Environment.NewLine + Environment.NewLine, details.Messages);
                            if (string.IsNullOrWhiteSpace(entry.Messages))
                                entry.Messages = combined;
                            else if (!entry.Messages.Contains(combined))
                                entry.Messages = entry.Messages + Environment.NewLine + Environment.NewLine + combined;
                            UpdateContent();
                        }
                    }
                }

                modeValue.Text = !string.IsNullOrWhiteSpace(entry.Mode) ? entry.Mode : "—";
                commitModeValue.Text = !string.IsNullOrWhiteSpace(entry.CommitMode) ? entry.CommitMode : "—";

                List<PartitionRefreshSnapshot> livePartitions = null;
                if (handler?.Model != null)
                {
                    try
                    {
                        livePartitions = await Task.Run(() => LoadLivePartitionSnapshots(handler, cts.Token));
                    }
                    catch
                    {
                        livePartitions = null;
                    }
                    if (IsDisposed) return;
                }

                PopulateResolvedTablesGrid(details, livePartitions);
            }

            private void PopulateResolvedTablesGrid(PowerBiRefreshExecutionDetails details, List<PartitionRefreshSnapshot> livePartitions)
            {
                var partitionLookup = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
                if (livePartitions != null)
                {
                    foreach (var p in livePartitions)
                    {
                        partitionLookup[$"{p.TableName}\0{p.PartitionName}"] = p.RefreshedTimeLocal;
                        if (!partitionLookup.ContainsKey(p.TableName) ||
                            (p.RefreshedTimeLocal.HasValue && (!partitionLookup[p.TableName].HasValue || p.RefreshedTimeLocal > partitionLookup[p.TableName])))
                        {
                            partitionLookup[p.TableName] = p.RefreshedTimeLocal;
                        }
                    }
                }

                // 1. Official objects from Power BI Refresh Execution Details API
                if (details != null && details.Objects.Count > 0)
                {
                    tablesGrid.Rows.Clear();
                    var tableCount = details.Objects.Select(o => o.Table).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    tablesNote.Text = $"Reported by Power BI Execution Details API ({details.Objects.Count:N0} object(s)" +
                        (tableCount > 0 ? $" across {tableCount:N0} table(s)" : "") + ").";

                    foreach (var obj in details.Objects)
                    {
                        DateTime? refreshedAt = null;
                        if (!string.IsNullOrWhiteSpace(obj.Table) && !string.IsNullOrWhiteSpace(obj.Partition))
                            partitionLookup.TryGetValue($"{obj.Table}\0{obj.Partition}", out refreshedAt);
                        else if (!string.IsNullOrWhiteSpace(obj.Table))
                            partitionLookup.TryGetValue(obj.Table, out refreshedAt);

                        tablesGrid.Rows.Add(
                            string.IsNullOrWhiteSpace(obj.Table) ? "Semantic model" : obj.Table,
                            string.IsNullOrWhiteSpace(obj.Partition) ? "All partitions" : obj.Partition,
                            string.IsNullOrWhiteSpace(obj.Status) ? entry.Status : obj.Status,
                            refreshedAt?.ToString("G") ?? "—");
                    }
                    return;
                }

                // 2. Explicit table/partition targets from Tabular Editor session
                if (entry.Targets != null && entry.Targets.Length > 0 &&
                    !(entry.Targets.Length == 1 && string.Equals(entry.Targets[0], "Entire model", StringComparison.OrdinalIgnoreCase)))
                {
                    return;
                }

                // 3. Match live model partitions whose RefreshedTime falls inside this refresh's [StartTime, EndTime] window
                if (livePartitions != null && livePartitions.Count > 0)
                {
                    var matched = MatchPartitionsToRefreshWindow(livePartitions, entry.StartTime, entry.EndTime);
                    tablesGrid.Rows.Clear();

                    if (matched.Count > 0)
                    {
                        var tableCount = matched.Select(p => p.TableName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                        tablesNote.Text = $"Matched {matched.Count:N0} partition(s) across {tableCount:N0} table(s) refreshed during this run (from live model metadata).";
                        foreach (var p in matched)
                        {
                            tablesGrid.Rows.Add(
                                p.TableName,
                                p.PartitionName,
                                string.IsNullOrWhiteSpace(p.State) ? "—" : p.State,
                                p.RefreshedTimeLocal?.ToString("G") ?? "—");
                        }
                    }
                    else
                    {
                        tablesNote.Text = "No per-table details are available for this refresh. Power BI only retains per-table history for Enhanced Refresh API runs, and no partitions in the model currently have a last-refreshed timestamp matching this run.";
                    }
                    return;
                }

                tablesGrid.Rows.Clear();
                tablesNote.Text = "No per-table details were returned for this refresh.";
            }

            private static Label ValueLabel(string text = "") => new Label
            {
                AutoSize = true, Text = text, UseMnemonic = false, Margin = new Padding(2, 3, 0, 4)
            };

            private static void AddFact(TableLayoutPanel layout, string label, Label value)
            {
                var key = ValueLabel(label);
                key.Margin = new Padding(0, 3, 20, 4);
                var row = layout.RowCount++;
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(key, 0, row);
                layout.Controls.Add(value, 1, row);
            }

            private static TextBox DetailTextBox(string name, bool wrap) => new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = wrap, TabStop = false,
                ScrollBars = wrap ? ScrollBars.Vertical : ScrollBars.Both, AccessibleName = name
            };

            private static TabPage TextPage(string title, TextBox body, Button copy, Func<string> text)
            {
                var page = new TabPage(title) { Padding = new Padding(12) };
                var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
                footer.Controls.Add(copy);
                page.Controls.Add(body);
                page.Controls.Add(footer);
                copy.Click += (sender, args) =>
                {
                    var value = text();
                    if (!string.IsNullOrWhiteSpace(value)) UIServices.ClipboardHelper.TrySetText(value);
                };
                return page;
            }

            private void UpdateContent()
            {
                status.Text = string.IsNullOrWhiteSpace(entry.ExtendedStatus) ||
                    string.Equals(entry.ExtendedStatus, entry.Status, StringComparison.OrdinalIgnoreCase)
                    ? entry.Status
                    : $"{entry.Status} ({entry.ExtendedStatus})";
                started.Text = entry.StartTime?.ToString("G") ?? "—";
                finished.Text = entry.EndTime?.ToString("G") ?? "—";
                waiting.Text = entry.QueueDuration.HasValue ? FormatElapsed(entry.QueueDuration.Value)
                    : entry.Clock.IsRunning && !entry.StartTime.HasValue ? FormatElapsed(entry.Clock.Elapsed) : "—";
                duration.Text = entry.Elapsed is TimeSpan elapsed ? FormatElapsed(elapsed) : "—";

                var content = entry.Messages;
                copyMessages.Enabled = !string.IsNullOrWhiteSpace(content);
                var display = copyMessages.Enabled ? content : entry.EndTime.HasValue
                    ? "The server returned no messages."
                    : entry.IsActive ? "Refresh is currently in progress."
                    : "No messages were reported for this refresh.";
                if (messages.Text != display) messages.Text = display;
            }

            private static string FormatElapsed(TimeSpan time) =>
                time.Days > 0 ? time.ToString(@"d\.hh\:mm\:ss") : time.ToString(@"hh\:mm\:ss\.f");
        }

        private static string FormatMessages(Database.RefreshResult result)
        {
            var contents = new StringBuilder();
            foreach (var message in result.Messages)
            {
                if (contents.Length > 0) contents.AppendLine().AppendLine();
                if (message is XmlaError error) contents.Append("Error · ").Append(error.ErrorCode);
                else if (message is XmlaWarning warning) contents.Append("Warning · ").Append(warning.WarningCode);
                else contents.Append("Information");
                if (!string.IsNullOrWhiteSpace(message.Source)) contents.Append(" · ").Append(message.Source);
                contents.AppendLine().Append(NormalizeLines(message.Description));
            }

            var failure = NormalizeLines(result.Failure);
            if (!string.IsNullOrWhiteSpace(failure) && !contents.ToString().Contains(failure))
            {
                if (contents.Length > 0) contents.AppendLine().AppendLine();
                contents.AppendLine("Server error").Append(failure);
            }
            if (contents.Length == 0 && !result.Succeeded)
                contents.Append("The server reported a refresh error.");
            return contents.ToString();
        }

        private static string NormalizeLines(string text) =>
            text?.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", Environment.NewLine) ?? "";
    }
}
