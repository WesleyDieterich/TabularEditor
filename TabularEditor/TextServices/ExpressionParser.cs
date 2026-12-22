using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Antlr4.Runtime;
using TabularEditor.UI;
using TabularEditor.UIServices;

namespace TabularEditor.TextServices
{
    public class ExpressionParser
    {
        public static string SemicolonsToCommas(string input)
        {
            var sb = new StringBuilder(input);
            var lexer = new DAXLexer(new DAXCharStream(input, true));
            foreach (var token in lexer.GetAllTokens())
            {
                if (token.Type == DAXLexer.COMMA) sb[token.StartIndex] = ',';
                else if (token.Type == DAXLexer.REAL_LITERAL)
                {
                    for (var i = token.StartIndex; i <= token.StopIndex; i++)
                    {
                        if (sb[i] == ',')
                        {
                            sb[i] = '.';
                            break;
                        }
                    }
                }
            }
            return sb.ToString();
        }

        public static string CommasToSemicolons(string input)
        {
            var sb = new StringBuilder(input);
            var lexer = new DAXLexer(new DAXCharStream(input, false));
            foreach (var token in lexer.GetAllTokens().ToList())
            {
                if (token.Type == DAXLexer.COMMA) sb[token.StartIndex] = ';';
                else if (token.Type == DAXLexer.REAL_LITERAL)
                {
                    for (var i = token.StartIndex; i <= token.StopIndex; i++)
                    {
                        if (sb[i] == '.')
                        {
                            sb[i] = ',';
                            break;
                        }
                    }
                }
            }
            return sb.ToString();
        }

        internal static void ApplyTheme()
        {
            // Theme colors are applied directly on each ScintillaCodeEditor via ApplyTheme().
        }

        class SearchToken : IToken
        {
            public SearchToken(int charIndex)
            {
                StartIndex = charIndex;
            }
            public int Channel => throw new NotImplementedException();
            public int Column => throw new NotImplementedException();
            public ICharStream InputStream => throw new NotImplementedException();
            public int Line => throw new NotImplementedException();
            public int StartIndex { get; private set; }
            public int StopIndex => StartIndex;
            public string Text => throw new NotImplementedException();
            public int TokenIndex => throw new NotImplementedException();
            public ITokenSource TokenSource => throw new NotImplementedException();
            public int Type => throw new NotImplementedException();
        }

        class TokenComparer : IComparer<IToken>
        {
            public int Compare(IToken x, IToken y)
            {
                if (x.StartIndex >= y.StartIndex && x.StartIndex <= y.StopIndex) return 0;
                if (y.StartIndex >= x.StartIndex && y.StartIndex <= x.StopIndex) return 0;
                if (x.StartIndex < y.StartIndex) return -1;
                else return 1;
            }

            public static readonly TokenComparer Default = new TokenComparer();
        }

        public static IToken GetTokenAtPos(List<IToken> tokens, int charIndex)
        {
            var searchToken = new SearchToken(charIndex);
            var index = tokens.BinarySearch(searchToken, TokenComparer.Default);
            if (index < 0) return null;
            return tokens[index];
        }

        public static List<IToken> SyntaxHighlight(ScintillaCodeEditor editor)
        {
            if (editor == null || editor.IsDisposed) return new List<IToken>();
            var text = editor.Text;
            var useSemicolons = Preferences.Current.UseSemicolonsAsSeparators;
            var showColors = Preferences.Current.ShowColorDecorators;
            var (tokens, spans) = ComputeHighlight(text, useSemicolons, showColors);
            if (tokens == null)
            {
                if (editor.IsHandleCreated)
                    editor.BeginInvoke((MethodInvoker)(() => { if (!editor.IsDisposed) editor.ApplyDaxSpans(null); }));
                return new List<IToken>();
            }

            ApplySpansOnUiThread(editor, text, useSemicolons, spans, isStale: null);
            return tokens;
        }

        internal static Task<List<IToken>> SyntaxHighlightAsync(
            ScintillaCodeEditor editor,
            string text,
            bool useSemicolons,
            bool showColors,
            Func<bool> isStale)
        {
            return Task.Run(() =>
            {
                if (isStale != null && isStale()) return null;
                var (tokens, spans) = ComputeHighlight(text, useSemicolons, showColors);
                if (isStale != null && isStale()) return null;

                if (tokens == null)
                {
                    if (!editor.IsDisposed && editor.IsHandleCreated)
                        editor.BeginInvoke((MethodInvoker)(() =>
                        {
                            if (!editor.IsDisposed && (isStale == null || !isStale()))
                                editor.ApplyDaxSpans(null);
                        }));
                    return new List<IToken>();
                }

                ApplySpansOnUiThread(editor, text, useSemicolons, spans, isStale);
                return tokens;
            });
        }

