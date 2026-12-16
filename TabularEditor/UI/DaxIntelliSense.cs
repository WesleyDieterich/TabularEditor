using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ScintillaNET;
using TabularEditor.TextServices;
using TabularEditor.TOMWrapper;
using TabularEditor.UIServices;

namespace TabularEditor.UI
{
    internal sealed class DaxIntelliSense
    {
        private readonly ScintillaCodeEditor editor;
        private readonly Func<bool> isDax;
        private readonly Func<Model> getModel;
        private readonly bool queryEditor;
        private static readonly string[] QueryKeywords =
        {
            "DEFINE", "EVALUATE", "MEASURE", "ORDER BY", "START AT", "ASC", "DESC", "VAR", "RETURN"
        };
        private readonly EditorCompletionPopup completion;
        private readonly Timer completionTimer = new Timer { Interval = 150 };
        private readonly ToolTip parameterTip = new ToolTip();
        private readonly ToolTip hoverTip = new ToolTip();
        private bool parameterTipVisible;
        private bool hoverTipVisible;
        private bool manualCompletion;
        private DaxCaretContext completionContext;

        private bool IsActive => editor.Enabled && editor.Visible && editor.Focused && !editor.ReadOnly && isDax();

        public DaxIntelliSense(ScintillaCodeEditor editor, Func<bool> isDax, Func<Model> getModel, bool queryEditor = false)
        {
            this.editor = editor;
            this.isDax = isDax;
            this.getModel = getModel;
            this.queryEditor = queryEditor;

            completion = new EditorCompletionPopup(editor);
            completion.ItemAccepted += OnCompletionAccepted;

            completionTimer.Tick += (s, e) =>
            {
                completionTimer.Stop();
                RefreshCompletionPopup();
            };

            editor.KeyDown += HandleEditorKeyDown;
            editor.CharAdded += HandleCharAdded;
            editor.DwellStart += ShowHoveredFunctionHelp;
            editor.DwellEnd += (s, e) => HideHoverTip();
            editor.UpdateUI += (s, e) =>
            {
                if ((e.Change & (UpdateChange.Selection | UpdateChange.VScroll | UpdateChange.HScroll)) != 0)
                    HideParameterTip();
                if ((e.Change & (UpdateChange.VScroll | UpdateChange.HScroll)) != 0 && completion.IsOpen)
                    completion.Close();
            };
            editor.TextChanged += (s, e) =>
            {
                HideHelp();
                if (IsActive && !editor.HasSelection)
                {
                    completionTimer.Stop();
                    completionTimer.Start();
                }
                else
                {
                    completion.Close();
                }
            };
            editor.LostFocus += (s, e) => Close();
            editor.VisibleChanged += (s, e) => { if (!editor.Visible) Close(); };
            editor.MouseDown += (s, e) => { if (completion.IsOpen) completion.Close(); };
            editor.Disposed += (s, e) =>
            {
                completionTimer.Stop();
                completionTimer.Dispose();
                parameterTip.Dispose();
                hoverTip.Dispose();
                completion.Dispose();
            };

            ApplyTheme();
        }

        public void Close()
        {
            completionTimer.Stop();
            manualCompletion = false;
            completionContext = null;
            completion.Close();
            HideHelp();
        }

        internal void ApplyTheme()
        {
            Close();
            completion.ApplyTheme();
            AppTheme.ApplyToolTip(parameterTip);
            AppTheme.ApplyToolTip(hoverTip);
        }

        private void HandleEditorKeyDown(object sender, KeyEventArgs args)
        {
            if (completion.HandleKeyDown(args))
                return;

            // Ctrl+Space opens completion immediately
            if (args.Control && !args.Alt && !args.Shift && args.KeyCode == Keys.Space)
            {
                if (IsActive)
                {
                    args.Handled = true;
                    args.SuppressKeyPress = true;
                    manualCompletion = true;
                    completionTimer.Stop();
                    RefreshCompletionPopup();
                }
                return;
            }

            // Smart newline indent inside open parentheses/braces
            if (args.KeyCode == Keys.Enter && !args.Control && !args.Alt && !args.Shift)
            {
                if (TrySmartIndentNewLine())
                {
                    args.Handled = true;
                    args.SuppressKeyPress = true;
                }
            }
        }

