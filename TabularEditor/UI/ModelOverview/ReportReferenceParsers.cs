using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using TabularEditor.UIServices;

namespace TabularEditor.UI.ModelOverview
{
    internal enum ReportReferenceKind
    {
        Column,
        Measure,
        Hierarchy,
        Table,
        AnyMember
    }

    internal sealed class ReportObjectReference
    {
        public string ReportName { get; }
        public string WorkspaceName { get; }
        public bool IsPaginated { get; }
        public string TableName { get; }
        public string ObjectName { get; }
        public ReportReferenceKind Kind { get; }

        public string ReportDisplayName =>
            IsPaginated
                ? $"{ReportName} [Paginated] ({WorkspaceName})"
                : $"{ReportName} ({WorkspaceName})";

        public ReportObjectReference(
            string reportName,
            string workspaceName,
            bool isPaginated,
            string tableName,
            string objectName,
            ReportReferenceKind kind)
        {
            ReportName = reportName ?? string.Empty;
            WorkspaceName = workspaceName ?? string.Empty;
            IsPaginated = isPaginated;
            TableName = tableName ?? string.Empty;
            ObjectName = objectName ?? string.Empty;
            Kind = kind;
        }
    }

    internal static class PbixLayoutParser
    {
        private static readonly HashSet<string> EmbeddedJsonProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "config", "filters", "query", "dataTransforms"
        };

        public static List<ReportObjectReference> ParsePbixBytes(
            byte[] pbixBytes,
            string reportName,
            string workspaceName,
            out string error)
        {
            error = null;
            if (pbixBytes == null || pbixBytes.Length == 0)
            {
                error = "Empty PBIX payload.";
                return new List<ReportObjectReference>();
            }

            try
            {
                using (var ms = new MemoryStream(pbixBytes))
                using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
                {
                    var layoutEntry = archive.Entries.FirstOrDefault(e =>
                        string.Equals(e.FullName.Replace('\\', '/'), "Report/Layout", StringComparison.OrdinalIgnoreCase));

                    if (layoutEntry == null)
                    {
                        error = "PBIX archive does not contain Report/Layout (may be PBIR or unsupported format).";
                        return new List<ReportObjectReference>();
                    }

                    byte[] raw;
                    using (var entryStream = layoutEntry.Open())
                    using (var outMs = new MemoryStream())
                    {
                        entryStream.CopyTo(outMs);
                        raw = outMs.ToArray();
                    }

                    var json = DecodeLayoutBytes(raw);
                    return ParseLayoutJson(json, reportName, workspaceName);
                }
            }
            catch (Exception ex)
            {
                error = "Failed to parse PBIX layout: " + ex.Message;
                return new List<ReportObjectReference>();
            }
        }

        internal static string DecodeLayoutBytes(byte[] raw)
        {
            if (raw == null || raw.Length == 0) return string.Empty;
            if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
                return Encoding.Unicode.GetString(raw, 2, raw.Length - 2);
            if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
            if (raw.Length >= 2 && raw[1] == 0x00)
                return Encoding.Unicode.GetString(raw);
            return Encoding.UTF8.GetString(raw);
        }

