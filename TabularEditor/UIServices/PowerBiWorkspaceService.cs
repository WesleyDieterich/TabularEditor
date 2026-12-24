using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Identity.Client;
using Newtonsoft.Json.Linq;

namespace TabularEditor.UIServices
{
    internal sealed class PowerBiWorkspaceItem
    {
        public string Id { get; }
        public string Name { get; }

        public PowerBiWorkspaceItem(string id, string name)
        {
            Id = id ?? string.Empty;
            Name = name ?? string.Empty;
        }

        public override string ToString() => Name;
    }

    internal sealed class PowerBiSemanticModelItem
    {
        public string Id { get; }
        public string Name { get; }

        public PowerBiSemanticModelItem(string id, string name)
        {
            Id = id ?? string.Empty;
            Name = name ?? string.Empty;
        }

        public override string ToString() => Name;
    }

    internal sealed class PowerBiRefreshAttempt
    {
        public int AttemptId { get; }
        public DateTime? StartTime { get; }
        public DateTime? EndTime { get; }
        public string Type { get; }
        public string ServiceExceptionJson { get; }

        public PowerBiRefreshAttempt(int attemptId, DateTime? startTime, DateTime? endTime, string type, string serviceExceptionJson)
        {
            AttemptId = attemptId;
            StartTime = startTime;
            EndTime = endTime;
            Type = type ?? string.Empty;
            ServiceExceptionJson = serviceExceptionJson;
        }
    }

    internal sealed class PowerBiRefreshEntry
    {
        public string RequestId { get; }
        public string Id { get; }
        public string RefreshType { get; }
        public string Status { get; }
        public string ExtendedStatus { get; }
        public DateTime? StartTime { get; }
        public DateTime? EndTime { get; }
        public string ServiceExceptionJson { get; }
        public List<PowerBiRefreshAttempt> RefreshAttempts { get; }

        public PowerBiRefreshEntry(
            string requestId,
            string id,
            string refreshType,
            string status,
            string extendedStatus,
            DateTime? startTime,
            DateTime? endTime,
            string serviceExceptionJson,
            List<PowerBiRefreshAttempt> refreshAttempts = null)
        {
            RequestId = requestId ?? string.Empty;
            Id = id ?? string.Empty;
            RefreshType = refreshType ?? string.Empty;
            Status = status ?? string.Empty;
            ExtendedStatus = extendedStatus ?? string.Empty;
            StartTime = startTime;
            EndTime = endTime;
            ServiceExceptionJson = serviceExceptionJson;
            RefreshAttempts = refreshAttempts ?? new List<PowerBiRefreshAttempt>();
        }
    }

    internal sealed class PowerBiRefreshExecutionObject
    {
        public string Table { get; }
        public string Partition { get; }
        public string Status { get; }

