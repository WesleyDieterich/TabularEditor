using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using TabularEditor.UI;

namespace TabularEditor.UIServices
{
    public sealed class ReleaseUpdateInfo
    {
        public string TagName { get; set; }
        public string VersionLabel { get; set; }
        public string HtmlUrl { get; set; }
        public string ReleaseNotes { get; set; }
        public string MsiDownloadUrl { get; set; }
        public string MsiFileName { get; set; }
        public string MsiExpectedSha256 { get; set; }
        public string ZipDownloadUrl { get; set; }
        public string ZipFileName { get; set; }
        public string ZipExpectedSha256 { get; set; }

        public bool HasDownloadablePackage =>
            !string.IsNullOrEmpty(MsiDownloadUrl) || !string.IsNullOrEmpty(ZipDownloadUrl);
    }

    public static class UpdateService
    {
        public const string VERSION_MANIFEST_URL = "https://raw.githubusercontent.com/WesleyDieterich/TabularEditorNext/master/TabularEditor/version.txt";
        public const string DOWNLOAD_UPDATE_URL = "https://github.com/WesleyDieterich/TabularEditorNext/releases/latest";
        public const string LATEST_RELEASE_API_URL = "https://api.github.com/repos/WesleyDieterich/TabularEditorNext/releases/latest";

        public static Version CurrentBuild { get; } = typeof(UpdateService).Assembly.GetName().Version;
        public static string CurrentVersion { get; } = typeof(UpdateService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? CurrentBuild.ToString();
        public static Version AvailableBuild { get; private set; } = null;
        public static VersionCheckResult AvailableVersion { get; private set; } = VersionCheckResult.NoNewVersion;

        private static readonly HttpClient UpdateHttp = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
            var ver = string.IsNullOrWhiteSpace(CurrentVersion) ? "1.0" : CurrentVersion.Trim();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TabularEditorNext/" + ver);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        /// <summary>
        /// Checks online to see if an updated version is available.
        /// </summary>
        /// <param name="displayErrors">Set to true to display an error message in case the update check fails</param>
        /// <returns>True if a newer version of Tabular Editor is available, false otherwise</returns>
        public static VersionCheckResult Check(bool displayErrors = false)
        {
            using (new Hourglass())
            {
                AvailableVersion = InternalCheck(displayErrors);
            }
            return AvailableVersion;
        }

        public static Task<VersionCheckResult> CheckAsync()
        {
            return Task.Run(() =>
            {
                var result = InternalCheck(displayErrors: false);
                AvailableVersion = result;
                return result;
            });
        }

        private static VersionCheckResult InternalCheck(bool displayErrors)
        {
            try
            {
                var url = VERSION_MANIFEST_URL + "?q=" + Guid.NewGuid().ToString();
                var wr = WebRequest.CreateHttp(url);
                wr.Proxy = ProxyCache.GetProxy(url);
                wr.Timeout = 5000;

                using (var response = wr.GetResponse())
                {
                    using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    {
                        var availableBuildString = reader.ReadToEnd().Trim();
                        AvailableBuild = Version.Parse(availableBuildString);

                        return CurrentBuild.DetermineUpdate(AvailableBuild);
                    }
                }
            }
            catch (Exception ex)
            {
                if (displayErrors) AppMessageBox.Show(ex.Message, "Unable to check for updated versions", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return VersionCheckResult.Unknown;
            }
        }

        public static async Task<ReleaseUpdateInfo> FetchLatestReleaseAsync(CancellationToken ct = default)
        {
            using (var resp = await UpdateHttp.GetAsync(LATEST_RELEASE_API_URL, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                return ParseReleaseJson(json);
            }
        }

        internal static ReleaseUpdateInfo ParseReleaseJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var obj = JObject.Parse(json);
            var tag = obj["tag_name"]?.Value<string>() ?? string.Empty;
            var body = obj["body"]?.Value<string>() ?? string.Empty;
            var htmlUrl = obj["html_url"]?.Value<string>() ?? DOWNLOAD_UPDATE_URL;

            var info = new ReleaseUpdateInfo
            {
                TagName = tag,
                VersionLabel = tag.TrimStart('v', 'V'),
                HtmlUrl = htmlUrl,
                ReleaseNotes = body
            };

            var assets = obj["assets"] as JArray;
            if (assets != null)
            {
                foreach (var asset in assets.OfType<JObject>())
                {
                    var name = asset["name"]?.Value<string>() ?? string.Empty;
                    var url = asset["browser_download_url"]?.Value<string>() ?? string.Empty;
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url)) continue;

                    if (name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(info.MsiDownloadUrl) || name.IndexOf("Installer", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            info.MsiFileName = name;
                            info.MsiDownloadUrl = url;
                            info.MsiExpectedSha256 = ExtractSha256ForAsset(body, name);
                        }
                    }
                    else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(info.ZipDownloadUrl) || name.IndexOf("Portable", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            info.ZipFileName = name;
                            info.ZipDownloadUrl = url;
                            info.ZipExpectedSha256 = ExtractSha256ForAsset(body, name);
                        }
                    }
                }
            }

