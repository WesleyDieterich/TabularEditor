using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using TabularEditor.UI;

namespace TabularEditor
{
    internal static class AppMessageBox
    {
        public static DialogResult Show(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon) =>
            Show(null, text, title, buttons, icon);

        public static DialogResult Show(IWin32Window owner, string text, string title, MessageBoxButtons buttons,
            MessageBoxIcon icon, MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
        {
            owner = owner ?? Form.ActiveForm;
            text = text?.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", Environment.NewLine) ?? "";
            if (SystemInformation.HighContrast)
                return MessageBox.Show(owner, text, title, buttons, icon, defaultButton);

            var surface = AppTheme.ElevatedBackColor;
            var foreground = AppTheme.TextPrimaryColor;
            var pad = AppTheme.DialogPadding;
            var screen = owner == null ? Screen.FromPoint(Cursor.Position) : Screen.FromHandle(owner.Handle);
            var width = Math.Min(520, screen.WorkingArea.Width - 32);
            var messageWidth = width - (pad * 2 + 44);
            var font = AppTheme.CreateUiFont(9f);
            var yesNo = buttons == MessageBoxButtons.YesNo || buttons == MessageBoxButtons.YesNoCancel;
            var messageHeight = TextRenderer.MeasureText(text, font, new Size(messageWidth, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
            var bodyHeight = Math.Min(Math.Max(44, messageHeight + 8), Math.Max(44, screen.WorkingArea.Height / 2));
            var scroll = messageHeight + 8 > bodyHeight;
            var symbolIcon = icon switch
            {
                MessageBoxIcon.Error => SystemIcons.Error,
                MessageBoxIcon.Question => SystemIcons.Question,
                MessageBoxIcon.Information => SystemIcons.Information,
                _ => SystemIcons.Warning
            };

            const int footerHeight = 54;
            using (font)
            using (var dialog = new Form
            {
                Text = title, Font = font, ClientSize = new Size(width, bodyHeight + pad * 2 + footerHeight),
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                ShowInTaskbar = false, StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent
            })
            using (var image = symbolIcon.ToBitmap())
            {
                var symbol = new PictureBox { Image = image, SizeMode = PictureBoxSizeMode.CenterImage, Bounds = new Rectangle(pad, pad, 32, 32), BackColor = surface };
                // Static confirmation text does not accept focus or show an editing caret.
                Control message = yesNo && !scroll
                    ? new Label { Text = text, UseMnemonic = false, TextAlign = ContentAlignment.TopLeft }
                    : new TextBox
                    {
                        Text = text, ReadOnly = true, Multiline = true, TabStop = false, BorderStyle = BorderStyle.None,
                        ScrollBars = scroll ? ScrollBars.Vertical : ScrollBars.None, AccessibleName = "Message"
                    };
                message.Bounds = new Rectangle(pad + 44, pad + 2, messageWidth, bodyHeight);
                if (scroll) DialogTheme.EnsureScrollBarTheme(message);

                var footer = new Panel { Dock = DockStyle.Bottom, Height = footerHeight };
                AppTheme.ApplyDialogFooter(footer);

                var hasSecond = buttons != MessageBoxButtons.OK;
                var hasThird = buttons == MessageBoxButtons.YesNoCancel;
                var defaultIdx = defaultButton == MessageBoxDefaultButton.Button3 && hasThird ? 3
                    : defaultButton == MessageBoxDefaultButton.Button2 && hasSecond ? 2 : 1;

                var first = CreateButton(yesNo ? "Yes" : "OK", yesNo ? DialogResult.Yes : DialogResult.OK, primary: defaultIdx == 1);
                var second = hasSecond ? CreateButton(yesNo ? "No" : "Cancel", yesNo ? DialogResult.No : DialogResult.Cancel, primary: defaultIdx == 2) : null;
                var third = hasThird ? CreateButton("Cancel", DialogResult.Cancel, primary: defaultIdx == 3) : null;

                var btnH = AppTheme.InputHeight;
                var btnY = (footerHeight - btnH) / 2;
                var gap = 8;
                var rightX = width - pad;

                if (third != null)
                {
                    var w = Math.Max(84, third.PreferredWidth());
                    third.SetBounds(rightX - w, btnY, w, btnH);
                    rightX = third.Left - gap;
                    footer.Controls.Add(third);
                }
                if (second != null)
                {
                    var w = Math.Max(84, second.PreferredWidth());
                    second.SetBounds(rightX - w, btnY, w, btnH);
                    rightX = second.Left - gap;
                    footer.Controls.Add(second);
                }
                var firstW = Math.Max(84, first.PreferredWidth());
                first.SetBounds(rightX - firstW, btnY, firstW, btnH);
                footer.Controls.Add(first);

                dialog.Controls.AddRange(new Control[] { symbol, message, footer });
                dialog.AcceptButton = defaultIdx == 3 && third != null ? third : defaultIdx == 2 && second != null ? second : first;
                dialog.CancelButton = third ?? second ?? first;

                AppTheme.Apply(dialog);
                dialog.BackColor = symbol.BackColor = message.BackColor = surface;
                message.ForeColor = foreground;
                AppTheme.ApplyDialogFooter(footer);
                first.ApplyTheme();
                second?.ApplyTheme();
                third?.ApplyTheme();

                dialog.ActiveControl = (Control)dialog.AcceptButton;
                var result = owner == null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
                return result == DialogResult.Cancel && buttons == MessageBoxButtons.YesNo ? DialogResult.No : result;
            }
        }

        private static ModernButton CreateButton(string text, DialogResult result, bool primary) => new ModernButton(text, primary)
        {
            DialogResult = result
        };
    }
}

namespace TabularEditor.UI
{
    /// <summary>
    /// Shared minimalist theming helper for modal dialogs and tool windows in both Light & Dark themes.
    /// Ensures consistent surfaces, 1px hairlines, WCAG AA+ contrast, DataGridView styling,
    /// dark-mode Win32 scrollbars, and High Contrast fallback.
    /// </summary>
    internal static class DialogTheme
    {
        public static void Apply(Form form)
        {
            if (form == null || form.IsDisposed) return;
            AppTheme.Apply(form);

            if (SystemInformation.HighContrast) return;

            form.BackColor = AppTheme.ElevatedBackColor;
            form.ForeColor = AppTheme.TextPrimaryColor;
            ApplyControls(form, form.AcceptButton as Button);
        }

        public static void ApplyContainer(Control container, Button acceptButton = null)
        {
            if (container == null || container.IsDisposed || SystemInformation.HighContrast) return;
            ApplyControls(container, acceptButton);
        }

        public static void StyleFooter(Panel footer)
        {
            AppTheme.ApplyDialogFooter(footer);
        }

        public static void StyleBanner(Control banner, Label label, StatusTone tone)
        {
            if (banner == null || banner.IsDisposed) return;
            AppTheme.GetStatusColors(tone, out var bg, out var fg);
            banner.BackColor = bg;
            banner.ForeColor = fg;
            if (label != null && !label.IsDisposed)
            {
                label.BackColor = bg;
                label.ForeColor = fg;
            }
        }

        public static void StyleButton(Button button, bool primary = false)
        {
            if (button == null || button.IsDisposed || SystemInformation.HighContrast) return;
            button.UseVisualStyleBackColor = false;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 1;
            if (primary)
            {
                button.BackColor = AppTheme.PrimaryButtonBackColor;
                button.ForeColor = AppTheme.PrimaryButtonForeColor;
                button.FlatAppearance.BorderColor = AppTheme.PrimaryButtonBorderColor;
                button.FlatAppearance.MouseOverBackColor = AppTheme.PrimaryButtonHoverBackColor;
                button.FlatAppearance.MouseDownBackColor = AppTheme.PrimaryButtonPressedBackColor;
            }
            else
            {
                button.BackColor = AppTheme.SurfaceBackColor;
                button.ForeColor = AppTheme.TextPrimaryColor;
                button.FlatAppearance.BorderColor = AppTheme.ControlBorderColor;
                button.FlatAppearance.MouseOverBackColor = AppTheme.HoverBackColor;
                button.FlatAppearance.MouseDownBackColor = AppTheme.SelectionBackColor;
            }
        }

        public static void EnsureScrollBarTheme(Control control)
        {
            if (control == null || control.IsDisposed) return;
            control.HandleCreated -= OnScrollableHandleCreated;
            control.HandleCreated += OnScrollableHandleCreated;
            if (control.IsHandleCreated)
                AppTheme.ApplyScrollBarTheme(control);
        }

        private static void OnScrollableHandleCreated(object sender, EventArgs e)
        {
            if (sender is Control control && !control.IsDisposed)
                AppTheme.ApplyScrollBarTheme(control);
        }

        public static void StyleDataGrid(DataGridView grid, int minRowHeight = 26, int minHeaderHeight = 28)
        {
            if (grid == null || grid.IsDisposed) return;
            Font headerFont = null;
            ModernUi.StyleGrid(grid, ref headerFont, minRowHeight, minHeaderHeight);
            if (headerFont != null)
            {
                var captured = headerFont;
                grid.Disposed += (s, e) => captured.Dispose();
            }
        }

        private static void ApplyControls(Control parent, Button acceptButton)
        {
            foreach (Control child in parent.Controls)
            {
                if (child.IsDisposed) continue;

                if (child.ContextMenuStrip != null)
                    AppTheme.ApplyContextMenu(child.ContextMenuStrip);

                if (child is ModernButton mb)
                {
                    mb.ApplyTheme();
                    continue;
                }
                if (child is ModernDropdown md)
                {
                    md.ApplyTheme();
                    continue;
                }
                if (child is ModernSearchBox ms)
                {
                    ms.ApplyTheme();
                    continue;
                }
                if (child is ModernCommandBar mcb)
                {
                    mcb.ApplyTheme();
                    ApplyControls(mcb, acceptButton);
                    continue;
                }
                if (child is ModernTreeViewAdv mtv)
                {
                    mtv.ApplyTheme();
                    continue;
                }
                if (child is DataGridView grid)
                {
                    StyleDataGrid(grid);
                    continue;
                }
                if (child is Button btn)
                {
                    StyleButton(btn, primary: btn == acceptButton);
                    continue;
                }
                if (child is CheckBox cb)
                {
                    AppTheme.ApplyCheckBoxTheme(cb);
                    continue;
                }
                if (child is RadioButton rb)
                {
                    rb.ForeColor = AppTheme.TextPrimaryColor;
                    continue;
                }
                if (child is LinkLabel ll)
                {
                    ll.LinkColor = AppTheme.AccentColor;
                    ll.ActiveLinkColor = AppTheme.TextPrimaryColor;
                    ll.VisitedLinkColor = AppTheme.AccentColor;
                    continue;
                }
                if (child is ToolStrip strip)
                {
                    if (!AppTheme.IsDark)
                    {
                        strip.Renderer = AppTheme.LightWorkspaceRenderer;
                        strip.BackColor = strip is StatusStrip ? AppTheme.CanvasBackColor : AppTheme.SubtleBackColor;
                        strip.ForeColor = AppTheme.TextPrimaryColor;
                    }
                    continue;
                }
                if (child is PropertyGrid pg)
                {
                    if (!AppTheme.IsDark)
                    {
                        pg.ViewBackColor = AppTheme.SurfaceBackColor;
                        pg.ViewForeColor = AppTheme.TextPrimaryColor;
                        pg.ViewBorderColor = AppTheme.DividerColor;
                        pg.LineColor = AppTheme.DividerColor;
                        pg.CategorySplitterColor = AppTheme.SubtleBackColor;
                        pg.CategoryForeColor = AppTheme.AccentColor;
                        pg.HelpBackColor = AppTheme.SubtleBackColor;
                        pg.HelpForeColor = AppTheme.TextSecondaryColor;
                        pg.HelpBorderColor = AppTheme.DividerColor;
                        pg.DisabledItemForeColor = AppTheme.TextMutedColor;
                    }
                    continue;
                }
                if (child is RichTextBox rtb)
                {
                    rtb.BackColor = AppTheme.SurfaceBackColor;
                    rtb.ForeColor = AppTheme.TextPrimaryColor;
                    EnsureScrollBarTheme(rtb);
                    continue;
                }
                if (child is TextBoxBase tb)
                {
                    tb.BackColor = tb.ReadOnly ? AppTheme.SubtleBackColor : AppTheme.InputBackColor;
                    tb.ForeColor = AppTheme.TextPrimaryColor;
                    if (tb.BorderStyle == BorderStyle.Fixed3D)
                        tb.BorderStyle = BorderStyle.FixedSingle;
                    if (tb is TextBox t && t.Multiline && t.ScrollBars != ScrollBars.None)
                        EnsureScrollBarTheme(t);
                    continue;
                }
                if (child is ComboBox combo)
                {
                    combo.BackColor = AppTheme.InputBackColor;
                    combo.ForeColor = AppTheme.TextPrimaryColor;
                    continue;
                }
                if (child is NumericUpDown nud)
                {
                    nud.BackColor = AppTheme.InputBackColor;
                    nud.ForeColor = AppTheme.TextPrimaryColor;
                    continue;
                }
                if (child is ListBox || child is ListView || child is TreeView || child is Aga.Controls.Tree.TreeViewAdv)
                {
                    child.BackColor = AppTheme.SurfaceBackColor;
                    child.ForeColor = AppTheme.TextPrimaryColor;
                    if (child is ListBox lb && lb.BorderStyle == BorderStyle.Fixed3D) lb.BorderStyle = BorderStyle.FixedSingle;
                    if (child is ListView lv && lv.BorderStyle == BorderStyle.Fixed3D) lv.BorderStyle = BorderStyle.FixedSingle;
                    if (child is TreeView tv && tv.BorderStyle == BorderStyle.Fixed3D) tv.BorderStyle = BorderStyle.FixedSingle;
                    if (child is Aga.Controls.Tree.TreeViewAdv tva)
                        tva.LineColor = AppTheme.DividerColor;
                    EnsureScrollBarTheme(child);
                    continue;
                }
                if (child is TabPage tp)
                {
                    tp.UseVisualStyleBackColor = false;
                    tp.BackColor = AppTheme.ElevatedBackColor;
                    tp.ForeColor = AppTheme.TextPrimaryColor;
                    ApplyControls(tp, acceptButton);
                    continue;
                }
                if (child is GroupBox gb)
                {
                    gb.ForeColor = AppTheme.TextPrimaryColor;
                    ApplyControls(gb, acceptButton);
                    continue;
                }
                if (child is Label lbl)
                {
                    if (lbl.ForeColor == SystemColors.GrayText)
                        lbl.ForeColor = AppTheme.TextMutedColor;
                    else if (lbl.ForeColor == SystemColors.ControlText || lbl.ForeColor == Color.Black)
                        lbl.ForeColor = AppTheme.TextPrimaryColor;
                    continue;
                }

                if (child.HasChildren)
                    ApplyControls(child, acceptButton);
            }
        }
    }
}
