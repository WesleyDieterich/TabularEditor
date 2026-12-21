using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TabularEditor.TOMWrapper;

namespace TabularEditor.UI.VersionControl
{
    internal enum VersionChangeKind
    {
        Added,
        Modified,
        Deleted,
        Renamed
    }

    internal sealed class PropertyDiff
    {
        public string Property { get; set; }
        public string OldValue { get; set; }
        public string NewValue { get; set; }

        public PropertyDiff() { }

        public PropertyDiff(string property, string oldValue, string newValue)
        {
            Property = property ?? string.Empty;
            OldValue = oldValue ?? string.Empty;
            NewValue = newValue ?? string.Empty;
        }
    }

    internal sealed class ObjectSnapshot
    {
        public string ObjectKey { get; set; }
        public string LineageTag { get; set; }
        public string ObjectKind { get; set; }
        public string Name { get; set; }
        public string TableName { get; set; }
        public string SourceColumn { get; set; }
        public string SourceSignature { get; set; }
        public bool IsSourceBoundDataObject { get; set; }
        public Dictionary<string, string> Properties { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    internal sealed class VersionObjectChange
    {
        public string ObjectKey { get; set; }
        public string LineageTag { get; set; }
        public string ObjectKind { get; set; }
        public string ObjectName { get; set; }
        public string OldObjectName { get; set; }
        public string TableName { get; set; }
        public VersionChangeKind ChangeKind { get; set; }
        public ObjectSnapshot Before { get; set; }
        public ObjectSnapshot After { get; set; }
        public List<PropertyDiff> PropertyDiffs { get; set; } = new List<PropertyDiff>();
    }

    internal sealed class VersionEntry
    {
        public string Id { get; set; }
        public DateTime TimestampUtc { get; set; }
        public string SaveTarget { get; set; }
        public string Summary { get; set; }
        public List<VersionObjectChange> Changes { get; set; } = new List<VersionObjectChange>();
    }

    internal sealed class ModelHistoryFile
    {
        public int SchemaVersion { get; set; } = 1;
        public string ModelKey { get; set; }
        public string ModelName { get; set; }
        public List<VersionEntry> Entries { get; set; } = new List<VersionEntry>();
    }

    internal sealed class ModelSnapshot
    {
        public Dictionary<string, ObjectSnapshot> Objects { get; } = new Dictionary<string, ObjectSnapshot>(StringComparer.OrdinalIgnoreCase);

        public static ModelSnapshot Capture(Model model)
        {
            var snap = new ModelSnapshot();
            if (model == null) return snap;

            // 1. Tables + child Columns, Measures, Hierarchies, CalculationItems
            foreach (var table in model.Tables)
            {
                var isCalcTable = table is CalculatedTable;
                var isCalcGroup = table is CalculationGroupTable;
                var tableKind = isCalcGroup ? "Calculation Group" : (isCalcTable ? "Calculated Table" : "Table");
                var partitionSig = BuildPartitionSignature(table);

                var tableSnap = new ObjectSnapshot
                {
                    ObjectKey = "table:" + table.Name,
                    LineageTag = TryGetLineageTag(table),
                    ObjectKind = tableKind,
                    Name = table.Name,
                    TableName = table.Name,
                    SourceSignature = partitionSig,
                    IsSourceBoundDataObject = !isCalcTable && !isCalcGroup,
                    Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["Description"] = table.Description ?? string.Empty,
                        ["IsHidden"] = table.IsHidden ? "true" : "false",
                        ["DataCategory"] = table.DataCategory ?? string.Empty
                    }
                };
                if (table is CalculatedTable ct)
                    tableSnap.Properties["Expression"] = ct.Expression ?? string.Empty;
                snap.Objects[tableSnap.ObjectKey] = tableSnap;

                // Columns (exclude internal RowNumber)
                foreach (var col in table.Columns)
                {
                    if (col.Type == ColumnType.RowNumber) continue;
                    var isCalcCol = col is CalculatedColumn;
                    var isDataCol = col is DataColumn;
                    var colSnap = new ObjectSnapshot
                    {
                        ObjectKey = $"col:{table.Name}|{col.Name}",
                        LineageTag = TryGetLineageTag(col),
                        ObjectKind = isCalcCol ? "Calculated Column" : "Column",
                        Name = col.Name,
                        TableName = table.Name,
                        SourceColumn = (col as DataColumn)?.SourceColumn,
                        IsSourceBoundDataObject = isDataCol,
                        Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["DataType"] = col.DataType.ToString(),
                            ["FormatString"] = col.FormatString ?? string.Empty,
                            ["IsHidden"] = col.IsHidden ? "true" : "false",
                            ["DisplayFolder"] = col.DisplayFolder ?? string.Empty,
                            ["Description"] = col.Description ?? string.Empty,
                            ["SortByColumn"] = col.SortByColumn?.Name ?? string.Empty,
                            ["SummarizeBy"] = col.SummarizeBy.ToString(),
                            ["DataCategory"] = col.DataCategory ?? string.Empty
                        }
                    };
                    if (col is CalculatedColumn cc)
                        colSnap.Properties["Expression"] = cc.Expression ?? string.Empty;
                    if (col is DataColumn dc)
                        colSnap.Properties["SourceColumn"] = dc.SourceColumn ?? string.Empty;
                    snap.Objects[colSnap.ObjectKey] = colSnap;
                }

                // Measures
                foreach (var m in table.Measures)
                {
                    var mSnap = new ObjectSnapshot
                    {
                        ObjectKey = $"msr:{table.Name}|{m.Name}",
                        LineageTag = TryGetLineageTag(m),
                        ObjectKind = "Measure",
                        Name = m.Name,
                        TableName = table.Name,
                        Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["Expression"] = m.Expression ?? string.Empty,
                            ["FormatString"] = m.FormatString ?? string.Empty,
                            ["IsHidden"] = m.IsHidden ? "true" : "false",
                            ["DisplayFolder"] = m.DisplayFolder ?? string.Empty,
                            ["Description"] = m.Description ?? string.Empty,
                            ["DetailRowsExpression"] = m.DetailRowsExpression ?? string.Empty
                        }
                    };
                    snap.Objects[mSnap.ObjectKey] = mSnap;
                }

                // Hierarchies
                foreach (var h in table.Hierarchies)
                {
                    var levelsStr = string.Join("\n", h.Levels.OrderBy(l => l.Ordinal).Select(l => $"{l.Name}|{l.Column?.Name ?? ""}"));
                    var hSnap = new ObjectSnapshot
                    {
                        ObjectKey = $"hier:{table.Name}|{h.Name}",
                        LineageTag = TryGetLineageTag(h),
                        ObjectKind = "Hierarchy",
                        Name = h.Name,
                        TableName = table.Name,
                        Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["Description"] = h.Description ?? string.Empty,
                            ["IsHidden"] = h.IsHidden ? "true" : "false",
                            ["DisplayFolder"] = h.DisplayFolder ?? string.Empty,
                            ["Levels"] = levelsStr
                        }
                    };
                    snap.Objects[hSnap.ObjectKey] = hSnap;
                }

