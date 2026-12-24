using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using TabularEditor.UI.Extensions;

namespace TabularEditor.UI
{
    /// <summary>
    /// Shared modern workspace controls matching the Pivot Table & Power BI dropdown visual language.
    /// </summary>
    internal static class ModernUi
    {
        private static readonly ConditionalWeakTable<ScrollBar, DarkScrollBar> GridScrollBars =
            new ConditionalWeakTable<ScrollBar, DarkScrollBar>();

        public static void ApplyGridScrollBarTheme(DataGridView grid)
        {
            if (grid == null || grid.IsDisposed) return;
            AppTheme.ApplyScrollBarTheme(grid);
            foreach (Control child in grid.Controls)
            {
                if (!(child is ScrollBar sb)) continue;
                if (AppTheme.IsDark)
                {
                    if (!GridScrollBars.TryGetValue(sb, out _))
                        GridScrollBars.Add(sb, new DarkScrollBar(sb));
                }
                else if (GridScrollBars.TryGetValue(sb, out var existing))
                {
                    existing.Dispose();
                    GridScrollBars.Remove(sb);
                }
            }
        }
        public static void StyleGrid(DataGridView grid, ref Font headerFont, int minRowHeight = 26, int minHeaderHeight = 28)
        {
            var dark = AppTheme.IsDark;
            var highContrast = SystemInformation.HighContrast;
            headerFont?.Dispose();
            headerFont = new Font(grid.Font, FontStyle.Bold);

            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.AllowUserToResizeRows = false;
            grid.EnableHeadersVisualStyles = false;
            grid.BackgroundColor = highContrast ? SystemColors.Window : dark ? AppTheme.Window : SystemColors.Window;
            grid.GridColor = highContrast ? SystemColors.ControlDark : dark ? Color.FromArgb(48, 54, 64) : Color.FromArgb(228, 232, 238);

            grid.DefaultCellStyle.BackColor = highContrast ? SystemColors.Window : dark ? AppTheme.Window : SystemColors.Window;
            grid.DefaultCellStyle.ForeColor = highContrast ? SystemColors.WindowText : dark ? AppTheme.Text : Color.FromArgb(28, 34, 42);
            grid.DefaultCellStyle.SelectionBackColor = highContrast ? SystemColors.Highlight : dark ? AppTheme.Selection : AppTheme.LightSelection;
            grid.DefaultCellStyle.SelectionForeColor = highContrast ? SystemColors.HighlightText : dark ? AppTheme.Text : Color.FromArgb(20, 26, 34);
            grid.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);

            grid.AlternatingRowsDefaultCellStyle.BackColor = highContrast ? SystemColors.Window : dark ? Color.FromArgb(30, 34, 40) : Color.FromArgb(248, 250, 252);
            grid.AlternatingRowsDefaultCellStyle.ForeColor = grid.DefaultCellStyle.ForeColor;
            grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = grid.DefaultCellStyle.SelectionBackColor;
            grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = grid.DefaultCellStyle.SelectionForeColor;

            grid.ColumnHeadersDefaultCellStyle.BackColor = highContrast ? SystemColors.Control : dark ? AppTheme.Raised : Color.FromArgb(241, 244, 248);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = highContrast ? SystemColors.ControlText : dark ? AppTheme.Text : Color.FromArgb(38, 46, 58);
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = grid.ColumnHeadersDefaultCellStyle.BackColor;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = grid.ColumnHeadersDefaultCellStyle.ForeColor;
            grid.ColumnHeadersDefaultCellStyle.Font = headerFont;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);

            grid.RowTemplate.Height = Math.Max(minRowHeight, grid.Font.Height + 10);
            if (grid.ColumnHeadersHeightSizeMode != DataGridViewColumnHeadersHeightSizeMode.DisableResizing)
                grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight = Math.Max(minHeaderHeight, headerFont.Height + 12);

