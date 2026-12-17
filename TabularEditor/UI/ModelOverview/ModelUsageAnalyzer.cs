using System;
using System.Collections.Generic;
using System.Linq;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Utils;

namespace TabularEditor.UI.ModelOverview
{
    internal enum UsageStatus
    {
        Direct,
        Indirect,
        Unused
    }

    internal sealed class ModelObjectUsage
    {
        public ITabularNamedObject Target { get; }
        public string Name { get; }
        public string ObjectKind { get; }
        public string TableName { get; }
        public bool IsHidden { get; }
        public UsageStatus Status { get; }
        public List<string> DirectReports { get; }
        public List<string> Reasons { get; }

        public string SummaryText
        {
            get
            {
                if (Status == UsageStatus.Direct)
                    return DirectReports.Count > 0 ? string.Join("; ", DirectReports) : "Used directly in report";
                if (Status == UsageStatus.Indirect)
                    return Reasons.Count > 0 ? string.Join("; ", Reasons.Take(4)) + (Reasons.Count > 4 ? $" (+{Reasons.Count - 4} more)" : "") : "Indirect dependency";
                return "Not referenced by any analyzed report";
            }
        }

        public ModelObjectUsage(
            ITabularNamedObject target,
            string name,
            string objectKind,
            string tableName,
            bool isHidden,
            UsageStatus status,
            List<string> directReports,
            List<string> reasons)
        {
            Target = target;
            Name = name ?? string.Empty;
            ObjectKind = objectKind ?? string.Empty;
            TableName = tableName ?? string.Empty;
            IsHidden = isHidden;
            Status = status;
            DirectReports = directReports ?? new List<string>();
            Reasons = reasons ?? new List<string>();
        }
    }

    internal sealed class UsageAnalysisResult
    {
        public List<ModelObjectUsage> Items { get; }
        public bool IsComplete { get; }
        public List<string> Warnings { get; }
        public int DirectCount { get; }
        public int IndirectCount { get; }
        public int UnusedCount { get; }

        public UsageAnalysisResult(List<ModelObjectUsage> items, bool isComplete, List<string> warnings)
        {
            Items = items ?? new List<ModelObjectUsage>();
            IsComplete = isComplete;
            Warnings = warnings ?? new List<string>();
            DirectCount = Items.Count(i => i.Status == UsageStatus.Direct);
            IndirectCount = Items.Count(i => i.Status == UsageStatus.Indirect);
            UnusedCount = Items.Count(i => i.Status == UsageStatus.Unused);
        }
    }

