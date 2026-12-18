using System;
using System.Collections.Generic;
using System.Linq;

namespace TabularEditor.TextServices
{
    internal sealed class DaxCaretContext
    {
        private static readonly char[] LineBreaks = { '\r', '\n', '\u0085', '\u2028', '\u2029' };

        public int Start { get; private set; }
        public int End { get; private set; }
        public string Prefix { get; private set; } = "";
        public char ReferenceDelimiter { get; private set; }
        public string TableName { get; private set; }
        public bool InCommentOrString { get; private set; }
        public (char Delimiter, int Position)? OpenGroup { get; private set; }
        public IEnumerable<(string Name, int Argument)> Calls { get; private set; }

        public static DaxCaretContext Analyze(string text, int caret, bool useSemicolons)
        {
            var context = new DaxCaretContext { Start = caret, End = caret };
            var groups = new Stack<(char Delimiter, int Position, string Function, int Argument)>();
            var separator = useSemicolons ? ';' : ',';
            string identifier = null;
            string table = null;
            for (var i = 0; i < caret;)
            {
                var start = i;
                var c = text[i++];
                if (char.IsWhiteSpace(c)) continue;

                if (IsIdentifier(c))
                {
                    while (i < caret && IsIdentifier(text[i])) i++;
                    identifier = text.Substring(start, i - start);
                    table = identifier;
                    if (i == caret)
                    {
                        context.Start = start;
                        context.End = i;
                        while (context.End < text.Length && IsIdentifier(text[context.End])) context.End++;
                        context.Prefix = identifier;
                    }
                    continue;
                }

                var next = i < text.Length ? text[i] : '\0';
                if ((c == '/' && (next == '*' || next == '/')) || (c == '-' && next == '-'))
                {
                    var end = next == '*' ? ReadBlockComment(text, i + 1) : text.IndexOfAny(LineBreaks, i + 1);
                    if (end < 0 || caret < end || (next != '*' && caret == end))
                    {
                        context.InCommentOrString = true;
                        break;
                    }
                    i = end;
                    continue;
                }

                if (c == '\'' || c == '[' || c == '"')
                {
                    var closing = c == '[' ? ']' : c;
                    var end = ReadDelimited(text, i, closing);
                    if (end < 0 || caret < end)
                    {
                        if (c == '"') context.InCommentOrString = true;
                        else
                        {
                            context.ReferenceDelimiter = c;
                            context.TableName = c == '[' ? table : null;
                            context.Start = start;
                            context.End = end < 0 ? caret : end;
                            context.Prefix = Decode(text.Substring(i, caret - i), closing);
                        }
                        break;
                    }
                    table = c == '\'' ? Decode(text.Substring(i, end - i - 1), closing) : null;
                    identifier = null;
                    i = end;
                    continue;
                }

                if (c == '(' || c == '{') groups.Push((c, start, c == '(' ? identifier : null, 0));
                else if (groups.Count > 0)
                {
                    if ((c == ')' && groups.Peek().Delimiter == '(') || (c == '}' && groups.Peek().Delimiter == '{'))
                        groups.Pop();
                    else if (c == separator && groups.Peek().Delimiter == '(')
                    {
                        var group = groups.Pop();
                        groups.Push((group.Delimiter, group.Position, group.Function, group.Argument + 1));
                    }
                }
                identifier = null;
                table = null;
            }

            if (groups.Count > 0)
            {
                var group = groups.Peek();
                context.OpenGroup = (group.Delimiter, group.Position);
            }
            context.Calls = groups.Where(group => group.Function != null).Select(group => (group.Function, group.Argument));
            return context;
        }

        private static bool IsIdentifier(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.';

        private static string Decode(string text, char closing) =>
            text.Replace(new string(closing, 2), closing.ToString());

        private static int ReadDelimited(string text, int position, char closing)
        {
            for (var i = position; i < text.Length; i++)
            {
                if (closing != '"' && Array.IndexOf(LineBreaks, text[i]) >= 0) break;
                if (text[i] != closing) continue;
                if (i + 1 == text.Length || text[i + 1] != closing) return i + 1;
                i++;
            }
            return -1;
        }

        private static int ReadBlockComment(string text, int position)
        {
            var depth = 1;
            for (var i = position; i + 1 < text.Length; i++)
            {
                if (text[i] == '/' && text[i + 1] == '*')
                {
                    depth++;
                    i++;
                }
                else if (text[i] == '*' && text[i + 1] == '/')
                {
                    if (--depth == 0) return i + 2;
                    i++;
                }
            }
            return -1;
        }
    }

    internal enum DaxHoverTargetKind
    {
        None,
        FunctionCall,
        QualifiedMember,
        UnqualifiedMember,
        Table,
        Identifier
    }

    internal sealed class DaxHoverTarget
    {
        public DaxHoverTargetKind Kind { get; }
        public string TableName { get; }
        public string Name { get; }

