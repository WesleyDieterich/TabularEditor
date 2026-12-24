using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ScintillaNET;
using TabularEditor.UIServices;

namespace TabularEditor.UI.ObjectCompare
{
    internal sealed class ObjectCompareView : UserControl
    {
        private readonly PowerBiWorkspaceService pbiService;

        // Top toolbar
        private readonly ModernCommandBar commandBar = new ModernCommandBar { Dock = DockStyle.Top, Height = 44 };
        private readonly ModernButton btnCompare = new ModernButton("Compare Objects", primary: true) { Enabled = false, IconKind = IconKind.Compare };
        private readonly ModernButton btnCancel = new ModernButton("Cancel", primary: false) { Visible = false, IconKind = IconKind.Cancel };
        private readonly ModernButton btnSwap = new ModernButton("Swap", primary: false) { Enabled = false, IconKind = IconKind.Swap };
        private readonly ModernButton btnRefreshWorkspaces = new ModernButton("Refresh Workspaces", primary: false) { IconKind = IconKind.Refresh };
        private readonly CheckBox chkChangedFilesOnly = new CheckBox { Text = "Changed files only", AutoSize = true, Checked = true };
        private readonly CheckBox chkChangedLinesOnly = new CheckBox { Text = "Changed lines only", AutoSize = true, Checked = false };
        private readonly CheckBox chkWordWrap = new CheckBox { Text = "Word wrap", AutoSize = true, Checked = false };
        private readonly Label lblStatus = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false };

