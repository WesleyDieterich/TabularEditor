using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Utils;

namespace TabularEditor.UI.Lineage
{
    internal enum LineageDirection
    {
        Both,
        Upstream,
        Downstream
    }

    internal enum LineageNodeKind
    {
        Measure,
        Column,
        CalculatedColumn,
        Table,
        CalculatedTable,
        SharedExpression,
        Partition,
        Other
    }

    internal sealed class LineageNode
    {
        public string Id { get; }
        public ITabularNamedObject Target { get; }
        public string Title { get; }
        public string Subtitle { get; }
        public LineageNodeKind Kind { get; }
        public int Layer { get; set; }
        public bool IsRoot { get; }
        public bool HasExpression { get; }
        public bool IsDaxExpression { get; }
        public PointF Position { get; set; }
        public SizeF Size { get; set; } = new SizeF(210f, 56f);
        public bool HasManualPosition { get; set; }

        public RectangleF Bounds => new RectangleF(Position, Size);

        public LineageNode(string id, ITabularNamedObject target, int layer, bool isRoot)
        {
            Id = id;
            Target = target;
            Layer = layer;
            IsRoot = isRoot;
            Kind = Classify(target);
            Title = target.Name ?? string.Empty;
            Subtitle = BuildSubtitle(target, Kind);

            var expr = GetExpressionText(target);
            HasExpression = !string.IsNullOrWhiteSpace(expr);
            IsDaxExpression = HasExpression && IsDaxObject(target);
        }

        public string ExpressionText => GetExpressionText(Target);

        private static LineageNodeKind Classify(ITabularNamedObject obj)
        {
            if (obj is Measure) return LineageNodeKind.Measure;
            if (obj is CalculatedColumn) return LineageNodeKind.CalculatedColumn;
            if (obj is Column) return LineageNodeKind.Column;
            if (obj is CalculatedTable) return LineageNodeKind.CalculatedTable;
            if (obj is Table) return LineageNodeKind.Table;
            if (obj is NamedExpression) return LineageNodeKind.SharedExpression;
            if (obj is Partition) return LineageNodeKind.Partition;
            return LineageNodeKind.Other;
        }

        private static string BuildSubtitle(ITabularNamedObject obj, LineageNodeKind kind)
        {
            switch (kind)
            {
                case LineageNodeKind.Measure:
                    return (obj as ITabularTableObject)?.Table?.Name ?? "Measure";
                case LineageNodeKind.CalculatedColumn:
                    return ((obj as ITabularTableObject)?.Table?.Name ?? "Table") + " · Calc Column";
                case LineageNodeKind.Column:
                    return ((obj as ITabularTableObject)?.Table?.Name ?? "Table") + " · Column";
                case LineageNodeKind.CalculatedTable:
                    return "Calculated Table";
                case LineageNodeKind.Table:
                    return "Table";
                case LineageNodeKind.SharedExpression:
                    return "Shared Expression";
                case LineageNodeKind.Partition:
                    var p = obj as Partition;
                    var mode = p is EntityPartition ? "Direct Lake Partition"
                        : p is MPartition ? "M Partition"
                        : "Partition";
                    return p?.Table != null ? p.Table.Name + " · " + mode : mode;
                default:
                    return obj.ObjectType.ToString();
            }
        }

        private static string GetExpressionText(ITabularNamedObject obj)
        {
            if (obj is IExpressionObject expr)
                return expr.Expression;
            return null;
        }

        private static bool IsDaxObject(ITabularNamedObject obj)
        {
            switch (obj.ObjectType)
            {
                case ObjectType.Measure:
                case ObjectType.Column:
                case ObjectType.Table:
                case ObjectType.CalculationGroupTable:
                case ObjectType.CalculationItem:
                case ObjectType.Function:
                case ObjectType.KPI:
                case ObjectType.TablePermission:
                    return true;
                default:
                    return false;
            }
        }
    }

    internal sealed class LineageEdge
    {
        public LineageNode From { get; }
        public LineageNode To { get; }
        public bool IsCircular { get; set; }
        public List<PointF> Waypoints { get; } = new List<PointF>();

