using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ScintillaNET;
using TabularEditor.TextServices;
using TabularEditor.UIServices;

namespace TabularEditor.UI
{
    public enum EditorLanguage
    {
        Plain,
        Dax,
        CSharp
    }

    public readonly struct DaxStyleSpan
    {
        public readonly int Start;
        public readonly int Length;
        public readonly byte Style;
        public readonly bool IsColorChip;
        public readonly Color ChipColor;

        public DaxStyleSpan(int start, int length, byte style)
        {
            Start = start;
            Length = length;
            Style = style;
            IsColorChip = false;
            ChipColor = Color.Empty;
        }

        public DaxStyleSpan(int start, int length, Color chipColor)
        {
            Start = start;
            Length = length;
            Style = 0;
            IsColorChip = true;
            ChipColor = chipColor;
        }
    }

    public readonly struct EditorColorSpan
    {
        public readonly int Start;
        public readonly int Length;
        public readonly Color Color;

        public EditorColorSpan(int start, int length, Color color)
        {
            Start = start;
            Length = length;
            Color = color;
        }
    }

    public sealed class EditorContextMenuOpeningEventArgs : EventArgs
    {
        public ContextMenuStrip Menu { get; }
        public Point ClientLocation { get; }
        public int CharPosition { get; }

        public EditorContextMenuOpeningEventArgs(ContextMenuStrip menu, Point clientLocation, int charPosition)
        {
            Menu = menu;
            ClientLocation = clientLocation;
            CharPosition = charPosition;
        }
    }

    public class ScintillaCodeEditor : Scintilla
    {
        public const byte DaxStyleDefault = 0;
        public const byte DaxStyleKeyword = 1;
        public const byte DaxStyleComment = 2;
        public const byte DaxStyleLiteral = 3;
        public const byte DaxStyleParens = 4;

        private const int ColorChipStyleBase = 40;
        private const int ColorChipStyleMax = 250;
        private const int ErrorIndicatorIndex = 0;

        private const string CSharpKeywordsPrimary =
            "abstract as base bool break byte case catch char checked class const continue decimal default " +
            "delegate do double else enum event explicit extern false finally fixed float for foreach goto " +
            "if implicit in int interface internal is lock long namespace new null object operator out " +
            "override params private protected public readonly ref return sbyte sealed short sizeof " +
            "stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe " +
            "ushort using virtual void volatile while var dynamic async await nameof when where select from " +
            "group into orderby join let ascending descending by on equals";

        private const string CSharpKeywordsSecondary =
            "Model Selected ScriptHelper Info Error Warning Output CustomAction Table Measure Column " +
            "CalculatedColumn CalculatedTable Hierarchy Level Partition DataSource Role Perspective " +
            "Culture Translation Relationship CalculationGroupTable CalculationItem KPI Function " +
            "String Int32 Int64 Double Decimal Boolean DateTime List Dictionary IEnumerable HashSet";

        private EditorLanguage language = EditorLanguage.Plain;
        private int lastLineDigitCount = -1;
        private int lastBracePos = -1;
        private readonly Dictionary<int, int> colorChipStyleMap = new Dictionary<int, int>();
        private readonly List<EditorColorSpan> colorSpans = new List<EditorColorSpan>();
        private EditorFindReplaceDialog findReplaceDialog;
        private readonly ContextMenuStrip editorContextMenu = new ContextMenuStrip();
        private readonly Font defaultCodeFont;

        public event EventHandler<EditorContextMenuOpeningEventArgs> EditorContextMenuOpening;

