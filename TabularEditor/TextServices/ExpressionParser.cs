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
    }
}