        public DaxHoverTarget(DaxHoverTargetKind kind, string tableName, string name)
        {
            Kind = kind;
            TableName = tableName;
            Name = name ?? string.Empty;
        }
    }

    internal sealed class DaxLocalSymbols
    {
        public List<string> Variables { get; } = new List<string>();
        public List<(string TableName, string MeasureName)> QueryMeasures { get; } = new List<(string, string)>();
        public List<(string TableName, string ColumnName)> QueryColumns { get; } = new List<(string, string)>();
        public List<string> QueryTables { get; } = new List<string>();
        public List<string> QueryFunctions { get; } = new List<string>();

        private static readonly char[] LineBreaks = { '\r', '\n', '\u0085', '\u2028', '\u2029' };

        public static DaxLocalSymbols Extract(string text, int caret, bool includeQueryDefinitions)
        {
            var symbols = new DaxLocalSymbols();
            if (string.IsNullOrEmpty(text) || caret <= 0) return symbols;

            var limit = Math.Min(caret, text.Length);
            var tokens = Tokenize(text, limit);

            var varSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var measSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var colSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tblSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fnSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                if (tok.Kind != TokenKind.Identifier) continue;

                // VAR <name> =
                if (string.Equals(tok.Value, "VAR", StringComparison.OrdinalIgnoreCase) &&
                    i + 2 < tokens.Count &&
                    tokens[i + 1].Kind == TokenKind.Identifier &&
                    tokens[i + 2].Kind == TokenKind.Symbol && tokens[i + 2].Value == "=")
                {
                    var varName = tokens[i + 1].Value;
                    if (varSeen.Add(varName))
                        symbols.Variables.Add(varName);
                    continue;
                }

                if (!includeQueryDefinitions) continue;

                // MEASURE 'Table'[Name] =  OR  MEASURE Table[Name] =
                if (string.Equals(tok.Value, "MEASURE", StringComparison.OrdinalIgnoreCase) &&
                    i + 3 < tokens.Count &&
                    (tokens[i + 1].Kind == TokenKind.SingleQuoted || tokens[i + 1].Kind == TokenKind.Identifier) &&
                    tokens[i + 2].Kind == TokenKind.Bracketed &&
                    tokens[i + 3].Kind == TokenKind.Symbol && tokens[i + 3].Value == "=")
                {
                    var tbl = tokens[i + 1].Value;
                    var name = tokens[i + 2].Value;
                    if (measSeen.Add(tbl + "|" + name))
                        symbols.QueryMeasures.Add((tbl, name));
                    continue;
                }

                // COLUMN 'Table'[Name] =  OR  COLUMN Table[Name] =
                if (string.Equals(tok.Value, "COLUMN", StringComparison.OrdinalIgnoreCase) &&
                    i + 3 < tokens.Count &&
                    (tokens[i + 1].Kind == TokenKind.SingleQuoted || tokens[i + 1].Kind == TokenKind.Identifier) &&
                    tokens[i + 2].Kind == TokenKind.Bracketed &&
                    tokens[i + 3].Kind == TokenKind.Symbol && tokens[i + 3].Value == "=")
                {
                    var tbl = tokens[i + 1].Value;
                    var name = tokens[i + 2].Value;
                    if (colSeen.Add(tbl + "|" + name))
                        symbols.QueryColumns.Add((tbl, name));
                    continue;
                }

                // TABLE Name =  OR  TABLE 'Name' =
                if (string.Equals(tok.Value, "TABLE", StringComparison.OrdinalIgnoreCase) &&
                    i + 2 < tokens.Count &&
                    (tokens[i + 1].Kind == TokenKind.SingleQuoted || tokens[i + 1].Kind == TokenKind.Identifier) &&
                    tokens[i + 2].Kind == TokenKind.Symbol && tokens[i + 2].Value == "=")
                {
                    var tbl = tokens[i + 1].Value;
                    if (tblSeen.Add(tbl))
                        symbols.QueryTables.Add(tbl);
                    continue;
                }

                // FUNCTION Name =
                if (string.Equals(tok.Value, "FUNCTION", StringComparison.OrdinalIgnoreCase) &&
                    i + 2 < tokens.Count &&
                    tokens[i + 1].Kind == TokenKind.Identifier &&
                    tokens[i + 2].Kind == TokenKind.Symbol && tokens[i + 2].Value == "=")
                {
                    var fn = tokens[i + 1].Value;
                    if (fnSeen.Add(fn))
                        symbols.QueryFunctions.Add(fn);
                }
            }

            return symbols;
        }