        public ScintillaCodeEditor()
        {
            BorderStyle = BorderStyle.None;
            defaultCodeFont = AppTheme.CreateCodeFont(9.5f);
            Font = defaultCodeFont;
            AllowDrop = true;
            BufferedDraw = true;
            ScrollWidth = 1;
            ScrollWidthTracking = true;
            TabWidth = 4;
            UseTabs = false;
            IndentWidth = 4;
            HandleCreated += (s, e) =>
            {
                // SCI_SETTABINDENTS (2260) and SCI_SETBACKSPACEUNINDENTS (2262)
                DirectMessage(2260, new IntPtr(1), IntPtr.Zero);
                DirectMessage(2262, new IntPtr(1), IntPtr.Zero);
            };
            KeyDown += OnEditorKeyDown;
            IndentationGuides = IndentView.LookBoth;
            CaretWidth = 2;
            CaretLineVisible = true;
            MouseDwellTime = 450;
            MultipleSelection = true;
            AdditionalSelectionTyping = true;

            // Margins: 0 = line numbers, hide 1 & 2
            Margins[0].Type = MarginType.Number;
            Margins[0].Width = 36;
            Margins[1].Width = 0;
            Margins[2].Width = 0;

            // Error squiggle indicator (used by C# Script errors)
            Indicators[ErrorIndicatorIndex].Style = IndicatorStyle.Squiggle;
            Indicators[ErrorIndicatorIndex].ForeColor = AppTheme.ErrorTextColor;
            Indicators[ErrorIndicatorIndex].Under = true;

            // Clear Scintilla default Ctrl+letter bindings that insert ASCII control characters
            // or conflict with FormMain shortcuts.
            ClearConflictingCmdKeys();

            // Replace Scintilla's unthemed Win32 popup menu with a themed ContextMenuStrip
            UsePopup(false);
            ContextMenuStrip = editorContextMenu;
            editorContextMenu.Opening += OnEditorContextMenuOpening;

            UpdateUI += OnEditorUpdateUI;
            TextChanged += OnEditorTextChanged;
            CharAdded += OnEditorCharAdded;
            Disposed += (s, e) =>
            {
                editorContextMenu.Dispose();
                defaultCodeFont?.Dispose();
                if (findReplaceDialog != null && !findReplaceDialog.IsDisposed)
                {
                    findReplaceDialog.Dispose();
                    findReplaceDialog = null;
                }
            };

            ApplyTheme();
        }

        private void ClearConflictingCmdKeys()
        {
            var keysToClear = new[]
            {
                Keys.B, Keys.D, Keys.E, Keys.F, Keys.G, Keys.H, Keys.I, Keys.J, Keys.K,
                Keys.L, Keys.M, Keys.N, Keys.O, Keys.P, Keys.Q, Keys.R, Keys.S, Keys.T,
                Keys.U, Keys.W, Keys.Space, Keys.OemQuestion, Keys.Divide
            };
            foreach (var k in keysToClear)
            {
                ClearCmdKey(Keys.Control | k);
                ClearCmdKey(Keys.Control | Keys.Shift | k);
            }
        }

        public EditorLanguage EditorLanguage
        {
            get => language;
            set
            {
                if (language == value) return;
                language = value;
                ApplyTheme();
            }
        }

        public bool HasSelection => SelectionStart != SelectionEnd;

        public int SelectionLength
        {
            get => Math.Abs(SelectionEnd - SelectionStart);
            set
            {
                var start = SelectionStart;
                SetSelection(start + Math.Max(0, value), start);
            }
        }

        public bool UndoEnabled => CanUndo;
        public bool RedoEnabled => CanRedo;
        public int LinesCount => Lines.Count;

        public bool WordWrap
        {
            get => WrapMode != WrapMode.None;
            set
            {
                var mode = value ? WrapMode.Word : WrapMode.None;
                if (WrapMode == mode) return;
                WrapMode = mode;
                ScrollCaret();
            }
        }

        public int ZoomPercent
        {
            get => Math.Max(50, Math.Min(400, 100 + Zoom * 10));
            set => Zoom = Math.Max(-5, Math.Min(30, (int)Math.Round((value - 100) / 10.0)));
        }

        public override string Text
        {
            get => base.Text;
            set
            {
                var wasReadOnly = ReadOnly;
                if (wasReadOnly) ReadOnly = false;
                try
                {
                    base.Text = value ?? string.Empty;
                }
                finally
                {
                    if (wasReadOnly) ReadOnly = true;
                }
                colorSpans.Clear();
                UpdateLineNumberMarginWidth();
            }
        }

        public new string SelectedText
        {
            get => base.SelectedText;
            set => ReplaceSelection(value ?? string.Empty);
        }

        public void ClearUndo() => EmptyUndoBuffer();

