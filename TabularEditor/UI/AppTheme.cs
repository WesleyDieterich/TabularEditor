using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using TabularEditor.UIServices;

namespace TabularEditor.UI
{
    internal static class AppTheme
    {
        internal static readonly Color Window = Color.FromArgb(27, 31, 36);
        internal static readonly Color Surface = Color.FromArgb(35, 40, 47);
        internal static readonly Color Raised = Color.FromArgb(44, 51, 60);
        internal static readonly Color Border = Color.FromArgb(65, 76, 89);
        internal static readonly Color Text = Color.FromArgb(231, 237, 244);
        internal static readonly Color Muted = Color.FromArgb(166, 179, 195);
        internal static readonly Color Selection = Color.FromArgb(48, 75, 103);
        internal static readonly Color Accent = Color.FromArgb(133, 191, 250);
        internal static readonly Color LightSurface = Color.FromArgb(245, 247, 250);
        internal static readonly Color LightHover = Color.FromArgb(232, 238, 246);
        internal static readonly Color LightSelection = Color.FromArgb(218, 233, 249);
        internal static readonly Color LightBorder = Color.FromArgb(220, 225, 232);
        internal static readonly Color LightAccent = Color.FromArgb(0, 103, 192);
        internal static readonly Color LightMuted = Color.FromArgb(95, 107, 122);
        internal static Color DividerColor => SystemInformation.HighContrast ? SystemColors.ControlDark : IsDark ? Border : LightBorder;
        internal static Color ControlBorderColor => SystemInformation.HighContrast ? SystemColors.WindowText : IsDark ? Color.FromArgb(117, 133, 153) : Color.FromArgb(118, 130, 144);
        internal static Color PaneHeaderBackColor => SystemInformation.HighContrast ? SystemColors.Control : IsDark ? Surface : LightSurface;
        internal static Color AccentColor => SystemInformation.HighContrast ? SystemColors.Highlight : IsDark ? Accent : LightAccent;
        internal static Color PrimaryButtonBackColor => SystemInformation.HighContrast ? SystemColors.Highlight : IsDark ? Color.FromArgb(40, 92, 148) : LightAccent;
        internal static Color PrimaryButtonHoverBackColor => SystemInformation.HighContrast ? SystemColors.Highlight : IsDark ? Color.FromArgb(52, 110, 174) : Color.FromArgb(0, 90, 168);
        internal static Color PrimaryButtonPressedBackColor => SystemInformation.HighContrast ? SystemColors.Highlight : IsDark ? Color.FromArgb(34, 78, 128) : Color.FromArgb(0, 74, 142);
        internal static Color PrimaryButtonBorderColor => SystemInformation.HighContrast ? SystemColors.HighlightText : IsDark ? Color.FromArgb(86, 144, 206) : LightAccent;
        internal static Color PrimaryButtonForeColor => SystemInformation.HighContrast ? SystemColors.HighlightText : Color.White;
        internal static Color DestructiveButtonBackColor => SystemInformation.HighContrast ? SystemColors.Highlight : IsDark ? Color.FromArgb(158, 42, 43) : Color.FromArgb(180, 35, 24);
        internal static Color DestructiveButtonHoverBackColor => SystemInformation.HighContrast ? SystemColors.Highlight : IsDark ? Color.FromArgb(184, 51, 53) : Color.FromArgb(145, 32, 24);
        internal static Color DestructiveButtonPressedBackColor => SystemInformation.HighContrast ? SystemColors.Highlight : IsDark ? Color.FromArgb(130, 32, 34) : Color.FromArgb(122, 27, 20);
        internal static Color DestructiveButtonBorderColor => SystemInformation.HighContrast ? SystemColors.HighlightText : IsDark ? Color.FromArgb(212, 92, 94) : Color.FromArgb(180, 35, 24);
        internal static Color DestructiveButtonForeColor => SystemInformation.HighContrast ? SystemColors.HighlightText : Color.White;
        internal static Color SuccessTextColor => SystemInformation.HighContrast ? SystemColors.WindowText : IsDark ? Color.FromArgb(124, 217, 146) : Color.FromArgb(20, 108, 56);
        internal static Color WarningTextColor => SystemInformation.HighContrast ? SystemColors.WindowText : IsDark ? Color.FromArgb(245, 200, 95) : Color.FromArgb(138, 83, 0);
        internal static Color ErrorTextColor => SystemInformation.HighContrast ? SystemColors.WindowText : IsDark ? Color.FromArgb(247, 138, 138) : Color.FromArgb(180, 35, 24);
        internal static Color SuccessBackColor => SystemInformation.HighContrast ? SystemColors.Window : IsDark ? Color.FromArgb(26, 54, 36) : Color.FromArgb(230, 246, 236);
        internal static Color WarningBackColor => SystemInformation.HighContrast ? SystemColors.Window : IsDark ? Color.FromArgb(62, 48, 22) : Color.FromArgb(255, 244, 206);
        internal static Color ErrorBackColor => SystemInformation.HighContrast ? SystemColors.Window : IsDark ? Color.FromArgb(68, 30, 34) : Color.FromArgb(253, 235, 236);
        internal static readonly SolidBrush SelectionBrush = new SolidBrush(Selection);
        internal static readonly SolidBrush RaisedBrush = new SolidBrush(Raised);
        internal static readonly Pen BorderPen = new Pen(Border);
        internal static readonly Pen AccentPen = new Pen(Accent);
        internal static readonly SolidBrush CodeText = new SolidBrush(Text);
        internal static readonly SolidBrush CodeKeyword = new SolidBrush(Accent);
        internal static readonly SolidBrush CodeComment = new SolidBrush(Color.FromArgb(145, 198, 153));
        internal static readonly SolidBrush CodeLiteral = new SolidBrush(Color.FromArgb(241, 181, 141));
        internal static readonly SolidBrush CodeType = new SolidBrush(Color.FromArgb(130, 210, 200));
        internal static readonly SolidBrush CodePunctuation = new SolidBrush(Muted);
        internal static bool IsDark => Preferences.Current.UseDarkTheme && !SystemInformation.HighContrast;

        private static readonly ConditionalWeakTable<Form, ThemeState> Themes = new ConditionalWeakTable<Form, ThemeState>();
        private static readonly ConditionalWeakTable<Control, ThemeState> WorkspaceThemes =
            new ConditionalWeakTable<Control, ThemeState>();
        private static readonly ToolStripRenderer Renderer = new DarkRenderer();
        private static readonly ToolStripRenderer LightMenuRenderer = new ModernLightRenderer();
        internal static ToolStripRenderer LightWorkspaceRenderer => LightMenuRenderer;