        public PowerBiRefreshExecutionObject(string table, string partition, string status)
        {
            Table = table ?? string.Empty;
            Partition = partition ?? string.Empty;
            Status = status ?? string.Empty;
        }

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Table) && !string.IsNullOrWhiteSpace(Partition))
                    return $"Partition: {Table} / {Partition}";
                if (!string.IsNullOrWhiteSpace(Table))
                    return $"Table: {Table}";
                return "Semantic model";
            }
        }
    }

    internal sealed class PowerBiRefreshExecutionDetails
    {
        public string Type { get; }
        public string CurrentRefreshType { get; }
        public string CommitMode { get; }
        public string Status { get; }
        public string ExtendedStatus { get; }
        public int? NumberOfAttempts { get; }
        public List<PowerBiRefreshExecutionObject> Objects { get; }
        public List<string> Messages { get; }
        public List<PowerBiRefreshAttempt> RefreshAttempts { get; }

        public PowerBiRefreshExecutionDetails(
            string type,
            string commitMode,
            string status,
            string extendedStatus,
            int? numberOfAttempts,
            List<PowerBiRefreshExecutionObject> objects = null,
            List<string> messages = null,
            string currentRefreshType = null,
            List<PowerBiRefreshAttempt> refreshAttempts = null)
        {
            Type = type ?? string.Empty;
            CurrentRefreshType = currentRefreshType ?? string.Empty;
            CommitMode = commitMode ?? string.Empty;
            Status = status ?? string.Empty;
            ExtendedStatus = extendedStatus ?? string.Empty;
            NumberOfAttempts = numberOfAttempts;
            Objects = objects ?? new List<PowerBiRefreshExecutionObject>();
            Messages = messages ?? new List<string>();
            RefreshAttempts = refreshAttempts ?? new List<PowerBiRefreshAttempt>();
        }
    }

    internal sealed class PowerBiApiException : HttpRequestException
    {
        public int StatusCode { get; }
        public string ReasonPhrase { get; }
        public string ResponseBody { get; }

        public PowerBiApiException(int statusCode, string reasonPhrase, string responseBody)
            : base(BuildMessage(statusCode, reasonPhrase, responseBody))
        {
            StatusCode = statusCode;
            ReasonPhrase = reasonPhrase ?? string.Empty;
            ResponseBody = responseBody ?? string.Empty;
        }

        private static string BuildMessage(int statusCode, string reasonPhrase, string responseBody)
        {
            var baseMsg = $"Power BI API returned {statusCode} ({reasonPhrase}).";
            var detail = PowerBiWorkspaceService.ExtractApiErrorDetail(responseBody);
            return string.IsNullOrWhiteSpace(detail) ? baseMsg : $"{baseMsg} {detail}";
        }
    }

    internal sealed class PowerBiReportItem
    {
        public string Id { get; }
        public string Name { get; }
        public string ReportType { get; }
        public string DatasetId { get; }
        public string WorkspaceId { get; }
        public string WorkspaceName { get; }
        public string WebUrl { get; }

        public bool IsPaginated => string.Equals(ReportType, "PaginatedReport", StringComparison.OrdinalIgnoreCase);

        public PowerBiReportItem(
            string id,
            string name,
            string reportType,
            string datasetId,
            string workspaceId,
            string workspaceName,
            string webUrl)
        {
            Id = id ?? string.Empty;
            Name = name ?? string.Empty;
            ReportType = string.IsNullOrWhiteSpace(reportType) ? "PowerBIReport" : reportType;
            DatasetId = datasetId ?? string.Empty;
            WorkspaceId = workspaceId ?? string.Empty;
            WorkspaceName = workspaceName ?? string.Empty;
            WebUrl = webUrl ?? string.Empty;
        }
    }

    internal sealed class PowerBiReportDiscoveryResult
    {
        public List<PowerBiReportItem> Reports { get; } = new List<PowerBiReportItem>();
        public List<string> Warnings { get; } = new List<string>();
        public int WorkspacesScanned { get; set; }
        public int PaginatedReportsChecked { get; set; }
    }

    internal sealed class PowerBiReportExportResult
    {
        public byte[] Bytes { get; }
        public string FailureReason { get; }
        public bool Succeeded => Bytes != null && string.IsNullOrEmpty(FailureReason);

        public PowerBiReportExportResult(byte[] bytes, string failureReason)
        {
            Bytes = bytes;
            FailureReason = failureReason ?? string.Empty;
        }
    }

    internal sealed class FabricWorkspaceItem
    {
        public string Id { get; }
        public string DisplayName { get; }
        public string Type { get; }
        public string Description { get; }
        public string WorkspaceId { get; }

        public string Label => string.IsNullOrWhiteSpace(Type) ? DisplayName : $"{DisplayName} ({Type})";

        public FabricWorkspaceItem(string id, string displayName, string type, string description, string workspaceId)
        {
            Id = id ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            Type = type ?? string.Empty;
            Description = description ?? string.Empty;
            WorkspaceId = workspaceId ?? string.Empty;
        }

        public override string ToString() => Label;
    }

    internal sealed class PowerBiReportDefinitionPart
    {
        public string Path { get; }
        public string PayloadBase64 { get; }
        public string PayloadType { get; }

        public PowerBiReportDefinitionPart(string path, string payloadBase64, string payloadType)
        {
            Path = path ?? string.Empty;
            PayloadBase64 = payloadBase64 ?? string.Empty;
            PayloadType = payloadType ?? string.Empty;
        }
    }

    internal sealed class PowerBiReportDefinitionResult
    {
        public List<PowerBiReportDefinitionPart> Parts { get; }
        public string FailureReason { get; }
        public bool Succeeded => Parts != null && Parts.Count > 0 && string.IsNullOrEmpty(FailureReason);

        public PowerBiReportDefinitionResult(List<PowerBiReportDefinitionPart> parts, string failureReason)
        {
            Parts = parts;
            FailureReason = failureReason ?? string.Empty;
        }
    }

    internal sealed class PowerBiDatasetDatasource
    {
        public string Name { get; }
        public string DatasourceType { get; }
        public string Server { get; }
        public string Database { get; }
        public string Url { get; }
        public string Path { get; }
        public string GatewayId { get; }

        public PowerBiDatasetDatasource(
            string name,
            string datasourceType,
            string server,
            string database,
            string url,
            string path,
            string gatewayId)
        {
            Name = name ?? string.Empty;
            DatasourceType = datasourceType ?? string.Empty;
            Server = server ?? string.Empty;
            Database = database ?? string.Empty;
            Url = url ?? string.Empty;
            Path = path ?? string.Empty;
            GatewayId = gatewayId ?? string.Empty;
        }

        public string DisplayConnection
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Server) && !string.IsNullOrWhiteSpace(Database))
                    return $"{Server} / {Database}";
                if (!string.IsNullOrWhiteSpace(Server))
                    return Server;
                if (!string.IsNullOrWhiteSpace(Url))
                    return Url;
                if (!string.IsNullOrWhiteSpace(Path))
                    return Path;
                if (!string.IsNullOrWhiteSpace(Database))
                    return Database;
                return string.Empty;
            }
        }
    }

    internal sealed class PowerBiWorkspaceService
    {
        // Microsoft first-party public client ID for Power BI desktop/CLI user login (no custom Azure app registration needed).
        private const string PublicClientId = "ea0616ba-638b-4df5-95b9-636659ae5121";
        private const string Authority = "https://login.microsoftonline.com/organizations";
        private const string RedirectUri = "http://localhost";
        private static readonly string[] Scopes = { "https://analysis.windows.net/powerbi/api/.default" };
        private static readonly string[] FabricScopes = { "https://api.fabric.microsoft.com/.default" };
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        private static readonly HttpClient ExportHttp = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        static PowerBiWorkspaceService()
        {
            // .NET Framework 4.8 defaults to 2 concurrent connections per host, which throttles parallel API scans.
            if (ServicePointManager.DefaultConnectionLimit < 16)
                ServicePointManager.DefaultConnectionLimit = 16;
        }
        internal static TimeSpan ExportHttpClientTimeout => ExportHttp.Timeout;
        private static readonly object CacheLock = new object();

        private readonly string cachePath;
        private readonly IPublicClientApplication pca;
        private IAccount currentAccount;

        public PowerBiWorkspaceService()
            : this(AppPaths.CombineLocal("msal_cache.bin"))
        {
        }

        internal PowerBiWorkspaceService(string cacheFilePath)
        {
            cachePath = cacheFilePath;
            pca = PublicClientApplicationBuilder
                .Create(PublicClientId)
                .WithAuthority(Authority)
                .WithRedirectUri(RedirectUri)
                .Build();

            ConfigureTokenCache(pca.UserTokenCache);
        }

        public bool IsSignedIn => currentAccount != null;
        public string DisplayName { get; private set; }
        public string Username => currentAccount?.Username;

        public async Task<bool> TryRestoreSessionAsync()
        {
            var accounts = (await pca.GetAccountsAsync().ConfigureAwait(false)).ToList();
            var account = accounts.FirstOrDefault();
            if (account == null)
            {
                currentAccount = null;
                DisplayName = null;
                return false;
            }

            try
            {
                var result = await pca.AcquireTokenSilent(Scopes, account).ExecuteAsync().ConfigureAwait(false);
                SetSignedInResult(result);
                return true;
            }
            catch (MsalUiRequiredException)
            {
                currentAccount = null;
                DisplayName = null;
                return false;
            }
            catch
            {
                // If offline or transient error, keep cached account info so the user stays signed in.
                currentAccount = account;
                DisplayName = !string.IsNullOrWhiteSpace(Preferences.Current.PowerBiUserDisplayName)
                    ? Preferences.Current.PowerBiUserDisplayName
                    : account.Username;
                return true;
            }
        }

        public async Task<bool> SignInAsync()
        {
            var result = await pca.AcquireTokenInteractive(Scopes)
                .WithUseEmbeddedWebView(false)
                .WithPrompt(Prompt.SelectAccount)
                .ExecuteAsync()
                .ConfigureAwait(false);

            SetSignedInResult(result);
            return true;
        }

        public async Task SignOutAsync()
        {
            var accounts = (await pca.GetAccountsAsync().ConfigureAwait(false)).ToList();
            foreach (var account in accounts)
                await pca.RemoveAsync(account).ConfigureAwait(false);

            currentAccount = null;
            DisplayName = null;
            Preferences.Current.PowerBiUserDisplayName = string.Empty;
            Preferences.Current.Save();

            lock (CacheLock)
            {
                try
                {
                    if (File.Exists(cachePath))
                        File.Delete(cachePath);
                }
                catch
                {
                }
            }
        }

        public async Task<List<PowerBiWorkspaceItem>> GetWorkspacesAsync()
        {
            var token = await AcquireAccessTokenAsync().ConfigureAwait(false);
            var json = await GetJsonAsync("https://api.powerbi.com/v1.0/myorg/groups", token).ConfigureAwait(false);
            return ParseWorkspacesJson(json);
        }

        public async Task<List<PowerBiSemanticModelItem>> GetSemanticModelsAsync(string workspaceId)
        {
            if (string.IsNullOrWhiteSpace(workspaceId))
                return new List<PowerBiSemanticModelItem>();

            var token = await AcquireAccessTokenAsync().ConfigureAwait(false);
            var url = $"https://api.powerbi.com/v1.0/myorg/groups/{Uri.EscapeDataString(workspaceId)}/datasets";
            var json = await GetJsonAsync(url, token).ConfigureAwait(false);
            return ParseSemanticModelsJson(json);
        }

        public async Task<List<PowerBiDatasetDatasource>> GetDatasetDatasourcesAsync(
            string workspaceId,
            string datasetId,
            CancellationToken cancellation = default)
        {
            if (string.IsNullOrWhiteSpace(datasetId))
                return new List<PowerBiDatasetDatasource>();

            var token = await AcquireAccessTokenAsync().ConfigureAwait(false);
            var url = string.IsNullOrWhiteSpace(workspaceId)
                ? $"https://api.powerbi.com/v1.0/myorg/datasets/{Uri.EscapeDataString(datasetId)}/datasources"
                : $"https://api.powerbi.com/v1.0/myorg/groups/{Uri.EscapeDataString(workspaceId)}/datasets/{Uri.EscapeDataString(datasetId)}/datasources";
            var json = await GetJsonAsync(url, token, cancellation).ConfigureAwait(false);
            return ParseDatasourcesJson(json);
        }

        public async Task<List<PowerBiReportItem>> GetReportsInWorkspaceAsync(
            string workspaceId,
            string workspaceName,
            CancellationToken cancellation = default)
        {
            var token = await AcquireAccessTokenAsync().ConfigureAwait(false);
            return await GetReportsInWorkspaceWithTokenAsync(workspaceId, workspaceName, token, cancellation).ConfigureAwait(false);
        }

        private async Task<List<PowerBiReportItem>> GetReportsInWorkspaceWithTokenAsync(
            string workspaceId,
            string workspaceName,
            string token,
            CancellationToken cancellation)
        {
            var url = string.IsNullOrWhiteSpace(workspaceId)
                ? "https://api.powerbi.com/v1.0/myorg/reports"
                : $"https://api.powerbi.com/v1.0/myorg/groups/{Uri.EscapeDataString(workspaceId)}/reports";
            var json = await GetJsonAsync(url, token, cancellation).ConfigureAwait(false);
            return ParseReportsJson(json, workspaceId ?? string.Empty, string.IsNullOrWhiteSpace(workspaceName) ? "My Workspace" : workspaceName);
        }

        public async Task<List<PowerBiDatasetDatasource>> GetReportDatasourcesAsync(
            string workspaceId,
            string reportId,
            CancellationToken cancellation = default)
        {
            if (string.IsNullOrWhiteSpace(reportId))
                return new List<PowerBiDatasetDatasource>();

            var token = await AcquireAccessTokenAsync().ConfigureAwait(false);
            return await GetReportDatasourcesWithTokenAsync(workspaceId, reportId, token, cancellation).ConfigureAwait(false);
        }

        private async Task<List<PowerBiDatasetDatasource>> GetReportDatasourcesWithTokenAsync(
            string workspaceId,
            string reportId,
            string token,
            CancellationToken cancellation)
        {
            var url = string.IsNullOrWhiteSpace(workspaceId)
                ? $"https://api.powerbi.com/v1.0/myorg/reports/{Uri.EscapeDataString(reportId)}/datasources"
                : $"https://api.powerbi.com/v1.0/myorg/groups/{Uri.EscapeDataString(workspaceId)}/reports/{Uri.EscapeDataString(reportId)}/datasources";
            var json = await GetJsonAsync(url, token, cancellation).ConfigureAwait(false);
            return ParseDatasourcesJson(json);
        }

        public async Task<PowerBiReportDiscoveryResult> DiscoverConnectedReportsAsync(
            string targetWorkspaceName,
            string targetDatasetId,
            string targetDatasetName,
            Action<string> reportProgress = null,
            CancellationToken cancellation = default,
            bool includeMyWorkspace = false)
        {
            var result = new PowerBiReportDiscoveryResult();
            if (string.IsNullOrWhiteSpace(targetDatasetId))
                return result;

            reportProgress?.Invoke("Loading accessible workspaces...");
            var token = await AcquireAccessTokenAsync().ConfigureAwait(false);
            // Shared workspaces via /v1.0/myorg/groups; My Workspace is included only when opted in.
            var workspaces = await GetWorkspacesAsync().ConfigureAwait(false);
            if (includeMyWorkspace)
                workspaces.Add(new PowerBiWorkspaceItem(string.Empty, "My Workspace"));
            cancellation.ThrowIfCancellationRequested();

            result.WorkspacesScanned = workspaces.Count;
            var concurrency = new SemaphoreSlim(8);
            var sync = new object();
            var completed = 0;
            var paginatedToInspect = new List<(PowerBiWorkspaceItem Workspace, PowerBiReportItem Report)>();

            // Phase 1: List reports across workspaces in parallel (up to 8 concurrent)
            var workspaceTasks = workspaces.Select(async ws =>
            {
                await concurrency.WaitAsync(cancellation).ConfigureAwait(false);
                try
                {
                    cancellation.ThrowIfCancellationRequested();
                    List<PowerBiReportItem> reports;
                    try
                    {
                        reports = await GetReportsInWorkspaceWithTokenAsync(ws.Id, ws.Name, token, cancellation).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        lock (sync)
                            result.Warnings.Add($"Workspace \"{ws.Name}\": could not list reports ({ex.Message})");
                        return;
                    }

                    foreach (var report in reports)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (!report.IsPaginated)
                        {
                            if (string.Equals(report.DatasetId, targetDatasetId, StringComparison.OrdinalIgnoreCase))
                            {
                                lock (sync)
                                    result.Reports.Add(report);
                            }
                        }
                        else
                        {
                            lock (sync)
                                result.PaginatedReportsChecked++;

                            // Fast path: some Fabric/Power BI paginated reports expose datasetId directly.
                            if (!string.IsNullOrWhiteSpace(report.DatasetId) &&
                                string.Equals(report.DatasetId, targetDatasetId, StringComparison.OrdinalIgnoreCase))
                            {
                                lock (sync)
                                    result.Reports.Add(report);
                            }
                            else
                            {
                                lock (sync)
                                    paginatedToInspect.Add((ws, report));
                            }
                        }
                    }
                }
                finally
                {
                    var done = Interlocked.Increment(ref completed);
                    reportProgress?.Invoke($"Scanning workspaces ({done}/{workspaces.Count})...");
                    concurrency.Release();
                }
            }).ToList();

            await Task.WhenAll(workspaceTasks).ConfigureAwait(false);

            // Phase 2: Inspect paginated report datasources in parallel (up to 8 concurrent)
            if (paginatedToInspect.Count > 0)
            {
                var pagCompleted = 0;
                var pagTasks = paginatedToInspect.Select(async item =>
                {
                    await concurrency.WaitAsync(cancellation).ConfigureAwait(false);
                    try
                    {
                        cancellation.ThrowIfCancellationRequested();
                        List<PowerBiDatasetDatasource> datasources;
                        try
                        {
                            datasources = await GetReportDatasourcesWithTokenAsync(item.Workspace.Id, item.Report.Id, token, cancellation).ConfigureAwait(false);
                        }
                        catch (PowerBiApiException apiEx) when (apiEx.StatusCode == 400)
                        {
                            // Subreports without datasources or paginated reports with dynamic/unsupported
                            // connection strings often return 400 on /datasources. Fall back to inspecting
                            // the exported .rdl XML directly before warning.
                            var exportUrl = string.IsNullOrWhiteSpace(item.Workspace.Id)
                                ? $"https://api.powerbi.com/v1.0/myorg/reports/{Uri.EscapeDataString(item.Report.Id)}/Export"
                                : $"https://api.powerbi.com/v1.0/myorg/groups/{Uri.EscapeDataString(item.Workspace.Id)}/reports/{Uri.EscapeDataString(item.Report.Id)}/Export";
                            var export = await DownloadReportBytesAsync(
                                exportUrl, token, 20L * 1024 * 1024, TimeSpan.FromSeconds(15), cancellation).ConfigureAwait(false);
                            if (!export.Succeeded)
                                throw;

                            datasources = ParseRdlDatasources(export.Bytes);
                        }

                        if (PaginatedReportMatchesSemanticModel(datasources, targetWorkspaceName, targetDatasetId, targetDatasetName))
                        {
                            lock (sync)
                                result.Reports.Add(item.Report);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        lock (sync)
                            result.Warnings.Add($"Paginated report \"{item.Report.Name}\" ({item.Workspace.Name}): could not read datasources ({ex.Message})");
                    }
                    finally
                    {
                        var done = Interlocked.Increment(ref pagCompleted);
                        reportProgress?.Invoke($"Checking paginated reports ({done}/{paginatedToInspect.Count})...");
                        concurrency.Release();
                    }
                }).ToList();

                await Task.WhenAll(pagTasks).ConfigureAwait(false);
            }

            result.Reports.Sort((a, b) =>
            {
                var wsCmp = StringComparer.CurrentCultureIgnoreCase.Compare(a.WorkspaceName, b.WorkspaceName);
                return wsCmp != 0 ? wsCmp : StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            });
            return result;
        }

        public async Task<PowerBiReportExportResult> ExportReportAsync(
            PowerBiReportItem report,
            long maxBytes = 100L * 1024 * 1024,
            TimeSpan? timeout = null,
            CancellationToken cancellation = default)
        {
            if (report == null || string.IsNullOrWhiteSpace(report.Id))
                return new PowerBiReportExportResult(null, "Invalid report identifier.");

            var token = await AcquireAccessTokenAsync().ConfigureAwait(false);
            var baseUrl = string.IsNullOrWhiteSpace(report.WorkspaceId)
                ? $"https://api.powerbi.com/v1.0/myorg/reports/{Uri.EscapeDataString(report.Id)}/Export"
                : $"https://api.powerbi.com/v1.0/myorg/groups/{Uri.EscapeDataString(report.WorkspaceId)}/reports/{Uri.EscapeDataString(report.Id)}/Export";
            var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(60);

            if (report.IsPaginated)
                return await DownloadReportBytesAsync(baseUrl, token, maxBytes, effectiveTimeout, cancellation).ConfigureAwait(false);

            // PowerBIReport: request thin LiveConnect layout first so XMLA-modified, Direct Lake,
            // Incremental Refresh, and large models export cleanly without bundling DataModel.
            var liveResult = await DownloadReportBytesAsync(baseUrl + "?downloadType=LiveConnect", token, maxBytes, effectiveTimeout, cancellation).ConfigureAwait(false);
            if (liveResult.Succeeded || cancellation.IsCancellationRequested)
                return liveResult;

            // Fall back to plain Export when LiveConnect returns HTTP 400 or 404 (e.g. non-live or legacy report).
            if (liveResult.FailureReason.Contains("400") || liveResult.FailureReason.Contains("404"))
            {
                var fallback = await DownloadReportBytesAsync(baseUrl, token, maxBytes, effectiveTimeout, cancellation).ConfigureAwait(false);
                if (fallback.Succeeded)
                    return fallback;
            }

            return liveResult;
        }

        public async Task<List<FabricWorkspaceItem>> GetFabricItemsInWorkspaceAsync(
            string workspaceId,
            CancellationToken cancellation = default)
        {
            if (string.IsNullOrWhiteSpace(workspaceId))
                return new List<FabricWorkspaceItem>();

            var token = await AcquireFabricAccessTokenAsync().ConfigureAwait(false);
            var all = new List<FabricWorkspaceItem>();
            string continuationToken = null;

            for (var page = 0; page < 25; page++)
            {
                var url = $"https://api.fabric.microsoft.com/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/items";
                if (!string.IsNullOrWhiteSpace(continuationToken))
                    url += "?continuationToken=" + Uri.EscapeDataString(continuationToken);

                var json = await GetJsonAsync(url, token, cancellation).ConfigureAwait(false);
                var batch = ParseFabricItemsJson(json, workspaceId, out continuationToken);
                all.AddRange(batch);

                if (string.IsNullOrWhiteSpace(continuationToken))
                    break;
            }

            all.Sort((a, b) =>
            {
                var nameCmp = StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName, b.DisplayName);
                return nameCmp != 0 ? nameCmp : StringComparer.OrdinalIgnoreCase.Compare(a.Type, b.Type);
            });
            return all;
        }

        internal static List<FabricWorkspaceItem> ParseFabricItemsJson(
            string json,
            string workspaceId,
            out string continuationToken)
        {
            continuationToken = null;
            var items = new List<FabricWorkspaceItem>();
            if (string.IsNullOrWhiteSpace(json)) return items;

            var root = JObject.Parse(json);
            continuationToken = root["continuationToken"]?.Value<string>();
            var values = root["value"] as JArray;
            if (values == null) return items;

            foreach (var obj in values.OfType<JObject>())
            {
                var id = obj["id"]?.Value<string>();
                var displayName = obj["displayName"]?.Value<string>();
                var type = obj["type"]?.Value<string>();
                var desc = obj["description"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(displayName))
                    continue;
                items.Add(new FabricWorkspaceItem(id, displayName, type, desc, workspaceId));
            }
            return items;
        }

        public async Task<PowerBiReportDefinitionResult> GetFabricItemDefinitionAsync(
            string workspaceId,
            FabricWorkspaceItem item,
            TimeSpan? timeout = null,
            CancellationToken cancellation = default)
        {
            if (string.IsNullOrWhiteSpace(workspaceId) || item == null || string.IsNullOrWhiteSpace(item.Id))
                return new PowerBiReportDefinitionResult(null, "Invalid Fabric workspace or item identifier.");

            var token = await AcquireFabricAccessTokenAsync().ConfigureAwait(false);
            var url = $"https://api.fabric.microsoft.com/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/items/{Uri.EscapeDataString(item.Id)}/getDefinition";
            if (string.Equals(item.Type, "SemanticModel", StringComparison.OrdinalIgnoreCase))
                url += "?format=TMDL";

            var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(90);
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                linked.CancelAfter(effectiveTimeout);
                try
                {
                    const int maxRetries = 3;
                    for (var attempt = 0; ; attempt++)
                    {
                        using (var request = new HttpRequestMessage(HttpMethod.Post, url))
                        {
                            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                            using (var response = await ExportHttp.SendAsync(request, linked.Token).ConfigureAwait(false))
                            {
                                if ((int)response.StatusCode == 429 && attempt < maxRetries)
                                {
                                    var delay = GetRetryAfterDelay(response, attempt);
                                    await Task.Delay(delay, linked.Token).ConfigureAwait(false);
                                    continue;
                                }

                                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                                if (response.StatusCode == HttpStatusCode.OK)
                                {
                                    var parts = ParseFabricReportDefinitionJson(body);
                                    return parts.Count > 0
                                        ? new PowerBiReportDefinitionResult(parts, null)
                                        : new PowerBiReportDefinitionResult(null, "Fabric getDefinition returned no definition parts.");
                                }

                                if (response.StatusCode == HttpStatusCode.Accepted)
                                {
                                    var operationUrl = ResolveFabricOperationUrl(response);
                                    if (string.IsNullOrWhiteSpace(operationUrl))
                                        return new PowerBiReportDefinitionResult(null, "Fabric getDefinition returned 202 without operation Location header.");

                                    var initialDelay = GetFabricPollDelay(response);
                                    return await PollFabricReportDefinitionAsync(operationUrl, token, initialDelay, linked.Token).ConfigureAwait(false);
                                }

                                // Fallback for Fabric item types that do not support getDefinition (e.g., Lakehouse, Warehouse, SQLEndpoint):
                                if (response.StatusCode == HttpStatusCode.BadRequest || response.StatusCode == HttpStatusCode.NotFound)
                                {
                                    var metaFallback = await TryGetFabricItemMetadataFallbackAsync(workspaceId, item.Id, token, linked.Token).ConfigureAwait(false);
                                    if (metaFallback != null)
                                        return metaFallback;
                                }

                                var detail = ExtractFabricErrorSummary(body);
                                var suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : ": " + detail;
                                return new PowerBiReportDefinitionResult(null, $"Fabric getDefinition failed (HTTP {(int)response.StatusCode} {response.ReasonPhrase}{suffix})");
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    return new PowerBiReportDefinitionResult(null, $"Fabric getDefinition timed out after {(int)effectiveTimeout.TotalSeconds}s");
                }
            }
        }

        private async Task<PowerBiReportDefinitionResult> TryGetFabricItemMetadataFallbackAsync(
            string workspaceId,
            string itemId,
            string token,
            CancellationToken cancellation)
        {
            try
            {
                var metaUrl = $"https://api.fabric.microsoft.com/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/items/{Uri.EscapeDataString(itemId)}";
                var json = await GetJsonAsync(metaUrl, token, cancellation).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json)) return null;
                var formatted = JToken.Parse(json).ToString(Newtonsoft.Json.Formatting.Indented);
                var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(formatted));
                return new PowerBiReportDefinitionResult(
                    new List<PowerBiReportDefinitionPart>
                    {
                        new PowerBiReportDefinitionPart("item-metadata.json", b64, "InlineBase64")
                    },
                    null);
            }
            catch
            {
                return null;
            }
        }

        public async Task<PowerBiReportDefinitionResult> GetFabricReportDefinitionAsync(
            PowerBiReportItem report,
            TimeSpan? timeout = null,
            CancellationToken cancellation = default)
        {
            if (report == null || string.IsNullOrWhiteSpace(report.Id))
                return new PowerBiReportDefinitionResult(null, "Invalid report identifier.");
            if (string.IsNullOrWhiteSpace(report.WorkspaceId))
                return new PowerBiReportDefinitionResult(null, "My Workspace uses Power BI Export API.");

            var token = await AcquireFabricAccessTokenAsync().ConfigureAwait(false);
            var url = $"https://api.fabric.microsoft.com/v1/workspaces/{Uri.EscapeDataString(report.WorkspaceId)}/reports/{Uri.EscapeDataString(report.Id)}/getDefinition";
            var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(60);

            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                linked.CancelAfter(effectiveTimeout);
                try
                {
                    // 1. Trigger getDefinition (returns 200 OK synchronously or 202 Accepted for LRO)
                    const int maxRetries = 3;
                    for (var attempt = 0; ; attempt++)
                    {
                        using (var request = new HttpRequestMessage(HttpMethod.Post, url))
                        {
                            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                            using (var response = await ExportHttp.SendAsync(request, linked.Token).ConfigureAwait(false))
                            {
                                if ((int)response.StatusCode == 429 && attempt < maxRetries)
                                {
                                    var delay = GetRetryAfterDelay(response, attempt);
                                    await Task.Delay(delay, linked.Token).ConfigureAwait(false);
                                    continue;
                                }

                                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                                if (response.StatusCode == HttpStatusCode.OK)
                                {
                                    var parts = ParseFabricReportDefinitionJson(body);
                                    return parts.Count > 0
                                        ? new PowerBiReportDefinitionResult(parts, null)
                                        : new PowerBiReportDefinitionResult(null, "Fabric getDefinition returned no definition parts.");
                                }

                                if (response.StatusCode == HttpStatusCode.Accepted)
                                {
                                    var operationUrl = ResolveFabricOperationUrl(response);
                                    if (string.IsNullOrWhiteSpace(operationUrl))
                                        return new PowerBiReportDefinitionResult(null, "Fabric getDefinition returned 202 without operation Location header.");

                                    var initialDelay = GetFabricPollDelay(response);
                                    return await PollFabricReportDefinitionAsync(operationUrl, token, initialDelay, linked.Token).ConfigureAwait(false);
                                }

                                var detail = ExtractFabricErrorSummary(body);
                                var suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : ": " + detail;
                                return new PowerBiReportDefinitionResult(null, $"Fabric getDefinition failed (HTTP {(int)response.StatusCode} {response.ReasonPhrase}{suffix})");
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                {
                    return new PowerBiReportDefinitionResult(null, $"Fabric getDefinition timed out after {(int)effectiveTimeout.TotalSeconds}s");
                }
            }
        }

        private async Task<PowerBiReportDefinitionResult> PollFabricReportDefinitionAsync(
            string operationUrl,
            string accessToken,
            TimeSpan initialDelay,
            CancellationToken cancellation)
        {
            var delay = initialDelay;
            for (var poll = 0; poll < 40; poll++)
            {
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, cancellation).ConfigureAwait(false);

                using (var request = new HttpRequestMessage(HttpMethod.Get, operationUrl))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    using (var response = await ExportHttp.SendAsync(request, cancellation).ConfigureAwait(false))
                    {
                        if ((int)response.StatusCode == 429)
                        {
                            delay = GetRetryAfterDelay(response, poll);
                            continue;
                        }

                        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (!response.IsSuccessStatusCode)
                        {
                            var detail = ExtractFabricErrorSummary(body);
                            var suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : ": " + detail;
                            return new PowerBiReportDefinitionResult(null, $"Fabric operation poll failed (HTTP {(int)response.StatusCode} {response.ReasonPhrase}{suffix})");
                        }

                        // Some Fabric operations return definition directly on the Location URL once ready
                        var directParts = ParseFabricReportDefinitionJson(body);
                        if (directParts.Count > 0)
                            return new PowerBiReportDefinitionResult(directParts, null);

                        var status = TryReadFabricOperationStatus(body, out var errorMsg);
                        if (string.Equals(status, "Succeeded", StringComparison.OrdinalIgnoreCase))
                        {
                            var resultUrl = response.Headers.Location?.AbsoluteUri;
                            if (string.IsNullOrWhiteSpace(resultUrl))
                                resultUrl = operationUrl.TrimEnd('/') + "/result";

                            return await FetchFabricDefinitionResultAsync(resultUrl, accessToken, cancellation).ConfigureAwait(false);
                        }

                        if (string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                        {
                            var reason = string.IsNullOrWhiteSpace(errorMsg)
                                ? $"Fabric getDefinition {status.ToLowerInvariant()}"
                                : $"Fabric getDefinition {status.ToLowerInvariant()}: {errorMsg}";
                            return new PowerBiReportDefinitionResult(null, reason);
                        }

                        delay = GetFabricPollDelay(response);
                    }
                }
            }

            return new PowerBiReportDefinitionResult(null, "Fabric getDefinition did not complete in time.");
        }

        private async Task<PowerBiReportDefinitionResult> FetchFabricDefinitionResultAsync(
            string resultUrl,
            string accessToken,
            CancellationToken cancellation)
        {
            const int maxRetries = 3;
            for (var attempt = 0; ; attempt++)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, resultUrl))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    using (var response = await ExportHttp.SendAsync(request, cancellation).ConfigureAwait(false))
                    {
                        if ((int)response.StatusCode == 429 && attempt < maxRetries)
                        {
                            var delay = GetRetryAfterDelay(response, attempt);
                            await Task.Delay(delay, cancellation).ConfigureAwait(false);
                            continue;
                        }

                        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (!response.IsSuccessStatusCode)
                        {
                            var detail = ExtractFabricErrorSummary(body);
                            var suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : ": " + detail;
                            return new PowerBiReportDefinitionResult(null, $"Fabric getDefinition result failed (HTTP {(int)response.StatusCode} {response.ReasonPhrase}{suffix})");
                        }

                        var parts = ParseFabricReportDefinitionJson(body);
                        return parts.Count > 0
                            ? new PowerBiReportDefinitionResult(parts, null)
                            : new PowerBiReportDefinitionResult(null, "Fabric getDefinition result contained no definition parts.");
                    }
                }
            }
        }

        private static string ResolveFabricOperationUrl(HttpResponseMessage response)
        {
            var location = response?.Headers?.Location?.ToString();
            if (!string.IsNullOrWhiteSpace(location))
                return location;

            if (response?.Headers != null &&
                response.Headers.TryGetValues("x-ms-operation-id", out var values))
            {
                var opId = values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
                if (!string.IsNullOrWhiteSpace(opId))
                    return $"https://api.fabric.microsoft.com/v1/operations/{Uri.EscapeDataString(opId.Trim())}";
            }

            return null;
        }

        private static TimeSpan GetFabricPollDelay(HttpResponseMessage response)
        {
            var retryAfter = response?.Headers?.RetryAfter;
            if (retryAfter?.Delta.HasValue == true)
            {
                var secs = Math.Max(1, Math.Min(10, retryAfter.Delta.Value.TotalSeconds));
                return TimeSpan.FromSeconds(secs);
            }
            return TimeSpan.FromSeconds(2);
        }

        private static string TryReadFabricOperationStatus(string json, out string errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var root = JObject.Parse(json);
                var status = root["status"]?.Value<string>();
                var err = root["error"] as JObject;
                if (err != null)
                {
                    var code = err["errorCode"]?.Value<string>();
                    var msg = err["message"]?.Value<string>();
                    errorMessage = string.IsNullOrWhiteSpace(code) ? msg : $"{code}: {msg}";
                }
                return status;
            }
            catch
            {
                return null;
            }
        }

        private static string ExtractFabricErrorSummary(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var root = JObject.Parse(json);
                var code = root["errorCode"]?.Value<string>() ?? root["error"]?["code"]?.Value<string>();
                var msg = root["message"]?.Value<string>() ?? root["error"]?["message"]?.Value<string>();
                if (!string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(msg))
                    return $"{code} - {msg}";
                return !string.IsNullOrWhiteSpace(msg) ? msg : code;
            }
            catch
            {
                return null;
            }
        }

        internal static List<PowerBiReportDefinitionPart> ParseFabricReportDefinitionJson(string json)
        {
            var items = new List<PowerBiReportDefinitionPart>();
            if (string.IsNullOrWhiteSpace(json)) return items;

            var root = JObject.Parse(json);
            var parts = root["definition"]?["parts"] as JArray ?? root["parts"] as JArray;
            if (parts == null) return items;

            foreach (var part in parts.OfType<JObject>())
            {
                var path = part["path"]?.Value<string>();
                var payload = part["payload"]?.Value<string>();
                var payloadType = part["payloadType"]?.Value<string>();
                if (!string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(payload))
                    items.Add(new PowerBiReportDefinitionPart(path, payload, payloadType));
            }

            return items;
        }

        private async Task<PowerBiReportExportResult> DownloadReportBytesAsync(
            string url,
            string accessToken,
            long maxBytes,
            TimeSpan timeout,
            CancellationToken cancellation)
        {
            const int maxRetries = 3;
            for (var attempt = 0; ; attempt++)
            {
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    linked.CancelAfter(timeout);
                    try
                    {
                        using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                        {
                            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                            using (var response = await ExportHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false))
                            {
                                if ((int)response.StatusCode == 429 && attempt < maxRetries)
                                {
                                    var delay = GetRetryAfterDelay(response, attempt);
                                    await Task.Delay(delay, cancellation).ConfigureAwait(false);
                                    continue;
                                }

                                if (!response.IsSuccessStatusCode)
                                    return new PowerBiReportExportResult(null, $"Export blocked or unsupported (HTTP {(int)response.StatusCode} {response.ReasonPhrase})");

                                var contentLength = response.Content.Headers.ContentLength;
                                if (contentLength.HasValue && contentLength.Value > maxBytes)
                                    return new PowerBiReportExportResult(null, $"Skipped (exceeds {maxBytes / (1024 * 1024)} MB limit)");

                                using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                                using (var ms = new MemoryStream())
                                {
                                    var buffer = new byte[81920];
                                    long total = 0;
                                    int read;
                                    while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, linked.Token).ConfigureAwait(false)) > 0)
                                    {
                                        total += read;
                                        if (total > maxBytes)
                                            return new PowerBiReportExportResult(null, $"Skipped (exceeds {maxBytes / (1024 * 1024)} MB limit)");
                                        ms.Write(buffer, 0, read);
                                    }
                                    return new PowerBiReportExportResult(ms.ToArray(), null);
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
                    {
                        return new PowerBiReportExportResult(null, $"Skipped (timed out after {(int)timeout.TotalSeconds}s)");
                    }
                }
            }
        }

        internal static List<PowerBiReportItem> ParseReportsJson(string json, string workspaceId, string workspaceName)
        {
            var items = new List<PowerBiReportItem>();
            if (string.IsNullOrWhiteSpace(json)) return items;

            var root = JObject.Parse(json);
            var values = root["value"] as JArray;
            if (values == null) return items;

            foreach (var token in values.OfType<JObject>())
            {
                var id = token["id"]?.Value<string>();
                var name = token["name"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
                    continue;

                items.Add(new PowerBiReportItem(
                    id: id,
                    name: name,
                    reportType: token["reportType"]?.Value<string>(),
                    datasetId: token["datasetId"]?.Value<string>(),
                    workspaceId: workspaceId,
                    workspaceName: workspaceName,
                    webUrl: token["webUrl"]?.Value<string>()));
            }

            return items;
        }

        internal static bool PaginatedReportMatchesSemanticModel(
            IEnumerable<PowerBiDatasetDatasource> datasources,
            string targetWorkspaceName,
            string targetDatasetId,
            string targetDatasetName)
        {
            if (datasources == null) return false;

            var hasGuidDatasetId = !string.IsNullOrWhiteSpace(targetDatasetId) && Guid.TryParse(targetDatasetId.Trim(), out _);

            foreach (var ds in datasources)
            {
                if (ds == null) continue;
                var db = (ds.Database ?? string.Empty).Trim();
                var server = (ds.Server ?? string.Empty).Trim();
                var url = (ds.Url ?? string.Empty).Trim();
                var path = (ds.Path ?? string.Empty).Trim();

                // (a) Direct datasetId match
                if (!string.IsNullOrWhiteSpace(targetDatasetId) &&
                    string.Equals(db, targetDatasetId, StringComparison.OrdinalIgnoreCase))
                    return true;

                // (b) Native Power BI Semantic Model binding: sobe_wowvirtualserver-<datasetId>
                //     or any virtual server / connection field embedding the semantic model GUID.
                if (!string.IsNullOrWhiteSpace(targetDatasetId) &&
                    db.StartsWith("sobe_wowvirtualserver-", StringComparison.OrdinalIgnoreCase))
                {
                    var suffix = db.Substring("sobe_wowvirtualserver-".Length).Trim();
                    if (string.Equals(suffix, targetDatasetId, StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                if (hasGuidDatasetId &&
                    (db.IndexOf(targetDatasetId, StringComparison.OrdinalIgnoreCase) >= 0 ||
                     server.IndexOf(targetDatasetId, StringComparison.OrdinalIgnoreCase) >= 0 ||
                     url.IndexOf(targetDatasetId, StringComparison.OrdinalIgnoreCase) >= 0 ||
                     path.IndexOf(targetDatasetId, StringComparison.OrdinalIgnoreCase) >= 0))
                    return true;

                // (c) XMLA endpoint binding: powerbi://api.powerbi.com/v1.0/myorg/<workspaceName> + <datasetName>
                if (!string.IsNullOrWhiteSpace(targetWorkspaceName) && !string.IsNullOrWhiteSpace(targetDatasetName))
                {
                    var wsFromServer = TryExtractWorkspaceNameFromXmla(server);
                    if (!string.IsNullOrWhiteSpace(wsFromServer) &&
                        string.Equals(wsFromServer, targetWorkspaceName, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(db, targetDatasetName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            return false;
        }

        internal static List<PowerBiDatasetDatasource> ParseDatasourcesJson(string json)
        {
            var items = new List<PowerBiDatasetDatasource>();
            if (string.IsNullOrWhiteSpace(json)) return items;

            var root = JObject.Parse(json);
            var values = root["value"] as JArray;
            if (values == null) return items;

            foreach (var token in values.OfType<JObject>())
            {
                var conn = token["connectionDetails"] as JObject;
                items.Add(new PowerBiDatasetDatasource(
                    name: token["name"]?.Value<string>(),
                    datasourceType: token["datasourceType"]?.Value<string>(),
                    server: conn?["server"]?.Value<string>(),
                    database: conn?["database"]?.Value<string>(),
                    url: conn?["url"]?.Value<string>(),
                    path: conn?["path"]?.Value<string>(),
                    gatewayId: token["gatewayId"]?.Value<string>()));
            }

            return items;
        }

        internal static string ExtractApiErrorDetail(string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody)) return string.Empty;
            try
            {
                var root = JObject.Parse(responseBody);
                var err = root["error"] as JObject;
                if (err != null)
                {
                    var code = err["code"]?.Value<string>();
                    var msg = err["message"]?.Value<string>();
                    var pbiErr = err["pbi.error"] as JObject;
                    if (pbiErr != null)
                    {
                        if (string.IsNullOrWhiteSpace(code))
                            code = pbiErr["code"]?.Value<string>();
                        if (string.IsNullOrWhiteSpace(msg))
                            msg = pbiErr["details"]?.FirstOrDefault()?["detail"]?["value"]?.Value<string>();
                    }

                    var combined = !string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(msg)
                        ? $"{code}: {msg}"
                        : (!string.IsNullOrWhiteSpace(msg) ? msg : code);
                    if (!string.IsNullOrWhiteSpace(combined))
                        return combined.Trim().Length > 240 ? combined.Trim().Substring(0, 240).TrimEnd() + "…" : combined.Trim();
                }
            }
            catch
            {
            }

            var plain = responseBody.Trim();
            if (plain.StartsWith("<", StringComparison.Ordinal)) return string.Empty;
            return plain.Length > 200 ? plain.Substring(0, 200).TrimEnd() + "…" : plain;
        }

        internal static List<PowerBiDatasetDatasource> ParseRdlDatasources(byte[] rdlBytes)
        {
            var items = new List<PowerBiDatasetDatasource>();
            if (rdlBytes == null || rdlBytes.Length == 0) return items;

            try
            {
                using (var ms = new MemoryStream(rdlBytes))
                {
                    var doc = XDocument.Load(ms);
                    foreach (var dsEl in doc.Descendants().Where(e => string.Equals(e.Name.LocalName, "DataSource", StringComparison.OrdinalIgnoreCase)))
                    {
                        var name = dsEl.Attribute("Name")?.Value ?? string.Empty;
                        var connProps = dsEl.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "ConnectionProperties", StringComparison.OrdinalIgnoreCase));
                        if (connProps == null) continue;

                        var provider = connProps.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "DataProvider", StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;
                        var connectString = connProps.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "ConnectString", StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(connectString)) continue;

                        string server = null;
                        string database = null;
                        string url = null;
                        foreach (var part in connectString.Split(';'))
                        {
                            var eq = part.IndexOf('=');
                            if (eq <= 0) continue;
                            var key = part.Substring(0, eq).Trim();
                            var val = part.Substring(eq + 1).Trim().Trim('"');
                            if (key.Equals("Data Source", StringComparison.OrdinalIgnoreCase) ||
                                key.Equals("Server", StringComparison.OrdinalIgnoreCase))
                            {
                                server = val;
                                if (val.StartsWith("http", StringComparison.OrdinalIgnoreCase) ||
                                    val.StartsWith("powerbi://", StringComparison.OrdinalIgnoreCase) ||
                                    val.StartsWith("pbiazure://", StringComparison.OrdinalIgnoreCase))
                                    url = val;
                            }
                            else if (key.Equals("Initial Catalog", StringComparison.OrdinalIgnoreCase) ||
                                     key.Equals("Database", StringComparison.OrdinalIgnoreCase) ||
                                     key.Equals("Catalog", StringComparison.OrdinalIgnoreCase))
                            {
                                database = val;
                            }
                        }

                        items.Add(new PowerBiDatasetDatasource(
                            name: name,
                            datasourceType: provider,
                            server: server,
                            database: database,
                            url: url,
                            path: null,
                            gatewayId: null));
                    }
                }
            }
            catch
            {
            }

            return items;
        }

        public async Task<List<PowerBiRefreshEntry>> GetRefreshHistoryAsync(string workspaceId, string datasetId, int top = 60)
        {
            if (string.IsNullOrWhiteSpace(datasetId))
                return new List<PowerBiRefreshEntry>();

            var token = await AcquireAccessTokenAsync().ConfigureAwait(false);
            var clampedTop = Math.Max(1, Math.Min(top, 200));
            var url = string.IsNullOrWhiteSpace(workspaceId)
                ? $"https://api.powerbi.com/v1.0/myorg/datasets/{Uri.EscapeDataString(datasetId)}/refreshes?$top={clampedTop}"
                : $"https://api.powerbi.com/v1.0/myorg/groups/{Uri.EscapeDataString(workspaceId)}/datasets/{Uri.EscapeDataString(datasetId)}/refreshes?$top={clampedTop}";
            var json = await GetJsonAsync(url, token).ConfigureAwait(false);
            return ParseRefreshHistoryJson(json);
        }

        public async Task<PowerBiRefreshExecutionDetails> TryGetRefreshExecutionDetailsAsync(string workspaceId, string datasetId, string requestId)
        {
            if (string.IsNullOrWhiteSpace(datasetId) || string.IsNullOrWhiteSpace(requestId))
                return null;

            try
            {
                var token = await AcquireAccessTokenAsync().ConfigureAwait(false);
                var url = string.IsNullOrWhiteSpace(workspaceId)
                    ? $"https://api.powerbi.com/v1.0/myorg/datasets/{Uri.EscapeDataString(datasetId)}/refreshes/{Uri.EscapeDataString(requestId)}"
                    : $"https://api.powerbi.com/v1.0/myorg/groups/{Uri.EscapeDataString(workspaceId)}/datasets/{Uri.EscapeDataString(datasetId)}/refreshes/{Uri.EscapeDataString(requestId)}";
                var json = await GetJsonAsync(url, token).ConfigureAwait(false);
                return ParseRefreshExecutionDetailsJson(json);
            }
            catch
            {
                return null;
            }
        }

        public async Task<(PowerBiWorkspaceItem Workspace, PowerBiSemanticModelItem Model)?> ResolveSemanticModelAsync(
            string serverNameOrConnectionString,
            string databaseId,
            string databaseName)
        {
            var workspaceName = TryExtractWorkspaceNameFromXmla(serverNameOrConnectionString);
            if (string.IsNullOrWhiteSpace(workspaceName))
                return null;

            var workspaces = await GetWorkspacesAsync().ConfigureAwait(false);
            var workspace = workspaces.FirstOrDefault(w =>
                string.Equals(w.Name, workspaceName, StringComparison.OrdinalIgnoreCase));
            if (workspace == null)
                return null;

            var models = await GetSemanticModelsAsync(workspace.Id).ConfigureAwait(false);
            PowerBiSemanticModelItem model = null;
            if (!string.IsNullOrWhiteSpace(databaseId))
            {
                model = models.FirstOrDefault(m =>
                    string.Equals(m.Id, databaseId, StringComparison.OrdinalIgnoreCase));
            }
            if (model == null && !string.IsNullOrWhiteSpace(databaseName))
            {
                model = models.FirstOrDefault(m =>
                    string.Equals(m.Name, databaseName, StringComparison.OrdinalIgnoreCase));
            }

            return model != null ? (workspace, model) : ((PowerBiWorkspaceItem, PowerBiSemanticModelItem)?)null;
        }

        internal static string BuildXmlaEndpoint(string workspaceName) =>
            "powerbi://api.powerbi.com/v1.0/myorg/" + Uri.EscapeDataString(workspaceName ?? string.Empty);

        internal static string TryExtractWorkspaceNameFromXmla(string serverNameOrConnectionString)
        {
            if (string.IsNullOrWhiteSpace(serverNameOrConnectionString))
                return null;

            const string marker = "powerbi://api.powerbi.com/v1.0/myorg/";
            var idx = serverNameOrConnectionString.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                return null;

            var start = idx + marker.Length;
            var end = serverNameOrConnectionString.Length;
            for (var i = start; i < serverNameOrConnectionString.Length; i++)
            {
                var ch = serverNameOrConnectionString[i];
                if (ch == ';' || ch == '?' || ch == '/' || ch == '"' || ch == '\'')
                {
                    end = i;
                    break;
                }
            }

            if (end <= start)
                return null;

            var raw = serverNameOrConnectionString.Substring(start, end - start).Trim();
            if (string.IsNullOrEmpty(raw))
                return null;

            try
            {
                return Uri.UnescapeDataString(raw);
            }
            catch
            {
                return raw;
            }
        }

        internal static List<PowerBiRefreshEntry> ParseRefreshHistoryJson(string json)
        {
            var items = new List<PowerBiRefreshEntry>();
            if (string.IsNullOrWhiteSpace(json)) return items;

            var root = JObject.Parse(json);
            var values = root["value"] as JArray;
            if (values == null) return items;

            foreach (var token in values.OfType<JObject>())
            {
                var attempts = new List<PowerBiRefreshAttempt>();
                if (token["refreshAttempts"] is JArray attemptsArray)
                {
                    foreach (var attemptToken in attemptsArray.OfType<JObject>())
                    {
                        attempts.Add(new PowerBiRefreshAttempt(
                            attemptToken["attemptId"]?.Value<int>() ?? 0,
                            ParseApiDateTimeLocal(attemptToken["startTime"]),
                            ParseApiDateTimeLocal(attemptToken["endTime"]),
                            attemptToken["type"]?.Value<string>(),
                            attemptToken["serviceExceptionJson"]?.Value<string>()));
                    }
                }

                items.Add(new PowerBiRefreshEntry(
                    requestId: token["requestId"]?.Value<string>(),
                    id: token["id"]?.ToString(),
                    refreshType: token["refreshType"]?.Value<string>(),
                    status: token["status"]?.Value<string>(),
                    extendedStatus: token["extendedStatus"]?.Value<string>(),
                    startTime: ParseApiDateTimeLocal(token["startTime"]),
                    endTime: ParseApiDateTimeLocal(token["endTime"]),
                    serviceExceptionJson: token["serviceExceptionJson"]?.Value<string>(),
                    refreshAttempts: attempts));
            }

            items.Sort((a, b) => Nullable.Compare(b.StartTime, a.StartTime));
            return items;
        }

        internal static PowerBiRefreshExecutionDetails ParseRefreshExecutionDetailsJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var root = JObject.Parse(json);

            var objects = new List<PowerBiRefreshExecutionObject>();
            if (root["objects"] is JArray objArray)
            {
                foreach (var obj in objArray.OfType<JObject>())
                {
                    objects.Add(new PowerBiRefreshExecutionObject(
                        obj["table"]?.Value<string>(),
                        obj["partition"]?.Value<string>(),
                        obj["status"]?.Value<string>()));
                }
            }

            var messages = new List<string>();
            if (root["messages"] is JArray msgArray)
            {
                foreach (var msg in msgArray.OfType<JObject>())
                {
                    var type = msg["type"]?.Value<string>();
                    var code = msg["code"]?.Value<string>();
                    var text = msg["message"]?.Value<string>();
                    if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(code)) continue;
                    var header = string.Join(" · ", new[] { type, code }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    messages.Add(string.IsNullOrEmpty(header) ? text : header + Environment.NewLine + text);
                }
            }

            var attempts = new List<PowerBiRefreshAttempt>();
            if (root["refreshAttempts"] is JArray attemptsArray)
            {
                foreach (var attemptToken in attemptsArray.OfType<JObject>())
                {
                    attempts.Add(new PowerBiRefreshAttempt(
                        attemptToken["attemptId"]?.Value<int>() ?? 0,
                        ParseApiDateTimeLocal(attemptToken["startTime"]),
                        ParseApiDateTimeLocal(attemptToken["endTime"]),
                        attemptToken["type"]?.Value<string>(),
                        attemptToken["serviceExceptionJson"]?.Value<string>()));
                }
            }

            return new PowerBiRefreshExecutionDetails(
                type: root["type"]?.Value<string>(),
                commitMode: root["commitMode"]?.Value<string>(),
                status: root["status"]?.Value<string>(),
                extendedStatus: root["extendedStatus"]?.Value<string>(),
                numberOfAttempts: root["numberOfAttempts"]?.Value<int?>(),
                objects: objects,
                messages: messages,
                currentRefreshType: root["currentRefreshType"]?.Value<string>(),
                refreshAttempts: attempts);
        }

        internal static string FormatServiceException(string serviceExceptionJson)
        {
            if (string.IsNullOrWhiteSpace(serviceExceptionJson))
                return string.Empty;

            var trimmed = serviceExceptionJson.Trim();
            try
            {
                var token = JToken.Parse(trimmed);
                if (token is JObject obj)
                {
                    var sb = new StringBuilder();
                    var errorCode = obj["errorCode"]?.Value<string>()
                        ?? obj["error"]?["code"]?.Value<string>();
                    var errorDescription = obj["errorDescription"]?.Value<string>()
                        ?? obj["error"]?["pbi.error"]?["parameters"]?.ToString()
                        ?? obj["message"]?.Value<string>();

                    if (!string.IsNullOrWhiteSpace(errorCode))
                        sb.Append("Error · ").AppendLine(errorCode);
                    if (!string.IsNullOrWhiteSpace(errorDescription))
                        sb.AppendLine(errorDescription);

                    if (obj["error"]?["pbi.error"]?["details"] is JArray details)
                    {
                        foreach (var detail in details.OfType<JObject>())
                        {
                            var detailCode = detail["code"]?.Value<string>();
                            var detailMsg = detail["detail"]?["value"]?.Value<string>();
                            if (!string.IsNullOrWhiteSpace(detailMsg))
                            {
                                if (sb.Length > 0) sb.AppendLine();
                                if (!string.IsNullOrWhiteSpace(detailCode))
                                    sb.Append(detailCode).Append(": ");
                                sb.AppendLine(detailMsg);
                            }
                        }
                    }

                    if (sb.Length > 0)
                        return sb.ToString().TrimEnd();
                }
                return token.ToString(Newtonsoft.Json.Formatting.Indented);
            }
            catch
            {
                return trimmed;
            }
        }

        private static DateTime? ParseApiDateTimeLocal(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
                return null;

            if (token.Type == JTokenType.Date)
            {
                var dt = token.Value<DateTime>();
                return dt.Kind == DateTimeKind.Utc ? dt.ToLocalTime() : dt;
            }

            var raw = token.Value<string>();
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
                return dto.ToLocalTime().DateTime;

            return null;
        }

        internal static List<PowerBiWorkspaceItem> ParseWorkspacesJson(string json)
        {
            var items = new List<PowerBiWorkspaceItem>();
            if (string.IsNullOrWhiteSpace(json)) return items;

            var root = JObject.Parse(json);
            var values = root["value"] as JArray;
            if (values == null) return items;

            foreach (var token in values)
            {
                var id = token["id"]?.Value<string>();
                var name = token["name"]?.Value<string>();
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                    items.Add(new PowerBiWorkspaceItem(id, name));
            }

            items.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
            return items;
        }

        internal static List<PowerBiSemanticModelItem> ParseSemanticModelsJson(string json)
        {
            var items = new List<PowerBiSemanticModelItem>();
            if (string.IsNullOrWhiteSpace(json)) return items;

            var root = JObject.Parse(json);
            var values = root["value"] as JArray;
            if (values == null) return items;

            foreach (var token in values)
            {
                var id = token["id"]?.Value<string>();
                var name = token["name"]?.Value<string>();
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                    items.Add(new PowerBiSemanticModelItem(id, name));
            }

            items.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
            return items;
        }

        public async Task<(string Token, DateTimeOffset ExpiresOn)> AcquireAnalysisServicesTokenAsync()
        {
            var result = await AcquireAuthenticationResultAsync().ConfigureAwait(false);
            return (result.AccessToken, result.ExpiresOn);
        }

        public (string Token, DateTimeOffset ExpiresOn) AcquireAnalysisServicesToken() =>
            Task.Run(() => AcquireAnalysisServicesTokenAsync()).GetAwaiter().GetResult();

        private async Task<string> AcquireAccessTokenAsync()
        {
            var result = await AcquireAuthenticationResultAsync().ConfigureAwait(false);
            return result.AccessToken;
        }

        private async Task<string> AcquireFabricAccessTokenAsync()
        {
            if (currentAccount == null)
            {
                var accounts = (await pca.GetAccountsAsync().ConfigureAwait(false)).ToList();
                currentAccount = accounts.FirstOrDefault();
            }

            if (currentAccount != null)
            {
                try
                {
                    var result = await pca.AcquireTokenSilent(FabricScopes, currentAccount).ExecuteAsync().ConfigureAwait(false);
                    return result.AccessToken;
                }
                catch
                {
                    // Fall back to the Power BI API token silently — Fabric report endpoints also accept it.
                }
            }

            return await AcquireAccessTokenAsync().ConfigureAwait(false);
        }

        private async Task<AuthenticationResult> AcquireAuthenticationResultAsync()
        {
            if (currentAccount == null)
            {
                var accounts = (await pca.GetAccountsAsync().ConfigureAwait(false)).ToList();
                currentAccount = accounts.FirstOrDefault();
            }
            if (currentAccount == null)
                throw new InvalidOperationException("Not signed in to Power BI.");

            try
            {
                var result = await pca.AcquireTokenSilent(Scopes, currentAccount).ExecuteAsync().ConfigureAwait(false);
                SetSignedInResult(result);
                return result;
            }
            catch (MsalUiRequiredException)
            {
                var result = await pca.AcquireTokenInteractive(Scopes)
                    .WithAccount(currentAccount)
                    .WithUseEmbeddedWebView(false)
                    .ExecuteAsync()
                    .ConfigureAwait(false);
                SetSignedInResult(result);
                return result;
            }
        }

        private async Task<string> GetJsonAsync(string url, string accessToken, CancellationToken cancellation = default)
        {
            const int maxRetries = 3;
            for (var attempt = 0; ; attempt++)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    using (var response = await Http.SendAsync(request, cancellation).ConfigureAwait(false))
                    {
                        if ((int)response.StatusCode == 429 && attempt < maxRetries)
                        {
                            var delay = GetRetryAfterDelay(response, attempt);
                            await Task.Delay(delay, cancellation).ConfigureAwait(false);
                            continue;
                        }

                        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (!response.IsSuccessStatusCode)
                            throw new PowerBiApiException((int)response.StatusCode, response.ReasonPhrase, body);
                        return body;
                    }
                }
            }
        }

        internal static TimeSpan GetRetryAfterDelay(HttpResponseMessage response, int attempt)
        {
            var retryAfter = response?.Headers?.RetryAfter;
            if (retryAfter?.Delta.HasValue == true)
            {
                var secs = Math.Max(1, Math.Min(30, retryAfter.Delta.Value.TotalSeconds));
                return TimeSpan.FromSeconds(secs);
            }
            if (retryAfter?.Date.HasValue == true)
            {
                var delta = retryAfter.Date.Value - DateTimeOffset.UtcNow;
                var secs = Math.Max(1, Math.Min(30, delta.TotalSeconds));
                return TimeSpan.FromSeconds(secs);
            }
            return TimeSpan.FromSeconds(Math.Min(16, Math.Pow(2, attempt + 1)));
        }

        private void SetSignedInResult(AuthenticationResult result)
        {
            currentAccount = result.Account;
            var nameClaim = result.ClaimsPrincipal?.FindFirst("name")?.Value;
            DisplayName = !string.IsNullOrWhiteSpace(nameClaim) ? nameClaim : result.Account?.Username;
            if (!string.IsNullOrWhiteSpace(DisplayName) &&
                !string.Equals(Preferences.Current.PowerBiUserDisplayName, DisplayName, StringComparison.Ordinal))
            {
                Preferences.Current.PowerBiUserDisplayName = DisplayName;
                Preferences.Current.Save();
            }
        }

        private void ConfigureTokenCache(ITokenCache tokenCache)
        {
            tokenCache.SetBeforeAccess(args =>
            {
                lock (CacheLock)
                {
                    try
                    {
                        if (!File.Exists(cachePath)) return;
                        var encrypted = File.ReadAllBytes(cachePath);
                        if (encrypted.Length == 0) return;
                        var decrypted = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                        args.TokenCache.DeserializeMsalV3(decrypted);
                    }
                    catch
                    {
                        try { if (File.Exists(cachePath)) File.Delete(cachePath); } catch { }
                    }
                }
            });

            tokenCache.SetAfterAccess(args =>
            {
                if (!args.HasStateChanged) return;
                lock (CacheLock)
                {
                    try
                    {
                        var dir = Path.GetDirectoryName(cachePath);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        var data = args.TokenCache.SerializeMsalV3();
                        var encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
                        File.WriteAllBytes(cachePath, encrypted);
                    }
                    catch
                    {
                    }
                }
            });
        }
    }
}
