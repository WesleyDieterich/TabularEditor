using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ScintillaNET;
using TabularEditor.UI.Extensions;

namespace TabularEditor.UI
{
    internal sealed class EditorFindReplaceDialog : UserControl
    {
        private readonly ScintillaCodeEditor editor;
        private readonly Panel findBoxHost;
        private readonly TextBox txtFind;
        private readonly Panel replaceBoxHost;
        private readonly TextBox txtReplace;
        private readonly FindBarButton btnMatchCase;
        private readonly FindBarButton btnWholeWord;
        private readonly Label lblStatus;
        private readonly FindBarButton btnFindPrev;
        private readonly FindBarButton btnFindNext;
        private readonly FindBarButton btnClose;
        private readonly FindBarButton btnReplace;
        private readonly FindBarButton btnReplaceAll;
        private readonly ToolTip toolTip = new ToolTip();

        private Control attachedParent;
        private bool replaceMode;
        private bool matchCase;
        private bool wholeWord;

        public EditorFindReplaceDialog(ScintillaCodeEditor editor)
        {
            this.editor = editor;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Visible = false;
            TabStop = false;
            Font = AppTheme.CreateUiFont(9f);

            findBoxHost = new Panel { Padding = new Padding(1) };
            txtFind = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "Find" };
            findBoxHost.Controls.Add(txtFind);

            replaceBoxHost = new Panel { Padding = new Padding(1), Visible = false };
            txtReplace = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "Replace with" };
            replaceBoxHost.Controls.Add(txtReplace);

            btnMatchCase = CreateIconButton("Aa", "Match case", "Match case");
            btnWholeWord = CreateIconButton("W", "Match whole word", "Match whole word");
            lblStatus = new Label
            {
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                AccessibleName = "Match status"
            };
            btnFindPrev = CreateIconButton("↑", "Previous match (Shift+Enter / Shift+F3)", "Previous match");
            btnFindNext = CreateIconButton("↓", "Next match (Enter / F3)", "Next match");
            btnClose = CreateIconButton("×", "Close (Esc / Ctrl+F)", "Close find bar");

            btnReplace = CreateIconButton("Replace", "Replace current match", "Replace current match");
            btnReplace.Visible = false;
            btnReplaceAll = CreateIconButton("All", "Replace all matches", "Replace all matches");
            btnReplaceAll.Visible = false;

            btnMatchCase.Click += (s, e) =>
            {
                matchCase = !matchCase;
                btnMatchCase.Active = matchCase;
                UpdateMatchCount();
                if (!string.IsNullOrEmpty(txtFind.Text)) Find(forward: true, fromCurrentSelection: true);
            };
            btnWholeWord.Click += (s, e) =>
            {
                wholeWord = !wholeWord;
                btnWholeWord.Active = wholeWord;
                UpdateMatchCount();
                if (!string.IsNullOrEmpty(txtFind.Text)) Find(forward: true, fromCurrentSelection: true);
            };
            btnFindNext.Click += (s, e) => Find(forward: true);
            btnFindPrev.Click += (s, e) => Find(forward: false);
            btnClose.Click += (s, e) => HideWidget();
            btnReplace.Click += (s, e) => ReplaceCurrent();
            btnReplaceAll.Click += (s, e) => ReplaceAll();

            txtFind.TextChanged += (s, e) =>
            {
                UpdateMatchCount();
                if (!string.IsNullOrEmpty(txtFind.Text))
                    Find(forward: true, fromCurrentSelection: true);
            };
            txtFind.GotFocus += (s, e) => findBoxHost.Invalidate();
            txtFind.LostFocus += (s, e) => findBoxHost.Invalidate();
            txtReplace.GotFocus += (s, e) => replaceBoxHost.Invalidate();
            txtReplace.LostFocus += (s, e) => replaceBoxHost.Invalidate();

            findBoxHost.Paint += (s, e) => PaintInputBorder(findBoxHost, txtFind, e.Graphics);
            replaceBoxHost.Paint += (s, e) => PaintInputBorder(replaceBoxHost, txtReplace, e.Graphics);
            findBoxHost.Click += (s, e) => txtFind.Focus();
            replaceBoxHost.Click += (s, e) => txtReplace.Focus();