        // Main layout: Left = Definition Files | Right = Dual Side-by-Side (Source & Target)
        private readonly SplitContainer mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
            Size = new Size(1000, 600),
            Panel1MinSize = 180,
            Panel2MinSize = 400
        };
        private bool mainSplitInitialized;

        // Left: Definition Files
        private readonly Panel filesHeaderPanel = new Panel { Dock = DockStyle.Top, Height = 30, Padding = new Padding(10, 6, 8, 4) };
        private readonly Label lblFilesHeader = new Label { Text = "Definition Files", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        private readonly ListBox fileList = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 42,
            IntegralHeight = false
        };

        // Right: 2-column side-by-side container
        private readonly TableLayoutPanel compareColumns = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };

        // Source (Workspace 1)
        private readonly Panel sourcePanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 0, 4, 0) };
        private readonly Panel sourceSelectorBar = new Panel { Dock = DockStyle.Top, Height = 58, Padding = new Padding(6, 4, 6, 6) };
        private readonly Label lblSourceHeader = new Label { Text = "Workspace 1 (Source)", AutoSize = true, UseMnemonic = false };
        private readonly ModernButton btnCopySource = new ModernButton("Copy", primary: false) { Visible = false, IconKind = IconKind.Copy, HorizontalPadding = 8 };
        private readonly ModernDropdown cmbSourceWorkspace = new ModernDropdown { Searchable = true, SearchPlaceholder = "Search workspace..." };
        private readonly ModernDropdown cmbSourceObject = new ModernDropdown { Searchable = true, SearchPlaceholder = "Search object..." };
        private readonly Panel sourceCodeBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        private readonly Scintilla edSource = CreateDiffEditor();
        private readonly DiffOverviewRuler rulerSource = new DiffOverviewRuler { Dock = DockStyle.Right, Width = 14 };

        // Target (Workspace 2)
        private readonly Panel targetPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 0, 4, 0) };
        private readonly Panel targetSelectorBar = new Panel { Dock = DockStyle.Top, Height = 58, Padding = new Padding(6, 4, 6, 6) };
        private readonly Label lblTargetHeader = new Label { Text = "Workspace 2 (Target)", AutoSize = true, UseMnemonic = false };
        private readonly ModernButton btnCopyTarget = new ModernButton("Copy", primary: false) { Visible = false, IconKind = IconKind.Copy, HorizontalPadding = 8 };
        private readonly ModernDropdown cmbTargetWorkspace = new ModernDropdown { Searchable = true, SearchPlaceholder = "Search workspace..." };
        private readonly ModernDropdown cmbTargetObject = new ModernDropdown { Searchable = true, SearchPlaceholder = "Search object..." };
        private readonly Panel targetCodeBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        private readonly Scintilla edTarget = CreateDiffEditor();
        private readonly DiffOverviewRuler rulerTarget = new DiffOverviewRuler { Dock = DockStyle.Right, Width = 14 };

        // Fonts
        private Font sectionFont;
        private Font fileTitleFont;
        private Font fileSubFont;
        private Font badgeFont;
        private Font codeFont;

        // State
        private List<PowerBiWorkspaceItem> workspaces = new List<PowerBiWorkspaceItem>();
        private List<FabricWorkspaceItem> sourceItems = new List<FabricWorkspaceItem>();
        private List<FabricWorkspaceItem> targetItems = new List<FabricWorkspaceItem>();
        private readonly HashSet<string> expandedParents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string preferredSourceWorkspaceId;
        private string preferredSourceWorkspaceName;
        private string preferredSourceModelId;
        private string preferredSourceModelName;
        private bool workspacesLoaded;
        private bool suppressSelectionEvents;
        private bool isComparing;
        private bool syncingScroll;
        private CancellationTokenSource activeCts;
        private ObjectCompareResult currentResult;

        private const int MarkerModified = 1;
        private const int MarkerRemoved = 2;
        private const int MarkerAdded = 3;
        private const int MarkerEmpty = 4;

        private const string SqlKeywordsString =
            "select from where insert into update delete create drop alter table view procedure proc function " +
            "schema database index trigger use go if else begin end is not null and or in exists as on join " +
            "inner left right full outer cross apply distinct group by order asc desc having union all top " +
            "offset fetch next rows only case when then set values declare exec execute merge using matched " +
            "target source truncate with over partition between like escape primary key foreign references " +
            "default constraint check unique identity return returns try catch throw commit rollback tran " +
            "transaction print while break continue waitfor option nolock varchar nvarchar char nchar text " +
            "int integer bigint smallint tinyint bit decimal numeric money float real date time datetime " +
            "datetime2 datetimeoffset uniqueidentifier varbinary max object_id cast convert try_cast " +
            "try_convert coalesce isnull nullif count sum avg min row_number rank dense_rank lead lag " +
            "getdate getutcdate sysdatetime dateadd datediff year month day len substring ltrim rtrim trim " +
            "replace upper lower concat";

        public ObjectCompareView(PowerBiWorkspaceService pbiService)
        {
            this.pbiService = pbiService;
            Dock = DockStyle.Fill;

            sectionFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.0f);
            fileTitleFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 8.75f);
            fileSubFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 8.5f);
            badgeFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 8.25f);
            codeFont = FormMain.CreateWorkspaceFont("Cascadia Mono", "Consolas", 9.25f);

            lblFilesHeader.Font = sectionFont;
            lblSourceHeader.Font = sectionFont;
            lblTargetHeader.Font = sectionFont;

            // Toolbar wiring
            btnCompare.Click += async (s, e) => await RunComparisonAsync();
            btnCancel.Click += (s, e) => CancelActiveComparison();
            btnSwap.Click += async (s, e) => await SwapSidesAsync();
            btnRefreshWorkspaces.Click += async (s, e) => await LoadWorkspacesAsync(forceRefresh: true);
            chkChangedFilesOnly.CheckedChanged += (s, e) => PopulateFileList();
            chkChangedLinesOnly.CheckedChanged += (s, e) => RenderSelectedFileDiff();
            chkWordWrap.CheckedChanged += (s, e) =>
            {
                var wrap = chkWordWrap.Checked;
                edSource.WrapMode = wrap ? WrapMode.Word : WrapMode.None;
                edTarget.WrapMode = wrap ? WrapMode.Word : WrapMode.None;
                edSource.HScrollBar = !wrap;
                edTarget.HScrollBar = !wrap;
                UpdateRulerViewports();
            };

            commandBar.Controls.AddRange(new Control[]
            {
                btnCompare, btnCancel, btnSwap, btnRefreshWorkspaces,
                chkChangedFilesOnly, chkChangedLinesOnly, chkWordWrap, lblStatus
            });
            commandBar.Resize += (s, e) => LayoutCommandBar();

            // Left panel: Definition Files
            filesHeaderPanel.Controls.Add(lblFilesHeader);
            fileList.DrawItem += DrawFileListItem;
            fileList.MouseDown += OnFileListMouseDown;
            fileList.MouseDoubleClick += OnFileListDoubleClick;
            fileList.SelectedIndexChanged += (s, e) => RenderSelectedFileDiff();
            fileList.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(fileList);
            mainSplit.Panel1.Controls.Add(fileList);
            mainSplit.Panel1.Controls.Add(filesHeaderPanel);

            // Source & Target panels
            cmbSourceWorkspace.SelectedIndexChanged += async (s, e) =>
            {
                if (suppressSelectionEvents) return;
                await LoadItemsForSideAsync(isSource: true, preferredItemId: null, preferredItemName: null, preferredItemType: null);
                if (!IsDisposed && cmbSourceObject.Enabled)
                    cmbSourceObject.Focus();
            };
            cmbSourceObject.SelectedIndexChanged += (s, e) =>
            {
                if (suppressSelectionEvents) return;
                UpdateActionStates();
                if (!IsDisposed && cmbTargetWorkspace.Enabled)
                    cmbTargetWorkspace.Focus();
            };
            cmbTargetWorkspace.SelectedIndexChanged += async (s, e) =>
            {
                if (suppressSelectionEvents) return;
                var srcObj = GetSelectedItem(isSource: true);
                await LoadItemsForSideAsync(isSource: false, preferredItemId: null, preferredItemName: srcObj?.DisplayName, preferredItemType: srcObj?.Type);
                if (!IsDisposed && cmbTargetObject.Enabled)
                    cmbTargetObject.Focus();
            };
            cmbTargetObject.SelectedIndexChanged += (s, e) =>
            {
                if (suppressSelectionEvents) return;
                UpdateActionStates();
            };

            btnCopySource.Click += (s, e) => CopySideContent(isSource: true);
            btnCopyTarget.Click += (s, e) => CopySideContent(isSource: false);

            sourceSelectorBar.Controls.AddRange(new Control[] { lblSourceHeader, cmbSourceWorkspace, cmbSourceObject });
            sourceSelectorBar.Resize += (s, e) => LayoutSelectorBar(sourceSelectorBar, lblSourceHeader, cmbSourceWorkspace, cmbSourceObject);
            sourceCodeBorder.Controls.Add(edSource);
            sourceCodeBorder.Controls.Add(rulerSource);
            sourceCodeBorder.Controls.Add(btnCopySource);
            btnCopySource.BringToFront();
            sourceCodeBorder.Resize += (s, e) => PositionFloatingCopyButton(sourceCodeBorder, rulerSource, btnCopySource);
            sourcePanel.Controls.Add(sourceCodeBorder);
            sourcePanel.Controls.Add(sourceSelectorBar);

            targetSelectorBar.Controls.AddRange(new Control[] { lblTargetHeader, cmbTargetWorkspace, cmbTargetObject });
            targetSelectorBar.Resize += (s, e) => LayoutSelectorBar(targetSelectorBar, lblTargetHeader, cmbTargetWorkspace, cmbTargetObject);
            targetCodeBorder.Controls.Add(edTarget);
            targetCodeBorder.Controls.Add(rulerTarget);
            targetCodeBorder.Controls.Add(btnCopyTarget);
            btnCopyTarget.BringToFront();
            targetCodeBorder.Resize += (s, e) => PositionFloatingCopyButton(targetCodeBorder, rulerTarget, btnCopyTarget);
            targetPanel.Controls.Add(targetCodeBorder);
            targetPanel.Controls.Add(targetSelectorBar);

            edSource.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(edSource);
            edTarget.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(edTarget);
            edSource.UpdateUI += (s, e) => OnEditorUpdateUI(edSource, edTarget, e);
            edTarget.UpdateUI += (s, e) => OnEditorUpdateUI(edTarget, edSource, e);
            edSource.MouseWheel += OnDiffMouseWheel;
            edTarget.MouseWheel += OnDiffMouseWheel;
            edSource.Resize += (s, e) => UpdateRulerViewports();
            edTarget.Resize += (s, e) => UpdateRulerViewports();
            rulerSource.LineClicked += (s, lineIdx) => ScrollBothToLine(lineIdx);
            rulerTarget.LineClicked += (s, lineIdx) => ScrollBothToLine(lineIdx);

            compareColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            compareColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            compareColumns.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            compareColumns.Controls.Add(sourcePanel, 0, 0);
            compareColumns.Controls.Add(targetPanel, 1, 0);

            mainSplit.Panel2.Controls.Add(compareColumns);
            mainSplit.SizeChanged += (s, e) => EnsureMainSplitInitialized();

            Controls.Add(mainSplit);
            Controls.Add(commandBar);

            ApplyTheme();
            LayoutCommandBar();
        }

        private static Scintilla CreateDiffEditor()
        {
            var ed = new Scintilla
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BufferedDraw = true,
                ReadOnly = true,
                VScrollBar = false,
                HScrollBar = true,
                WrapMode = WrapMode.None,
                TabWidth = 4,
                ScrollWidth = 1,
                ScrollWidthTracking = true,
                CaretLineVisible = false,
                CaretWidth = 1
            };
            ed.UsePopup(false);
            ed.Margins[0].Type = MarginType.RightText;
            ed.Margins[0].Mask = 0;
            ed.Margins[0].Width = 38;
            ed.Margins[1].Width = 0;
            ed.Margins[2].Width = 0;
            ed.Margins[3].Width = 0;
            return ed;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CancelActiveComparison();
                sectionFont?.Dispose();
                fileTitleFont?.Dispose();
                fileSubFont?.Dispose();
                badgeFont?.Dispose();
                codeFont?.Dispose();
            }
            base.Dispose(disposing);
        }

        public void SetCurrentModelContext(PowerBiWorkspaceItem workspace, PowerBiSemanticModelItem model)
        {
            preferredSourceWorkspaceId = workspace?.Id;
            preferredSourceWorkspaceName = workspace?.Name;
            preferredSourceModelId = model?.Id;
            preferredSourceModelName = model?.Name;

            if (workspacesLoaded && !isComparing &&
                (!string.IsNullOrWhiteSpace(preferredSourceWorkspaceId) || !string.IsNullOrWhiteSpace(preferredSourceWorkspaceName)))
            {
                _ = ApplyPreferredSourceSelectionAsync();
            }
        }

        public void SetCurrentModelContextFromHandler(TabularEditor.TOMWrapper.TabularModelHandler handler)
        {
            if (handler?.IsConnected != true)
            {
                preferredSourceWorkspaceId = null;
                preferredSourceWorkspaceName = null;
                preferredSourceModelId = null;
                preferredSourceModelName = null;
                return;
            }

            string wsName = null;
            var serverName = handler.Database?.Server?.Name;
            if (!string.IsNullOrWhiteSpace(serverName))
                wsName = PowerBiWorkspaceService.TryExtractWorkspaceNameFromXmla(serverName);

            preferredSourceWorkspaceId = null;
            preferredSourceWorkspaceName = wsName;
            preferredSourceModelId = null;
            preferredSourceModelName = handler.Database?.Name;

            if (workspacesLoaded && !isComparing && !string.IsNullOrWhiteSpace(preferredSourceWorkspaceName))
            {
                _ = ApplyPreferredSourceSelectionAsync();
            }
        }

        public void OnTabActivated()
        {
            EnsureMainSplitInitialized();
            if (!workspacesLoaded && pbiService?.IsSignedIn == true)
            {
                _ = LoadWorkspacesAsync(forceRefresh: false);
            }
            else if (pbiService?.IsSignedIn != true)
            {
                lblStatus.Text = "Sign in to Power BI / Fabric to compare objects.";
                LayoutCommandBar();
            }
        }

        public void OnPowerBiAuthChanged(bool isTabVisible)
        {
            CancelActiveComparison();
            workspacesLoaded = false;
            workspaces.Clear();
            sourceItems.Clear();
            targetItems.Clear();
            currentResult = null;
            fileList.Items.Clear();
            SetPlainEditorMessage(edSource, string.Empty);
            SetPlainEditorMessage(edTarget, string.Empty);
            rulerSource.SetLines(Array.Empty<DiffLineKind>());
            rulerTarget.SetLines(Array.Empty<DiffLineKind>());
            btnCopySource.Visible = false;
            btnCopyTarget.Visible = false;
            cmbSourceWorkspace.SetItems(Array.Empty<string>(), -1);
            cmbSourceObject.SetItems(Array.Empty<string>(), -1);
            cmbTargetWorkspace.SetItems(Array.Empty<string>(), -1);
            cmbTargetObject.SetItems(Array.Empty<string>(), -1);
            UpdateActionStates();

            if (isTabVisible && pbiService?.IsSignedIn == true)
                _ = LoadWorkspacesAsync(forceRefresh: true);
            else if (pbiService?.IsSignedIn != true)
                lblStatus.Text = "Sign in to Power BI / Fabric to compare objects.";
            LayoutCommandBar();
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Window : SystemColors.Window;
            commandBar.ApplyTheme();
            btnCompare.ApplyTheme();
            btnCancel.ApplyTheme();
            btnSwap.ApplyTheme();
            btnRefreshWorkspaces.ApplyTheme();

            var fg = dark ? AppTheme.Text : SystemColors.ControlText;
            var muted = dark ? AppTheme.Muted : AppTheme.LightMuted;
            var surface = dark ? AppTheme.Surface : AppTheme.LightSurface;
            var border = dark ? AppTheme.Border : AppTheme.LightBorder;

            chkChangedFilesOnly.BackColor = commandBar.BackColor;
            AppTheme.ApplyCheckBoxTheme(chkChangedFilesOnly);
            chkChangedLinesOnly.BackColor = commandBar.BackColor;
            AppTheme.ApplyCheckBoxTheme(chkChangedLinesOnly);
            chkWordWrap.BackColor = commandBar.BackColor;
            AppTheme.ApplyCheckBoxTheme(chkWordWrap);
            lblStatus.BackColor = commandBar.BackColor;
            lblStatus.ForeColor = muted;

            mainSplit.BackColor = border;
            mainSplit.Panel1.BackColor = BackColor;
            mainSplit.Panel2.BackColor = BackColor;
            filesHeaderPanel.BackColor = surface;
            lblFilesHeader.BackColor = surface;
            lblFilesHeader.ForeColor = fg;
            fileList.BackColor = surface;
            fileList.ForeColor = fg;
            AppTheme.ApplyScrollBarTheme(fileList);

            compareColumns.BackColor = BackColor;
            sourcePanel.BackColor = BackColor;
            targetPanel.BackColor = BackColor;
            sourceSelectorBar.BackColor = surface;
            targetSelectorBar.BackColor = surface;
            lblSourceHeader.BackColor = surface;
            lblSourceHeader.ForeColor = muted;
            lblTargetHeader.BackColor = surface;
            lblTargetHeader.ForeColor = muted;

            btnCopySource.ApplyTheme();
            btnCopyTarget.ApplyTheme();
            cmbSourceWorkspace.ApplyTheme();
            cmbSourceObject.ApplyTheme();
            cmbTargetWorkspace.ApplyTheme();
            cmbTargetObject.ApplyTheme();

            sourceCodeBorder.BackColor = border;
            targetCodeBorder.BackColor = border;
            var curEntry = (fileList.SelectedItem as FileListRow)?.Entry;
            var isSql = curEntry?.IsSql == true;
            var isJson = curEntry != null && curEntry.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
            ApplyDiffEditorTheme(edSource, isSql, isJson);
            ApplyDiffEditorTheme(edTarget, isSql, isJson);
            AppTheme.ApplyScrollBarTheme(edSource);
            AppTheme.ApplyScrollBarTheme(edTarget);
            rulerSource.Invalidate();
            rulerTarget.Invalidate();

            fileList.Invalidate();
            LayoutCommandBar();
        }

        private void EnsureMainSplitInitialized()
        {
            if (!mainSplitInitialized && mainSplit.Width > mainSplit.Panel1MinSize + mainSplit.Panel2MinSize + mainSplit.SplitterWidth)
            {
                mainSplitInitialized = true;
                var targetWidth = Math.Max(220, Math.Min(300, (int)(mainSplit.Width * 0.20)));
                mainSplit.SplitterDistance = targetWidth;
            }
        }

        private void LayoutCommandBar()
        {
            var scale = DeviceDpi / 96.0;
            var h = Math.Max(26, (int)Math.Round(28 * scale));
            var y = (commandBar.Height - h) / 2;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));
            var x = commandBar.Padding.Left;

            btnCompare.SetBounds(x, y, btnCompare.PreferredWidth(), h);
            x = btnCompare.Right + gap;

            if (btnCancel.Visible)
            {
                btnCancel.SetBounds(x, y, btnCancel.PreferredWidth(), h);
                x = btnCancel.Right + gap;
            }

            btnSwap.SetBounds(x, y, btnSwap.PreferredWidth(), h);
            x = btnSwap.Right + gap;

            btnRefreshWorkspaces.SetBounds(x, y, btnRefreshWorkspaces.PreferredWidth(), h);
            x = btnRefreshWorkspaces.Right + gap * 2;

            var chkY = (commandBar.Height - chkChangedFilesOnly.Height) / 2;
            chkChangedFilesOnly.Location = new Point(x, chkY);
            x = chkChangedFilesOnly.Right + gap * 2;

            chkChangedLinesOnly.Location = new Point(x, chkY);
            x = chkChangedLinesOnly.Right + gap * 2;

            chkWordWrap.Location = new Point(x, chkY);
            x = chkWordWrap.Right + gap * 2;

            var rightEdge = commandBar.Width - commandBar.Padding.Right;
            var statusW = Math.Max(0, rightEdge - x);
            lblStatus.Location = new Point(Math.Max(x, rightEdge - lblStatus.PreferredWidth), (commandBar.Height - lblStatus.Height) / 2);
            lblStatus.MaximumSize = new Size(Math.Max(60, statusW), 0);
        }

        private void LayoutSelectorBar(Panel bar, Label header, ModernDropdown wsCombo, ModernDropdown objCombo)
        {
            var pad = bar.Padding;
            var scale = DeviceDpi / 96.0;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));
            var comboH = Math.Max(26, (int)Math.Round(28 * scale));

            header.Location = new Point(pad.Left, pad.Top);

            var avail = Math.Max(120, bar.Width - pad.Left - pad.Right - gap);
            var wsW = Math.Max(100, (int)(avail * 0.42));
            var objW = Math.Max(100, avail - wsW);
            var comboY = bar.Height - pad.Bottom - comboH;

            wsCombo.SetBounds(pad.Left, comboY, wsW, comboH);
            objCombo.SetBounds(wsCombo.Right + gap, comboY, objW, comboH);
        }

        private void PositionFloatingCopyButton(Panel codeBorder, Control ruler, ModernButton btn)
        {
            var scale = DeviceDpi / 96.0;
            var btnH = Math.Max(22, (int)Math.Round(24 * scale));
            var btnW = Math.Max(54, btn.PreferredWidth());
            var rightEdge = codeBorder.ClientSize.Width - ruler.Width - 8;
            btn.SetBounds(Math.Max(4, rightEdge - btnW), 7, btnW, btnH);
        }

        private async Task LoadWorkspacesAsync(bool forceRefresh)
        {
            if (pbiService == null || !pbiService.IsSignedIn)
            {
                lblStatus.Text = "Sign in to Power BI / Fabric first.";
                LayoutCommandBar();
                return;
            }

            if (workspacesLoaded && !forceRefresh) return;

            btnRefreshWorkspaces.Enabled = false;
            lblStatus.Text = "Loading Fabric workspaces...";
            LayoutCommandBar();

            try
            {
                var list = await pbiService.GetWorkspacesAsync();
                if (IsDisposed) return;

                workspaces = list ?? new List<PowerBiWorkspaceItem>();
                workspacesLoaded = true;

                suppressSelectionEvents = true;
                try
                {
                    var labels = workspaces.Select(w => w.Name ?? string.Empty).ToArray();
                    cmbSourceWorkspace.SetItems(labels, -1);
                    cmbTargetWorkspace.SetItems(labels, -1);
                }
                finally
                {
                    suppressSelectionEvents = false;
                }

                await ApplyPreferredSourceSelectionAsync();

                lblStatus.Text = workspaces.Count > 0
                    ? $"{workspaces.Count} workspace{(workspaces.Count == 1 ? "" : "s")} loaded. Select source and target objects to compare."
                    : "No accessible Fabric workspaces found.";
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                    lblStatus.Text = "Could not load workspaces: " + ex.Message;
            }
            finally
            {
                if (!IsDisposed)
                {
                    btnRefreshWorkspaces.Enabled = true;
                    UpdateActionStates();
                    LayoutCommandBar();
                }
            }
        }

        private async Task ApplyPreferredSourceSelectionAsync()
        {
            if (workspaces.Count == 0) return;

            var wsIndex = -1;
            if (!string.IsNullOrWhiteSpace(preferredSourceWorkspaceId))
                wsIndex = workspaces.FindIndex(w => string.Equals(w.Id, preferredSourceWorkspaceId, StringComparison.OrdinalIgnoreCase));
            if (wsIndex < 0 && !string.IsNullOrWhiteSpace(preferredSourceWorkspaceName))
                wsIndex = workspaces.FindIndex(w => string.Equals(w.Name, preferredSourceWorkspaceName, StringComparison.OrdinalIgnoreCase));

            if (wsIndex >= 0)
            {
                suppressSelectionEvents = true;
                try
                {
                    cmbSourceWorkspace.SelectedIndex = wsIndex;
                }
                finally
                {
                    suppressSelectionEvents = false;
                }

                await LoadItemsForSideAsync(
                    isSource: true,
                    preferredItemId: preferredSourceModelId,
                    preferredItemName: preferredSourceModelName,
                    preferredItemType: "SemanticModel");
            }
        }

        private async Task LoadItemsForSideAsync(
            bool isSource,
            string preferredItemId,
            string preferredItemName,
            string preferredItemType)
        {
            var ws = GetSelectedWorkspace(isSource);
            var objCombo = isSource ? cmbSourceObject : cmbTargetObject;
            if (ws == null)
            {
                if (isSource) sourceItems.Clear(); else targetItems.Clear();
                objCombo.SetItems(Array.Empty<string>(), -1);
                UpdateActionStates();
                return;
            }

            lblStatus.Text = $"Loading items in {ws.Name}...";
            LayoutCommandBar();

            try
            {
                var items = await pbiService.GetFabricItemsInWorkspaceAsync(ws.Id);
                if (IsDisposed) return;

                if (isSource) sourceItems = items;
                else targetItems = items;

                var selectIdx = -1;
                if (!string.IsNullOrWhiteSpace(preferredItemId))
                    selectIdx = items.FindIndex(i => string.Equals(i.Id, preferredItemId, StringComparison.OrdinalIgnoreCase));
                if (selectIdx < 0 && !string.IsNullOrWhiteSpace(preferredItemName))
                {
                    if (!string.IsNullOrWhiteSpace(preferredItemType))
                        selectIdx = items.FindIndex(i =>
                            string.Equals(i.DisplayName, preferredItemName, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(i.Type, preferredItemType, StringComparison.OrdinalIgnoreCase));
                    if (selectIdx < 0)
                        selectIdx = items.FindIndex(i => string.Equals(i.DisplayName, preferredItemName, StringComparison.OrdinalIgnoreCase));
                }

                suppressSelectionEvents = true;
                try
                {
                    objCombo.SetItems(items.Select(i => i.ToString()).ToArray(), selectIdx);
                }
                finally
                {
                    suppressSelectionEvents = false;
                }

                lblStatus.Text = $"{items.Count} item{(items.Count == 1 ? "" : "s")} in {ws.Name}.";
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    if (isSource) sourceItems.Clear(); else targetItems.Clear();
                    objCombo.SetItems(Array.Empty<string>(), -1);
                    lblStatus.Text = $"Could not load items from {ws.Name}: {ex.Message}";
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    UpdateActionStates();
                    LayoutCommandBar();
                }
            }
        }

        private async Task SwapSidesAsync()
        {
            if (isComparing) return;

            var srcWs = GetSelectedWorkspace(isSource: true);
            var dstWs = GetSelectedWorkspace(isSource: false);
            var srcObj = GetSelectedItem(isSource: true);
            var dstObj = GetSelectedItem(isSource: false);

            var oldSrcItems = sourceItems;
            sourceItems = targetItems;
            targetItems = oldSrcItems;

            suppressSelectionEvents = true;
            try
            {
                var srcWsIdx = dstWs != null ? workspaces.FindIndex(w => string.Equals(w.Id, dstWs.Id, StringComparison.OrdinalIgnoreCase)) : -1;
                var dstWsIdx = srcWs != null ? workspaces.FindIndex(w => string.Equals(w.Id, srcWs.Id, StringComparison.OrdinalIgnoreCase)) : -1;
                cmbSourceWorkspace.SelectedIndex = srcWsIdx;
                cmbTargetWorkspace.SelectedIndex = dstWsIdx;

                var newSrcObjIdx = dstObj != null ? sourceItems.FindIndex(i => string.Equals(i.Id, dstObj.Id, StringComparison.OrdinalIgnoreCase)) : -1;
                var newDstObjIdx = srcObj != null ? targetItems.FindIndex(i => string.Equals(i.Id, srcObj.Id, StringComparison.OrdinalIgnoreCase)) : -1;
                cmbSourceObject.SetItems(sourceItems.Select(i => i.ToString()).ToArray(), newSrcObjIdx);
                cmbTargetObject.SetItems(targetItems.Select(i => i.ToString()).ToArray(), newDstObjIdx);
            }
            finally
            {
                suppressSelectionEvents = false;
            }

            UpdateActionStates();
            if (currentResult != null && GetSelectedItem(true) != null && GetSelectedItem(false) != null)
                await RunComparisonAsync();
        }

        private async Task RunComparisonAsync()
        {
            var srcWs = GetSelectedWorkspace(isSource: true);
            var dstWs = GetSelectedWorkspace(isSource: false);
            var srcObj = GetSelectedItem(isSource: true);
            var dstObj = GetSelectedItem(isSource: false);
            if (srcWs == null || dstWs == null || srcObj == null || dstObj == null) return;

            CancelActiveComparison();
            var cts = new CancellationTokenSource();
            activeCts = cts;
            isComparing = true;
            btnCancel.Visible = true;
            UpdateActionStates();
            LayoutCommandBar();

            var sw = Stopwatch.StartNew();
            lblStatus.Text = $"Fetching definitions for {srcObj.DisplayName} and {dstObj.DisplayName}...";
            LayoutCommandBar();

            try
            {
                var srcTask = pbiService.GetFabricItemDefinitionAsync(srcWs.Id, srcObj, cancellation: cts.Token);
                var dstTask = pbiService.GetFabricItemDefinitionAsync(dstWs.Id, dstObj, cancellation: cts.Token);
                await Task.WhenAll(srcTask, dstTask);

                if (IsDisposed || cts.IsCancellationRequested) return;

                var srcRes = srcTask.Result;
                var dstRes = dstTask.Result;
                if (!srcRes.Succeeded)
                    throw new InvalidOperationException($"Source ({srcObj.DisplayName}): {srcRes.FailureReason}");
                if (!dstRes.Succeeded)
                    throw new InvalidOperationException($"Target ({dstObj.DisplayName}): {dstRes.FailureReason}");

                lblStatus.Text = "Computing file differences...";
                LayoutCommandBar();

                var result = await Task.Run(() =>
                    ObjectCompareEngine.CompareDefinitions(srcRes.Parts, dstRes.Parts, sw.Elapsed), cts.Token);
                sw.Stop();
                if (IsDisposed || cts.IsCancellationRequested) return;

                currentResult = new ObjectCompareResult(result.Files, sw.Elapsed);
                expandedParents.Clear();
                foreach (var f in currentResult.Files)
                {
                    if (f.Children.Count > 0)
                        expandedParents.Add(f.Path);
                }
                PopulateFileList();

                lblStatus.Text =
                    $"Comparison finished in {sw.Elapsed.TotalSeconds:0.0}s — " +
                    $"{currentResult.ModifiedCount} modified, " +
                    $"{currentResult.OnlyInSourceCount} only in WS 1, " +
                    $"{currentResult.OnlyInTargetCount} only in WS 2, " +
                    $"{currentResult.IdenticalCount} identical.";
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed) lblStatus.Text = "Comparison cancelled.";
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    lblStatus.Text = "Comparison failed.";
                    AppMessageBox.Show(this, "Could not compare Fabric objects:\n\n" + ex.Message,
                        "Object Compare", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (ReferenceEquals(activeCts, cts)) activeCts = null;
                cts.Dispose();
                if (!IsDisposed)
                {
                    isComparing = false;
                    btnCancel.Visible = false;
                    UpdateActionStates();
                    LayoutCommandBar();
                }
            }
        }

        private void CancelActiveComparison()
        {
            var cts = activeCts;
            activeCts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
        }

        private sealed class FileListRow
        {
            public ComparedFileEntry Entry { get; }
            public string ParentPath { get; }
            public bool IsChild => Entry.IsChild;
            public int VisibleChildCount { get; }
            public bool IsExpanded { get; }
            public string SelectionKey => IsChild ? (ParentPath + "::" + Entry.Path) : Entry.Path;

            public FileListRow(ComparedFileEntry entry, string parentPath, int visibleChildCount, bool isExpanded)
            {
                Entry = entry;
                ParentPath = parentPath;
                VisibleChildCount = visibleChildCount;
                IsExpanded = isExpanded;
            }
        }

        private void OnFileListMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var idx = fileList.IndexFromPoint(e.Location);
            if (idx < 0 || idx >= fileList.Items.Count) return;
            var row = fileList.Items[idx] as FileListRow;
            if (row != null && !row.IsChild && row.VisibleChildCount > 0 && e.X <= 22)
            {
                ToggleParentExpanded(row.Entry.Path);
            }
        }

        private void OnFileListDoubleClick(object sender, MouseEventArgs e)
        {
            var idx = fileList.IndexFromPoint(e.Location);
            if (idx < 0 || idx >= fileList.Items.Count) return;
            var row = fileList.Items[idx] as FileListRow;
            if (row != null && !row.IsChild && row.VisibleChildCount > 0)
            {
                ToggleParentExpanded(row.Entry.Path);
            }
        }

        private void ToggleParentExpanded(string parentPath)
        {
            if (string.IsNullOrEmpty(parentPath)) return;
            if (!expandedParents.Remove(parentPath))
                expandedParents.Add(parentPath);
            PopulateFileList();
        }

        private void PopulateFileList()
        {
            var prevKey = (fileList.SelectedItem as FileListRow)?.SelectionKey;
            fileList.BeginUpdate();
            try
            {
                fileList.Items.Clear();
                if (currentResult != null)
                {
                    IEnumerable<ComparedFileEntry> files = currentResult.Files;
                    if (chkChangedFilesOnly.Checked)
                        files = files.Where(f => f.Status != FileDiffStatus.Identical);

                    foreach (var entry in files)
                    {
                        var visibleChildren = chkChangedFilesOnly.Checked
                            ? entry.Children.Where(c => c.Status != FileDiffStatus.Identical).ToList()
                            : entry.Children;
                        var isExpanded = visibleChildren.Count > 0 && expandedParents.Contains(entry.Path);
                        fileList.Items.Add(new FileListRow(entry, null, visibleChildren.Count, isExpanded));
                        if (isExpanded)
                        {
                            foreach (var child in visibleChildren)
                                fileList.Items.Add(new FileListRow(child, entry.Path, 0, false));
                        }
                    }
                }
            }
            finally
            {
                fileList.EndUpdate();
            }

            if (fileList.Items.Count > 0)
            {
                var idx = 0;
                if (!string.IsNullOrEmpty(prevKey))
                {
                    for (var i = 0; i < fileList.Items.Count; i++)
                    {
                        if (string.Equals(((FileListRow)fileList.Items[i]).SelectionKey, prevKey, StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                fileList.SelectedIndex = idx;
            }
            else
            {
                RenderSelectedFileDiff();
            }
        }

        private void DrawFileListItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= fileList.Items.Count) return;
            var row = fileList.Items[e.Index] as FileListRow;
            if (row == null) return;
            var entry = row.Entry;

            var dark = AppTheme.IsDark;
            var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            var baseBg = dark ? AppTheme.Surface : AppTheme.LightSurface;
            var selBg = dark ? Color.FromArgb(46, 62, 82) : Color.FromArgb(222, 236, 252);
            var fg = dark ? AppTheme.Text : SystemColors.ControlText;
            var muted = dark ? AppTheme.Muted : AppTheme.LightMuted;

            Color dotColor;
            string subText;
            switch (entry.Status)
            {
                case FileDiffStatus.Modified:
                    dotColor = dark ? Color.FromArgb(245, 185, 66) : Color.FromArgb(200, 120, 0);
                    subText = $"+{entry.AddedLines} / -{entry.RemovedLines}";
                    break;
                case FileDiffStatus.OnlyInSource:
                    dotColor = AppTheme.AccentColor;
                    subText = $"Only in WS 1 (-{entry.RemovedLines})";
                    break;
                case FileDiffStatus.OnlyInTarget:
                    dotColor = dark ? Color.FromArgb(95, 200, 130) : Color.FromArgb(16, 124, 65);
                    subText = $"Only in WS 2 (+{entry.AddedLines})";
                    break;
                default:
                    dotColor = muted;
                    subText = "Identical";
                    break;
            }

            using (var br = new SolidBrush(baseBg))
                e.Graphics.FillRectangle(br, e.Bounds);

            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            if (row.IsChild)
            {
                var guideColor = dark ? Color.FromArgb(62, 68, 78) : Color.FromArgb(205, 212, 220);
                using (var guidePen = new Pen(guideColor))
                    e.Graphics.DrawLine(guidePen, e.Bounds.Left + 11, e.Bounds.Top, e.Bounds.Left + 11, e.Bounds.Bottom);

                if (selected)
                {
                    var pillRect = new Rectangle(e.Bounds.Left + 18, e.Bounds.Top + 2, Math.Max(10, e.Bounds.Width - 24), Math.Max(10, e.Bounds.Height - 4));
                    using (var pillPath = AppTheme.CreateRoundedRect(pillRect, 4))
                    using (var pillBr = new SolidBrush(selBg))
                        e.Graphics.FillPath(pillBr, pillPath);
                }

                var dotRect = new Rectangle(e.Bounds.Left + 26, e.Bounds.Top + 10, 7, 7);
                using (var dotBrush = new SolidBrush(dotColor))
                    e.Graphics.FillEllipse(dotBrush, dotRect);

                var textX = e.Bounds.Left + 39;
                var textW = Math.Max(20, e.Bounds.Width - 46);
                TextRenderer.DrawText(
                    e.Graphics, entry.Path, fileTitleFont,
                    new Rectangle(textX, e.Bounds.Top + 4, textW, 18),
                    fg, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(
                    e.Graphics, subText, fileSubFont,
                    new Rectangle(textX, e.Bounds.Top + 22, textW, 16),
                    muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                return;
            }

            if (selected)
            {
                using (var br = new SolidBrush(selBg))
                    e.Graphics.FillRectangle(br, e.Bounds);
            }

            var hasChildren = row.VisibleChildCount > 0;
            var leftOffset = hasChildren ? 12 : 0;

            if (hasChildren)
            {
                var cx = e.Bounds.Left + 10;
                var cy = e.Bounds.Top + 14;
                using (var chevPen = new Pen(muted, 1.35f)
                {
                    StartCap = System.Drawing.Drawing2D.LineCap.Round,
                    EndCap = System.Drawing.Drawing2D.LineCap.Round,
                    LineJoin = System.Drawing.Drawing2D.LineJoin.Round
                })
                {
                    if (row.IsExpanded)
                        e.Graphics.DrawLines(chevPen, new[] { new PointF(cx - 3.5f, cy - 1.5f), new PointF(cx, cy + 2f), new PointF(cx + 3.5f, cy - 1.5f) });
                    else
                        e.Graphics.DrawLines(chevPen, new[] { new PointF(cx - 1.5f, cy - 3.5f), new PointF(cx + 2f, cy), new PointF(cx - 1.5f, cy + 3.5f) });
                }
            }

            var pDotRect = new Rectangle(e.Bounds.Left + 10 + leftOffset, e.Bounds.Top + 10, 7, 7);
            using (var dotBrush = new SolidBrush(dotColor))
                e.Graphics.FillEllipse(dotBrush, pDotRect);

            var pTextX = e.Bounds.Left + 24 + leftOffset;
            var badgeW = 0;
            string badgeText = null;
            if (hasChildren)
            {
                badgeText = $"{row.VisibleChildCount} SQL";
                badgeW = TextRenderer.MeasureText(badgeText, badgeFont).Width + 10;
            }

            var pTextW = Math.Max(20, e.Bounds.Width - pTextX - (badgeW > 0 ? badgeW + 12 : 8));
            TextRenderer.DrawText(
                e.Graphics, entry.Path, fileTitleFont,
                new Rectangle(pTextX, e.Bounds.Top + 4, pTextW, 18),
                fg, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (badgeText != null)
            {
                var measuredTitleW = Math.Min(pTextW, TextRenderer.MeasureText(entry.Path, fileTitleFont).Width);
                var badgeX = Math.Min(e.Bounds.Right - badgeW - 6, pTextX + measuredTitleW + 6);
                var badgeRect = new Rectangle(badgeX, e.Bounds.Top + 5, badgeW, 16);
                var badgeBg = dark ? Color.FromArgb(48, 54, 66) : Color.FromArgb(228, 232, 238);
                using (var badgePath = AppTheme.CreateRoundedRect(badgeRect, 3))
                using (var badgeBr = new SolidBrush(badgeBg))
                    e.Graphics.FillPath(badgeBr, badgePath);
                TextRenderer.DrawText(
                    e.Graphics, badgeText, badgeFont, badgeRect, muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            TextRenderer.DrawText(
                e.Graphics, subText, fileSubFont,
                new Rectangle(pTextX, e.Bounds.Top + 22, Math.Max(20, e.Bounds.Width - pTextX - 8), 16),
                muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void ApplyDiffEditorTheme(Scintilla ed, bool isSql, bool isJson)
        {
            var dark = AppTheme.IsDark;
            var editorBg = dark ? Color.FromArgb(24, 27, 32) : SystemColors.Window;
            var gutterBg = dark ? Color.FromArgb(20, 23, 28) : Color.FromArgb(246, 247, 249);
            var fg = dark ? AppTheme.Text : SystemColors.ControlText;
            var numFg = dark ? AppTheme.Muted : AppTheme.LightMuted;
            var selBg = dark ? Color.FromArgb(46, 76, 118) : Color.FromArgb(185, 215, 248);

            var modBg = dark ? Color.FromArgb(66, 54, 20) : Color.FromArgb(255, 244, 200);
            var remBg = dark ? Color.FromArgb(72, 28, 32) : Color.FromArgb(255, 224, 226);
            var addBg = dark ? Color.FromArgb(22, 62, 38) : Color.FromArgb(218, 246, 224);
            var emptyBg = dark ? Color.FromArgb(30, 34, 40) : Color.FromArgb(242, 244, 247);

            ed.StyleResetDefault();
            ed.Styles[Style.Default].Font = codeFont.Name;
            ed.Styles[Style.Default].SizeF = codeFont.Size;
            ed.Styles[Style.Default].BackColor = editorBg;
            ed.Styles[Style.Default].ForeColor = fg;
            ed.StyleClearAll();

            ed.Styles[Style.LineNumber].BackColor = gutterBg;
            ed.Styles[Style.LineNumber].ForeColor = numFg;
            ed.SetSelectionBackColor(true, selBg);
            ed.CaretForeColor = fg;

            ed.Markers[MarkerModified].Symbol = MarkerSymbol.Background;
            ed.Markers[MarkerModified].SetBackColor(modBg);
            ed.Markers[MarkerRemoved].Symbol = MarkerSymbol.Background;
            ed.Markers[MarkerRemoved].SetBackColor(remBg);
            ed.Markers[MarkerAdded].Symbol = MarkerSymbol.Background;
            ed.Markers[MarkerAdded].SetBackColor(addBg);
            ed.Markers[MarkerEmpty].Symbol = MarkerSymbol.Background;
            ed.Markers[MarkerEmpty].SetBackColor(emptyBg);

            var kwColor = dark ? Color.FromArgb(86, 156, 214) : Color.FromArgb(0, 0, 220);
            var strColor = dark ? Color.FromArgb(206, 145, 120) : Color.FromArgb(163, 21, 21);
            var cmtColor = dark ? Color.FromArgb(106, 153, 85) : Color.FromArgb(0, 128, 0);
            var numColor = dark ? Color.FromArgb(181, 206, 168) : Color.FromArgb(9, 134, 88);
            var propColor = dark ? Color.FromArgb(156, 220, 254) : Color.FromArgb(4, 81, 165);

            if (isSql)
            {
                ed.Lexer = Lexer.Sql;
                ed.SetKeywords(0, SqlKeywordsString);
                ed.Styles[Style.Sql.Default].ForeColor = fg;
                ed.Styles[Style.Sql.Identifier].ForeColor = fg;
                ed.Styles[Style.Sql.Word].ForeColor = kwColor;
                ed.Styles[Style.Sql.Word2].ForeColor = kwColor;
                ed.Styles[Style.Sql.Number].ForeColor = numColor;
                ed.Styles[Style.Sql.String].ForeColor = strColor;
                ed.Styles[Style.Sql.Character].ForeColor = strColor;
                ed.Styles[Style.Sql.Operator].ForeColor = fg;
                ed.Styles[Style.Sql.Comment].ForeColor = cmtColor;
                ed.Styles[Style.Sql.Comment].Italic = true;
                ed.Styles[Style.Sql.CommentLine].ForeColor = cmtColor;
                ed.Styles[Style.Sql.CommentLine].Italic = true;
                ed.Styles[Style.Sql.CommentDoc].ForeColor = cmtColor;
                ed.Styles[Style.Sql.CommentDoc].Italic = true;
            }
            else if (isJson)
            {
                ed.Lexer = Lexer.Json;
                ed.Styles[Style.Json.Default].ForeColor = fg;
                ed.Styles[Style.Json.PropertyName].ForeColor = propColor;
                ed.Styles[Style.Json.String].ForeColor = strColor;
                ed.Styles[Style.Json.Number].ForeColor = numColor;
                ed.Styles[Style.Json.Keyword].ForeColor = kwColor;
                ed.Styles[Style.Json.Operator].ForeColor = fg;
                ed.Styles[Style.Json.LineComment].ForeColor = cmtColor;
                ed.Styles[Style.Json.BlockComment].ForeColor = cmtColor;
            }
            else
            {
                ed.Lexer = Lexer.Null;
            }
        }

        private void SetPlainEditorMessage(Scintilla ed, string message)
        {
            ed.ReadOnly = false;
            try
            {
                ed.Lexer = Lexer.Null;
                ed.Text = message ?? string.Empty;
                ed.MarkerDeleteAll(-1);
                ed.Margins[0].Width = 0;
                ed.FirstVisibleLine = 0;
                ed.XOffset = 0;
            }
            finally
            {
                ed.ReadOnly = true;
            }
        }

        private void RenderSelectedFileDiff()
        {
            var entry = (fileList.SelectedItem as FileListRow)?.Entry;
            if (entry == null)
            {
                btnCopySource.Visible = false;
                btnCopyTarget.Visible = false;
                rulerSource.SetLines(Array.Empty<DiffLineKind>());
                rulerTarget.SetLines(Array.Empty<DiffLineKind>());
                var msg = (currentResult != null && currentResult.Files.Count > 0 && chkChangedFilesOnly.Checked)
                    ? "No differences found between the selected objects."
                    : string.Empty;
                SetPlainEditorMessage(edSource, msg);
                SetPlainEditorMessage(edTarget, msg);
                return;
            }

            btnCopySource.Visible = !string.IsNullOrEmpty(entry.SourceContent);
            btnCopyTarget.Visible = !string.IsNullOrEmpty(entry.TargetContent);
            PositionFloatingCopyButton(sourceCodeBorder, rulerSource, btnCopySource);
            PositionFloatingCopyButton(targetCodeBorder, rulerTarget, btnCopyTarget);

            var linesToShow = chkChangedLinesOnly.Checked
                ? entry.Lines.Where(l => l.IsChanged).ToList()
                : entry.Lines;

            if (linesToShow.Count == 0)
            {
                rulerSource.SetLines(Array.Empty<DiffLineKind>());
                rulerTarget.SetLines(Array.Empty<DiffLineKind>());
                SetPlainEditorMessage(edSource, "(No changed lines in this file)");
                SetPlainEditorMessage(edTarget, "(No changed lines in this file)");
                return;
            }

            var isSql = entry.IsSql;
            var isJson = entry.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
            ApplyDiffEditorTheme(edSource, isSql, isJson);
            ApplyDiffEditorTheme(edTarget, isSql, isJson);

            var count = linesToShow.Count;
            var leftKinds = new DiffLineKind[count];
            var rightKinds = new DiffLineKind[count];
            var sbLeft = new StringBuilder(count * 48);
            var sbRight = new StringBuilder(count * 48);
            var maxNum = 99;

            for (var i = 0; i < count; i++)
            {
                var l = linesToShow[i];
                leftKinds[i] = l.LeftKind;
                rightKinds[i] = l.RightKind;
                if (l.LeftLineNumber.HasValue && l.LeftLineNumber.Value > maxNum) maxNum = l.LeftLineNumber.Value;
                if (l.RightLineNumber.HasValue && l.RightLineNumber.Value > maxNum) maxNum = l.RightLineNumber.Value;

                if (i > 0)
                {
                    sbLeft.Append('\n');
                    sbRight.Append('\n');
                }
                sbLeft.Append(l.LeftText ?? string.Empty);
                sbRight.Append(l.RightText ?? string.Empty);
            }

            var marginSample = new string('9', Math.Max(2, maxNum.ToString().Length));
            var marginW = Math.Max(34, edSource.TextWidth(Style.LineNumber, marginSample) + 14);

            PopulateDiffEditor(edSource, sbLeft.ToString(), linesToShow, isLeft: true, marginW);
            PopulateDiffEditor(edTarget, sbRight.ToString(), linesToShow, isLeft: false, marginW);

            rulerSource.SetLines(leftKinds);
            rulerTarget.SetLines(rightKinds);
            UpdateRulerViewports();
        }

        private static void PopulateDiffEditor(Scintilla ed, string text, List<AlignedDiffLine> lines, bool isLeft, int marginWidth)
        {
            ed.ReadOnly = false;
            try
            {
                ed.Text = text;
                ed.MarkerDeleteAll(-1);
                ed.Margins[0].Width = marginWidth;

                var count = Math.Min(lines.Count, ed.Lines.Count);
                for (var i = 0; i < count; i++)
                {
                    var row = lines[i];
                    var lineNum = isLeft ? row.LeftLineNumber : row.RightLineNumber;
                    var kind = isLeft ? row.LeftKind : row.RightKind;
                    var line = ed.Lines[i];

                    if (lineNum.HasValue)
                    {
                        line.MarginText = lineNum.Value.ToString();
                        line.MarginStyle = Style.LineNumber;
                    }

                    switch (kind)
                    {
                        case DiffLineKind.Modified: line.MarkerAdd(MarkerModified); break;
                        case DiffLineKind.Removed: line.MarkerAdd(MarkerRemoved); break;
                        case DiffLineKind.Added: line.MarkerAdd(MarkerAdded); break;
                        case DiffLineKind.Empty: line.MarkerAdd(MarkerEmpty); break;
                    }
                }

                ed.FirstVisibleLine = 0;
                ed.XOffset = 0;
                ed.SetEmptySelection(0);
            }
            finally
            {
                ed.ReadOnly = true;
            }
        }

        private void OnEditorUpdateUI(Scintilla source, Scintilla target, UpdateUIEventArgs e)
        {
            if (syncingScroll) return;
            if ((e.Change & (UpdateChange.VScroll | UpdateChange.HScroll)) == 0) return;

            syncingScroll = true;
            try
            {
                if ((e.Change & UpdateChange.VScroll) != 0 && target.FirstVisibleLine != source.FirstVisibleLine)
                    target.FirstVisibleLine = source.FirstVisibleLine;
                if ((e.Change & UpdateChange.HScroll) != 0 && target.XOffset != source.XOffset)
                    target.XOffset = source.XOffset;
            }
            finally
            {
                syncingScroll = false;
                UpdateRulerViewports();
            }
        }

        private void OnDiffMouseWheel(object sender, MouseEventArgs e)
        {
            if (e is HandledMouseEventArgs hme) hme.Handled = true;
            var delta = e.Delta > 0 ? -4 : 4;
            var vis = Math.Max(1, edSource.LinesOnScreen);
            var maxTop = Math.Max(0, edSource.Lines.Count - vis);
            var nextTop = Math.Max(0, Math.Min(maxTop, edSource.FirstVisibleLine + delta));

            syncingScroll = true;
            try
            {
                edSource.FirstVisibleLine = nextTop;
                edTarget.FirstVisibleLine = nextTop;
            }
            finally
            {
                syncingScroll = false;
                UpdateRulerViewports();
            }
        }

        private void ScrollBothToLine(int targetLine)
        {
            var vis = Math.Max(1, edSource.LinesOnScreen);
            var maxTop = Math.Max(0, edSource.Lines.Count - vis);
            var desiredTop = Math.Max(0, Math.Min(maxTop, targetLine - vis / 2));

            syncingScroll = true;
            try
            {
                edSource.FirstVisibleLine = desiredTop;
                edTarget.FirstVisibleLine = desiredTop;
            }
            finally
            {
                syncingScroll = false;
                UpdateRulerViewports();
            }
        }

        private void UpdateRulerViewports()
        {
            rulerSource.SetViewport(edSource.FirstVisibleLine, edSource.LinesOnScreen, edSource.Lines.Count);
            rulerTarget.SetViewport(edTarget.FirstVisibleLine, edTarget.LinesOnScreen, edTarget.Lines.Count);
        }

        private async void CopySideContent(bool isSource)
        {
            var entry = (fileList.SelectedItem as FileListRow)?.Entry;
            if (entry == null) return;
            var content = isSource ? entry.SourceContent : entry.TargetContent;
            if (string.IsNullOrEmpty(content)) return;

            try
            {
                Clipboard.SetText(content);
                var btn = isSource ? btnCopySource : btnCopyTarget;
                var border = isSource ? sourceCodeBorder : targetCodeBorder;
                var ruler = isSource ? rulerSource : rulerTarget;

                btn.Text = "Copied!";
                PositionFloatingCopyButton(border, ruler, btn);
                await Task.Delay(1400);
                if (!IsDisposed)
                {
                    btn.Text = "Copy";
                    PositionFloatingCopyButton(border, ruler, btn);
                }
            }
            catch
            {
            }
        }

        private PowerBiWorkspaceItem GetSelectedWorkspace(bool isSource)
        {
            var combo = isSource ? cmbSourceWorkspace : cmbTargetWorkspace;
            var idx = combo.SelectedIndex;
            return idx >= 0 && idx < workspaces.Count ? workspaces[idx] : null;
        }

        private FabricWorkspaceItem GetSelectedItem(bool isSource)
        {
            var combo = isSource ? cmbSourceObject : cmbTargetObject;
            var list = isSource ? sourceItems : targetItems;
            var idx = combo.SelectedIndex;
            return idx >= 0 && idx < list.Count ? list[idx] : null;
        }

        private void UpdateActionStates()
        {
            var signedIn = pbiService?.IsSignedIn == true;
            var hasSrc = GetSelectedItem(isSource: true) != null;
            var hasDst = GetSelectedItem(isSource: false) != null;
            btnCompare.Enabled = signedIn && !isComparing && hasSrc && hasDst;
            btnSwap.Enabled = signedIn && !isComparing && (GetSelectedWorkspace(true) != null || GetSelectedWorkspace(false) != null);
            btnRefreshWorkspaces.Enabled = signedIn && !isComparing;
        }

        private sealed class DiffOverviewRuler : Control
        {
            private DiffLineKind[] lines = Array.Empty<DiffLineKind>();
            private int viewportStart;
            private int viewportCount;
            private int viewportTotal;
            private bool dragging;

            public event EventHandler<int> LineClicked;

            public DiffOverviewRuler()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Cursor = Cursors.Hand;
                Width = 14;
            }

            public void SetLines(DiffLineKind[] lineKinds)
            {
                lines = lineKinds ?? Array.Empty<DiffLineKind>();
                viewportStart = 0;
                viewportCount = 0;
                viewportTotal = lines.Length;
                Invalidate();
            }

            public void SetViewport(int firstVisibleLine, int visibleLineCount, int totalLines)
            {
                var safeTotal = totalLines > 0 ? totalLines : lines.Length;
                if (viewportStart == firstVisibleLine && viewportCount == visibleLineCount && viewportTotal == safeTotal) return;
                viewportStart = Math.Max(0, firstVisibleLine);
                viewportCount = Math.Max(0, visibleLineCount);
                viewportTotal = Math.Max(1, safeTotal);
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || lines.Length == 0) return;
                dragging = true;
                EmitLineAtY(e.Y);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (dragging && lines.Length > 0)
                    EmitLineAtY(e.Y);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                dragging = false;
            }

            private void EmitLineAtY(int y)
            {
                var total = Math.Max(lines.Length, viewportTotal);
                if (total == 0 || Height <= 4) return;
                var usableH = Math.Max(1, Height - 4);
                var ratio = Math.Max(0.0, Math.Min(1.0, (double)(y - 2) / usableH));
                var lineIdx = Math.Max(0, Math.Min(total - 1, (int)Math.Round(ratio * (total - 1))));
                LineClicked?.Invoke(this, lineIdx);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var dark = AppTheme.IsDark;
                var bg = dark ? Color.FromArgb(20, 23, 28) : Color.FromArgb(244, 245, 247);
                var border = dark ? AppTheme.Border : AppTheme.LightBorder;
                var g = e.Graphics;

                using (var br = new SolidBrush(bg))
                    g.FillRectangle(br, ClientRectangle);

                using (var pen = new Pen(border))
                    g.DrawLine(pen, 0, 0, 0, Height);

                if (lines.Length == 0 || Height <= 4) return;

                var total = lines.Length;
                var usableH = Math.Max(1, Height - 4);

                // Draw viewport thumb using exact RichEdit line metrics
                var vpDenom = Math.Max(1, viewportTotal > 0 ? viewportTotal : total);
                if (viewportCount > 0)
                {
                    var vpTop = 2 + (int)Math.Round((double)viewportStart / vpDenom * usableH);
                    var vpBottom = 2 + (int)Math.Round((double)Math.Min(vpDenom, viewportStart + viewportCount) / vpDenom * usableH);
                    var vpH = Math.Max(14, vpBottom - vpTop);
                    if (vpTop + vpH > Height - 2) vpTop = Math.Max(2, Height - 2 - vpH);
                    var vpColor = dark ? Color.FromArgb(56, 255, 255, 255) : Color.FromArgb(42, 0, 0, 0);
                    using (var vpBr = new SolidBrush(vpColor))
                        g.FillRectangle(vpBr, 1, vpTop, Math.Max(2, Width - 2), vpH);
                }

                // Draw contiguous change markers aligned to the same [2 .. Height - 2] coordinate space
                var modColor = dark ? Color.FromArgb(242, 184, 52) : Color.FromArgb(214, 145, 0);
                var addColor = dark ? Color.FromArgb(72, 194, 112) : Color.FromArgb(28, 152, 78);
                var remColor = dark ? Color.FromArgb(228, 92, 92) : Color.FromArgb(204, 52, 58);

                using (var modBr = new SolidBrush(modColor))
                using (var addBr = new SolidBrush(addColor))
                using (var remBr = new SolidBrush(remColor))
                {
                    var i = 0;
                    while (i < total)
                    {
                        var kind = lines[i];
                        if (kind != DiffLineKind.Modified && kind != DiffLineKind.Added && kind != DiffLineKind.Removed)
                        {
                            i++;
                            continue;
                        }

                        var start = i;
                        while (i < total && lines[i] == kind) i++;
                        var end = i;

                        var y1 = 2 + (int)Math.Round((double)start / total * usableH);
                        var y2 = 2 + (int)Math.Round((double)end / total * usableH);
                        var h = Math.Max(3, y2 - y1);
                        if (y1 + h > Height - 2) y1 = Math.Max(2, Height - 2 - h);

                        var br = kind == DiffLineKind.Modified ? modBr
                            : kind == DiffLineKind.Added ? addBr
                            : remBr;

                        g.FillRectangle(br, 3, y1, Math.Max(2, Width - 5), h);
                    }
                }
            }
        }
    }
}
