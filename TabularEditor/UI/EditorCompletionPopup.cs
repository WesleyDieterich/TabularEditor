using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TabularEditor.UI
{
    internal sealed class EditorCompletionItem
    {
        public string DisplayText { get; }
        public string InsertText { get; }
        public string ToolTipTitle { get; set; }
        public string ToolTipText { get; set; }
        public string KindTag { get; set; }
        public string SecondaryText { get; set; }
        public Color? KindColor { get; set; }
        public bool AppendParentheses { get; set; }
        public int ImageIndex { get; set; } = -1;

        public EditorCompletionItem(string displayText, string insertText = null)
        {
            DisplayText = displayText;
            InsertText = insertText ?? displayText;
        }

        public override string ToString() => DisplayText;
    }

    internal sealed class EditorCompletionPopup : IDisposable
    {
        private readonly ScintillaCodeEditor editor;
        private readonly ToolStripDropDown dropDown;
        private readonly ListBox listBox;
        private readonly ToolTip itemTip = new ToolTip();
        private readonly Font badgeFont;
        private readonly Font secondaryFont;
        private ImageList imageList;
        private bool disposed;

        public event Action<EditorCompletionItem> ItemAccepted;

        public bool IsOpen => !disposed && dropDown.Visible;
        public EditorCompletionItem SelectedItem => IsOpen ? listBox.SelectedItem as EditorCompletionItem : null;

        public ImageList ImageList
        {
            get => imageList;
            set => imageList = value;
        }

        public EditorCompletionPopup(ScintillaCodeEditor editor)
        {
            this.editor = editor;
            badgeFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 8.25f);
            secondaryFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 8.5f);

            listBox = new ListBox
            {
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                IntegralHeight = false,
                Font = AppTheme.CreateUiFont(9f),
                ItemHeight = (int)Math.Round(AppTheme.RowHeight * editor.DeviceDpi / 96.0)
            };
            listBox.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(listBox);
            listBox.DrawItem += OnDrawItem;
            listBox.SelectedIndexChanged += (s, e) => ShowSelectedItemTip();
            listBox.MouseDoubleClick += (s, e) => AcceptSelected();

            var host = new ToolStripControlHost(listBox)
            {
                AutoSize = false,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            dropDown = new ToolStripDropDown
            {
                AutoClose = false,
                DropShadowEnabled = false,
                Margin = Padding.Empty,
                Padding = new Padding(1)
            };
            dropDown.Items.Add(host);
            dropDown.Closing += (s, e) => HideItemTip();

            ApplyTheme();
        }

        public void Show(IReadOnlyList<EditorCompletionItem> items, int anchorPosition)
        {
            if (disposed || items == null || items.Count == 0 || !editor.IsHandleCreated)
            {
                Close();
                return;
            }

            listBox.BeginUpdate();
            try
            {
                listBox.Items.Clear();
                foreach (var item in items)
                    listBox.Items.Add(item);
                if (listBox.Items.Count > 0)
                    listBox.SelectedIndex = 0;
            }
            finally
            {
                listBox.EndUpdate();
            }

            var scale = editor.DeviceDpi / 96f;
            var hasBadges = items.Take(40).Any(it => !string.IsNullOrEmpty(it.KindTag));
            var iconPad = imageList != null ? (int)(22 * scale) : (hasBadges ? (int)(38 * scale) : 0);
            var padding = (int)(26 * scale) + iconPad + SystemInformation.VerticalScrollBarWidth;
            var maxTextWidth = items.Take(60).Max(item =>
            {
                var mainW = TextRenderer.MeasureText(item.DisplayText, listBox.Font, Size.Empty, TextFormatFlags.NoPrefix).Width;
                var secW = string.IsNullOrEmpty(item.SecondaryText)
                    ? 0
                    : TextRenderer.MeasureText(item.SecondaryText, secondaryFont, Size.Empty, TextFormatFlags.NoPrefix).Width + (int)(16 * scale);
                return mainW + secW;
            });
            var area = Screen.FromControl(editor).WorkingArea;
            var width = Math.Min(Math.Max((int)(300 * scale), maxTextWidth + padding), Math.Min((int)(560 * scale), Math.Max(220, area.Width - 24)));
            var visibleRows = Math.Min(items.Count, 10);
            var height = visibleRows * listBox.ItemHeight + 4;

            listBox.Size = new Size(width, height);
            dropDown.Items[0].Size = listBox.Size;
            dropDown.Size = new Size(width + 2, height + 2);

            var posX = editor.PointXFromPosition(anchorPosition);
            var posY = editor.PointYFromPosition(anchorPosition);
            var lineHeight = editor.GetLineHeight(editor.LineFromPosition(anchorPosition));
            var below = editor.PointToScreen(new Point(posX, posY + lineHeight + 2));
            var above = editor.PointToScreen(new Point(posX, posY - dropDown.Height - 2));
            var screenY = below.Y + dropDown.Height <= area.Bottom ? below.Y : Math.Max(area.Top, above.Y);
            var screenX = Math.Max(area.Left, Math.Min(below.X, area.Right - dropDown.Width));

            if (!dropDown.Visible)
                dropDown.Show(screenX, screenY);
            else
                dropDown.Location = new Point(screenX, screenY);

            ShowSelectedItemTip();
        }

        public void Close()
        {
            if (disposed) return;
            HideItemTip();
            if (dropDown.Visible)
                dropDown.Close();
        }

        public bool HandleKeyDown(KeyEventArgs e)
        {
            if (!IsOpen) return false;

            switch (e.KeyCode)
            {
                case Keys.Down:
                    MoveSelection(1);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return true;
                case Keys.Up:
                    MoveSelection(-1);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return true;
                case Keys.PageDown:
                    MoveSelection(8);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return true;
                case Keys.PageUp:
                    MoveSelection(-8);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return true;
                case Keys.Enter:
                case Keys.Tab:
                    AcceptSelected();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return true;
                case Keys.Escape:
                    Close();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return true;
                default:
                    return false;
            }
        }

        private void MoveSelection(int delta)
        {
            if (listBox.Items.Count == 0) return;
            var next = Math.Max(0, Math.Min(listBox.Items.Count - 1, listBox.SelectedIndex + delta));
            listBox.SelectedIndex = next;
        }

        internal void AcceptSelected()
        {
            if (!(listBox.SelectedItem is EditorCompletionItem item)) return;
            Close();
            ItemAccepted?.Invoke(item);
        }

        private void ShowSelectedItemTip()
        {
            if (!IsOpen || !(listBox.SelectedItem is EditorCompletionItem item))
            {
                HideItemTip();
                return;
            }
            var body = string.IsNullOrWhiteSpace(item.ToolTipTitle)
                ? item.ToolTipText
                : string.IsNullOrWhiteSpace(item.ToolTipText)
                    ? item.ToolTipTitle
                    : item.ToolTipTitle + Environment.NewLine + item.ToolTipText;

            if (string.IsNullOrWhiteSpace(body))
            {
                HideItemTip();
                return;
            }
            if (listBox.IsHandleCreated)
            {
                var area = Screen.FromControl(editor).WorkingArea;
                var screenPos = listBox.PointToScreen(new Point(listBox.Width + 4, 0));
                var tipSize = TextRenderer.MeasureText(body, SystemFonts.StatusFont, new Size(420, 0), TextFormatFlags.WordBreak);
                var tipX = screenPos.X + tipSize.Width + 16 <= area.Right
                    ? listBox.Width + 4
                    : Math.Max(-listBox.Left, -(tipSize.Width + 20));
                itemTip.Show(body, listBox, tipX, 0, 15000);
            }
        }

        private void HideItemTip()
        {
            if (listBox.IsHandleCreated)
                itemTip.Hide(listBox);
        }

        public void ApplyTheme()
        {
            if (disposed) return;
            dropDown.BackColor = AppTheme.ControlBorderColor;
            listBox.BackColor = AppTheme.ElevatedBackColor;
            listBox.ForeColor = AppTheme.TextPrimaryColor;
            if (listBox.IsHandleCreated)
                AppTheme.ApplyScrollBarTheme(listBox);
            AppTheme.ApplyToolTip(itemTip);
            listBox.Invalidate();
        }

        private void OnDrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= listBox.Items.Count) return;
            var item = (EditorCompletionItem)listBox.Items[e.Index];
            var selected = (e.State & DrawItemState.Selected) != 0;
            var dark = AppTheme.IsDark;
            var highContrast = SystemInformation.HighContrast;

            using (var clear = new SolidBrush(AppTheme.ElevatedBackColor))
                e.Graphics.FillRectangle(clear, e.Bounds);

            if (selected)
            {
                var pill = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 1, Math.Max(1, e.Bounds.Width - 5), Math.Max(1, e.Bounds.Height - 2));
                var prevSmooth = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(pill, AppTheme.CornerRadiusSmall))
                    using (var brush = new SolidBrush(AppTheme.SelectionBackColor))
                        e.Graphics.FillPath(brush, path);
                }
                finally
                {
                    e.Graphics.SmoothingMode = prevSmooth;
                }
            }

            var fore = selected && highContrast ? SystemColors.HighlightText : AppTheme.TextPrimaryColor;

            var textLeft = e.Bounds.Left + 8;
            if (imageList != null && item.ImageIndex >= 0 && item.ImageIndex < imageList.Images.Count)
            {
                var imgY = e.Bounds.Top + (e.Bounds.Height - imageList.ImageSize.Height) / 2;
                imageList.Draw(e.Graphics, textLeft, imgY, item.ImageIndex);
                textLeft += imageList.ImageSize.Width + 6;
            }
            else if (!string.IsNullOrEmpty(item.KindTag))
            {
                var scale = editor.DeviceDpi / 96f;
                var badgeW = (int)Math.Round(30 * scale);
                var badgeH = Math.Max(16, e.Bounds.Height - 8);
                var badgeRect = new Rectangle(textLeft, e.Bounds.Top + (e.Bounds.Height - badgeH) / 2, badgeW, badgeH);
                var accent = item.KindColor ?? AppTheme.AccentColor;
                var badgeFill = Color.FromArgb(dark ? 44 : 28, accent);

                var prevSmooth = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(badgeRect, AppTheme.CornerRadiusSmall))
                    using (var fill = new SolidBrush(badgeFill))
                        e.Graphics.FillPath(fill, path);
                }
                finally
                {
                    e.Graphics.SmoothingMode = prevSmooth;
                }

                TextRenderer.DrawText(e.Graphics, item.KindTag, badgeFont, badgeRect, accent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                textLeft = badgeRect.Right + 6;
            }

            var rightEdge = e.Bounds.Right - 8;
            if (!string.IsNullOrEmpty(item.SecondaryText))
            {
                var secColor = selected && highContrast ? SystemColors.HighlightText : AppTheme.TextMutedColor;
                var secSize = TextRenderer.MeasureText(item.SecondaryText, secondaryFont, Size.Empty, TextFormatFlags.NoPrefix);
                var maxSecW = Math.Max(40, (e.Bounds.Width - (textLeft - e.Bounds.Left)) / 3);
                var secW = Math.Min(secSize.Width + 4, maxSecW);
                var secRect = new Rectangle(rightEdge - secW, e.Bounds.Top, secW, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, item.SecondaryText, secondaryFont, secRect, secColor,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                rightEdge = secRect.Left - 8;
            }

            var textRect = new Rectangle(textLeft, e.Bounds.Top, Math.Max(0, rightEdge - textLeft), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, item.DisplayText, e.Font, textRect, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            badgeFont?.Dispose();
            secondaryFont?.Dispose();
            itemTip.Dispose();
            dropDown.Dispose();
            listBox.Dispose();
        }
    }
}