        internal static void ApplyOpenForms(object sender, EventArgs e)
        {
            foreach (Form form in Application.OpenForms.Cast<Form>().ToArray())
                Apply(form);
        }

        internal static void Apply(Form form)
        {
            if (form.IsDisposed) return;
            var dark = IsDark;
            if (!Themes.TryGetValue(form, out var state))
            {
                if (!dark) return;
                state = new ThemeState();
                Themes.Add(form, state);
                form.HandleCreated += UpdateTitleBar;
            }
            if (state.Dark == dark) return;

            form.SuspendLayout();
            try
            {
                state.Dark = dark;
                if (dark) state.Apply(form);
                else
                {
                    state.Restore();
                    Themes.Remove(form);
                    form.HandleCreated -= UpdateTitleBar;
                }
                UpdateTitleBar(form, EventArgs.Empty);
            }
            finally
            {
                form.ResumeLayout(true);
                form.Invalidate(true);
            }
        }

        internal static void ApplyWorkspaceControl(Control control)
        {
            if (IsDark)
                WorkspaceThemes.GetValue(control, workspace =>
                {
                    var state = new ThemeState();
                    state.Apply(workspace);
                    return state;
                });
            else if (WorkspaceThemes.TryGetValue(control, out var previous))
            {
                previous.Restore();
                WorkspaceThemes.Remove(control);
            }
        }

        internal static void ApplyContextMenu(ToolStripDropDown menu)
        {
            var dark = IsDark;
            menu.Renderer = dark ? Renderer : LightMenuRenderer;
            menu.BackColor = dark ? Surface : SystemColors.Menu;
            menu.ForeColor = dark ? Text : SystemColors.MenuText;
            foreach (var item in menu.Items.OfType<ToolStripDropDownItem>())
                if (item.HasDropDownItems) ApplyContextMenu(item.DropDown);
        }