        public LineageEdge(LineageNode from, LineageNode to, bool isCircular = false)
        {
            From = from;
            To = to;
            IsCircular = isCircular;
        }
    }

    internal sealed class LineageGraph
    {
        private const int HardMaxDepth = 20;
        private const int HardMaxNodes = 250;

        public LineageNode Root { get; }
        public List<LineageNode> Nodes { get; } = new List<LineageNode>();
        public List<LineageEdge> Edges { get; } = new List<LineageEdge>();
        public bool Truncated { get; private set; }

        private LineageGraph(LineageNode root)
        {
            Root = root;
            Nodes.Add(root);
        }

        public static LineageGraph Build(ITabularNamedObject rootObject, LineageDirection direction, int maxDepth)
        {
            if (rootObject == null || rootObject.IsRemoved) return null;

            var effectiveMaxDepth = maxDepth <= 0 ? HardMaxDepth : Math.Min(maxDepth, HardMaxDepth);
            var rootNode = new LineageNode(GetObjectKey(rootObject), rootObject, 0, isRoot: true);
            var graph = new LineageGraph(rootNode);

            var nodeByObj = new Dictionary<ITabularNamedObject, LineageNode>
            {
                [rootObject] = rootNode
            };
            var edgeKeys = new HashSet<(LineageNode From, LineageNode To)>();

            void AddEdge(LineageNode from, LineageNode to, bool circular = false)
            {
                if (from == null || to == null || ReferenceEquals(from, to)) return;
                if (edgeKeys.Add((from, to)))
                    graph.Edges.Add(new LineageEdge(from, to, circular));
            }

            // Upstream BFS (layer -1, -2, ...)
            if (direction == LineageDirection.Both || direction == LineageDirection.Upstream)
            {
                var queue = new Queue<(LineageNode Node, int Depth)>();
                var expanded = new HashSet<ITabularNamedObject> { rootObject };
                queue.Enqueue((rootNode, 0));

                while (queue.Count > 0)
                {
                    var (current, depth) = queue.Dequeue();
                    if (depth >= effectiveMaxDepth) continue;

                    foreach (var dep in GetUpstreamObjects(current.Target))
                    {
                        if (dep == null || dep.IsRemoved || ReferenceEquals(dep, current.Target)) continue;

                        if (nodeByObj.TryGetValue(dep, out var existing))
                        {
                            var circular = existing.Layer >= current.Layer;
                            AddEdge(existing, current, circular);
                            continue;
                        }

                        if (graph.Nodes.Count >= HardMaxNodes)
                        {
                            graph.Truncated = true;
                            break;
                        }

                        var nextNode = new LineageNode(GetObjectKey(dep), dep, -(depth + 1), isRoot: false);
                        nodeByObj[dep] = nextNode;
                        graph.Nodes.Add(nextNode);
                        AddEdge(nextNode, current);

                        if (expanded.Add(dep))
                            queue.Enqueue((nextNode, depth + 1));
                    }
                }
            }

            // Downstream BFS (layer +1, +2, ...)
            if (direction == LineageDirection.Both || direction == LineageDirection.Downstream)
            {
                var queue = new Queue<(LineageNode Node, int Depth)>();
                var expanded = new HashSet<ITabularNamedObject> { rootObject };
                queue.Enqueue((rootNode, 0));

                while (queue.Count > 0)
                {
                    var (current, depth) = queue.Dequeue();
                    if (depth >= effectiveMaxDepth) continue;

                    foreach (var consumer in GetDownstreamObjects(current.Target))
                    {
                        if (consumer == null || consumer.IsRemoved || ReferenceEquals(consumer, current.Target)) continue;

                        if (nodeByObj.TryGetValue(consumer, out var existing))
                        {
                            var circular = existing.Layer <= current.Layer;
                            AddEdge(current, existing, circular);
                            continue;
                        }

                        if (graph.Nodes.Count >= HardMaxNodes)
                        {
                            graph.Truncated = true;
                            break;
                        }

                        var nextNode = new LineageNode(GetObjectKey(consumer), consumer, depth + 1, isRoot: false);
                        nodeByObj[consumer] = nextNode;
                        graph.Nodes.Add(nextNode);
                        AddEdge(current, nextNode);

                        if (expanded.Add(consumer))
                            queue.Enqueue((nextNode, depth + 1));
                    }
                }
            }

            graph.RefineLayersLongestPath();
            graph.ComputeLayout();
            return graph;
        }