        public new void Clear() => Text = string.Empty;

        public int GetLineHeight(int lineIndex)
        {
            if (Lines.Count == 0) return Math.Max(16, Font.Height);
            var clamped = Math.Max(0, Math.Min(lineIndex, Lines.Count - 1));
            var h = Lines[clamped].Height;
            return h > 0 ? h : Math.Max(16, Font.Height);
        }

        public void InsertTextAtCaret(string text)
        {
            if (ReadOnly || string.IsNullOrEmpty(text)) return;
            ReplaceSelection(text);
            ScrollCaret();
        }

        public new void Copy()
        {
            if (!HasSelection) return;
            var selected = SelectedText;
            if (!string.IsNullOrEmpty(selected))
                ClipboardHelper.TrySetText(selected);
        }

        public new void Cut()
        {
            if (ReadOnly || !HasSelection) return;
            var selected = SelectedText;
            if (!string.IsNullOrEmpty(selected) && ClipboardHelper.TrySetText(selected))
                ReplaceSelection(string.Empty);
        }

        public void ToggleLineComment(string prefix = "//")
        {
            if (ReadOnly || string.IsNullOrEmpty(prefix)) return;
            var startLine = LineFromPosition(Math.Min(SelectionStart, SelectionEnd));
            var endPos = Math.Max(SelectionStart, SelectionEnd);
            var endLine = LineFromPosition(endPos);
            if (endLine > startLine && endPos == Lines[endLine].Position)
                endLine--;

            var hasNonEmptyLine = false;
            var allNonEmptyCommented = true;
            for (var i = startLine; i <= endLine; i++)
            {
                var lineText = Lines[i].Text;
                var ws = 0;
                while (ws < lineText.Length && (lineText[ws] == ' ' || lineText[ws] == '\t')) ws++;
                var trimmedEnd = lineText.Length;
                while (trimmedEnd > ws && (lineText[trimmedEnd - 1] == '\r' || lineText[trimmedEnd - 1] == '\n' || lineText[trimmedEnd - 1] == ' ' || lineText[trimmedEnd - 1] == '\t'))
                    trimmedEnd--;

                if (trimmedEnd == ws) continue;
                hasNonEmptyLine = true;

                if (ws + prefix.Length > lineText.Length ||
                    string.Compare(lineText, ws, prefix, 0, prefix.Length, StringComparison.Ordinal) != 0)
                {
                    allNonEmptyCommented = false;
                    break;
                }
            }

            if (hasNonEmptyLine && allNonEmptyCommented)
                RemoveLinePrefix(prefix);
            else
                InsertLinePrefix(prefix);
        }

        public void InsertLinePrefix(string prefix)
        {
            if (ReadOnly || string.IsNullOrEmpty(prefix)) return;
            var startLine = LineFromPosition(Math.Min(SelectionStart, SelectionEnd));
            var endPos = Math.Max(SelectionStart, SelectionEnd);
            var endLine = LineFromPosition(endPos);
            if (endLine > startLine && endPos == Lines[endLine].Position)
                endLine--;

            var insertText = prefix + " ";
            var singleLine = startLine == endLine;

            BeginUndoAction();
            try
            {
                for (var i = startLine; i <= endLine; i++)
                {
                    var line = Lines[i];
                    var lineText = line.Text;
                    var ws = 0;
                    while (ws < lineText.Length && (lineText[ws] == ' ' || lineText[ws] == '\t')) ws++;
                    var isBlank = ws >= lineText.Length || lineText[ws] == '\r' || lineText[ws] == '\n';
                    if (isBlank && !singleLine) continue;

                    InsertText(line.Position + ws, insertText);
                }
            }
            finally
            {
                EndUndoAction();
            }
        }