            ApplyGridScrollBarTheme(grid);
            grid.Invalidate();
        }
    }

    internal sealed class ModernCommandBar : Panel
    {
        public bool DrawTopBorder { get; set; }
        public bool DrawBottomBorder { get; set; } = true;

        public ModernCommandBar()
        {
            DoubleBuffered = true;
            Dock = DockStyle.Top;
            ApplyDpiMetrics();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDpiMetrics();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            ApplyDpiMetrics();
        }

        private void ApplyDpiMetrics()
        {
            var scale = DeviceDpi / 96.0;
            Height = Math.Max(36, (int)Math.Round(42 * scale));
            var padX = Math.Max(10, (int)Math.Round(12 * scale));
            Padding = new Padding(padX, 0, padX, 0);
        }

        public void ApplyTheme()
        {
            BackColor = AppTheme.PaneHeaderBackColor;
            ForeColor = AppTheme.IsDark ? AppTheme.Text : SystemColors.ControlText;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(AppTheme.DividerColor))
            {
                if (DrawTopBorder)
                    e.Graphics.DrawLine(pen, 0, 0, Width, 0);
                if (DrawBottomBorder)
                    e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
            }
        }
    }

    internal sealed class ModernButton : Control, IButtonControl
    {
        private readonly bool primary;
        private bool destructive;
        private bool hovered;
        private bool pressed;
        private bool isDefault;
        private DialogResult dialogResult;

        public Image Icon { get; set; }
        public IconKind? IconKind { get; set; }
        public int HorizontalPadding { get; set; } = 12;

        public bool Destructive
        {
            get => destructive;
            set
            {
                if (destructive == value) return;
                destructive = value;
                Invalidate();
            }
        }

        public DialogResult DialogResult
        {
            get => dialogResult;
            set => dialogResult = value;
        }

        public void NotifyDefault(bool value)
        {
            if (isDefault == value) return;
            isDefault = value;
            Invalidate();
        }

        public void PerformClick()
        {
            if (CanSelect && Enabled)
                OnClick(EventArgs.Empty);
        }

        protected override void OnClick(EventArgs e)
        {
            if (dialogResult != DialogResult.None)
            {
                var form = FindForm();
                if (form != null) form.DialogResult = dialogResult;
            }
            base.OnClick(e);
        }

        public ModernButton(string text, bool primary = false)
        {
            this.primary = primary;
            Text = text;
            AccessibleRole = AccessibleRole.PushButton;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            Height = Math.Max(26, (int)Math.Round(28 * DeviceDpi / 96.0));
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            Height = Math.Max(26, (int)Math.Round(28 * DeviceDpi / 96.0));
            Invalidate();
        }

        public int PreferredWidth()
        {
            using (var font = new Font(Font, primary ? FontStyle.Bold : FontStyle.Regular))
            {
                var textSize = string.IsNullOrEmpty(Text)
                    ? Size.Empty
                    : TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                var hasIcon = Icon != null || IconKind.HasValue;
                var iconW = hasIcon ? 16 + (string.IsNullOrEmpty(Text) ? 0 : 6) : 0;
                return Math.Max(28, textSize.Width + iconW + HorizontalPadding * 2);
            }
        }

        public void ApplyTheme() => Invalidate();

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            if (!Enabled) { hovered = false; pressed = false; }
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (Enabled) { hovered = true; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (Enabled && e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (pressed) { pressed = false; Invalidate(); } }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var dark = AppTheme.IsDark;
            var highContrast = SystemInformation.HighContrast;
            e.Graphics.Clear(Parent?.BackColor ?? (dark ? AppTheme.PaneHeaderBackColor : AppTheme.LightSurface));

            Color fill, border, fg;
            if (destructive)
            {
                if (!Enabled)
                {
                    fill = highContrast ? SystemColors.Control : dark ? AppTheme.Raised : Color.FromArgb(228, 214, 214);
                    border = AppTheme.DividerColor;
                    fg = highContrast ? SystemColors.GrayText : dark ? AppTheme.Muted : AppTheme.LightMuted;
                }
                else
                {
                    fill = pressed
                        ? AppTheme.DestructiveButtonPressedBackColor
                        : hovered
                            ? AppTheme.DestructiveButtonHoverBackColor
                            : AppTheme.DestructiveButtonBackColor;
                    border = AppTheme.DestructiveButtonBorderColor;
                    fg = AppTheme.DestructiveButtonForeColor;
                }
            }
            else if (primary)
            {
                if (!Enabled)
                {
                    fill = highContrast ? SystemColors.Control : dark ? AppTheme.Raised : Color.FromArgb(214, 222, 232);
                    border = AppTheme.DividerColor;
                    fg = highContrast ? SystemColors.GrayText : dark ? AppTheme.Muted : AppTheme.LightMuted;
                }
                else
                {
                    fill = pressed
                        ? AppTheme.PrimaryButtonPressedBackColor
                        : hovered
                            ? AppTheme.PrimaryButtonHoverBackColor
                            : AppTheme.PrimaryButtonBackColor;
                    border = AppTheme.PrimaryButtonBorderColor;
                    fg = AppTheme.PrimaryButtonForeColor;
                }
            }
            else
            {
                if (!Enabled)
                {
                    fill = highContrast ? SystemColors.Control : dark ? AppTheme.Surface : AppTheme.LightSurface;
                    border = AppTheme.DividerColor;
                    fg = highContrast ? SystemColors.GrayText : dark ? AppTheme.Muted : AppTheme.LightMuted;
                }
                else
                {
                    fill = highContrast
                        ? (pressed || hovered ? SystemColors.Highlight : SystemColors.Control)
                        : pressed
                            ? (dark ? AppTheme.Selection : AppTheme.LightSelection)
                            : hovered
                                ? (dark ? AppTheme.Raised : AppTheme.LightHover)
                                : (dark ? AppTheme.Window : SystemColors.Window);
                    border = hovered || Focused ? AppTheme.AccentColor : AppTheme.ControlBorderColor;
                    fg = highContrast
                        ? (pressed || hovered ? SystemColors.HighlightText : SystemColors.ControlText)
                        : (dark ? AppTheme.Text : SystemColors.ControlText);
                }
            }

            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            var prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var path = AppTheme.CreateRoundedRect(rect, 4))
                {
                    using (var brush = new SolidBrush(fill))
                        e.Graphics.FillPath(brush, path);
                    using (var pen = new Pen(border))
                        e.Graphics.DrawPath(pen, path);
                }

                if (Focused && ShowFocusCues && Enabled)
                {
                    var focusRect = Rectangle.Inflate(rect, -2, -2);
                    if (focusRect.Width > 2 && focusRect.Height > 2)
                    {
                        var focusColor = destructive
                            ? AppTheme.DestructiveButtonForeColor
                            : primary
                                ? AppTheme.PrimaryButtonForeColor
                                : AppTheme.AccentColor;
                        using (var focusPath = AppTheme.CreateRoundedRect(focusRect, 3))
                        using (var focusPen = new Pen(focusColor, 1.5f) { DashStyle = DashStyle.Dot })
                            e.Graphics.DrawPath(focusPen, focusPath);
                    }
                }
            }
            finally
            {
                e.Graphics.SmoothingMode = prev;
            }

            var iconImage = Icon ?? (IconKind.HasValue
                ? ModernIcons.Get(IconKind.Value, 16, (primary || destructive || !Enabled || highContrast) ? (Color?)fg : null)
                : null);

            using (var font = new Font(Font, primary ? FontStyle.Bold : FontStyle.Regular))
            {
                if (iconImage != null)
                {
                    var textSize = string.IsNullOrEmpty(Text)
                        ? Size.Empty
                        : TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    var gap = string.IsNullOrEmpty(Text) ? 0 : 6;
                    var totalW = 16 + gap + textSize.Width;
                    var startX = Math.Max(6, (Width - totalW) / 2);
                    var iconY = (Height - 16) / 2;
                    e.Graphics.DrawImage(iconImage, new Rectangle(startX, iconY, 16, 16));
                    if (!string.IsNullOrEmpty(Text))
                    {
                        var textRect = new Rectangle(startX + 16 + gap, 0, Math.Max(0, Width - (startX + 16 + gap) - 4), Height);
                        TextRenderer.DrawText(e.Graphics, Text, font, textRect, fg,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    }
                }
                else
                {
                    TextRenderer.DrawText(e.Graphics, Text, font, new Rectangle(0, 0, Width, Height), fg,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                }
            }
        }
    }

    internal sealed class ModernDropdown : Control
    {
        private sealed class PopupListBox : ListBox
        {
            public PopupListBox()
            {
                DoubleBuffered = true;
                HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(this);
            }

            protected override void OnPaintBackground(PaintEventArgs pevent) { }
        }

        private readonly ToolStripDropDown popup;
        private readonly ToolStripControlHost popupHost;
        private readonly Panel popupContent;
        private readonly Panel searchHost;
        private readonly ModernSearchBox searchBox;
        private readonly PopupListBox listBox;
        private readonly List<string> items = new List<string>();
        private readonly List<int> filteredIndices = new List<int>();
        private int selectedIndex = -1;
        private bool hovered;
        private int hoveredListIndex = -1;
        private bool searchable;
        private string pendingInitialSearch;

        public event EventHandler SelectedIndexChanged;

        public bool Searchable
        {
            get => searchable;
            set
            {
                searchable = value;
                searchHost.Visible = value;
            }
        }

        public string SearchPlaceholder
        {
            get => searchBox.Placeholder;
            set => searchBox.Placeholder = value;
        }

        public ModernDropdown()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            AccessibleRole = AccessibleRole.ComboBox;
            Cursor = Cursors.Hand;
            Height = Math.Max(26, (int)Math.Round(28 * DeviceDpi / 96.0));
            TabStop = true;

            listBox = new PopupListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                IntegralHeight = false,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 24
            };

            searchBox = new ModernSearchBox("Search...")
            {
                Dock = DockStyle.Fill
            };
            searchHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = 32,
                Padding = new Padding(0, 0, 0, 4),
                Visible = false
            };
            searchHost.Controls.Add(searchBox);

            popupContent = new Panel { Padding = new Padding(4) };
            popupContent.Controls.Add(listBox);
            popupContent.Controls.Add(searchHost);

            popupHost = new ToolStripControlHost(popupContent)
            {
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                AutoSize = false
            };
            popup = new ToolStripDropDown
            {
                Padding = new Padding(1),
                AutoSize = true,
                DropShadowEnabled = true
            };
            popup.Items.Add(popupHost);
            popup.Opened += (s, e) =>
            {
                if (searchable)
                {
                    var init = pendingInitialSearch ?? string.Empty;
                    pendingInitialSearch = null;
                    if (!string.Equals(searchBox.Input.Text, init, StringComparison.Ordinal))
                        searchBox.Input.Text = init;
                    else
                        RebuildFilteredList(init);
                    searchBox.Input.Focus();
                    searchBox.Input.SelectionStart = searchBox.Input.TextLength;
                    searchBox.Input.SelectionLength = 0;
                }
                else
                {
                    if (selectedIndex >= 0 && selectedIndex < listBox.Items.Count)
                        listBox.SelectedIndex = selectedIndex;
                    listBox.Focus();
                }
                Invalidate();
            };
            popup.Closed += (s, e) =>
            {
                hoveredListIndex = -1;
                Invalidate();
            };

            searchBox.Input.TextChanged += (s, e) =>
            {
                if (searchable && popup.Visible)
                    RebuildFilteredList(searchBox.Input.Text);
            };
            searchBox.Input.KeyDown += (s, e) =>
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
                    var idx = listBox.SelectedIndex >= 0 ? listBox.SelectedIndex : (listBox.Items.Count > 0 ? 0 : -1);
                    CommitFilteredIndex(idx);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    popup.Close();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };

            listBox.DrawItem += OnDrawListItem;
            listBox.MouseMove += OnListMouseMove;
            listBox.MouseLeave += (s, e) =>
            {
                var prev = hoveredListIndex;
                hoveredListIndex = -1;
                InvalidateListItem(prev);
            };
            listBox.MouseClick += (s, e) => CommitFilteredIndex(listBox.IndexFromPoint(e.Location));
            listBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    CommitFilteredIndex(listBox.SelectedIndex);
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

        public int SelectedIndex
        {
            get => selectedIndex;
            set
            {
                var clamped = items.Count == 0 ? -1 : Math.Max(-1, Math.Min(items.Count - 1, value));
                if (selectedIndex == clamped) return;
                selectedIndex = clamped;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public int ItemCount => items.Count;

        public bool IsPopupOpen => popup.Visible;

        public string SelectedText => selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : string.Empty;

        public void SelectItem(string text)
        {
            var idx = items.IndexOf(text);
            if (idx >= 0) SelectedIndex = idx;
        }

        public void SetItems(IEnumerable<string> values, int selectIndex = 0)
        {
            items.Clear();
            if (values != null) items.AddRange(values);
            selectedIndex = items.Count == 0 || selectIndex < 0 ? -1 : Math.Min(items.Count - 1, selectIndex);
            RebuildFilteredList(string.Empty);
            Invalidate();
        }

        private void RebuildFilteredList(string query)
        {
            var q = (query ?? string.Empty).Trim();
            filteredIndices.Clear();
            for (var i = 0; i < items.Count; i++)
            {
                if (q.Length == 0 || (items[i] != null && items[i].IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                    filteredIndices.Add(i);
            }

            hoveredListIndex = -1;
            listBox.BeginUpdate();
            try
            {
                listBox.Items.Clear();
                foreach (var origIdx in filteredIndices)
                    listBox.Items.Add(items[origIdx]);

                var matchIdx = filteredIndices.IndexOf(selectedIndex);
                if (matchIdx >= 0)
                    listBox.SelectedIndex = matchIdx;
                else if (filteredIndices.Count > 0 && q.Length > 0)
                    listBox.SelectedIndex = 0;
            }
            finally
            {
                listBox.EndUpdate();
            }
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            popup.BackColor = AppTheme.DividerColor;
            popupContent.BackColor = dark ? AppTheme.Surface : SystemColors.Window;
            searchHost.BackColor = popupContent.BackColor;
            searchBox.ApplyTheme();
            listBox.BackColor = dark ? AppTheme.Surface : SystemColors.Window;
            listBox.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
            AppTheme.ApplyScrollBarTheme(listBox);
            Invalidate();
            popupContent.Invalidate(true);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (Enabled) { hovered = true; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled || items.Count == 0) return;
            Focus();
            TogglePopup();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            Height = Math.Max(26, (int)Math.Round(28 * DeviceDpi / 96.0));
            Invalidate();
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new ModernDropdownAccessibleObject(this);

        private sealed class ModernDropdownAccessibleObject : ControlAccessibleObject
        {
            private readonly ModernDropdown owner;
            public ModernDropdownAccessibleObject(ModernDropdown owner) : base(owner) => this.owner = owner;
            public override AccessibleRole Role => AccessibleRole.ComboBox;
            public override string Value => owner.SelectedText;
            public override string Name => !string.IsNullOrEmpty(owner.AccessibleName) ? owner.AccessibleName : owner.SelectedText;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Enabled || items.Count == 0) return;
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                TogglePopup();
                e.Handled = true;
            }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!Enabled || !searchable || items.Count == 0) return;
            if (!char.IsControl(e.KeyChar) && !popup.Visible)
            {
                pendingInitialSearch = e.KeyChar.ToString();
                e.Handled = true;
                TogglePopup();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var dark = AppTheme.IsDark;
            var highContrast = SystemInformation.HighContrast;
            var bg = !Enabled
                ? (highContrast ? SystemColors.Control : dark ? AppTheme.Surface : AppTheme.LightSurface)
                : (popup.Visible || hovered)
                    ? (highContrast ? SystemColors.Highlight : dark ? AppTheme.Raised : AppTheme.LightHover)
                    : (highContrast ? SystemColors.Window : dark ? AppTheme.Window : SystemColors.Window);
            var border = (popup.Visible || Focused)
                ? AppTheme.AccentColor
                : hovered
                    ? (highContrast ? SystemColors.HighlightText : AppTheme.AccentColor)
                    : AppTheme.ControlBorderColor;

            e.Graphics.Clear(Parent?.BackColor ?? AppTheme.PaneHeaderBackColor);
            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            var prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var path = AppTheme.CreateRoundedRect(rect, 4))
                {
                    using (var fill = new SolidBrush(bg))
                        e.Graphics.FillPath(fill, path);
                    using (var pen = new Pen(border, (popup.Visible || Focused) ? 1.5f : 1f))
                        e.Graphics.DrawPath(pen, path);
                }

                if (Focused && ShowFocusCues && Enabled && !popup.Visible)
                {
                    var focusRect = Rectangle.Inflate(rect, -2, -2);
                    if (focusRect.Width > 2 && focusRect.Height > 2)
                        ControlPaint.DrawFocusRectangle(e.Graphics, focusRect);
                }

                var arrowColor = !Enabled
                    ? (highContrast ? SystemColors.GrayText : dark ? AppTheme.Muted : AppTheme.LightMuted)
                    : (highContrast && (popup.Visible || hovered))
                        ? SystemColors.HighlightText
                        : (dark ? AppTheme.Text : SystemColors.ControlText);
                var cx = Width - 12;
                var cy = Height / 2;
                using (var pen = new Pen(arrowColor, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    e.Graphics.DrawLines(pen, new[] { new PointF(cx - 3.5f, cy - 1.5f), new PointF(cx, cy + 2f), new PointF(cx + 3.5f, cy - 1.5f) });
            }
            finally
            {
                e.Graphics.SmoothingMode = prev;
            }

            var text = selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : string.Empty;
            var textColor = !Enabled
                ? (highContrast ? SystemColors.GrayText : dark ? AppTheme.Muted : AppTheme.LightMuted)
                : (highContrast && (popup.Visible || hovered))
                    ? SystemColors.HighlightText
                    : (dark ? AppTheme.Text : SystemColors.ControlText);
            var textBounds = new Rectangle(8, 1, Math.Max(0, Width - 26), Math.Max(0, Height - 2));
            TextRenderer.DrawText(e.Graphics, text, Font, textBounds, textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        private void TogglePopup()
        {
            if (popup.Visible)
            {
                popup.Close();
                return;
            }

            var scale = DeviceDpi / 96.0;
            listBox.ItemHeight = Math.Max(22, (int)Math.Round(24 * scale));
            var maxW = items.Select(i => TextRenderer.MeasureText(i, Font).Width + 28).DefaultIfEmpty(Width).Max();
            var popupWidth = Math.Min(560, Math.Max(Width, maxW));
            var visibleRows = Math.Max(1, Math.Min(10, items.Count));
            var searchH = searchable ? searchHost.Height : 0;
            var popupHeight = visibleRows * listBox.ItemHeight + searchH + 10;
            popupContent.Size = new Size(popupWidth, popupHeight);
            popupHost.Size = popupContent.Size;
            ApplyTheme();
            popup.Show(this, new Point(0, Height + 2));
        }

        private void CommitFilteredIndex(int listIndex)
        {
            if (listIndex < 0 || listIndex >= filteredIndices.Count) return;
            var origIndex = filteredIndices[listIndex];
            popup.Close();
            SelectedIndex = origIndex;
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
            var dark = AppTheme.IsDark;
            var highContrast = SystemInformation.HighContrast;
            var bg = highContrast ? SystemColors.Window : dark ? AppTheme.Surface : SystemColors.Window;
            using (var clear = new SolidBrush(bg))
                e.Graphics.FillRectangle(clear, e.Bounds);

            if (e.Index < 0 || e.Index >= filteredIndices.Count) return;
            var itemText = items[filteredIndices[e.Index]];

            var isSelected = (e.State & DrawItemState.Selected) != 0;
            var isHovered = e.Index == hoveredListIndex;
            if (isSelected || isHovered)
            {
                var fill = highContrast
                    ? SystemColors.Highlight
                    : isSelected
                        ? (dark ? AppTheme.Selection : AppTheme.LightSelection)
                        : (dark ? AppTheme.Raised : AppTheme.LightHover);
                var pill = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 1, Math.Max(1, e.Bounds.Width - 5), Math.Max(1, e.Bounds.Height - 2));
                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(pill, 4))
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
                : (dark ? AppTheme.Text : SystemColors.WindowText);
            var textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, itemText, Font, textRect, textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class ModernSearchBox : Panel
    {
        private readonly TextBox input;
        private string placeholder = "Search...";

        public TextBox Input => input;

        public string Placeholder
        {
            get => placeholder;
            set
            {
                placeholder = value ?? string.Empty;
                if (string.IsNullOrEmpty(AccessibleName))
                    input.AccessibleName = placeholder;
                if (input.IsHandleCreated) input.SetCueBanner(placeholder);
            }
        }

        public new string AccessibleName
        {
            get => base.AccessibleName;
            set
            {
                base.AccessibleName = value;
                input.AccessibleName = string.IsNullOrEmpty(value) ? placeholder : value;
            }
        }

        public new string Text
        {
            get => input.Text;
            set => input.Text = value ?? string.Empty;
        }

        public new event EventHandler TextChanged
        {
            add => input.TextChanged += value;
            remove => input.TextChanged -= value;
        }

        public new event KeyEventHandler KeyDown
        {
            add => input.KeyDown += value;
            remove => input.KeyDown -= value;
        }

        public ModernSearchBox(string placeholder = "Search...")
        {
            this.placeholder = placeholder ?? string.Empty;
            DoubleBuffered = true;
            Height = Math.Max(26, (int)Math.Round(28 * DeviceDpi / 96.0));

            input = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                AccessibleName = this.placeholder
            };
            input.HandleCreated += (s, e) => input.SetCueBanner(this.placeholder);
            input.GotFocus += (s, e) => Invalidate();
            input.LostFocus += (s, e) => Invalidate();
            input.FontChanged += (s, e) => CenterInput();

            Controls.Add(input);
            Resize += (s, e) => { CenterInput(); Invalidate(); };
            Click += (s, e) => input.Focus();
            CenterInput();
            ApplyTheme();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            Height = Math.Max(26, (int)Math.Round(28 * DeviceDpi / 96.0));
            CenterInput();
            Invalidate();
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            BackColor = Parent?.BackColor ?? (dark ? AppTheme.PaneHeaderBackColor : AppTheme.LightSurface);
            input.BackColor = dark ? AppTheme.Window : SystemColors.Window;
            input.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
            if (input.IsHandleCreated) input.SetCueBanner(placeholder);
            CenterInput();
            Invalidate();
        }

        private void CenterInput()
        {
            const int padX = 8;
            var h = input.PreferredHeight;
            var y = Math.Max(2, (Height - h) / 2);
            input.SetBounds(padX, y, Math.Max(20, Width - padX * 2), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var dark = AppTheme.IsDark;
            e.Graphics.Clear(Parent?.BackColor ?? AppTheme.PaneHeaderBackColor);
            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            var border = input.Focused ? AppTheme.AccentColor : AppTheme.ControlBorderColor;
            var prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var path = AppTheme.CreateRoundedRect(rect, 4))
                {
                    using (var fill = new SolidBrush(dark ? AppTheme.Window : SystemColors.Window))
                        e.Graphics.FillPath(fill, path);
                    using (var pen = new Pen(border, input.Focused ? 1.5f : 1f))
                        e.Graphics.DrawPath(pen, path);
                }
            }
            finally
            {
                e.Graphics.SmoothingMode = prev;
            }
        }
    }
}
