using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using TabularEditor.TOMWrapper;
using TabularEditor.UIServices;

namespace TabularEditor.UI.VersionControl
{
    internal sealed class VersionHistoryStore
    {
        public const int DefaultMaxEntries = 100;

        private readonly string rootDirectory;

        public VersionHistoryStore(string rootDirectory = null)
        {
            this.rootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TabularEditor", "VersionHistory")
                : rootDirectory;
        }

        public static string ComputeModelKey(TabularModelHandler handler, LocalInstance localInstance, string currentFilePath)
        {
            if (handler == null) return null;
            return ComputeModelKey(
                handler.IsConnected,
                handler.Database?.Server?.Name ?? handler.ConnectionInfo,
                handler.Database?.ID,
                handler.Database?.Name,
                localInstance,
                currentFilePath);
        }

        internal static string ComputeModelKey(
            bool isConnected,
            string serverName,
            string databaseId,
            string databaseName,
            LocalInstance localInstance,
            string currentFilePath)
        {
            // Power BI Desktop instances use ephemeral ports and session database GUIDs across restarts;
            // key stably by PBIX name instead of localhost:<port>|<guid>, ONLY when actually connected.
            if (isConnected && localInstance != null && localInstance.Type == LocalInstanceType.PowerBI && !string.IsNullOrWhiteSpace(localInstance.Name))
                return "pbi-desktop:" + localInstance.Name.Trim().ToLowerInvariant();

            if (isConnected)
            {
                var server = (serverName ?? string.Empty).Trim().ToLowerInvariant();
                var db = (!string.IsNullOrWhiteSpace(databaseId) ? databaseId : databaseName ?? string.Empty).Trim().ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(server) || !string.IsNullOrWhiteSpace(db))
                    return $"db:{server}|{db}";
            }

            if (!string.IsNullOrWhiteSpace(currentFilePath))
            {
                try
                {
                    return "file:" + Path.GetFullPath(currentFilePath).Trim().ToLowerInvariant();
                }
                catch
                {
                    return "file:" + currentFilePath.Trim().ToLowerInvariant();
                }
            }

            // Unsaved new model (File > New) has no stable key until first Save As.
            return null;
        }