        public void RemoveLinePrefix(string prefix)
        {
            if (ReadOnly || string.IsNullOrEmpty(prefix)) return;
            var startLine = LineFromPosition(Math.Min(SelectionStart, SelectionEnd));
            var endPos = Math.Max(SelectionStart, SelectionEnd);
            var endLine = LineFromPosition(endPos);
            if (endLine > startLine && endPos == Lines[endLine].Position)
                endLine--;

            BeginUndoAction();
            try
            {
                for (var i = startLine; i <= endLine; i++)
                {
                    var line = Lines[i];
                    var lineText = line.Text;
                    var ws = 0;
                    while (ws < lineText.Length && (lineText[ws] == ' ' || lineText[ws] == '\t')) ws++;
                    if (ws + prefix.Length <= lineText.Length &&
                        string.Compare(lineText, ws, prefix, 0, prefix.Length, StringComparison.Ordinal) == 0)
                    {
                        var removeLen = prefix.Length;
                        if (ws + removeLen < lineText.Length && lineText[ws + removeLen] == ' ')
                            removeLen++;
                        DeleteRange(line.Position + ws, removeLen);
                    }
                }
            }
            finally
            {
                EndUndoAction();
            }
        }

        public void HighlightErrorLine(int lineIndex)
        {
            if (lineIndex < 0 || lineIndex >= Lines.Count) return;
            var line = Lines[lineIndex];
            var len = line.Length;
            if (len <= 0) return;
            IndicatorCurrent = ErrorIndicatorIndex;
            IndicatorFillRange(line.Position, len);
        }

        public void ClearErrorHighlights()
        {
            if (TextLength == 0) return;
            IndicatorCurrent = ErrorIndicatorIndex;
            IndicatorClearRange(0, TextLength);
        }

        public void ShowFindDialog()
        {
            EnsureFindReplaceDialog();
            findReplaceDialog.ShowFor(replaceMode: false);
        }

        public void ShowReplaceDialog()
        {
            EnsureFindReplaceDialog();
            findReplaceDialog.ShowFor(replaceMode: true);
        }

        private void EnsureFindReplaceDialog()
        {
            if (findReplaceDialog == null || findReplaceDialog.IsDisposed)
                findReplaceDialog = new EditorFindReplaceDialog(this);
        }

        public void ApplyDaxSpans(List<DaxStyleSpan> spans)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (language != EditorLanguage.Dax) return;

            var docLen = TextLength;
            colorSpans.Clear();
            colorChipStyleMap.Clear();

            StartStyling(0);
            if (spans == null || spans.Count == 0)
            {
                if (docLen > 0) SetStyling(docLen, DaxStyleDefault);
                return;
            }

            var cursor = 0;
            var nextColorStyle = ColorChipStyleBase;

            foreach (var span in spans)
            {
                if (span.Start < cursor || span.Length <= 0 || span.Start >= docLen) continue;
                var len = Math.Min(span.Length, docLen - span.Start);
                if (span.Start > cursor)
                {
                    SetStyling(span.Start - cursor, DaxStyleDefault);
                    cursor = span.Start;
                }

                byte styleIndex;
                if (span.IsColorChip)
                {
                    styleIndex = AllocateColorChipStyle(span.ChipColor, ref nextColorStyle);
                    colorSpans.Add(new EditorColorSpan(span.Start, len, span.ChipColor));
                }
                else
                {
                    styleIndex = span.Style;
                }

                SetStyling(len, styleIndex);
                cursor += len;
            }

            if (cursor < docLen)
                SetStyling(docLen - cursor, DaxStyleDefault);
        }

        public void ApplyLiveColorChip(int start, int length, Color color)
        {
            if (IsDisposed || !IsHandleCreated || length <= 0 || start < 0 || start + length > TextLength) return;
            var next = ColorChipStyleBase + colorChipStyleMap.Count;
            var styleIndex = AllocateColorChipStyle(color, ref next);
            StartStyling(start);
            SetStyling(length, styleIndex);

            // Update cached color span
            for (var i = 0; i < colorSpans.Count; i++)
            {
                if (colorSpans[i].Start == start)
                {
                    colorSpans[i] = new EditorColorSpan(start, length, color);
                    return;
                }
            }
            colorSpans.Add(new EditorColorSpan(start, length, color));
            colorSpans.Sort((a, b) => a.Start.CompareTo(b.Start));
        }

