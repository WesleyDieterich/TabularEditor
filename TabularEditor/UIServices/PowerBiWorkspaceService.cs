using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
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

        internal static string BuildXmlaEndpoint(string workspaceName) =>
            "powerbi://api.powerbi.com/v1.0/myorg/" + Uri.EscapeDataString(workspaceName ?? string.Empty);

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

        private async Task<string> GetJsonAsync(string url, string accessToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using (var response = await Http.SendAsync(request).ConfigureAwait(false))
                {
                    var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                        throw new HttpRequestException($"Power BI API returned {(int)response.StatusCode} ({response.ReasonPhrase}).");
                    return body;
                }
            }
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
