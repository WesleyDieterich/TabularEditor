using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TabularEditor.UIServices;

namespace TabularEditor.UI.ObjectCompare
{
    internal enum FileDiffStatus
    {
        Modified,
        OnlyInSource,
        OnlyInTarget,
        Identical
    }

    internal enum DiffLineKind
    {
        Unchanged,
        Modified,
        Removed,
        Added,
        Empty
    }

    internal sealed class AlignedDiffLine
    {
        public int? LeftLineNumber { get; }
        public string LeftText { get; }
        public DiffLineKind LeftKind { get; }
        public int? RightLineNumber { get; }
        public string RightText { get; }
        public DiffLineKind RightKind { get; }

        public bool IsChanged => LeftKind != DiffLineKind.Unchanged || RightKind != DiffLineKind.Unchanged;

        public AlignedDiffLine(
            int? leftLineNumber, string leftText, DiffLineKind leftKind,
            int? rightLineNumber, string rightText, DiffLineKind rightKind)
        {
            LeftLineNumber = leftLineNumber;
            LeftText = leftText ?? string.Empty;
            LeftKind = leftKind;
            RightLineNumber = rightLineNumber;
            RightText = rightText ?? string.Empty;
            RightKind = rightKind;
        }
    }

    internal sealed class ComparedFileEntry
    {
        public string Path { get; }
        public FileDiffStatus Status { get; }
        public string SourceContent { get; }
        public string TargetContent { get; }
        public int AddedLines { get; }
        public int RemovedLines { get; }
        public List<AlignedDiffLine> Lines { get; }
        public List<ComparedFileEntry> Children { get; }
        public bool IsChild { get; }
        public bool IsSql => Path.EndsWith(".sql", StringComparison.OrdinalIgnoreCase);

        public ComparedFileEntry(
            string path,
            FileDiffStatus status,
            string sourceContent,
            string targetContent,
            int addedLines,
            int removedLines,
            List<AlignedDiffLine> lines,
            List<ComparedFileEntry> children = null,
            bool isChild = false)
        {
            Path = path ?? string.Empty;
            Status = status;
            SourceContent = sourceContent ?? string.Empty;
            TargetContent = targetContent ?? string.Empty;
            AddedLines = addedLines;
            RemovedLines = removedLines;
            Lines = lines ?? new List<AlignedDiffLine>();
            Children = children ?? new List<ComparedFileEntry>();
            IsChild = isChild;
        }
    }

    internal sealed class ObjectCompareResult
    {
        public List<ComparedFileEntry> Files { get; }
        public int ModifiedCount { get; }
        public int OnlyInSourceCount { get; }
        public int OnlyInTargetCount { get; }
        public int IdenticalCount { get; }
        public TimeSpan Elapsed { get; }

        public ObjectCompareResult(List<ComparedFileEntry> files, TimeSpan elapsed)
        {
            Files = files ?? new List<ComparedFileEntry>();
            Elapsed = elapsed;
            ModifiedCount = Files.Count(f => f.Status == FileDiffStatus.Modified);
            OnlyInSourceCount = Files.Count(f => f.Status == FileDiffStatus.OnlyInSource);
            OnlyInTargetCount = Files.Count(f => f.Status == FileDiffStatus.OnlyInTarget);
            IdenticalCount = Files.Count(f => f.Status == FileDiffStatus.Identical);
        }
    }

    internal static class ObjectCompareEngine
    {
        public static ObjectCompareResult CompareDefinitions(
            IEnumerable<PowerBiReportDefinitionPart> sourceParts,
            IEnumerable<PowerBiReportDefinitionPart> targetParts,
            TimeSpan elapsed = default)
        {
            var srcMap = DecodeParts(sourceParts);
            var dstMap = DecodeParts(targetParts);

            var allPaths = new HashSet<string>(srcMap.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var p in dstMap.Keys) allPaths.Add(p);

            var entries = new List<ComparedFileEntry>(allPaths.Count);
            foreach (var path in allPaths)
            {
                var hasSrc = srcMap.TryGetValue(path, out var srcText);
                var hasDst = dstMap.TryGetValue(path, out var dstText);
                srcText = srcText ?? string.Empty;
                dstText = dstText ?? string.Empty;

                var children = ExtractAndCompareEmbeddedSqlChildren(path, srcText, dstText);
                entries.Add(BuildFileEntry(path, hasSrc, srcText, hasDst, dstText, children, isChild: false));
            }

            entries.Sort((a, b) =>
            {
                var sCmp = a.Status.CompareTo(b.Status);
                return sCmp != 0 ? sCmp : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
            });

            return new ObjectCompareResult(entries, elapsed);
        }

