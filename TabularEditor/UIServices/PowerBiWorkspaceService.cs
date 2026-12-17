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
            : base($"Power BI API returned {statusCode} ({reasonPhrase}).")
        {
            StatusCode = statusCode;
            ReasonPhrase = reasonPhrase ?? string.Empty;
            ResponseBody = responseBody ?? string.Empty;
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
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        private static readonly object CacheLock = new object();

        private readonly string cachePath;
        private readonly IPublicClientApplication pca;
        private IAccount currentAccount;

        public PowerBiWorkspaceService()
            : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TabularEditor", "msal_cache.bin"))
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