                // Calculation Items
                if (table is CalculationGroupTable cg)
                {
                    foreach (var ci in cg.CalculationItems)
                    {
                        var ciSnap = new ObjectSnapshot
                        {
                            ObjectKey = $"ci:{table.Name}|{ci.Name}",
                            ObjectKind = "Calculation Item",
                            Name = ci.Name,
                            TableName = table.Name,
                            Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["Expression"] = ci.Expression ?? string.Empty,
                                ["FormatStringExpression"] = ci.FormatStringExpression ?? string.Empty,
                                ["Ordinal"] = ci.Ordinal.ToString(),
                                ["Description"] = ci.Description ?? string.Empty
                            }
                        };
                        snap.Objects[ciSnap.ObjectKey] = ciSnap;
                    }
                }
            }

            // 2. Relationships
            foreach (var rel in model.Relationships.OfType<SingleColumnRelationship>())
            {
                var fromTbl = rel.FromTable?.Name ?? string.Empty;
                var fromCol = rel.FromColumn?.Name ?? string.Empty;
                var toTbl = rel.ToTable?.Name ?? string.Empty;
                var toCol = rel.ToColumn?.Name ?? string.Empty;
                var relName = $"'{fromTbl}'[{fromCol}] → '{toTbl}'[{toCol}]";
                var rSnap = new ObjectSnapshot
                {
                    ObjectKey = $"rel:{fromTbl}|{fromCol}|{toTbl}|{toCol}",
                    ObjectKind = "Relationship",
                    Name = relName,
                    TableName = fromTbl,
                    Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["FromTable"] = fromTbl,
                        ["FromColumn"] = fromCol,
                        ["ToTable"] = toTbl,
                        ["ToColumn"] = toCol,
                        ["IsActive"] = rel.IsActive ? "true" : "false",
                        ["CrossFilteringBehavior"] = rel.CrossFilteringBehavior.ToString(),
                        ["FromCardinality"] = rel.FromCardinality.ToString(),
                        ["ToCardinality"] = rel.ToCardinality.ToString(),
                        ["SecurityFilteringBehavior"] = rel.SecurityFilteringBehavior.ToString()
                    }
                };
                snap.Objects[rSnap.ObjectKey] = rSnap;
            }

            // 3. Roles & RLS
            foreach (var role in model.Roles)
            {
                var rlsPairs = role.TablePermissions
                    .Where(tp => tp.Table != null && !string.IsNullOrWhiteSpace(tp.FilterExpression))
                    .OrderBy(tp => tp.Table.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(tp => $"{tp.Table.Name}={tp.FilterExpression}");
                var roleSnap = new ObjectSnapshot
                {
                    ObjectKey = "role:" + role.Name,
                    ObjectKind = "Role",
                    Name = role.Name,
                    TableName = string.Empty,
                    Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["Description"] = role.Description ?? string.Empty,
                        ["ModelPermission"] = role.ModelPermission.ToString(),
                        ["RowLevelSecurity"] = string.Join("\n---\n", rlsPairs)
                    }
                };
                snap.Objects[roleSnap.ObjectKey] = roleSnap;
            }

            // 4. Shared Expressions
            foreach (var expr in model.Expressions)
            {
                var eSnap = new ObjectSnapshot
                {
                    ObjectKey = "expr:" + expr.Name,
                    ObjectKind = "Shared Expression",
                    Name = expr.Name,
                    TableName = string.Empty,
                    Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["Expression"] = expr.Expression ?? string.Empty,
                        ["Kind"] = expr.Kind.ToString(),
                        ["Description"] = expr.Description ?? string.Empty
                    }
                };
                snap.Objects[eSnap.ObjectKey] = eSnap;
            }

            // 5. Model DAX Functions (UDFs)
            if (model.Functions != null)
            {
                foreach (var fn in model.Functions)
                {
                    var fSnap = new ObjectSnapshot
                    {
                        ObjectKey = "fn:" + fn.Name,
                        ObjectKind = "Function",
                        Name = fn.Name,
                        TableName = string.Empty,
                        Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["Expression"] = fn.Expression ?? string.Empty,
                            ["Description"] = fn.Description ?? string.Empty
                        }
                    };
                    snap.Objects[fSnap.ObjectKey] = fSnap;
                }
            }

            return snap;
        }

        private static string TryGetLineageTag(object obj)
        {
            if (obj is ILineageTagObject lt && !string.IsNullOrWhiteSpace(lt.LineageTag))
                return lt.LineageTag.Trim();
            return null;
        }

        private static string TryGetTomLineageTag(object obj)
        {
            if (obj == null) return null;
            try
            {
                var val = obj.GetType().GetProperty("LineageTag")?.GetValue(obj) as string;
                return string.IsNullOrWhiteSpace(val) ? null : val.Trim();
            }
            catch
            {
                return null;
            }
        }

        public static ModelSnapshot CaptureFromHandlerTom(TabularModelHandler handler)
            => CaptureFromTom(handler?.Database?.Model);

        public static ModelSnapshot CaptureFromTom(Microsoft.AnalysisServices.Tabular.Model tomModel)
        {
            var snap = new ModelSnapshot();
            if (tomModel == null) return snap;

            foreach (var table in tomModel.Tables)
            {
                var isCalcGroup = table.CalculationGroup != null;
                var calcPartition = table.Partitions.FirstOrDefault(p => p.Source is Microsoft.AnalysisServices.Tabular.CalculatedPartitionSource);
                var isCalcTable = !isCalcGroup && calcPartition != null;
                var kind = isCalcGroup ? "Calculation Group" : (isCalcTable ? "Calculated Table" : "Table");

                string partitionSig = null;
                if (!isCalcTable && !isCalcGroup && table.Partitions.Count > 0)
                {
                    var parts = new List<string>();
                    foreach (var p in table.Partitions)
                    {
                        if (p.Source is Microsoft.AnalysisServices.Tabular.MPartitionSource mps && !string.IsNullOrWhiteSpace(mps.Expression))
                            parts.Add("M:" + mps.Expression.Trim());
                        else if (p.Source is Microsoft.AnalysisServices.Tabular.EntityPartitionSource eps)
                            parts.Add($"E:{eps.ExpressionSource?.Name}|{eps.EntityName}|{eps.SchemaName}");
                        else if (p.Source is Microsoft.AnalysisServices.Tabular.QueryPartitionSource qps && !string.IsNullOrWhiteSpace(qps.Query))
                            parts.Add("Q:" + qps.Query.Trim());
                    }
                    if (parts.Count > 0) partitionSig = string.Join("||", parts);
                }

                var tableSnap = new ObjectSnapshot
                {
                    ObjectKey = "table:" + table.Name,
                    LineageTag = TryGetTomLineageTag(table),
                    ObjectKind = kind,
                    Name = table.Name,
                    TableName = table.Name,
                    SourceSignature = partitionSig,
                    IsSourceBoundDataObject = !isCalcTable && !isCalcGroup,
                    Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["Description"] = table.Description ?? string.Empty,
                        ["IsHidden"] = table.IsHidden ? "true" : "false",
                        ["DataCategory"] = table.DataCategory ?? string.Empty
                    }
                };
                if (isCalcTable && calcPartition?.Source is Microsoft.AnalysisServices.Tabular.CalculatedPartitionSource cps)
                    tableSnap.Properties["Expression"] = cps.Expression ?? string.Empty;
                snap.Objects[tableSnap.ObjectKey] = tableSnap;

                foreach (var col in table.Columns)
                {
                    if (col.Type == Microsoft.AnalysisServices.Tabular.ColumnType.RowNumber) continue;
                    var isCalcCol = col is Microsoft.AnalysisServices.Tabular.CalculatedColumn;
                    var isDataCol = col is Microsoft.AnalysisServices.Tabular.DataColumn;
                    var colSnap = new ObjectSnapshot
                    {
                        ObjectKey = $"col:{table.Name}|{col.Name}",
                        LineageTag = TryGetTomLineageTag(col),
                        ObjectKind = isCalcCol ? "Calculated Column" : "Column",
                        Name = col.Name,
                        TableName = table.Name,
                        SourceColumn = (col as Microsoft.AnalysisServices.Tabular.DataColumn)?.SourceColumn,
                        IsSourceBoundDataObject = isDataCol,
                        Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["DataType"] = col.DataType.ToString(),
                            ["FormatString"] = col.FormatString ?? string.Empty,
                            ["IsHidden"] = col.IsHidden ? "true" : "false",
                            ["DisplayFolder"] = col.DisplayFolder ?? string.Empty,
                            ["Description"] = col.Description ?? string.Empty,
                            ["SortByColumn"] = col.SortByColumn?.Name ?? string.Empty,
                            ["SummarizeBy"] = col.SummarizeBy.ToString(),
                            ["DataCategory"] = col.DataCategory ?? string.Empty
                        }
                    };
                    if (col is Microsoft.AnalysisServices.Tabular.CalculatedColumn cc)
                        colSnap.Properties["Expression"] = cc.Expression ?? string.Empty;
                    if (col is Microsoft.AnalysisServices.Tabular.DataColumn dc)
                        colSnap.Properties["SourceColumn"] = dc.SourceColumn ?? string.Empty;
                    snap.Objects[colSnap.ObjectKey] = colSnap;
                }

                foreach (var m in table.Measures)
                {
                    var mSnap = new ObjectSnapshot
                    {
                        ObjectKey = $"msr:{table.Name}|{m.Name}",
                        LineageTag = TryGetTomLineageTag(m),
                        ObjectKind = "Measure",
                        Name = m.Name,
                        TableName = table.Name,
                        Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["Expression"] = m.Expression ?? string.Empty,
                            ["FormatString"] = m.FormatString ?? string.Empty,
                            ["IsHidden"] = m.IsHidden ? "true" : "false",
                            ["DisplayFolder"] = m.DisplayFolder ?? string.Empty,
                            ["Description"] = m.Description ?? string.Empty,
                            ["DetailRowsExpression"] = m.DetailRowsDefinition?.Expression ?? string.Empty
                        }
                    };
                    snap.Objects[mSnap.ObjectKey] = mSnap;
                }

                foreach (var h in table.Hierarchies)
                {
                    var levelsStr = string.Join("\n", h.Levels.OrderBy(l => l.Ordinal).Select(l => $"{l.Name}|{l.Column?.Name ?? ""}"));
                    var hSnap = new ObjectSnapshot
                    {
                        ObjectKey = $"hier:{table.Name}|{h.Name}",
                        LineageTag = TryGetTomLineageTag(h),
                        ObjectKind = "Hierarchy",
                        Name = h.Name,
                        TableName = table.Name,
                        Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["Description"] = h.Description ?? string.Empty,
                            ["IsHidden"] = h.IsHidden ? "true" : "false",
                            ["DisplayFolder"] = h.DisplayFolder ?? string.Empty,
                            ["Levels"] = levelsStr
                        }
                    };
                    snap.Objects[hSnap.ObjectKey] = hSnap;
                }

                if (table.CalculationGroup != null)
                {
                    foreach (var ci in table.CalculationGroup.CalculationItems)
                    {
                        var ciSnap = new ObjectSnapshot
                        {
                            ObjectKey = $"ci:{table.Name}|{ci.Name}",
                            ObjectKind = "Calculation Item",
                            Name = ci.Name,
                            TableName = table.Name,
                            Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["Expression"] = ci.Expression ?? string.Empty,
                                ["FormatStringExpression"] = ci.FormatStringDefinition?.Expression ?? string.Empty,
                                ["Ordinal"] = ci.Ordinal.ToString(),
                                ["Description"] = ci.Description ?? string.Empty
                            }
                        };
                        snap.Objects[ciSnap.ObjectKey] = ciSnap;
                    }
                }
            }

            foreach (var rel in tomModel.Relationships.OfType<Microsoft.AnalysisServices.Tabular.SingleColumnRelationship>())
            {
                var fromTbl = rel.FromTable?.Name ?? string.Empty;
                var fromCol = rel.FromColumn?.Name ?? string.Empty;
                var toTbl = rel.ToTable?.Name ?? string.Empty;
                var toCol = rel.ToColumn?.Name ?? string.Empty;
                var relName = $"'{fromTbl}'[{fromCol}] → '{toTbl}'[{toCol}]";
                var rSnap = new ObjectSnapshot
                {
                    ObjectKey = $"rel:{fromTbl}|{fromCol}|{toTbl}|{toCol}",
                    ObjectKind = "Relationship",
                    Name = relName,
                    TableName = fromTbl,
                    Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["FromTable"] = fromTbl,
                        ["FromColumn"] = fromCol,
                        ["ToTable"] = toTbl,
                        ["ToColumn"] = toCol,
                        ["IsActive"] = rel.IsActive ? "true" : "false",
                        ["CrossFilteringBehavior"] = rel.CrossFilteringBehavior.ToString(),
                        ["FromCardinality"] = rel.FromCardinality.ToString(),
                        ["ToCardinality"] = rel.ToCardinality.ToString(),
                        ["SecurityFilteringBehavior"] = rel.SecurityFilteringBehavior.ToString()
                    }
                };
                snap.Objects[rSnap.ObjectKey] = rSnap;
            }

            foreach (var role in tomModel.Roles)
            {
                var rlsPairs = role.TablePermissions
                    .Where(tp => tp.Table != null && !string.IsNullOrWhiteSpace(tp.FilterExpression))
                    .OrderBy(tp => tp.Table.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(tp => $"{tp.Table.Name}={tp.FilterExpression}");
                var roleSnap = new ObjectSnapshot
                {
                    ObjectKey = "role:" + role.Name,
                    ObjectKind = "Role",
                    Name = role.Name,
                    TableName = string.Empty,
                    Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["ModelPermission"] = role.ModelPermission.ToString(),
                        ["Description"] = role.Description ?? string.Empty,
                        ["RowLevelSecurity"] = string.Join("\n---\n", rlsPairs)
                    }
                };
                snap.Objects[roleSnap.ObjectKey] = roleSnap;
            }

            foreach (var expr in tomModel.Expressions)
            {
                var eSnap = new ObjectSnapshot
                {
                    ObjectKey = "expr:" + expr.Name,
                    LineageTag = TryGetTomLineageTag(expr),
                    ObjectKind = "Shared Expression",
                    Name = expr.Name,
                    TableName = string.Empty,
                    Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["Expression"] = expr.Expression ?? string.Empty,
                        ["Kind"] = expr.Kind.ToString(),
                        ["Description"] = expr.Description ?? string.Empty
                    }
                };
                snap.Objects[eSnap.ObjectKey] = eSnap;
            }

            try
            {
                var funcsProp = tomModel.GetType().GetProperty("Functions");
                if (funcsProp?.GetValue(tomModel) is System.Collections.IEnumerable funcs)
                {
                    foreach (var fn in funcs)
                    {
                        if (fn == null) continue;
                        var name = fn.GetType().GetProperty("Name")?.GetValue(fn) as string;
                        if (string.IsNullOrEmpty(name)) continue;
                        var fSnap = new ObjectSnapshot
                        {
                            ObjectKey = "fn:" + name,
                            LineageTag = TryGetTomLineageTag(fn),
                            ObjectKind = "Function",
                            Name = name,
                            TableName = string.Empty,
                            Properties = new Dictionary<string, string>(StringComparer.Ordinal)
                            {
                                ["Expression"] = (fn.GetType().GetProperty("Expression")?.GetValue(fn) as string) ?? string.Empty,
                                ["Description"] = (fn.GetType().GetProperty("Description")?.GetValue(fn) as string) ?? string.Empty
                            }
                        };
                        snap.Objects[fSnap.ObjectKey] = fSnap;
                    }
                }
            }
            catch { }

            return snap;
        }

        private static string BuildPartitionSignature(Table table)
        {
            if (table == null || table.Partitions.Count == 0) return null;
            var parts = new List<string>();
            foreach (var p in table.Partitions)
            {
                if (p is MPartition mp && !string.IsNullOrWhiteSpace(mp.Expression))
                    parts.Add("M:" + mp.Expression.Trim());
                else if (p is EntityPartition ep)
                    parts.Add($"E:{ep.ExpressionSource?.Name}|{ep.EntityName}|{ep.SchemaName}");
                else if (!string.IsNullOrWhiteSpace(p.Query))
                    parts.Add("Q:" + p.Query.Trim());
            }
            return parts.Count > 0 ? string.Join("||", parts) : null;
        }
    }

    internal static class ModelSnapshotDiffer
    {
        public static List<VersionObjectChange> Diff(ModelSnapshot before, ModelSnapshot after)
        {
            var changes = new List<VersionObjectChange>();
            var beforeMap = before?.Objects ?? new Dictionary<string, ObjectSnapshot>(StringComparer.OrdinalIgnoreCase);
            var afterMap = after?.Objects ?? new Dictionary<string, ObjectSnapshot>(StringComparer.OrdinalIgnoreCase);

            var unmatchedBefore = new List<ObjectSnapshot>();
            var unmatchedAfter = new List<ObjectSnapshot>();

            // 1. Direct key matches -> check Modified
            foreach (var kvp in beforeMap)
            {
                if (afterMap.TryGetValue(kvp.Key, out var afterObj))
                {
                    var diffs = DiffProperties(kvp.Value, afterObj);
                    if (diffs.Count > 0)
                    {
                        changes.Add(new VersionObjectChange
                        {
                            ObjectKey = afterObj.ObjectKey,
                            LineageTag = afterObj.LineageTag ?? kvp.Value.LineageTag,
                            ObjectKind = afterObj.ObjectKind,
                            ObjectName = afterObj.Name,
                            TableName = afterObj.TableName,
                            ChangeKind = VersionChangeKind.Modified,
                            Before = kvp.Value,
                            After = afterObj,
                            PropertyDiffs = diffs
                        });
                    }
                }
                else
                {
                    unmatchedBefore.Add(kvp.Value);
                }
            }

            foreach (var kvp in afterMap)
            {
                if (!beforeMap.ContainsKey(kvp.Key))
                    unmatchedAfter.Add(kvp.Value);
            }

            // 2. Rename detection among unmatched pairs (same ObjectKind & same TableName for non-tables)
            var matchedBefore = new HashSet<ObjectSnapshot>();
            var matchedAfter = new HashSet<ObjectSnapshot>();

            // 2a. Match by LineageTag
            foreach (var b in unmatchedBefore)
            {
                if (string.IsNullOrWhiteSpace(b.LineageTag)) continue;
                var match = unmatchedAfter.FirstOrDefault(a =>
                    !matchedAfter.Contains(a) &&
                    string.Equals(a.ObjectKind, b.ObjectKind, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(a.LineageTag, b.LineageTag, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    matchedBefore.Add(b);
                    matchedAfter.Add(match);
                    changes.Add(BuildRenameChange(b, match));
                }
            }

            // 2b. Fallback for DataColumns without LineageTag: match by same TableName + SourceColumn
            foreach (var b in unmatchedBefore)
            {
                if (matchedBefore.Contains(b) || !b.IsSourceBoundDataObject || string.IsNullOrWhiteSpace(b.SourceColumn)) continue;
                var match = unmatchedAfter.FirstOrDefault(a =>
                    !matchedAfter.Contains(a) &&
                    a.IsSourceBoundDataObject &&
                    string.Equals(a.ObjectKind, b.ObjectKind, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(a.TableName, b.TableName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(a.SourceColumn, b.SourceColumn, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    matchedBefore.Add(b);
                    matchedAfter.Add(match);
                    changes.Add(BuildRenameChange(b, match));
                }
            }

            // 2c. Fallback for source-bound Tables without LineageTag: match by unique PartitionSource signature
            foreach (var b in unmatchedBefore)
            {
                if (matchedBefore.Contains(b) || !b.IsSourceBoundDataObject || b.ObjectKind != "Table" || string.IsNullOrWhiteSpace(b.SourceSignature)) continue;
                var matches = unmatchedAfter.Where(a =>
                    !matchedAfter.Contains(a) &&
                    a.IsSourceBoundDataObject &&
                    a.ObjectKind == "Table" &&
                    string.Equals(a.SourceSignature, b.SourceSignature, StringComparison.Ordinal)).ToList();
                if (matches.Count == 1)
                {
                    matchedBefore.Add(b);
                    matchedAfter.Add(matches[0]);
                    changes.Add(BuildRenameChange(b, matches[0]));
                }
            }

            // 3. Remaining unmatched -> Deleted / Added
            foreach (var b in unmatchedBefore)
            {
                if (matchedBefore.Contains(b)) continue;
                var diffs = b.Properties
                    .Where(kv => !string.IsNullOrEmpty(kv.Value))
                    .Select(kv => new PropertyDiff(kv.Key, kv.Value, string.Empty))
                    .ToList();
                changes.Add(new VersionObjectChange
                {
                    ObjectKey = b.ObjectKey,
                    LineageTag = b.LineageTag,
                    ObjectKind = b.ObjectKind,
                    ObjectName = b.Name,
                    TableName = b.TableName,
                    ChangeKind = VersionChangeKind.Deleted,
                    Before = b,
                    After = null,
                    PropertyDiffs = diffs
                });
            }

            foreach (var a in unmatchedAfter)
            {
                if (matchedAfter.Contains(a)) continue;
                var diffs = a.Properties
                    .Where(kv => !string.IsNullOrEmpty(kv.Value))
                    .Select(kv => new PropertyDiff(kv.Key, string.Empty, kv.Value))
                    .ToList();
                changes.Add(new VersionObjectChange
                {
                    ObjectKey = a.ObjectKey,
                    LineageTag = a.LineageTag,
                    ObjectKind = a.ObjectKind,
                    ObjectName = a.Name,
                    TableName = a.TableName,
                    ChangeKind = VersionChangeKind.Added,
                    Before = null,
                    After = a,
                    PropertyDiffs = diffs
                });
            }

            changes.Sort((x, y) =>
            {
                var kCmp = StringComparer.OrdinalIgnoreCase.Compare(x.ObjectKind, y.ObjectKind);
                if (kCmp != 0) return kCmp;
                var tCmp = StringComparer.OrdinalIgnoreCase.Compare(x.TableName, y.TableName);
                if (tCmp != 0) return tCmp;
                return StringComparer.OrdinalIgnoreCase.Compare(x.ObjectName, y.ObjectName);
            });

            return changes;
        }

        private static VersionObjectChange BuildRenameChange(ObjectSnapshot before, ObjectSnapshot after)
        {
            var diffs = new List<PropertyDiff> { new PropertyDiff("Name", before.Name, after.Name) };
            diffs.AddRange(DiffProperties(before, after));
            return new VersionObjectChange
            {
                ObjectKey = after.ObjectKey,
                LineageTag = after.LineageTag ?? before.LineageTag,
                ObjectKind = after.ObjectKind,
                ObjectName = after.Name,
                OldObjectName = before.Name,
                TableName = after.TableName,
                ChangeKind = VersionChangeKind.Renamed,
                Before = before,
                After = after,
                PropertyDiffs = diffs
            };
        }

        private static List<PropertyDiff> DiffProperties(ObjectSnapshot before, ObjectSnapshot after)
        {
            var diffs = new List<PropertyDiff>();
            var keys = new HashSet<string>(before.Properties.Keys, StringComparer.Ordinal);
            foreach (var k in after.Properties.Keys) keys.Add(k);

            foreach (var key in keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                before.Properties.TryGetValue(key, out var oldVal);
                after.Properties.TryGetValue(key, out var newVal);
                oldVal = oldVal ?? string.Empty;
                newVal = newVal ?? string.Empty;
                if (!string.Equals(oldVal, newVal, StringComparison.Ordinal))
                    diffs.Add(new PropertyDiff(key, oldVal, newVal));
            }
            return diffs;
        }

        public static string BuildVersionSummary(List<VersionObjectChange> changes)
        {
            if (changes == null || changes.Count == 0) return "No changes";
            var added = changes.Count(c => c.ChangeKind == VersionChangeKind.Added);
            var modified = changes.Count(c => c.ChangeKind == VersionChangeKind.Modified);
            var renamed = changes.Count(c => c.ChangeKind == VersionChangeKind.Renamed);
            var deleted = changes.Count(c => c.ChangeKind == VersionChangeKind.Deleted);

            var parts = new List<string>();
            if (added > 0) parts.Add($"+{added} added");
            if (modified > 0) parts.Add($"~{modified} modified");
            if (renamed > 0) parts.Add($"↔{renamed} renamed");
            if (deleted > 0) parts.Add($"-{deleted} deleted");

            var sampleNames = changes.Take(3).Select(c => c.ObjectName).ToList();
            var preview = string.Join(", ", sampleNames) + (changes.Count > 3 ? $" (+{changes.Count - 3})" : "");
            return $"{string.Join(", ", parts)} · {preview}";
        }
    }

    internal enum VersionPeriodPreset
    {
        All,
        Today,
        Last7Days,
        Last30Days,
        Custom
    }

    internal static class VersionHistoryFilter
    {
        public static List<VersionEntry> Filter(
            IEnumerable<VersionEntry> entries,
            VersionPeriodPreset period,
            DateTime? customFromLocalDate,
            DateTime? customToLocalDate,
            string searchText,
            DateTime? nowLocal = null)
        {
            if (entries == null) return new List<VersionEntry>();

            var today = (nowLocal ?? DateTime.Now).Date;
            DateTime? minDate = null;
            DateTime? maxDate = null;

            switch (period)
            {
                case VersionPeriodPreset.Today:
                    minDate = today;
                    maxDate = today;
                    break;
                case VersionPeriodPreset.Last7Days:
                    minDate = today.AddDays(-6);
                    maxDate = today;
                    break;
                case VersionPeriodPreset.Last30Days:
                    minDate = today.AddDays(-29);
                    maxDate = today;
                    break;
                case VersionPeriodPreset.Custom:
                    minDate = customFromLocalDate?.Date;
                    maxDate = customToLocalDate?.Date;
                    if (minDate.HasValue && maxDate.HasValue && minDate.Value > maxDate.Value)
                    {
                        var tmp = minDate;
                        minDate = maxDate;
                        maxDate = tmp;
                    }
                    break;
            }

            var normSearch = Normalize(searchText);
            var results = new List<VersionEntry>();

            foreach (var entry in entries)
            {
                if (entry == null) continue;

                var localDate = entry.TimestampUtc.Kind == DateTimeKind.Utc
                    ? entry.TimestampUtc.ToLocalTime().Date
                    : entry.TimestampUtc.Date;

                if (minDate.HasValue && localDate < minDate.Value) continue;
                if (maxDate.HasValue && localDate > maxDate.Value) continue;

                if (!string.IsNullOrEmpty(normSearch) && !MatchesSearch(entry, normSearch))
                    continue;

                results.Add(entry);
            }

            results.Sort((a, b) => b.TimestampUtc.CompareTo(a.TimestampUtc));
            return results;
        }

        private static bool MatchesSearch(VersionEntry entry, string normSearch)
        {
            if (ContainsNormalized(entry.Summary, normSearch) ||
                ContainsNormalized(entry.SaveTarget, normSearch))
                return true;

            if (entry.Changes != null)
            {
                foreach (var c in entry.Changes)
                {
                    if (ContainsNormalized(c.ObjectName, normSearch) ||
                        ContainsNormalized(c.OldObjectName, normSearch) ||
                        ContainsNormalized(c.TableName, normSearch) ||
                        ContainsNormalized(c.ObjectKind, normSearch))
                        return true;
                }
            }

            return false;
        }

        private static bool ContainsNormalized(string value, string normSearch)
        {
            if (string.IsNullOrEmpty(value)) return false;
            return Normalize(value).IndexOf(normSearch, StringComparison.Ordinal) >= 0;
        }

        internal static string Normalize(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var decomposed = text.Trim().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            for (var i = 0; i < decomposed.Length; i++)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(decomposed[i]) != UnicodeCategory.NonSpacingMark)
                    sb.Append(char.ToLowerInvariant(decomposed[i]));
            }
            return sb.ToString();
        }
    }
}