        /// <summary>
        /// Pushes every downstream node to the right of all its intermediate dependencies (longest-path layering)
        /// and every upstream node to the left of all its consumers, so flow always progresses strictly left-to-right.
        /// Only genuine cycles remain marked as circular.
        /// </summary>
        private void RefineLayersLongestPath()
        {
            var maxIterations = Math.Min(Nodes.Count, 40);

            // Downstream longest-path relaxation (layers > 0)
            for (var iter = 0; iter < maxIterations; iter++)
            {
                var changed = false;
                foreach (var edge in Edges)
                {
                    if (edge.From.Layer >= 0 && edge.To.Layer > 0 && edge.To.Layer <= edge.From.Layer)
                    {
                        edge.To.Layer = edge.From.Layer + 1;
                        changed = true;
                    }
                }
                if (!changed) break;
            }

            // Upstream longest-path relaxation (layers < 0)
            for (var iter = 0; iter < maxIterations; iter++)
            {
                var changed = false;
                foreach (var edge in Edges)
                {
                    if (edge.To.Layer <= 0 && edge.From.Layer < 0 && edge.From.Layer >= edge.To.Layer)
                    {
                        edge.From.Layer = edge.To.Layer - 1;
                        changed = true;
                    }
                }
                if (!changed) break;
            }

            // Recompute circular flags strictly after longest-path layering
            foreach (var edge in Edges)
            {
                edge.IsCircular = edge.From.Layer >= edge.To.Layer;
            }
        }

        private static IEnumerable<ITabularNamedObject> GetUpstreamObjects(ITabularNamedObject obj)
        {
            var yielded = new HashSet<ITabularNamedObject>();

            // Unified DAX dependency rule (same as Measures/Columns/Calculated Tables/Functions)
            if (obj is IDaxDependantObject depObj)
            {
                var deps = new List<ITabularNamedObject>();
                var tablesWithReferencedColumns = new HashSet<Table>();

                foreach (var kvp in depObj.DependsOn)
                {
                    if (kvp.Value != null && kvp.Value.All(l =>
                        l.property == DAXProperty.DefaultDetailRowsExpression ||
                        l.property == DAXProperty.DetailRowsExpression))
                    {
                        continue;
                    }
                    if (kvp.Key is ITabularNamedObject named)
                    {
                        deps.Add(named);
                        if (named is Column col && col.Table != null)
                            tablesWithReferencedColumns.Add(col.Table);
                    }
                }

                foreach (var named in deps)
                {
                    // Skip regular tables when one or more of their columns are already in the upstream dependencies
                    // (columns already display their owning table name as subtitle). Keep CalculatedTables since they have DAX.
                    if (named is Table tbl && !(tbl is CalculatedTable) && tablesWithReferencedColumns.Contains(tbl))
                        continue;

                    if (yielded.Add(named))
                        yield return named;
                }
            }

            // Non-calculated columns (DataColumn / CalculatedTableColumn) originate from their owning Table,
            // enabling full end-to-end upstream lineage: Shared Expression -> Table -> Column -> Measure.
            if (obj is Column sourceCol && !(sourceCol is CalculatedColumn) && sourceCol.Table != null)
            {
                if (yielded.Add(sourceCol.Table))
                    yield return sourceCol.Table;
            }

            // Shared Expressions referenced by another Shared Expression (M code)
            if (obj is NamedExpression namedExpr && namedExpr.Model != null && !string.IsNullOrWhiteSpace(namedExpr.Expression))
            {
                foreach (var other in namedExpr.Model.Expressions)
                {
                    if (ReferenceEquals(other, namedExpr) || string.IsNullOrEmpty(other.Name)) continue;
                    if (ReferencesMIdentifier(namedExpr.Expression, other.Name) && yielded.Add(other))
                        yield return other;
                }
            }

            // Shared Expressions directly referenced by a regular Table (via its Partitions or RefreshPolicy SourceExpression),
            // without inserting intermediate Partition cards.
            if (obj is Table regularTable && !(regularTable is CalculatedTable) && regularTable.Model != null)
            {
                foreach (var shared in GetSharedExpressionsReferencedByTable(regularTable))
                {
                    if (yielded.Add(shared))
                        yield return shared;
                }
            }
        }