        private byte AllocateColorChipStyle(Color color, ref int nextStyle)
        {
            var argb = color.ToArgb();
            if (colorChipStyleMap.TryGetValue(argb, out var existing))
                return (byte)existing;

            if (nextStyle > ColorChipStyleMax)
                return DaxStyleLiteral;

            var slot = nextStyle++;
            colorChipStyleMap[argb] = slot;

            // Blend semi-transparent colors over the editor background so Scintilla renders the exact chip color.
            var bg = AppTheme.EditorBackColor;
            var chipBack = color.A < 255
                ? Color.FromArgb(
                    (color.R * color.A + bg.R * (255 - color.A)) / 255,
                    (color.G * color.A + bg.G * (255 - color.A)) / 255,
                    (color.B * color.A + bg.B * (255 - color.A)) / 255)
                : Color.FromArgb(color.R, color.G, color.B);

            Styles[slot].BackColor = chipBack;
            Styles[slot].ForeColor = ColorLiterals.IsLight(chipBack) ? Color.Black : Color.White;
            Styles[slot].Font = Styles[Style.Default].Font;
            Styles[slot].SizeF = Styles[Style.Default].SizeF;
            return (byte)slot;
        }

        public bool TryGetColorSpanAt(Point clientPoint, out EditorColorSpan span)
        {
            span = default;
            if (colorSpans.Count == 0 || !IsHandleCreated) return false;

            var pos = CharPositionFromPointClose(clientPoint.X, clientPoint.Y);
            if (pos < 0) return false;

            // Binary search colorSpans sorted by Start
            var lo = 0;
            var hi = colorSpans.Count - 1;
            while (lo <= hi)
            {
                var mid = (lo + hi) >> 1;
                var candidate = colorSpans[mid];
                if (pos < candidate.Start) hi = mid - 1;
                else if (pos >= candidate.Start + candidate.Length) lo = mid + 1;
                else
                {
                    span = candidate;
                    return true;
                }
            }
            return false;
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            var highContrast = SystemInformation.HighContrast;
            var bg = AppTheme.EditorBackColor;
            var fg = AppTheme.TextPrimaryColor;
            var marginBg = AppTheme.SubtleBackColor;
            var marginFg = AppTheme.TextMutedColor;
            var currentLineBg = highContrast
                ? SystemColors.Window
                : dark
                    ? Color.FromArgb(30, 35, 44)
                    : Color.FromArgb(245, 248, 252);
            var selectionBg = AppTheme.SelectionBackColor;
            var keywordColor = AppTheme.CodeKeywordColor;
            var commentColor = AppTheme.CodeCommentColor;
            var stringColor = AppTheme.CodeStringColor;
            var numberColor = AppTheme.CodeNumberColor;
            var parensColor = AppTheme.TextSecondaryColor;
            var typeColor = AppTheme.CodeTableColor;

            BackColor = bg;
            ForeColor = fg;

            StyleResetDefault();
            Styles[Style.Default].Font = Font?.Name ?? "Consolas";
            Styles[Style.Default].SizeF = Font?.Size ?? 9.5f;
            Styles[Style.Default].BackColor = bg;
            Styles[Style.Default].ForeColor = fg;
            StyleClearAll();

            // Line number margin
            Styles[Style.LineNumber].BackColor = marginBg;
            Styles[Style.LineNumber].ForeColor = marginFg;
            Styles[Style.IndentGuide].BackColor = bg;
            Styles[Style.IndentGuide].ForeColor = AppTheme.DividerColor;

            // Brace matching
            Styles[Style.BraceLight].BackColor = highContrast
                ? SystemColors.Highlight
                : dark ? Color.FromArgb(52, 78, 108) : Color.FromArgb(204, 224, 245);
            Styles[Style.BraceLight].ForeColor = highContrast ? SystemColors.HighlightText : fg;
            Styles[Style.BraceLight].Bold = true;
            Styles[Style.BraceBad].BackColor = bg;
            Styles[Style.BraceBad].ForeColor = AppTheme.ErrorTextColor;
            Styles[Style.BraceBad].Bold = true;

            // Error squiggle indicator
            Indicators[ErrorIndicatorIndex].ForeColor = AppTheme.ErrorTextColor;

            // Caret, current line, selection
            CaretForeColor = fg;
            CaretLineBackColor = currentLineBg;
            SetSelectionBackColor(true, selectionBg);
            SetSelectionForeColor(highContrast, highContrast ? SystemColors.HighlightText : fg);

            // CallTip theme
            Styles[Style.CallTip].BackColor = AppTheme.ElevatedBackColor;
            Styles[Style.CallTip].ForeColor = AppTheme.TextPrimaryColor;

            if (language == EditorLanguage.CSharp)
            {
                Lexer = Lexer.Cpp;
                SetKeywords(0, CSharpKeywordsPrimary);
                SetKeywords(1, CSharpKeywordsSecondary);

                Styles[Style.Cpp.Default].ForeColor = fg;
                Styles[Style.Cpp.Identifier].ForeColor = fg;
                Styles[Style.Cpp.Word].ForeColor = keywordColor;
                Styles[Style.Cpp.Word2].ForeColor = typeColor;
                Styles[Style.Cpp.Comment].ForeColor = commentColor;
                Styles[Style.Cpp.CommentLine].ForeColor = commentColor;
                Styles[Style.Cpp.CommentDoc].ForeColor = commentColor;
                Styles[Style.Cpp.CommentLineDoc].ForeColor = commentColor;
                Styles[Style.Cpp.CommentDocKeyword].ForeColor = commentColor;
                Styles[Style.Cpp.Number].ForeColor = numberColor;
                Styles[Style.Cpp.String].ForeColor = stringColor;
                Styles[Style.Cpp.Character].ForeColor = stringColor;
                Styles[Style.Cpp.Verbatim].ForeColor = stringColor;
                Styles[Style.Cpp.StringEol].ForeColor = stringColor;
                Styles[Style.Cpp.Operator].ForeColor = parensColor;
                Styles[Style.Cpp.Preprocessor].ForeColor = keywordColor;
            }
            else if (language == EditorLanguage.Dax)
            {
                Lexer = Lexer.Null;
                Styles[DaxStyleDefault].ForeColor = fg;
                Styles[DaxStyleKeyword].ForeColor = keywordColor;
                Styles[DaxStyleComment].ForeColor = commentColor;
                Styles[DaxStyleLiteral].ForeColor = stringColor;
                Styles[DaxStyleParens].ForeColor = parensColor;
            }
            else
            {
                Lexer = Lexer.Null;
            }

            if (IsHandleCreated)
            {
                AppTheme.ApplyScrollBarTheme(this);
                UpdateLineNumberMarginWidth();
            }

            if (findReplaceDialog != null && !findReplaceDialog.IsDisposed)
                findReplaceDialog.ApplyTheme();
            AppTheme.ApplyContextMenu(editorContextMenu);
        }