            return info;
        }

        private static string ExtractSha256ForAsset(string releaseBody, string fileName)
        {
            if (string.IsNullOrWhiteSpace(releaseBody) || string.IsNullOrWhiteSpace(fileName))
                return null;

            var idx = releaseBody.IndexOf(fileName, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;

            var window = releaseBody.Substring(idx, Math.Min(releaseBody.Length - idx, 320));
            var match = Regex.Match(window, @"SHA-?256\s*:\s*`?([0-9A-Fa-f]{64})`?", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
        }

        public static bool IsMsiInstallation()
        {
            try
            {
                var currentDir = NormalizePath(AppDomain.CurrentDomain.BaseDirectory);
                var isStandardInstallDir = IsUnderStandardInstallRoot(currentDir);

                foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
                {
                    foreach (var subPath in new[]
                    {
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                    })
                    {
                        using (var key = root.OpenSubKey(subPath))
                        {
                            if (key == null) continue;
                            foreach (var name in key.GetSubKeyNames())
                            {
                                using (var appKey = key.OpenSubKey(name))
                                {
                                    if (appKey == null) continue;
                                    var displayName = appKey.GetValue("DisplayName") as string;
                                    if (!string.Equals(displayName, AppPaths.AppDisplayName, StringComparison.OrdinalIgnoreCase))
                                        continue;
                                    var uninstall = appKey.GetValue("UninstallString") as string ?? string.Empty;
                                    if (uninstall.IndexOf("MsiExec", StringComparison.OrdinalIgnoreCase) < 0)
                                        continue;

                                    var installLoc = NormalizePath(appKey.GetValue("InstallLocation") as string);
                                    if (!string.IsNullOrEmpty(installLoc))
                                    {
                                        if (string.Equals(installLoc, currentDir, StringComparison.OrdinalIgnoreCase))
                                            return true;
                                    }
                                    else if (isStandardInstallDir)
                                    {
                                        return true;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        internal static bool IsUnderStandardInstallRoot(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            var normalized = NormalizePath(dir) + Path.DirectorySeparatorChar;
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
            };

            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                var normRoot = NormalizePath(root) + Path.DirectorySeparatorChar;
                if (normalized.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try
            {
                return Path.GetFullPath(path).TrimEnd('\\', '/');
            }
            catch
            {
                return path.Trim().TrimEnd('\\', '/');
            }
        }

        public static async Task<(string PackagePath, bool IsMsi)> DownloadUpdateAsync(
            ReleaseUpdateInfo release,
            IProgress<int> progress = null,
            CancellationToken ct = default)
        {
            if (release == null || !release.HasDownloadablePackage)
                throw new InvalidOperationException("No downloadable update package was found in the latest release.");

            var preferMsi = IsMsiInstallation();
            var useMsi = (preferMsi && !string.IsNullOrEmpty(release.MsiDownloadUrl))
                || string.IsNullOrEmpty(release.ZipDownloadUrl);

            var downloadUrl = useMsi ? release.MsiDownloadUrl : release.ZipDownloadUrl;
            var fileName = useMsi ? release.MsiFileName : release.ZipFileName;
            var expectedHash = useMsi ? release.MsiExpectedSha256 : release.ZipExpectedSha256;

            var updateDir = Path.Combine(Path.GetTempPath(), "TabularEditorNextUpdate");
            Directory.CreateDirectory(updateDir);
            var targetPath = Path.Combine(updateDir, fileName);
            var tempPath = targetPath + ".download";

            try
            {
                using (var resp = await UpdateHttp.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    var totalBytes = resp.Content.Headers.ContentLength ?? -1L;

                    using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                    {
                        var buffer = new byte[81920];
                        long totalRead = 0;
                        int lastPct = -1;
                        int read;
                        while ((read = await src.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            await dst.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                            totalRead += read;
                            if (totalBytes > 0)
                            {
                                var pct = (int)Math.Min(100, (totalRead * 100L) / totalBytes);
                                if (pct != lastPct)
                                {
                                    lastPct = pct;
                                    progress?.Report(pct);
                                }
                            }
                        }
                    }
                }

                if (!string.IsNullOrEmpty(expectedHash))
                {
                    var actualHash = ComputeSha256(tempPath);
                    if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Downloaded update failed SHA-256 integrity verification.");
                }

                if (File.Exists(targetPath)) File.Delete(targetPath);
                File.Move(tempPath, targetPath);
                progress?.Report(100);
                return (targetPath, useMsi);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(filePath))
            {
                var hash = sha.ComputeHash(stream);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

        private static bool CanWriteToDirectory(string dir)
        {
            try
            {
                var probe = Path.Combine(dir, ".te-write-test-" + Guid.NewGuid().ToString("N"));
                using (File.Create(probe)) { }
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void LaunchSilentUpdater(string packagePath, bool isMsi)
        {
            if (string.IsNullOrEmpty(packagePath) || !File.Exists(packagePath))
                throw new FileNotFoundException("Update package not found.", packagePath);

            var pid = Process.GetCurrentProcess().Id;
            var exePath = Application.ExecutablePath;
            var appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            var updateDir = Path.GetDirectoryName(packagePath);
            var scriptPath = Path.Combine(updateDir, "apply-update.ps1");
            var logPath = Path.Combine(updateDir, "install.log");
            var needsElevation = !CanWriteToDirectory(appDir);

            var escPkg = packagePath.Replace("'", "''");
            var escExe = exePath.Replace("'", "''");
            var escDir = appDir.Replace("'", "''");
            var escScript = scriptPath.Replace("'", "''");
            var escLog = logPath.Replace("'", "''");

            string script;
            if (isMsi)
            {
                var uiFlag = needsElevation ? "/qb-!" : "/qn";
                var defaultAllUsersArg = needsElevation ? " ALLUSERS=1" : "";
                var verbPart = needsElevation ? " -Verb RunAs" : "";

                script = $@"$ErrorActionPreference = 'SilentlyContinue'
for ($i = 0; $i -lt 60; $i++) {{
    if (-not (Get-Process -Id {pid} -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 500
}}
Start-Sleep -Milliseconds 400
$allUsersArg = '{defaultAllUsersArg}'
try {{
    $wi = New-Object -ComObject WindowsInstaller.Installer
    $related = $wi.GetType().InvokeMember('RelatedProducts', 'GetProperty', $null, $wi, @('{{7B4E9C21-3A6F-4D82-9E15-8C0B2D7A4F91}}'))
    $hasPerMachine = $false
    $hasPerUser = $false
    foreach ($code in $related) {{
        $assign = $wi.GetType().InvokeMember('ProductInfo', 'GetProperty', $null, $wi, @($code, 'AssignmentType'))
        if ($assign -eq '1') {{ $hasPerMachine = $true }}
        elseif ($assign -eq '0') {{ $hasPerUser = $true }}
    }}
    if ($hasPerMachine) {{ $allUsersArg = ' ALLUSERS=1' }}
    elseif ($hasPerUser) {{ $allUsersArg = ' ALLUSERS=""""' }}
}} catch {{ }}
$beforeHash = if (Test-Path '{escExe}') {{ (Get-FileHash -LiteralPath '{escExe}' -Algorithm SHA256).Hash }} else {{ '' }}
$msiArgs = '/i ""{escPkg}"" TARGETDIR=""{escDir}\""' + $allUsersArg + ' {uiFlag} /norestart /l*v ""{escLog}""'
try {{
    $p = Start-Process -FilePath 'msiexec.exe' -ArgumentList $msiArgs{verbPart} -Wait -PassThru
    $code = if ($p) {{ $p.ExitCode }} else {{ -1 }}
}} catch {{
    $code = -1
}}
$afterHash = if (Test-Path '{escExe}') {{ (Get-FileHash -LiteralPath '{escExe}' -Algorithm SHA256).Hash }} else {{ '' }}
if ($code -ne 0 -and $code -ne 3010) {{
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show(
        ""Automatic update failed (msiexec exit code $code).`n`nLog: {escLog}"",
        ""Tabular Editor Next Update"",
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Warning
    ) | Out-Null
}} elseif ($beforeHash -and $afterHash -and ($beforeHash -eq $afterHash)) {{
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show(
        ""The installer completed (exit code $code), but the application binary was not replaced. You may need to run the installer manually.`n`nLog: {escLog}"",
        ""Tabular Editor Next Update"",
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Warning
    ) | Out-Null
}} else {{
    Remove-Item -LiteralPath '{escLog}' -Force -ErrorAction SilentlyContinue
}}
if (Test-Path '{escExe}') {{
    Start-Process -FilePath '{escExe}'
}}
Remove-Item -LiteralPath '{escPkg}' -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath '{escScript}' -Force -ErrorAction SilentlyContinue
";
            }
            else
            {
                script = $@"$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
for ($i = 0; $i -lt 60; $i++) {{
    if (-not (Get-Process -Id {pid} -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 500
}}
Start-Sleep -Milliseconds 400
try {{
    $zip = [System.IO.Compression.ZipFile]::OpenRead('{escPkg}')
    try {{
        foreach ($entry in $zip.Entries) {{
            if ([string]::IsNullOrEmpty($entry.Name)) {{ continue }}
            $dest = Join-Path '{escDir}' $entry.FullName
            $destDir = Split-Path -Parent $dest
            if (-not (Test-Path $destDir)) {{ New-Item -ItemType Directory -Path $destDir -Force | Out-Null }}
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dest, $true)
        }}
    }} finally {{
        $zip.Dispose()
    }}
}} catch {{
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show(
        ""Automatic update failed while extracting files:`n`n$($_.Exception.Message)"",
        ""Tabular Editor Next Update"",
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Warning
    ) | Out-Null
}}
if (Test-Path '{escExe}') {{
    Start-Process -FilePath '{escExe}'
}}
Remove-Item -LiteralPath '{escPkg}' -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath '{escScript}' -Force -ErrorAction SilentlyContinue
";
            }

            File.WriteAllText(scriptPath, script, Encoding.UTF8);

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }

        public static void OpenDownloadPage()
        {
            Process.Start(DOWNLOAD_UPDATE_URL);
        }
    }

    public enum VersionCheckResult
    {
        NoNewVersion,
        PatchAvailable,
        MinorAvailable,
        MajorAvailable,
        Unknown
    }

    public static class VersionCheckResultExtension
    {
        public static bool UpdateAvailable(this VersionCheckResult result, bool skipPatchUpdates = false)
        {
            switch (result)
            {
                case VersionCheckResult.PatchAvailable:
                    return !skipPatchUpdates;
                case VersionCheckResult.MinorAvailable:
                case VersionCheckResult.MajorAvailable:
                    return true;
                default:
                    return false;
            }
        }

        internal static VersionCheckResult DetermineUpdate(this Version current, Version available)
        {
            if (available.Major > current.Major)
            {
                return VersionCheckResult.MajorAvailable;
            }
            else if (available.Major == current.Major && available.Minor > current.Minor)
            {
                return VersionCheckResult.MinorAvailable;
            }
            else if (available > current)
            {
                return VersionCheckResult.PatchAvailable;
            }
            else
            {
                return VersionCheckResult.NoNewVersion;
            }
        }
    }
}