        private static IEnumerable<ITabularNamedObject> GetDownstreamObjects(ITabularNamedObject obj)
        {
            var yielded = new HashSet<ITabularNamedObject>();

            // Unified DAX consumer rule (same as Measures/Columns/Tables/Functions)
            if (obj is IDaxObject daxObj)
            {
                foreach (var r in daxObj.ReferencedBy)
                {
                    if (r is ITabularNamedObject named && yielded.Add(named))
                        yield return named;
                }
            }

            // Downstream of a Shared Expression: other Shared Expressions and Tables referencing it directly
            // (same direct-object rule as DAX objects, without Partition hops or exploding all table columns).
            if (obj is NamedExpression sharedExpr && sharedExpr.Model != null && !string.IsNullOrEmpty(sharedExpr.Name))
            {
                foreach (var other in sharedExpr.Model.Expressions)
                {
                    if (ReferenceEquals(other, sharedExpr) || string.IsNullOrWhiteSpace(other.Expression)) continue;
                    if (ReferencesMIdentifier(other.Expression, sharedExpr.Name) && yielded.Add(other))
                        yield return other;
                }

                foreach (var tbl in sharedExpr.Model.Tables)
                {
                    if (tbl is CalculatedTable) continue;
                    if (TableReferencesSharedExpression(tbl, sharedExpr) && yielded.Add(tbl))
                        yield return tbl;
                }
            }
        }

        private static IEnumerable<NamedExpression> GetSharedExpressionsReferencedByTable(Table table)
        {
            var sharedExprs = table.Model.Expressions.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
            if (sharedExprs.Count == 0) yield break;

            foreach (var shared in sharedExprs)
            {
                if (TableReferencesSharedExpression(table, shared))
                    yield return shared;
            }
        }

        private static bool TableReferencesSharedExpression(Table table, NamedExpression sharedExpr)
        {
            if (table == null || sharedExpr == null || string.IsNullOrEmpty(sharedExpr.Name))
                return false;

            foreach (var partition in table.Partitions)
            {
                if (partition is EntityPartition ep && ReferenceEquals(ep.ExpressionSource, sharedExpr))
                    return true;
                if (!string.IsNullOrWhiteSpace(partition.Expression) &&
                    ReferencesMIdentifier(partition.Expression, sharedExpr.Name))
                    return true;
            }

            return !string.IsNullOrWhiteSpace(table.SourceExpression) &&
                   ReferencesMIdentifier(table.SourceExpression, sharedExpr.Name);
        }

