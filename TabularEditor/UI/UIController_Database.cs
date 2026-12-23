using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Utils;
using TabularEditor.UI.Dialogs;
using TabularEditor.UI.VersionControl;
using TabularEditor.UIServices;

namespace TabularEditor.UI
{
    public partial class UIController
    {
        private const string NEW_DEPLOYMENT_TARGET = "<New deployment target...>";

        public void Database_Deploy()
        {
            var f = new DeployForm();
            f.PreselectDb = LastDeploymentDb;
            if (LastDeployOptions != null) f.DeployOptions = LastDeployOptions;

            var res = f.ShowDialog();
            if (res == DialogResult.Cancel) return;

            LastDeployOptions = f.DeployOptions.Clone();
            LastDeploymentDb = f.PreselectDb;

            // Backup database metadata
            if (Preferences.Current.BackupOnSave)
            {
                var backupFilename = string.Format("{0}\\Backup_{1}_{2}.zip", Preferences.Current.BackupLocation, Handler.Database.Name, DateTime.Now.ToString("yyyyMMddhhmmssfff"));
                Handler.TabularDeployer.SaveModelMetadataBackup(f.DeployTargetConnectionString, f.DeployTargetDatabaseName, backupFilename);
            }


            UI.StatusLabel.Text = "Deploying...";
            Application.DoEvents();
            using (new Hourglass())
            {
                bool cancelled = false;
                bool error = false;
                string message = "";

                using (var df = new DeployingForm())
                {
                    df.DeployAction = () =>
                    {
                        try
                        {
                            Handler.Model.UpdateDeploymentMetadata(DeploymentModeMetadata.WizardUI);
                            Handler.TabularDeployer.Deploy(Handler.Database, f.DeployTargetConnectionString, f.DeployTargetDatabaseName, f.DeployOptions, df.CancelToken);
                        }
                        catch (Exception ex)
                        {
                            cancelled = df.CancelToken.IsCancellationRequested;
                            error = !cancelled;
                            message = ex.Message;
                            df.ThreadClose();
                        }
                    };
                    df.ShowDialog();
                }

                if (error || cancelled)
                {
                    AppMessageBox.Show(message, error ? "Error occured during deployment" : "Deploy cancelled", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }

                UI.StatusLabel.Text = string.Format(error ? "{0}: Deployment failed!" : cancelled ? "{0}: Deployment cancelled!" : "{0}: Deployment succeeded!", f.DeployTargetServer.Name);
            }
        }

        public LocalInstance LocalInstance { get; private set; }

        public void Database_Connect()
        {
            if (isOpeningModel || isSavingModel) return;
            if (DiscardChangesCheck()) return;

            if (ConnectForm.Show() == DialogResult.Cancel) return;

            switch (ConnectForm.LocalInstance?.Type ?? LocalInstanceType.None)
            {
                case LocalInstanceType.None:
                    if (SelectDatabaseForm.Show(ConnectForm.Server) == DialogResult.Cancel) return;
                    break;
                case LocalInstanceType.Devenv:
                    AppMessageBox.Show(UI.FormMain,
                        "You are connecting to an integrated workspace in Visual Studio.\n\nChanges made through Tabular Editor may not be properly persisted to the Tabular Project in Visual Studio and may corrupt your model file.\n\nMake sure to keep a backup of the Model.bim file and proceed at your own risk.",
                        "Connecting to embedded model", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    break;
            }

            var dbName = ConnectForm.LocalInstance?.Type == LocalInstanceType.PowerBI ? null : SelectDatabaseForm.DatabaseName;
            _ = Database_OpenAsync(ConnectForm.ConnectionString, dbName, accessTokenProvider: null, explicitLocalInstance: ConnectForm.LocalInstance);
        }

        public Task Database_ConnectXmlaAsync(
            string connectionString,
            string databaseName,
            Func<(string Token, DateTimeOffset ExpiresOn)> accessTokenProvider = null,
            Func<Task<bool>> signInAgainAsync = null)
        {
            if (isOpeningModel || isSavingModel) return Task.CompletedTask;
            if (DiscardChangesCheck()) return Task.CompletedTask;

            // XMLA connections from Power BI Workspace Browser are remote service models, never a local PBIX instance.
            return Database_OpenAsync(
                connectionString,
                databaseName,
                accessTokenProvider,
                explicitLocalInstance: null,
                useExplicitLocalInstance: true,
                signInAgainAsync: signInAgainAsync);
        }

        public void Database_ConnectXmla(string connectionString, string databaseName, Func<(string Token, DateTimeOffset ExpiresOn)> accessTokenProvider = null)
        {
            _ = Database_ConnectXmlaAsync(connectionString, databaseName, accessTokenProvider);
        }

        private System.Windows.Forms.Timer KeepAliveTimer;

        /// <summary>
        /// Check if the CL should be upgraded
        /// </summary>
        /// <remarks>
        /// In order to access the <see cref="TOMWrapper.Culture.Altered"/> property, a model needs a CL of at least 1571.
        /// If a Power BI "DQ over AS" data model contains any translations, and the CL is less than 1571, this method prompts
        /// the user if they want to upgrade the CL. If the user responds positively, the CL is immediately upgraded.
        /// </remarks>
        private void CL1571TranslationsCheck()
        {
            if (CL1571NoPrompt) return;

            // This flow only applies to PBI models with CL < 1571, containing at least one Entity partition (i.e. DQ over AS):
            if (Handler.Database.CompatibilityMode == Microsoft.AnalysisServices.CompatibilityMode.PowerBI && Handler.CompatibilityLevel < 1571 && Handler.Model.Tables.Any(t => t.SourceType == PartitionSourceType.Entity))
            {
                // Only prompt if the model contains translations:
                if (Handler.Model.Cultures.Any(c => c.ObjectTranslations.Count > 0))
                {
                    var mr = AppMessageBox.Show(UI.FormMain, "This Power BI data model uses metadata translations. For composite models, it is recommended to upgrade the Compatibility Level to at least 1571 to ensure metadata translations are not overwritten from the source.\r\n\r\nDo you want to upgrade the Compatibility Level now?", "Upgrade Compatibility Level?", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (mr == DialogResult.Yes)
                    {
                        Handler.Database.CompatibilityLevel = 1571;
                        foreach (var culture in Handler.Model.Cultures) culture.Altered = true;
                    }
                    CL1571NoPrompt = true;
                }
            }
            else
            {
                CL1571NoPrompt = true;
            }
        }
        private bool CL1571NoPrompt = false;

        private void PowerBIGovernanceCheck()
        {
            if (Handler.IsPbiDesktop)
            {
                if (Preferences.Current.AllowUnsupportedPBIFeatures)
                {
                    AppMessageBox.Show(UI.FormMain, "Experimental Power BI features is enabled. You can edit any object and property of this Power BI Desktop model, but be aware that many types of changes ARE NOT CURRENTLY SUPPORTED by Microsoft.\n\nKeep a backup of your .pbix file and proceed at your own risk.", "Power BI Desktop Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else if (Handler.PowerBIGovernance.GovernanceMode == TOMWrapper.PowerBI.PowerBIGovernanceMode.ReadOnly)
                {
                    AppMessageBox.Show(UI.FormMain, "Editing a Power BI Desktop model that does not use the Enhanced Model Metadata (V3) format is not allowed, unless you enable Experimental Power BI Features under File > Preferences.\n\nTabular Editor will still load the model in read-only mode.", "Power BI Desktop Model Read-only", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        internal static string FormatConnectionError(Exception ex, string databaseName)
        {
            var raw = ex?.Message ?? "Unknown connection error.";
            var target = string.IsNullOrWhiteSpace(databaseName) ? "the semantic model" : $"\"{databaseName}\"";

            if (raw.IndexOf("XMLA", StringComparison.OrdinalIgnoreCase) >= 0 &&
                (raw.IndexOf("disabled", StringComparison.OrdinalIgnoreCase) >= 0 || raw.IndexOf("not enabled", StringComparison.OrdinalIgnoreCase) >= 0 || raw.IndexOf("read-only", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return $"Could not connect to {target} because the XMLA endpoint is disabled or restricted for this workspace.\n\nCheck that the workspace is on a Premium/Fabric/PPU capacity with XMLA endpoint enabled.\n\nDetails: {raw}";
            }

            if (raw.IndexOf("401", StringComparison.OrdinalIgnoreCase) >= 0 ||
                raw.IndexOf("Unauthorized", StringComparison.OrdinalIgnoreCase) >= 0 ||
                raw.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0 && raw.IndexOf("expired", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return $"Authentication failed while connecting to {target}. Your sign-in session may have expired — try signing out and signing in again.\n\nDetails: {raw}";
            }

            if (raw.IndexOf("403", StringComparison.OrdinalIgnoreCase) >= 0 ||
                raw.IndexOf("Forbidden", StringComparison.OrdinalIgnoreCase) >= 0 ||
                raw.IndexOf("permission", StringComparison.OrdinalIgnoreCase) >= 0 ||
                raw.IndexOf("access denied", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return $"You do not have sufficient permissions to open {target}. Verify that you have Build or Write access to the workspace/semantic model.\n\nDetails: {raw}";
            }

            if (raw.IndexOf("cannot connect", StringComparison.OrdinalIgnoreCase) >= 0 ||
                raw.IndexOf("actively refused", StringComparison.OrdinalIgnoreCase) >= 0 ||
                raw.IndexOf("connection cannot be made", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return $"Unable to reach the server for {target}. If connecting to Power BI Desktop, make sure the .pbix file is still open.\n\nDetails: {raw}";
            }

            return raw;
        }

        internal static bool IsAuthenticationError(Exception ex)
        {
            var raw = ex?.Message ?? string.Empty;
            return raw.IndexOf("401", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   raw.IndexOf("Unauthorized", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (raw.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0 && raw.IndexOf("expired", StringComparison.OrdinalIgnoreCase) >= 0) ||
                   raw.IndexOf("AADSTS", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void Database_Open(string connectionString, string databaseName, Func<(string Token, DateTimeOffset ExpiresOn)> accessTokenProvider = null)
        {
            _ = Database_OpenAsync(connectionString, databaseName, accessTokenProvider);
        }

        public async Task Database_OpenAsync(
            string connectionString,
            string databaseName,
            Func<(string Token, DateTimeOffset ExpiresOn)> accessTokenProvider = null,
            LocalInstance explicitLocalInstance = null,
            bool useExplicitLocalInstance = false,
            Func<Task<bool>> signInAgainAsync = null)
        {
            if (isOpeningModel || isSavingModel) return;
            isOpeningModel = true;
            KeepAliveTimer.Enabled = false;

            var oldHandler = Handler;
            var label = string.IsNullOrWhiteSpace(databaseName) ? "semantic model" : $"\"{databaseName}\"";

            try
            {
                while (true)
                {
                    using (var cts = new CancellationTokenSource())
                    {
                        UI.FormMain.BeginModelLoading($"Connecting to {label}… 5%", () => cts.Cancel());
                        TabularModelHandler newHandler;
                        try
                        {
                            var settings = Preferences.Current.GetSettings();
                            Action<string> reportProgress = stage =>
                            {
                                if (!UI.FormMain.IsDisposed)
                                    UI.FormMain.BeginInvoke(new Action(() => UI.FormMain.UpdateModelLoadingStatus($"{stage} ({label})")));
                            };
                            newHandler = await Task.Run(() =>
                                new TabularModelHandler(connectionString, databaseName, settings, accessTokenProvider, reportProgress, cts.Token),
                                cts.Token);
                        }
                        catch (OperationCanceledException)
                        {
                            UI.FormMain.EndModelLoading();
                            UI.StatusLabel.Text = oldHandler != null ? "Connection cancelled." : "(No model loaded)";
                            if (oldHandler != null && oldHandler.SourceType == ModelSourceType.Database)
                                KeepAliveTimer.Enabled = true;
                            UpdateUIText();
                            return;
                        }
                        catch (Exception ex)
                        {
                            UI.FormMain.EndModelLoading();
                            if (cts.IsCancellationRequested)
                            {
                                UI.StatusLabel.Text = oldHandler != null ? "Connection cancelled." : "(No model loaded)";
                                if (oldHandler != null && oldHandler.SourceType == ModelSourceType.Database)
                                    KeepAliveTimer.Enabled = true;
                                UpdateUIText();
                                return;
                            }

                            UI.StatusLabel.Text = oldHandler != null ? "Connection failed (previous model kept open)." : "Connection failed.";
                            var friendly = FormatConnectionError(ex, databaseName);
                            var offerSignIn = signInAgainAsync != null && IsAuthenticationError(ex);
                            ConnectionErrorChoice choice;
                            using (var errDlg = new ConnectionErrorDialog("Error connecting to database", friendly, offerSignIn))
                            {
                                choice = errDlg.ShowDialog(UI.FormMain) == DialogResult.OK ? errDlg.Choice : ConnectionErrorChoice.Close;
                            }

                            if (choice == ConnectionErrorChoice.Retry)
                                continue;

                            if (choice == ConnectionErrorChoice.SignInAgain && signInAgainAsync != null)
                            {
                                var signedIn = await signInAgainAsync();
                                if (signedIn) continue;
                            }

                            if (oldHandler != null && oldHandler.SourceType == ModelSourceType.Database)
                                KeepAliveTimer.Enabled = true;
                            UpdateUIText();
                            return;
                        }

                        if (cts.IsCancellationRequested || UI.FormMain.IsDisposed)
                        {
                            UI.FormMain.EndModelLoading();
                            _ = Task.Run(() => newHandler.DisconnectSafely());
                            if (oldHandler != null && oldHandler.SourceType == ModelSourceType.Database && !UI.FormMain.IsDisposed)
                                KeepAliveTimer.Enabled = true;
                            return;
                        }

                        UI.FormMain.UpdateModelLoadingStatus($"Loading UI ({newHandler.Model?.Name ?? label})… 95%");

                        // Only replace the active model AFTER the new connection succeeded:
                        if (oldHandler != null)
                            DetachHandlerEvents(oldHandler);

                        Handler = newHandler;
                        PowerBIGovernanceCheck();
                        CL1571NoPrompt = false;
                        CL1571TranslationsCheck();

                        File_Current = null;
                        File_Directory = null;
                        File_SaveMode = ModelSourceType.Database;
                        if (useExplicitLocalInstance)
                        {
                            LocalInstance = explicitLocalInstance;
                        }
                        else if (Handler.IsPbiDesktop && (explicitLocalInstance ?? ConnectForm.LocalInstance) == null)
                        {
                            LocalInstance = PowerBIHelper.Instances.FirstOrDefault(i => i.Port.ToString() == Handler.Database.Server.ConnectionInfo.Port);
                        }
                        else
                        {
                            LocalInstance = explicitLocalInstance ?? ConnectForm.LocalInstance;
                        }

                        LoadTabularModelToUI();
                        Handler.OnExternalChange += Handler_OnExternalChange;
                        UpdateUIText();
                        UI.FormMain.EndModelLoading();

                        // Safely disconnect the previous handler in background so old XMLA sessions don't leak:
                        if (oldHandler != null && !ReferenceEquals(oldHandler, Handler))
                        {
                            var toDispose = oldHandler;
                            _ = Task.Run(() => toDispose.DisconnectSafely());
                        }

                        return;
                    }
                }
            }
            finally
            {
                isOpeningModel = false;
                UI.FormMain.EndModelLoading();
                FormMain.Singleton?.UpdateSaveActionVisual(force: true);
            }
        }

        private async Task RefreshModelFromServiceAsync()
        {
            var prevModel = UI.TreeView.Model;
            UI.PropertyGrid.SelectedObject = null;
            UI.TreeView.BeginUpdate();
            UI.TreeView.Model = null;
            try
            {
                await Task.Run(() => Handler.RefreshTom(notifyTree: false));
            }
            finally
            {
                UI.TreeView.Model = prevModel ?? TreeModel;
                UI.TreeView.EndUpdate();
            }
            CompleteModelRefreshOnUI();
        }

        private void CompleteModelRefreshOnUI()
        {
            Handler.Tree.BeginUpdate();
            Handler.Tree.RebuildFolderCache();
            Handler.Tree.EndUpdate();
            Handler.Tree.OnStructureChanged();

            ReloadOpenExpressionTabsFromModel();
            CaptureBaseModelSnapshot();
            VersionHistory.OnExternalRefresh(Handler);
            UI.FormMain.NotifyModelRefreshed();
            UI.TreeView.Refresh();
            UI.PropertyGrid.SelectedObject = null;
            UI.PropertyGrid.Refresh();
            UpdateUIText();
            FormMain.Singleton?.UpdateSaveActionVisual(force: true);
        }

        private void Handler_OnExternalChange(object sender, ExternalChangeEventArgs e)
        {
            if (UI.FormMain.IsDisposed) return;
            UI.FormMain.Invoke(new Action(() => {

                if (Handler.HasUnsavedChanges)
                {
                    var result = AppMessageBox.Show(UI.FormMain, "A change was made to the model outside of Tabular Editor. Do you want to update the model metadata in Tabular Editor? You will lose any changes you made in Tabular Editor since the last save.", "External change detected",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (result != DialogResult.Yes) return;
                }
                Handler.RefreshTom(notifyTree: false);
                CompleteModelRefreshOnUI();
            }));
        }

        public async Task Database_ReloadFromServiceAsync()
        {
            if (isSavingModel || Handler == null || !Handler.IsConnected) return;

            var hasPending = Handler.HasUnsavedChanges;
            var draftCount = UnappliedExpressionTabCount;
            if (hasPending || draftCount > 0)
            {
                var details = new List<string>();
                if (hasPending)
                {
                    var count = Handler.UndoManager.GetPendingChanges().Count;
                    details.Add($"{count:N0} accepted unsaved change{(count == 1 ? "" : "s")}");
                }
                if (draftCount > 0)
                    details.Add($"{draftCount:N0} unapplied Expression Editor draft{(draftCount == 1 ? "" : "s")}");

                var confirm = AppMessageBox.Show(UI.FormMain,
                    $"Reloading metadata from the service will discard {string.Join(" and ", details)}.\n\nContinue?",
                    "Reload from Service", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (confirm != DialogResult.Yes) return;
            }

            isSavingModel = true;
            try
            {
                UI.StatusLabel.Text = "Reloading model from service...";
                await RefreshModelFromServiceAsync();
                UI.StatusLabel.Text = "Reloaded model from service.";
            }
            catch (Exception ex)
            {
                UI.StatusLabel.Text = "Reload failed.";
                AppMessageBox.Show(UI.FormMain, "Could not reload semantic model from service:\n\n" + ex.Message,
                    "Reload from Service", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                isSavingModel = false;
            }
        }

        private Task<List<VersionObjectChange>> CompareServiceWithLocalAsync()
        {
            var localSnapshot = ModelSnapshot.Capture(Handler.Model);
            return Task.Run(() =>
            {
                var serviceSnapshot = Handler.InspectServiceDatabase(db => ModelSnapshot.CaptureFromTom(db.Model));
                return ModelSnapshotDiffer.Diff(serviceSnapshot, localSnapshot);
            });
        }

        private Task<SaveConflictAnalysis> AnalyzeServiceConflictAsync()
        {
            var localSnapshot = ModelSnapshot.Capture(Handler.Model);
            var baseSnapshot = baseModelSnapshot;
            return Task.Run(() =>
            {
                var serviceSnapshot = Handler.InspectServiceDatabase(db => ModelSnapshot.CaptureFromTom(db.Model));
                return SaveConflictAnalyzer.Analyze(baseSnapshot, serviceSnapshot, localSnapshot);
            });
        }

        private async Task Database_SaveAsync()
        {
            if (isSavingModel || Handler == null) return;
            isSavingModel = true;
            UI.ErrorLabel.Text = "";

            try
            {
                UI.StatusLabel.Text = "Checking for conflicts on service...";
                TabularModelHandler.ConflictInfo conflictInfo;
                try
                {
                    conflictInfo = await Task.Run(() => Handler.CheckConflicts());
                }
                catch (Exception ex)
                {
                    UI.StatusLabel.Text = "Save failed.";
                    AppMessageBox.Show(UI.FormMain,
                        ex.Message + "\n\nSave the model as a file to make sure you do not lose any work. In case the database connection was lost, you can still apply your changes to the database by using the \"Model > Deploy\" option.",
                        "Could not save metadata changes to database", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                var syncAfterSave = false;
                if (conflictInfo.Conflict)
                {
                    UI.StatusLabel.Text = "Comparing service metadata for conflicts...";
                    SaveConflictAnalysis analysis = null;
                    try
                    {
                        analysis = await AnalyzeServiceConflictAsync();
                    }
                    catch
                    {
                        analysis = null;
                    }

                    if (analysis != null && analysis.Kind == SaveConflictKind.NoMetadataChanges)
                    {
                        UI.StatusLabel.Text = "No metadata changes on service (data refresh only). Saving...";
                    }
                    else
                    {
                        SaveConflictChoice choice;
                        using (var dlg = new SaveConflictDialog(
                            conflictInfo.DatabaseVersion,
                            conflictInfo.DatabaseLastUpdate,
                            conflictInfo.LoadedVersion,
                            CompareServiceWithLocalAsync,
                            analysis))
                        {
                            choice = dlg.ShowDialog(UI.FormMain) == DialogResult.OK ? dlg.Choice : SaveConflictChoice.Cancel;
                        }

                        if (choice == SaveConflictChoice.Cancel)
                        {
                            UI.StatusLabel.Text = "Save cancelled.";
                            return;
                        }
                        if (choice == SaveConflictChoice.SaveLocalCopy)
                        {
                            isSavingModel = false;
                            File_SaveAs();
                            return;
                        }
                        if (choice == SaveConflictChoice.ReloadFromService)
                        {
                            var confirmReload = AppMessageBox.Show(UI.FormMain,
                                "Reloading from the service will discard all unsaved local changes in Tabular Editor. Continue?",
                                "Reload from Service", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                            if (confirmReload == DialogResult.Yes)
                            {
                                UI.StatusLabel.Text = "Reloading model from service...";
                                await RefreshModelFromServiceAsync();
                                UI.StatusLabel.Text = "Reloaded model from service.";
                            }
                            return;
                        }
                        if (choice == SaveConflictChoice.SaveAndSync)
                        {
                            syncAfterSave = true;
                        }
                    }
                }

                if (Preferences.Current.BackupOnSave)
                {
                    UI.StatusLabel.Text = "Saving metadata backup...";
                    var backupFilename = string.Format("{0}\\Backup_{1}_{2}.zip", Preferences.Current.BackupLocation, Handler.Database.Name, DateTime.Now.ToString("yyyyMMddHHmmssfff"));
                    var connStr = Handler.Database.Server.ConnectionString;
                    var dbId = Handler.Database.ID;
                    try
                    {
                        await Task.Run(() => Handler.TabularDeployer.SaveModelMetadataBackup(connStr, dbId, backupFilename));
                    }
                    catch (Exception e)
                    {
                        AppMessageBox.Show(UI.FormMain, e.Message, "Unable to save metadata backup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }

                try
                {
                    CL1571TranslationsCheck();
                    UI.StatusLabel.Text = "Saving changes to semantic model...";
                    Handler.Model.UpdateDeploymentMetadata(DeploymentModeMetadata.SaveUI);
                    await Task.Run(() => Handler.SaveDB(notifyTree: false));
                    Handler.CompleteSaveOnUI();
                    VersionHistory.RecordSave(Handler, LocalInstance, File_Current, "Database");
                    if (syncAfterSave)
                    {
                        UI.StatusLabel.Text = "Syncing external changes from service...";
                        await RefreshModelFromServiceAsync();
                    }
                    else
                    {
                        CaptureBaseModelSnapshot();
                    }
                }
                catch (Exception e)
                {
                    UI.StatusLabel.Text = "Save to DB error!";
                    AppMessageBox.Show(UI.FormMain,
                        e.Message + "\n\nSave the model as a file to make sure you do not lose any work. In case the database connection was lost, you can still apply your changes to the database by using the \"Model > Deploy\" option.",
                        "Could not save metadata changes to database", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    UI.TreeView.Refresh();
                    UpdateUIText();
                    return;
                }

                UI.TreeView.Refresh();
                UpdateUIText();
                FormMain.Singleton?.UpdateSaveActionVisual(force: true);

                ReportPostSaveErrorsIfAny();
                await OfferPendingCalculationAsync();
            }
            finally
            {
                isSavingModel = false;
            }
        }

        private void ReportPostSaveErrorsIfAny()
        {
            if (Handler?.Errors == null || Handler.Errors.Count == 0) return;

            var errorLines = Handler.Errors
                .Take(10)
                .Select(o =>
                {
                    var named = o as TabularNamedObject;
                    var label = named != null ? $"{named.Name} ({named.ObjectTypeName})" : o.GetType().Name;
                    return $"• {label}: {o.ErrorMessage}";
                })
                .ToList();
            var more = Handler.Errors.Count > errorLines.Count
                ? $"\n… and {Handler.Errors.Count - errorLines.Count} more error(s)."
                : string.Empty;

            AppMessageBox.Show(UI.FormMain,
                $"Changes were saved to the semantic model, but {Handler.Errors.Count} object error{(Handler.Errors.Count == 1 ? "" : "s")} were reported by the service:\n\n" +
                string.Join("\n", errorLines) + more,
                "Saved with Model Errors", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private async Task OfferPendingCalculationAsync()
        {
            Table[] calcTables;
            Table[] dataTables;
            try
            {
                UI.StatusLabel.Text = "Checking pending calculations...";
                var pending = await Task.Run(() => Handler.GetPendingRefreshTables());
                var calcSet = new HashSet<string>(pending.NeedsCalculation, StringComparer.OrdinalIgnoreCase);
                var dataSet = new HashSet<string>(pending.NeedsDataLoad, StringComparer.OrdinalIgnoreCase);
                calcTables = Handler.Model.Tables.Where(table => calcSet.Contains(table.Name))
                    .OrderBy(table => table.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
                dataTables = Handler.Model.Tables.Where(table => dataSet.Contains(table.Name))
                    .OrderBy(table => table.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            }
            catch (Exception error)
            {
                UI.StatusLabel.Text = "Changes saved.";
                AppMessageBox.Show(UI.FormMain, "Changes were saved. Could not check for pending calculations.\n\n" + error.Message,
                    "Saved model", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally
            {
                UpdateUIText();
            }

            if (calcTables.Length == 0 && dataTables.Length == 0) return;

            using (var dlg = new PendingRefreshDialog(
                calcTables.Select(t => t.Name).ToArray(),
                dataTables.Select(t => t.Name).ToArray()))
            {
                if (dlg.ShowDialog(UI.FormMain) != DialogResult.OK)
                    return;

                if (dlg.Choice == PendingRefreshChoice.CalculateAndData)
                {
                    var allTables = calcTables.Concat(dataTables)
                        .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First())
                        .ToArray();
                    UI.FormMain.RefreshModelData(allTables, RefreshType.Automatic, "After saving the model");
                }
                else if (dlg.Choice == PendingRefreshChoice.CalculateOnly && calcTables.Length > 0)
                {
                    UI.FormMain.RefreshModelData(calcTables, RefreshType.Calculate, "After saving the model");
                }
            }
        }
    }
}