        public static DaxHoverTarget ResolveHoverTarget(string text, int position)
        {
            if (string.IsNullOrEmpty(text) || position < 0 || position >= text.Length)
                return null;

            var tokens = Tokenize(text, text.Length);
            for (var i = 0; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                if (position < tok.Start || position >= tok.End) continue;

                if (tok.Kind == TokenKind.Bracketed)
                {
                    // Check if immediately preceded by a table token ('Table'[Col] or Table[Col])
                    if (i > 0 &&
                        (tokens[i - 1].Kind == TokenKind.SingleQuoted || tokens[i - 1].Kind == TokenKind.Identifier) &&
                        IsOnlyWhitespaceBetween(text, tokens[i - 1].End, tok.Start))
                    {
                        return new DaxHoverTarget(DaxHoverTargetKind.QualifiedMember, tokens[i - 1].Value, tok.Value);
                    }
                    return new DaxHoverTarget(DaxHoverTargetKind.UnqualifiedMember, null, tok.Value);
                }

                if (tok.Kind == TokenKind.SingleQuoted)
                    return new DaxHoverTarget(DaxHoverTargetKind.Table, tok.Value, tok.Value);

                if (tok.Kind == TokenKind.Identifier)
                {
                    if (i + 1 < tokens.Count && tokens[i + 1].Kind == TokenKind.Symbol && tokens[i + 1].Value == "(")
                        return new DaxHoverTarget(DaxHoverTargetKind.FunctionCall, null, tok.Value);
                    return new DaxHoverTarget(DaxHoverTargetKind.Identifier, null, tok.Value);
                }

                return null;
            }

            return null;
        }

        private static bool IsOnlyWhitespaceBetween(string text, int start, int end)
        {
            for (var i = start; i < end; i++)
            {
                if (!char.IsWhiteSpace(text[i])) return false;
            }
            return true;
        }

        private enum TokenKind { Identifier, SingleQuoted, Bracketed, Symbol }

        private struct Token
        {
            public TokenKind Kind;
            public string Value;
            public int Start;
            public int End;
        }

        private static List<Token> Tokenize(string text, int limit)
        {
            var tokens = new List<Token>();
            for (var i = 0; i < limit;)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }

                var next = i + 1 < text.Length ? text[i + 1] : '\0';
                // Line comment // or --
                if ((c == '/' && next == '/') || (c == '-' && next == '-'))
                {
                    var nl = text.IndexOfAny(LineBreaks, i + 2);
                    i = nl < 0 ? limit : nl + 1;
                    continue;
                }
                // Block comment /* ... */
                if (c == '/' && next == '*')
                {
                    var depth = 1;
                    i += 2;
                    while (i + 1 < text.Length && depth > 0)
                    {
                        if (text[i] == '/' && text[i + 1] == '*') { depth++; i += 2; }
                        else if (text[i] == '*' && text[i + 1] == '/') { depth--; i += 2; }
                        else i++;
                    }
                    if (depth > 0) break;
                    continue;
                }
                // Double-quoted string literal
                if (c == '"')
                {
                    i++;
                    while (i < text.Length)
                    {
                        if (text[i] == '"')
                        {
                            if (i + 1 < text.Length && text[i + 1] == '"') { i += 2; continue; }
                            i++;
                            break;
                        }
                        i++;
                    }
                    continue;
                }
                // Single-quoted table name
                if (c == '\'')
                {
                    var start = i++;
                    var contentStart = i;
                    var closed = false;
                    while (i < text.Length)
                    {
                        if (Array.IndexOf(LineBreaks, text[i]) >= 0) break;
                        if (text[i] == '\'')
                        {
                            if (i + 1 < text.Length && text[i + 1] == '\'') { i += 2; continue; }
                            var val = text.Substring(contentStart, i - contentStart).Replace("''", "'");
                            i++;
                            tokens.Add(new Token { Kind = TokenKind.SingleQuoted, Value = val, Start = start, End = i });
                            closed = true;
                            break;
                        }
                        i++;
                    }
                    if (!closed) break;
                    continue;
                }
                // Bracketed column/measure name
                if (c == '[')
                {
                    var start = i++;
                    var contentStart = i;
                    var closed = false;
                    while (i < text.Length)
                    {
                        if (Array.IndexOf(LineBreaks, text[i]) >= 0) break;
                        if (text[i] == ']')
                        {
                            if (i + 1 < text.Length && text[i + 1] == ']') { i += 2; continue; }
                            var val = text.Substring(contentStart, i - contentStart).Replace("]]", "]");
                            i++;
                            tokens.Add(new Token { Kind = TokenKind.Bracketed, Value = val, Start = start, End = i });
                            closed = true;
                            break;
                        }
                        i++;
                    }
                    if (!closed) break;
                    continue;
                }
                // Identifier
                if (char.IsLetterOrDigit(c) || c == '_' || c == '.')
                {
                    var start = i++;
                    while (i < limit && (char.IsLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '.')) i++;
                    tokens.Add(new Token { Kind = TokenKind.Identifier, Value = text.Substring(start, i - start), Start = start, End = i });
                    continue;
                }
                // Single symbol
                tokens.Add(new Token { Kind = TokenKind.Symbol, Value = c.ToString(), Start = i, End = i + 1 });
                i++;
            }

            return tokens;
        }
    }
}
