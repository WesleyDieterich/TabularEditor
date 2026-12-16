using System;
using System.Drawing;
using System.Windows.Forms;
using ScintillaNET;

namespace TabularEditor.UI
{
    internal sealed class EditorFindReplaceDialog : Form
    {
        private readonly ScintillaCodeEditor editor;
        private readonly TextBox txtFind;
        private readonly TextBox txtReplace;
        private readonly Label lblReplace;
        private readonly CheckBox chkMatchCase;
        private readonly CheckBox chkWholeWord;
        private readonly Button btnFindNext;
        private readonly Button btnFindPrev;
        private readonly Button btnReplace;
        private readonly Button btnReplaceAll;
        private readonly Label lblStatus;
        private bool replaceMode;

        public EditorFindReplaceDialog(ScintillaCodeEditor editor)
        {
            this.editor = editor;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            KeyPreview = true;
            Font = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 9f);

            var lblFind = new Label { Text = "Find:", AutoSize = true, Location = new Point(12, 15) };
            txtFind = new TextBox { Location = new Point(78, 12), Width = 240 };

            lblReplace = new Label { Text = "Replace:", AutoSize = true, Location = new Point(12, 45) };
            txtReplace = new TextBox { Location = new Point(78, 42), Width = 240 };

            chkMatchCase = new CheckBox { Text = "Match case", AutoSize = true, Location = new Point(78, 72) };
            chkWholeWord = new CheckBox { Text = "Whole word", AutoSize = true, Location = new Point(182, 72) };

            btnFindNext = new Button { Text = "Find Next", Location = new Point(328, 10), Width = 92, Height = 26 };
            btnFindPrev = new Button { Text = "Find Prev", Location = new Point(328, 40), Width = 92, Height = 26 };
            btnReplace = new Button { Text = "Replace", Location = new Point(328, 70), Width = 92, Height = 26 };
            btnReplaceAll = new Button { Text = "Replace All", Location = new Point(328, 100), Width = 92, Height = 26 };

            lblStatus = new Label { AutoSize = false, Location = new Point(12, 104), Size = new Size(306, 20) };

            btnFindNext.Click += (s, e) => Find(forward: true);
            btnFindPrev.Click += (s, e) => Find(forward: false);
            btnReplace.Click += (s, e) => ReplaceCurrent();
            btnReplaceAll.Click += (s, e) => ReplaceAll();

            Controls.AddRange(new Control[]
            {
                lblFind, txtFind, lblReplace, txtReplace,
                chkMatchCase, chkWholeWord,
                btnFindNext, btnFindPrev, btnReplace, btnReplaceAll, lblStatus
            });

            AcceptButton = btnFindNext;
            ClientSize = new Size(432, 136);

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    Hide();
                    editor.Focus();
                }
                else if (e.KeyCode == Keys.F3)
                {
                    e.Handled = true;
                    Find(forward: !e.Shift);
                }
            };

            FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                    editor.Focus();
                }
            };

            ApplyTheme();
        }

        public void ShowFor(bool replaceMode)
        {
            this.replaceMode = replaceMode && !editor.ReadOnly;
            Text = this.replaceMode ? "Find and Replace" : "Find";

            lblReplace.Visible = this.replaceMode;
            txtReplace.Visible = this.replaceMode;
            btnReplace.Visible = this.replaceMode;
            btnReplaceAll.Visible = this.replaceMode;

            if (this.replaceMode)
            {
                chkMatchCase.Location = new Point(78, 72);
                chkWholeWord.Location = new Point(182, 72);
                lblStatus.Location = new Point(12, 104);
                ClientSize = new Size(432, 136);
            }
            else
            {
                chkMatchCase.Location = new Point(78, 44);
                chkWholeWord.Location = new Point(182, 44);
                lblStatus.Location = new Point(12, 74);
                ClientSize = new Size(432, 102);
            }

            if (editor.HasSelection)
            {
                var sel = editor.SelectedText;
                if (!string.IsNullOrEmpty(sel) && sel.IndexOf('\n') < 0 && sel.Length <= 120)
                    txtFind.Text = sel;
            }

            lblStatus.Text = string.Empty;
            ApplyTheme();

            var owner = editor.FindForm();
            if (!Visible)
            {
                if (owner != null)
                {
                    var topRight = editor.PointToScreen(new Point(editor.Width - Width - 16, 12));
                    var area = Screen.FromControl(editor).WorkingArea;
                    Location = new Point(
                        Math.Max(area.Left, Math.Min(topRight.X, area.Right - Width)),
                        Math.Max(area.Top, Math.Min(topRight.Y, area.Bottom - Height)));
                    Show(owner);
                }
                else
                {
                    Show();
                }
            }
            else
            {
                BringToFront();
            }

            txtFind.SelectAll();
            txtFind.Focus();
        }

        public void ApplyTheme()
        {
            AppTheme.Apply(this);
        }

        private SearchFlags CurrentFlags
        {
            get
            {
                var flags = SearchFlags.None;
                if (chkMatchCase.Checked) flags |= SearchFlags.MatchCase;
                if (chkWholeWord.Checked) flags |= SearchFlags.WholeWord;
                return flags;
            }
        }

        private bool Find(bool forward)
        {
            var term = txtFind.Text;
            if (string.IsNullOrEmpty(term)) return false;

            editor.SearchFlags = CurrentFlags;
            var len = editor.TextLength;
            if (len == 0)
            {
                lblStatus.Text = "No matches found.";
                return false;
            }

            int pos;
            if (forward)
            {
                editor.TargetStart = Math.Max(editor.SelectionStart, editor.SelectionEnd);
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
                editor.SetSelection(editor.TargetEnd, editor.TargetStart);
                editor.ScrollCaret();
                lblStatus.Text = string.Empty;
                return true;
            }

            lblStatus.Text = "No matches found.";
            return false;
        }

        private void ReplaceCurrent()
        {
            if (editor.ReadOnly || string.IsNullOrEmpty(txtFind.Text)) return;
            var comparison = chkMatchCase.Checked ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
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

            lblStatus.Text = count == 0
                ? "No matches found."
                : $"Replaced {count} occurrence{(count == 1 ? "" : "s")}.";
        }
    }
}
