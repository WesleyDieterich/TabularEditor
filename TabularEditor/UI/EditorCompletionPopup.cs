using System;
using System.Collections.Generic;
using System.Drawing;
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
        private ImageList imageList;
        private bool disposed;

        public event Action<EditorCompletionItem> ItemAccepted;

        public bool IsOpen => !disposed && dropDown.Visible;

        public ImageList ImageList
        {
            get => imageList;
            set => imageList = value;
        }

        public EditorCompletionPopup(ScintillaCodeEditor editor)
        {
            this.editor = editor;

            listBox = new ListBox
            {
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                IntegralHeight = false,
                Font = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 9f),
                ItemHeight = (int)Math.Round(22 * editor.DeviceDpi / 96.0)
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
            var iconPad = imageList != null ? (int)(22 * scale) : 0;
            var padding = (int)(24 * scale) + iconPad + SystemInformation.VerticalScrollBarWidth;
            var maxTextWidth = items.Take(60).Max(item =>
                TextRenderer.MeasureText(item.DisplayText, listBox.Font, Size.Empty, TextFormatFlags.NoPrefix).Width);
            var area = Screen.FromControl(editor).WorkingArea;
            var width = Math.Min(Math.Max((int)(280 * scale), maxTextWidth + padding), Math.Max(200, area.Width - 24));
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

        private void AcceptSelected()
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
                itemTip.Show(body, listBox, listBox.Width + 4, 0, 15000);
        }

        private void HideItemTip()
        {
            if (listBox.IsHandleCreated)
                itemTip.Hide(listBox);
        }

        public void ApplyTheme()
        {
            if (disposed) return;
            var dark = AppTheme.IsDark;
            dropDown.BackColor = dark ? AppTheme.Border : AppTheme.LightBorder;
            listBox.BackColor = dark ? AppTheme.Surface : SystemColors.Window;
            listBox.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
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

            var back = selected
                ? (dark ? AppTheme.Selection : AppTheme.LightSelection)
                : (dark ? AppTheme.Surface : SystemColors.Window);
            var fore = selected
                ? (dark ? AppTheme.Text : SystemColors.WindowText)
                : (dark ? AppTheme.Text : SystemColors.WindowText);

            using (var brush = new SolidBrush(back))
                e.Graphics.FillRectangle(brush, e.Bounds);

            var textLeft = e.Bounds.Left + 6;
            if (imageList != null && item.ImageIndex >= 0 && item.ImageIndex < imageList.Images.Count)
            {
                var imgY = e.Bounds.Top + (e.Bounds.Height - imageList.ImageSize.Height) / 2;
                imageList.Draw(e.Graphics, textLeft, imgY, item.ImageIndex);
                textLeft += imageList.ImageSize.Width + 6;
            }

            var textRect = new Rectangle(textLeft, e.Bounds.Top, Math.Max(0, e.Bounds.Right - textLeft - 4), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, item.DisplayText, e.Font, textRect, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            itemTip.Dispose();
            dropDown.Dispose();
            listBox.Dispose();
        }
    }
}
