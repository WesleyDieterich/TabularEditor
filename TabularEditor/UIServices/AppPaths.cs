using System;
using System.IO;

namespace TabularEditor.UIServices
{
    public static class AppPaths
    {
        public const string AppDisplayName = "Tabular Editor Next";
        public const string DataFolderName = "TabularEditorNext";
        public const string LegacyDataFolderName = "TabularEditor";

        private static readonly object MigrationLock = new object();
        private static bool _migrationChecked;

        public static string LocalAppDataDir
        {
            get
            {
                EnsureMigrated();
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    DataFolderName);
            }
        }

        public static string CombineLocal(params string[] subPaths)
        {
            var path = LocalAppDataDir;
            if (subPaths != null)
            {
                foreach (var part in subPaths)
                {
                    if (!string.IsNullOrEmpty(part))
                        path = Path.Combine(path, part);
                }
            }
            return path;
        }

        public static void EnsureMigrated()
        {
            if (_migrationChecked) return;
            lock (MigrationLock)
            {
                if (_migrationChecked) return;
                _migrationChecked = true;

                try
                {
                    var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (string.IsNullOrWhiteSpace(localAppData)) return;

                    var targetDir = Path.Combine(localAppData, DataFolderName);
                    var legacyDir = Path.Combine(localAppData, LegacyDataFolderName);

                    if (!Directory.Exists(targetDir) && Directory.Exists(legacyDir))
                    {
                        CopyDirectoryBestEffort(legacyDir, targetDir);
                    }
                }
                catch
                {
                }
            }
        }

        private static void CopyDirectoryBestEffort(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);

            foreach (var file in Directory.GetFiles(sourceDir))
            {
                try
                {
                    var destFile = Path.Combine(targetDir, Path.GetFileName(file));
                    if (!File.Exists(destFile))
                        File.Copy(file, destFile, overwrite: false);
                }
                catch
                {
                }
            }

            foreach (var subDir in Directory.GetDirectories(sourceDir))
            {
                try
                {
                    var destSubDir = Path.Combine(targetDir, Path.GetFileName(subDir));
                    CopyDirectoryBestEffort(subDir, destSubDir);
                }
                catch
                {
                }
            }
        }
    }
}
