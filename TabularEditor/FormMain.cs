using System;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Windows.Forms;
using TabularEditor.UI;
using TabularEditor.UI.Extensions;
using TabularEditor.UI.Actions;
using TabularEditor.UI.Lineage;
using TabularEditor.UI.ModelDiagram;
using TabularEditor.UI.ModelOverview;
using TabularEditor.UI.ObjectCompare;
using TabularEditor.UI.VersionControl;
using TabularEditor.UI.Dialogs;
using TabularEditor.UIServices;
using System.Collections.Generic;
using System.Threading;
using TabularEditor.BestPracticeAnalyzer;
using TabularEditor.Scripting;
using TabularEditor.TOMWrapper;

namespace TabularEditor
{
    public partial class FormMain : Form
    {
        public UIController UI;

        private MacroJson CurrentMacro;
        private DaxQueryTabs daxQueryTabs;
        private DaxQueryEditor daxQueryEditor => daxQueryTabs?.ActiveEditor;
        private TabPage pgDaxScript;
        private readonly PivotView pivotView;
        private readonly TabPage pgPivot;
        private readonly DiagramView modelDiagram;
        private readonly TabPage pgModelDiagram;
        private readonly LineageView lineageView;
        private readonly TabPage pgLineage;
        private readonly DaxQueryTabs exploreDataTabs;
        private readonly TabPage pgExploreData;
        private readonly RefreshHistory refreshHistory;
        private readonly TabPage pgRefreshHistory;
        private readonly ModelOverviewView modelOverview;
        private readonly TabPage pgModelOverview;
        private readonly ObjectCompareView objectCompare;
        private readonly TabPage pgObjectCompare;
        private readonly VersionControlView versionControlView;
        private readonly TabPage pgVersionControl;
        private readonly ThemedTabControl subTabsQueriesData;
        private readonly TabPage pgGroupQueriesData;
        private readonly ThemedTabControl subTabsModel;
        private readonly TabPage pgGroupModel;
        private readonly ThemedTabControl subTabsFabric;
        private readonly TabPage pgGroupFabric;
        private readonly WorkspaceTabManager workspaceTabs;
        private readonly PowerBiWorkspaceService powerBiService;
        private readonly PowerBiBrowserPanel powerBiBrowser;
        private (PowerBiWorkspaceItem Workspace, PowerBiSemanticModelItem Model)? pendingPowerBiModel;
        private ToolStripMenuItem searchAllMenuItem;
        private ToolStripMenuItem searchFuzzyMenuItem;
        private ToolStripButton btnSignIn;
        private ToolStripLabel lblSignedInUser;
        private ToolStripButton btnSignOut;
        private ToolStripButton btnUpdateAvailable;
        private ReleaseUpdateInfo availableReleaseInfo;
        private string downloadedUpdatePath;
        private bool downloadedUpdateIsMsi;
        private bool isDownloadingUpdate;
        private bool bypassCloseConfirmForUpdate;
        private ToolStripButton btnPendingChanges;
        private ToolStripButton btnReloadFromService;
        private ToolStripButton btnCancelModelLoad;
        private System.Action cancelModelLoadAction;
        private readonly HashSet<TabPage> pendingModelResetTabs = new HashSet<TabPage>();
        private bool showPropertiesPane;
        private FormWindowState lastVisibleWindowState = FormWindowState.Maximized;

        public static FormMain Singleton;