        private static void UpdateTitleBar(object sender, EventArgs e)
        {
            const int immersiveDarkMode = 20, captionColor = 35, textColor = 36;
            var form = (Form)sender;
            if (!form.IsHandleCreated) return;
            var mode = IsDark ? 1 : 0;
            DwmSetWindowAttribute(form.Handle, immersiveDarkMode, ref mode, sizeof(int));
            var caption = IsDark ? ColorTranslator.ToWin32(Surface) : -1;
            var text = IsDark ? ColorTranslator.ToWin32(Text) : -1;
            DwmSetWindowAttribute(form.Handle, captionColor, ref caption, sizeof(int));
            DwmSetWindowAttribute(form.Handle, textColor, ref text, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        internal static void ApplyScrollBarTheme(Control control)
        {
            if (control == null || control.IsDisposed || !control.IsHandleCreated) return;
            SetWindowTheme(control.Handle, IsDark ? "DarkMode_Explorer" : null, null);
        }

        internal static void ApplyCheckBoxTheme(CheckBox checkBox)
        {
            if (checkBox == null || checkBox.IsDisposed) return;
            if (SystemInformation.HighContrast)
            {
                checkBox.FlatStyle = FlatStyle.Standard;
                checkBox.ForeColor = SystemColors.ControlText;
                return;
            }
            var dark = IsDark;
            checkBox.FlatStyle = dark ? FlatStyle.Flat : FlatStyle.Standard;
            if (dark)
            {
                checkBox.ForeColor = Text;
                checkBox.FlatAppearance.BorderColor = ControlBorderColor;
                checkBox.FlatAppearance.CheckedBackColor = Surface;
                checkBox.FlatAppearance.MouseOverBackColor = Raised;
                checkBox.FlatAppearance.MouseDownBackColor = Selection;
            }
            else
            {
                checkBox.ForeColor = SystemColors.ControlText;
            }
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string applicationName, string idList);


        internal static void ApplyToolTip(ToolTip tip)
        {
            if (tip == null) return;
            tip.BackColor = IsDark ? Raised : SystemColors.Info;
            tip.ForeColor = IsDark ? Text : SystemColors.InfoText;
            tip.Draw -= DrawToolTip;
            tip.OwnerDraw = IsDark;
            if (IsDark) tip.Draw += DrawToolTip;
        }


        private static void DrawToolTip(object sender, DrawToolTipEventArgs e)
        {
            e.DrawBackground();
            e.DrawBorder();
            e.DrawText(TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private sealed class ThemeState
        {
            internal bool Dark;
            private readonly List<Action> restore = new List<Action>();
            private readonly HashSet<Control> visited = new HashSet<Control>();

            private void Set<T>(T original, Action<T> write, T value)
            {
                restore.Add(() => write(original));
                write(value);
            }

            internal void Restore()
            {
                for (var i = restore.Count - 1; i >= 0; i--) restore[i]();
            }

            internal void Apply(Control control)
            {
                if (!visited.Add(control)) return;

                // Capture ambient colors before changing the parent.
                if (control is PropertyGrid || control is ScintillaCodeEditor)
                    ApplyNestedScrollBars(control);
                else
                    foreach (Control child in control.Controls)
                        if (!(child is DaxQueryEditor) && !(child is RefreshHistory) && !(child is Lineage.LineageView) && !(child is ModelOverview.ModelOverviewView)) Apply(child);
                if (control is ToolStrip hostedStrip)
                {
                    foreach (var host in hostedStrip.Items.OfType<ToolStripControlHost>()) Apply(host.Control);
                    foreach (var item in hostedStrip.Items.OfType<ToolStripDropDownItem>())
                        if (item.HasDropDownItems) Apply(item.DropDown);
                }
                if (control.ContextMenuStrip != null) Apply(control.ContextMenuStrip);
                if (control is ButtonBase buttonBase)
                {
                    var original = buttonBase.UseVisualStyleBackColor;
                    restore.Add(() => buttonBase.UseVisualStyleBackColor = original);
                }
                if (control is TabPage tabPage)
                {
                    var original = tabPage.UseVisualStyleBackColor;
                    restore.Add(() => tabPage.UseVisualStyleBackColor = original);
                }

                var back = control is TextBoxBase || control is ComboBox || control is ListBox ||
                    control is ListView || control is TreeView || control is Aga.Controls.Tree.TreeViewAdv ? Window : Surface;
                if (control.Parent is DataGridView || control.Parent?.Parent is DataGridView)
                    back = Window;
                Set(control.BackColor, value => control.BackColor = value, back);
                Set(control.ForeColor, value => control.ForeColor = value, control.ForeColor == SystemColors.GrayText ? Muted : Text);

                if (control is ToolStrip strip)
                {
                    var renderer = strip.Renderer;
                    var mode = strip.RenderMode;
                    restore.Add(() =>
                    {
                        if (mode == ToolStripRenderMode.Custom) strip.Renderer = renderer;
                        else strip.RenderMode = mode;
                    });
                    strip.Renderer = Renderer;
                    foreach (var label in strip.Items.OfType<ToolStripStatusLabel>())
                        Set(label.BorderSides, value => label.BorderSides = value, ToolStripStatusLabelBorderSides.None);
                }
                else if (control is PropertyGrid properties)
                {
                    Set(properties.ViewBackColor, value => properties.ViewBackColor = value, Window);
                    Set(properties.ViewForeColor, value => properties.ViewForeColor = value, Text);
                    Set(properties.ViewBorderColor, value => properties.ViewBorderColor = value, Window);
                    Set(properties.LineColor, value => properties.LineColor = value, Color.FromArgb(32, 37, 44));
                    Set(properties.CategorySplitterColor, value => properties.CategorySplitterColor = value, Surface);
                    Set(properties.CategoryForeColor, value => properties.CategoryForeColor = value, Accent);
                    Set(properties.HelpBackColor, value => properties.HelpBackColor = value, Surface);
                    Set(properties.HelpForeColor, value => properties.HelpForeColor = value, Muted);
                    Set(properties.HelpBorderColor, value => properties.HelpBorderColor = value, Border);
                    Set(properties.CommandsBackColor, value => properties.CommandsBackColor = value, Raised);
                    Set(properties.CommandsForeColor, value => properties.CommandsForeColor = value, Text);
                    Set(properties.CommandsLinkColor, value => properties.CommandsLinkColor = value, Accent);
                    Set(properties.CommandsActiveLinkColor, value => properties.CommandsActiveLinkColor = value, Accent);
                    Set(properties.CommandsDisabledLinkColor, value => properties.CommandsDisabledLinkColor = value, Muted);
                    Set(properties.CommandsBorderColor, value => properties.CommandsBorderColor = value, Border);
                    Set(properties.DisabledItemForeColor, value => properties.DisabledItemForeColor = value, Muted);
                    Set(properties.SelectedItemWithFocusBackColor, value => properties.SelectedItemWithFocusBackColor = value, Selection);
                    Set(properties.SelectedItemWithFocusForeColor, value => properties.SelectedItemWithFocusForeColor = value, Text);
                }
                else if (control is DataGridView grid)
                {
                    Set(grid.BackgroundColor, value => grid.BackgroundColor = value, Window);
                    Set(grid.GridColor, value => grid.GridColor = value, Border);
                    Set(grid.EnableHeadersVisualStyles, value => grid.EnableHeadersVisualStyles = value, false);
                    StyleGridCells(grid.DefaultCellStyle, Window);
                    StyleGridCells(grid.AlternatingRowsDefaultCellStyle, Surface);
                    StyleGridCells(grid.ColumnHeadersDefaultCellStyle, Raised);
                    StyleGridCells(grid.RowHeadersDefaultCellStyle, Raised);
                }
                else if (control is ScintillaCodeEditor editor)
                {
                    editor.ApplyTheme();
                    restore.Add(() => { if (!editor.IsDisposed) editor.ApplyTheme(); });
                }
                else if (control is CheckBox checkBox)
                {
                    Set(checkBox.FlatStyle, value => checkBox.FlatStyle = value, FlatStyle.Flat);
                    Set(checkBox.FlatAppearance.BorderColor, value => checkBox.FlatAppearance.BorderColor = value, ControlBorderColor);
                    Set(checkBox.FlatAppearance.CheckedBackColor, value => checkBox.FlatAppearance.CheckedBackColor = value, Surface);
                    Set(checkBox.FlatAppearance.MouseOverBackColor, value => checkBox.FlatAppearance.MouseOverBackColor = value, Raised);
                    Set(checkBox.FlatAppearance.MouseDownBackColor, value => checkBox.FlatAppearance.MouseDownBackColor = value, Selection);
                }
                else if (control is Button button)
                {
                    button.UseVisualStyleBackColor = false;
                    Set(button.FlatStyle, value => button.FlatStyle = value, FlatStyle.Flat);
                    var isPrimary = button.FindForm()?.AcceptButton == button;
                    if (isPrimary)
                    {
                        button.BackColor = PrimaryButtonBackColor;
                        Set(button.FlatAppearance.BorderColor, value => button.FlatAppearance.BorderColor = value, PrimaryButtonBorderColor);
                        Set(button.FlatAppearance.MouseOverBackColor, value => button.FlatAppearance.MouseOverBackColor = value, PrimaryButtonHoverBackColor);
                        Set(button.FlatAppearance.MouseDownBackColor, value => button.FlatAppearance.MouseDownBackColor = value, PrimaryButtonPressedBackColor);
                    }
                    else
                    {
                        Set(button.FlatAppearance.BorderColor, value => button.FlatAppearance.BorderColor = value, ControlBorderColor);
                        Set(button.FlatAppearance.MouseOverBackColor, value => button.FlatAppearance.MouseOverBackColor = value, Raised);
                        Set(button.FlatAppearance.MouseDownBackColor, value => button.FlatAppearance.MouseDownBackColor = value, Selection);
                    }
                }
                else if (control is ThemedTabControl workspaceTabs)
                    Set(workspaceTabs.DrawDarkBackground, value => workspaceTabs.DrawDarkBackground = value, true);
                else if (control is TabControl tabs && tabs.DrawMode == TabDrawMode.Normal)
                {
                    Set(tabs.DrawMode, value => tabs.DrawMode = value, TabDrawMode.OwnerDrawFixed);
                    tabs.DrawItem += DrawTab;
                    restore.Add(() => tabs.DrawItem -= DrawTab);
                }
                else if (control is TabPage page)
                    page.UseVisualStyleBackColor = false;
                else if (control is ComboBox combo && combo.DrawMode == DrawMode.Normal && combo.DropDownStyle == ComboBoxStyle.DropDownList)
                {
                    Set(combo.DrawMode, value => combo.DrawMode = value, DrawMode.OwnerDrawFixed);
                    combo.DrawItem += DrawComboItem;
                    restore.Add(() => combo.DrawItem -= DrawComboItem);
                }
                else if (control is LinkLabel link)
                {
                    Set(link.LinkColor, value => link.LinkColor = value, Accent);
                    Set(link.ActiveLinkColor, value => link.ActiveLinkColor = value, Text);
                    Set(link.VisitedLinkColor, value => link.VisitedLinkColor = value, Accent);
                }

                if (control is ComboBox selector)
                {
                    Set(selector.FlatStyle, value => selector.FlatStyle = value, FlatStyle.Standard);
                    selector.HandleCreated += StyleSelector;
                    if (selector.IsHandleCreated) StyleSelector(selector, EventArgs.Empty);
                    IntPtr themedList = IntPtr.Zero;
                    EventHandler styleList = (sender, args) =>
                    {
                        var info = new DarkSelectorChrome.ComboBoxInfo { Size = Marshal.SizeOf<DarkSelectorChrome.ComboBoxInfo>() };
                        if (!DarkSelectorChrome.GetComboBoxInfo(selector.Handle, ref info) ||
                            info.ListHandle == IntPtr.Zero || info.ListHandle == themedList) return;
                        SetWindowTheme(info.ListHandle, "DarkMode_Explorer", null);
                        themedList = info.ListHandle;
                    };
                    EventHandler resetList = (sender, args) => themedList = IntPtr.Zero;
                    selector.HandleCreated += styleList;
                    selector.HandleDestroyed += resetList;
                    selector.DropDown += styleList;
                    if (selector.IsHandleCreated) styleList(selector, EventArgs.Empty);
                    // Editable selectors already use the native dark theme. Painting over its hover animation flashes the border.
                    var chrome = selector.DropDownStyle == ComboBoxStyle.DropDownList ? new DarkSelectorChrome(selector) : null;
                    restore.Add(() =>
                    {
                        chrome?.Dispose();
                        selector.HandleCreated -= StyleSelector;
                        selector.HandleCreated -= styleList;
                        selector.HandleDestroyed -= resetList;
                        selector.DropDown -= styleList;
                        if (themedList != IntPtr.Zero) SetWindowTheme(themedList, null, null);
                        if (selector.IsHandleCreated) SetWindowTheme(selector.Handle, null, null);
                    });
                }
                else if (control is TextBoxBase input)
                {
                    if (input.BorderStyle == BorderStyle.Fixed3D)
                        Set(input.BorderStyle, value => input.BorderStyle = value, BorderStyle.FixedSingle);
                    if (input is TextBox text && text.Multiline && text.ScrollBars != ScrollBars.None)
                        ApplyNativeScrollTheme(text);
                }
                else if (control is ListBox list)
                {
                    if (list.BorderStyle == BorderStyle.Fixed3D)
                        Set(list.BorderStyle, value => list.BorderStyle = value, BorderStyle.FixedSingle);
                    ApplyNativeScrollTheme(list);
                }
                else if (control is ScrollBar scrollBar)
                {
                    var chrome = new DarkScrollBar(scrollBar);
                    restore.Add(chrome.Dispose);
                }
            }

            private void ApplyNativeScrollTheme(Control control)
            {
                EventHandler applyScrollTheme = (sender, args) => SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
                control.HandleCreated += applyScrollTheme;
                if (control.IsHandleCreated) applyScrollTheme(control, EventArgs.Empty);
                restore.Add(() =>
                {
                    control.HandleCreated -= applyScrollTheme;
                    if (control.IsHandleCreated) SetWindowTheme(control.Handle, null, null);
                });
            }

            private void ApplyNestedScrollBars(Control parent)
            {
                foreach (Control child in parent.Controls)
                {
                    if (child is ScrollBar) Apply(child);
                    else ApplyNestedScrollBars(child);
                }
            }

            private void StyleGridCells(DataGridViewCellStyle style, Color background)
            {
                Set(style.BackColor, value => style.BackColor = value, background);
                Set(style.ForeColor, value => style.ForeColor = value, Text);
                Set(style.SelectionBackColor, value => style.SelectionBackColor = value, Selection);
                Set(style.SelectionForeColor, value => style.SelectionForeColor = value, Text);
            }
        }

        private static void StyleSelector(object sender, EventArgs e)
        {
            var selector = (ComboBox)sender;
            // List-only selectors paint their own chrome. Disable native hover animations on them.
            var listOnly = selector.DropDownStyle == ComboBoxStyle.DropDownList;
            SetWindowTheme(selector.Handle, listOnly ? "" : "DarkMode_CFD", listOnly ? "" : null);
        }

        private static void DrawTab(object sender, DrawItemEventArgs e)
        {
            var tabs = (TabControl)sender;
            if (e.Index < 0 || e.Index >= tabs.TabCount) return;
            DrawTab(e.Graphics, tabs, e.Index, e.Bounds);
            e.DrawFocusRectangle();
        }

        internal static void DrawTab(Graphics graphics, TabControl tabs, int index, Rectangle bounds)
        {
            var selected = index == tabs.SelectedIndex;
            using (var background = new SolidBrush(selected ? Raised : Surface))
                graphics.FillRectangle(background, bounds);
            if (selected)
                using (var brush = new SolidBrush(Accent))
                    graphics.FillRectangle(brush, bounds.Left, bounds.Bottom - 2, bounds.Width, 2);
            TextRenderer.DrawText(graphics, tabs.TabPages[index].Text, tabs.Font, bounds, selected ? Text : Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private static void DrawComboItem(object sender, DrawItemEventArgs e)
        {
            var combo = (ComboBox)sender;
            var selected = (e.State & DrawItemState.Selected) != 0;
            using (var background = new SolidBrush(selected ? Selection : Window))
                e.Graphics.FillRectangle(background, e.Bounds);
            if (e.Index < 0) return;
            TextRenderer.DrawText(e.Graphics, combo.GetItemText(combo.Items[e.Index]), e.Font, e.Bounds,
                combo.Enabled ? Text : Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        }

        internal sealed class BorderlessToolStrip : ToolStrip { }

        internal static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            if (diameter <= 1)
            {
                path.AddRectangle(bounds);
                return path;
            }
            var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void FillRoundedButton(Graphics graphics, Rectangle bounds, Color fill, Color border, int radius = 4)
        {
            if (bounds.Width <= 2 || bounds.Height <= 2) return;
            var rect = new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width - 3, bounds.Height - 3);
            var previousMode = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var path = CreateRoundedRect(rect, radius))
                {
                    using (var brush = new SolidBrush(fill))
                        graphics.FillPath(brush, path);
                    if (border != Color.Transparent)
                        using (var pen = new Pen(border))
                            graphics.DrawPath(pen, path);
                }
            }
            finally
            {
                graphics.SmoothingMode = previousMode;
            }
        }

        private abstract class ModernToolStripRenderer : ToolStripProfessionalRenderer
        {
            protected ModernToolStripRenderer(ProfessionalColorTable colors) : base(colors) { RoundedEdges = false; }

            protected abstract Color HoverFill { get; }
            protected abstract Color PressedFill { get; }
            protected abstract Color CheckedFill { get; }
            protected abstract Color HoverBorder { get; }
            protected abstract Color CheckedBorder { get; }
            protected abstract Color StripBorder { get; }
            protected abstract Color SeparatorColor { get; }
            protected abstract Color CheckGlyphColor { get; }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var box = Rectangle.Inflate(e.ImageRectangle, 2, 2);
                FillRoundedButton(e.Graphics, box, CheckedFill, CheckedBorder, 4);
                if (e.Item.Image != null) return;

                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    var r = e.ImageRectangle;
                    var cx = r.Left + r.Width / 2f;
                    var cy = r.Top + r.Height / 2f;
                    using (var pen = new Pen(CheckGlyphColor, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    {
                        e.Graphics.DrawLines(pen, new[]
                        {
                            new PointF(cx - 3.6f, cy + 0.2f),
                            new PointF(cx - 1.0f, cy + 2.8f),
                            new PointF(cx + 3.8f, cy - 2.6f)
                        });
                    }
                }
                finally
                {
                    e.Graphics.SmoothingMode = prev;
                }
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                if (e.ToolStrip is BorderlessToolStrip) return;
                var bounds = e.AffectedBounds;
                using (var pen = new Pen(StripBorder))
                {
                    if (e.ToolStrip is ToolStripDropDown)
                        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
                    else if (e.ToolStrip is StatusStrip)
                        e.Graphics.DrawLine(pen, bounds.Left, bounds.Top, bounds.Right - 1, bounds.Top);
                    else
                        e.Graphics.DrawLine(pen, bounds.Left, bounds.Bottom - 1, bounds.Right - 1, bounds.Bottom - 1);
                }
            }

            protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
            {
                var button = e.Item as ToolStripButton;
                var isChecked = button != null && button.Checked;
                if (!e.Item.Selected && !e.Item.Pressed && !isChecked) return;
                var fill = e.Item.Pressed ? PressedFill : isChecked ? CheckedFill : HoverFill;
                var border = isChecked ? CheckedBorder : HoverBorder;
                FillRoundedButton(e.Graphics, new Rectangle(Point.Empty, e.Item.Size), fill, border);
            }

            protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected && !e.Item.Pressed) return;
                var fill = e.Item.Pressed ? PressedFill : HoverFill;
                FillRoundedButton(e.Graphics, new Rectangle(Point.Empty, e.Item.Size), fill, HoverBorder);
            }

            protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected && !e.Item.Pressed) return;
                var fill = e.Item.Pressed ? PressedFill : HoverFill;
                FillRoundedButton(e.Graphics, new Rectangle(Point.Empty, e.Item.Size), fill, HoverBorder);
                if (e.Item is ToolStripSplitButton split)
                {
                    var x = split.DropDownButtonBounds.Left;
                    using (var pen = new Pen(SeparatorColor))
                        e.Graphics.DrawLine(pen, x, 5, x, e.Item.Height - 6);
                    DrawArrow(new ToolStripArrowRenderEventArgs(
                        e.Graphics, split, split.DropDownButtonBounds,
                        split.Enabled ? split.ForeColor : SystemColors.GrayText, ArrowDirection.Down));
                }
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected && !e.Item.Pressed) return;
                var rect = new Rectangle(Point.Empty, e.Item.Size);
                if (e.ToolStrip is ToolStripDropDown)
                    rect = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                var fill = e.Item.Pressed ? PressedFill : HoverFill;
                FillRoundedButton(e.Graphics, rect, fill, Color.Transparent, 4);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                using (var pen = new Pen(SeparatorColor))
                {
                    if (e.Vertical)
                    {
                        var x = e.Item.Width / 2;
                        e.Graphics.DrawLine(pen, x, 6, x, e.Item.Height - 7);
                    }
                    else
                    {
                        var y = e.Item.Height / 2;
                        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 9, y);
                    }
                }
            }
        }

        private sealed class ModernLightRenderer : ModernToolStripRenderer
        {
            public ModernLightRenderer() : base(new LightColors()) { }

            protected override Color HoverFill => SystemInformation.HighContrast ? SystemColors.Highlight : LightHover;
            protected override Color PressedFill => SystemInformation.HighContrast ? SystemColors.Highlight : LightSelection;
            protected override Color CheckedFill => SystemInformation.HighContrast ? SystemColors.Highlight : LightSelection;
            protected override Color HoverBorder => SystemInformation.HighContrast ? SystemColors.HighlightText : Color.FromArgb(204, 214, 226);
            protected override Color CheckedBorder => SystemInformation.HighContrast ? SystemColors.HighlightText : Color.FromArgb(166, 198, 232);
            protected override Color StripBorder => SystemInformation.HighContrast ? SystemColors.ControlDark : LightBorder;
            protected override Color SeparatorColor => SystemInformation.HighContrast ? SystemColors.ControlDark : LightBorder;
            protected override Color CheckGlyphColor => SystemColors.ControlText;
        }

        private sealed class LightColors : ProfessionalColorTable
        {
            public override Color ToolStripGradientBegin => LightSurface;
            public override Color ToolStripGradientMiddle => LightSurface;
            public override Color ToolStripGradientEnd => LightSurface;
            public override Color MenuStripGradientBegin => LightSurface;
            public override Color MenuStripGradientEnd => LightSurface;
            public override Color StatusStripGradientBegin => LightSurface;
            public override Color StatusStripGradientEnd => LightSurface;
            public override Color ToolStripDropDownBackground => SystemColors.Window;
            public override Color ImageMarginGradientBegin => SystemColors.Window;
            public override Color ImageMarginGradientMiddle => SystemColors.Window;
            public override Color ImageMarginGradientEnd => SystemColors.Window;
            public override Color MenuBorder => LightBorder;
            public override Color ToolStripBorder => LightBorder;
            public override Color SeparatorDark => LightBorder;
            public override Color SeparatorLight => LightSurface;
            public override Color MenuItemSelected => LightHover;
            public override Color MenuItemBorder => LightBorder;
            public override Color MenuItemSelectedGradientBegin => LightHover;
            public override Color MenuItemSelectedGradientEnd => LightHover;
            public override Color MenuItemPressedGradientBegin => LightSelection;
            public override Color MenuItemPressedGradientMiddle => LightSelection;
            public override Color MenuItemPressedGradientEnd => LightSelection;
            public override Color ButtonCheckedGradientBegin => LightSelection;
            public override Color ButtonCheckedGradientMiddle => LightSelection;
            public override Color ButtonCheckedGradientEnd => LightSelection;
            public override Color ButtonCheckedHighlightBorder => Color.FromArgb(166, 198, 232);
            public override Color ButtonSelectedGradientBegin => LightHover;
            public override Color ButtonSelectedGradientMiddle => LightHover;
            public override Color ButtonSelectedGradientEnd => LightHover;
            public override Color ButtonSelectedBorder => Color.FromArgb(204, 214, 226);
            public override Color ButtonPressedGradientBegin => LightSelection;
            public override Color ButtonPressedGradientMiddle => LightSelection;
            public override Color ButtonPressedGradientEnd => LightSelection;
        }

        private sealed class DarkRenderer : ModernToolStripRenderer
        {
            private readonly ConditionalWeakTable<Image, Image> softenedIcons = new ConditionalWeakTable<Image, Image>();

            public DarkRenderer() : base(new DarkColors()) { }

            protected override Color HoverFill => Raised;
            protected override Color PressedFill => Selection;
            protected override Color CheckedFill => Selection;
            protected override Color HoverBorder => Border;
            protected override Color CheckedBorder => Color.FromArgb(88, 128, 170);
            protected override Color StripBorder => Border;
            protected override Color SeparatorColor => Border;
            protected override Color CheckGlyphColor => Text;

            protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
            {
                if (e.Image is Bitmap bitmap && !ReferenceEquals(bitmap.Tag, ModernIcons.GeneratedTag) &&
                    bitmap.Width <= 32 && bitmap.Height <= 32)
                {
                    var image = softenedIcons.GetValue(bitmap, SoftenIconHighlights);
                    if (!ReferenceEquals(image, bitmap))
                        e = new ToolStripItemImageRenderEventArgs(e.Graphics, e.Item, image, e.ImageRectangle);
                }
                base.OnRenderItemImage(e);
            }

            private static Image SoftenIconHighlights(Image image)
            {
                var source = (Bitmap)image;
                Bitmap softened = null;
                for (var y = 0; y < source.Height; y++)
                {
                    for (var x = 0; x < source.Width; x++)
                    {
                        var pixel = source.GetPixel(x, y);
                        if (pixel.A == 0) continue;

                        // Old glyphs use near-white outlines. Keep the alpha and colored accents.
                        var minimum = Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
                        var spread = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - minimum;
                        if (minimum <= 165 || spread >= 24) continue;

                        var reduction = (int)Math.Round(68 * (minimum - 165) / 90.0 * (24 - spread) / 24.0);
                        if (reduction == 0) continue;
                        if (softened == null) softened = new Bitmap(source);
                        softened.SetPixel(x, y, Color.FromArgb(pixel.A,
                            pixel.R - reduction, pixel.G - reduction, pixel.B - reduction));
                    }
                }
                return softened ?? image;
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? Text : Muted;
                base.OnRenderItemText(e);
            }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = e.Item.Enabled ? Text : Muted;
                base.OnRenderArrow(e);
            }
        }

        private sealed class DarkColors : ProfessionalColorTable
        {
            public override Color ToolStripGradientBegin => Surface;
            public override Color ToolStripGradientMiddle => Surface;
            public override Color ToolStripGradientEnd => Surface;
            public override Color MenuStripGradientBegin => Surface;
            public override Color MenuStripGradientEnd => Surface;
            public override Color StatusStripGradientBegin => Surface;
            public override Color StatusStripGradientEnd => Surface;
            public override Color ToolStripDropDownBackground => Surface;
            public override Color ImageMarginGradientBegin => Surface;
            public override Color ImageMarginGradientMiddle => Surface;
            public override Color ImageMarginGradientEnd => Surface;
            public override Color MenuBorder => Border;
            public override Color ToolStripBorder => Border;
            public override Color OverflowButtonGradientBegin => Raised;
            public override Color OverflowButtonGradientMiddle => Raised;
            public override Color OverflowButtonGradientEnd => Raised;
            public override Color SeparatorDark => Border;
            public override Color SeparatorLight => Surface;
            public override Color MenuItemSelected => Raised;
            public override Color MenuItemBorder => Border;
            public override Color MenuItemSelectedGradientBegin => Raised;
            public override Color MenuItemSelectedGradientEnd => Raised;
            public override Color MenuItemPressedGradientBegin => Selection;
            public override Color MenuItemPressedGradientMiddle => Selection;
            public override Color MenuItemPressedGradientEnd => Selection;
            public override Color ButtonCheckedGradientBegin => Selection;
            public override Color ButtonCheckedGradientMiddle => Selection;
            public override Color ButtonCheckedGradientEnd => Selection;
            public override Color ButtonCheckedHighlightBorder => Border;
            public override Color ButtonSelectedGradientBegin => Raised;
            public override Color ButtonSelectedGradientMiddle => Raised;
            public override Color ButtonSelectedGradientEnd => Raised;
            public override Color ButtonSelectedBorder => Border;
            public override Color ButtonPressedGradientBegin => Selection;
            public override Color ButtonPressedGradientMiddle => Selection;
            public override Color ButtonPressedGradientEnd => Selection;
            public override Color CheckBackground => Selection;
            public override Color CheckPressedBackground => Selection;
            public override Color CheckSelectedBackground => Selection;
        }
    }

    internal sealed class ThemedTabControl : TabControl
    {
        private const int WM_NCHITTEST = 0x0084;
        private const int TCM_ADJUSTRECT = 0x1328;
        private const int HTTRANSPARENT = -1;
        private const int HTCLIENT = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private bool drawDarkBackground;
        private bool editorTabStyle;
        private TabPage dragTab;
        private Point dragStart;
        private bool dragging;
        private int dropInsertIndex = -1;
        private int hoveredTabIndex = -1;

        internal bool AllowTabReordering { get; set; }
        internal event Action<TabPage, int> TabReordered;
        internal int TabStripHeight => TabCount > 0 ? GetTabRect(0).Bottom : DisplayRectangle.Top;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == TCM_ADJUSTRECT && editorTabStyle && m.WParam == IntPtr.Zero)
            {
                var rc = Marshal.PtrToStructure<RECT>(m.LParam);
                rc.Left -= 4;
                rc.Right += 4;
                rc.Bottom += 4;
                rc.Top -= 2;
                Marshal.StructureToPtr(rc, m.LParam, false);
                return;
            }
            if (m.Msg == WM_NCHITTEST && (editorTabStyle || AllowTabReordering) && m.Result == (IntPtr)HTTRANSPARENT)
            {
                var lParam = m.LParam.ToInt64();
                var screenPoint = new Point((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF));
                if (IsPointOnTabStrip(PointToClient(screenPoint)))
                    m.Result = (IntPtr)HTCLIENT;
            }
        }

        internal void UseEditorTabStyle()
        {
            editorTabStyle = true;
            var scale = DeviceDpi / 96.0;
            ItemSize = new Size(0, (int)Math.Round(32 * scale));
            Padding = new Point((int)Math.Round(14 * scale), (int)Math.Round(5 * scale));
            DrawDarkBackground = drawDarkBackground;
        }

        internal void UseSubTabStyle()
        {
            editorTabStyle = true;
            AllowTabReordering = false;
            var scale = DeviceDpi / 96.0;
            ItemSize = new Size(0, (int)Math.Round(32 * scale));
            Padding = new Point((int)Math.Round(14 * scale), (int)Math.Round(5 * scale));
            DrawDarkBackground = drawDarkBackground;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string className, string windowTitle);

        private UpDownThemeHook upDownHook;

        private sealed class UpDownThemeHook : NativeWindow
        {
            private const int WM_PAINT = 0x000F;
            private const int WM_ERASEBKGND = 0x0014;
            private readonly ThemedTabControl owner;

            [StructLayout(LayoutKind.Sequential)]
            private struct PAINTSTRUCT
            {
                public IntPtr hdc;
                public int fErase;
                public RECT rcPaint;
                public int fRestore;
                public int fIncUpdate;
                [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
                public byte[] rgbReserved;
            }

            [DllImport("user32.dll")]
            private static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT lpPaint);

            [DllImport("user32.dll")]
            private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

            [DllImport("user32.dll")]
            private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

            public UpDownThemeHook(ThemedTabControl owner, IntPtr hwnd)
            {
                this.owner = owner;
                AssignHandle(hwnd);
            }

            protected override void WndProc(ref Message m)
            {
                if (owner.drawDarkBackground && m.Msg == WM_ERASEBKGND)
                {
                    m.Result = (IntPtr)1;
                    return;
                }
                if (owner.drawDarkBackground && m.Msg == WM_PAINT)
                {
                    var hdc = BeginPaint(Handle, out var ps);
                    try
                    {
                        GetClientRect(Handle, out var rc);
                        var w = Math.Max(1, rc.Right - rc.Left);
                        var h = Math.Max(1, rc.Bottom - rc.Top);
                        var half = w / 2;

                        using (var g = Graphics.FromHdc(hdc))
                        {
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            using (var bg = new SolidBrush(AppTheme.Surface))
                                g.FillRectangle(bg, 0, 0, w, h);
                            using (var border = new Pen(AppTheme.Border))
                            {
                                g.DrawRectangle(border, 0, 0, w - 1, h - 1);
                                g.DrawLine(border, half, 0, half, h - 1);
                            }

                            var cy = h / 2f;
                            var lx = half / 2f;
                            var rx = half + (w - half) / 2f;
                            using (var pen = new Pen(AppTheme.Text, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                            {
                                // Left chevron
                                g.DrawLines(pen, new[]
                                {
                                    new PointF(lx + 2f, cy - 3.5f),
                                    new PointF(lx - 2f, cy),
                                    new PointF(lx + 2f, cy + 3.5f)
                                });
                                // Right chevron
                                g.DrawLines(pen, new[]
                                {
                                    new PointF(rx - 2f, cy - 3.5f),
                                    new PointF(rx + 2f, cy),
                                    new PointF(rx - 2f, cy + 3.5f)
                                });
                            }
                        }
                    }
                    finally
                    {
                        EndPaint(Handle, ref ps);
                    }
                    m.Result = IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }
        }

        private void EnsureUpDownThemed()
        {
            if (!IsHandleCreated) return;
            var hwnd = FindWindowEx(Handle, IntPtr.Zero, "msctls_updown32", null);
            if (hwnd == IntPtr.Zero)
            {
                upDownHook?.ReleaseHandle();
                upDownHook = null;
                return;
            }
            if (upDownHook == null || upDownHook.Handle != hwnd)
            {
                upDownHook?.ReleaseHandle();
                upDownHook = new UpDownThemeHook(this, hwnd);
            }
            Invalidate(true);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            EnsureUpDownThemed();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            EnsureUpDownThemed();
        }

        protected override void Dispose(bool disposing)
        {
            upDownHook?.ReleaseHandle();
            upDownHook = null;
            base.Dispose(disposing);
        }

        internal bool DrawDarkBackground
        {
            get => drawDarkBackground;
            set
            {
                drawDarkBackground = value;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer,
                    value || editorTabStyle);
                EnsureUpDownThemed();
                Invalidate();
            }
        }

        internal int HitTestTab(Point clientPoint)
        {
            for (var i = 0; i < TabCount; i++)
                if (GetTabRect(i).Contains(clientPoint))
                    return i;
            return -1;
        }

        internal bool IsPointOnTabStrip(Point clientPoint)
        {
            if (clientPoint.X < 0 || clientPoint.Y < 0 || clientPoint.X > Width) return false;
            if (TabCount > 0)
            {
                var stripBottom = Math.Max(DisplayRectangle.Top, GetTabRect(0).Bottom);
                return clientPoint.Y <= stripBottom;
            }
            return clientPoint.Y < DisplayRectangle.Top;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!AllowTabReordering || e.Button != MouseButtons.Left) return;
            var hit = HitTestTab(e.Location);
            if (hit < 0) return;
            dragTab = TabPages[hit];
            dragStart = e.Location;
            dragging = false;
            dropInsertIndex = -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (editorTabStyle)
            {
                var hit = HitTestTab(e.Location);
                if (hit != hoveredTabIndex)
                {
                    hoveredTabIndex = hit;
                    Invalidate();
                }
            }
            if (!AllowTabReordering || dragTab == null || (e.Button & MouseButtons.Left) == 0) return;
            if (!dragging && DaxQueryTabs.OutsideDragThreshold(dragStart, e.Location))
            {
                dragging = true;
                Cursor = Cursors.SizeWE;
            }
            if (!dragging) return;

            var nextDrop = GetDropInsertIndex(e.X);
            if (nextDrop != dropInsertIndex)
            {
                dropInsertIndex = nextDrop;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredTabIndex >= 0)
            {
                hoveredTabIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || dragTab == null) return;
            var moved = dragTab;
            var wasDragging = dragging;
            var insertIndex = dropInsertIndex;
            CancelTabDrag();

            if (!wasDragging || insertIndex < 0) return;
            var currentIndex = TabPages.IndexOf(moved);
            if (currentIndex < 0) return;
            var targetIndex = insertIndex > currentIndex ? insertIndex - 1 : insertIndex;
            targetIndex = Math.Max(0, Math.Min(TabCount - 1, targetIndex));
            if (targetIndex != currentIndex)
                TabReordered?.Invoke(moved, targetIndex);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (dragTab != null && Control.MouseButtons == MouseButtons.None)
                CancelTabDrag();
        }

        private void CancelTabDrag()
        {
            var needsRedraw = dragging || dropInsertIndex >= 0;
            dragTab = null;
            dragging = false;
            dropInsertIndex = -1;
            Cursor = Cursors.Default;
            if (needsRedraw) Invalidate();
        }

        private int GetDropInsertIndex(int clientX)
        {
            for (var i = 0; i < TabCount; i++)
            {
                var bounds = GetTabRect(i);
                if (clientX < bounds.Left + bounds.Width / 2)
                    return i;
            }
            return TabCount;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (editorTabStyle) e.Graphics.Clear(DaxQueryTabs.TabBackColor(false));
            else if (drawDarkBackground) e.Graphics.Clear(AppTheme.Surface);
            else base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (editorTabStyle)
            {
                var dark = AppTheme.IsDark;
                var highContrast = SystemInformation.HighContrast;
                var stripBottom = TabCount > 0 ? GetTabRect(0).Bottom : DisplayRectangle.Top;
                using (var borderPen = new Pen(AppTheme.DividerColor))
                    e.Graphics.DrawLine(borderPen, 0, stripBottom - 1, Width, stripBottom - 1);

                using (var separator = new Pen(DaxQueryTabs.TabSeparatorColor))
                    for (var i = 0; i < TabCount; i++)
                    {
                        var bounds = GetTabRect(i);
                        var tabBounds = new Rectangle(bounds.X, 0, bounds.Width, stripBottom);
                        var selected = i == SelectedIndex;
                        var hovered = !selected && i == hoveredTabIndex;
                        var fill = highContrast
                            ? (selected ? SystemColors.Window : hovered ? SystemColors.Highlight : SystemColors.Control)
                            : selected
                                ? (dark ? AppTheme.Window : SystemColors.Window)
                                : hovered
                                    ? (dark ? AppTheme.Raised : AppTheme.LightHover)
                                    : DaxQueryTabs.TabBackColor(false);
                        var fillBounds = new Rectangle(tabBounds.X, tabBounds.Y, tabBounds.Width, Math.Max(0, tabBounds.Height - (selected ? 0 : 1)));
                        using (var background = new SolidBrush(fill))
                            e.Graphics.FillRectangle(background, fillBounds);

                        if (selected)
                        {
                            using (var accent = new SolidBrush(AppTheme.AccentColor))
                                e.Graphics.FillRectangle(accent, tabBounds.Left, tabBounds.Bottom - 2, tabBounds.Width, 2);
                        }

                        var textColor = highContrast
                            ? (hovered ? SystemColors.HighlightText : selected ? SystemColors.WindowText : SystemColors.ControlText)
                            : selected || hovered
                                ? (dark ? AppTheme.Text : SystemColors.ControlText)
                                : (dark ? AppTheme.Muted : AppTheme.LightMuted);
                        TextRenderer.DrawText(e.Graphics, TabPages[i].Text, Font, tabBounds, textColor,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                        if (selected && Focused && ShowFocusCues)
                        {
                            var focusRect = Rectangle.Inflate(tabBounds, -3, -4);
                            if (focusRect.Width > 2 && focusRect.Height > 2)
                                ControlPaint.DrawFocusRectangle(e.Graphics, focusRect, textColor, fill);
                        }

                        if (!selected && i + 1 != SelectedIndex)
                            e.Graphics.DrawLine(separator, tabBounds.Right - 1, tabBounds.Top + 7, tabBounds.Right - 1, tabBounds.Bottom - 8);
                    }
                if (dragging && dropInsertIndex >= 0 && TabCount > 0)
                {
                    var refBounds = dropInsertIndex < TabCount
                        ? GetTabRect(dropInsertIndex)
                        : GetTabRect(TabCount - 1);
                    var x = dropInsertIndex < TabCount ? refBounds.Left : refBounds.Right - 2;
                    using (var indicator = new SolidBrush(AppTheme.AccentColor))
                        e.Graphics.FillRectangle(indicator, x, refBounds.Top + 4, 2, Math.Max(0, refBounds.Height - 8));
                }
                return;
            }
            if (!drawDarkBackground)
            {
                base.OnPaint(e);
                return;
            }
            for (var i = 0; i < TabCount; i++)
            {
                var rect = GetTabRect(i);
                AppTheme.DrawTab(e.Graphics, this, i, rect);
                if (i == SelectedIndex && Focused && ShowFocusCues)
                {
                    var focusRect = Rectangle.Inflate(rect, -3, -3);
                    if (focusRect.Width > 2 && focusRect.Height > 2)
                        ControlPaint.DrawFocusRectangle(e.Graphics, focusRect, AppTheme.Text, AppTheme.Raised);
                }
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (drawDarkBackground || editorTabStyle) Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            if (drawDarkBackground || editorTabStyle) Invalidate();
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            if (drawDarkBackground || editorTabStyle) Invalidate();
        }
    }
}
