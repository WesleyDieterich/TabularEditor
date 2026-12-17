using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.Lineage;

namespace TabularEditor
{
    [TestClass]
    public class LineageGraphTests
    {
        [TestMethod]
        public void LongEdgeWaypointsStayClearOfIntermediateNodes()
        {
            var handler = new TabularModelHandler("AdventureWorks.bim");
            var table = handler.Model.Tables.First();
            var m1 = table.AddMeasure("M_Base", "1");
            var m2 = table.AddMeasure("M_Mid", "[M_Base] + 1");
            var m3 = table.AddMeasure("M_Top", "DIVIDE([M_Mid], [M_Base])");

            var graph = LineageGraph.Build(m3, LineageDirection.Upstream, maxDepth: 0);

            var n1 = graph.Nodes.Single(n => ReferenceEquals(n.Target, m1));
            var n2 = graph.Nodes.Single(n => ReferenceEquals(n.Target, m2));
            var n3 = graph.Nodes.Single(n => ReferenceEquals(n.Target, m3));

            Assert.IsTrue(n1.Layer < n2.Layer && n2.Layer < n3.Layer);

            var longEdge = graph.Edges.Single(e => ReferenceEquals(e.From, n1) && ReferenceEquals(e.To, n3));
            Assert.AreEqual(2, longEdge.Waypoints.Count);

            var laneY = longEdge.Waypoints[0].Y;
            Assert.IsTrue(
                laneY < n2.Bounds.Top || laneY > n2.Bounds.Bottom,
                $"Long edge lane Y ({laneY}) overlaps intermediate node bounds [{n2.Bounds.Top}, {n2.Bounds.Bottom}].");
        }

        [TestMethod]
        public void SharedExpressionFollowsUnifiedDirectDependencyRule()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var table = model.AddTable("Sales");
            var col = table.AddDataColumn("Amount");
            var shared = model.AddExpression("BaseQuery");
            shared.Expression = "let Source = 1 in Source";

            var mPartition = MPartition.CreateNew(table);
            mPartition.Expression = "let Source = BaseQuery in Source";

            var colMeasure = table.AddMeasure("M_UsesColumn", $"COUNT({col.DaxObjectFullName})");

            var graph = LineageGraph.Build(shared, LineageDirection.Downstream, maxDepth: 0);

            Assert.IsFalse(graph.Nodes.Any(n => n.Kind == LineageNodeKind.Partition),
                "Shared expression lineage should connect directly to Tables without intermediate Partition nodes.");
            Assert.IsTrue(graph.Nodes.Any(n => ReferenceEquals(n.Target, table)),
                "Shared expression lineage should include the Table referencing it.");
            Assert.IsTrue(graph.Nodes.Any(n => ReferenceEquals(n.Target, colMeasure)),
                "Downstream traversal from Table should continue via standard DAX ReferencedBy.");
        }

        [TestMethod]
        public void MeasureUpstreamTracesThroughColumnAndTableToSharedExpression()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var table = model.AddTable("notas_clientes");
            var col = table.AddDataColumn("Valor Total");
            var shared = model.AddExpression("GoldLakeUrl");
            shared.Expression = "\"https://example.invalid\"";

            var mPartition = MPartition.CreateNew(table);
            mPartition.Expression = "let Source = GoldLakeUrl in Source";

            var measure = table.AddMeasure("Receita", $"SUM({col.DaxObjectFullName})");

            var graph = LineageGraph.Build(measure, LineageDirection.Upstream, maxDepth: 0);

            var nShared = graph.Nodes.SingleOrDefault(n => ReferenceEquals(n.Target, shared));
            var nTable = graph.Nodes.SingleOrDefault(n => ReferenceEquals(n.Target, table));
            var nCol = graph.Nodes.SingleOrDefault(n => ReferenceEquals(n.Target, col));
            var nMeasure = graph.Nodes.SingleOrDefault(n => ReferenceEquals(n.Target, measure));

            Assert.IsNotNull(nShared, "Shared expression GoldLakeUrl should appear upstream of the measure.");
            Assert.IsNotNull(nTable, "Owning table notas_clientes should appear upstream of its column.");
            Assert.IsNotNull(nCol);
            Assert.IsNotNull(nMeasure);

            Assert.IsTrue(graph.Edges.Any(e => ReferenceEquals(e.From, nShared) && ReferenceEquals(e.To, nTable)));
            Assert.IsTrue(graph.Edges.Any(e => ReferenceEquals(e.From, nTable) && ReferenceEquals(e.To, nCol)));
            Assert.IsTrue(graph.Edges.Any(e => ReferenceEquals(e.From, nCol) && ReferenceEquals(e.To, nMeasure)));
        }
    }
}