        private void HandleCharAdded(object sender, CharAddedEventArgs args)
        {
            if (args.Char == '(')
                ShowParameterHelp();
        }

        private void HideParameterTip()
        {
            if (!parameterTipVisible || !editor.IsHandleCreated) return;
            parameterTipVisible = false;
            parameterTip.Hide(editor);
        }

        private void HideHoverTip()
        {
            if (!hoverTipVisible || !editor.IsHandleCreated) return;
            hoverTipVisible = false;
            hoverTip.Hide(editor);
        }

        private void HideHelp()
        {
            if (!editor.IsHandleCreated) return;
            HideParameterTip();
            HideHoverTip();
        }

        private void ShowParameterHelp()
        {
            if (!IsActive || editor.HasSelection) return;

            var text = editor.Text;
            var position = editor.CurrentPosition;
            if (position <= 0 || position > text.Length || text[position - 1] != '(') return;

            var useSemicolons = Preferences.Current.UseSemicolonsAsSeparators;
            var context = DaxCaretContext.Analyze(text, position, useSemicolons);
            if (context.InCommentOrString || context.ReferenceDelimiter != '\0') return;

            var call = context.Calls.FirstOrDefault();
            if (call.Name == null || !DaxFunctionCatalog.Functions.Value.TryGetValue(call.Name, out var function)) return;

            var caret = new Point(editor.PointXFromPosition(position), editor.PointYFromPosition(position));
            if (!editor.ClientRectangle.Contains(caret)) return;

            var help = function.GetHelp(0, useSemicolons);
            var height = TextRenderer.MeasureText(help, SystemFonts.StatusFont).Height;
            parameterTipVisible = true;
            parameterTip.Show(help, editor, new Point(caret.X, Math.Max(0, caret.Y - height - 9)));
        }

        private void ShowHoveredFunctionHelp(object sender, DwellEventArgs args)
        {
            if (!editor.Enabled || !isDax() || args.Position < 0 || args.Position >= editor.TextLength) return;

            var ch = (char)editor.GetCharAt(args.Position);
            if (!char.IsLetter(ch)) return;

            var text = editor.Text;
            var position = args.Position;
            if (position >= text.Length) return;

            var useSemicolons = Preferences.Current.UseSemicolonsAsSeparators;
            var context = DaxCaretContext.Analyze(text, position + 1, useSemicolons);
            if (context.InCommentOrString || context.ReferenceDelimiter != '\0' || context.Start > position) return;

            var next = context.End;
            while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
            if (next >= text.Length || text[next] != '(') return;

            var name = text.Substring(context.Start, context.End - context.Start);
            if (!DaxFunctionCatalog.Functions.Value.TryGetValue(name, out var function)) return;

            var tipText = (useSemicolons ? function.Syntax.Replace(',', ';') : function.Syntax)
                + Environment.NewLine + function.Description;
            hoverTipVisible = true;
            hoverTip.Show(tipText, editor, args.X, args.Y + 18, 12000);
        }

        private bool TrySmartIndentNewLine()
        {
            if (!IsActive || editor.HasSelection) return false;

            var text = editor.Text;
            var position = editor.CurrentPosition;
            var context = DaxCaretContext.Analyze(text, position, Preferences.Current.UseSemicolonsAsSeparators);
            if (context.InCommentOrString || context.ReferenceDelimiter != '\0' || !context.OpenGroup.HasValue) return false;

            var group = context.OpenGroup.Value;
            var openingLine = editor.Lines[editor.LineFromPosition(group.Position)].Text;
            var indent = new string(openingLine.TakeWhile(c => c == ' ' || c == '\t').ToArray());
            var argumentIndent = indent + new string(' ', editor.TabWidth);
            var lineBreak = Environment.NewLine + argumentIndent;
            var end = position;
            while (end < text.Length && (text[end] == ' ' || text[end] == '\t')) end++;
            var closing = group.Delimiter == '(' ? ')' : '}';
            var splitPair = end < text.Length && text[end] == closing;

            editor.BeginUndoAction();
            try
            {
                if (splitPair)
                    editor.SetSelection(end, position);
                editor.ReplaceSelection(splitPair ? lineBreak + Environment.NewLine + indent : lineBreak);
                if (splitPair)
                    editor.GotoPosition(position + lineBreak.Length);
            }
            finally
            {
                editor.EndUndoAction();
            }
            editor.ScrollCaret();
            return true;
        }

