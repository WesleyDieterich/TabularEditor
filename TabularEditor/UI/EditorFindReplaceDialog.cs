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
        private readonly Button btnMatchCase;
        private readonly Button btnWholeWord;
        private readonly Label lblStatus;
        private readonly Button btnFindPrev;
        private readonly Button btnFindNext;
        private readonly Button btnClose;
        private readonly Button btnReplace;
        private readonly Button btnReplaceAll;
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
            Font = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 9f);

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
                UpdateToggleButtonStyle(btnMatchCase, matchCase);
                UpdateMatchCount();
                if (!string.IsNullOrEmpty(txtFind.Text)) Find(forward: true, fromCurrentSelection: true);
            };
            btnWholeWord.Click += (s, e) =>
            {
                wholeWord = !wholeWord;
                UpdateToggleButtonStyle(btnWholeWord, wholeWord);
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

        private Button CreateIconButton(string text, string tip, string accessibleName)
        {
            var btn = new Button
            {
                Text = text,
                AccessibleName = accessibleName ?? tip,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                TabStop = true,
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = Padding.Empty,
                Margin = Padding.Empty
            };
            btn.FlatAppearance.BorderSize = 0;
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
            var pad = Math.Max(6, (int)Math.Round(6 * scale));
            var gap = Math.Max(3, (int)Math.Round(4 * scale));
            var rowH = Math.Max(24, (int)Math.Round(24 * scale));
            var btnSz = rowH;
            var inputW = Math.Max(160, (int)Math.Round(185 * scale));
            var statusW = Math.Max(60, (int)Math.Round(68 * scale));

            var x = pad;
            var y = pad;

            findBoxHost.SetBounds(x, y, inputW, rowH);
            CenterTextBox(findBoxHost, txtFind);
            x = findBoxHost.Right + gap;

            var matchCaseW = Math.Max(btnSz + 6, TextRenderer.MeasureText(btnMatchCase.Text, Font).Width + 10);
            btnMatchCase.SetBounds(x, y, matchCaseW, rowH);
            x = btnMatchCase.Right + 2;

            var wholeWordW = Math.Max(btnSz, TextRenderer.MeasureText(btnWholeWord.Text, Font).Width + 10);
            btnWholeWord.SetBounds(x, y, wholeWordW, rowH);
            x = btnWholeWord.Right + gap;

            lblStatus.SetBounds(x, y, statusW, rowH);
            x = lblStatus.Right + gap;

            btnFindPrev.SetBounds(x, y, btnSz, rowH);
            x = btnFindPrev.Right + 2;

            btnFindNext.SetBounds(x, y, btnSz, rowH);
            x = btnFindNext.Right + 2;

            btnClose.SetBounds(x, y, btnSz, rowH);
            var totalW = btnClose.Right + pad;
            var totalH = y + rowH + pad;

            if (replaceMode)
            {
                var y2 = y + rowH + Math.Max(5, (int)Math.Round(5 * scale));
                replaceBoxHost.SetBounds(pad, y2, inputW, rowH);
                CenterTextBox(replaceBoxHost, txtReplace);

                var rx = replaceBoxHost.Right + gap;
                var repW = Math.Max(58, (int)Math.Round(62 * scale));
                var allW = Math.Max(36, (int)Math.Round(40 * scale));
                btnReplace.SetBounds(rx, y2, repW, rowH);
                btnReplaceAll.SetBounds(btnReplace.Right + gap, y2, allW, rowH);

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
            var dark = AppTheme.IsDark;
            var bg = dark ? AppTheme.Surface : AppTheme.LightSurface;
            var border = AppTheme.DividerColor;

            e.Graphics.Clear(bg);
            using (var pen = new Pen(border))
                e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
        }

        private void PaintInputBorder(Panel host, TextBox box, Graphics g)
        {
            var dark = AppTheme.IsDark;
            var bg = dark ? AppTheme.Window : SystemColors.Window;
            var border = box.Focused ? AppTheme.AccentColor : AppTheme.DividerColor;
            g.Clear(bg);
            using (var pen = new Pen(border))
                g.DrawRectangle(pen, 0, 0, Math.Max(0, host.Width - 1), Math.Max(0, host.Height - 1));
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;

            var inputBg = dark ? AppTheme.Window : SystemColors.Window;
            var inputFg = dark ? AppTheme.Text : SystemColors.WindowText;
            findBoxHost.BackColor = inputBg;
            txtFind.BackColor = inputBg;
            txtFind.ForeColor = inputFg;
            replaceBoxHost.BackColor = inputBg;
            txtReplace.BackColor = inputBg;
            txtReplace.ForeColor = inputFg;

            txtFind.SetCueBanner("Find...");
            txtReplace.SetCueBanner("Replace...");

            lblStatus.BackColor = BackColor;
            lblStatus.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;

            StyleButton(btnFindPrev);
            StyleButton(btnFindNext);
            StyleButton(btnClose);
            StyleButton(btnReplace);
            StyleButton(btnReplaceAll);
            UpdateToggleButtonStyle(btnMatchCase, matchCase);
            UpdateToggleButtonStyle(btnWholeWord, wholeWord);

            AppTheme.ApplyToolTip(toolTip);
            Invalidate(true);
        }

        private void StyleButton(Button btn)
        {
            var dark = AppTheme.IsDark;
            btn.BackColor = BackColor;
            btn.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            btn.FlatAppearance.MouseOverBackColor = dark ? AppTheme.Raised : AppTheme.LightHover;
            btn.FlatAppearance.MouseDownBackColor = dark ? AppTheme.Selection : AppTheme.LightSelection;
            btn.FlatAppearance.BorderSize = 0;
        }

        private void UpdateToggleButtonStyle(Button btn, bool active)
        {
            var dark = AppTheme.IsDark;
            if (active)
            {
                btn.BackColor = dark ? AppTheme.Selection : AppTheme.LightSelection;
                btn.ForeColor = AppTheme.AccentColor;
                btn.FlatAppearance.BorderSize = 1;
                btn.FlatAppearance.BorderColor = AppTheme.AccentColor;
                btn.FlatAppearance.MouseOverBackColor = btn.BackColor;
                btn.FlatAppearance.MouseDownBackColor = btn.BackColor;
            }
            else
            {
                StyleButton(btn);
            }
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
                lblStatus.ForeColor = AppTheme.IsDark ? AppTheme.Muted : AppTheme.LightMuted;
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
                lblStatus.ForeColor = AppTheme.IsDark ? AppTheme.Muted : AppTheme.LightMuted;
                lblStatus.Text = currentIndex > 0 ? $"{currentIndex} of {total}" : $"{total} found";
            }
        }

        private void SetNoMatchesStatus()
        {
            lblStatus.ForeColor = AppTheme.IsDark ? Color.FromArgb(240, 128, 128) : Color.FromArgb(196, 43, 28);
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
                lblStatus.ForeColor = AppTheme.IsDark ? AppTheme.Muted : AppTheme.LightMuted;
                lblStatus.Text = $"{count} replaced";
            }
        }
    }
}