    internal static class ModelUsageAnalyzer
    {
        public static UsageAnalysisResult Analyze(
            Model model,
            IEnumerable<ReportObjectReference> directRefs,
            IEnumerable<string> warnings = null)
        {
            var warningList = (warnings ?? Enumerable.Empty<string>())
                .Where(w => !string.IsNullOrWhiteSpace(w))
                .ToList();

            if (model == null)
                return new UsageAnalysisResult(new List<ModelObjectUsage>(), warningList.Count == 0, warningList);

            var tablesByName = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
            var columnsByKey = new Dictionary<string, Column>(StringComparer.OrdinalIgnoreCase);
            var measuresByName = new Dictionary<string, List<Measure>>(StringComparer.OrdinalIgnoreCase);
            var measuresByKey = new Dictionary<string, Measure>(StringComparer.OrdinalIgnoreCase);
            var hierarchiesByKey = new Dictionary<string, Hierarchy>(StringComparer.OrdinalIgnoreCase);

            foreach (var table in model.Tables)
            {
                tablesByName[table.Name] = table;
                foreach (var col in table.Columns)
                    columnsByKey[$"{table.Name}\0{col.Name}"] = col;
                foreach (var meas in table.Measures)
                {
                    measuresByKey[$"{table.Name}\0{meas.Name}"] = meas;
                    if (!measuresByName.TryGetValue(meas.Name, out var list))
                    {
                        list = new List<Measure>();
                        measuresByName[meas.Name] = list;
                    }
                    list.Add(meas);
                }
                foreach (var h in table.Hierarchies)
                    hierarchiesByKey[$"{table.Name}\0{h.Name}"] = h;
            }

            var directReportsByObj = new Dictionary<ITabularNamedObject, HashSet<string>>();
            var reasonsByObj = new Dictionary<ITabularNamedObject, HashSet<string>>();
            var usedObjects = new HashSet<ITabularNamedObject>();
            var usedHierarchies = new HashSet<Hierarchy>();

            bool MarkDirect(ITabularNamedObject obj, string reportLabel)
            {
                if (obj == null) return false;
                if (!directReportsByObj.TryGetValue(obj, out var reps))
                {
                    reps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    directReportsByObj[obj] = reps;
                }
                if (!string.IsNullOrWhiteSpace(reportLabel))
                    reps.Add(reportLabel);
                return usedObjects.Add(obj);
            }

            bool MarkIndirect(ITabularNamedObject obj, string reason)
            {
                if (obj == null) return false;
                if (!reasonsByObj.TryGetValue(obj, out var list))
                {
                    list = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    reasonsByObj[obj] = list;
                }
                if (!string.IsNullOrWhiteSpace(reason))
                    list.Add(reason);
                return usedObjects.Add(obj);
            }

            // 1. Resolve direct report references
            if (directRefs != null)
            {
                foreach (var r in directRefs)
                {
                    if (r == null) continue;
                    var reportLabel = r.ReportDisplayName;

                    if (r.Kind == ReportReferenceKind.Hierarchy)
                    {
                        if (hierarchiesByKey.TryGetValue($"{r.TableName}\0{r.ObjectName}", out var h))
                            usedHierarchies.Add(h);
                        continue;
                    }

                    if (r.Kind == ReportReferenceKind.Table)
                    {
                        if (tablesByName.TryGetValue(r.TableName, out var t))
                            MarkDirect(t, reportLabel);
                        continue;
                    }

                    if (r.Kind == ReportReferenceKind.Column || r.Kind == ReportReferenceKind.AnyMember)
                    {
                        if (!string.IsNullOrWhiteSpace(r.TableName) &&
                            columnsByKey.TryGetValue($"{r.TableName}\0{r.ObjectName}", out var col))
                        {
                            MarkDirect(col, reportLabel);
                            continue;
                        }
                    }

                    if (r.Kind == ReportReferenceKind.Measure || r.Kind == ReportReferenceKind.AnyMember)
                    {
                        if (!string.IsNullOrWhiteSpace(r.TableName) &&
                            measuresByKey.TryGetValue($"{r.TableName}\0{r.ObjectName}", out var meas))
                        {
                            MarkDirect(meas, reportLabel);
                            continue;
                        }
                        if (!string.IsNullOrWhiteSpace(r.ObjectName) &&
                            measuresByName.TryGetValue(r.ObjectName, out var matches))
                        {
                            foreach (var m in matches)
                                MarkDirect(m, reportLabel);
                        }
                    }
                }
            }

            // 2. Fixed-point indirect dependency propagation
            var changed = true;
            var guard = 0;
            while (changed && guard++ < 64)
            {
                changed = false;

                // (a) Hierarchies used directly -> level columns and owning table
                foreach (var h in usedHierarchies)
                {
                    if (h.Table != null && MarkIndirect(h.Table, $"Hierarchy: {h.Table.Name}[{h.Name}]"))
                        changed = true;
                    foreach (var level in h.Levels)
                    {
                        if (level.Column != null && MarkIndirect(level.Column, $"Hierarchy: {h.Table?.Name}[{h.Name}]"))
                            changed = true;
                    }
                }

                var snapshot = usedObjects.ToList();
                foreach (var obj in snapshot)
                {
                    // (b) Owning table of any used column or measure
                    if (obj is Column col && col.Table != null)
                    {
                        if (MarkIndirect(col.Table, $"Contains used column {col.Name}"))
                            changed = true;

                        // (c) SortByColumn
                        if (col.SortByColumn != null && MarkIndirect(col.SortByColumn, $"SortByColumn of {col.Table.Name}[{col.Name}]"))
                            changed = true;
                    }
                    else if (obj is Measure meas && meas.Table != null)
                    {
                        if (MarkIndirect(meas.Table, $"Contains used measure [{meas.Name}]"))
                            changed = true;
                    }

                    // (d) DAX DependsOn chains (measures, calc columns, calc tables, calc items, functions)
                    if (obj is IDaxDependantObject depObj)
                    {
                        var ownerLabel = obj is Measure ? $"[{obj.Name}]" : obj.Name;
                        foreach (var kvp in depObj.DependsOn)
                        {
                            if (kvp.Value != null && kvp.Value.All(l =>
                                l.property == DAXProperty.DefaultDetailRowsExpression ||
                                l.property == DAXProperty.DetailRowsExpression))
                                continue;

                            if (kvp.Key is ITabularNamedObject dep)
                            {
                                if (MarkIndirect(dep, $"DAX dependency of {ownerLabel}"))
                                    changed = true;
                            }
                        }
                    }
                }

                // (e) RLS TablePermission expressions on any used table
                var usedTables = new HashSet<Table>(usedObjects.OfType<Table>());
                foreach (var role in model.Roles)
                {
                    foreach (var tp in role.TablePermissions)
                    {
                        if (tp.Table == null || !usedTables.Contains(tp.Table)) continue;
                        if (string.IsNullOrWhiteSpace(tp.FilterExpression)) continue;

                        if (tp is IDaxDependantObject rlsDep)
                        {
                            foreach (var kvp in rlsDep.DependsOn)
                            {
                                if (kvp.Key is ITabularNamedObject dep && MarkIndirect(dep, $"RLS role: {role.Name}"))
                                    changed = true;
                            }
                        }

                        var rlsRefs = new List<ReportObjectReference>();
                        var rlsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        DaxMdxReferenceExtractor.Extract(tp.FilterExpression, role.Name, "", false, rlsRefs, rlsSeen);
                        foreach (var rRef in rlsRefs)
                        {
                            var tblName = string.IsNullOrWhiteSpace(rRef.TableName) ? tp.Table.Name : rRef.TableName;
                            if (columnsByKey.TryGetValue($"{tblName}\0{rRef.ObjectName}", out var rCol))
                            {
                                if (MarkIndirect(rCol, $"RLS role: {role.Name}"))
                                    changed = true;
                            }
                            else if (measuresByName.TryGetValue(rRef.ObjectName, out var rMeasures))
                            {
                                foreach (var rm in rMeasures)
                                    if (MarkIndirect(rm, $"RLS role: {role.Name}"))
                                        changed = true;
                            }
                        }
                    }
                }

                // (f) Relationships: mark join columns (and bridge/snowflake tables) ONLY when connecting two used tables
                if (usedTables.Count >= 2)
                {
                    var bridgeTables = FindTablesOnPathsBetweenUsedTables(model, usedTables);
                    var effectiveTables = new HashSet<Table>(usedTables);
                    foreach (var bt in bridgeTables)
                    {
                        effectiveTables.Add(bt);
                        if (MarkIndirect(bt, "Bridge table connecting used tables"))
                            changed = true;
                    }

                    foreach (var rel in model.Relationships.OfType<SingleColumnRelationship>())
                    {
                        var fromTbl = rel.FromColumn?.Table;
                        var toTbl = rel.ToColumn?.Table;
                        if (fromTbl == null || toTbl == null) continue;
                        if (effectiveTables.Contains(fromTbl) && effectiveTables.Contains(toTbl))
                        {
                            var relLabel = $"Relationship: {fromTbl.Name}[{rel.FromColumn.Name}] -> {toTbl.Name}[{rel.ToColumn.Name}]";
                            if (MarkIndirect(rel.FromColumn, relLabel)) changed = true;
                            if (MarkIndirect(rel.ToColumn, relLabel)) changed = true;
                        }
                    }
                }
            }

            // 3. Build final usage items for every Table, Column, and Measure
            var items = new List<ModelObjectUsage>();
            foreach (var table in model.Tables)
            {
                items.Add(BuildUsageItem(table, "Table", table.Name, table.IsHidden, directReportsByObj, reasonsByObj, usedObjects));
                foreach (var col in table.Columns)
                    items.Add(BuildUsageItem(col, "Column", table.Name, col.IsHidden, directReportsByObj, reasonsByObj, usedObjects));
                foreach (var meas in table.Measures)
                    items.Add(BuildUsageItem(meas, "Measure", table.Name, meas.IsHidden, directReportsByObj, reasonsByObj, usedObjects));
            }

            items.Sort((a, b) =>
            {
                var statusCmp = a.Status.CompareTo(b.Status);
                if (statusCmp != 0) return statusCmp;
                var kindCmp = StringComparer.OrdinalIgnoreCase.Compare(a.ObjectKind, b.ObjectKind);
                if (kindCmp != 0) return kindCmp;
                var tblCmp = StringComparer.CurrentCultureIgnoreCase.Compare(a.TableName, b.TableName);
                if (tblCmp != 0) return tblCmp;
                return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            });

            return new UsageAnalysisResult(items, isComplete: warningList.Count == 0, warnings: warningList);
        }