        public static string HashModelKey(string modelKey)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(modelKey ?? string.Empty));
                var sb = new StringBuilder(16);
                for (var i = 0; i < 8; i++)
                    sb.Append(bytes[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public string GetFilePath(string modelKey)
        {
            if (string.IsNullOrWhiteSpace(modelKey)) return null;
            return Path.Combine(rootDirectory, HashModelKey(modelKey) + ".json");
        }

        public ModelHistoryFile Load(string modelKey)
        {
            var path = GetFilePath(modelKey);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return new ModelHistoryFile { ModelKey = modelKey };

            return WithCrossProcessLock(modelKey, () => LoadUnsafe(path, modelKey));
        }

        public ModelHistoryFile Append(string modelKey, string modelName, VersionEntry entry, int maxEntries = DefaultMaxEntries)
        {
            if (string.IsNullOrWhiteSpace(modelKey) || entry == null)
                return new ModelHistoryFile { ModelKey = modelKey, ModelName = modelName };

            return WithCrossProcessLock(modelKey, () =>
            {
                Directory.CreateDirectory(rootDirectory);
                var path = GetFilePath(modelKey);
                var file = LoadUnsafe(path, modelKey);
                file.SchemaVersion = 1;
                file.ModelKey = modelKey;
                if (!string.IsNullOrWhiteSpace(modelName))
                    file.ModelName = modelName;

                if (file.Entries == null)
                    file.Entries = new List<VersionEntry>();

                // Merge by Id so two Tabular Editor instances never overwrite each other's saves.
                if (!file.Entries.Any(e => string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase)))
                    file.Entries.Add(entry);

                file.Entries.Sort((a, b) => b.TimestampUtc.CompareTo(a.TimestampUtc));
                if (maxEntries > 0 && file.Entries.Count > maxEntries)
                    file.Entries = file.Entries.Take(maxEntries).ToList();

                WriteAtomicUnsafe(path, file);
                return file;
            });
        }

        public void Clear(string modelKey)
        {
            var path = GetFilePath(modelKey);
            if (string.IsNullOrWhiteSpace(path)) return;

            WithCrossProcessLock(modelKey, () =>
            {
                if (File.Exists(path))
                    File.Delete(path);
                return true;
            });
        }

        private static ModelHistoryFile LoadUnsafe(string path, string modelKey)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return new ModelHistoryFile { ModelKey = modelKey };

            var json = File.ReadAllText(path, Encoding.UTF8);
            var parsed = JsonConvert.DeserializeObject<ModelHistoryFile>(json) ?? new ModelHistoryFile();
            if (parsed.Entries == null) parsed.Entries = new List<VersionEntry>();
            parsed.Entries.Sort((a, b) => b.TimestampUtc.CompareTo(a.TimestampUtc));
            return parsed;
        }

        private static void WriteAtomicUnsafe(string path, ModelHistoryFile file)
        {
            var uniqueTemp = $"{path}.{Guid.NewGuid():N}.tmp";
            var json = JsonConvert.SerializeObject(file, Formatting.Indented);
            try
            {
                File.WriteAllText(uniqueTemp, json, Encoding.UTF8);
                if (File.Exists(path))
                {
                    File.Replace(uniqueTemp, path, null);
                }
                else
                {
                    File.Move(uniqueTemp, path);
                }
            }
            finally
            {
                try { if (File.Exists(uniqueTemp)) File.Delete(uniqueTemp); } catch { }
            }
        }

        private static T WithCrossProcessLock<T>(string modelKey, Func<T> action)
        {
            var mutexName = @"Local\TabularEditor_VH_" + HashModelKey(modelKey);
            using (var mutex = new Mutex(false, mutexName))
            {
                var acquired = false;
                try
                {
                    try
                    {
                        acquired = mutex.WaitOne(TimeSpan.FromSeconds(5));
                    }
                    catch (AbandonedMutexException)
                    {
                        acquired = true;
                    }
                    return action();
                }
                finally
                {
                    if (acquired)
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                }
            }
        }
    }

    internal sealed class VersionHistoryService
    {
        private readonly VersionHistoryStore store;
        private readonly Func<bool> isEnabledProvider;
        private readonly Action<bool> setEnabledCallback;
        private ModelSnapshot baseline;
        private TabularModelHandler lastHandler;
        private LocalInstance lastLocalInstance;
        private string lastFilePath;

        public bool IsEnabled => isEnabledProvider == null || isEnabledProvider();
        public string CurrentModelKey { get; private set; }
        public string CurrentModelName { get; private set; }
        public bool HasModel { get; private set; }
        public List<VersionEntry> Entries { get; private set; } = new List<VersionEntry>();
        public string LastWarning { get; private set; }

        public event EventHandler HistoryChanged;

        public VersionHistoryService(
            VersionHistoryStore store = null,
            Func<bool> isEnabledProvider = null,
            Action<bool> setEnabledCallback = null)
        {
            this.store = store ?? new VersionHistoryStore();
            this.isEnabledProvider = isEnabledProvider;
            this.setEnabledCallback = setEnabledCallback;
        }

        public void SetEnabled(bool enabled)
        {
            setEnabledCallback?.Invoke(enabled);
            LastWarning = null;
            if (enabled)
            {
                if (lastHandler?.Model != null)
                {
                    OnModelLoaded(lastHandler, lastLocalInstance, lastFilePath);
                    return;
                }
            }
            else
            {
                baseline = null;
                Entries = new List<VersionEntry>();
            }
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }

        public void OnModelLoaded(TabularModelHandler handler, LocalInstance localInstance, string currentFilePath)
        {
            LastWarning = null;
            if (handler?.Model == null)
            {
                OnModelClosed();
                return;
            }

            lastHandler = handler;
            lastLocalInstance = localInstance;
            lastFilePath = currentFilePath;
            HasModel = true;
            CurrentModelKey = VersionHistoryStore.ComputeModelKey(handler, localInstance, currentFilePath);
            CurrentModelName = ResolveModelDisplayName(handler, localInstance, currentFilePath);

            if (!IsEnabled)
            {
                baseline = null;
                Entries = new List<VersionEntry>();
                HistoryChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            baseline = ModelSnapshot.Capture(handler.Model);
            LoadEntriesSafe();
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }

        public void OnExternalRefresh(TabularModelHandler handler)
        {
            if (handler?.Model == null) return;
            lastHandler = handler;
            if (!IsEnabled) return;
            // Refresh baseline so external edits (Power BI Desktop / teammate) are never attributed to Tabular Editor saves.
            baseline = ModelSnapshot.Capture(handler.Model);
        }

        public VersionEntry RecordSave(
            TabularModelHandler handler,
            LocalInstance localInstance,
            string currentFilePath,
            string saveTarget,
            int maxEntries = VersionHistoryStore.DefaultMaxEntries)
        {
            LastWarning = null;
            if (handler?.Model == null) return null;

            lastHandler = handler;
            lastLocalInstance = localInstance;
            lastFilePath = currentFilePath;
            HasModel = true;

            if (!IsEnabled)
            {
                CurrentModelKey = VersionHistoryStore.ComputeModelKey(handler, localInstance, currentFilePath);
                CurrentModelName = ResolveModelDisplayName(handler, localInstance, currentFilePath);
                return null;
            }

            var newKey = VersionHistoryStore.ComputeModelKey(handler, localInstance, currentFilePath);
            var newName = ResolveModelDisplayName(handler, localInstance, currentFilePath);
            var currentSnapshot = ModelSnapshot.Capture(handler.Model);

            // Transitioning from unsaved File > New or Save As to a new model key:
            var keyChanged = !string.Equals(CurrentModelKey, newKey, StringComparison.OrdinalIgnoreCase);
            var previousBaseline = baseline;
            CurrentModelKey = newKey;
            CurrentModelName = newName;
            HasModel = true;
            baseline = currentSnapshot;

            if (string.IsNullOrWhiteSpace(CurrentModelKey))
            {
                HistoryChanged?.Invoke(this, EventArgs.Empty);
                return null;
            }

            if (previousBaseline == null)
            {
                LoadEntriesSafe();
                HistoryChanged?.Invoke(this, EventArgs.Empty);
                return null;
            }

            var changes = ModelSnapshotDiffer.Diff(previousBaseline, currentSnapshot);
            if (changes.Count == 0)
            {
                if (keyChanged) LoadEntriesSafe();
                HistoryChanged?.Invoke(this, EventArgs.Empty);
                return null;
            }

            var entry = new VersionEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                TimestampUtc = DateTime.UtcNow,
                SaveTarget = string.IsNullOrWhiteSpace(saveTarget) ? "Save" : saveTarget,
                Summary = ModelSnapshotDiffer.BuildVersionSummary(changes),
                Changes = changes
            };

            try
            {
                var updated = store.Append(CurrentModelKey, CurrentModelName, entry, maxEntries);
                Entries = updated.Entries ?? new List<VersionEntry>();
            }
            catch (Exception ex)
            {
                // Must never fail or block the model Save if local history persistence fails.
                LastWarning = "Model saved, but local version history could not be written: " + ex.Message;
            }

            HistoryChanged?.Invoke(this, EventArgs.Empty);
            return entry;
        }

        public void ClearCurrentModelHistory()
        {
            if (string.IsNullOrWhiteSpace(CurrentModelKey)) return;
            try
            {
                store.Clear(CurrentModelKey);
                Entries = new List<VersionEntry>();
                LastWarning = null;
            }
            catch (Exception ex)
            {
                LastWarning = "Could not clear local version history: " + ex.Message;
            }
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }

        public void OnModelClosed()
        {
            lastHandler = null;
            lastLocalInstance = null;
            lastFilePath = null;
            HasModel = false;
            CurrentModelKey = null;
            CurrentModelName = null;
            baseline = null;
            Entries = new List<VersionEntry>();
            LastWarning = null;
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }

        private void LoadEntriesSafe()
        {
            if (string.IsNullOrWhiteSpace(CurrentModelKey))
            {
                Entries = new List<VersionEntry>();
                return;
            }
            try
            {
                var file = store.Load(CurrentModelKey);
                Entries = file.Entries ?? new List<VersionEntry>();
            }
            catch (Exception ex)
            {
                Entries = new List<VersionEntry>();
                LastWarning = "Could not read local version history: " + ex.Message;
            }
        }

        private static string ResolveModelDisplayName(TabularModelHandler handler, LocalInstance localInstance, string currentFilePath)
        {
            if (localInstance != null && localInstance.Type == LocalInstanceType.PowerBI && !string.IsNullOrWhiteSpace(localInstance.Name))
                return localInstance.Name;
            if (handler?.IsConnected == true && !string.IsNullOrWhiteSpace(handler.Database?.Name))
                return handler.Database.Name;
            if (!string.IsNullOrWhiteSpace(currentFilePath))
                return Path.GetFileName(currentFilePath);
            return handler?.Model?.Name ?? "Semantic Model";
        }
    }
}
