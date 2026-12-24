using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.UI.Extensions;
using TabularEditor.UIServices;

namespace TabularEditor.UI
{
    internal sealed class SearchableDropdown<T> : Control where T : class
    {
        private readonly ToolStripDropDown popup = new ToolStripDropDown
        {
            Padding = new Padding(1),
            Margin = Padding.Empty,
            AutoClose = true,
            DropShadowEnabled = false
        };
        private readonly Panel popupContent = new Panel { Padding = new Padding(6) };
        private readonly Panel searchHost = new Panel { Dock = DockStyle.Top, Height = 28 };
        private readonly TextBox searchBox = new TextBox { BorderStyle = BorderStyle.None };
        private sealed class FlickerFreeListBox : ListBox
        {
            private const int WM_ERASEBKGND = 0x0014;

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_ERASEBKGND)
                {
                    // OnDrawItem paints the full bounds of every visible item; only erase the empty region below the last item.
                    var lastIdx = Items.Count - 1;
                    int emptyTop = 0;
                    if (lastIdx >= 0)
                    {
                        var lastRect = GetItemRectangle(lastIdx);
                        emptyTop = Math.Max(0, lastRect.Bottom);
                    }
                    if (emptyTop < ClientSize.Height)
                    {
                        using (var g = Graphics.FromHdc(m.WParam))
                        using (var brush = new SolidBrush(BackColor))
                        {
                            g.FillRectangle(brush, 0, emptyTop, ClientSize.Width, ClientSize.Height - emptyTop);
                        }
                    }
                    m.Result = (IntPtr)1;
                    return;
                }
                base.WndProc(ref m);
            }
        }

        private readonly ListBox listBox = new FlickerFreeListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            IntegralHeight = false
        };
        private readonly ToolStripControlHost popupHost;

        private List<T> allItems = new List<T>();
        private List<T> filteredItems = new List<T>();
        private T selectedItem;
        private string placeholder = "Select...";
        private string statusText;
        private bool hovered;
        private int hoveredListIndex = -1;
        private string pendingInitialSearch;

        public event EventHandler SelectedItemChanged;

        public SearchableDropdown()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Height = AppTheme.InputHeight;
            Cursor = Cursors.Hand;

            searchHost.Controls.Add(searchBox);
            searchHost.Paint += PaintSearchHost;
            searchHost.Click += (s, e) => searchBox.Focus();
            searchHost.Layout += (s, e) => CenterSearchBox();
            searchHost.SizeChanged += (s, e) => CenterSearchBox();
            searchBox.FontChanged += (s, e) => CenterSearchBox();
            var spacer = new Panel { Dock = DockStyle.Top, Height = 5 };
            popupContent.Controls.Add(listBox);
            popupContent.Controls.Add(spacer);
            popupContent.Controls.Add(searchHost);

            popupHost = new ToolStripControlHost(popupContent)
            {
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                AutoSize = false
            };
            popup.Items.Add(popupHost);
            popup.Opened += (s, e) =>
            {
                AppTheme.ApplyScrollBarTheme(listBox);
                searchBox.Text = pendingInitialSearch ?? string.Empty;
                pendingInitialSearch = null;
                searchBox.SelectionStart = searchBox.TextLength;
                searchBox.SelectionLength = 0;
                ApplyFilter();
                searchBox.Focus();
            };
            popup.Closed += (s, e) =>
            {
                hoveredListIndex = -1;
                Invalidate();
            };

            searchBox.TextChanged += (s, e) => ApplyFilter();
            searchBox.KeyDown += OnSearchKeyDown;
            searchBox.GotFocus += (s, e) => searchHost.Invalidate();
            searchBox.LostFocus += (s, e) => searchHost.Invalidate();

            listBox.ItemHeight = 24;
            listBox.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(listBox);
            listBox.DrawItem += OnDrawListItem;
            listBox.MouseMove += OnListMouseMove;
            listBox.MouseLeave += (s, e) =>
            {
                var prev = hoveredListIndex;
                hoveredListIndex = -1;
                InvalidateListItem(prev);
            };
            listBox.MouseClick += (s, e) => CommitSelectionFromIndex(listBox.IndexFromPoint(e.Location));
            listBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    CommitSelectionFromIndex(listBox.SelectedIndex);
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    popup.Close();
                    e.Handled = true;
                }
            };

            Disposed += (s, e) => popup.Dispose();
            ApplyTheme();
        }

        public string Placeholder
        {
            get => placeholder;
            set { placeholder = value ?? string.Empty; Invalidate(); }
        }

        public string StatusText
        {
            get => statusText;
            set { statusText = value; Invalidate(); }
        }

        public T SelectedItem
        {
            get => selectedItem;
            set
            {
                if (ReferenceEquals(selectedItem, value)) return;
                selectedItem = value;
                Invalidate();
            }
        }

        public void SetItems(IEnumerable<T> items, T keepSelected = null)
        {
            allItems = items?.ToList() ?? new List<T>();
            selectedItem = keepSelected != null && allItems.Contains(keepSelected) ? keepSelected : null;
            statusText = null;
            ApplyFilter();
            Invalidate();
        }

        public void ClearSelection()
        {
            if (selectedItem == null) return;
            selectedItem = null;
            Invalidate();
        }

        public void ClearItems()
        {
            allItems.Clear();
            filteredItems.Clear();
            selectedItem = null;
            statusText = null;
            listBox.Items.Clear();
            Invalidate();
        }

        public void ApplyTheme()
        {
            popup.BackColor = AppTheme.ControlBorderColor;
            popupContent.BackColor = AppTheme.ElevatedBackColor;
            searchHost.BackColor = popupContent.BackColor;
            searchBox.BackColor = AppTheme.InputBackColor;
            searchBox.ForeColor = AppTheme.TextPrimaryColor;
            CenterSearchBox();
            listBox.BackColor = AppTheme.ElevatedBackColor;
            listBox.ForeColor = AppTheme.TextPrimaryColor;
            AppTheme.ApplyScrollBarTheme(listBox);
            searchBox.SetCueBanner("Search...");
            Invalidate();
            popupContent.Invalidate(true);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            Focus();
            TogglePopup();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled) return;
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                TogglePopup();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!Enabled || popup.Visible || char.IsControl(e.KeyChar)) return;
            pendingInitialSearch = e.KeyChar.ToString();
            TogglePopup();
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var highContrast = SystemInformation.HighContrast;
            var bg = !Enabled
                ? (highContrast ? SystemColors.Control : AppTheme.SubtleBackColor)
                : (popup.Visible || hovered)
                    ? (highContrast ? SystemColors.Highlight : AppTheme.HoverBackColor)
                    : AppTheme.InputBackColor;
            var border = (popup.Visible || Focused)
                ? AppTheme.FocusBorderColor
                : hovered
                    ? (highContrast ? SystemColors.HighlightText : AppTheme.StrongBorderColor)
                    : AppTheme.ControlBorderColor;

            e.Graphics.Clear(Parent?.BackColor ?? AppTheme.SubtleBackColor);
            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            var prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var path = AppTheme.CreateRoundedRect(rect, AppTheme.CornerRadiusMedium))
                {
                    using (var fill = new SolidBrush(bg))
                        e.Graphics.FillPath(fill, path);
                    using (var pen = new Pen(border, (popup.Visible || Focused) ? 1.5f : 1f))
                        e.Graphics.DrawPath(pen, path);
                }

                // Draw chevron arrow on the right
                var arrowColor = !Enabled
                    ? AppTheme.TextDisabledColor
                    : (highContrast && (popup.Visible || hovered))
                        ? SystemColors.HighlightText
                        : AppTheme.TextSecondaryColor;
                var cx = Width - 13;
                var cy = Height / 2;
                using (var pen = new Pen(arrowColor, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    e.Graphics.DrawLines(pen, new[] { new PointF(cx - 3.5f, cy - 1.5f), new PointF(cx, cy + 2f), new PointF(cx + 3.5f, cy - 1.5f) });
            }
            finally
            {
                e.Graphics.SmoothingMode = prev;
            }

            var display = !string.IsNullOrEmpty(statusText)
                ? statusText
                : selectedItem != null ? selectedItem.ToString() : placeholder;
            var isMuted = !Enabled || !string.IsNullOrEmpty(statusText) || selectedItem == null;
            var textColor = !Enabled
                ? AppTheme.TextDisabledColor
                : (highContrast && (popup.Visible || hovered))
                    ? SystemColors.HighlightText
                    : isMuted
                        ? AppTheme.TextMutedColor
                        : AppTheme.TextPrimaryColor;

            var textBounds = new Rectangle(8, 1, Math.Max(0, Width - 28), Math.Max(0, Height - 2));
            TextRenderer.DrawText(e.Graphics, display, Font, textBounds, textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        private void TogglePopup()
        {
            if (popup.Visible)
            {
                popup.Close();
                return;
            }
            if (allItems.Count == 0 && !string.IsNullOrEmpty(statusText)) return;

            var scale = DeviceDpi / 96.0;
            listBox.ItemHeight = Math.Max(22, (int)Math.Round(24 * scale));
            var popupWidth = Math.Max(Width, (int)Math.Round(250 * scale));
            var visibleRows = Math.Max(1, Math.Min(10, Math.Max(filteredItems.Count, allItems.Count)));
            var popupHeight = searchHost.Height + 5 + visibleRows * listBox.ItemHeight + 14;
            popupContent.Size = new Size(popupWidth, popupHeight);
            popupHost.Size = popupContent.Size;
            ApplyTheme();
            popup.Show(this, new Point(0, Height + 2));
        }

        private void ApplyFilter()
        {
            var term = (searchBox.Text ?? string.Empty).Trim();
            filteredItems = string.IsNullOrEmpty(term)
                ? allItems.ToList()
                : allItems.Where(item => item.ToString().IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            listBox.BeginUpdate();
            try
            {
                listBox.Items.Clear();
                foreach (var item in filteredItems)
                    listBox.Items.Add(item);

                if (selectedItem != null)
                {
                    var idx = filteredItems.IndexOf(selectedItem);
                    if (idx >= 0) listBox.SelectedIndex = idx;
                    else if (filteredItems.Count > 0) listBox.SelectedIndex = 0;
                }
                else if (filteredItems.Count > 0)
                {
                    listBox.SelectedIndex = 0;
                }
            }
            finally
            {
                listBox.EndUpdate();
            }
        }

        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down)
            {
                if (listBox.Items.Count > 0)
                    listBox.SelectedIndex = Math.Min(listBox.Items.Count - 1, listBox.SelectedIndex + 1);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up)
            {
                if (listBox.Items.Count > 0)
                    listBox.SelectedIndex = Math.Max(0, listBox.SelectedIndex - 1);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                CommitSelectionFromIndex(listBox.SelectedIndex);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                popup.Close();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void CommitSelectionFromIndex(int index)
        {
            if (index < 0 || index >= filteredItems.Count) return;
            var chosen = filteredItems[index];
            popup.Close();
            var changed = !ReferenceEquals(selectedItem, chosen);
            selectedItem = chosen;
            Invalidate();
            if (changed) SelectedItemChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnListMouseMove(object sender, MouseEventArgs e)
        {
            var idx = listBox.IndexFromPoint(e.Location);
            if (idx != hoveredListIndex)
            {
                var prev = hoveredListIndex;
                hoveredListIndex = idx;
                InvalidateListItem(prev);
                InvalidateListItem(idx);
            }
        }

        private void InvalidateListItem(int index)
        {
            if (index >= 0 && index < listBox.Items.Count)
                listBox.Invalidate(listBox.GetItemRectangle(index));
        }

        private void OnDrawListItem(object sender, DrawItemEventArgs e)
        {
            var highContrast = SystemInformation.HighContrast;
            var bg = AppTheme.ElevatedBackColor;
            using (var clear = new SolidBrush(bg))
                e.Graphics.FillRectangle(clear, e.Bounds);

            if (e.Index < 0 || e.Index >= filteredItems.Count) return;

            var isSelected = (e.State & DrawItemState.Selected) != 0;
            var isHovered = e.Index == hoveredListIndex;
            if (isSelected || isHovered)
            {
                var fill = highContrast
                    ? SystemColors.Highlight
                    : isSelected
                        ? AppTheme.SelectionBackColor
                        : AppTheme.HoverBackColor;
                var pill = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 1, Math.Max(1, e.Bounds.Width - 5), Math.Max(1, e.Bounds.Height - 2));
                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(pill, AppTheme.CornerRadiusSmall))
                    using (var brush = new SolidBrush(fill))
                        e.Graphics.FillPath(brush, path);
                }
                finally
                {
                    e.Graphics.SmoothingMode = prev;
                }
            }

            var textColor = highContrast
                ? ((isSelected || isHovered) ? SystemColors.HighlightText : SystemColors.WindowText)
                : AppTheme.TextPrimaryColor;
            var textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, filteredItems[e.Index].ToString(), Font, textRect, textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        private void CenterSearchBox()
        {
            const int padX = 8;
            var tbHeight = searchBox.PreferredHeight;
            var y = Math.Max(2, (searchHost.Height - tbHeight) / 2);
            searchBox.SetBounds(padX, y, Math.Max(20, searchHost.Width - padX * 2), tbHeight);
        }

        private void PaintSearchHost(object sender, PaintEventArgs e)
        {
            var rect = new Rectangle(0, 0, Math.Max(1, searchHost.Width - 1), Math.Max(1, searchHost.Height - 1));
            var prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var path = AppTheme.CreateRoundedRect(rect, AppTheme.CornerRadiusMedium))
                {
                    using (var fill = new SolidBrush(AppTheme.InputBackColor))
                        e.Graphics.FillPath(fill, path);
                    using (var pen = new Pen(searchBox.Focused ? AppTheme.FocusBorderColor : AppTheme.ControlBorderColor, searchBox.Focused ? 1.5f : 1f))
                        e.Graphics.DrawPath(pen, path);
                }
            }
            finally
            {
                e.Graphics.SmoothingMode = prev;
            }
        }
    }

    internal sealed class PowerBiBrowserPanel : UserControl
    {
        private readonly PowerBiWorkspaceService service;
        private readonly Label lblWorkspace = new Label { Text = "Workspace", AutoSize = true };
        private readonly Label lblModel = new Label { Text = "Semantic model", AutoSize = true };
        private readonly Button btnRefresh = new Button
        {
            FlatStyle = FlatStyle.Flat,
            Size = new Size(22, 22),
            Cursor = Cursors.Hand,
            TabStop = false,
            AccessibleName = "Refresh workspaces"
        };
        private readonly SearchableDropdown<PowerBiWorkspaceItem> workspaceDropdown = new SearchableDropdown<PowerBiWorkspaceItem>
        {
            Placeholder = "Select workspace..."
        };
        private readonly SearchableDropdown<PowerBiSemanticModelItem> modelDropdown = new SearchableDropdown<PowerBiSemanticModelItem>
        {
            Placeholder = "Select semantic model...",
            Enabled = false
        };
        private readonly ToolTip toolTip = new ToolTip();

        private int workspaceLoadGeneration;
        private int modelLoadGeneration;

        public event EventHandler<(PowerBiWorkspaceItem Workspace, PowerBiSemanticModelItem Model)> ModelSelected;

        public PowerBiBrowserPanel(PowerBiWorkspaceService service)
        {
            this.service = service;
            Dock = DockStyle.Top;
            Visible = false;
            Padding = new Padding(8, 6, 8, 8);

            btnRefresh.FlatAppearance.BorderSize = 0;
            btnRefresh.Click += async (s, e) => await LoadWorkspacesAsync(preserveSelection: true);
            toolTip.SetToolTip(btnRefresh, "Refresh workspaces and semantic models");

            workspaceDropdown.SelectedItemChanged += async (s, e) => await OnWorkspaceChangedAsync();
            modelDropdown.SelectedItemChanged += OnModelChanged;

            Controls.Add(lblWorkspace);
            Controls.Add(btnRefresh);
            Controls.Add(workspaceDropdown);
            Controls.Add(lblModel);
            Controls.Add(modelDropdown);

            Disposed += (s, e) => toolTip.Dispose();
            LayoutControls();
            ApplyTheme();
        }

        public void ApplyTheme()
        {
            BackColor = AppTheme.PaneHeaderBackColor;
            var labelColor = AppTheme.TextSecondaryColor;
            lblWorkspace.ForeColor = labelColor;
            lblModel.ForeColor = labelColor;
            lblWorkspace.BackColor = BackColor;
            lblModel.BackColor = BackColor;

            btnRefresh.BackColor = BackColor;
            btnRefresh.FlatAppearance.MouseOverBackColor = AppTheme.HoverBackColor;
            btnRefresh.FlatAppearance.MouseDownBackColor = AppTheme.SelectionBackColor;
            btnRefresh.Image = ModernIcons.Get(IconKind.Refresh, 14);

            workspaceDropdown.ApplyTheme();
            modelDropdown.ApplyTheme();
            AppTheme.ApplyToolTip(toolTip);
            Invalidate();
        }

        public void Reset()
        {
            workspaceLoadGeneration++;
            modelLoadGeneration++;
            workspaceDropdown.ClearItems();
            modelDropdown.ClearItems();
            modelDropdown.Enabled = false;
        }

        public async Task LoadWorkspacesAsync(bool preserveSelection = false)
        {
            var gen = ++workspaceLoadGeneration;
            var previousWorkspaceId = preserveSelection ? workspaceDropdown.SelectedItem?.Id : null;
            workspaceDropdown.StatusText = "Loading workspaces...";
            workspaceDropdown.Enabled = false;
            modelDropdown.Enabled = false;
            if (!preserveSelection) modelDropdown.ClearItems();

            try
            {
                var workspaces = await service.GetWorkspacesAsync();
                if (IsDisposed || gen != workspaceLoadGeneration) return;

                var match = previousWorkspaceId != null
                    ? workspaces.FirstOrDefault(w => string.Equals(w.Id, previousWorkspaceId, StringComparison.OrdinalIgnoreCase))
                    : null;
                workspaceDropdown.SetItems(workspaces, keepSelected: match);
                workspaceDropdown.Enabled = true;
                if (workspaces.Count == 0)
                    workspaceDropdown.StatusText = "No workspaces found";
                else if (match != null)
                    await LoadModelsAsync(match, preserveSelection: true);
            }
            catch (Exception ex)
            {
                if (IsDisposed || gen != workspaceLoadGeneration) return;
                workspaceDropdown.ClearItems();
                workspaceDropdown.StatusText = "Failed to load workspaces";
                workspaceDropdown.Enabled = true;
                AppMessageBox.Show(FindForm(), ex.Message, "Could not load Power BI workspaces",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async Task OnWorkspaceChangedAsync()
        {
            var workspace = workspaceDropdown.SelectedItem;
            if (workspace == null)
            {
                modelDropdown.ClearItems();
                modelDropdown.Enabled = false;
                return;
            }
            await LoadModelsAsync(workspace, preserveSelection: false);
        }

        private async Task LoadModelsAsync(PowerBiWorkspaceItem workspace, bool preserveSelection)
        {
            var gen = ++modelLoadGeneration;
            var previousModelId = preserveSelection ? modelDropdown.SelectedItem?.Id : null;
            modelDropdown.StatusText = "Loading semantic models...";
            modelDropdown.Enabled = false;

            try
            {
                var models = await service.GetSemanticModelsAsync(workspace.Id);
                if (IsDisposed || gen != modelLoadGeneration) return;

                var match = previousModelId != null
                    ? models.FirstOrDefault(m => string.Equals(m.Id, previousModelId, StringComparison.OrdinalIgnoreCase))
                    : null;
                modelDropdown.SetItems(models, keepSelected: match);
                modelDropdown.Enabled = true;
                if (models.Count == 0)
                    modelDropdown.StatusText = "No semantic models";
                else if (!preserveSelection)
                    modelDropdown.Focus();
            }
            catch (Exception ex)
            {
                if (IsDisposed || gen != modelLoadGeneration) return;
                modelDropdown.ClearItems();
                modelDropdown.StatusText = "Failed to load models";
                modelDropdown.Enabled = true;
                AppMessageBox.Show(FindForm(), ex.Message, "Could not load semantic models",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public void ClearSelectedModel()
        {
            modelDropdown.ClearSelection();
        }

        private void OnModelChanged(object sender, EventArgs e)
        {
            var workspace = workspaceDropdown.SelectedItem;
            var model = modelDropdown.SelectedItem;
            if (workspace != null && model != null)
                ModelSelected?.Invoke(this, (workspace, model));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutControls();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            workspaceDropdown.Font = Font;
            modelDropdown.Font = Font;
            LayoutControls();
        }

        private void LayoutControls()
        {
            var scale = DeviceDpi / 96.0;
            var padX = (int)Math.Round(8 * scale);
            var padTop = (int)Math.Round(6 * scale);
            var padBottom = (int)Math.Round(8 * scale);
            var fieldHeight = Math.Max(28, (int)Math.Round(AppTheme.InputHeight * scale));
            var labelGap = (int)Math.Round(3 * scale);
            var rowGap = (int)Math.Round(7 * scale);
            var contentWidth = Math.Max(80, ClientSize.Width - padX * 2);

            var y = padTop;
            lblWorkspace.Location = new Point(padX, y + 2);
            btnRefresh.Size = new Size((int)Math.Round(22 * scale), (int)Math.Round(20 * scale));
            btnRefresh.Location = new Point(padX + contentWidth - btnRefresh.Width, y);
            y += Math.Max(lblWorkspace.Height, btnRefresh.Height) + labelGap;

            workspaceDropdown.SetBounds(padX, y, contentWidth, fieldHeight);
            y += fieldHeight + rowGap;

            lblModel.Location = new Point(padX, y);
            y += lblModel.Height + labelGap;

            modelDropdown.SetBounds(padX, y, contentWidth, fieldHeight);
            y += fieldHeight + padBottom;

            if (Height != y) Height = y;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(AppTheme.DividerColor))
                e.Graphics.DrawLine(pen, 0, Height - 1, Width - 1, Height - 1);
        }
    }
}