        public FormMain()
        {
            Singleton = this;
            Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo("en-US");
            InitializeComponent();
            try
            {
                var appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (appIcon != null) this.Icon = appIcon;
            }
            catch
            {
            }
            StyleWorkspace();
            ConfigurePropertiesPane();
            powerBiService = new PowerBiWorkspaceService();
            powerBiBrowser = new PowerBiBrowserPanel(powerBiService);
            ConfigurePowerBiSignIn();

            dlgOpenFile.Filter = "All supported files|*.bim;database.json;model.tmd;model.tmdl;database.tmdl;*.pbit;*.pbip|Tabular Model Files|*.bim;database.json;model.tmd;model.tmdl;database.tmdl|Power BI Files|*.pbit;*.pbip|All files|*.*";

            // Assign our own custom Designer, to make sure we can handle property changes on multiple objects simultaneously:
            propertyGrid1.Site = new DesignerHost();

            SetupUIController();
            daxQueryTabs = new DaxQueryTabs(() => UI.Handler);
            pgDaxScript = new TabPage("DAX Query");
            pgDaxScript.Controls.Add(daxQueryTabs);
            pivotView = new PivotView(() => UI.Handler);
            pgPivot = new TabPage("Pivot Table");
            pgPivot.Controls.Add(pivotView);
            modelDiagram = new DiagramView(() => UI.Handler);
            pgModelDiagram = new TabPage("Model Diagram");
            pgModelDiagram.Controls.Add(modelDiagram);
            lineageView = new LineageView(() => UI.Handler);
            pgLineage = new TabPage("Object Lineage");
            pgLineage.Controls.Add(lineageView);
            exploreDataTabs = new DaxQueryTabs(() => UI.Handler, previewOnly: true);
            pgExploreData = new TabPage("Explore Data");
            pgExploreData.Controls.Add(exploreDataTabs);
            refreshHistory = new RefreshHistory(powerBiService, () => UI.Handler);
            pgRefreshHistory = new TabPage("Refresh History");
            pgRefreshHistory.Controls.Add(refreshHistory);
            modelOverview = new ModelOverviewView(powerBiService, () => UI.Handler);
            pgModelOverview = new TabPage("Report Usage");
            pgModelOverview.Controls.Add(modelOverview);
            objectCompare = new ObjectCompareView(powerBiService);
            pgObjectCompare = new TabPage("Object Compare");
            pgObjectCompare.Controls.Add(objectCompare);
            versionControlView = new VersionControlView(UI.VersionHistory, () => UI.Handler);
            pgVersionControl = new TabPage("Version Control");
            pgVersionControl.Controls.Add(versionControlView);

            // Group 1: Queries & Data (DAX Query, Explore Data, Pivot Table, C# Script)
            tabCodeEditors.TabPages.Remove(pgCSharpScript);
            subTabsQueriesData = CreateSubTabControl();
            subTabsQueriesData.TabPages.Add(pgDaxScript);
            subTabsQueriesData.TabPages.Add(pgExploreData);
            subTabsQueriesData.TabPages.Add(pgPivot);
            if (!Policies.Instance.DisableCSharpScripts)
                subTabsQueriesData.TabPages.Add(pgCSharpScript);
            pgGroupQueriesData = new TabPage("Queries & Data");
            pgGroupQueriesData.Controls.Add(subTabsQueriesData);
            tabCodeEditors.TabPages.Add(pgGroupQueriesData);

            // Group 2: Model (Model Diagram, Object Lineage)
            subTabsModel = CreateSubTabControl();
            subTabsModel.TabPages.Add(pgModelDiagram);
            subTabsModel.TabPages.Add(pgLineage);
            pgGroupModel = new TabPage("Model");
            pgGroupModel.Controls.Add(subTabsModel);
            tabCodeEditors.TabPages.Add(pgGroupModel);

            // Group 3: Fabric & Governance (Object Compare, Report Usage, Refresh History, Version Control)
            subTabsFabric = CreateSubTabControl();
            subTabsFabric.TabPages.Add(pgObjectCompare);
            subTabsFabric.TabPages.Add(pgModelOverview);
            subTabsFabric.TabPages.Add(pgRefreshHistory);
            subTabsFabric.TabPages.Add(pgVersionControl);
            pgGroupFabric = new TabPage("Fabric & Governance");
            pgGroupFabric.Controls.Add(subTabsFabric);
            tabCodeEditors.TabPages.Add(pgGroupFabric);

            tabCodeEditors.SelectedIndexChanged += (sender, args) => OnActiveWorkspaceTabChanged();
            subTabsQueriesData.SelectedIndexChanged += (sender, args) => OnActiveWorkspaceTabChanged();
            subTabsModel.SelectedIndexChanged += (sender, args) => OnActiveWorkspaceTabChanged();
            subTabsFabric.SelectedIndexChanged += (sender, args) => OnActiveWorkspaceTabChanged();

            UI.ModelLoaded += (sender, args) => OnModelLoadedResetTabs();
            UI.ModelLoaded += (sender, args) => SyncRefreshHistoryModel();
            var workspaceTabControl = (ThemedTabControl)tabCodeEditors;
            workspaceTabControl.UseEditorTabStyle();

            var tabDefinitions = new List<(string Id, TabPage Page)>
            {
                ("ExpressionEditor", pgExpressionEditor),
                ("QueriesAndData", pgGroupQueriesData),
                ("ModelGroup", pgGroupModel),
                ("FabricAndGovernance", pgGroupFabric)
            };
            workspaceTabs = new WorkspaceTabManager(
                workspaceTabControl,
                tabDefinitions,
                Preferences.Current.WorkspaceTabOrder,
                Preferences.Current.HiddenWorkspaceTabs,
                layout =>
                {
                    Preferences.Current.WorkspaceTabOrder = layout.Order.ToList();
                    Preferences.Current.HiddenWorkspaceTabs = layout.HiddenIds.ToList();
                    Preferences.Current.Save();
                });
            InitPendingChangesButton();
            InitModelLoadingStatusControls();
            actSave.Update += (sender, args) => UpdateSaveActionVisual();
            txtFilter.PlaceholderText = "Search...";
            txtFilter.ToolTipText = "Filter objects by name. Prefixes: ~ ranked closest match, * / ? wildcards, : Dynamic LINQ (press Enter).";

            ///// Populate macros and samples /////
            // TODO: Do this somewhere else
            PopulateMacrosDropDown();

            var tutorial = (samplesMenu.DropDownItems.Add("Tutorials") as ToolStripMenuItem).DropDownItems;
            var translations = (samplesMenu.DropDownItems.Add("Translations") as ToolStripMenuItem).DropDownItems;

            tutorial.Add("Loop through all selected columns", null, (s, e) =>
            {
                txtAdvanced.InsertTextAtCaret(
@"foreach(var column in Selected.Columns) {
    // column.DisplayFolder = ""Test"";
}");
            });
            tutorial.Add("Loop through all selected tables", null, (s, e) =>
            {
                txtAdvanced.InsertTextAtCaret(
@"foreach(var table in Selected.Tables) {
    // table.IsHidden = false;
}");
            });
            tutorial.Add("Loop through columns on all selected tables", null, (s, e) =>
            {
                txtAdvanced.InsertTextAtCaret(
@"foreach(var column in Selected.Tables.SelectMany(t => t.Columns)) {
    // column.DisplayFolder = ""test"";
}");
            });
            tutorial.Add("Loop through columns on all tables conditionally", null, (s, e) =>
            {
                txtAdvanced.InsertTextAtCaret(
@"foreach(var column in Model.Tables.SelectMany(t => t.Columns)) {
    if(column.Name.EndsWith(""Key"")) {
        // column.IsHidden = true;
    }
}");
            });
            translations.Add("Copy display folder to active translation", null, (s, e) =>
            {
                txtAdvanced.InsertTextAtCaret(
@"Selected.Measures.ForEach(item => item.TranslatedDisplayFolders[Selected.Culture] = item.DisplayFolder);
Selected.Columns.ForEach(item => item.TranslatedDisplayFolders[Selected.Culture] = item.DisplayFolder);
Selected.Hierarchies.ForEach(item => item.TranslatedDisplayFolders[Selected.Culture] = item.DisplayFolder);");
            });

            translations.Add("Copy display folder to all translations", null, (s, e) =>
            {
                txtAdvanced.InsertTextAtCaret(
@"Selected.Measures.ForEach(item => item.TranslatedDisplayFolders.SetAll(item.DisplayFolder));
Selected.Columns.ForEach(item => item.TranslatedDisplayFolders.SetAll(item.DisplayFolder));
Selected.Hierarchies.ForEach(item => item.TranslatedDisplayFolders.SetAll(item.DisplayFolder));");
            });
            ApplyWorkspaceTheme();
            RestoreWindowPlacement();
        }

        private void RestoreWindowPlacement()
        {
            var preferences = Preferences.Current;
            if (preferences.MainWindowBounds is Rectangle saved && saved.Width > 0 && saved.Height > 0)
            {
                var screen = Screen.AllScreens.Any(display => display.WorkingArea.IntersectsWith(saved))
                    ? Screen.FromRectangle(saved) : Screen.PrimaryScreen;
                var area = screen.WorkingArea;
                var width = Math.Min(area.Width, Math.Max(MinimumSize.Width, saved.Width));
                var height = Math.Min(area.Height, Math.Max(MinimumSize.Height, saved.Height));
                var x = Math.Max(area.Left, Math.Min(saved.Left, area.Right - width));
                var y = Math.Max(area.Top, Math.Min(saved.Top, area.Bottom - height));
                StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(x, y, width, height);
            }

            lastVisibleWindowState = preferences.MainWindowState == FormWindowState.Normal
                ? FormWindowState.Normal : FormWindowState.Maximized;
            WindowState = lastVisibleWindowState;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState != FormWindowState.Minimized) lastVisibleWindowState = WindowState;
        }

        private void SaveWindowPlacement()
        {
            var preferences = Preferences.Current;
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (bounds.Width > 0 && bounds.Height > 0) preferences.MainWindowBounds = bounds;
            preferences.MainWindowState = lastVisibleWindowState;
        }

        private void ApplyWorkspaceTheme()
        {
            AppTheme.Apply(this);
            AppTheme.ApplyContextMenu(tvModel.ContextMenuStrip);
            UI.ApplyEditorTheme();
            daxQueryTabs.ApplyTheme();
            pivotView.ApplyTheme();
            modelDiagram.ApplyTheme();
            lineageView.ApplyTheme();
            exploreDataTabs.ApplyTheme();
            refreshHistory.ApplyTheme();
            modelOverview.ApplyTheme();
            objectCompare.ApplyTheme();
            versionControlView.ApplyTheme();
            workspaceTabs.ApplyTheme();
            powerBiBrowser?.ApplyTheme();
            txtFilter.ApplyTheme();
            propertyGrid1.ApplyTheme();
            (tvModel as ModernTreeViewAdv)?.ApplyTheme();

            if (!SystemInformation.HighContrast)
            {
                BackColor = AppTheme.CanvasBackColor;
                menuStrip1.BackColor = AppTheme.CanvasBackColor;
                toolStrip2.BackColor = AppTheme.SubtleBackColor;
                toolModelSearch.BackColor = AppTheme.SubtleBackColor;
                toolStrip3.BackColor = AppTheme.SubtleBackColor;
                toolStrip4.BackColor = AppTheme.SubtleBackColor;
                toolPropertiesPane.BackColor = AppTheme.SubtleBackColor;
                statusStrip1.BackColor = AppTheme.CanvasBackColor;

                lblModelPane.BackColor = AppTheme.SubtleBackColor;
                lblModelPane.ForeColor = AppTheme.TextPrimaryColor;
                lblPropertiesPane.ForeColor = AppTheme.TextPrimaryColor;
                lblPropertyObject.BackColor = AppTheme.SurfaceBackColor;
                lblPropertyObject.ForeColor = AppTheme.TextPrimaryColor;
                lblPropertyContext.BackColor = AppTheme.SurfaceBackColor;
                lblPropertyContext.ForeColor = AppTheme.TextMutedColor;
                splitContainer1.BackColor = AppTheme.CanvasBackColor;
                splitContainer2.BackColor = AppTheme.CanvasBackColor;
            }

            ApplyModernIcons();
            var statusColor = SystemInformation.HighContrast
                ? Color.Empty
                : AppTheme.TextMutedColor;
            foreach (ToolStripItem item in statusStrip1.Items)
                item.ForeColor = statusColor;
            splitContainer1.Invalidate();
            splitContainer2.Invalidate();
            lblModelPane.Invalidate();
            lblPropertyObject.Invalidate();
            lblPropertyContext.Invalidate();
            subTabsQueriesData?.Invalidate();
            subTabsModel?.Invalidate();
            subTabsFabric?.Invalidate();
        }

        internal int ToolbarIconSize => Math.Max(18, (int)Math.Round(18 * DeviceDpi / 96.0));

        private IconKind? lastSaveIconKind;
        private int lastSaveIconSize;
        private bool lastSaveIconDark;

        internal void UpdateSaveActionVisual(bool force = false)
        {
            if (IsDisposed || Disposing || actSave == null) return;

            var hasPending = UI?.Handler?.HasUnsavedChanges == true;
            var mode = UI?.File_SaveMode ?? default(ModelSourceType);
            IconKind kind;
            string baseTip;
            switch (mode)
            {
                case ModelSourceType.Database:
                    kind = hasPending ? IconKind.SaveToDBPending : IconKind.SaveToDB;
                    baseTip = "Saves the changes to the connected database (Ctrl+S)";
                    break;
                case ModelSourceType.Folder:
                    kind = hasPending ? IconKind.SaveFolderPending : IconKind.SaveFolder;
                    baseTip = "Saves the changes back to the currently loaded model folder structure (Ctrl+S)";
                    break;
                case ModelSourceType.TMDL:
                    kind = hasPending ? IconKind.SaveFolderPending : IconKind.SaveFolder;
                    baseTip = "Saves the changes back to the currently loaded TMDL folder structure (Ctrl+S)";
                    break;
                case ModelSourceType.Pbit:
                    kind = hasPending ? IconKind.SavePending : IconKind.Save;
                    baseTip = "Saves the changes back to the currently loaded Power BI Template (Ctrl+S)";
                    break;
                default:
                    kind = hasPending ? IconKind.SavePending : IconKind.Save;
                    baseTip = "Saves the changes back to the currently loaded .bim file (Ctrl+S)";
                    break;
            }

            var iconSize = ToolbarIconSize;
            var dark = AppTheme.IsDark;
            if (force || lastSaveIconKind != kind || lastSaveIconSize != iconSize || lastSaveIconDark != dark)
            {
                lastSaveIconKind = kind;
                lastSaveIconSize = iconSize;
                lastSaveIconDark = dark;
                actSave.Image = ModernIcons.Get(kind, iconSize);
                actSave.ToolTipText = hasPending ? baseTip + " • Unsaved changes pending" : baseTip;
            }

            if (btnReloadFromService != null)
            {
                var canReload = UI?.Handler?.IsConnected == true;
                btnReloadFromService.Enabled = canReload;
                btnReloadFromService.Image = ModernIcons.Get(IconKind.Refresh, iconSize);
            }

            if (btnPendingChanges != null)
            {
                var draftCount = UI?.UnappliedExpressionTabCount ?? 0;
                var hasAny = hasPending || draftCount > 0;
                btnPendingChanges.Enabled = UI?.Handler != null;
                btnPendingChanges.Image = ModernIcons.Get(hasAny ? IconKind.PendingChangesActive : IconKind.PendingChanges, iconSize);
                if (!hasAny)
                {
                    btnPendingChanges.Text = "Changes";
                    btnPendingChanges.ToolTipText = "Pending changes (none)";
                }
                else
                {
                    var count = hasPending ? UI.Handler.UndoManager.GetPendingChanges().Count : 0;
                    var total = count + draftCount;
                    btnPendingChanges.Text = total > 0 ? $"Changes ({total:N0})" : "Changes";
                    var parts = new List<string>();
                    if (count > 0) parts.Add($"{count:N0} accepted");
                    if (draftCount > 0) parts.Add($"{draftCount:N0} draft{(draftCount == 1 ? "" : "s")}");
                    btnPendingChanges.ToolTipText = $"View pending changes ({string.Join(", ", parts)})";
                }
            }
        }

        private void InitPendingChangesButton()
        {
            btnReloadFromService = new ToolStripButton
            {
                Name = "btnReloadFromService",
                Text = "Reload",
                AutoToolTip = false,
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                ToolTipText = "Reload semantic model metadata from service",
                Enabled = false,
                Margin = btnConnect.Margin,
                Padding = btnConnect.Padding,
                ImageScaling = btnConnect.ImageScaling
            };
            btnReloadFromService.Click += async (sender, args) =>
            {
                if (UI == null) return;
                await UI.Database_ReloadFromServiceAsync();
                UpdateSaveActionVisual(force: true);
            };

            var connectIdx = toolStrip2.Items.IndexOf(btnConnect);
            if (connectIdx >= 0)
                toolStrip2.Items.Insert(connectIdx + 1, btnReloadFromService);
            else
                toolStrip2.Items.Add(btnReloadFromService);

            btnPendingChanges = new ToolStripButton
            {
                Name = "btnPendingChanges",
                Text = "Changes",
                AutoToolTip = false,
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                ToolTipText = "Pending changes (none)",
                Enabled = false,
                Margin = btnSave.Margin,
                Padding = btnSave.Padding,
                ImageScaling = btnSave.ImageScaling
            };
            btnPendingChanges.Click += (sender, args) =>
            {
                if (UI?.Handler == null) return;
                using (var dlg = new PendingChangesDialog(UI.Handler, UI.GetUnappliedExpressionDrafts()))
                {
                    dlg.ShowDialog(this);
                }
                UpdateSaveActionVisual(force: true);
            };

            var saveIdx = toolStrip2.Items.IndexOf(btnSave);
            if (saveIdx >= 0)
                toolStrip2.Items.Insert(saveIdx + 1, btnPendingChanges);
            else
                toolStrip2.Items.Add(btnPendingChanges);
        }

        private void InitModelLoadingStatusControls()
        {
            btnCancelModelLoad = new ToolStripButton
            {
                Name = "btnCancelModelLoad",
                Text = "Cancel",
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                Visible = false
            };
            btnCancelModelLoad.Click += (s, e) =>
            {
                btnCancelModelLoad.Enabled = false;
                lblStatus.Text = "Cancelling…";
                cancelModelLoadAction?.Invoke();
            };

            var statusIdx = statusStrip1.Items.IndexOf(lblStatus);
            if (statusIdx >= 0)
                statusStrip1.Items.Insert(statusIdx + 1, btnCancelModelLoad);
            else
                statusStrip1.Items.Add(btnCancelModelLoad);
        }

        internal void BeginModelLoading(string statusText, System.Action onCancel)
        {
            if (IsDisposed) return;
            cancelModelLoadAction = onCancel;
            lblStatus.Text = statusText;
            if (btnCancelModelLoad != null)
            {
                btnCancelModelLoad.Enabled = onCancel != null;
                btnCancelModelLoad.Visible = onCancel != null;
            }
        }

        internal void UpdateModelLoadingStatus(string statusText)
        {
            if (IsDisposed) return;
            lblStatus.Text = statusText;
        }

        internal void EndModelLoading()
        {
            if (IsDisposed) return;
            cancelModelLoadAction = null;
            if (btnCancelModelLoad != null) btnCancelModelLoad.Visible = false;
        }

        private void OnModelLoadedResetTabs()
        {
            pendingModelResetTabs.Clear();
            pendingModelResetTabs.Add(pgPivot);
            pendingModelResetTabs.Add(pgModelDiagram);
            pendingModelResetTabs.Add(pgLineage);
            pendingModelResetTabs.Add(pgDaxScript);
            pendingModelResetTabs.Add(pgExploreData);

            // Reset only the currently active tab right away; defer inactive tabs until activated.
            ApplyPendingTabReset(GetActiveWorkspaceTab());
        }

        internal void NotifyModelRefreshed()
        {
            pendingModelResetTabs.Add(pgPivot);
            pendingModelResetTabs.Add(pgModelDiagram);
            pendingModelResetTabs.Add(pgLineage);
            ApplyPendingTabReset(GetActiveWorkspaceTab());
            if (GetActiveWorkspaceTab() == pgModelOverview)
                modelOverview.OnTabActivated();
        }

        private static ThemedTabControl CreateSubTabControl()
        {
            var tabs = new ThemedTabControl { Dock = DockStyle.Fill };
            tabs.UseSubTabStyle();
            return tabs;
        }

        private TabPage GetActiveWorkspaceTab()
        {
            var top = tabCodeEditors.SelectedTab;
            if (top == pgGroupQueriesData) return subTabsQueriesData.SelectedTab;
            if (top == pgGroupModel) return subTabsModel.SelectedTab;
            if (top == pgGroupFabric) return subTabsFabric.SelectedTab;
            return top;
        }

        private void SelectWorkspaceTab(TabPage page)
        {
            if (page == null) return;
            if (subTabsQueriesData.TabPages.Contains(page))
            {
                workspaceTabs.EnsureVisibleAndSelect(pgGroupQueriesData);
                subTabsQueriesData.SelectedTab = page;
            }
            else if (subTabsModel.TabPages.Contains(page))
            {
                workspaceTabs.EnsureVisibleAndSelect(pgGroupModel);
                subTabsModel.SelectedTab = page;
            }
            else if (subTabsFabric.TabPages.Contains(page))
            {
                workspaceTabs.EnsureVisibleAndSelect(pgGroupFabric);
                subTabsFabric.SelectedTab = page;
            }
            else
            {
                workspaceTabs.EnsureVisibleAndSelect(page);
            }
        }

        private void OnActiveWorkspaceTabChanged()
        {
            var active = GetActiveWorkspaceTab();
            ApplyPendingTabReset(active);
            if (active == pgRefreshHistory)
                refreshHistory.OnTabActivated();
            else if (active == pgModelOverview)
                modelOverview.OnTabActivated();
            else if (active == pgObjectCompare)
                objectCompare.OnTabActivated();
        }

        private void ApplyPendingTabReset(TabPage tab)
        {
            if (tab == null || !pendingModelResetTabs.Remove(tab)) return;
            if (tab == pgPivot) pivotView.ResetModel();
            else if (tab == pgModelDiagram) modelDiagram.ResetModel();
            else if (tab == pgLineage) lineageView.ResetModel();
            else if (tab == pgDaxScript) daxQueryTabs.ClearResults();
            else if (tab == pgExploreData) exploreDataTabs.ClearResults();
        }

        private void ApplyModernIcons()
        {
            var iconSize = ToolbarIconSize;
            foreach (var strip in new ToolStrip[] { toolStrip2, toolModelSearch, toolStrip3, toolStrip4, toolPropertiesPane })
                strip.ImageScalingSize = new Size(iconSize, iconSize);

            actOpenFile.Image = ModernIcons.Get(IconKind.OpenFile, iconSize);
            actOpenDB.Image = ModernIcons.Get(IconKind.OpenDatabase, iconSize);
            UpdateSaveActionVisual(force: true);
            actDeploy.Image = ModernIcons.Get(IconKind.Deploy, iconSize);
            actDelete.Image = ModernIcons.Get(IconKind.Delete, iconSize);
            actUndo.Image = ModernIcons.Get(IconKind.Undo, iconSize);
            actRedo.Image = ModernIcons.Get(IconKind.Redo, iconSize);
            actExpressionAcceptEdit.Image = ModernIcons.Get(IconKind.Accept, iconSize);
            actExpressionCancelEdit.Image = ModernIcons.Get(IconKind.Cancel, iconSize);
            actGotoDef.Image = ModernIcons.Get(IconKind.GoToDef, iconSize);
            actFind.Image = ModernIcons.Get(IconKind.Find, iconSize);
            actReplace.Image = ModernIcons.Get(IconKind.Replace, iconSize);
            actComment.Image = ModernIcons.Get(IconKind.Comment, iconSize);
            actUncomment.Image = ModernIcons.Get(IconKind.Uncomment, iconSize);
            actBack.Image = ModernIcons.Get(IconKind.Back, iconSize);
            actForward.Image = ModernIcons.Get(IconKind.Forward, iconSize);
            actExecuteScript.Image = ModernIcons.Get(IconKind.Run, iconSize);
            actSaveMacro.Image = ModernIcons.Get(IconKind.Add, iconSize);
            actOpenScript.Image = ModernIcons.Get(IconKind.OpenFile, iconSize);
            actSaveScript.Image = ModernIcons.Get(IconKind.Save, iconSize);
            actToggleFilter.Image = ModernIcons.Get(IconKind.Filter, iconSize);
            actSearchFlat.Image = ModernIcons.Get(IconKind.FlatList, iconSize);
            actSearchParent.Image = ModernIcons.Get(IconKind.SearchParent, iconSize);
            actSearchChild.Image = ModernIcons.Get(IconKind.SearchChild, iconSize);
            actExpandAll.Image = ModernIcons.Get(IconKind.ExpandAll, iconSize);
            actCollapseAll.Image = ModernIcons.Get(IconKind.CollapseAll, iconSize);
            actToggleOrderByName.Image = ModernIcons.Get(IconKind.SortAlpha, iconSize);
            actToggleHidden.Image = ModernIcons.Get(IconKind.Hidden, iconSize);
            actToggleDisplayFolders.Image = ModernIcons.Get(IconKind.FolderOpen, iconSize);
            actToggleMeasures.Image = ModernIcons.Get(IconKind.Measure, iconSize);
            actToggleColumns.Image = ModernIcons.Get(IconKind.Column, iconSize);
            actToggleHierarchies.Image = ModernIcons.Get(IconKind.Hierarchy, iconSize);
            actToggleAllObjectTypes.Image = ModernIcons.Get(IconKind.AllObjectTypes, iconSize);
            actToggleInfoColumns.Image = ModernIcons.Get(IconKind.InfoColumns, iconSize);
            actTogglePartitions.Image = ModernIcons.Get(IconKind.Partition, iconSize);
            actToggleCalendars.Image = ModernIcons.Get(IconKind.Calendar, iconSize);
            actCut.Image = ModernIcons.Get(IconKind.Cut, iconSize);
            actCopy.Image = ModernIcons.Get(IconKind.Copy, iconSize);
            actPaste.Image = ModernIcons.Get(IconKind.Paste, iconSize);
            actOpenBPA.Image = ModernIcons.Get(IconKind.Bpa, iconSize);

            btnFormatDAX.Image = ModernIcons.Get(IconKind.FormatDax, iconSize);
            formatDAXToolStripMenuItem.Image = ModernIcons.Get(IconKind.FormatDax, iconSize);
            btnUndoErrors.Image = ModernIcons.Get(IconKind.Undo, iconSize);
            btnDeleteMacro.Image = ModernIcons.Get(IconKind.Delete, iconSize);
            btnPropertiesPane.Image = ModernIcons.Get(IconKind.InfoColumns, iconSize);
            if (btnSignIn != null) btnSignIn.Image = ModernIcons.Get(IconKind.User, iconSize);
            if (lblSignedInUser != null) lblSignedInUser.Image = ModernIcons.Get(IconKind.User, iconSize);
            if (btnSignOut != null) btnSignOut.Image = ModernIcons.Get(IconKind.SignOut, iconSize);
            if (btnUpdateAvailable != null)
            {
                btnUpdateAvailable.Image = ModernIcons.Get(IconKind.Update, iconSize);
                btnUpdateAvailable.ForeColor = AppTheme.SuccessTextColor;
            }

            tvModel.Invalidate();
        }

        private void ConfigurePowerBiSignIn()
        {
            var sepAuth = new ToolStripSeparator { Alignment = ToolStripItemAlignment.Right };
            btnSignOut = new ToolStripButton
            {
                Alignment = ToolStripItemAlignment.Right,
                DisplayStyle = ToolStripItemDisplayStyle.Image,
                ToolTipText = "Sign out",
                Visible = false
            };
            btnSignOut.Click += async (sender, args) => await SignOutPowerBiAsync();

            lblSignedInUser = new ToolStripLabel
            {
                Alignment = ToolStripItemAlignment.Right,
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
                Visible = false
            };

            btnSignIn = new ToolStripButton("Sign in")
            {
                Alignment = ToolStripItemAlignment.Right,
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
                ToolTipText = "Sign in to Power BI to browse workspaces and semantic models"
            };
            btnSignIn.Click += async (sender, args) => await SignInPowerBiAsync();

            btnUpdateAvailable = new ToolStripButton("Update available")
            {
                Alignment = ToolStripItemAlignment.Right,
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
                ToolTipText = "A new version of Tabular Editor Next is available. Click to download and install.",
                Visible = false
            };
            btnUpdateAvailable.Click += async (sender, args) => await HandleUpdateButtonClickAsync();

            toolStrip2.Items.Add(sepAuth);
            toolStrip2.Items.Add(btnSignOut);
            toolStrip2.Items.Add(lblSignedInUser);
            toolStrip2.Items.Add(btnSignIn);
            toolStrip2.Items.Add(btnUpdateAvailable);

            powerBiBrowser.Font = Font;
            splitContainer1.Panel1.Controls.Add(powerBiBrowser);
            splitContainer1.Panel1.Controls.SetChildIndex(powerBiBrowser, splitContainer1.Panel1.Controls.GetChildIndex(lblModelPane));
            powerBiBrowser.ModelSelected += (sender, selection) => OpenPowerBiSemanticModel(selection.Workspace, selection.Model);
        }

        private async System.Threading.Tasks.Task RestorePowerBiSessionAsync()
        {
            try
            {
                if (await System.Threading.Tasks.Task.Run(() => powerBiService.TryRestoreSessionAsync()))
                {
                    if (IsDisposed) return;
                    UpdatePowerBiAuthUI();
                    await powerBiBrowser.LoadWorkspacesAsync();
                }
            }
            catch
            {
            }
        }

        private async System.Threading.Tasks.Task CheckForUpdatesOnStartupAsync()
        {
            try
            {
                var result = await UpdateService.CheckAsync();
                if (IsDisposed || !IsHandleCreated) return;
                if (!result.UpdateAvailable(Preferences.Current.SkipPatchUpdates)) return;

                ReleaseUpdateInfo release = null;
                try
                {
                    release = await UpdateService.FetchLatestReleaseAsync();
                }
                catch
                {
                }
                if (IsDisposed || !IsHandleCreated) return;

                availableReleaseInfo = release;
                var label = !string.IsNullOrWhiteSpace(release?.VersionLabel)
                    ? $"Update v{release.VersionLabel}"
                    : "Update available";
                btnUpdateAvailable.Text = label;
                btnUpdateAvailable.ToolTipText = !string.IsNullOrWhiteSpace(release?.VersionLabel)
                    ? $"Tabular Editor Next {release.VersionLabel} is available. Click to download and install silently."
                    : "A new version of Tabular Editor Next is available. Click to download and install.";
                btnUpdateAvailable.Visible = true;
            }
            catch
            {
            }
        }

        private async System.Threading.Tasks.Task HandleUpdateButtonClickAsync()
        {
            if (isDownloadingUpdate) return;

            var isDownloaded = !string.IsNullOrEmpty(downloadedUpdatePath) && File.Exists(downloadedUpdatePath);

            try
            {
                if (availableReleaseInfo == null)
                    availableReleaseInfo = await UpdateService.FetchLatestReleaseAsync();
            }
            catch
            {
            }

            if (IsDisposed) return;

            using (var dlg = new TabularEditor.UI.Dialogs.UpdateChangelogDialog(availableReleaseInfo, alreadyDownloaded: isDownloaded))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Choice != TabularEditor.UI.Dialogs.UpdateDialogAction.Install)
                    return;
            }

