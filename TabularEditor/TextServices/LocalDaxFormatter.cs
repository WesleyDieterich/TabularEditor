using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Antlr4.Runtime;

namespace TabularEditor.TextServices
{
    /// <summary>
    /// 100% offline, instant DAX formatter powered by the built-in ANTLR DAXLexer.
    /// Formats expressions and DAX queries without any network calls.
    /// </summary>
    internal static class LocalDaxFormatter
    {
        private const string IndentUnit = "    ";

        private static readonly HashSet<string> BlockFunctions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CALCULATE", "CALCULATETABLE", "SWITCH", "IF", "SUMMARIZECOLUMNS", "SUMMARIZE",
            "ADDCOLUMNS", "SELECTCOLUMNS", "FILTER", "GENERATE", "GENERATEALL", "GROUPBY",
            "TREATAS", "DATATABLE", "UNION", "INTERSECT", "EXCEPT", "CROSSJOIN",
            "TOPN", "WINDOW", "INDEX", "OFFSET", "RANK", "ROW", "COALESCE"
        };

        private static readonly HashSet<string> BinaryOperators = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "=", "==", "<>", "!=", "<", "<=", ">", ">=", "+", "-", "*", "/", "&", "&&", "||", "^", "=>", "IN"
        };

        private static readonly HashSet<string> WordOperators = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "IN", "AND", "OR", "NOT"
        };

        private static readonly HashSet<string> QueryTopClauses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "DEFINE", "EVALUATE", "ORDER", "START"
        };

        private static readonly HashSet<string> DefineItemKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MEASURE", "COLUMN", "TABLE", "FUNCTION", "MPARAMETER"
        };

        private static readonly HashSet<string> ExtraKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "DEFINE", "MEASURE", "COLUMN", "TABLE", "FUNCTION", "MPARAMETER",
            "EVALUATE", "ORDER", "BY", "START", "AT", "VAR", "RETURN",
            "ASC", "DESC", "IN", "NOT", "AND", "OR", "TRUE", "FALSE"
        };

        private sealed class Tok
        {
            public IToken Raw;
            public string Text;
            public bool IsComment;
            public bool IsLineComment;
            public bool IsKeyword;
            public bool IsFunctionName;
            public int Line;
            public int MatchingClose = -1;
            public int MatchingOpen = -1;
            public bool IsMultilineGroup;
        }

        public static string Format(
            string dax,
            bool useSemicolonsAsSeparators = false,
            bool shortFormat = false,
            bool skipSpaceAfterFunctionName = false)
        {
            if (string.IsNullOrWhiteSpace(dax)) return dax ?? string.Empty;

            List<IToken> rawTokens;
            try
            {
                var lexer = new DAXLexer(new DAXCharStream(dax, useSemicolonsAsSeparators));
                lexer.RemoveErrorListeners();
                rawTokens = lexer.GetAllTokens().ToList();
            }
            catch
            {
                return dax;
            }

            var tokens = BuildTokenList(dax, rawTokens, useSemicolonsAsSeparators);
            if (tokens.Count == 0) return dax;

            MatchDelimiters(tokens);
            ClassifyMultilineGroups(tokens, shortFormat, skipSpaceAfterFunctionName);

            return Emit(tokens, useSemicolonsAsSeparators, shortFormat, skipSpaceAfterFunctionName);
        }

        private static List<Tok> BuildTokenList(string source, List<IToken> rawTokens, bool useSemicolons)
        {
            var functions = DaxFunctionCatalog.Functions.Value;
            var list = new List<Tok>(rawTokens.Count);

            foreach (var raw in rawTokens)
            {
                if (raw.Type == DAXLexer.Eof) break;
                if (raw.StartIndex < 0 || raw.StopIndex < raw.StartIndex || raw.StopIndex >= source.Length) continue;
                var text = source.Substring(raw.StartIndex, raw.StopIndex - raw.StartIndex + 1);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var isComment = raw.Channel == DAXLexer.COMMENTS_CHANNEL;
                var isLineComment = isComment && (text.StartsWith("//") || text.StartsWith("--"));
                var isKeyword = !isComment && (raw.Channel == DAXLexer.KEYWORD_CHANNEL || ExtraKeywords.Contains(text));

                // Normalize comma/semicolon separator to match preference
                if (!isComment && raw.Type == DAXLexer.COMMA)
                    text = useSemicolons ? ";" : ",";

                list.Add(new Tok
                {
                    Raw = raw,
                    Text = isKeyword ? text.ToUpperInvariant() : text,
                    IsComment = isComment,
                    IsLineComment = isLineComment,
                    IsKeyword = isKeyword,
                    Line = raw.Line
                });
            }

            // Mark function names (identifier immediately followed by '(')
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].IsComment) continue;
                var next = NextCodeIndex(list, i + 1);
                if (next >= 0 && list[next].Text == "(")
                {
                    var t = list[i].Text;
                    if (functions.ContainsKey(t) || IsIdentifierLike(t))
                    {
                        list[i].IsFunctionName = true;
                        if (functions.ContainsKey(t))
                            list[i].Text = t.ToUpperInvariant();
                    }
                }
            }

            return list;
        }

        private static bool IsIdentifierLike(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var first = text[0];
            if (!(char.IsLetter(first) || first == '_')) return false;
            for (var i = 1; i < text.Length; i++)
            {
                var c = text[i];
                if (!(char.IsLetterOrDigit(c) || c == '_' || c == '.')) return false;
            }
            return true;
        }

        private static int NextCodeIndex(List<Tok> tokens, int start)
        {
            for (var i = start; i < tokens.Count; i++)
                if (!tokens[i].IsComment) return i;
            return -1;
        }

        private static int PrevCodeIndex(List<Tok> tokens, int start)
        {
            for (var i = start; i >= 0; i--)
                if (!tokens[i].IsComment) return i;
            return -1;
        }

        private static void MatchDelimiters(List<Tok> tokens)
        {
            var stack = new Stack<int>();
            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].IsComment) continue;
                var text = tokens[i].Text;
                if (text == "(" || text == "{")
                {
                    stack.Push(i);
                }
                else if ((text == ")" || text == "}") && stack.Count > 0)
                {
                    var openIdx = stack.Peek();
                    var expected = tokens[openIdx].Text == "(" ? ")" : "}";
                    if (text == expected)
                    {
                        stack.Pop();
                        tokens[openIdx].MatchingClose = i;
                        tokens[i].MatchingOpen = openIdx;
                    }
                }
            }
        }

        private static void ClassifyMultilineGroups(List<Tok> tokens, bool shortFormat, bool skipSpaceAfterFunctionName)
        {
            var maxInline = shortFormat ? 40 : 80;

            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].MatchingClose < 0) continue;
                var closeIdx = tokens[i].MatchingClose;
                var isBrace = tokens[i].Text == "{";

                var hasComment = false;
                var hasVarOrReturn = false;
                var hasNestedCall = false;
                var topLevelCommas = 0;
                var depth = 0;
                var approxLen = 2;

                for (var j = i + 1; j < closeIdx; j++)
                {
                    var tok = tokens[j];
                    if (tok.IsComment) { hasComment = true; break; }
                    if (tok.IsKeyword && (tok.Text == "VAR" || tok.Text == "RETURN"))
                        hasVarOrReturn = true;
                    if (tok.Text == "(" || tok.Text == "{")
                    {
                        depth++;
                        hasNestedCall = true;
                    }
                    else if (tok.Text == ")" || tok.Text == "}")
                    {
                        depth--;
                    }
                    else if (depth == 0 && (tok.Text == "," || tok.Text == ";"))
                    {
                        topLevelCommas++;
                    }
                    approxLen += tok.Text.Length + 1;
                }

                var prevIdx = PrevCodeIndex(tokens, i - 1);
                var funcName = prevIdx >= 0 && tokens[prevIdx].IsFunctionName ? tokens[prevIdx].Text : null;
                var isBlockFunc = funcName != null && BlockFunctions.Contains(funcName);

                var multiline =
                    hasComment ||
                    hasVarOrReturn ||
                    approxLen > maxInline ||
                    (!isBrace && isBlockFunc && topLevelCommas >= 1 && (hasNestedCall || approxLen > (shortFormat ? 24 : 45))) ||
                    (!isBrace && topLevelCommas >= 2 && hasNestedCall) ||
                    (isBrace && topLevelCommas >= 4 && approxLen > maxInline);

                tokens[i].IsMultilineGroup = multiline;
                tokens[closeIdx].IsMultilineGroup = multiline;
            }

            // Propagate: if an inner group is multiline, its enclosing paren group should also be multiline
            var stack = new Stack<int>();
            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].IsComment) continue;
                if (tokens[i].MatchingClose >= 0)
                {
                    stack.Push(i);
                }
                else if (tokens[i].MatchingOpen >= 0 && stack.Count > 0 && stack.Peek() == tokens[i].MatchingOpen)
                {
                    var openIdx = stack.Pop();
                    if (tokens[openIdx].IsMultilineGroup && stack.Count > 0)
                    {
                        foreach (var ancestor in stack)
                        {
                            if (tokens[ancestor].Text == "(")
                            {
                                tokens[ancestor].IsMultilineGroup = true;
                                tokens[tokens[ancestor].MatchingClose].IsMultilineGroup = true;
                            }
                        }
                    }
                }
            }
        }

        private static string Emit(List<Tok> tokens, bool useSemicolons, bool shortFormat, bool skipSpaceAfterFunctionName)
        {
            var sb = new StringBuilder(tokens.Count * 6);
            var indent = 0;
            var atLineStart = true;
            var inDefineBlock = false;
            var returnIndentStack = new Stack<int>();
            var groupMultilineStack = new Stack<bool>();
            Tok prevCode = null;
            Tok prevAny = null;

            void NewLine()
            {
                // Trim trailing spaces before newline
                while (sb.Length > 0 && sb[sb.Length - 1] == ' ')
                    sb.Length--;
                sb.AppendLine();
                atLineStart = true;
            }

            void WriteIndent()
            {
                if (!atLineStart) return;
                for (var k = 0; k < indent; k++) sb.Append(IndentUnit);
                atLineStart = false;
            }

            void EnsureSpace()
            {
                if (atLineStart || sb.Length == 0) return;
                var last = sb[sb.Length - 1];
                if (last != ' ' && last != '\n' && last != '\r')
                    sb.Append(' ');
            }

            for (var i = 0; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                var nextCodeIdx = NextCodeIndex(tokens, i + 1);
                var nextCode = nextCodeIdx >= 0 ? tokens[nextCodeIdx] : null;

                // Comments
                if (tok.IsComment)
                {
                    var sameLineAsPrev = prevAny != null && tok.Line == prevAny.Line && !atLineStart;
                    if (sameLineAsPrev)
                    {
                        EnsureSpace();
                        sb.Append(tok.Text.TrimEnd('\r', '\n'));
                        if (tok.IsLineComment) NewLine();
                    }
                    else
                    {
                        if (!atLineStart) NewLine();
                        WriteIndent();
                        sb.Append(tok.Text.TrimEnd('\r', '\n'));
                        NewLine();
                    }
                    prevAny = tok;
                    continue;
                }

                var text = tok.Text;

                // Query top-level clauses (DEFINE, EVALUATE, ORDER BY, START AT)
                if (tok.IsKeyword && groupMultilineStack.Count == 0 && QueryTopClauses.Contains(text))
                {
                    if (returnIndentStack.Count > 0)
                    {
                        indent = returnIndentStack.Pop();
                    }
                    if (text == "DEFINE")
                    {
                        inDefineBlock = true;
                        indent = 0;
                    }
                    else
                    {
                        inDefineBlock = false;
                        indent = 0;
                    }
                    if (!atLineStart) NewLine();
                    if (sb.Length > 0 && text == "EVALUATE") NewLine();
                    WriteIndent();
                    sb.Append(text);
                    if (text == "DEFINE" || text == "EVALUATE")
                    {
                        NewLine();
                        if (text == "DEFINE") indent = 1;
                    }
                    prevCode = tok;
                    prevAny = tok;
                    continue;
                }

                // DEFINE item declarations (MEASURE, COLUMN, TABLE, FUNCTION)
                if (tok.IsKeyword && inDefineBlock && groupMultilineStack.Count == 0 && DefineItemKeywords.Contains(text))
                {
                    if (returnIndentStack.Count > 0)
                    {
                        indent = returnIndentStack.Pop();
                    }
                    indent = 1;
                    if (!atLineStart) NewLine();
                    WriteIndent();
                    sb.Append(text);
                    prevCode = tok;
                    prevAny = tok;
                    continue;
                }

                // VAR keyword
                if (tok.IsKeyword && text == "VAR")
                {
                    if (returnIndentStack.Count > 0 && groupMultilineStack.Count == 0 && !inDefineBlock)
                    {
                        // Nested VAR inside a RETURN stays indented
                    }
                    if (!atLineStart) NewLine();
                    WriteIndent();
                    sb.Append("VAR");
                    prevCode = tok;
                    prevAny = tok;
                    continue;
                }

                // RETURN keyword
                if (tok.IsKeyword && text == "RETURN")
                {
                    if (!atLineStart) NewLine();
                    WriteIndent();
                    sb.Append("RETURN");
                    NewLine();
                    returnIndentStack.Push(indent);
                    indent++;
                    prevCode = tok;
                    prevAny = tok;
                    continue;
                }

                // Opening paren / brace
                if (text == "(" || text == "{")
                {
                    var isFuncCall = prevCode != null && prevCode.IsFunctionName;
                    if (isFuncCall)
                    {
                        if (!skipSpaceAfterFunctionName) EnsureSpace();
                    }
                    else if (prevCode != null && prevCode.Text != "(" && prevCode.Text != "{" && !IsUnaryPrefix(prevCode, tokens, i - 1))
                    {
                        EnsureSpace();
                    }

                    WriteIndent();
                    sb.Append(text);
                    groupMultilineStack.Push(tok.IsMultilineGroup);

                    if (tok.IsMultilineGroup)
                    {
                        indent++;
                        NewLine();
                    }
                    else if (text == "(" && !skipSpaceAfterFunctionName && nextCode != null && nextCode.Text != ")")
                    {
                        sb.Append(' ');
                    }
                    else if (text == "{" && nextCode != null && nextCode.Text != "}")
                    {
                        sb.Append(' ');
                    }

                    prevCode = tok;
                    prevAny = tok;
                    continue;
                }

                // Closing paren / brace
                if (text == ")" || text == "}")
                {
                    var wasMultiline = groupMultilineStack.Count > 0 && groupMultilineStack.Pop();
                    // Close any RETURN indent opened inside this group
                    if (wasMultiline)
                    {
                        if (returnIndentStack.Count > 0 && returnIndentStack.Peek() >= indent - 1)
                            indent = returnIndentStack.Pop();
                        indent = Math.Max(0, indent - 1);
                        if (!atLineStart) NewLine();
                        WriteIndent();
                        sb.Append(text);
                    }
                    else
                    {
                        if (text == ")" && !skipSpaceAfterFunctionName && prevCode != null && prevCode.Text != "(")
                            EnsureSpace();
                        else if (text == "}" && prevCode != null && prevCode.Text != "{")
                            EnsureSpace();
                        WriteIndent();
                        sb.Append(text);
                    }

                    prevCode = tok;
                    prevAny = tok;
                    continue;
                }

                // Comma / Semicolon argument separator
                if (text == "," || text == ";")
                {
                    WriteIndent();
                    sb.Append(text);
                    var inMultiline = groupMultilineStack.Count > 0 && groupMultilineStack.Peek();
                    if (inMultiline)
                    {
                        // If a trailing line comment follows on the same source line, let it attach before breaking
                        var hasTrailingLineComment = i + 1 < tokens.Count && tokens[i + 1].IsLineComment && tokens[i + 1].Line == tok.Line;
                        if (!hasTrailingLineComment) NewLine();
                    }
                    else
                    {
                        sb.Append(' ');
                    }

                    prevCode = tok;
                    prevAny = tok;
                    continue;
                }

                // Unary + or -
                if ((text == "-" || text == "+") && IsUnaryContext(prevCode))
                {
                    if (prevCode != null && prevCode.Text != "(" && prevCode.Text != "{")
                        EnsureSpace();
                    WriteIndent();
                    sb.Append(text);
                    prevCode = tok;
                    prevAny = tok;
                    continue;
                }

                // Binary operators
                if (BinaryOperators.Contains(text) || (tok.IsKeyword && WordOperators.Contains(text)))
                {
                    if (text == "NOT")
                    {
                        if (prevCode != null && prevCode.Text != "(" && prevCode.Text != "{")
                            EnsureSpace();
                        WriteIndent();
                        sb.Append("NOT");
                    }
                    else
                    {
                        EnsureSpace();
                        WriteIndent();
                        sb.Append(text);
                        if (text == "&&" || text == "||")
                        {
                            var inMultiline = groupMultilineStack.Count > 0 && groupMultilineStack.Peek();
                            if (inMultiline && shortFormat)
                                NewLine();
                            else
                                sb.Append(' ');
                        }
                        else
                        {
                            sb.Append(' ');
                        }
                    }
                    prevCode = tok;
                    prevAny = tok;
                    continue;
                }

                // Regular tokens: table/column refs, identifiers, literals, keywords
                var attachToPrev =
                    prevCode != null && (
                        // 'Table'[Col] or Table[Col]
                        (text.StartsWith("[") && (prevCode.Text.StartsWith("'") || IsIdentifierLike(prevCode.Text)) && !prevCode.IsKeyword) ||
                        // Unary sign right before operand: -1, - [X]
                        ((prevCode.Text == "-" || prevCode.Text == "+") && IsUnaryPrefix(prevCode, tokens, PrevCodeIndex(tokens, i - 1))) ||
                        // Immediately after '(' or '{'
                        prevCode.Text == "(" || prevCode.Text == "{"
                    );

                if (!attachToPrev && prevCode != null)
                    EnsureSpace();

                WriteIndent();
                sb.Append(text);
                prevCode = tok;
                prevAny = tok;
            }

            return sb.ToString().TrimEnd('\r', '\n', ' ');
        }

        private static bool IsUnaryContext(Tok prevCode)
        {
            if (prevCode == null) return true;
            var t = prevCode.Text;
            return t == "(" || t == "{" || t == "," || t == ";" ||
                   BinaryOperators.Contains(t) ||
                   (prevCode.IsKeyword && (t == "RETURN" || t == "NOT" || t == "AND" || t == "OR" || t == "IN"));
        }

        private static bool IsUnaryPrefix(Tok opTok, List<Tok> tokens, int opIndex)
        {
            if (opTok == null || opIndex < 0) return false;
            if (opTok.Text != "-" && opTok.Text != "+") return false;
            var beforeIdx = PrevCodeIndex(tokens, opIndex - 1);
            var before = beforeIdx >= 0 ? tokens[beforeIdx] : null;
            return IsUnaryContext(before);
        }
    }
}