        private void RefreshCompletionPopup()
        {
            var items = GetCompletions().ToList();
            if (items.Count == 0 || completionContext == null)
            {
                completion.Close();
                return;
            }
            completion.Show(items, completionContext.Start);
        }

        private IEnumerable<EditorCompletionItem> GetCompletions()
        {
            var forced = manualCompletion;
            manualCompletion = false;
            completionContext = null;
            if (!IsActive || editor.HasSelection) yield break;

            var text = editor.Text;
            var context = DaxCaretContext.Analyze(text, editor.CurrentPosition, Preferences.Current.UseSemicolonsAsSeparators);
            if (context.InCommentOrString || (!forced && context.ReferenceDelimiter == '\0' && context.Prefix.Length < 2))
                yield break;

            completionContext = context;
            var next = context.End;
            while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
            var appendParentheses = next >= text.Length || text[next] != '(';

            if (context.ReferenceDelimiter == '\0')
            {
                if (queryEditor)
                    foreach (var keyword in QueryKeywords.Where(keyword => Matches(keyword, context.Prefix)))
                        yield return CreateItem(keyword, keyword, "DAX query keyword", string.Empty);

                foreach (var function in DaxFunctionCatalog.Functions.Value)
                {
                    if (Matches(function.Key, context.Prefix))
                        yield return CreateItem(function.Key, function.Key, function.Value.Syntax, function.Value.Description, appendParentheses);
                }
            }

            var model = getModel();
            if (model == null) yield break;

            if (context.ReferenceDelimiter != '[')
            {
                foreach (var table in model.Tables)
                {
                    if (Matches(table.Name, context.Prefix))
                        yield return CreateItem(table.DaxObjectName, table.DaxObjectName, "Table", table.Description);
                }
            }
            if (context.ReferenceDelimiter == '\'') yield break;

            var qualifyingTable = context.TableName == null ? null :
                model.Tables.FirstOrDefault(table => string.Equals(table.Name, context.TableName, StringComparison.OrdinalIgnoreCase));
            foreach (var table in qualifyingTable == null ? model.Tables.AsEnumerable() : new[] { qualifyingTable })
            {
                foreach (var measure in table.Measures)
                {
                    if (Matches(measure.Name, context.Prefix))
                        yield return CreateItem(measure.DaxObjectName, measure.DaxObjectName, "Measure", measure.Description);
                }
                foreach (var column in table.Columns)
                {
                    if (Matches(column.Name, context.Prefix))
                        yield return CreateItem(column.DaxObjectFullName,
                            qualifyingTable == null ? column.DaxObjectFullName : column.DaxObjectName, "Column", column.Description);
                }
            }
        }

        private static EditorCompletionItem CreateItem(string display, string replacement, string title, string description, bool appendParentheses = false) =>
            new EditorCompletionItem(display, replacement)
            {
                ToolTipTitle = appendParentheses ? title : display,
                ToolTipText = appendParentheses ? description : string.IsNullOrEmpty(description) ? title : title + Environment.NewLine + description,
                AppendParentheses = appendParentheses
            };

        private static bool Matches(string name, string prefix) => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        private void OnCompletionAccepted(EditorCompletionItem item)
        {
            if (!IsActive || editor.HasSelection || completionContext == null) return;

            var context = DaxCaretContext.Analyze(editor.Text, editor.CurrentPosition, Preferences.Current.UseSemicolonsAsSeparators);
            if (context.InCommentOrString || context.Start != completionContext.Start
                || context.End != completionContext.End || context.Prefix != completionContext.Prefix)
            {
                return;
            }

            var replacement = item.AppendParentheses ? item.InsertText + "()" : item.InsertText;
            editor.BeginUndoAction();
            try
            {
                editor.SetSelection(context.End, context.Start);
                editor.ReplaceSelection(replacement);
                if (item.AppendParentheses)
                    editor.GotoPosition(context.Start + replacement.Length - 1);
            }
            finally
            {
                editor.EndUndoAction();
            }

            completionTimer.Stop();
            if (item.AppendParentheses)
                ShowParameterHelp();
        }
    }
}