            if (isDownloaded)
            {
                ApplyDownloadedUpdateAndRestart();
                return;
            }

            isDownloadingUpdate = true;
            btnUpdateAvailable.Enabled = false;
            btnUpdateAvailable.Text = "Downloading update…";
            try
            {
                if (availableReleaseInfo == null || !availableReleaseInfo.HasDownloadablePackage)
                {
                    var open = AppMessageBox.Show(this,
                        "Could not locate an automatic installer package for the latest release. Open the download page instead?",
                        "Update Tabular Editor Next", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (open == DialogResult.Yes) UpdateService.OpenDownloadPage();
                    return;
                }

                var progress = new Progress<int>(pct =>
                {
                    if (!IsDisposed && btnUpdateAvailable != null)
                        btnUpdateAvailable.Text = $"Downloading… {pct}%";
                });

                var (pkgPath, isMsi) = await UpdateService.DownloadUpdateAsync(availableReleaseInfo, progress);
                if (IsDisposed) return;

                downloadedUpdatePath = pkgPath;
                downloadedUpdateIsMsi = isMsi;

                var verText = !string.IsNullOrWhiteSpace(availableReleaseInfo.VersionLabel)
                    ? $"v{availableReleaseInfo.VersionLabel}"
                    : "The new version";

                btnUpdateAvailable.Text = "Restart to Update";
                btnUpdateAvailable.ToolTipText = $"Tabular Editor Next {verText} is ready. Click to view changelog or restart and install.";
                btnUpdateAvailable.Enabled = true;

                var restart = AppMessageBox.Show(this,
                    $"Tabular Editor Next {verText} has been downloaded.\n\nThe update will be installed silently and take effect after restarting the app. Restart now?",
                    "Update Ready", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (restart == DialogResult.Yes)
                {
                    ApplyDownloadedUpdateAndRestart();
                }
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                var label = !string.IsNullOrWhiteSpace(availableReleaseInfo?.VersionLabel)
                    ? $"Update v{availableReleaseInfo.VersionLabel}"
                    : "Update available";
                btnUpdateAvailable.Text = label;
                btnUpdateAvailable.Enabled = true;
                var open = AppMessageBox.Show(this,
                    $"Could not download the update automatically:\n\n{ex.Message}\n\nWould you like to open the GitHub releases page instead?",
                    "Update Failed", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (open == DialogResult.Yes) UpdateService.OpenDownloadPage();
            }
            finally
            {
                isDownloadingUpdate = false;
                if (!IsDisposed && btnUpdateAvailable != null)
                    btnUpdateAvailable.Enabled = true;
            }
        }

        private void ApplyDownloadedUpdateAndRestart()
        {
            if (string.IsNullOrEmpty(downloadedUpdatePath) || !File.Exists(downloadedUpdatePath)) return;

            if (UI.CancelDiscardingExpressionDrafts()) return;
            if (UI.Handler != null && UI.Handler.HasUnsavedChanges)
            {
                var res = AppMessageBox.Show(this,
                    "You have unsaved changes in the current model. Restart and install the update anyway (unsaved changes will be lost)?",
                    "Unsaved changes in the model", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (res != DialogResult.Yes) return;
            }

            try
            {
                UpdateService.LaunchSilentUpdater(downloadedUpdatePath, downloadedUpdateIsMsi);
                bypassCloseConfirmForUpdate = true;
                Application.Exit();
            }
            catch (Exception ex)
            {
                bypassCloseConfirmForUpdate = false;
                AppMessageBox.Show(this, "Could not launch the silent updater:\n\n" + ex.Message,
                    "Update Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async System.Threading.Tasks.Task SignInPowerBiAsync()
        {
            btnSignIn.Enabled = false;
            try
            {
                if (await powerBiService.SignInAsync())
                {
                    if (IsDisposed) return;
                    UpdatePowerBiAuthUI();
                    await powerBiBrowser.LoadWorkspacesAsync();
                }
            }
            catch (Microsoft.Identity.Client.MsalClientException ex) when (ex.ErrorCode == Microsoft.Identity.Client.MsalError.AuthenticationCanceledError)
            {
            }
            catch (Exception ex)
            {
                AppMessageBox.Show(this, ex.Message, "Sign in failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed) btnSignIn.Enabled = true;
            }
        }

        private async System.Threading.Tasks.Task SignOutPowerBiAsync()
        {
            btnSignOut.Enabled = false;
            try
            {
                await powerBiService.SignOutAsync();
                if (IsDisposed) return;
                powerBiBrowser.Reset();
                UpdatePowerBiAuthUI();
            }
            catch (Exception ex)
            {
                AppMessageBox.Show(this, ex.Message, "Sign out failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed) btnSignOut.Enabled = true;
            }
        }

        private void UpdatePowerBiAuthUI()
        {
            var signedIn = powerBiService.IsSignedIn;
            btnSignIn.Visible = !signedIn;
            lblSignedInUser.Visible = signedIn;
            btnSignOut.Visible = signedIn;
            powerBiBrowser.Visible = signedIn;

            if (signedIn)
            {
                lblSignedInUser.Text = powerBiService.DisplayName ?? powerBiService.Username ?? "Signed in";
                lblSignedInUser.ToolTipText = powerBiService.Username ?? lblSignedInUser.Text;
                btnSignOut.ToolTipText = string.IsNullOrWhiteSpace(powerBiService.Username)
                    ? "Sign out"
                    : $"Sign out ({powerBiService.Username})";
            }

            var activeTab = GetActiveWorkspaceTab();
            refreshHistory?.OnPowerBiAuthChanged(activeTab == pgRefreshHistory);
            modelOverview?.OnPowerBiAuthChanged(activeTab == pgModelOverview);
            objectCompare?.OnPowerBiAuthChanged(activeTab == pgObjectCompare);
        }

        private void SyncRefreshHistoryModel()
        {
            var activeTab = GetActiveWorkspaceTab();
            var loadRefreshNow = activeTab == pgRefreshHistory;
            var loadOverviewNow = activeTab == pgModelOverview;
            if (pendingPowerBiModel.HasValue &&
                UI.Handler?.IsConnected == true &&
                string.Equals(UI.Handler.Database?.Name, pendingPowerBiModel.Value.Model.Name, StringComparison.OrdinalIgnoreCase))
            {
                refreshHistory.SetModelContext(
                    pendingPowerBiModel.Value.Workspace,
                    pendingPowerBiModel.Value.Model,
                    UI.Handler,
                    loadRefreshNow);
                modelOverview.SetModelContext(
                    pendingPowerBiModel.Value.Workspace,
                    pendingPowerBiModel.Value.Model,
                    UI.Handler,
                    loadOverviewNow);
                objectCompare.SetCurrentModelContext(
                    pendingPowerBiModel.Value.Workspace,
                    pendingPowerBiModel.Value.Model);
            }
            else if (UI.Handler?.Model != null)
            {
                powerBiBrowser?.ClearSelectedModel();
                refreshHistory.SetModelContextFromHandler(UI.Handler, loadRefreshNow);
                modelOverview.SetModelContextFromHandler(UI.Handler, loadOverviewNow);
                objectCompare.SetCurrentModelContextFromHandler(UI.Handler);
            }
            else
            {
                powerBiBrowser?.ClearSelectedModel();
                refreshHistory.ClearModelContext();
                modelOverview.ClearModelContext();
                objectCompare.SetCurrentModelContext(null, null);
            }
        }

        private async void OpenPowerBiSemanticModel(PowerBiWorkspaceItem workspace, PowerBiSemanticModelItem model)
        {
            if (workspace == null || model == null) return;

            var endpoint = PowerBiWorkspaceService.BuildXmlaEndpoint(workspace.Name);
            pendingPowerBiModel = (workspace, model);
            powerBiBrowser.Enabled = false;
            try
            {
                await UI.Database_ConnectXmlaAsync(
                    endpoint,
                    model.Name,
                    () => powerBiService.AcquireAnalysisServicesToken(),
                    async () =>
                    {
                        try
                        {
                            await SignOutPowerBiAsync();
                            await SignInPowerBiAsync();
                            return powerBiService.IsSignedIn;
                        }
                        catch
                        {
                            return false;
                        }
                    });
            }
            finally
            {
                pendingPowerBiModel = null;
                if (!powerBiBrowser.IsDisposed)
                    powerBiBrowser.Enabled = true;
            }
        }

        internal void SelectExpressionEditorTab() => SelectWorkspaceTab(pgExpressionEditor);

        internal void ShowLineage(ITabularNamedObject target)
        {
            if (target == null || target.IsRemoved) return;
            SelectWorkspaceTab(pgLineage);
            lineageView.ShowLineage(target);
        }

        internal void ShowTableInModelDiagram(Table table)
        {
            if (table == null || table.IsRemoved) return;
            SelectWorkspaceTab(pgModelDiagram);
            ApplyPendingTabReset(pgModelDiagram);
            modelDiagram.OpenLayoutForTable(table);
        }

        internal void ShowRelationshipInModelDiagram(SingleColumnRelationship relationship)
        {
            if (relationship == null || relationship.IsRemoved) return;
            SelectWorkspaceTab(pgModelDiagram);
            ApplyPendingTabReset(pgModelDiagram);
            modelDiagram.OpenLayoutForRelationship(relationship);
        }

        internal void DefineInDaxQuery(string definition)
        {
            SelectWorkspaceTab(pgDaxScript);
            daxQueryTabs.InsertDefinition(definition);
        }

        internal void PreviewTableData(Table table)
        {
            if (UI.Handler?.IsConnected != true || table.IsRemoved) return;
            SelectWorkspaceTab(pgExploreData);
            _ = exploreDataTabs.OpenPreviewAsync(table);
        }

        internal void RefreshModelData(TabularNamedObject target, RefreshType mode) =>
            RefreshModelData(new[] { target }, mode, "Manual");

        internal void RefreshModelData(TabularNamedObject[] targets, RefreshType mode, string origin)
        {
            var handler = UI.Handler;
            if (handler?.IsConnected != true || targets.Length == 0 || targets.Any(target => target.IsRemoved)) return;
            var model = handler.Database.Name;
            var targetNames = targets.Select(target => target is Model ? "Entire model"
                : target is Partition partition ? $"Partition: {partition.Table.Name} / {partition.Name}"
                : $"Table: {target.Name}").ToArray();
            if (mode == RefreshType.ClearValues &&
                AppMessageBox.Show(this, $"Clear the data for {string.Join(", ", targetNames)} in “{model}” and its dependents?",
                    "Clear Values", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            string connection;
            string command;
            try
            {
                connection = handler.GetQueryConnectionString(model);
                command = TOMWrapper.Utils.Scripter.ScriptRefresh(targets, mode);
            }
            catch (Exception error)
            {
                AppMessageBox.Show(this, error.Message, "Could not start refresh", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var tokenProvider = handler.AccessTokenProvider;
            SelectWorkspaceTab(pgRefreshHistory);
            _ = refreshHistory.RunAsync(model, targetNames, mode, origin, command,
                () => TOMWrapper.Database.ExecuteRefresh(connection, command, tokenProvider));
        }

        private void StyleWorkspace()
        {
            var workspaceFont = CreateWorkspaceFont("Segoe UI Variable Text", "Segoe UI", 9.25f);
            var paneTitleFont = new Font(workspaceFont, FontStyle.Bold);
            var codeFont = CreateWorkspaceFont("Cascadia Code", "Consolas", 9.5f);
            Font = workspaceFont;
            tvModel.Font = workspaceFont;
            txtExpression.Font = codeFont;
            txtAdvanced.Font = codeFont;
            ArrangeWorkspaceToolbars();

            var renderer = AppTheme.LightWorkspaceRenderer;
            foreach (var strip in new ToolStrip[] { menuStrip1, toolStrip2, toolModelSearch, toolStrip3, toolStrip4, toolPropertiesPane, statusStrip1 })
            {
                strip.Renderer = renderer;
                strip.Font = workspaceFont;
            }

            var scale = DeviceDpi / 96.0;
            menuStrip1.Padding = new Padding(8, 3, 8, 3);
            statusStrip1.Padding = new Padding(10, 3, 10, 3);
            foreach (var label in statusStrip1.Items.OfType<ToolStripStatusLabel>())
                label.BorderSides = ToolStripStatusLabelBorderSides.None;

            lblModelPane.Text = "Model Explorer";
            lblModelPane.Font = paneTitleFont;
            lblModelPane.Height = (int)Math.Round(AppTheme.TopTabBarHeight * scale);
            lblModelPane.Padding = new Padding(12, 0, 8, 0);
            lblModelPane.Paint += PaintBottomDivider;

            toolPropertiesPane.AutoSize = false;
            toolPropertiesPane.Height = (int)Math.Round(AppTheme.TopTabBarHeight * scale);
            toolPropertiesPane.Padding = new Padding(10, 3, 10, 3);
            tabCodeEditors.HandleCreated += (sender, args) => SyncPaneHeaderHeights();
            tabCodeEditors.Layout += (sender, args) => SyncPaneHeaderHeights();

            lblPropertiesPane.Font = paneTitleFont;
            lblPropertyObject.Font = paneTitleFont;
            lblPropertyObject.Height = (int)Math.Round(30 * scale);
            lblPropertyObject.Padding = new Padding(12, 7, 12, 1);
            lblPropertyContext.Height = (int)Math.Round(24 * scale);
            lblPropertyContext.Padding = new Padding(12, 0, 12, 6);
            lblPropertyContext.Paint += PaintBottomDivider;

            Disposed += (sender, args) =>
            {
                paneTitleFont.Dispose();
                codeFont.Dispose();
                workspaceFont.Dispose();
            };

            tvModel.BorderStyle = BorderStyle.None;
            tvModel.RowHeight = Math.Max(tvModel.RowHeight, (int)Math.Round(AppTheme.RowHeight * scale));
            lblModelPane.BackColor = AppTheme.SubtleBackColor;
            StyleSplitter(splitContainer1);
            StyleSplitter(splitContainer2);
            txtExpression.BorderStyle = BorderStyle.None;
            txtAdvanced.BorderStyle = BorderStyle.None;
            EditorWordWrap.Attach(txtExpression);
            EditorWordWrap.Attach(txtAdvanced);
            EditorColorPicker.Attach(txtExpression);
        }

        private void SyncPaneHeaderHeights()
        {
            if (!(tabCodeEditors is ThemedTabControl tabs) || !tabs.IsHandleCreated || tabs.TabCount == 0) return;
            var height = tabs.TabStripHeight;
            if (height <= 0) return;
            if (lblModelPane.Height != height) lblModelPane.Height = height;
            if (toolPropertiesPane.Height != height) toolPropertiesPane.Height = height;
        }

        private static void PaintBottomDivider(object sender, PaintEventArgs e)
        {
            var control = (Control)sender;
            using (var pen = new Pen(AppTheme.DividerColor))
                e.Graphics.DrawLine(pen, 0, control.Height - 1, control.Width - 1, control.Height - 1);
        }

        private static void StyleSplitter(SplitContainer splitter)
        {
            splitter.SplitterWidth = 3;
            splitter.BackColor = AppTheme.CanvasBackColor;
            splitter.Paint += (sender, e) =>
            {
                var sc = (SplitContainer)sender;
                var rect = sc.SplitterRectangle;
                var bgColor = SystemInformation.HighContrast
                    ? SystemColors.Control
                    : AppTheme.SurfaceBackColor;
                using (var bg = new SolidBrush(bgColor))
                    e.Graphics.FillRectangle(bg, rect);
                using (var pen = new Pen(AppTheme.DividerColor))
                {
                    if (sc.Orientation == Orientation.Vertical)
                    {
                        var x = rect.Left + rect.Width / 2;
                        e.Graphics.DrawLine(pen, x, rect.Top, x, rect.Bottom - 1);
                    }
                    else
                    {
                        var y = rect.Top + rect.Height / 2;
                        e.Graphics.DrawLine(pen, rect.Left, y, rect.Right - 1, y);
                    }
                }
            };
        }

        private void ArrangeWorkspaceToolbars()
        {
            var resultsGroup = GroupCommands(toolModelSearch, "Results", toolStripButton5, toolStripButton4, toolStripButton7);
            searchAllMenuItem = new ToolStripMenuItem("All items")
            {
                CheckOnClick = false,
                ToolTipText = "Search tables, folders, measures, columns, and all other objects in hierarchy"
            };
            searchAllMenuItem.Click += (s, args) => ApplySearchResultOption(SearchResultOption.All);
            resultsGroup.DropDownItems.Insert(0, searchAllMenuItem);
            resultsGroup.DropDownItems.Add(new ToolStripSeparator());
            searchFuzzyMenuItem = new ToolStripMenuItem("Fuzzy search")
            {
                CheckOnClick = true,
                Checked = Preferences.Current.View_FuzzySearch,
                ToolTipText = "Match words in order, ignoring accents and intermediate characters (like Pivot Table search)"
            };
            searchFuzzyMenuItem.CheckedChanged += (s, args) =>
            {
                Preferences.Current.View_FuzzySearch = searchFuzzyMenuItem.Checked;
                Preferences.Current.Save();
                UI?.SetFuzzySearch(searchFuzzyMenuItem.Checked);
            };
            resultsGroup.DropDownItems.Add(searchFuzzyMenuItem);
            resultsGroup.DropDownItems.Add(new ToolStripSeparator());

            var searchScopes = new (string Label, SearchScope Flag)[]
            {
                ("Data Sources", SearchScope.DataSources),
                ("Functions", SearchScope.Functions),
                ("Perspectives", SearchScope.Perspectives),
                ("Relationships", SearchScope.Relationships),
                ("Roles", SearchScope.Roles),
                ("Shared Expressions", SearchScope.SharedExpressions),
                ("Tables", SearchScope.Tables),
                ("Translations", SearchScope.Translations)
            };
            foreach (var scope in searchScopes)
            {
                var scopeFlag = scope.Flag;
                var scopeItem = new ToolStripMenuItem(scope.Label)
                {
                    CheckOnClick = true,
                    Checked = Preferences.Current.View_SearchScope.HasFlag(scopeFlag)
                };
                scopeItem.CheckedChanged += (s, args) =>
                {
                    if (scopeItem.Checked)
                        Preferences.Current.View_SearchScope |= scopeFlag;
                    else
                        Preferences.Current.View_SearchScope &= ~scopeFlag;
                    Preferences.Current.Save();
                    UI?.SetSearchScope(Preferences.Current.View_SearchScope);
                };
                resultsGroup.DropDownItems.Add(scopeItem);
            }

            resultsGroup.DropDown.Closing += (s, args) =>
            {
                if (args.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
                {
                    var clicked = resultsGroup.DropDown.GetItemAt(resultsGroup.DropDown.PointToClient(Cursor.Position));
                    if (clicked is ToolStripMenuItem mi && mi.CheckOnClick)
                        args.Cancel = true;
                }
            };
            GroupCommands(toolStrip3, "Edit", btnFind, btnReplace, toolStripButton1, toolStripButton2);
            GroupCommands(toolStrip4, "Edit", toolStripButton11, toolStripButton12, toolStripButton13, toolStripButton14);

            var zoomMenu = new ToolStripMenuItem("Script zoom");
            zoomMenu.DropDownItems.Add(toolStripComboBox1);
            viewToolStripMenuItem.DropDownItems.Insert(1, zoomMenu);
            var wordWrapMenu = new ToolStripMenuItem("Word Wrap", null, (sender, args) => EditorWordWrap.Toggle())
            {
                ShortcutKeyDisplayString = "Alt+Z"
            };
            EditorWordWrap.Changed += (sender, args) => wordWrapMenu.Checked = EditorWordWrap.Enabled;
            viewToolStripMenuItem.DropDownItems.Insert(2, wordWrapMenu);

            var saveAllMenu = new ToolStripMenuItem("Save all", null, (sender, args) => SaveAll())
            {
                ShortcutKeyDisplayString = "Ctrl+Shift+S",
                ToolTipText = "Applies all expression tabs to the model, then saves the model"
            };
            fileToolStripMenuItem.DropDownItems.Insert(
                fileToolStripMenuItem.DropDownItems.IndexOf(saveToolStripMenuItem) + 1, saveAllMenu);
            fileToolStripMenuItem.DropDownOpening += (sender, args) => saveAllMenu.Enabled = UI.Handler != null;

            var perspectiveMenu = new ToolStripMenuItem("Perspective");
            perspectiveMenu.DropDownItems.Add(cmbPerspective);
            var translationMenu = new ToolStripMenuItem("Translation");
            translationMenu.DropDownItems.Add(cmbTranslation);
            modelToolStripMenuItem.DropDownItems.Insert(0, perspectiveMenu);
            modelToolStripMenuItem.DropDownItems.Insert(1, translationMenu);
            modelToolStripMenuItem.DropDownItems.Insert(2, new ToolStripSeparator());

            cmbExpressionSelector.Width = (int)Math.Round(164 * DeviceDpi / 96.0);

            // Show clear icon + text labels on main, Expression Editor, and C# Script toolbars
            // so they match DAX Query, Pivot Table, Model Diagram, and other modern views.
            ConfigureLabeledToolButton(toolStripButton8, "Open");
            ConfigureLabeledToolButton(btnConnect, "Connect");
            ConfigureLabeledToolButton(btnSave, "Save");

            ConfigureLabeledToolButton(toolStripButton9, "Accept");
            ConfigureLabeledToolButton(toolStripButton10, "Cancel");
            ConfigureLabeledToolButton(btnFormatDAX, "Format DAX");
            ConfigureLabeledToolButton(toolStripButton15, "Go to Definition");

            ConfigureLabeledToolButton(btnOpenScript, "Open");
            ConfigureLabeledToolButton(btnSaveScript, "Save");
            ConfigureLabeledToolButton(btnRun, "Run");
            ConfigureLabeledToolButton(btnUndoErrors, "Undo on error");
            ConfigureLabeledToolButton(btnSaveMacro, "Save Macro");
            ConfigureLabeledToolButton(btnDeleteMacro, "Delete");

            btnPropertiesPane.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            btnPropertiesPane.TextImageRelation = TextImageRelation.ImageBeforeText;

            var gap = Math.Max(4, (int)Math.Round(4 * DeviceDpi / 96.0));
            foreach (var strip in new[] { toolStrip2, toolStrip3, toolStrip4 })
            {
                strip.Padding = new Padding(2 * gap + 2, gap, 2 * gap + 2, gap);
                foreach (ToolStripItem item in strip.Items)
                {
                    if (item is ToolStripSeparator)
                        item.Margin = new Padding(gap, 0, gap, 0);
                    else if (item is ToolStripButton || item is ToolStripDropDownItem)
                    {
                        item.Margin = new Padding(2, 1, 2, 1);
                        item.Padding = new Padding(gap + 2, 3, gap + 2, 3);
                    }
                }
            }
            toolModelSearch.Padding = new Padding(2 * gap + 2, gap, 2 * gap + 2, gap);
            tbApplyFilter.Padding = new Padding(gap + 2, 2, gap + 2, 2);
        }

        private static void ConfigureLabeledToolButton(ToolStripButton button, string label)
        {
            if (button == null) return;
            button.Text = label;
            button.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            button.TextImageRelation = TextImageRelation.ImageBeforeText;
        }

        private static ToolStripDropDownButton GroupCommands(ToolStrip strip, string label, params ToolStripButton[] buttons)
        {
            var menu = new ToolStripDropDownButton(label);
            var index = strip.Items.IndexOf(buttons[0]);
            strip.Items.Insert(index, menu);
            foreach (var button in buttons)
            {
                strip.Items.Remove(button);
                button.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
                button.Margin = Padding.Empty;
                menu.DropDownItems.Add(button);
            }

            // Collapse separators that no longer divide a pair of command groups.
            var separators = strip.Items.OfType<ToolStripSeparator>().ToArray();
            foreach (var separator in separators)
            {
                var position = strip.Items.IndexOf(separator);
                if (position == 0 || position == strip.Items.Count - 1 || strip.Items[position - 1] is ToolStripSeparator)
                    strip.Items.Remove(separator);
            }
            return menu;
        }

        internal static Font CreateWorkspaceFont(string preferred, string fallback, float size)
        {
            var font = new Font(preferred, size);
            if (string.Equals(font.Name, preferred, StringComparison.OrdinalIgnoreCase)) return font;

            font.Dispose();
            return new Font(fallback, size);
        }

        private void ConfigurePropertiesPane()
        {
            propertyGrid1.ToolbarVisible = false;
            propertyGrid1.ApplyTheme();
            lblPropertyObject.BackColor = AppTheme.SurfaceBackColor;
            lblPropertyContext.BackColor = AppTheme.SurfaceBackColor;
            if (!SystemInformation.HighContrast)
            {
                lblPropertyObject.ForeColor = AppTheme.TextPrimaryColor;
                lblPropertyContext.ForeColor = AppTheme.TextMutedColor;
            }
            Shown += (sender, args) => EnsureComfortablePropertiesPaneWidth();

            var grouped = new ToolStripMenuItem("Grouped");
            var alphabetical = new ToolStripMenuItem("Alphabetical");
            grouped.Click += (sender, args) => propertyGrid1.PropertySort = PropertySort.CategorizedAlphabetical;
            alphabetical.Click += (sender, args) => propertyGrid1.PropertySort = PropertySort.Alphabetical;
            btnPropertyOrder.DropDownItems.AddRange(new ToolStripItem[] { grouped, alphabetical });

            void UpdatePropertyOrder()
            {
                grouped.Checked = (propertyGrid1.PropertySort & PropertySort.Categorized) != 0;
                alphabetical.Checked = !grouped.Checked;
                btnPropertyOrder.Text = grouped.Checked ? "Grouped" : "A–Z";
            }

            ITabularNamedObject namedSelection = null;
            void UpdatePropertyContext()
            {
                var count = propertyGrid1.SelectedObjects.Length;
                lblPropertyObject.Text = count == 0 ? "Select a model object"
                    : count == 1 ? namedSelection?.Name ?? propertyGrid1.SelectedObject.ToString()
                    : $"{count} objects selected";
                var parent = (namedSelection as ITabularTableObject)?.Table;
                var type = namedSelection?.GetTypeName();
                lblPropertyContext.Text = parent == null ? type : $"{type} · {parent.Name}";
                lblPropertyContext.Visible = !string.IsNullOrEmpty(lblPropertyContext.Text);
                btnPropertyOrder.Enabled = count > 0;
            }

            void SelectedNameChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(ITabularNamedObject.Name)) UpdatePropertyContext();
            }

            propertyGrid1.SelectedObjectsChanged += (sender, args) =>
            {
                if (namedSelection != null) namedSelection.PropertyChanged -= SelectedNameChanged;
                namedSelection = propertyGrid1.SelectedObjects.Length == 1 ? propertyGrid1.SelectedObject as ITabularNamedObject : null;
                if (namedSelection != null) namedSelection.PropertyChanged += SelectedNameChanged;
                UpdatePropertyContext();
            };
            Disposed += (sender, args) =>
            {
                if (namedSelection != null) namedSelection.PropertyChanged -= SelectedNameChanged;
            };
            propertyGrid1.PropertySortChanged += (sender, args) => UpdatePropertyOrder();
            showPropertiesPane = !splitContainer2.Panel2Collapsed;
            UpdatePropertyContext();
            UpdatePropertyOrder();
            UpdatePropertiesPaneVisibility();
        }

        private void TogglePropertiesPane(object sender, EventArgs e)
        {
            showPropertiesPane = !showPropertiesPane;
            UpdatePropertiesPaneVisibility();
        }

        private void UpdatePropertiesPaneVisibility()
        {
            var show = showPropertiesPane;
            if (!show && splitContainer2.Panel2.ContainsFocus)
                tvModel.Focus();

            splitContainer2.Panel2Collapsed = !show;
            btnPropertiesPane.Available = menuPropertiesPane.Available = true;
            btnPropertiesPane.Checked = menuPropertiesPane.Checked = show;
        }

        private void EnsureComfortablePropertiesPaneWidth()
        {
            if (splitContainer2.Panel1Collapsed || splitContainer2.Panel2Collapsed) return;
            var desiredRight = (int)Math.Round(340 * DeviceDpi / 96.0);
            var minLeft = splitContainer2.Panel1MinSize + 200;
            if (splitContainer2.Width > desiredRight + minLeft && splitContainer2.Panel2.Width < desiredRight)
            {
                var targetDistance = splitContainer2.Width - desiredRight - splitContainer2.SplitterWidth;
                var maxDistance = splitContainer2.Width - splitContainer2.Panel2MinSize - splitContainer2.SplitterWidth;
                if (targetDistance >= splitContainer2.Panel1MinSize && targetDistance <= maxDistance)
                {
                    splitContainer2.SplitterDistance = targetDistance;
                }
            }
        }

        private void PopulateMacrosDropDown()
        {
            macroToolStripMenuItem.DropDownItems.Clear();
            try
            {
                macros = ScriptEngine.GetMacrosJson();
                if (macros?.Actions != null)
                {
                    foreach (var action in macros.Actions)
                    {
                        var item = macroToolStripMenuItem.DropDownItems.Add(action.Name);
                        item.ToolTipText = action.Tooltip;
                        item.AutoToolTip = true;
                        item.Tag = action;
                        item.Click += (s, e) =>
                        {
                            var clickAction = CurrentMacro = (MacroJson)(s as ToolStripItem).Tag;
                            txtAdvanced.Text = clickAction.Execute;
                        };
                    }
                }
            }
            catch { }

            if (macros == null || macros.Actions.Length == 0)
            {
                var item = macroToolStripMenuItem.DropDownItems.Add("(No macros)");
                item.Enabled = false;
            }
        }

        MacrosJson macros = null;

        /// <summary>
        /// Instantiates the UIController, which will handle advanced UI interactions and host
        /// the TabularModelHandler from the TOMWrapper library.
        /// </summary>
        public void SetupUIController()
        {
            var elements = new UIElements()
            {
                FormMain = this,
                TreeView = tvModel,
                PropertyGrid = propertyGrid1,
                ExpressionEditor = txtExpression,
                ScriptEditor = txtAdvanced,
                ErrorLabel = lblErrors,
                StatusLabel = lblStatus,
                BpaLabel = lblBpaRules,
                StatusExLabel = lblScriptStatus,
                OpenBimDialog = dlgOpenFile,
                ModelMenu = modelToolStripMenuItem,
                PerspectiveSelector = cmbPerspective,
                TranslationSelector = cmbTranslation,
                ToolsMenu = toolsToolStripMenuItem,
                DynamicMenu = dynamicToolStripMenuItem,
                ExpressionSelector = cmbExpressionSelector
            };

            // The UIController class sets up all bindings and event handlers needed for UI
            // interaction, once we pass it a reference to the main UI elements. This is not
            // really a "loose coupling" between UI and model code, but it helps to keep the
            // code nicely separated.
            if (!Preferences.Current.View_SearchResultsAllDefaultApplied)
            {
                Preferences.Current.View_SearchResults = SearchResultOption.All;
                Preferences.Current.View_SearchResultsAllDefaultApplied = true;
                Preferences.Current.Save();
            }

            UI = new UIController(elements);
            UI.ModelLoaded += UI_ModelLoaded;

            actToggleInfoColumns.Checked = Preferences.Current.View_MetadataInformation;
            UI.SetInfoColumns(actToggleInfoColumns.Checked);
            actToggleDisplayFolders.Checked = Preferences.Current.View_DisplayFolders;
            actToggleHidden.Checked = Preferences.Current.View_HiddenObjects;
            actToggleMeasures.Checked = Preferences.Current.View_Measures;
            actToggleColumns.Checked = Preferences.Current.View_Columns;
            actToggleHierarchies.Checked = Preferences.Current.View_Hierarchies;
            actTogglePartitions.Checked = Preferences.Current.View_Partitions;
            actToggleCalendars.Checked = Preferences.Current.View_Calendars;
            actToggleAllObjectTypes.Checked = Preferences.Current.View_AllObjectTypes;
            actToggleOrderByName.Checked = !Preferences.Current.View_SortAlphabetically;

            if (searchAllMenuItem != null) searchAllMenuItem.Checked = Preferences.Current.View_SearchResults == SearchResultOption.All;
            actSearchChild.Checked = Preferences.Current.View_SearchResults == SearchResultOption.ByChild;
            actSearchParent.Checked = Preferences.Current.View_SearchResults == SearchResultOption.ByParent;
            actSearchFlat.Checked = Preferences.Current.View_SearchResults == SearchResultOption.Flat;
            UI.SetFilterMode((FilterMode)Preferences.Current.View_SearchResults);
            if (searchFuzzyMenuItem != null) searchFuzzyMenuItem.Checked = Preferences.Current.View_FuzzySearch;
            UI.SetFuzzySearch(Preferences.Current.View_FuzzySearch);

            // Assign column widths from preferences:
            foreach (var cp in Preferences.Current.View_ColumnPreferences)
            {
                var column = elements.TreeView.Columns.FirstOrDefault(c => c.Header == cp.Name);
                if(column != null) column.Width = cp.Width;
            } 

            actViewOptions_Execute(this, null);
        }

        private void UI_ModelLoaded(object sender, EventArgs e)
        {
            if (BPAForm != null && BPAForm.Visible) BPAForm.Hide();
        }

        // TODO: Handle below as actions
        private void actOpenFile_Execute(object sender, EventArgs e)
        {
            UI.File_Open();
        }

        private void btnConnect_Click(object sender, EventArgs e)
        {
            UI.Database_Connect();
        }

        public const string STR_DEFAULT_TRANSLATION = "(No translation)";
        public const string STR_DEFAULT_PERSPECTIVE = "(Model)";

        private void lblErrors_Click(object sender, EventArgs e)
        {
            if (UI.Handler?.Errors == null) return;
            var c = UI.Handler.Errors.Count;
            if (c == 0) return;
            TabularEditor.Scripting.ScriptHelper.OutputErrors(UI.Handler.Errors.OfType<TOMWrapper.TabularNamedObject>());
            // TODO: Show error information
            //MessageBox.Show((c > 25 ? c + " errors in total. Only 25 first errors shown:\n\n" : "") + string.Join("\n", UI.Handler.Errors.Select(t => t.Item1.Name + ": " + t.Item2).Take(25)), "Error messages returned from server", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void FormMain_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (bypassCloseConfirmForUpdate)
            {
                SaveWindowPlacement();
                return;
            }
            if (UI.CancelDiscardingExpressionDrafts())
            {
                e.Cancel = true;
                return;
            }
            if(UI.Handler != null && UI.Handler.HasUnsavedChanges)
            {
                if(UI.Handler.IsConnected)
                {
                    // Handle undeployed changes to connected model:
                    var res = AppMessageBox.Show(this, "You have made changes to the currently connected model, which have not yet been saved. Are you sure you want to quit?", "Unsaved changes in the model", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
                    if (res == DialogResult.Cancel) e.Cancel = true;
                } else
                {
                    // Handle unsaved changes to file:
                    var res = AppMessageBox.Show(this, "You have made changes to the currently loaded Model.bim file, which have not yet been saved. Are you sure you want to quit?", "Unsaved changes in the model", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
                    if (res == DialogResult.Cancel) e.Cancel = true;
                }
                if (e.Cancel) return;
            }

            SaveWindowPlacement();
            SaveTreeViewColumnPreferences();
        }

        private void SaveTreeViewColumnPreferences()
        {
            foreach (var column in tvModel.Columns)
            {
                // Persist column widths:
                var cp = Preferences.Current.View_ColumnPreferences.FirstOrDefault(c => c.Name == column.Header);
                if (cp == null)
                {
                    cp = new ColumnPreferences { Name = column.Header, Visible = true };
                    Preferences.Current.View_ColumnPreferences.Add(cp);
                }
                cp.Width = column.Width;
            }
            Preferences.Current.Save();
        }

        private void actViewOptions_Execute(object sender, EventArgs e)
        {
            UI.SetDisplayOptions(
                actToggleHidden.Checked,
                actToggleDisplayFolders.Checked,
                actToggleColumns.Checked,
                actToggleMeasures.Checked,
                actToggleHierarchies.Checked,
                actTogglePartitions.Checked,
                actToggleCalendars.Checked,
                actToggleAllObjectTypes.Checked,
                actToggleOrderByName.Checked,
                actToggleFilter.Checked ? txtFilter.Text : null
            );

            Preferences.Current.View_HiddenObjects = actToggleHidden.Checked;
            Preferences.Current.View_DisplayFolders = actToggleDisplayFolders.Checked;
            Preferences.Current.View_Columns = actToggleColumns.Checked;
            Preferences.Current.View_Measures = actToggleMeasures.Checked;
            Preferences.Current.View_Hierarchies = actToggleHierarchies.Checked;
            Preferences.Current.View_Partitions = actTogglePartitions.Checked;
            Preferences.Current.View_Calendars = actToggleCalendars.Checked;
            Preferences.Current.View_AllObjectTypes = actToggleAllObjectTypes.Checked;
            Preferences.Current.View_SortAlphabetically = !actToggleOrderByName.Checked;
            Preferences.Current.Save();
        }

        private void txtFilter_TextChanged(object sender, EventArgs e)
        {
            UI?.TreeModel?.ClearFilterPinnedObjects();
            if (string.IsNullOrEmpty(txtFilter.Text))
            {
                if (actToggleFilter.Checked)
                {
                    actToggleFilter.Checked = false;
                    actToggleFilter.DoExecute();
                }
                return;
            }
            // Only update filter results continuously when we're not in LINQ mode:
            if (!txtFilter.Text.StartsWith(":"))
            {
                actToggleFilter.Checked = true;
                actToggleFilter.DoExecute();
            }
        }

        /// <summary>
        /// Returns true only when there's an active Dynamic LINQ Filter
        /// </summary>
        private bool LinqMode => txtFilter.Text.StartsWith(":") && actToggleFilter.Checked;

        private void actExit_Execute(object sender, EventArgs e)
        {
            Application.Exit();
        }

        private void actCollapseExpand_Execute(object sender, EventArgs e)
        {
            if (sender == actCollapseAll) tvModel.CollapseAll();
            if (sender == actExpandAll) tvModel.ExpandAll();
            if (sender == actExpandFromHere) foreach (var n in tvModel.SelectedNodes) n.ExpandAll();
            if (sender == actCollapseFromHere) foreach (var n in tvModel.SelectedNodes) n.CollapseAll();
            if (tvModel.SelectedNode != null) tvModel.ScrollTo(tvModel.SelectedNode);
        }

        private void FormMain_Load(object sender, EventArgs e)
        {
            actTogglePartitions.Image = ModernIcons.Get(IconKind.Partition, ToolbarIconSize);
            actToggleCalendars.Image = ModernIcons.Get(IconKind.Calendar, ToolbarIconSize);

            // Populate list of recent files...
            PopulateRecentFilesList();
        }

        public void PopulateRecentFilesList()
        {
            recentFilesToolStripMenuItem.DropDown.Items.Clear();

            if (RecentFiles.Current.RecentHistory == null || RecentFiles.Current.RecentHistory.Count == 0)
            {
                recentFilesToolStripMenuItem.Enabled = false;
            }
            else
            {
                recentFilesToolStripMenuItem.DropDown.Items.AddRange(
                    (RecentFiles.Current.RecentHistory as IEnumerable<string>).Reverse().Take(10).Select(f =>
                        new ToolStripMenuItem(f, null, (s, ev) => {
                            if (UI.DiscardChangesCheck()) return;
                            if(File.Exists(f) || Directory.Exists(f))
                            {
                                UI.File_Open(f);
                            } else
                            {
                                AppMessageBox.Show(this, "This file seems to have been moved or deleted.", "Could not open file", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                var tsi = s as ToolStripMenuItem;
                                tsi.GetCurrentParent().Items.Remove(tsi);
                                RecentFiles.Current.RecentHistory.Remove(f);
                                RecentFiles.Save();
                                if (RecentFiles.Current.RecentHistory.Count == 0) recentFilesToolStripMenuItem.Enabled = false;
                            }
                        })).ToArray());
            }
        }

        private void txtFilter_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && !string.IsNullOrWhiteSpace(txtFilter.Text))
            {
                UI?.TreeModel?.ClearFilterPinnedObjects();
                actToggleFilter.Checked = true;
                actToggleFilter.DoExecute();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape && !string.IsNullOrEmpty(txtFilter.Text))
            {
                txtFilter.Text = string.Empty;
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void actExpressionAcceptEdit_Execute(object sender, EventArgs e)
        {
            UI.ExpressionEditor_AcceptEdit();
        }

        private void actExpressionCancelEdit_Execute(object sender, EventArgs e)
        {
            UI.ExpressionEditor_CancelEdit();
        }

        private void actExpressionAcceptEdit_UpdateEx(object sender, UpdateExEventArgs e)
        {
            e.Enabled = UI.ExpressionEditor_IsDirty;
        }

        private void actExpressionCancelEdit_UpdateEx(object sender, UpdateExEventArgs e)
        {
            e.Enabled = UI.ExpressionEditor_IsEditing;
        }

        private void actExpression_UpdateEx(object sender, UpdateExEventArgs e)
        {
            e.Enabled = UI.ExpressionEditor_IsDax;
        }

        private void actFind_Execute(object sender, EventArgs e)
        {
            var active = GetActiveWorkspaceTab();
            if (active == pgDaxScript)
            {
                daxQueryEditor.Find();
                return;
            }
            if (active == pgExpressionEditor)
                txtExpression.ShowFindDialog();
            else if (active == pgCSharpScript)
                txtAdvanced.ShowFindDialog();
        }

        private void actReplace_Execute(object sender, EventArgs e)
        {
            var active = GetActiveWorkspaceTab();
            if (active == pgDaxScript)
            {
                daxQueryEditor.Replace();
                return;
            }
            if (active == pgExpressionEditor)
            {
                UI.ExpressionEditor_BeginEdit();
                txtExpression.ShowReplaceDialog();
            }
            else if (active == pgCSharpScript)
            {
                txtAdvanced.ShowReplaceDialog();
            }
        }

        private void actExpressionFormatDAX_Execute(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(txtExpression.Text)) return;

            var newline = txtExpression.Text.StartsWith("\n") || txtExpression.Text.StartsWith("\r\n");
            try
            {
                var formatted = TextServices.LocalDaxFormatter.Format(
                    txtExpression.Text,
                    Preferences.Current.UseSemicolonsAsSeparators,
                    shortFormat: true,
                    skipSpaceAfterFunctionName: Preferences.Current.DaxFormatterSkipSpaceAfterFunctionName);
                if (string.IsNullOrWhiteSpace(formatted))
                {
                    lblStatus.Text = "Could not format DAX.";
                    return;
                }
                lblStatus.Text = "DAX formatted successfully";
                txtExpression.Text = (newline ? "\n" : "") + formatted;
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Could not format DAX (" + ex.Message + ").";
            }
        }

        private void actToggleInfoColumns_Execute(object sender, EventArgs e)
        {
            UI.SetInfoColumns(actToggleInfoColumns.Checked);
            Preferences.Current.View_MetadataInformation = actToggleInfoColumns.Checked;
            Preferences.Current.Save();
        }

        private void actToggleFilter_UpdateEx(object sender, UpdateExEventArgs e)
        {
            if (string.IsNullOrEmpty(txtFilter.Text))
            {
                actToggleFilter.Checked = false;
                e.Enabled = false;
            }
            else
            {
                e.Enabled = true;
            }
        }

        private void toolStripMenuItem9_Click(object sender, EventArgs e)
        {
            if (UI.Handler == null) return;
            var f = new ClipForm();
            f.txtCode.Text = UI.Handler.UndoManager.GetHistory();
            f.ShowDialog();
        }

        private void actExecuteScript_Execute(object sender, EventArgs e)
        {
            UI.ScriptEditor_ExecuteScript(btnUndoErrors.Checked);
        }

        private static bool HasEditorText(ScintillaCodeEditor editor) =>
            editor != null && editor.TextLength > 0;

        private void actExecuteScript_Update(object sender, UpdateExEventArgs e)
        {
            e.Enabled = !Policies.Instance.DisableCSharpScripts && HasEditorText(txtAdvanced);
        }

        public void FocusFilter()
        {
            txtFilter.Focus();
        }

        private void actSave_Execute(object sender, EventArgs e)
        {
            UI.Save();
        }

        private void actSaveAs_Execute(object sender, EventArgs e)
        {
            UI.File_SaveAs();
        }

        private void actDeploy_Execute(object sender, EventArgs e)
        {
            UI.Database_Deploy();
        }

        private void SaveMacro()
        {
            // TODO: Move this somewhere else
            using (var form = new SaveMacroForm())
            {   
                form.txtName.Text = CurrentMacro?.Name;
                form.txtTooltip.Text = CurrentMacro?.Tooltip;
                form.Context = CurrentMacro?.ValidContexts ?? UI.Selection.Context;
             
                var res = form.ShowDialog();

                if (res == DialogResult.OK)
                {
                    var act = new MacroJson();
                    act.Name = form.txtName.Text;
                    act.Tooltip = form.txtTooltip.Text;
                    act.Execute = txtAdvanced.Text;
                    act.Enabled = "true";
                    act.ValidContexts = form.Context;
                    
                    ScriptEngine.CompileMacros(new MacrosJson() { Actions = new[] { act } });
                    if (ScriptEngine.MacroErrors)
                    {
                        AppMessageBox.Show("Compile failed, macro contains errors and cannot be saved.", "Validation failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }

                    if (macros == null) macros = new MacrosJson() { Actions = new MacroJson[0] };

                    // Remove any existing actions with the same name:
                    macros.Actions = macros.Actions.Where(a => !a.Name.Equals(act.Name, StringComparison.InvariantCultureIgnoreCase)).ToArray();
                    var toRemove = UI.Actions.OfType<MacroAction>().FirstOrDefault(a => a.BaseName.Equals(act.Name, StringComparison.InvariantCultureIgnoreCase));
                    if (toRemove != null) UI.Actions.Remove(toRemove);

                    var list = macros.Actions.ToList();
                    list.Add(act);

                    macros.Actions = list.ToArray();
                    macros.SaveToJson();
                    CurrentMacro = act;

                    ScriptEngine.AddMacros(UI.Actions);
                    PopulateMacrosDropDown();
                }
            }
        }

        private void DeleteCurrentMacro()
        {
            if (CurrentMacro == null)
                return;

            var dialogResult = AppMessageBox.Show(this, $"Are you sure you want to delete the macro [{ CurrentMacro.Name }] ?", "Confirm delete macro", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (dialogResult != DialogResult.Yes)
                return;

            if (macros == null) 
                macros = new MacrosJson() { Actions = new MacroJson[0] };

            macros.Actions = macros.Actions.Where(a => !a.Name.Equals(CurrentMacro.Name, StringComparison.InvariantCultureIgnoreCase)).ToArray();
            var toRemove = UI.Actions.OfType<MacroAction>().FirstOrDefault(a => a.BaseName.Equals(CurrentMacro.Name, StringComparison.InvariantCultureIgnoreCase));
            if (toRemove != null) 
                UI.Actions.Remove(toRemove);

            macros.SaveToJson();
            CurrentMacro = null;
            
            PopulateMacrosDropDown();
        }

        private void actSaveMacro_Execute(object sender, EventArgs e)
        {
            SaveMacro();
        }

        private void actSaveMacro_Update(object sender, EventArgs e)
        {
            actSaveMacro.Enabled = !Policies.Instance.DisableMacros && !string.IsNullOrEmpty(txtAdvanced.Text);
        }

        private void actDeleteMacro_Execute(object sender, EventArgs e)
        {
            DeleteCurrentMacro();
        }

        private void actDeleteMacro_Update(object sender, EventArgs e)
        {
            actDeleteMacro.Enabled = !Policies.Instance.DisableMacros && CurrentMacro != null;
        }


        PreferencesForm PreferencesForm = new PreferencesForm();


        private void preferencesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var usingSemicolons = Preferences.Current.UseSemicolonsAsSeparators;
            var usingDarkTheme = Preferences.Current.UseDarkTheme;
            var showingColors = Preferences.Current.ShowColorDecorators;
            PreferencesForm.Show(UI.Handler);
            if (usingDarkTheme != Preferences.Current.UseDarkTheme)
            {
                ApplyWorkspaceTheme();
                AppTheme.ApplyOpenForms(this, EventArgs.Empty);
            }
            if (!Preferences.Current.BackgroundBpa)
                lblBpaRules.Text = "";
            else
                UI.InvokeBPABackground();

            if(usingSemicolons != Preferences.Current.UseSemicolonsAsSeparators)
            {
                if (Preferences.Current.UseSemicolonsAsSeparators) UI.ExpressionEditor_SwitchToSemicolons();
                else UI.ExpressionEditor_SwitchToCommas();
            }
            else if (showingColors != Preferences.Current.ShowColorDecorators)
            {
                UI.ExpressionEditor_RefreshHighlight();
            }
            if (showingColors != Preferences.Current.ShowColorDecorators) daxQueryTabs.ApplyTheme();

            if (UI.Handler != null) UI.Handler.Settings = Preferences.Current.GetSettings();
        }

        private void FormMain_Shown(object sender, EventArgs e)
        {
            if (Policies.Instance.DisableCSharpScripts)
            {
                subTabsQueriesData.TabPages.Remove(pgCSharpScript);
            }
            if (Policies.Instance.DisableMacros)
            {
                macroToolStripSeparator.Visible = false;
                macroToolStripMenuItem.Visible = false;
            }
            _ = RestorePowerBiSessionAsync();
            // Various checks to be performed when the main form is shown

            if(!Preferences.Current.IsLoaded)
            {
                // If IsLoaded is false, it means that this is the first time Tabular Editor is started (or that the Preferences.json file has been deleted)
                // In this case, let's ask the user if he wants to enable automatic updates.

                var res = AppMessageBox.Show(this, "Do you want Tabular Editor Next to automatically check GitHub for updates on every startup?\n\nThis can be changed under File > Preferences.", "Enable automatic update check?", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                Preferences.Current.CheckForUpdates = res == DialogResult.Yes;
                Preferences.Current.Save();
            }

            if (Preferences.Current.CheckForUpdates && !Policies.Instance.DisableUpdates)
            {
                _ = CheckForUpdatesOnStartupAsync();
            }

            // Auto-load the file specified as command line arguments:
            var args = Environment.GetCommandLineArgs();
            var modelSource = CommandLineHandler.GetModelSourceFromCLI(args, out _);
            if (modelSource == CommandLineHandler.ModelSource.File && (File.Exists(args[1]) 
                || File.Exists(Path.Combine(args[1],"database.json")) 
                || File.Exists(Path.Combine(args[1],"model.tmd"))
                || File.Exists(Path.Combine(args[1],"model.tmdl"))))
            {
                UI.File_Open(args[1]);
            }
            else if (modelSource == CommandLineHandler.ModelSource.ServerAndDatabase)
            {
                UI.Database_Open(args[1], args[2]);
            }
            else if (modelSource == CommandLineHandler.ModelSource.SingleLocalInstance)
            {
                var localInstances = PowerBIHelper.Instances;
                if(localInstances.Count == 1)
                {
                    UI.Database_Open($"localhost:{localInstances[0].Port}", "");
                }
            }
            else if (modelSource == CommandLineHandler.ModelSource.NamedLocalInstance)
            {
                var localInstance = PowerBIHelper.Instances.FirstOrDefault(i => i.Name.EqualsI(args[2]));
                if (localInstance != null)
                {
                    UI.Database_Open($"localhost:{localInstance.Port}", "");
                }
            }
        }

        public void UpdateTreeUIButtons()
        {
            var treeModel = tvModel.Model as TabularUITree;
            displayFoldersToolStripMenuItem.Checked = treeModel.Options.HasFlag(TOMWrapper.LogicalTreeOptions.DisplayFolders);
            hiddenObjectsToolStripMenuItem.Checked = treeModel.Options.HasFlag(TOMWrapper.LogicalTreeOptions.ShowHidden);
            showAllObjectTypesToolStripMenuItem.Checked = treeModel.Options.HasFlag(TOMWrapper.LogicalTreeOptions.AllObjectTypes);
            mEasToolStripMenuItem.Checked = treeModel.Options.HasFlag(TOMWrapper.LogicalTreeOptions.Measures);
            xToolStripMenuItem.Checked = treeModel.Options.HasFlag(TOMWrapper.LogicalTreeOptions.Columns);
            yToolStripMenuItem.Checked = treeModel.Options.HasFlag(TOMWrapper.LogicalTreeOptions.Hierarchies);
            partitionsToolStripMenuItem.Checked = treeModel.Options.HasFlag(TOMWrapper.LogicalTreeOptions.Partitions);
            calendarsToolStripMenuItem.Checked = treeModel.Options.HasFlag(TOMWrapper.LogicalTreeOptions.Calendars);
            tbApplyFilter.Checked = !string.IsNullOrEmpty(treeModel.Filter);
        }

        private void fromFolderToolStripMenuItem_Click(object sender, EventArgs e)
        {
            UI.File_Open(true);
        }

        private void bestPracticeAnalyzerToolStripMenuItem_Click(object sender, EventArgs e)
        {
            BPAForm.ShowBPA();
        }

        internal BPAForm BPAForm = new BPAForm();

        private void CanComment(object sender, EventArgs e)
        {
            (sender as Crad.Windows.Forms.Actions.Action).Enabled = 
                (txtExpression.Focused && HasEditorText(txtExpression)) ||
                (txtAdvanced.Focused && HasEditorText(txtAdvanced)) ||
                daxQueryEditor?.CanComment == true;
        }

        private void actComment_Execute(object sender, EventArgs e)
        {
            if (txtExpression.Focused) txtExpression.InsertLinePrefix("//");
            if (txtAdvanced.Focused) txtAdvanced.InsertLinePrefix("//");
            if (daxQueryEditor?.CanComment == true) daxQueryEditor.Comment();
        }

        private void actUncomment_Execute(object sender, EventArgs e)
        {
            if (txtExpression.Focused) txtExpression.RemoveLinePrefix("//");
            if (txtAdvanced.Focused) txtAdvanced.RemoveLinePrefix("//");
            if (daxQueryEditor?.CanComment == true) daxQueryEditor.Uncomment();
        }

        private bool ToggleActiveEditorComment()
        {
            if (txtExpression.Focused)
            {
                txtExpression.ToggleLineComment("//");
                return true;
            }
            if (txtAdvanced.Focused)
            {
                txtAdvanced.ToggleLineComment("//");
                return true;
            }
            if (daxQueryEditor?.EditorContainsFocus == true)
            {
                daxQueryEditor.ToggleComment();
                return true;
            }
            return false;
        }

        private void actSaveToFolder_Execute(object sender, EventArgs e)
        {
            UI.File_SaveAs_ToFolder();
        }

        private void actNewModel_Execute(object sender, EventArgs e)
        {
            UI.File_New();
        }

        private void btnOpenScript_Click(object sender, EventArgs e)
        {
            if(ofdScript.ShowDialog() == DialogResult.OK)
            {
                txtAdvanced.Text = File.ReadAllText(ofdScript.FileName);
            }
        }

        private void btnSaveScript_Click(object sender, EventArgs e)
        {
            if(sfdScript.ShowDialog() == DialogResult.OK)
            {
                File.WriteAllText(sfdScript.FileName, txtAdvanced.Text);
            }
        }

        private void toolStripComboBox1_TextChanged(object sender, EventArgs e)
        {
            int zoom;
            if(int.TryParse(toolStripComboBox1.Text.Replace("%", "").Trim(), out zoom))
            {
                txtAdvanced.ZoomPercent = zoom;
            } else
            {
                zoom = txtAdvanced.ZoomPercent;
            }
        }

        private void txtAdvanced_ZoomChanged(object sender, EventArgs e)
        {
            int zoom = txtAdvanced.ZoomPercent;
            toolStripComboBox1.Text = string.Format("{0} %", zoom);
        }

        private void actBack_Update(object sender, EventArgs e)
        {
            actBack.Enabled = UI.CanNavigateBack;
        }

        private void actForward_Update(object sender, EventArgs e)
        {
            actForward.Enabled = UI.CanNavigateForward;
        }

        private void actBack_Execute(object sender, EventArgs e)
        {
            UI.Tree_NavigateBack();
        }

        private void actForward_Execute(object sender, EventArgs e)
        {
            UI.Tree_NavigateForward();
        }

        private void nodeTextBox7_ValueNeeded(object sender, Aga.Controls.Tree.NodeControls.NodeControlValueEventArgs e)
        {
            e.Value = (e.Node.Tag is TOMWrapper.Model) ? "" : (e.Node.Tag as TOMWrapper.KPI)?.MeasureName ?? 
                (e.Node.Tag as TOMWrapper.Level)?.Hierarchy?.Name ??
                (e.Node.Tag as TOMWrapper.ITabularTableObject)?.Table?.DaxTableName ??
                "Model";
        }

        private void actToggleColumns_Update(object sender, EventArgs e)
        {
            
        }

        private void DisableIfFlatResult(object sender, UpdateExEventArgs e)
        {
            e.Enabled = !UI.IsFlatFilterActive;
        }

        private void nodeTextBox5_ValueNeeded(object sender, Aga.Controls.Tree.NodeControls.NodeControlValueEventArgs e)
        {
            var value = 
                (e.Node.Tag as TOMWrapper.Table)?.Source ??
                (e.Node.Tag as TOMWrapper.Partition)?.Expression ??
                (e.Node.Tag as TOMWrapper.DataColumn)?.SourceColumn ??
                (e.Node.Tag as TOMWrapper.CalculatedTableColumn)?.SourceColumn ??
                (e.Node.Tag as TOMWrapper.Level)?.Column?.DaxObjectName ??
                (e.Node.Tag as TOMWrapper.IExpressionObject)?.Expression;
            e.Value = (value ?? string.Empty).Replace('\n', ' ').Trim();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.S))
            {
                SaveFromKeyboard();
                return true;
            }

            if (keyData == (Keys.Control | Keys.Shift | Keys.S))
            {
                SaveAll();
                return true;
            }

            if (keyData == (Keys.Control | Keys.W))
            {
                var active = GetActiveWorkspaceTab();
                if (active == pgExpressionEditor) UI.CloseActiveExpressionTab();
                else if (active == pgDaxScript) daxQueryTabs.CloseActiveTab();
                else if (pgExploreData != null && active == pgExploreData) exploreDataTabs.CloseActiveTab();
                else return base.ProcessCmdKey(ref msg, keyData);
                return true;
            }

            if (keyData == (Keys.Alt | Keys.Z))
            {
                EditorWordWrap.Toggle();
                return true;
            }

            if (keyData == (Keys.Control | Keys.OemQuestion) || keyData == (Keys.Control | Keys.Divide))
            {
                if (ToggleActiveEditorComment())
                    return true;
            }

            if (keyData == Keys.F5 && GetActiveWorkspaceTab() == pgDaxScript)
            {
                _ = daxQueryEditor.ExecuteAsync();
                return true;
            }
            if (keyData == Keys.F6 && GetActiveWorkspaceTab() == pgDaxScript)
            {
                daxQueryEditor?.FormatDax();
                return true;
            }

            if (keyData == Keys.F5 && GetActiveWorkspaceTab() == pgPivot)
            {
                _ = pivotView.ExecuteAsync();
                return true;
            }

            // Global keyboard shortcuts (if this method returns TRUE, then the key press will not be propagated to form controls)
            switch (keyData)
            {
                case (Keys.Alt | Keys.Left): UI.Tree_NavigateBack(); return true;
                case (Keys.Alt | Keys.Right): UI.Tree_NavigateForward(); return true;
                default:
                    if (UIController.Current.Actions.HandleKeyPress(keyData)) return true;
                    break;
            }

            // Shortcuts that apply only when the explorer tree has focus:
            if (tvModel.Focused)
            {
                switch (keyData) {
                    case (Keys.Control | Keys.Left):
                        if (tvModel.ContainsFocus) { actCollapseFromHere.DoExecute(); return true; }
                        break;
                    case (Keys.Control | Keys.Right):
                        if (tvModel.ContainsFocus) { actExpandFromHere.DoExecute(); return true; }
                        break;
                    case (Keys.Control | Keys.Shift | Keys.Left):
                        if (tvModel.ContainsFocus) { actCollapseAll.DoExecute(); return true; }
                        break;
                    case (Keys.Control | Keys.Shift | Keys.Right):
                        if (tvModel.ContainsFocus) { actExpandAll.DoExecute(); return true; }
                        break;
                }
            }


            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void SaveFromKeyboard()
        {
            if (tabCodeEditors.ContainsFocus)
            {
                var active = GetActiveWorkspaceTab();
                if (active == pgCSharpScript && txtAdvanced.Enabled)
                {
                    btnSaveScript_Click(this, EventArgs.Empty);
                    return;
                }
                // Apply the active expression draft first, then fall through to the model save.
                if (active == pgExpressionEditor && UI.ExpressionEditor_Current != null
                    && !UI.ExpressionEditor_AcceptEdit())
                    return;
            }
            if (actSave.Enabled) UI.Save();
        }

        /// <summary>Applies every expression tab's draft to the model, then saves the model.</summary>
        private void SaveAll()
        {
            if (UI.Handler == null || !UI.ApplyAllExpressionTabs()) return;
            UI.Save();
        }

        private void actFind_UpdateEx(object sender, UpdateExEventArgs e)
        {
            e.Enabled = (txtExpression.ContainsFocus && UI.ExpressionEditor_Current != null) 
                || txtAdvanced.ContainsFocus 
                || daxQueryEditor?.EditorContainsFocus == true
                || propertyGrid1.ContainsFocus;
        }

        private void ApplySearchResultOption(SearchResultOption option)
        {
            if (searchAllMenuItem != null) searchAllMenuItem.Checked = option == SearchResultOption.All;
            actSearchChild.Checked = option == SearchResultOption.ByChild;
            actSearchParent.Checked = option == SearchResultOption.ByParent;
            actSearchFlat.Checked = option == SearchResultOption.Flat;
            Preferences.Current.View_SearchResults = option;
            Preferences.Current.Save();
            UI?.SetFilterMode((FilterMode)option);
        }

        private void actSearch_Execute(object sender, EventArgs e)
        {
            var option = actSearchChild == sender ? SearchResultOption.ByChild
                : actSearchParent == sender ? SearchResultOption.ByParent
                : SearchResultOption.Flat;
            ApplySearchResultOption(option);
        }

        private void actGotoDef_Execute(object sender, EventArgs e)
        {
            UI.ExpressionEditor_GoToDefinition();
        }

        private void actSearchResultView_UpdateEx(object sender, UpdateExEventArgs e)
        {
            e.Enabled = UI?.Handler != null;
        }

        private void lblBpaRules_Click(object sender, EventArgs e)
        {
            BPAForm.ShowBPA();
        }

        private void manageBPARulesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            BPAManager.Show(BPAForm.Analyzer);
        }

        private void actOpenBPA_Execute(object sender, EventArgs e)
        {
            BPAForm.ShowBPA();
        }

    }
}