        private static (List<IToken> Tokens, List<DaxStyleSpan> Spans) ComputeHighlight(string text, bool useSemicolons, bool showColors)
        {
            if (string.IsNullOrEmpty(text))
                return (new List<IToken>(), new List<DaxStyleSpan>());

            List<IToken> tokens;
            try
            {
                var lexer = new DAXLexer(new DAXCharStream(text, useSemicolons));
                lexer.RemoveErrorListeners();
                tokens = lexer.GetAllTokens().ToList();
            }
            catch
            {
                return (null, null);
            }

            var spans = new List<DaxStyleSpan>(tokens.Count / 2 + 1);

            foreach (var tok in tokens)
            {
                if (tok.Type == DAXLexer.Eof) break;

                byte style = 0;
                var isColorCandidate = false;
                if (tok.Channel == DAXLexer.KEYWORD_CHANNEL) style = ScintillaCodeEditor.DaxStyleKeyword;
                else if (tok.Channel == DAXLexer.COMMENTS_CHANNEL) style = ScintillaCodeEditor.DaxStyleComment;
                else
                {
                    switch (tok.Type)
                    {
                        case DAXLexer.STRING_LITERAL when showColors:
                            isColorCandidate = true;
                            break;
                        case DAXLexer.INTEGER_LITERAL:
                        case DAXLexer.REAL_LITERAL:
                        case DAXLexer.STRING_LITERAL:
                            style = ScintillaCodeEditor.DaxStyleLiteral;
                            break;
                        case DAXLexer.OPEN_PARENS:
                        case DAXLexer.CLOSE_PARENS:
                            style = ScintillaCodeEditor.DaxStyleParens;
                            break;
                    }
                }

                var startIdx = tok.StartIndex;
                var stopIdx = tok.StopIndex;
                if (startIdx < 0 || stopIdx < startIdx || stopIdx >= text.Length) continue;

                if (isColorCandidate)
                {
                    var next = startIdx;
                    foreach (var (start, length) in ColorLiterals.Find(text, startIdx, stopIdx + 1 - startIdx))
                    {
                        if (start > next)
                            spans.Add(new DaxStyleSpan(next, start - next, ScintillaCodeEditor.DaxStyleLiteral));
                        var hex = text.Substring(start, length);
                        if (ColorLiterals.TryParse(hex, out var color))
                            spans.Add(new DaxStyleSpan(start, length, color));
                        else
                            spans.Add(new DaxStyleSpan(start, length, ScintillaCodeEditor.DaxStyleLiteral));
                        next = start + length;
                    }
                    if (next <= stopIdx)
                        spans.Add(new DaxStyleSpan(next, stopIdx + 1 - next, ScintillaCodeEditor.DaxStyleLiteral));
                }
                else if (style != 0)
                {
                    spans.Add(new DaxStyleSpan(startIdx, stopIdx + 1 - startIdx, style));
                }
            }

            return (tokens, spans);
        }

        private static void ApplySpansOnUiThread(
            ScintillaCodeEditor editor,
            string text,
            bool useSemicolons,
            List<DaxStyleSpan> spans,
            Func<bool> isStale)
        {
            if (editor.IsDisposed || !editor.IsHandleCreated) return;
            editor.BeginInvoke((MethodInvoker)(() =>
            {
                if (editor.IsDisposed) return;
                if (isStale != null && isStale()) return;
                if (editor.TextLength != text.Length || Preferences.Current.UseSemicolonsAsSeparators != useSemicolons) return;
                if (!string.Equals(editor.Text, text, StringComparison.Ordinal)) return;

                editor.ApplyDaxSpans(spans);
            }));
        }

        public static Brush FromHex(string hex)
        {
            return new SolidBrush(ColorTranslator.FromHtml(hex));
        }

        /// <summary>
        /// Extracts a DAX bracketed reference such as <c>[Measure]</c>, <c>Table[Measure]</c>, or
        /// <c>'Table Name'[Measure]</c> at <paramref name="position"/>, returning false if the position
        /// is not on a bracketed reference or lies inside a comment or string literal.
        /// </summary>
        public static bool TryGetBracketReferenceAt(string text, int position, out string tableName, out string objectName)
        {
            tableName = null;
            objectName = null;
            if (string.IsNullOrEmpty(text) || position < 0 || position > text.Length) return false;

            // Clicking the right half of ']' at EOF yields position == text.Length
            if (position == text.Length)
            {
                if (text[text.Length - 1] == ']')
                    return TryGetBracketReferenceAtCore(text, text.Length - 1, out tableName, out objectName);
                return false;
            }

            if (TryGetBracketReferenceAtCore(text, position, out tableName, out objectName))
                return true;

            // Clicking the right half of ']' before ',', ')', whitespace, or EOL maps to the char after ']'
            if (position > 0 && text[position - 1] == ']')
                return TryGetBracketReferenceAtCore(text, position - 1, out tableName, out objectName);

            return false;
        }