        private static ComparedFileEntry BuildFileEntry(
            string path,
            bool hasSrc,
            string srcText,
            bool hasDst,
            string dstText,
            List<ComparedFileEntry> children,
            bool isChild)
        {
            if (hasSrc && !hasDst)
            {
                var srcLines = SplitLines(srcText);
                var aligned = new List<AlignedDiffLine>(srcLines.Length);
                for (var i = 0; i < srcLines.Length; i++)
                    aligned.Add(new AlignedDiffLine(i + 1, srcLines[i], DiffLineKind.Removed, null, string.Empty, DiffLineKind.Empty));
                return new ComparedFileEntry(path, FileDiffStatus.OnlyInSource, srcText, string.Empty, 0, srcLines.Length, aligned, children, isChild);
            }

            if (!hasSrc && hasDst)
            {
                var dstLines = SplitLines(dstText);
                var aligned = new List<AlignedDiffLine>(dstLines.Length);
                for (var i = 0; i < dstLines.Length; i++)
                    aligned.Add(new AlignedDiffLine(null, string.Empty, DiffLineKind.Empty, i + 1, dstLines[i], DiffLineKind.Added));
                return new ComparedFileEntry(path, FileDiffStatus.OnlyInTarget, string.Empty, dstText, dstLines.Length, 0, aligned, children, isChild);
            }

            if (string.Equals(srcText, dstText, StringComparison.Ordinal))
            {
                var lines = SplitLines(srcText);
                var aligned = new List<AlignedDiffLine>(lines.Length);
                for (var i = 0; i < lines.Length; i++)
                    aligned.Add(new AlignedDiffLine(i + 1, lines[i], DiffLineKind.Unchanged, i + 1, lines[i], DiffLineKind.Unchanged));
                return new ComparedFileEntry(path, FileDiffStatus.Identical, srcText, dstText, 0, 0, aligned, children, isChild);
            }

            var diff = BuildAlignedDiff(srcText, dstText, out var added, out var removed);
            return new ComparedFileEntry(path, FileDiffStatus.Modified, srcText, dstText, added, removed, diff, children, isChild);
        }

        private static List<ComparedFileEntry> ExtractAndCompareEmbeddedSqlChildren(string path, string srcText, string dstText)
        {
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                return new List<ComparedFileEntry>();

            var srcScripts = ExtractEmbeddedSqlScripts(srcText);
            var dstScripts = ExtractEmbeddedSqlScripts(dstText);
            if (srcScripts.Count == 0 && dstScripts.Count == 0)
                return new List<ComparedFileEntry>();

            var allNames = new HashSet<string>(srcScripts.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var name in dstScripts.Keys) allNames.Add(name);

            var children = new List<ComparedFileEntry>(allNames.Count);
            foreach (var name in allNames)
            {
                var hasSrc = srcScripts.TryGetValue(name, out var sSql);
                var hasDst = dstScripts.TryGetValue(name, out var dSql);
                children.Add(BuildFileEntry(name, hasSrc, sSql ?? string.Empty, hasDst, dSql ?? string.Empty, null, isChild: true));
            }

            children.Sort((a, b) =>
            {
                var sCmp = a.Status.CompareTo(b.Status);
                return sCmp != 0 ? sCmp : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
            });

            return children;
        }

        internal static Dictionary<string, string> ExtractEmbeddedSqlScripts(string jsonText)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(jsonText) || jsonText.Length > 4 * 1024 * 1024)
                return result;

            var trimmed = jsonText.TrimStart();
            if (!trimmed.StartsWith("{") && !trimmed.StartsWith("["))
                return result;

            JToken root;
            try
            {
                root = JToken.Parse(jsonText);
            }
            catch
            {
                return result;
            }

            var activities = root.SelectToken("properties.activities") as JArray;
            if (activities != null)
            {
                CollectPipelineActivitiesSql(activities, result);
                return result;
            }

