using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Serialization;
using TabularEditor.TOMWrapper.Utils;
using TabularEditor.UI.Dialogs;
using TabularEditor.UIServices;

namespace TabularEditor.UI
{
    public partial class UIController
    {
        public void File_Open(string fileName)
        {
            _ = File_OpenAsync(fileName);
        }

        public async Task File_OpenAsync(string fileName)
        {
            if (isOpeningModel || isSavingModel) return;
            isOpeningModel = true;
            KeepAliveTimer.Enabled = false;

            var oldHandler = Handler;
            var cts = new System.Threading.CancellationTokenSource();
            var displayName = Path.GetFileName(fileName);

            UI.FormMain.BeginModelLoading($"Opening \"{displayName}\"… 25%", () => cts.Cancel());
            try
            {
                TabularModelHandler newHandler;
                try
                {
                    var settings = Preferences.Current.GetSettings();
                    newHandler = await Task.Run(() =>
                    {
                        cts.Token.ThrowIfCancellationRequested();
                        return new TabularModelHandler(fileName, settings);
                    }, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    UI.StatusLabel.Text = oldHandler != null ? "Open cancelled." : "(No model loaded)";
                    if (oldHandler != null && oldHandler.SourceType == ModelSourceType.Database)
                        KeepAliveTimer.Enabled = true;
                    return;
                }
                catch (Exception ex)
                {
                    UI.StatusLabel.Text = oldHandler != null ? "Open failed (previous model kept open)." : "(No model loaded)";
                    AppMessageBox.Show(UI.FormMain, ex.Message, "Error loading Model from disk", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    if (oldHandler != null && oldHandler.SourceType == ModelSourceType.Database)
                        KeepAliveTimer.Enabled = true;
                    return;
                }

                if (cts.IsCancellationRequested || UI.FormMain.IsDisposed)
                {
                    newHandler.DisconnectSafely();
                    return;
                }

                var cancel = false;
                if (newHandler.SourceType == ModelSourceType.Pbit)
                {
                    switch (newHandler.PowerBIGovernance.GovernanceMode)
                    {
                        case TOMWrapper.PowerBI.PowerBIGovernanceMode.ReadOnly:
                            AppMessageBox.Show(UI.FormMain, "Editing a Power BI Template (.pbit) file that does not use the Enhanced Model Metadata (V3) format is not allowed, unless you enable Experimental Power BI Features under File > Preferences.\n\nTabular Editor will still load the file in read-only mode.", "Power BI Template Read-only", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            break;
                        case TOMWrapper.PowerBI.PowerBIGovernanceMode.V3Restricted:
                            break;
                        case TOMWrapper.PowerBI.PowerBIGovernanceMode.Unrestricted:
                            if (AppMessageBox.Show(UI.FormMain, "Experimental Power BI features is enabled. You can edit any object and property of this Power BI Template file but be aware that many types of changes ARE NOT CURRENTLY SUPPORTED by Microsoft.\n\nKeep a backup of your .pbit file and proceed at your own risk.", "Power BI Template Warning", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.Cancel)
                                cancel = true;
                            break;
                    }
                }

                if (cancel)
                {
                    newHandler.DisconnectSafely();
                    if (oldHandler != null && oldHandler.SourceType == ModelSourceType.Database)
                        KeepAliveTimer.Enabled = true;
                    UpdateUIText();
                    return;
                }

                UI.FormMain.UpdateModelLoadingStatus("Loading UI… 90%");
                if (oldHandler != null)
                    DetachHandlerEvents(oldHandler);

                TabularModelHandler.Cleanup();
                Handler = newHandler;
                File_Current = Handler.Source;
                File_Directory = FileSystemHelper.DirectoryFromPath(Handler.Source);
                File_SaveMode = Handler.SourceType;
                LocalInstance = null;
                File_LastWrite = File_SaveMode == ModelSourceType.Folder || File_SaveMode == ModelSourceType.TMDL
                    ? GetLastDirChange(File_Current)
                    : File.GetLastWriteTime(File_Current);

                LoadTabularModelToUI();
                RecentFiles.Add(fileName);
                RecentFiles.Save();
                UI.FormMain.PopulateRecentFilesList();

                CL1571NoPrompt = false;
                CL1571TranslationsCheck();

                if (oldHandler != null && !ReferenceEquals(oldHandler, Handler))
                {
                    var toDispose = oldHandler;
                    _ = Task.Run(() => toDispose.DisconnectSafely());
                }
            }
            finally
            {
                cts.Dispose();
                isOpeningModel = false;
                UI.FormMain.EndModelLoading();
                FormMain.Singleton?.UpdateSaveActionVisual(force: true);
            }
        }

        public void File_New()
        {
            var newModelDialog = new NewModelDialog();
            if (newModelDialog.ShowDialog() == DialogResult.Cancel) return;
            if (CancelDiscardingExpressionDrafts()) return;

            TabularModelHandler.Cleanup();
            if (Handler != null && File_SaveMode == ModelSourceType.Database) Handler.OnExternalChange -= Handler_OnExternalChange;
            Handler = new TabularModelHandler(newModelDialog.CompatibilityLevel, Preferences.Current.GetSettings(), newModelDialog.PbiDatasetModel);
            File_Current = null;
            File_Directory = null;
            File_SaveMode = Handler.SourceType;
            LocalInstance = null;

            LoadTabularModelToUI();
        }

        private void FileNewCompatibilityLevel_Click(object sender, EventArgs e)
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Call this method before calling File_Open() or Database_Connect() to check whether the
        /// currently loaded model has unsaved changes.
        /// </summary>
        /// <returns>True if the currently loaded model has unsaved changed.</returns>
        public bool DiscardChangesCheck()
        {
            if (CancelDiscardingExpressionDrafts()) return true;
            if (Handler != null && Handler.HasUnsavedChanges)
            {
                if (AppMessageBox.Show(UI.FormMain, "You have made changes to the model which have not yet been saved. Continue without saving changes?", "Unsaved changes", MessageBoxButtons.OKCancel, MessageBoxIcon.Question)
                    == DialogResult.Cancel) return true;
            }
            return false;
        }

        private void UndoManager_UndoActionAdded(object sender, EventArgs e)
        {
            UpdateUIText();
        }

        public string File_Current { get; private set; }
        public string File_Directory { get; private set; } = null;

        public void File_Open(bool fromFolder = false)
        {
            if (DiscardChangesCheck()) return;

            string fileName;
            if(fromFolder)
            {
                using (var dlg = new NativeFileDialog { IsFolderPicker = true })
                {
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    fileName = dlg.FileName;
                }
            } else
            {
                if (UI.OpenBimDialog.ShowDialog() == DialogResult.Cancel) return;
                fileName = UI.OpenBimDialog.FileName;
            }

            File_Open(fileName);
        }

        private ModelSourceType _file_SaveMode;
        public ModelSourceType File_SaveMode
        {
            get { return _file_SaveMode; }
            private set
            {
                _file_SaveMode = value;

                var actSave = UI.FormMain.actSave;
                switch (_file_SaveMode)
                {
                    case TOMWrapper.ModelSourceType.Database:
                        actSave.Text = "&Save";
                        break;
                    case TOMWrapper.ModelSourceType.File:
                    case TOMWrapper.ModelSourceType.Folder:
                    case TOMWrapper.ModelSourceType.TMDL:
                    case TOMWrapper.ModelSourceType.Pbit:
                        actSave.Text = "&Save";
                        break;
                }
                UI.FormMain.UpdateSaveActionVisual(force: true);
            }
        }
        public DateTime File_LastWrite { get; private set; }

        public void File_SaveAs()
        {
            if (!ConfirmModelSave()) return;

            // Only show the "Use serialize options from annotations" checkbox when the current model has these annotations,
            // and not when switching between file/folder:
            var showSfa = Handler.HasSerializeOptions;

            // If the model is currently loaded from a database or a folder structure, use the default "Model.bim" as a file
            // name. Otherwise, use the name of the current file:
            var defaultFileName = (Handler.SourceType == ModelSourceType.Database || Handler.SourceType == ModelSourceType.Folder) ? "Model.bim" : File_Current;

            // We only allow saving as a Power BI Template, if the current model was loaded from a template:
            var allowPbit = Handler.SourceType == ModelSourceType.Pbit;

            // This flag indicates whether we're currently connected to a database:
            var connectedToDatabase = Handler.SourceType == ModelSourceType.Database;

            // This flag indicates whether the "Current File" pointer should be set to the new file location, which
            // is the typical behaviour of Windows applications when choosing "Save As...". However, when connected
            // to a database, we do not want to do this, as users will probably want to keep working on the existing
            // connection.
            var changeFilePointer = !connectedToDatabase;

            // This flag indicates whether we should reset the undo-checkpoint after saving the model.
            // The purpose of resetting the checkpoint is to visually indicate to the user, that no
            // changes have been made to the model since the last save. We do this, only when changing
            // the "Current File" pointer:
            var resetCheckPoint = changeFilePointer;

            // This flag indicates whether the SerializationOptions annotations on the currently loaded
            // model will be restored to its original value, after the model is saved (possibly using
            // different serialization options, depending on the other arguments of the Save() method).
            // We should always restore when connected to a database, as we don't want our serialization
            // options to be saved to the database - only to the file/folder that we're currently saving to.
            var restoreSerializationOptions = connectedToDatabase;

            // The serialization options to use when saving (unless users check the "Use serialization settings from annotations" checkbox):
            var serializationOptions = Preferences.Current.GetSerializeOptions(LocalInstance?.Type == LocalInstanceType.PowerBI ? LocalInstance.Name : null);

            using (var dialog = SaveAsDialog.CreateFileDialog(showSfa, defaultFileName, allowPbit))
            {
                var res = dialog.ShowDialog();

                if (res == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.FileName))
                {
                    using (new Hourglass())
                    {
                        UI.StatusLabel.Text = "Saving...";

                        // Save as a Power BI Template, if that's the type of file chosen in the dialog:
                        var saveFormat = dialog.FileType == "pbit" ? SaveFormat.PowerBiTemplate : SaveFormat.ModelSchemaOnly;

                        var fileName = dialog.FileName;
                        if (dialog.FileType == "pbit" && !fileName.EndsWith(".pbit")) fileName += ".pbit";
                        else if (dialog.FileType == "bim" && !fileName.EndsWith(".bim")) fileName += ".bim";

                        try
                        {
                            Handler.Save(fileName,
                                saveFormat,
                                serializationOptions,
                                dialog.UseSerializationFromAnnotations,
                                resetCheckPoint,
                                restoreSerializationOptions);

                            RecentFiles.Add(fileName);
                            RecentFiles.Save();
                            UI.FormMain.PopulateRecentFilesList();

                            // If not connected to a database, change the current working file:
                            if (changeFilePointer)
                            {
                                File_Current = fileName;
                                File_Directory = FileSystemHelper.DirectoryFromPath(File_Current);
                                File_LastWrite = File.GetLastWriteTime(File_Current);
                                File_SaveMode = dialog.FileType == "pbit" ? ModelSourceType.Pbit : ModelSourceType.File;
                                VersionHistory.RecordSave(Handler, LocalInstance, File_Current, dialog.FileType == "pbit" ? "Pbit" : "File");
                            }
                        }
                        catch (Exception e)
                        {
                            HandleError("Could not save metadata to file", e);
                        }

                        UpdateUIText();
                    }
                }
            }
        }

        public void File_SaveAs_ToFolder()
        {
            if (!ConfirmModelSave()) return;

            // Save as a Folder structure:
            var saveFormat = Preferences.Current.UseTMDL ? SaveFormat.TMDL : SaveFormat.TabularEditorFolder;

            // This flag indicates whether we're currently connected to a database:
            var connectedToDatabase = Handler.SourceType == ModelSourceType.Database;

            // This flag indicates whether the "Current File" pointer should be set to the new file location, which
            // is the typical behaviour of Windows applications when choosing "Save As...". However, when connected
            // to a database, we do not want to do this, as users will probably want to keep working on the existing
            // connection.
            var changeFilePointer = !connectedToDatabase;

            // This flag indicates whether we should reset the undo-checkpoint after saving the model.
            // The purpose of resetting the checkpoint is to visually indicate to the user, that no
            // changes have been made to the model since the last save. We do this, only when changing
            // the "Current File" pointer:
            var resetCheckPoint = changeFilePointer;

            // This flag indicates whether the SerializationOptions annotations on the currently loaded
            // model will be restored to its original value, after the model is saved (possibly using
            // different serialization options, depending on the other arguments of the Save() method).
            // We should always restore when connected to a database, as we don't want our serialization
            // options to be saved to the database - only to the file/folder that we're currently saving to.
            var restoreSerializationOptions = connectedToDatabase;

            // The serialization options to use when saving (unless users check the "Use serialization settings from annotations" checkbox):
            var serializationOptions = Preferences.Current.GetSerializeOptions(LocalInstance?.Type == LocalInstanceType.PowerBI ? LocalInstance.Name : null);

            // Only show the "Use serialize options from annotations" checkbox when the current model has these annotations:
            var showSfa = Handler.HasSerializeOptions && saveFormat == SaveFormat.TabularEditorFolder;

            using (var dialog = SaveAsDialog.CreateFolderDialog(showSfa))
            {
                var res = dialog.ShowDialog();
                if (res == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.FileName))
                {
                    using (new Hourglass())
                    {
                        UI.StatusLabel.Text = "Saving...";

                        try
                        {
                            Handler.Save(dialog.FileName,
                                saveFormat,
                                serializationOptions,
                                dialog.UseSerializationFromAnnotations,
                                resetCheckPoint,
                                restoreSerializationOptions);

                            RecentFiles.Add(dialog.FileName);
                            RecentFiles.Save();
                            UI.FormMain.PopulateRecentFilesList();

                            // If working with a file, change the current file pointer:
                            if (changeFilePointer)
                            {
                                File_SaveMode = saveFormat == SaveFormat.TabularEditorFolder ? ModelSourceType.Folder : ModelSourceType.TMDL;
                                File_Current = dialog.FileName;
                                File_Directory = FileSystemHelper.DirectoryFromPath(File_Current);
                                File_LastWrite = GetLastDirChange(File_Current);
                                VersionHistory.RecordSave(Handler, LocalInstance, File_Current, File_SaveMode == ModelSourceType.TMDL ? "TMDL" : "Folder");
                            }
                        }
                        catch  (Exception e)
                        {
                            HandleError("Could not save metadata to folder", e);
                        }
                        UpdateUIText();
                    }
                }
            }
        }

        public void HandleError(string operationTitle, Exception e)
        {
            if (e is SerializationException ||
                e is Microsoft.AnalysisServices.Tabular.TomInternalException ||
                e is IOException ||
                e is UnauthorizedAccessException ||
                e is System.Security.SecurityException)
                AppMessageBox.Show(UI.FormMain, "Tabular Editor was unable to save the model to disk.\n\n" + e.Message, operationTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            else
                throw e;
        }

        private bool isSavingModel;

        public void Save()
        {
            if (Handler == null || isSavingModel) return;

            if (File_Current == null && File_SaveMode == ModelSourceType.File)
            {
                File_SaveAs();
                return;
            }

            if (!Handler.HasUnsavedChanges && UnappliedExpressionTabCount == 0)
            {
                UI.StatusLabel.Text = "No unsaved changes.";
                return;
            }

            if (!ConfirmModelSave()) return;

            if (File_SaveMode == ModelSourceType.Database)
            {
                _ = Database_SaveAsync();
                return;
            }

            UI.StatusLabel.Text = "Saving...";
            using (new Hourglass())
            {
                switch (File_SaveMode)
                {
                    case ModelSourceType.Folder:
                    case ModelSourceType.TMDL:
                        if (GetLastDirChange(File_Current, File_LastWrite) > File_LastWrite)
                        {
                            var mr = AppMessageBox.Show(UI.FormMain, "Changes were made to the currently loaded folder structure after the model was loaded in Tabular Editor. Overwrite these changes?", "Overwriting folder structure changes", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                            if (mr == DialogResult.Cancel) break;
                        }
                        try
                        {
                            Handler.Save(File_Current, File_SaveMode == ModelSourceType.TMDL ? SaveFormat.TMDL : SaveFormat.TabularEditorFolder, null, true, true);
                            File_LastWrite = GetLastDirChange(File_Current);
                            VersionHistory.RecordSave(Handler, LocalInstance, File_Current, File_SaveMode == ModelSourceType.TMDL ? "TMDL" : "Folder");
                            if (Handler.SerializeOptions.AlsoSaveAsBim)
                            {
                                try
                                {
                                    Handler.Save(File_Current + "\\model.bim", SaveFormat.ModelSchemaOnly, null, true, true);
                                    File_LastWrite = GetLastDirChange(File_Current);
                                }
                                catch (Exception e)
                                {
                                    HandleError("Could not save metadata to file", e);
                                }
                            }
                        }
                        catch (Exception e)
                        {
                            HandleError("Could not save metadata to folder", e);
                        }
                        break;

                    case ModelSourceType.File:
                    case ModelSourceType.Pbit:
                        if (File.GetLastWriteTime(File_Current) > File_LastWrite)
                        {
                            var mr = AppMessageBox.Show(UI.FormMain, "Changes were made to the currently loaded file after the model was loaded in Tabular Editor. Overwrite these changes?", "Overwriting file changes", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                            if (mr == DialogResult.Cancel) break;
                        }
                        try
                        {
                            if (File_SaveMode == ModelSourceType.Pbit)
                                Handler.Save(File_Current, SaveFormat.PowerBiTemplate, SerializeOptions.PowerBi, false, true);
                            else
                                Handler.Save(File_Current, SaveFormat.ModelSchemaOnly, null, true, true);
                            File_LastWrite = File.GetLastWriteTime(File_Current);
                            VersionHistory.RecordSave(Handler, LocalInstance, File_Current, File_SaveMode == ModelSourceType.Pbit ? "Pbit" : "File");
                        }
                        catch (Exception e)
                        {
                            HandleError("Could not save metadata to file", e);
                        }
                        break;
                }

                UpdateUIText();
            }
        }

        private bool ConfirmModelSave()
        {
            if (Handler == null) return false;
            var destination = File_SaveMode == ModelSourceType.Database
                ? $"the connected model \"{Handler.Database?.Name ?? Handler.Model?.Name}\""
                : (!string.IsNullOrWhiteSpace(File_Current) ? $"\"{Path.GetFileName(File_Current)}\"" : "the model");

            var pending = Handler.UndoManager.GetPendingChanges();
            var drafts = GetUnappliedExpressionDrafts();

            using (var dlg = new SaveModelConfirmDialog(destination, pending, drafts))
            {
                if (dlg.ShowDialog(UI.FormMain) != DialogResult.OK || dlg.Choice == SaveConfirmChoice.Cancel)
                    return false;

                if (dlg.Choice == SaveConfirmChoice.ApplyDraftsAndSave)
                    ApplyAllExpressionTabs();

                return true;
            }
        }

        internal static DateTime GetLastDirChange(string path)
        {
            return GetLastDirChange(path, DateTime.MaxValue);
        }

        internal static DateTime GetLastDirChange(string path, DateTime anyAfter)
        {
            var root = FileSystemHelper.DirectoryFromPath(path);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return DateTime.MinValue;

            var maxSoFar = DateTime.MinValue;
            foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file);
                if (!ext.Equals(".json", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".tmdl", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".tmd", StringComparison.OrdinalIgnoreCase))
                    continue;

                var dt = File.GetLastWriteTime(file);
                if (dt > maxSoFar) maxSoFar = dt;
                if (maxSoFar > anyAfter) break;
            }
            return maxSoFar;
        }
    }
}