        private void OnEditorContextMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            editorContextMenu.Items.Clear();

            var clientPoint = PointToClient(Control.MousePosition);
            int charPos;
            if (IsHandleCreated && ClientRectangle.Contains(clientPoint))
            {
                charPos = CharPositionFromPointClose(clientPoint.X, clientPoint.Y);
                if (charPos < 0 && TextLength > 0)
                {
                    var nearPos = CharPositionFromPoint(clientPoint.X, clientPoint.Y);
                    if (nearPos >= 0)
                    {
                        var px = PointXFromPosition(nearPos);
                        var py = PointYFromPosition(nearPos);
                        var lineHeight = Math.Max(16, Lines[LineFromPosition(nearPos)].Height);
                        if (Math.Abs(clientPoint.X - px) <= 14 && clientPoint.Y >= py && clientPoint.Y <= py + lineHeight)
                            charPos = nearPos;
                    }
                }
            }
            else
            {
                charPos = CurrentPosition;
            }

            EditorContextMenuOpening?.Invoke(this, new EditorContextMenuOpeningEventArgs(editorContextMenu, clientPoint, charPos));
            if (editorContextMenu.Items.Count > 0)
                editorContextMenu.Items.Add(new ToolStripSeparator());

            var miUndo = new ToolStripMenuItem("Undo", null, (s, args) => Undo()) { Enabled = !ReadOnly && CanUndo, ShortcutKeyDisplayString = "Ctrl+Z" };
            var miRedo = new ToolStripMenuItem("Redo", null, (s, args) => Redo()) { Enabled = !ReadOnly && CanRedo, ShortcutKeyDisplayString = "Ctrl+Y" };
            var miCut = new ToolStripMenuItem("Cut", null, (s, args) => Cut()) { Enabled = !ReadOnly && HasSelection, ShortcutKeyDisplayString = "Ctrl+X" };
            var miCopy = new ToolStripMenuItem("Copy", null, (s, args) => Copy()) { Enabled = HasSelection, ShortcutKeyDisplayString = "Ctrl+C" };
            var miPaste = new ToolStripMenuItem("Paste", null, (s, args) => Paste()) { Enabled = !ReadOnly && ClipboardHelper.HasText(), ShortcutKeyDisplayString = "Ctrl+V" };
            var miSelectAll = new ToolStripMenuItem("Select All", null, (s, args) => SelectAll()) { Enabled = TextLength > 0, ShortcutKeyDisplayString = "Ctrl+A" };