            // Fallback for other JSON-based Fabric definitions that embed a scripts[] array or SQL query fields
            CollectGenericJsonSql(root, null, result);
            return result;
        }

        private static void CollectPipelineActivitiesSql(JArray activities, Dictionary<string, string> result)
        {
            if (activities == null) return;

            foreach (var item in activities.OfType<JObject>())
            {
                var activityName = item["name"]?.Value<string>()?.Trim();
                if (string.IsNullOrEmpty(activityName)) activityName = "Script";
                var typeProps = item["typeProperties"] as JObject;
                if (typeProps == null) continue;

                // 1. Script activity: typeProperties.scripts[].text
                if (typeProps["scripts"] is JArray scripts && scripts.Count > 0)
                {
                    var validScripts = new List<string>();
                    foreach (var sObj in scripts.OfType<JObject>())
                    {
                        var sql = ExtractExpressionString(sObj["text"]);
                        if (!string.IsNullOrWhiteSpace(sql))
                            validScripts.Add(FormatExtractedSql(sql));
                    }

                    for (var i = 0; i < validScripts.Count; i++)
                    {
                        var fileName = validScripts.Count == 1
                            ? EnsureSqlExtension(activityName)
                            : EnsureSqlExtension($"{activityName}_{i + 1}");
                        AddUniqueScript(result, fileName, validScripts[i]);
                    }
                }

                // 2. Copy / Lookup activity SQL queries
                if (typeProps["source"] is JObject sourceObj)
                {
                    var readerSql = ExtractExpressionString(sourceObj["sqlReaderQuery"])
                        ?? ExtractExpressionString(sourceObj["query"]);
                    if (!string.IsNullOrWhiteSpace(readerSql))
                    {
                        var suffix = result.ContainsKey(EnsureSqlExtension(activityName)) ? " (Source)" : string.Empty;
                        AddUniqueScript(result, EnsureSqlExtension(activityName + suffix), FormatExtractedSql(readerSql));
                    }
                }

                if (typeProps["sink"] is JObject sinkObj)
                {
                    var preCopySql = ExtractExpressionString(sinkObj["preCopyScript"]);
                    if (!string.IsNullOrWhiteSpace(preCopySql))
                    {
                        AddUniqueScript(result, EnsureSqlExtension(activityName + " (PreCopy)"), FormatExtractedSql(preCopySql));
                    }
                }

                // 3. Recurse into container activities (ForEach, Until, IfCondition, Switch)
                if (typeProps["activities"] is JArray nestedActivities)
                    CollectPipelineActivitiesSql(nestedActivities, result);
                if (typeProps["ifTrueActivities"] is JArray ifTrue)
                    CollectPipelineActivitiesSql(ifTrue, result);
                if (typeProps["ifFalseActivities"] is JArray ifFalse)
                    CollectPipelineActivitiesSql(ifFalse, result);
                if (typeProps["defaultActivities"] is JArray defaultActs)
                    CollectPipelineActivitiesSql(defaultActs, result);
                if (typeProps["cases"] is JArray cases)
                {
                    foreach (var c in cases.OfType<JObject>())
                    {
                        if (c["activities"] is JArray caseActs)
                            CollectPipelineActivitiesSql(caseActs, result);
                    }
                }
            }
        }

        private static void CollectGenericJsonSql(JToken token, string contextName, Dictionary<string, string> result)
        {
            if (token is JObject obj)
            {
                var localName = obj["name"]?.Value<string>()?.Trim();
                var effectiveName = !string.IsNullOrEmpty(localName) ? localName : contextName;

                if (obj["scripts"] is JArray scripts && scripts.Count > 0)
                {
                    var idx = 0;
                    foreach (var sObj in scripts.OfType<JObject>())
                    {
                        var sql = ExtractExpressionString(sObj["text"]);
                        if (string.IsNullOrWhiteSpace(sql)) continue;
                        idx++;
                        var baseName = string.IsNullOrWhiteSpace(effectiveName) ? "Script" : effectiveName;
                        var fileName = scripts.Count == 1 ? EnsureSqlExtension(baseName) : EnsureSqlExtension($"{baseName}_{idx}");
                        AddUniqueScript(result, fileName, FormatExtractedSql(sql));
                    }
                }

                foreach (var prop in obj.Properties())
                {
                    if (string.Equals(prop.Name, "scripts", StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(prop.Name, "sqlReaderQuery", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(prop.Name, "preCopyScript", StringComparison.OrdinalIgnoreCase))
                    {
                        var sql = ExtractExpressionString(prop.Value);
                        if (!string.IsNullOrWhiteSpace(sql))
                        {
                            var baseName = string.IsNullOrWhiteSpace(effectiveName) ? prop.Name : effectiveName;
                            AddUniqueScript(result, EnsureSqlExtension(baseName), FormatExtractedSql(sql));
                        }
                        continue;
                    }

                    if (prop.Value is JContainer)
                        CollectGenericJsonSql(prop.Value, effectiveName ?? prop.Name, result);
                }
            }
            else if (token is JArray arr)
            {
                foreach (var child in arr)
                    CollectGenericJsonSql(child, contextName, result);
            }
        }

        private static string ExtractExpressionString(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            if (token.Type == JTokenType.String) return token.Value<string>();
            if (token is JObject obj && obj["value"] != null && obj["value"].Type == JTokenType.String)
                return obj["value"].Value<string>();
            return null;
        }

        private static string FormatExtractedSql(string sql)
        {
            if (string.IsNullOrEmpty(sql)) return string.Empty;
            var normalized = sql.Replace("\r\n", "\n").Replace('\r', '\n');
            // Handle double-escaped newline sequences if present in expression strings
            if (!normalized.Contains('\n') && (normalized.Contains("\\r\\n") || normalized.Contains("\\n")))
                normalized = normalized.Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\\t", "    ");
            return normalized.Trim('\n');
        }

        private static string EnsureSqlExtension(string name)
        {
            var clean = (name ?? "Script").Trim();
            if (clean.Length == 0) clean = "Script";
            return clean.EndsWith(".sql", StringComparison.OrdinalIgnoreCase) ? clean : clean + ".sql";
        }

        private static void AddUniqueScript(Dictionary<string, string> map, string name, string sql)
        {
            if (!map.ContainsKey(name))
            {
                map[name] = sql;
                return;
            }

            var stem = name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase)
                ? name.Substring(0, name.Length - 4)
                : name;
            var n = 2;
            while (map.ContainsKey($"{stem} ({n}).sql")) n++;
            map[$"{stem} ({n}).sql"] = sql;
        }

        private static Dictionary<string, string> DecodeParts(IEnumerable<PowerBiReportDefinitionPart> parts)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (parts == null) return map;

            foreach (var part in parts)
            {
                if (part == null || string.IsNullOrWhiteSpace(part.Path)) continue;
                var normPath = part.Path.Replace('\\', '/').TrimStart('/');
                if (string.IsNullOrEmpty(part.PayloadBase64))
                {
                    map[normPath] = string.Empty;
                    continue;
                }

                try
                {
                    var bytes = Convert.FromBase64String(part.PayloadBase64);
                    var text = DecodeTextBytes(bytes);
                    text = NormalizeText(normPath, text);
                    map[normPath] = text;
                }
                catch
                {
                    map[normPath] = $"[Binary or unreadable payload: {part.PayloadBase64.Length} base64 chars]";
                }
            }

            return map;
        }

        private static string DecodeTextBytes(byte[] raw)
        {
            if (raw == null || raw.Length == 0) return string.Empty;
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
                return Encoding.Unicode.GetString(raw, 2, raw.Length - 2);
            if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2);
            return Encoding.UTF8.GetString(raw);
        }

        private static string NormalizeText(string path, string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;

            // Pretty-print compact JSON files so side-by-side diffs are readable
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && text.Length < 2 * 1024 * 1024)
            {
                var trimmed = text.TrimStart();
                if (trimmed.StartsWith("{") || trimmed.StartsWith("["))
                {
                    try
                    {
                        text = JToken.Parse(text).ToString(Formatting.Indented);
                    }
                    catch
                    {
                    }
                }
            }

            return text.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        internal static string[] SplitLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        internal static List<AlignedDiffLine> BuildAlignedDiff(
            string sourceText,
            string targetText,
            out int addedCount,
            out int removedCount)
        {
            var left = SplitLines(sourceText);
            var right = SplitLines(targetText);
            addedCount = 0;
            removedCount = 0;

            var aligned = new List<AlignedDiffLine>();

            // Trim common prefix and suffix to keep LCS fast even on large TMDL/JSON files
            var prefix = 0;
            var minLen = Math.Min(left.Length, right.Length);
            while (prefix < minLen && string.Equals(left[prefix], right[prefix], StringComparison.Ordinal))
                prefix++;

            var suffix = 0;
            while (suffix < (minLen - prefix) &&
                   string.Equals(left[left.Length - 1 - suffix], right[right.Length - 1 - suffix], StringComparison.Ordinal))
                suffix++;

            for (var i = 0; i < prefix; i++)
                aligned.Add(new AlignedDiffLine(i + 1, left[i], DiffLineKind.Unchanged, i + 1, right[i], DiffLineKind.Unchanged));

            var midLeftLen = left.Length - prefix - suffix;
            var midRightLen = right.Length - prefix - suffix;

            if (midLeftLen > 0 || midRightLen > 0)
            {
                // Use full DP LCS when matrix fits comfortably in memory (~4M cells); otherwise fast linear pairing
                if ((long)midLeftLen * midRightLen <= 4_000_000L)
                {
                    var lcs = new int[midLeftLen + 1, midRightLen + 1];
                    for (var i = midLeftLen - 1; i >= 0; i--)
                    {
                        for (var j = midRightLen - 1; j >= 0; j--)
                        {
                            if (string.Equals(left[prefix + i], right[prefix + j], StringComparison.Ordinal))
                                lcs[i, j] = lcs[i + 1, j + 1] + 1;
                            else
                                lcs[i, j] = Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
                        }
                    }

                    var li = 0;
                    var ri = 0;
                    var pendingRemoved = new List<(int LineNum, string Text)>();
                    var pendingAdded = new List<(int LineNum, string Text)>();

                    void FlushPending()
                    {
                        var pairCount = Math.Min(pendingRemoved.Count, pendingAdded.Count);
                        for (var k = 0; k < pairCount; k++)
                        {
                            aligned.Add(new AlignedDiffLine(
                                pendingRemoved[k].LineNum, pendingRemoved[k].Text, DiffLineKind.Modified,
                                pendingAdded[k].LineNum, pendingAdded[k].Text, DiffLineKind.Modified));
                        }
                        for (var k = pairCount; k < pendingRemoved.Count; k++)
                        {
                            aligned.Add(new AlignedDiffLine(
                                pendingRemoved[k].LineNum, pendingRemoved[k].Text, DiffLineKind.Removed,
                                null, string.Empty, DiffLineKind.Empty));
                        }
                        for (var k = pairCount; k < pendingAdded.Count; k++)
                        {
                            aligned.Add(new AlignedDiffLine(
                                null, string.Empty, DiffLineKind.Empty,
                                pendingAdded[k].LineNum, pendingAdded[k].Text, DiffLineKind.Added));
                        }
                        pendingRemoved.Clear();
                        pendingAdded.Clear();
                    }

                    while (li < midLeftLen || ri < midRightLen)
                    {
                        if (li < midLeftLen && ri < midRightLen &&
                            string.Equals(left[prefix + li], right[prefix + ri], StringComparison.Ordinal))
                        {
                            FlushPending();
                            aligned.Add(new AlignedDiffLine(
                                prefix + li + 1, left[prefix + li], DiffLineKind.Unchanged,
                                prefix + ri + 1, right[prefix + ri], DiffLineKind.Unchanged));
                            li++;
                            ri++;
                        }
                        else if (li < midLeftLen && (ri == midRightLen || lcs[li + 1, ri] >= lcs[li, ri + 1]))
                        {
                            pendingRemoved.Add((prefix + li + 1, left[prefix + li]));
                            removedCount++;
                            li++;
                        }
                        else
                        {
                            pendingAdded.Add((prefix + ri + 1, right[prefix + ri]));
                            addedCount++;
                            ri++;
                        }
                    }
                    FlushPending();
                }
                else
                {
                    var maxMid = Math.Max(midLeftLen, midRightLen);
                    for (var k = 0; k < maxMid; k++)
                    {
                        var hasL = k < midLeftLen;
                        var hasR = k < midRightLen;
                        if (hasL && hasR)
                        {
                            var lText = left[prefix + k];
                            var rText = right[prefix + k];
                            var same = string.Equals(lText, rText, StringComparison.Ordinal);
                            if (!same) { removedCount++; addedCount++; }
                            aligned.Add(new AlignedDiffLine(
                                prefix + k + 1, lText, same ? DiffLineKind.Unchanged : DiffLineKind.Modified,
                                prefix + k + 1, rText, same ? DiffLineKind.Unchanged : DiffLineKind.Modified));
                        }
                        else if (hasL)
                        {
                            removedCount++;
                            aligned.Add(new AlignedDiffLine(prefix + k + 1, left[prefix + k], DiffLineKind.Removed, null, string.Empty, DiffLineKind.Empty));
                        }
                        else
                        {
                            addedCount++;
                            aligned.Add(new AlignedDiffLine(null, string.Empty, DiffLineKind.Empty, prefix + k + 1, right[prefix + k], DiffLineKind.Added));
                        }
                    }
                }
            }

            for (var i = 0; i < suffix; i++)
            {
                var lIdx = left.Length - suffix + i;
                var rIdx = right.Length - suffix + i;
                aligned.Add(new AlignedDiffLine(lIdx + 1, left[lIdx], DiffLineKind.Unchanged, rIdx + 1, right[rIdx], DiffLineKind.Unchanged));
            }

            return aligned;
        }
    }
}