            Controls.AddRange(new Control[]
            {
                findBoxHost, btnMatchCase, btnWholeWord, lblStatus, btnFindPrev, btnFindNext, btnClose,
                replaceBoxHost, btnReplace, btnReplaceAll
            });

            editor.SizeChanged += OnEditorBoundsChanged;
            editor.LocationChanged += OnEditorBoundsChanged;
            editor.ParentChanged += OnEditorParentChanged;
            editor.VisibleChanged += OnEditorVisibleChanged;

            Disposed += (s, e) =>
            {
                editor.SizeChanged -= OnEditorBoundsChanged;
                editor.LocationChanged -= OnEditorBoundsChanged;
                editor.ParentChanged -= OnEditorParentChanged;
                editor.VisibleChanged -= OnEditorVisibleChanged;
                toolTip.Dispose();
            };

            AttachToEditorParent();
            LayoutControls();
            ApplyTheme();
        }

        private FindBarButton CreateIconButton(string text, string tip, string accessibleName)
        {
            var btn = new FindBarButton(text, accessibleName ?? tip);
            toolTip.SetToolTip(btn, tip);
            return btn;
        }

        private void AttachToEditorParent()
        {
            var parent = editor.Parent;
            if (parent == null || ReferenceEquals(parent, attachedParent)) return;
            if (attachedParent != null && !attachedParent.IsDisposed)
                attachedParent.Controls.Remove(this);
            attachedParent = parent;
            parent.Controls.Add(this);
            BringToFront();
        }

        private void OnEditorParentChanged(object sender, EventArgs e)
        {
            AttachToEditorParent();
            RepositionInEditor();
        }

        private void OnEditorBoundsChanged(object sender, EventArgs e)
        {
            if (Visible) RepositionInEditor();
        }

        private void OnEditorVisibleChanged(object sender, EventArgs e)
        {
            if (!editor.Visible && Visible)
                Visible = false;
            else if (editor.Visible && Visible)
                RepositionInEditor();
        }

        public void ShowFor(bool replaceMode)
        {
            AttachToEditorParent();
            var wantReplace = replaceMode && !editor.ReadOnly;

            // Pressing Ctrl+F while already open in Find mode (or Ctrl+H while open in Replace mode) toggles it closed
            if (Visible && this.replaceMode == wantReplace)
            {
                HideWidget();
                return;
            }

            this.replaceMode = wantReplace;
            replaceBoxHost.Visible = wantReplace;
            btnReplace.Visible = wantReplace;
            btnReplaceAll.Visible = wantReplace;

            if (editor.HasSelection)
            {
                var sel = editor.SelectedText;
                if (!string.IsNullOrEmpty(sel) && sel.IndexOf('\n') < 0 && sel.Length <= 120)
                    txtFind.Text = sel;
            }

            LayoutControls();
            ApplyTheme();
            RepositionInEditor();

            Visible = true;
            BringToFront();
            UpdateMatchCount();
            txtFind.SelectAll();
            txtFind.Focus();
        }

        public void HideWidget()
        {
            if (!Visible) return;
            Visible = false;
            if (!editor.IsDisposed && editor.CanFocus)
                editor.Focus();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                HideWidget();
                return true;
            }
            if (keyData == (Keys.Control | Keys.F))
            {
                ShowFor(replaceMode: false);
                return true;
            }
            if (keyData == (Keys.Control | Keys.H))
            {
                ShowFor(replaceMode: true);
                return true;
            }
            if (keyData == Keys.F3)
            {
                Find(forward: true);
                return true;
            }
            if (keyData == (Keys.Shift | Keys.F3))
            {
                Find(forward: false);
                return true;
            }
            if (keyData == Keys.Enter && (txtFind.Focused || txtReplace.Focused))
            {
                if (txtReplace.Focused) ReplaceCurrent();
                else Find(forward: true);
                return true;
            }
            if (keyData == (Keys.Shift | Keys.Enter) && (txtFind.Focused || txtReplace.Focused))
            {
                Find(forward: false);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void LayoutControls()
        {
            var scale = DeviceDpi / 96.0;
            var pad = Math.Max(8, (int)Math.Round(8 * scale));
            var gap = Math.Max(4, (int)Math.Round(4 * scale));
            var rowH = Math.Max(28, (int)Math.Round(AppTheme.InputHeight * scale));
            var btnSz = Math.Max(26, (int)Math.Round(28 * scale));
            var btnY = pad + (rowH - btnSz) / 2;
            var inputW = Math.Max(164, (int)Math.Round(190 * scale));
            var statusW = Math.Max(62, (int)Math.Round(70 * scale));

            var x = pad;
            var y = pad;

            findBoxHost.SetBounds(x, y, inputW, rowH);
            CenterTextBox(findBoxHost, txtFind);
            x = findBoxHost.Right + gap;

            var matchCaseW = Math.Max(btnSz + 4, TextRenderer.MeasureText(btnMatchCase.Text, Font).Width + 12);
            btnMatchCase.SetBounds(x, btnY, matchCaseW, btnSz);
            x = btnMatchCase.Right + 2;

            var wholeWordW = Math.Max(btnSz, TextRenderer.MeasureText(btnWholeWord.Text, Font).Width + 12);
            btnWholeWord.SetBounds(x, btnY, wholeWordW, btnSz);
            x = btnWholeWord.Right + gap;

            lblStatus.SetBounds(x, y, statusW, rowH);
            x = lblStatus.Right + gap;

            btnFindPrev.SetBounds(x, btnY, btnSz, btnSz);
            x = btnFindPrev.Right + 2;

            btnFindNext.SetBounds(x, btnY, btnSz, btnSz);
            x = btnFindNext.Right + 2;

            btnClose.SetBounds(x, btnY, btnSz, btnSz);
            var totalW = btnClose.Right + pad;
            var totalH = y + rowH + pad;

            if (replaceMode)
            {
                var y2 = y + rowH + Math.Max(6, (int)Math.Round(6 * scale));
                var btnY2 = y2 + (rowH - btnSz) / 2;
                replaceBoxHost.SetBounds(pad, y2, inputW, rowH);
                CenterTextBox(replaceBoxHost, txtReplace);

                var rx = replaceBoxHost.Right + gap;
                var repW = Math.Max(60, (int)Math.Round(64 * scale));
                var allW = Math.Max(38, (int)Math.Round(42 * scale));
                btnReplace.SetBounds(rx, btnY2, repW, btnSz);
                btnReplaceAll.SetBounds(btnReplace.Right + gap, btnY2, allW, btnSz);

                totalH = y2 + rowH + pad;
            }

            Size = new Size(totalW, totalH);
        }

        private static void CenterTextBox(Panel host, TextBox box)
        {
            var padX = 6;
            var th = box.PreferredHeight;
            var ty = Math.Max(2, (host.Height - th) / 2);
            box.SetBounds(padX, ty, Math.Max(20, host.Width - padX * 2), th);
        }

        private void RepositionInEditor()
        {
            if (editor.IsDisposed || attachedParent == null || attachedParent.IsDisposed) return;
            var scrollbarMargin = SystemInformation.VerticalScrollBarWidth + 8;
            var maxLeft = Math.Max(editor.Left + 6, editor.Right - Width - scrollbarMargin);
            var top = editor.Top + 6;
            Location = new Point(maxLeft, top);
            BringToFront();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var outerBg = AppTheme.EditorBackColor;
            var bg = AppTheme.ElevatedBackColor;
            var border = AppTheme.ControlBorderColor;

            e.Graphics.Clear(outerBg);
            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            var prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var path = AppTheme.CreateRoundedRect(rect, AppTheme.CornerRadiusMedium))
                {
                    using (var fill = new SolidBrush(bg))
                        e.Graphics.FillPath(fill, path);
                    using (var pen = new Pen(border))
                        e.Graphics.DrawPath(pen, path);
                }
            }
            finally
            {
                e.Graphics.SmoothingMode = prev;
            }
        }

        private void PaintInputBorder(Panel host, TextBox box, Graphics g)
        {
            var bg = AppTheme.InputBackColor;
            var border = box.Focused ? AppTheme.FocusBorderColor : AppTheme.ControlBorderColor;
            g.Clear(AppTheme.ElevatedBackColor);
            var rect = new Rectangle(0, 0, Math.Max(1, host.Width - 1), Math.Max(1, host.Height - 1));
            var prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (var path = AppTheme.CreateRoundedRect(rect, AppTheme.CornerRadiusMedium))
                {
                    using (var fill = new SolidBrush(bg))
                        g.FillPath(fill, path);
                    using (var pen = new Pen(border, box.Focused ? 1.5f : 1f))
                        g.DrawPath(pen, path);
                }
            }
            finally
            {
                g.SmoothingMode = prev;
            }
        }

        public void ApplyTheme()
        {
            BackColor = AppTheme.ElevatedBackColor;
            ForeColor = AppTheme.TextPrimaryColor;

            var inputBg = AppTheme.InputBackColor;
            var inputFg = AppTheme.TextPrimaryColor;
            findBoxHost.BackColor = BackColor;
            txtFind.BackColor = inputBg;
            txtFind.ForeColor = inputFg;
            replaceBoxHost.BackColor = BackColor;
            txtReplace.BackColor = inputBg;
            txtReplace.ForeColor = inputFg;

            txtFind.SetCueBanner("Find...");
            txtReplace.SetCueBanner("Replace...");

            lblStatus.BackColor = BackColor;
            lblStatus.ForeColor = AppTheme.TextMutedColor;

            btnMatchCase.Active = matchCase;
            btnWholeWord.Active = wholeWord;
            foreach (var btn in new[] { btnMatchCase, btnWholeWord, btnFindPrev, btnFindNext, btnClose, btnReplace, btnReplaceAll })
                btn.Invalidate();

            AppTheme.ApplyToolTip(toolTip);
            Invalidate(true);
        }

        private SearchFlags CurrentFlags
        {
            get
            {
                var flags = SearchFlags.None;
                if (matchCase) flags |= SearchFlags.MatchCase;
                if (wholeWord) flags |= SearchFlags.WholeWord;
                return flags;
            }
        }

        private void UpdateMatchCount(int activeMatchStart = -1)
        {
            var term = txtFind.Text;
            if (string.IsNullOrEmpty(term))
            {
                lblStatus.Text = string.Empty;
                lblStatus.ForeColor = AppTheme.TextMutedColor;
                return;
            }

            var len = editor.TextLength;
            if (len == 0)
            {
                SetNoMatchesStatus();
                return;
            }

            var total = 0;
            var currentIndex = 0;
            var selStart = activeMatchStart >= 0 ? activeMatchStart : Math.Min(editor.SelectionStart, editor.SelectionEnd);

            editor.SearchFlags = CurrentFlags;
            var pos = 0;
            while (pos <= len)
            {
                editor.TargetStart = pos;
                editor.TargetEnd = len;
                var found = editor.SearchInTarget(term);
                if (found < 0) break;
                total++;
                if (found == selStart) currentIndex = total;
                var next = Math.Max(found + 1, editor.TargetEnd);
                if (next <= pos) break;
                pos = next;
            }

            if (total == 0)
            {
                SetNoMatchesStatus();
            }
            else
            {
                lblStatus.ForeColor = AppTheme.TextMutedColor;
                lblStatus.Text = currentIndex > 0 ? $"{currentIndex} of {total}" : $"{total} found";
            }
        }

        private void SetNoMatchesStatus()
        {
            lblStatus.ForeColor = AppTheme.ErrorTextColor;
            lblStatus.Text = "No results";
        }

        private bool Find(bool forward, bool fromCurrentSelection = false)
        {
            var term = txtFind.Text;
            if (string.IsNullOrEmpty(term)) return false;

            editor.SearchFlags = CurrentFlags;
            var len = editor.TextLength;
            if (len == 0)
            {
                SetNoMatchesStatus();
                return false;
            }

            int pos;
            if (forward)
            {
                editor.TargetStart = fromCurrentSelection
                    ? Math.Min(editor.SelectionStart, editor.SelectionEnd)
                    : Math.Max(editor.SelectionStart, editor.SelectionEnd);
                editor.TargetEnd = len;
                pos = editor.SearchInTarget(term);
                if (pos < 0)
                {
                    editor.TargetStart = 0;
                    editor.TargetEnd = len;
                    pos = editor.SearchInTarget(term);
                }
            }
            else
            {
                editor.TargetStart = Math.Min(editor.SelectionStart, editor.SelectionEnd);
                editor.TargetEnd = 0;
                pos = editor.SearchInTarget(term);
                if (pos < 0)
                {
                    editor.TargetStart = len;
                    editor.TargetEnd = 0;
                    pos = editor.SearchInTarget(term);
                }
            }

            if (pos >= 0)
            {
                var foundStart = editor.TargetStart;
                editor.SetSelection(editor.TargetEnd, foundStart);
                editor.ScrollCaret();
                UpdateMatchCount(foundStart);
                return true;
            }

            SetNoMatchesStatus();
            return false;
        }

        private void ReplaceCurrent()
        {
            if (editor.ReadOnly || string.IsNullOrEmpty(txtFind.Text)) return;
            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (editor.HasSelection && string.Equals(editor.SelectedText, txtFind.Text, comparison))
            {
                editor.ReplaceSelection(txtReplace.Text);
            }
            Find(forward: true);
        }

        private void ReplaceAll()
        {
            if (editor.ReadOnly || string.IsNullOrEmpty(txtFind.Text)) return;
            var term = txtFind.Text;
            var replacement = txtReplace.Text ?? string.Empty;
            var count = 0;

            editor.SearchFlags = CurrentFlags;
            editor.BeginUndoAction();
            try
            {
                var start = 0;
                while (start <= editor.TextLength)
                {
                    editor.TargetStart = start;
                    editor.TargetEnd = editor.TextLength;
                    var pos = editor.SearchInTarget(term);
                    if (pos < 0) break;
                    editor.ReplaceTarget(replacement);
                    start = pos + replacement.Length;
                    count++;
                }
            }
            finally
            {
                editor.EndUndoAction();
            }

            if (count == 0)
            {
                SetNoMatchesStatus();
            }
            else
            {
                lblStatus.ForeColor = AppTheme.TextMutedColor;
                lblStatus.Text = $"{count} replaced";
            }
        }

        private sealed class FindBarButton : Control
        {
            private bool hovered;
            private bool pressed;
            private bool active;

            public bool Active
            {
                get => active;
                set
                {
                    if (active == value) return;
                    active = value;
                    Invalidate();
                }
            }

            public FindBarButton(string text, string accessibleName)
            {
                Text = text;
                AccessibleName = accessibleName;
                AccessibleRole = AccessibleRole.PushButton;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                Cursor = Cursors.Hand;
                TabStop = true;
            }

            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; pressed = false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (pressed) { pressed = false; Invalidate(); } }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
                {
                    OnClick(EventArgs.Empty);
                    e.Handled = true;
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var highContrast = SystemInformation.HighContrast;
                var parentBg = Parent?.BackColor ?? AppTheme.ElevatedBackColor;
                e.Graphics.Clear(parentBg);

                Color fill, border, fg;
                if (active)
                {
                    fill = highContrast ? SystemColors.Highlight : AppTheme.SelectionBackColor;
                    border = highContrast ? SystemColors.HighlightText : AppTheme.FocusBorderColor;
                    fg = highContrast ? SystemColors.HighlightText : AppTheme.AccentColor;
                }
                else
                {
                    fill = highContrast
                        ? (pressed || hovered ? SystemColors.Highlight : SystemColors.Control)
                        : pressed ? AppTheme.SelectionBackColor
                        : hovered ? AppTheme.HoverBackColor
                        : Color.Transparent;
                    border = Focused
                        ? AppTheme.FocusBorderColor
                        : (pressed || hovered) ? AppTheme.ControlBorderColor : Color.Transparent;
                    fg = highContrast
                        ? (pressed || hovered ? SystemColors.HighlightText : SystemColors.ControlText)
                        : (pressed || hovered ? AppTheme.TextPrimaryColor : AppTheme.TextSecondaryColor);
                }

                var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(rect, AppTheme.CornerRadiusSmall))
                    {
                        if (fill != Color.Transparent)
                            using (var brush = new SolidBrush(fill))
                                e.Graphics.FillPath(brush, path);
                        if (border != Color.Transparent)
                            using (var pen = new Pen(border, Focused ? 1.5f : 1f))
                                e.Graphics.DrawPath(pen, path);
                    }
                }
                finally
                {
                    e.Graphics.SmoothingMode = prev;
                }

                TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(0, 0, Width, Height), fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }
}