        /// <summary>
        /// Finds intermediate (bridge/snowflake) tables that lie on a shortest undirected relationship path
        /// between any pair of already-used tables, without marking unrelated hanging dimension tables.
        /// </summary>
        private static HashSet<Table> FindTablesOnPathsBetweenUsedTables(Model model, HashSet<Table> usedTables)
        {
            var adj = new Dictionary<Table, HashSet<Table>>();
            foreach (var rel in model.Relationships.OfType<SingleColumnRelationship>())
            {
                var a = rel.FromColumn?.Table;
                var b = rel.ToColumn?.Table;
                if (a == null || b == null || ReferenceEquals(a, b)) continue;

                if (!adj.TryGetValue(a, out var setA)) { setA = new HashSet<Table>(); adj[a] = setA; }
                if (!adj.TryGetValue(b, out var setB)) { setB = new HashSet<Table>(); adj[b] = setB; }
                setA.Add(b);
                setB.Add(a);
            }

            var bridges = new HashSet<Table>();
            var usedList = usedTables.Where(t => adj.ContainsKey(t)).ToList();

            foreach (var start in usedList)
            {
                var prev = new Dictionary<Table, Table>();
                var visited = new HashSet<Table> { start };
                var queue = new Queue<Table>();
                queue.Enqueue(start);

                while (queue.Count > 0)
                {
                    var curr = queue.Dequeue();
                    if (!adj.TryGetValue(curr, out var neighbors)) continue;
                    foreach (var next in neighbors)
                    {
                        if (!visited.Add(next)) continue;
                        prev[next] = curr;
                        queue.Enqueue(next);
                    }
                }

                foreach (var target in usedList)
                {
                    if (ReferenceEquals(start, target) || !prev.ContainsKey(target)) continue;
                    var walk = prev[target];
                    while (walk != null && !ReferenceEquals(walk, start))
                    {
                        if (!usedTables.Contains(walk))
                            bridges.Add(walk);
                        prev.TryGetValue(walk, out walk);
                    }
                }
            }

            return bridges;
        }

        private static ModelObjectUsage BuildUsageItem(
            ITabularNamedObject obj,
            string kind,
            string tableName,
            bool isHidden,
            Dictionary<ITabularNamedObject, HashSet<string>> directReports,
            Dictionary<ITabularNamedObject, HashSet<string>> reasons,
            HashSet<ITabularNamedObject> usedObjects)
        {
            var status = directReports.ContainsKey(obj)
                ? UsageStatus.Direct
                : usedObjects.Contains(obj) ? UsageStatus.Indirect : UsageStatus.Unused;

            var reports = directReports.TryGetValue(obj, out var dr)
                ? dr.OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase).ToList()
                : new List<string>();
            var reasonList = reasons.TryGetValue(obj, out var rs)
                ? rs.OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase).ToList()
                : new List<string>();

            return new ModelObjectUsage(obj, obj.Name, kind, tableName, isHidden, status, reports, reasonList);
        }
    }
}