            editorContextMenu.Items.AddRange(new ToolStripItem[]
            {
                miUndo, miRedo,
                new ToolStripSeparator(),
                miCut, miCopy, miPaste,
                new ToolStripSeparator(),
                miSelectAll
            });

            AppTheme.ApplyContextMenu(editorContextMenu);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTheme();
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (IsHandleCreated)
                ApplyTheme();
        }

        protected override void OnDragEnter(DragEventArgs drgevent)
        {
            base.OnDragEnter(drgevent);
            if (drgevent.Effect == DragDropEffects.None && !ReadOnly &&
                drgevent.Data != null && drgevent.Data.GetDataPresent(DataFormats.Text))
            {
                drgevent.Effect = DragDropEffects.Copy;
            }
        }

        protected override void OnDragOver(DragEventArgs drgevent)
        {
            base.OnDragOver(drgevent);
            if (!ReadOnly && drgevent.Data != null && drgevent.Data.GetDataPresent(DataFormats.Text))
            {
                if (drgevent.Effect == DragDropEffects.None)
                    drgevent.Effect = DragDropEffects.Copy;
            }
        }

        protected override void OnDragDrop(DragEventArgs drgevent)
        {
            if (!ReadOnly && drgevent.Data != null && drgevent.Data.GetDataPresent(DataFormats.Text))
            {
                var dropped = drgevent.Data.GetData(DataFormats.Text) as string;
                if (!string.IsNullOrEmpty(dropped))
                {
                    var pt = PointToClient(new Point(drgevent.X, drgevent.Y));
                    var pos = CharPositionFromPoint(pt.X, pt.Y);
                    if (pos >= 0 && pos <= TextLength)
                    {
                        GotoPosition(pos);
                        InsertText(pos, dropped);
                        GotoPosition(pos + dropped.Length);
                        Focus();
                        return;
                    }
                }
            }
            base.OnDragDrop(drgevent);
        }

        private void OnEditorTextChanged(object sender, EventArgs e)
        {
            UpdateLineNumberMarginWidth();
        }

        private void UpdateLineNumberMarginWidth()
        {
            if (!IsHandleCreated) return;
            var digits = Math.Max(3, Lines.Count.ToString().Length);
            if (digits == lastLineDigitCount) return;
            lastLineDigitCount = digits;
            Margins[0].Width = TextWidth(Style.LineNumber, new string('9', digits)) + 14;
        }

        private void OnEditorKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Handled || ReadOnly || HasSelection || e.Control || e.Alt || e.Shift)
                return;

            if (e.KeyCode == Keys.Back)
            {
                var pos = CurrentPosition;
                if (pos <= 0) return;

                var text = Text;
                // Delete matching empty double-quote pair "" in one Backspace
                if (pos < text.Length && text[pos - 1] == '"' && text[pos] == '"')
                {
                    BeginUndoAction();
                    try
                    {
                        DeleteRange(pos - 1, 2);
                    }
                    finally
                    {
                        EndUndoAction();
                    }
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }

                // If caret is strictly inside leading spaces on the current line, delete one full indent level (TabWidth)
                var lineStart = Lines[CurrentLine].Position;
                var col = pos - lineStart;
                if (col > 0 && pos <= text.Length)
                {
                    var allSpaces = true;
                    for (var i = lineStart; i < pos; i++)
                    {
                        if (text[i] != ' ')
                        {
                            allSpaces = false;
                            break;
                        }
                    }

                    if (allSpaces)
                    {
                        var step = TabWidth > 0 ? TabWidth : 4;
                        var removeCount = col % step == 0 ? step : col % step;
                        BeginUndoAction();
                        try
                        {
                            DeleteRange(pos - removeCount, removeCount);
                        }
                        finally
                        {
                            EndUndoAction();
                        }
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                    }
                }
            }
        }

        private void OnEditorCharAdded(object sender, CharAddedEventArgs e)
        {
            if (ReadOnly) return;

            // Auto-close double quotes "" (and step over closing quote when already present)
            if (e.Char == '"')
            {
                var pos = CurrentPosition;
                var text = Text;
                if (pos > 0 && pos <= text.Length)
                {
                    var lineStart = Lines[CurrentLine].Position;
                    var quotesBefore = 0;
                    for (var i = lineStart; i < pos; i++)
                    {
                        if (text[i] == '"') quotesBefore++;
                    }

                    // If user typed '"' right before an existing '"' while closing a string, step over it instead of duplicating
                    if (pos < text.Length && text[pos] == '"' && quotesBefore % 2 == 0)
                    {
                        DeleteRange(pos, 1);
                        return;
                    }

                    // Opening quote: insert matching closing '"' when next char is EOL, whitespace, or delimiter
                    if (quotesBefore % 2 == 1)
                    {
                        var next = pos < text.Length ? text[pos] : '\0';
                        if (next == '\0' || next == '\r' || next == '\n' || char.IsWhiteSpace(next) ||
                            next == ')' || next == ',' || next == ';' || next == '}' || next == ']' ||
                            next == '+' || next == '&' || next == '=')
                        {
                            InsertText(pos, "\"");
                            GotoPosition(pos);
                        }
                    }
                }
                return;
            }

            // Preserve indentation on Enter (for C# / Plain / DAX fallback when IntelliSense doesn't indent)
            if (e.Char == '\n')
            {
                var curLine = CurrentLine;
                if (curLine > 0)
                {
                    var prevText = Lines[curLine - 1].Text;
                    var indent = 0;
                    while (indent < prevText.Length && (prevText[indent] == ' ' || prevText[indent] == '\t'))
                        indent++;
                    if (indent > 0 && Lines[curLine].Text.TrimStart().Length == Lines[curLine].Text.Length)
                    {
                        var prefix = prevText.Substring(0, indent);
                        InsertText(CurrentPosition, prefix);
                        GotoPosition(CurrentPosition + prefix.Length);
                    }
                }
            }
        }

        private void OnEditorUpdateUI(object sender, UpdateUIEventArgs e)
        {
            if ((e.Change & UpdateChange.Selection) == 0) return;

            var caretPos = CurrentPosition;
            if (caretPos == lastBracePos) return;
            lastBracePos = caretPos;

            var bracePos1 = -1;
            if (caretPos > 0 && IsBrace(GetCharAt(caretPos - 1)))
                bracePos1 = caretPos - 1;
            else if (caretPos < TextLength && IsBrace(GetCharAt(caretPos)))
                bracePos1 = caretPos;

            if (bracePos1 >= 0)
            {
                var bracePos2 = BraceMatch(bracePos1);
                if (bracePos2 == InvalidPosition)
                    BraceBadLight(bracePos1);
                else
                    BraceHighlight(bracePos1, bracePos2);
            }
            else
            {
                // SCI_BRACEHIGHLIGHT(INVALID_POSITION, INVALID_POSITION) directly, because
                // ScintillaNET's BraceHighlight(-1, -1) clamps -1 to byte offset 0 and highlights char 0.
                DirectMessage(2351, new IntPtr(-1), new IntPtr(-1));
            }
        }

        private static bool IsBrace(int c) =>
            c == '(' || c == ')' || c == '[' || c == ']' || c == '{' || c == '}';
    }
}