        public static List<ReportObjectReference> ParseFabricDefinitionParts(
            IEnumerable<PowerBiReportDefinitionPart> parts,
            string reportName,
            string workspaceName,
            out string error)
        {
            error = null;
            var refs = new List<ReportObjectReference>();
            if (parts == null)
            {
                error = "Empty report definition.";
                return refs;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parsedPartCount = 0;

            try
            {
                foreach (var part in parts)
                {
                    if (part == null || string.IsNullOrWhiteSpace(part.Path) || string.IsNullOrWhiteSpace(part.PayloadBase64))
                        continue;

                    if (!IsSupportedDefinitionJsonPart(part.Path))
                        continue;

                    if (!string.IsNullOrWhiteSpace(part.PayloadType) &&
                        !string.Equals(part.PayloadType, "InlineBase64", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var rawBytes = Convert.FromBase64String(part.PayloadBase64);
                    var json = DecodeLayoutBytes(rawBytes);
                    if (string.IsNullOrWhiteSpace(json))
                        continue;

                    var root = JToken.Parse(json);
                    var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    WalkToken(root, aliases, reportName, workspaceName, refs, seen);
                    parsedPartCount++;
                }

                if (parsedPartCount == 0)
                    error = "Report definition contained no supported JSON parts.";
            }
            catch (Exception ex)
            {
                error = "Failed to parse report definition: " + ex.Message;
                return new List<ReportObjectReference>();
            }

            return refs;
        }

        private static bool IsSupportedDefinitionJsonPart(string path)
        {
            var normalized = (path ?? string.Empty).Replace('\\', '/').TrimStart('/');
            if (!normalized.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                return false;

            // PBIR-Legacy single file
            if (string.Equals(normalized, "report.json", StringComparison.OrdinalIgnoreCase))
                return true;

            // PBIR structured definition files
            if (string.Equals(normalized, "definition/report.json", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "definition/reportExtensions.json", StringComparison.OrdinalIgnoreCase))
                return true;

            if (normalized.StartsWith("definition/pages/", StringComparison.OrdinalIgnoreCase) &&
                (normalized.EndsWith("/page.json", StringComparison.OrdinalIgnoreCase) ||
                 normalized.EndsWith("/visual.json", StringComparison.OrdinalIgnoreCase)))
                return true;

            if (normalized.StartsWith("definition/bookmarks/", StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        public static List<ReportObjectReference> ParseLayoutJson(string layoutJson, string reportName, string workspaceName)
        {
            var refs = new List<ReportObjectReference>();
            if (string.IsNullOrWhiteSpace(layoutJson))
                throw new FormatException("Report/Layout is empty.");

            var root = JToken.Parse(layoutJson);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            WalkToken(root, aliases, reportName, workspaceName, refs, seen);
            return refs;
        }

        private static void WalkToken(
            JToken token,
            Dictionary<string, string> parentAliases,
            string reportName,
            string workspaceName,
            List<ReportObjectReference> refs,
            HashSet<string> seen)
        {
            if (token == null) return;

            if (token is JObject obj)
            {
                // Collect query-local "From" source aliases: [{"Name":"s","Entity":"Sales"}]
                var aliases = parentAliases;
                if (obj["From"] is JArray fromArr)
                {
                    aliases = new Dictionary<string, string>(parentAliases, StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in fromArr.OfType<JObject>())
                    {
                        var alias = entry["Name"]?.Value<string>();
                        var entity = entry["Entity"]?.Value<string>();
                        if (!string.IsNullOrWhiteSpace(alias) && !string.IsNullOrWhiteSpace(entity))
                            aliases[alias] = entity;
                    }
                }

                // 1. Column reference
                if (obj["Column"] is JObject colObj)
                {
                    var entity = ResolveEntity(colObj["Expression"], aliases);
                    var prop = colObj["Property"]?.Value<string>();
                    AddRef(refs, seen, reportName, workspaceName, false, entity, prop, ReportReferenceKind.Column);
                }

                // 2. Measure reference
                if (obj["Measure"] is JObject measObj)
                {
                    var entity = ResolveEntity(measObj["Expression"], aliases);
                    var prop = measObj["Property"]?.Value<string>();
                    AddRef(refs, seen, reportName, workspaceName, false, entity, prop, ReportReferenceKind.Measure);
                }

                // 3. Hierarchy / HierarchyLevel reference
                if (obj["Hierarchy"] is JObject hierObj)
                {
                    var entity = ResolveEntity(hierObj["Expression"], aliases);
                    var hierName = hierObj["Hierarchy"]?.Value<string>();
                    AddRef(refs, seen, reportName, workspaceName, false, entity, hierName, ReportReferenceKind.Hierarchy);
                }

                // 4. Report-level measures & calculated extensions in config.modelExtensions (PBIR-Legacy)
                if (obj["modelExtensions"] is JArray modelExtensions)
                {
                    ExtractModelExtensionsDax(modelExtensions, reportName, workspaceName, refs, seen);
                }

                // 5. PBIR reportExtensions.json top-level entities -> measures -> expression
                if (obj["entities"] is JArray entities)
                {
                    ExtractEntitiesMeasuresDax(entities, reportName, workspaceName, refs, seen);
                }

                // 6. Visual calculations (NativeVisualCalculation -> Expression)
                if (obj["NativeVisualCalculation"] is JObject visCalcObj)
                {
                    var visCalcExpr = visCalcObj["Expression"]?.Value<string>();
                    if (!string.IsNullOrWhiteSpace(visCalcExpr))
                        DaxMdxReferenceExtractor.Extract(visCalcExpr, reportName, workspaceName, isPaginated: false, refs, seen);
                }

                foreach (var prop in obj.Properties())
                {
                    if (EmbeddedJsonProperties.Contains(prop.Name) && prop.Value.Type == JTokenType.String)
                    {
                        var embedded = prop.Value.Value<string>();
                        if (!string.IsNullOrWhiteSpace(embedded))
                        {
                            var trimmed = embedded.TrimStart();
                            if (trimmed.StartsWith("{") || trimmed.StartsWith("["))
                            {
                                try
                                {
                                    var parsed = JToken.Parse(embedded);
                                    WalkToken(parsed, aliases, reportName, workspaceName, refs, seen);
                                    continue;
                                }
                                catch
                                {
                                    // Ignore malformed embedded JSON fragments
                                }
                            }
                        }
                    }

                    WalkToken(prop.Value, aliases, reportName, workspaceName, refs, seen);
                }
            }
            else if (token is JArray arr)
            {
                foreach (var item in arr)
                    WalkToken(item, parentAliases, reportName, workspaceName, refs, seen);
            }
        }

        private static void ExtractModelExtensionsDax(
            JArray modelExtensions,
            string reportName,
            string workspaceName,
            List<ReportObjectReference> refs,
            HashSet<string> seen)
        {
            foreach (var ext in modelExtensions.OfType<JObject>())
            {
                if (ext["entities"] is JArray entities)
                    ExtractEntitiesMeasuresDax(entities, reportName, workspaceName, refs, seen);
            }
        }

        private static void ExtractEntitiesMeasuresDax(
            JArray entities,
            string reportName,
            string workspaceName,
            List<ReportObjectReference> refs,
            HashSet<string> seen)
        {
            foreach (var entity in entities.OfType<JObject>())
            {
                if (entity["measures"] is JArray measures)
                {
                    foreach (var m in measures.OfType<JObject>())
                    {
                        var expr = m["expression"]?.Value<string>();
                        if (!string.IsNullOrWhiteSpace(expr))
                            DaxMdxReferenceExtractor.Extract(expr, reportName, workspaceName, isPaginated: false, refs, seen);
                    }
                }
            }
        }

        private static string ResolveEntity(JToken expressionToken, Dictionary<string, string> aliases)
        {
            var sourceRef = expressionToken?["SourceRef"] as JObject;
            if (sourceRef == null) return string.Empty;

            var entity = sourceRef["Entity"]?.Value<string>();
            if (!string.IsNullOrWhiteSpace(entity))
                return entity;

            var source = sourceRef["Source"]?.Value<string>();
            if (!string.IsNullOrWhiteSpace(source) && aliases.TryGetValue(source, out var mapped))
                return mapped;

            return string.Empty;
        }

        internal static void AddRef(
            List<ReportObjectReference> refs,
            HashSet<string> seen,
            string reportName,
            string workspaceName,
            bool isPaginated,
            string tableName,
            string objectName,
            ReportReferenceKind kind)
        {
            if (string.IsNullOrWhiteSpace(tableName) && string.IsNullOrWhiteSpace(objectName))
                return;

            var key = $"{kind}|{tableName ?? ""}|{objectName ?? ""}";
            if (seen.Add(key))
                refs.Add(new ReportObjectReference(reportName, workspaceName, isPaginated, tableName, objectName, kind));
        }
    }

    internal static class RdlReportParser
    {
        public static List<ReportObjectReference> ParseRdlBytes(
            byte[] rdlBytes,
            string reportName,
            string workspaceName,
            out string error)
        {
            error = null;
            if (rdlBytes == null || rdlBytes.Length == 0)
            {
                error = "Empty RDL payload.";
                return new List<ReportObjectReference>();
            }

            try
            {
                string xml;
                using (var ms = new MemoryStream(rdlBytes))
                using (var reader = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                    xml = reader.ReadToEnd();

                return ParseRdlXml(xml, reportName, workspaceName);
            }
            catch (Exception ex)
            {
                error = "Failed to parse RDL XML: " + ex.Message;
                return new List<ReportObjectReference>();
            }
        }

        public static List<ReportObjectReference> ParseRdlXml(string xml, string reportName, string workspaceName)
        {
            var refs = new List<ReportObjectReference>();
            if (string.IsNullOrWhiteSpace(xml))
                throw new FormatException("RDL XML is empty.");

            var doc = XDocument.Parse(xml);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var cmd in doc.Descendants().Where(e => string.Equals(e.Name.LocalName, "CommandText", StringComparison.OrdinalIgnoreCase)))
            {
                var query = cmd.Value;
                if (!string.IsNullOrWhiteSpace(query))
                    DaxMdxReferenceExtractor.Extract(query, reportName, workspaceName, isPaginated: true, refs, seen);
            }

            return refs;
        }
    }

    internal static class DaxMdxReferenceExtractor
    {
        /// <summary>
        /// Extracts DAX ('Table'[Col], Table[Col], [Measure]) and MDX ([Measures].[Name], [Table].[Col])
        /// object references while skipping comments and string literals.
        /// </summary>
        public static void Extract(
            string text,
            string reportName,
            string workspaceName,
            bool isPaginated,
            List<ReportObjectReference> refs,
            HashSet<string> seen)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var len = text.Length;
            var i = 0;

            while (i < len)
            {
                var c = text[i];

                // Single-line comments: -- or //
                if ((c == '-' && i + 1 < len && text[i + 1] == '-') ||
                    (c == '/' && i + 1 < len && text[i + 1] == '/'))
                {
                    i += 2;
                    while (i < len && text[i] != '\n') i++;
                    continue;
                }

                // Multi-line comment: /* ... */
                if (c == '/' && i + 1 < len && text[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < len && !(text[i] == '*' && text[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }

                // Double-quoted string literal "..."
                if (c == '"')
                {
                    i++;
                    while (i < len)
                    {
                        if (text[i] == '"')
                        {
                            if (i + 1 < len && text[i + 1] == '"') { i += 2; continue; }
                            i++;
                            break;
                        }
                        i++;
                    }
                    continue;
                }

                // Quoted table name: 'Table Name'[Column/Measure] or standalone 'Table Name'
                if (c == '\'')
                {
                    var tableName = ReadSingleQuoted(text, ref i);
                    SkipWhitespace(text, ref i);
                    if (i < len && text[i] == '[')
                    {
                        var member = ReadBracketed(text, ref i);
                        if (!string.IsNullOrWhiteSpace(tableName) && !string.IsNullOrWhiteSpace(member))
                            PbixLayoutParser.AddRef(refs, seen, reportName, workspaceName, isPaginated, tableName, member, ReportReferenceKind.AnyMember);
                    }
                    else if (!string.IsNullOrWhiteSpace(tableName))
                    {
                        PbixLayoutParser.AddRef(refs, seen, reportName, workspaceName, isPaginated, tableName, string.Empty, ReportReferenceKind.Table);
                    }
                    continue;
                }

                // Bracketed identifier: [Measure], or MDX [Measures].[Name] / [Table].[Column]
                if (c == '[')
                {
                    var first = ReadBracketed(text, ref i);
                    if (string.IsNullOrWhiteSpace(first)) continue;

                    var saved = i;
                    SkipWhitespace(text, ref i);
                    if (i < len && text[i] == '.')
                    {
                        i++;
                        SkipWhitespace(text, ref i);
                        if (i < len && text[i] == '[')
                        {
                            var second = ReadBracketed(text, ref i);
                            if (string.Equals(first, "Measures", StringComparison.OrdinalIgnoreCase))
                            {
                                PbixLayoutParser.AddRef(refs, seen, reportName, workspaceName, isPaginated, string.Empty, second, ReportReferenceKind.Measure);
                            }
                            else
                            {
                                PbixLayoutParser.AddRef(refs, seen, reportName, workspaceName, isPaginated, first, second, ReportReferenceKind.AnyMember);
                            }
                            continue;
                        }
                    }

                    i = saved;
                    PbixLayoutParser.AddRef(refs, seen, reportName, workspaceName, isPaginated, string.Empty, first, ReportReferenceKind.Measure);
                    continue;
                }

                // Unquoted table identifier followed immediately by [Member]
                if (char.IsLetter(c) || c == '_')
                {
                    var start = i;
                    i++;
                    while (i < len && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                    var ident = text.Substring(start, i - start);

                    var saved = i;
                    SkipWhitespace(text, ref i);
                    if (i < len && text[i] == '[')
                    {
                        var member = ReadBracketed(text, ref i);
                        if (!string.IsNullOrWhiteSpace(member))
                            PbixLayoutParser.AddRef(refs, seen, reportName, workspaceName, isPaginated, ident, member, ReportReferenceKind.AnyMember);
                    }
                    else
                    {
                        i = saved;
                    }
                    continue;
                }

                i++;
            }
        }

        private static void SkipWhitespace(string text, ref int i)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        }

        private static string ReadSingleQuoted(string text, ref int i)
        {
            i++; // skip opening '
            var sb = new StringBuilder();
            while (i < text.Length)
            {
                if (text[i] == '\'')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\'')
                    {
                        sb.Append('\'');
                        i += 2;
                        continue;
                    }
                    i++;
                    break;
                }
                sb.Append(text[i++]);
            }
            return sb.ToString();
        }

        private static string ReadBracketed(string text, ref int i)
        {
            i++; // skip opening [
            var sb = new StringBuilder();
            while (i < text.Length)
            {
                if (text[i] == ']')
                {
                    if (i + 1 < text.Length && text[i + 1] == ']')
                    {
                        sb.Append(']');
                        i += 2;
                        continue;
                    }
                    i++;
                    break;
                }
                sb.Append(text[i++]);
            }
            return sb.ToString();
        }
    }
}