        /// <summary>
        /// Checks whether an M (Power Query) expression references <paramref name="identifier"/> as either
        /// a bare identifier or a quoted <c>#"..."</c> identifier, ignoring comments and string literals.
        /// </summary>
        internal static bool ReferencesMIdentifier(string mCode, string identifier)
        {
            if (string.IsNullOrEmpty(mCode) || string.IsNullOrEmpty(identifier)) return false;
            var len = mCode.Length;
            var idLen = identifier.Length;
            var i = 0;

            while (i < len)
            {
                var c = mCode[i];

                // Single-line comment //
                if (c == '/' && i + 1 < len && mCode[i + 1] == '/')
                {
                    i += 2;
                    while (i < len && mCode[i] != '\n') i++;
                    continue;
                }

                // Multi-line comment /* ... */
                if (c == '/' && i + 1 < len && mCode[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < len && !(mCode[i] == '*' && mCode[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }

                // Quoted M identifier #"..."
                if (c == '#' && i + 1 < len && mCode[i + 1] == '"')
                {
                    i += 2;
                    var start = i;
                    var hasEscapedQuote = false;
                    while (i < len)
                    {
                        if (mCode[i] == '"')
                        {
                            if (i + 1 < len && mCode[i + 1] == '"')
                            {
                                hasEscapedQuote = true;
                                i += 2;
                                continue;
                            }
                            break;
                        }
                        i++;
                    }
                    var raw = mCode.Substring(start, i - start);
                    var unescaped = hasEscapedQuote ? raw.Replace("\"\"", "\"") : raw;
                    if (string.Equals(unescaped, identifier, StringComparison.Ordinal))
                        return true;
                    i++;
                    continue;
                }

                // Regular string literal "..."
                if (c == '"')
                {
                    i++;
                    while (i < len)
                    {
                        if (mCode[i] == '"')
                        {
                            if (i + 1 < len && mCode[i + 1] == '"') { i += 2; continue; }
                            i++;
                            break;
                        }
                        i++;
                    }
                    continue;
                }

                // Bare identifier
                if (IsMIdentifierStart(c))
                {
                    var start = i;
                    i++;
                    while (i < len && IsMIdentifierPart(mCode[i])) i++;
                    if (i - start == idLen && string.Compare(mCode, start, identifier, 0, idLen, StringComparison.Ordinal) == 0)
                        return true;
                    continue;
                }

                i++;
            }

            return false;
        }

        private static bool IsMIdentifierStart(char c) => char.IsLetter(c) || c == '_';
        private static bool IsMIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.';

        private static string GetObjectKey(ITabularNamedObject obj) =>
            obj.ObjectType + ":" + ((obj as IDaxObject)?.DaxObjectFullName ?? obj.Name ?? obj.GetHashCode().ToString());

        private sealed class LayoutSlot
        {
            public int Layer { get; }
            public LineageNode Node { get; }
            public LineageEdge LongEdge { get; }
            public bool IsVirtual => Node == null;
            public float CenterY { get; set; }
            public List<LayoutSlot> Incoming { get; } = new List<LayoutSlot>();
            public List<LayoutSlot> Outgoing { get; } = new List<LayoutSlot>();

            public LayoutSlot(LineageNode node)
            {
                Layer = node.Layer;
                Node = node;
            }

            public LayoutSlot(int layer, LineageEdge longEdge)
            {
                Layer = layer;
                LongEdge = longEdge;
            }
        }

        public void ComputeLayout()
        {
            const float columnSpacing = 285f;
            const float nodeWidth = 216f;
            const float nodeHeight = 56f;
            const float nodeGap = 24f;
            const float virtualHeight = 14f;
            const float virtualGap = 16f;

            foreach (var n in Nodes)
            {
                n.Size = new SizeF(nodeWidth, nodeHeight);
                n.HasManualPosition = false;
            }

            foreach (var e in Edges)
                e.Waypoints.Clear();

            var nodeSlots = Nodes.ToDictionary(n => n, n => new LayoutSlot(n));
            var allSlots = new List<LayoutSlot>(nodeSlots.Values);
            var edgeChains = new Dictionary<LineageEdge, List<LayoutSlot>>();

            // Insert Sugiyama virtual routing slots in intermediate layers for long edges (span > 1)
            foreach (var edge in Edges)
            {
                if (edge.IsCircular) continue;
                var fromSlot = nodeSlots[edge.From];
                var toSlot = nodeSlots[edge.To];
                var span = edge.To.Layer - edge.From.Layer;

                if (span <= 1)
                {
                    fromSlot.Outgoing.Add(toSlot);
                    toSlot.Incoming.Add(fromSlot);
                }
                else
                {
                    var chain = new List<LayoutSlot>(span - 1);
                    var prev = fromSlot;
                    for (var layer = edge.From.Layer + 1; layer < edge.To.Layer; layer++)
                    {
                        var virt = new LayoutSlot(layer, edge);
                        allSlots.Add(virt);
                        chain.Add(virt);
                        prev.Outgoing.Add(virt);
                        virt.Incoming.Add(prev);
                        prev = virt;
                    }
                    prev.Outgoing.Add(toSlot);
                    toSlot.Incoming.Add(prev);
                    edgeChains[edge] = chain;
                }
            }

            var layerMap = allSlots
                .GroupBy(s => s.Layer)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(s => s.IsVirtual ? 1 : (s.Node.IsRoot ? 0 : 2))
                          .ThenBy(s => s.IsVirtual ? 0 : (int)s.Node.Kind)
                          .ThenBy(s => s.IsVirtual ? s.LongEdge.From.Title : s.Node.Subtitle, StringComparer.OrdinalIgnoreCase)
                          .ThenBy(s => s.IsVirtual ? s.LongEdge.To.Title : s.Node.Title, StringComparer.OrdinalIgnoreCase)
                          .ToList());

            var sortedLayers = layerMap.Keys.OrderBy(k => k).ToList();

            float SlotHeight(LayoutSlot slot) => slot.IsVirtual ? virtualHeight : nodeHeight;
            float GapBetween(LayoutSlot a, LayoutSlot b) => (a.IsVirtual || b.IsVirtual) ? virtualGap : nodeGap;

            void AssignCoordinates()
            {
                foreach (var layerKey in sortedLayers)
                {
                    var list = layerMap[layerKey];
                    var x = layerKey * columnSpacing;
                    var totalHeight = 0f;
                    for (var i = 0; i < list.Count; i++)
                    {
                        totalHeight += SlotHeight(list[i]);
                        if (i > 0) totalHeight += GapBetween(list[i - 1], list[i]);
                    }

                    var cursorY = -totalHeight / 2f;
                    for (var i = 0; i < list.Count; i++)
                    {
                        var slot = list[i];
                        var h = SlotHeight(slot);
                        slot.CenterY = cursorY + h / 2f;
                        if (!slot.IsVirtual)
                            slot.Node.Position = new PointF(x, cursorY);

                        cursorY += h;
                        if (i + 1 < list.Count)
                            cursorY += GapBetween(slot, list[i + 1]);
                    }
                }
            }

            AssignCoordinates();

            // Bidirectional Sugiyama barycenter sweeps to minimize crossings and place long-edge lanes clear of cards
            for (var sweep = 0; sweep < 4; sweep++)
            {
                // Left-to-right sweep
                for (var i = 1; i < sortedLayers.Count; i++)
                {
                    var layerKey = sortedLayers[i];
                    layerMap[layerKey] = layerMap[layerKey]
                        .OrderBy(s => s.Incoming.Count > 0 ? s.Incoming.Average(p => p.CenterY) : s.CenterY)
                        .ThenBy(s => s.IsVirtual ? 0 : 1)
                        .ThenBy(s => s.IsVirtual ? s.LongEdge.From.Title : s.Node.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                AssignCoordinates();

                // Right-to-left sweep
                for (var i = sortedLayers.Count - 2; i >= 0; i--)
                {
                    var layerKey = sortedLayers[i];
                    layerMap[layerKey] = layerMap[layerKey]
                        .OrderBy(s => s.Outgoing.Count > 0 ? s.Outgoing.Average(n => n.CenterY) : s.CenterY)
                        .ThenBy(s => s.IsVirtual ? 0 : 1)
                        .ThenBy(s => s.IsVirtual ? s.LongEdge.To.Title : s.Node.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                AssignCoordinates();
            }

            // Record explicit lane entry/exit waypoints for every long edge so lines glide cleanly across intermediate columns
            foreach (var kvp in edgeChains)
            {
                var edge = kvp.Key;
                foreach (var virt in kvp.Value)
                {
                    var colLeft = virt.Layer * columnSpacing;
                    var colRight = colLeft + nodeWidth;
                    edge.Waypoints.Add(new PointF(colLeft, virt.CenterY));
                    edge.Waypoints.Add(new PointF(colRight, virt.CenterY));
                }
            }
        }

        public RectangleF GetBounds()
        {
            if (Nodes.Count == 0) return RectangleF.Empty;
            var minX = Nodes.Min(n => n.Bounds.Left);
            var minY = Nodes.Min(n => n.Bounds.Top);
            var maxX = Nodes.Max(n => n.Bounds.Right);
            var maxY = Nodes.Max(n => n.Bounds.Bottom);
            return RectangleF.FromLTRB(minX, minY, maxX, maxY);
        }
    }
}
