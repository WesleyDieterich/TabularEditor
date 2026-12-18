using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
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

        private static readonly string[] CommonKeywords =
        {
            "VAR", "RETURN", "IN", "NOT", "AND", "OR", "TRUE", "FALSE", "ASC", "DESC"
        };

        private static readonly string[] QueryKeywords =
        {
            "DEFINE", "EVALUATE", "MEASURE", "COLUMN", "TABLE", "FUNCTION", "MPARAMETER",
            "ORDER BY", "START AT", "DENSIFY", "SKIP", "DENSE", "BLANKS", "FIRST", "LAST",
            "REL", "ABS", "HIGHEST", "LOWEST"
        };

        private readonly EditorCompletionPopup completion;
        private readonly Timer completionTimer = new Timer { Interval = 130 };
        private readonly ToolTip parameterTip = new ToolTip();
        private readonly ToolTip hoverTip = new ToolTip();
        private bool parameterTipVisible;
        private string lastParameterTipText;
        private int lastParameterTipLine = -1;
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
            editor.DwellStart += ShowHoveredHelp;
            editor.DwellEnd += (s, e) => HideHoverTip();
            editor.UpdateUI += (s, e) =>
            {
                if ((e.Change & (UpdateChange.VScroll | UpdateChange.HScroll)) != 0)
                {
                    if (completion.IsOpen) completion.Close();
                    HideParameterTip();
                    return;
                }
                if ((e.Change & UpdateChange.Selection) != 0 && parameterTipVisible)
                {
                    // Keep parameter help synchronized as the caret moves across arguments; hide if caret leaves the call.
                    RefreshParameterHelp(forceShow: false);
                }
            };
            editor.TextChanged += (s, e) =>
            {
                HideHoverTip();
                if (IsActive && !editor.HasSelection)
                {
                    if (parameterTipVisible)
                        RefreshParameterHelp(forceShow: false);
                    completionTimer.Stop();
                    completionTimer.Start();
                }
                else
                {
                    completion.Close();
                    HideParameterTip();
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

            // Ctrl+Shift+Space opens/refreshes parameter help manually
            if (args.Control && args.Shift && !args.Alt && args.KeyCode == Keys.Space)
            {
                if (IsActive)
                {
                    args.Handled = true;
                    args.SuppressKeyPress = true;
                    RefreshParameterHelp(forceShow: true);
                }
                return;
            }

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

            // Escape closes parameter help if completion wasn't open
            if (args.KeyCode == Keys.Escape && parameterTipVisible)
            {
                HideParameterTip();
                args.Handled = true;
                args.SuppressKeyPress = true;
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
            if (!IsActive) return;

            var ch = (char)args.Char;

            // If the user typed '(' while a function is selected in the popup, accept it cleanly without duplicating '('.
            if (ch == '(' && completion.IsOpen && completion.SelectedItem is EditorCompletionItem sel && sel.AppendParentheses)
            {
                var pos = editor.CurrentPosition;
                if (pos > 0 && pos <= editor.Text.Length && editor.Text[pos - 1] == '(')
                {
                    editor.BeginUndoAction();
                    try
                    {
                        editor.SetSelection(pos, pos - 1);
                        editor.ReplaceSelection(string.Empty);
                    }
                    finally
                    {
                        editor.EndUndoAction();
                    }
                    completion.AcceptSelected();
                    return;
                }
            }

            var separator = Preferences.Current.UseSemicolonsAsSeparators ? ';' : ',';
            if (ch == '(' || ch == separator)
            {
                RefreshParameterHelp(forceShow: true);
            }
            else if (ch == ')')
            {
                if (parameterTipVisible)
                    RefreshParameterHelp(forceShow: false);
            }
        }

        private void HideParameterTip()
        {
            if (!parameterTipVisible || !editor.IsHandleCreated) return;
            parameterTipVisible = false;
            lastParameterTipText = null;
            lastParameterTipLine = -1;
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

        private void RefreshParameterHelp(bool forceShow)
        {
            if (!IsActive || editor.HasSelection)
            {
                HideParameterTip();
                return;
            }

            var text = editor.Text;
            var position = editor.CurrentPosition;
            if (position <= 0 || position > text.Length)
            {
                HideParameterTip();
                return;
            }

            var useSemicolons = Preferences.Current.UseSemicolonsAsSeparators;
            var context = DaxCaretContext.Analyze(text, position, useSemicolons);
            if (context.InCommentOrString)
            {
                HideParameterTip();
                return;
            }

            var call = context.Calls.FirstOrDefault();
            if (call.Name == null)
            {
                HideParameterTip();
                return;
            }

            string help = null;
            if (DaxFunctionCatalog.Functions.Value.TryGetValue(call.Name, out var function))
            {
                help = function.GetHelp(call.Argument, useSemicolons);
            }
            else
            {
                var udf = getModel()?.Functions?.FirstOrDefault(f => string.Equals(f.Name, call.Name, StringComparison.OrdinalIgnoreCase));
                if (udf != null)
                {
                    help = $"{udf.Name}(...)"
                        + (string.IsNullOrWhiteSpace(udf.Description) ? "" : Environment.NewLine + udf.Description)
                        + Environment.NewLine + $"→ Parameter {call.Argument + 1}";
                }
            }

            if (string.IsNullOrEmpty(help))
            {
                HideParameterTip();
                return;
            }

            var caretLine = editor.LineFromPosition(position);
            if (!forceShow && parameterTipVisible &&
                caretLine == lastParameterTipLine &&
                string.Equals(help, lastParameterTipText, StringComparison.Ordinal))
                return;

            var caretPoint = new Point(editor.PointXFromPosition(position), editor.PointYFromPosition(position));
            if (!editor.ClientRectangle.Contains(caretPoint))
            {
                HideParameterTip();
                return;
            }

            var lineHeight = Math.Max(16, editor.GetLineHeight(caretLine));
            var measured = TextRenderer.MeasureText(help, SystemFonts.StatusFont, new Size(560, 0), TextFormatFlags.WordBreak);
            var tipHeight = measured.Height + 22;
            var tipWidth = measured.Width + 24;

            // Anchor horizontally near the opening '(' if on the same line, otherwise near the caret; clamp inside editor bounds.
            var anchorX = caretPoint.X;
            if (context.OpenGroup.HasValue && editor.LineFromPosition(context.OpenGroup.Value.Position) == caretLine)
                anchorX = editor.PointXFromPosition(context.OpenGroup.Value.Position);
            var tipX = Math.Max(4, Math.Min(anchorX, Math.Max(4, editor.ClientSize.Width - tipWidth - 8)));

            // Place strictly ABOVE the active caret line (negative client Y is valid for a top-level ToolTip
            // as long as it stays inside the screen's WorkingArea — this avoids colliding with both the typed line
            // and the completion popup below it!).
            var area = Screen.FromControl(editor).WorkingArea;
            var aboveY = caretPoint.Y - tipHeight - 8;
            var screenAboveY = editor.PointToScreen(new Point(tipX, aboveY)).Y;
            var tipY = screenAboveY >= area.Top ? aboveY : caretPoint.Y + lineHeight + 8;

            lastParameterTipText = help;
            lastParameterTipLine = caretLine;
            parameterTipVisible = true;
            parameterTip.Show(help, editor, new Point(tipX, tipY), 30000);
        }

        private void ShowHoveredHelp(object sender, DwellEventArgs args)
        {
            if (!editor.Enabled || !isDax() || args.Position < 0) return;

            var text = editor.Text;
            var position = args.Position;
            if (position >= text.Length) return;

            var target = DaxLocalSymbols.ResolveHoverTarget(text, position);
            if (target == null || target.Kind == DaxHoverTargetKind.None) return;

            var useSemicolons = Preferences.Current.UseSemicolonsAsSeparators;
            var model = getModel();
            string tipText = null;

            switch (target.Kind)
            {
                case DaxHoverTargetKind.FunctionCall:
                    if (DaxFunctionCatalog.Functions.Value.TryGetValue(target.Name, out var function))
                    {
                        tipText = (useSemicolons ? function.Syntax.Replace(',', ';') : function.Syntax)
                            + Environment.NewLine + function.Description;
                    }
                    else
                    {
                        var udf = model?.Functions?.FirstOrDefault(f => string.Equals(f.Name, target.Name, StringComparison.OrdinalIgnoreCase));
                        if (udf != null)
                            tipText = FormatUdfTooltip(udf);
                    }
                    break;

                case DaxHoverTargetKind.QualifiedMember:
                    tipText = ResolveMemberTooltip(model, target.TableName, target.Name);
                    break;

                case DaxHoverTargetKind.UnqualifiedMember:
                    tipText = ResolveMemberTooltip(model, null, target.Name);
                    break;

                case DaxHoverTargetKind.Table:
                    tipText = ResolveTableTooltip(model, target.Name);
                    break;

                case DaxHoverTargetKind.Identifier:
                    var local = DaxLocalSymbols.Extract(text, text.Length, queryEditor);
                    if (local.Variables.Any(v => string.Equals(v, target.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        tipText = $"VAR {target.Name}" + Environment.NewLine + "Local DAX variable";
                    }
                    else
                    {
                        tipText = ResolveTableTooltip(model, target.Name);
                    }
                    break;
            }

            if (string.IsNullOrWhiteSpace(tipText)) return;

            hoverTipVisible = true;
            hoverTip.Show(tipText, editor, args.X, args.Y + 18, 12000);
        }

        private static string ResolveMemberTooltip(Model model, string tableName, string memberName)
        {
            if (model == null || string.IsNullOrWhiteSpace(memberName)) return null;

            if (!string.IsNullOrWhiteSpace(tableName))
            {
                var table = model.Tables.FirstOrDefault(t => string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase));
                if (table == null) return null;

                var col = table.Columns.FirstOrDefault(c => c.Type != ColumnType.RowNumber && string.Equals(c.Name, memberName, StringComparison.OrdinalIgnoreCase));
                if (col != null) return FormatColumnTooltip(col);

                var meas = table.Measures.FirstOrDefault(m => string.Equals(m.Name, memberName, StringComparison.OrdinalIgnoreCase));
                if (meas != null) return FormatMeasureTooltip(meas);

                var hier = table.Hierarchies.FirstOrDefault(h => string.Equals(h.Name, memberName, StringComparison.OrdinalIgnoreCase));
                if (hier != null) return $"{hier.DaxObjectFullName} (Hierarchy){(string.IsNullOrWhiteSpace(hier.Description) ? "" : Environment.NewLine + hier.Description)}";

                return null;
            }

            // Unqualified [Name]: check measures first, then columns
            var foundMeasure = model.AllMeasures.FirstOrDefault(m => string.Equals(m.Name, memberName, StringComparison.OrdinalIgnoreCase));
            if (foundMeasure != null) return FormatMeasureTooltip(foundMeasure);

            var foundCol = model.AllColumns.FirstOrDefault(c => c.Type != ColumnType.RowNumber && string.Equals(c.Name, memberName, StringComparison.OrdinalIgnoreCase));
            if (foundCol != null) return FormatColumnTooltip(foundCol);

            return null;
        }

        private static string ResolveTableTooltip(Model model, string tableName)
        {
            if (model == null || string.IsNullOrWhiteSpace(tableName)) return null;
            var table = model.Tables.FirstOrDefault(t => string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase));
            if (table == null) return null;

            var cols = table.Columns.Count(c => c.Type != ColumnType.RowNumber);
            var msrs = table.Measures.Count;
            var sb = new StringBuilder();
            sb.Append(table.DaxObjectName).Append(" — Table");
            if (table.IsHidden) sb.Append(" (hidden)");
            sb.AppendLine();
            sb.Append($"{cols:N0} column{(cols == 1 ? "" : "s")}, {msrs:N0} measure{(msrs == 1 ? "" : "s")}");
            if (!string.IsNullOrWhiteSpace(table.Description))
                sb.AppendLine().Append(TrimSnippet(table.Description, 220));
            return sb.ToString();
        }

        private static string FormatMeasureTooltip(Measure m)
        {
            var sb = new StringBuilder();
            sb.Append(m.DaxObjectName).Append(" — Measure in ").Append(m.Table?.Name);
            if (m.IsHidden) sb.Append(" (hidden)");
            if (!string.IsNullOrWhiteSpace(m.FormatString))
                sb.AppendLine().Append("Format: ").Append(m.FormatString);
            if (!string.IsNullOrWhiteSpace(m.Description))
                sb.AppendLine().Append(TrimSnippet(m.Description, 180));
            if (!string.IsNullOrWhiteSpace(m.Expression))
                sb.AppendLine().Append(TrimSnippet(m.Expression, 280));
            return sb.ToString();
        }

        private static string FormatColumnTooltip(Column c)
        {
            var sb = new StringBuilder();
            sb.Append(c.DaxObjectFullName).Append(" — ");
            sb.Append(c is CalculatedColumn ? "Calculated Column" : "Column");
            sb.Append(" (").Append(c.DataType).Append(")");
            if (c.IsHidden) sb.Append(" [hidden]");
            if (!string.IsNullOrWhiteSpace(c.Description))
                sb.AppendLine().Append(TrimSnippet(c.Description, 180));
            if (c is CalculatedColumn cc && !string.IsNullOrWhiteSpace(cc.Expression))
                sb.AppendLine().Append(TrimSnippet(cc.Expression, 240));
            return sb.ToString();
        }

        private static string FormatUdfTooltip(Function f)
        {
            var sb = new StringBuilder();
            sb.Append(f.Name).Append(" — User-Defined Function");
            if (!string.IsNullOrWhiteSpace(f.Description))
                sb.AppendLine().Append(TrimSnippet(f.Description, 180));
            if (!string.IsNullOrWhiteSpace(f.Expression))
                sb.AppendLine().Append(TrimSnippet(f.Expression, 240));
            return sb.ToString();
        }

        private static string TrimSnippet(string text, int maxLen)
        {
            var clean = (text ?? string.Empty).Trim();
            if (clean.Length <= maxLen) return clean;
            return clean.Substring(0, maxLen).TrimEnd() + "…";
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
            var argumentIndent = indent + (editor.UseTabs ? "\t" : new string(' ', editor.TabWidth));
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
            var items = GetCompletions();
            if (items.Count == 0 || completionContext == null)
            {
                completion.Close();
                return;
            }
            completion.Show(items, completionContext.Start);
        }

        private List<EditorCompletionItem> GetCompletions()
        {
            var forced = manualCompletion;
            manualCompletion = false;
            completionContext = null;
            if (!IsActive || editor.HasSelection) return new List<EditorCompletionItem>();

            var text = editor.Text;
            var caret = editor.CurrentPosition;
            var context = DaxCaretContext.Analyze(text, caret, Preferences.Current.UseSemicolonsAsSeparators);
            if (context.InCommentOrString || (!forced && context.ReferenceDelimiter == '\0' && context.Prefix.Length < 2))
                return new List<EditorCompletionItem>();

            completionContext = context;
            return BuildCompletions(text, caret, context, getModel(), queryEditor, AppTheme.IsDark);
        }

        internal static List<EditorCompletionItem> BuildCompletions(
            string text,
            int caret,
            DaxCaretContext context,
            Model model,
            bool queryEditor,
            bool isDark)
        {
            var candidates = new List<(int MatchRank, int CategoryPriority, string SortName, EditorCompletionItem Item)>();
            var next = context.End;
            while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
            var appendParentheses = next >= text.Length || text[next] != '(';

            var prefix = context.Prefix ?? string.Empty;
            var normalizedPrefix = NormalizeForMatch(prefix);
            var localSymbols = DaxLocalSymbols.Extract(text, caret, includeQueryDefinitions: queryEditor);

            // Kind badge colors
            var varColor = isDark ? Color.FromArgb(140, 212, 255) : Color.FromArgb(0, 102, 178);
            var kwColor = isDark ? Color.FromArgb(197, 134, 192) : Color.FromArgb(128, 0, 128);
            var fnColor = isDark ? Color.FromArgb(220, 220, 150) : Color.FromArgb(121, 94, 38);
            var udfColor = isDark ? Color.FromArgb(180, 155, 255) : Color.FromArgb(92, 45, 145);
            var tblColor = isDark ? Color.FromArgb(78, 201, 176) : Color.FromArgb(0, 128, 128);
            var msrColor = isDark ? Color.FromArgb(245, 190, 90) : Color.FromArgb(166, 98, 0);
            var colColor = isDark ? Color.FromArgb(156, 220, 254) : Color.FromArgb(0, 90, 158);

            void AddCandidate(string matchTarget, int categoryPriority, EditorCompletionItem item)
            {
                var rank = RankMatch(matchTarget, normalizedPrefix);
                if (rank < 0) return;
                candidates.Add((rank, categoryPriority, matchTarget, item));
            }

            if (context.ReferenceDelimiter == '\0')
            {
                // 1. Local VARs (highest priority)
                foreach (var varName in localSymbols.Variables)
                {
                    AddCandidate(varName, 0, new EditorCompletionItem(varName, varName)
                    {
                        KindTag = "VAR",
                        KindColor = varColor,
                        SecondaryText = "local",
                        ToolTipTitle = $"VAR {varName}",
                        ToolTipText = "Local DAX variable"
                    });
                }

                // 2. DAX keywords (common + query-specific)
                foreach (var kw in CommonKeywords)
                {
                    AddCandidate(kw, 3, new EditorCompletionItem(kw, kw)
                    {
                        KindTag = "Kw",
                        KindColor = kwColor,
                        ToolTipTitle = kw,
                        ToolTipText = "DAX keyword"
                    });
                }
                if (queryEditor)
                {
                    foreach (var kw in QueryKeywords)
                    {
                        AddCandidate(kw, 2, new EditorCompletionItem(kw, kw)
                        {
                            KindTag = "Kw",
                            KindColor = kwColor,
                            ToolTipTitle = kw,
                            ToolTipText = "DAX query keyword"
                        });
                    }
                }

                // 3. Query-defined UDFs (DEFINE FUNCTION)
                foreach (var qfn in localSymbols.QueryFunctions)
                {
                    AddCandidate(qfn, 1, new EditorCompletionItem(qfn, qfn)
                    {
                        KindTag = "UDF",
                        KindColor = udfColor,
                        SecondaryText = "DEFINE",
                        ToolTipTitle = $"{qfn}(...)",
                        ToolTipText = "Query-defined DAX function",
                        AppendParentheses = appendParentheses
                    });
                }

                // 4. Model UDFs (Model.Functions)
                if (model?.Functions != null)
                {
                    foreach (var udf in model.Functions)
                    {
                        AddCandidate(udf.Name, 1, new EditorCompletionItem(udf.Name, udf.Name)
                        {
                            KindTag = "UDF",
                            KindColor = udfColor,
                            ToolTipTitle = $"{udf.Name}(...)",
                            ToolTipText = string.IsNullOrWhiteSpace(udf.Description) ? "Model user-defined function" : udf.Description,
                            AppendParentheses = appendParentheses
                        });
                    }
                }

                // 5. Built-in DAX functions
                foreach (var function in DaxFunctionCatalog.Functions.Value)
                {
                    AddCandidate(function.Key, 4, new EditorCompletionItem(function.Key, function.Key)
                    {
                        KindTag = "fx",
                        KindColor = fnColor,
                        ToolTipTitle = function.Value.Syntax,
                        ToolTipText = function.Value.Description,
                        AppendParentheses = appendParentheses
                    });
                }
            }

            // Tables (when not inside '[')
            if (context.ReferenceDelimiter != '[')
            {
                // Query-defined tables (DEFINE TABLE)
                foreach (var qTable in localSymbols.QueryTables)
                {
                    var daxName = FormatDaxTableName(qTable);
                    AddCandidate(qTable, 1, new EditorCompletionItem(daxName, daxName)
                    {
                        KindTag = "Tbl",
                        KindColor = tblColor,
                        SecondaryText = "DEFINE",
                        ToolTipTitle = daxName,
                        ToolTipText = "Query-defined table"
                    });
                }

                if (model != null)
                {
                    foreach (var table in model.Tables)
                    {
                        AddCandidate(table.Name, 2, new EditorCompletionItem(table.DaxObjectName, table.DaxObjectName)
                        {
                            KindTag = "Tbl",
                            KindColor = tblColor,
                            SecondaryText = table.IsHidden ? "hidden" : null,
                            ToolTipTitle = table.DaxObjectName,
                            ToolTipText = string.IsNullOrEmpty(table.Description) ? "Table" : "Table" + Environment.NewLine + table.Description
                        });
                    }
                }
            }

            if (context.ReferenceDelimiter == '\'')
                return FinalizeCandidates(candidates);

            // Members (Measures & Columns)
            var hasQualifyingTableName = !string.IsNullOrWhiteSpace(context.TableName);
            var qualifyingTable = (model != null && hasQualifyingTableName)
                ? model.Tables.FirstOrDefault(t => string.Equals(t.Name, context.TableName, StringComparison.OrdinalIgnoreCase))
                : null;
            var isQueryDefinedTable = hasQualifyingTableName &&
                localSymbols.QueryTables.Any(t => string.Equals(t, context.TableName, StringComparison.OrdinalIgnoreCase));

            // Query-defined measures (DEFINE MEASURE)
            foreach (var qm in localSymbols.QueryMeasures)
            {
                if (hasQualifyingTableName && !string.Equals(qm.TableName, context.TableName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var bracket = "[" + qm.MeasureName.Replace("]", "]]") + "]";
                AddCandidate(qm.MeasureName, 1, new EditorCompletionItem(bracket, bracket)
                {
                    KindTag = "Msr",
                    KindColor = msrColor,
                    SecondaryText = "DEFINE · " + qm.TableName,
                    ToolTipTitle = bracket,
                    ToolTipText = $"Query-defined measure in {qm.TableName}"
                });
            }

            // Query-defined columns (DEFINE COLUMN)
            foreach (var qc in localSymbols.QueryColumns)
            {
                if (hasQualifyingTableName && !string.Equals(qc.TableName, context.TableName, StringComparison.OrdinalIgnoreCase))
                    continue;
                var bracket = "[" + qc.ColumnName.Replace("]", "]]") + "]";
                var full = FormatDaxTableName(qc.TableName) + bracket;
                AddCandidate(qc.ColumnName, 1, new EditorCompletionItem(hasQualifyingTableName ? bracket : full, hasQualifyingTableName ? bracket : full)
                {
                    KindTag = "Col",
                    KindColor = colColor,
                    SecondaryText = "DEFINE · " + qc.TableName,
                    ToolTipTitle = full,
                    ToolTipText = $"Query-defined column in {qc.TableName}"
                });
            }

            // If the user explicitly qualified with a table name that does not exist in the model (e.g. 'BadTable'[),
            // do NOT fall back to dumping every table's columns (which would insert invalid 'BadTable''Other'[Col]).
            if (model == null || (hasQualifyingTableName && qualifyingTable == null && !isQueryDefinedTable))
                return FinalizeCandidates(candidates);

            if (qualifyingTable != null)
            {
                // Qualified: 'Table'[ -> columns of that table first, then measures of that table
                foreach (var column in qualifyingTable.Columns)
                {
                    if (column.Type == ColumnType.RowNumber) continue;
                    AddCandidate(column.Name, 1, new EditorCompletionItem(column.DaxObjectName, column.DaxObjectName)
                    {
                        KindTag = "Col",
                        KindColor = colColor,
                        SecondaryText = column.IsHidden ? "hidden" : column.DataType.ToString(),
                        ToolTipTitle = column.DaxObjectFullName,
                        ToolTipText = FormatColumnTooltip(column)
                    });
                }
                foreach (var measure in qualifyingTable.Measures)
                {
                    AddCandidate(measure.Name, 2, new EditorCompletionItem(measure.DaxObjectName, measure.DaxObjectName)
                    {
                        KindTag = "Msr",
                        KindColor = msrColor,
                        SecondaryText = measure.IsHidden ? "hidden" : qualifyingTable.Name,
                        ToolTipTitle = measure.DaxObjectName,
                        ToolTipText = FormatMeasureTooltip(measure)
                    });
                }
            }
            else if (!hasQualifyingTableName)
            {
                // Unqualified: measures first, then columns
                foreach (var table in model.Tables)
                {
                    foreach (var measure in table.Measures)
                    {
                        var sec = measure.IsHidden ? $"{table.Name} · hidden" : table.Name;
                        AddCandidate(measure.Name, 1, new EditorCompletionItem(measure.DaxObjectName, measure.DaxObjectName)
                        {
                            KindTag = "Msr",
                            KindColor = msrColor,
                            SecondaryText = sec,
                            ToolTipTitle = measure.DaxObjectName,
                            ToolTipText = FormatMeasureTooltip(measure)
                        });
                    }
                    foreach (var column in table.Columns)
                    {
                        if (column.Type == ColumnType.RowNumber) continue;
                        var sec = column.IsHidden ? "hidden" : null;
                        AddCandidate(column.Name, 2, new EditorCompletionItem(column.DaxObjectFullName, column.DaxObjectFullName)
                        {
                            KindTag = "Col",
                            KindColor = colColor,
                            SecondaryText = sec,
                            ToolTipTitle = column.DaxObjectFullName,
                            ToolTipText = FormatColumnTooltip(column)
                        });
                    }
                }
            }

            return FinalizeCandidates(candidates);
        }

        private static List<EditorCompletionItem> FinalizeCandidates(
            List<(int MatchRank, int CategoryPriority, string SortName, EditorCompletionItem Item)> candidates)
        {
            candidates.Sort((a, b) =>
            {
                var rCmp = a.MatchRank.CompareTo(b.MatchRank);
                if (rCmp != 0) return rCmp;
                var cCmp = a.CategoryPriority.CompareTo(b.CategoryPriority);
                if (cCmp != 0) return cCmp;
                return StringComparer.CurrentCultureIgnoreCase.Compare(a.SortName, b.SortName);
            });

            var result = new List<EditorCompletionItem>(Math.Min(candidates.Count, 200));
            for (var i = 0; i < candidates.Count && result.Count < 200; i++)
                result.Add(candidates[i].Item);
            return result;
        }

        internal static int RankMatch(string candidate, string normalizedPrefix)
        {
            if (string.IsNullOrEmpty(normalizedPrefix)) return 1;
            if (string.IsNullOrEmpty(candidate)) return -1;

            var norm = NormalizeForMatch(candidate);
            if (string.Equals(norm, normalizedPrefix, StringComparison.Ordinal))
                return 0; // Exact match
            if (norm.StartsWith(normalizedPrefix, StringComparison.Ordinal))
                return 1; // Starts with

            var idx = norm.IndexOf(normalizedPrefix, StringComparison.Ordinal);
            if (idx < 0) return -1;

            // Boost word-boundary matches (e.g. "receita" inside "Peso Receita RS" or "total_sales")
            var prev = norm[idx - 1];
            if (prev == ' ' || prev == '_' || prev == '-' || prev == '.' || prev == '/')
                return 2;

            return 3; // General substring match
        }

        internal static string NormalizeForMatch(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var decomposed = text.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            for (var i = 0; i < decomposed.Length; i++)
            {
                var cat = CharUnicodeInfo.GetUnicodeCategory(decomposed[i]);
                if (cat != UnicodeCategory.NonSpacingMark)
                    sb.Append(char.ToLowerInvariant(decomposed[i]));
            }
            return sb.ToString();
        }

        private static string FormatDaxTableName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            var needsQuotes = name.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_') || char.IsDigit(name[0]);
            return needsQuotes ? "'" + name.Replace("'", "''") + "'" : name;
        }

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
                RefreshParameterHelp(forceShow: true);
        }
    }
}