        private static bool TryGetBracketReferenceAtCore(string text, int position, out string tableName, out string objectName)
        {
            tableName = null;
            objectName = null;
            if (string.IsNullOrEmpty(text) || position < 0 || position >= text.Length) return false;

            // Check if position is inside a comment or string literal using DAXCaretContext.
            var ctx = DaxCaretContext.Analyze(text, position + 1, Preferences.Current.UseSemicolonsAsSeparators);
            if (ctx.InCommentOrString) return false;

            int openBracket = -1;
            int closeBracket = -1;

            // Case 1: Position is inside or directly on [...]
            var scan = position;
            if (text[scan] == '[')
            {
                openBracket = scan;
            }
            else
            {
                // Walk backward on the current line to see if we're inside [...]
                var i = scan;
                if (text[i] == ']') i--;
                while (i >= 0 && text[i] != '\r' && text[i] != '\n')
                {
                    if (text[i] == '[')
                    {
                        openBracket = i;
                        break;
                    }
                    if (text[i] == ']')
                    {
                        // Escaped ']]' inside a bracketed name
                        if (i > 0 && text[i - 1] == ']') { i -= 2; continue; }
                        break;
                    }
                    i--;
                }
            }

            // Case 2: Position is on the table qualifier right before [...], e.g. 'My-Table.1'[Measure] or Table[Measure]
            if (openBracket < 0)
            {
                // First check if we're inside or on a single-quoted table name immediately followed by '['
                var i = position;
                var inQuoted = false;
                // Walk backward on the same line to see if there's an unclosed single quote before position
                var back = position;
                var quoteCount = 0;
                while (back >= 0 && text[back] != '\r' && text[back] != '\n')
                {
                    if (text[back] == '\'') quoteCount++;
                    back--;
                }
                if (quoteCount % 2 == 1 || text[position] == '\'')
                    inQuoted = true;

                if (inQuoted)
                {
                    var j = text[position] == '\'' ? position + 1 : position;
                    while (j < text.Length && text[j] != '\r' && text[j] != '\n')
                    {
                        if (text[j] == '\'')
                        {
                            if (j + 1 < text.Length && text[j + 1] == '\'') { j += 2; continue; }
                            if (j + 1 < text.Length && text[j + 1] == '[')
                                openBracket = j + 1;
                            break;
                        }
                        j++;
                    }
                }

                if (openBracket < 0)
                {
                    while (i < text.Length && text[i] != '\r' && text[i] != '\n' && text[i] != '[')
                    {
                        var ch = text[i];
                        if (ch == '\'' || char.IsLetterOrDigit(ch) || ch == '_' || ch == ' ')
                            i++;
                        else
                            break;
                    }
                    if (i < text.Length && text[i] == '[')
                        openBracket = i;
                }
            }

            if (openBracket < 0) return false;

            // Find matching closing ']' (handling DAX ']]' escape)
            var nameBuilder = new StringBuilder();
            for (var i = openBracket + 1; i < text.Length; i++)
            {
                var ch = text[i];
                if (ch == '\r' || ch == '\n') return false;
                if (ch == ']')
                {
                    if (i + 1 < text.Length && text[i + 1] == ']')
                    {
                        nameBuilder.Append(']');
                        i++;
                        continue;
                    }
                    closeBracket = i;
                    break;
                }
                nameBuilder.Append(ch);
            }

            if (closeBracket < 0 || nameBuilder.Length == 0) return false;

            // Parse optional table qualifier immediately preceding '['
            var qualEnd = openBracket - 1;
            var qualStart = openBracket;
            if (qualEnd >= 0 && text[qualEnd] == '\'')
            {
                var tb = new StringBuilder();
                var i = qualEnd - 1;
                var foundStart = false;
                while (i >= 0 && text[i] != '\r' && text[i] != '\n')
                {
                    if (text[i] == '\'')
                    {
                        if (i > 0 && text[i - 1] == '\'')
                        {
                            tb.Insert(0, '\'');
                            i -= 2;
                            continue;
                        }
                        qualStart = i;
                        foundStart = true;
                        break;
                    }
                    tb.Insert(0, text[i]);
                    i--;
                }
                if (foundStart && tb.Length > 0)
                    tableName = tb.ToString();
            }
            else if (qualEnd >= 0 && (char.IsLetterOrDigit(text[qualEnd]) || text[qualEnd] == '_'))
            {
                var i = qualEnd;
                while (i >= 0 && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i--;
                qualStart = i + 1;
                tableName = text.Substring(qualStart, qualEnd - qualStart + 1);
            }

            // Ensure the clicked position actually lies within [qualStart .. closeBracket]
            if (position < qualStart || position > closeBracket) return false;

            objectName = nameBuilder.ToString();
            return true;
        }
    }
}
