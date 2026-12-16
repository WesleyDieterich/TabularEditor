using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using TabularEditor.UI;
using TabularEditor.UI.Extensions;

namespace TabularEditor
{
    public class ToolStripSpringTextBox : ToolStripControlHost
    {
        private readonly SearchHostPanel hostPanel;
        private readonly TextBox innerTextBox;
        private string placeholderText = "Search...";

        public ToolStripSpringTextBox() : this(new SearchHostPanel())
        {
        }

        private ToolStripSpringTextBox(SearchHostPanel panel) : base(panel)
        {
            hostPanel = panel;
            innerTextBox = panel.TextBox;
            AutoSize = true;
            Margin = new Padding(0, 2, 6, 2);

            innerTextBox.TextChanged += (s, e) => OnTextChanged(e);
            innerTextBox.KeyDown += (s, e) => KeyDown?.Invoke(this, e);
            innerTextBox.HandleCreated += (s, e) => ApplyCueBanner();
            ApplyTheme();
        }

        public TextBox TextBox => innerTextBox;

        public string PlaceholderText
        {
            get => placeholderText;
            set
            {
                placeholderText = value ?? string.Empty;
                hostPanel.PlaceholderText = placeholderText;
                ApplyCueBanner();
                hostPanel.Invalidate();
            }
        }

        public int MaxLength
        {
            get => innerTextBox.MaxLength;
            set => innerTextBox.MaxLength = value;
        }

        public override string Text
        {
            get => innerTextBox.Text;
            set => innerTextBox.Text = value ?? string.Empty;
        }

        public new event KeyEventHandler KeyDown;

        public new void Focus() => innerTextBox.Focus();

        public void SelectAll() => innerTextBox.SelectAll();

        public void ApplyTheme()
        {
            hostPanel.ApplyTheme();
            ApplyCueBanner();
        }

        private void ApplyCueBanner()
        {
            if (innerTextBox.IsHandleCreated && !string.IsNullOrEmpty(placeholderText))
                innerTextBox.SetCueBanner(placeholderText);
        }

        public override Size GetPreferredSize(Size constrainingSize)
        {
            if (IsOnOverflow || Owner == null || Owner.Orientation == Orientation.Vertical)
                return new Size(140, 26);

            var width = Owner.DisplayRectangle.Width;
            if (Owner.OverflowButton.Visible)
            {
                width = width - Owner.OverflowButton.Width - Owner.OverflowButton.Margin.Horizontal;
            }

            var springBoxCount = 0;
            foreach (ToolStripItem item in Owner.Items)
            {
                if (!item.Available || item.IsOnOverflow) continue;

                if (item is ToolStripSpringTextBox)
                {
                    springBoxCount++;
                    width -= item.Margin.Horizontal;
                }
                else
                {
                    width = width - item.Width - item.Margin.Horizontal;
                }
            }

            if (springBoxCount > 1) width /= springBoxCount;
            if (width < 80) width = 80;

            var height = (int)Math.Round(26 * (hostPanel.DeviceDpi / 96.0));
            return new Size(width, Math.Max(24, height));
        }

        private sealed class SearchHostPanel : Panel
        {
            private readonly TextBox textBox;
            public string PlaceholderText { get; set; } = "Search...";

            public TextBox TextBox => textBox;

            public SearchHostPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Height = 26;
                Cursor = Cursors.IBeam;

                textBox = new TextBox
                {
                    BorderStyle = BorderStyle.None,
                    Font = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 9f)
                };
                textBox.GotFocus += (s, e) => Invalidate();
                textBox.LostFocus += (s, e) => Invalidate();
                textBox.TextChanged += (s, e) => Invalidate();
                Controls.Add(textBox);

                Click += (s, e) => textBox.Focus();
                Layout += (s, e) => CenterTextBox();
                SizeChanged += (s, e) => CenterTextBox();
                textBox.FontChanged += (s, e) => CenterTextBox();
            }

            private void CenterTextBox()
            {
                const int padX = 8;
                var tbHeight = textBox.PreferredHeight;
                var y = Math.Max(2, (Height - tbHeight) / 2);
                textBox.SetBounds(padX, y, Math.Max(20, Width - padX * 2), tbHeight);
            }

            public void ApplyTheme()
            {
                var dark = AppTheme.IsDark;
                BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
                textBox.BackColor = dark ? AppTheme.Window : SystemColors.Window;
                textBox.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
                CenterTextBox();
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var dark = AppTheme.IsDark;
                var outerBg = Parent?.BackColor ?? (dark ? AppTheme.Surface : AppTheme.LightSurface);
                e.Graphics.Clear(outerBg);

                var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(rect, 4))
                    {
                        using (var fill = new SolidBrush(dark ? AppTheme.Window : SystemColors.Window))
                            e.Graphics.FillPath(fill, path);
                        using (var pen = new Pen(textBox.Focused ? AppTheme.AccentColor : AppTheme.DividerColor))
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
}
