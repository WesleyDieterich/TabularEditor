using System;
using System.Drawing;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.ModelDiagram;

namespace TabularEditor
{
    [TestClass]
    public class ModelDiagramTests
    {
        private string folder;

        [TestInitialize]
        public void Init()
        {
            folder = Path.Combine(Path.GetTempPath(), "te-diagram-tests-" + Guid.NewGuid().ToString("N"));
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        private static DiagramGraph LoadGraph(out TabularModelHandler handler)
        {
            handler = new TabularModelHandler("AdventureWorks.bim");
            var graph = DiagramGraph.Build(handler.Model);
            foreach (var node in graph.Nodes)
                node.FitHeight();
            return graph;
        }

        [TestMethod]
        public void GraphHasOneEdgePerRelationship()
        {
            var graph = LoadGraph(out var handler);
            var model = handler.Model;

            Assert.AreEqual(model.Tables.Count, graph.Nodes.Count);
            Assert.AreEqual(model.Relationships.Count, graph.Edges.Count);
            foreach (var edge in graph.Edges)
            {
                Assert.AreSame(edge.Relationship.FromColumn.Table, edge.From.Table);
                Assert.AreSame(edge.Relationship.ToColumn.Table, edge.To.Table);
            }
        }

        [TestMethod]
        public void RelationshipColumnsArePinnedToTheTop()
        {
            var graph = LoadGraph(out _);
            foreach (var node in graph.Nodes)
            {
                var firstNonKey = node.Fields.TakeWhile(f => f.IsKey).Count();
                Assert.IsFalse(node.Fields.Skip(firstNonKey).Any(f => f.IsKey), $"Key fields of {node.Table.Name} are not all at the top.");
            }
            var keyColumns = graph.Edges.SelectMany(e => new[] { e.Relationship.FromColumn, e.Relationship.ToColumn });
            foreach (var column in keyColumns)
                Assert.IsTrue(graph.Find(column.Table).Fields.Single(f => f.Object == column).IsKey);
        }

        [TestMethod]
        public void AutoLayoutIsDeterministicAndHasNoOverlaps()
        {
            var first = LoadGraph(out _);
            AutoLayout.Arrange(first, first.Nodes.ToList());
            var second = LoadGraph(out _);
            AutoLayout.Arrange(second, second.Nodes.ToList());

            var positions = first.Nodes.ToDictionary(n => n.Table.Name, n => n.Location);
            foreach (var node in second.Nodes)
                Assert.AreEqual(positions[node.Table.Name], node.Location, node.Table.Name);

            var nodes = first.Nodes.ToList();
            for (var i = 0; i < nodes.Count; i++)
                for (var j = i + 1; j < nodes.Count; j++)
                    Assert.IsFalse(nodes[i].Bounds.IntersectsWith(nodes[j].Bounds),
                        $"{nodes[i].Table.Name} overlaps {nodes[j].Table.Name}");
        }

        [TestMethod]
        public void AutoLayoutPutsNewTablesBelowPlacedOnes()
        {
            var graph = LoadGraph(out _);
            var placed = graph.Nodes.Take(3).ToList();
            for (var i = 0; i < placed.Count; i++) placed[i].Location = new PointF(i * 300, 0);
            var rest = graph.Nodes.Skip(3).ToList();

            AutoLayout.Arrange(graph, rest);

            Assert.AreEqual(new PointF(0, 0), placed[0].Location, "Placed tables must not move.");
            var bottom = placed.Max(n => n.Bounds.Bottom);
            Assert.IsTrue(rest.All(n => n.Location.Y >= bottom), "New tables must go below the placed ones.");
        }

        [TestMethod]
        public void LayoutRoundTrips()
        {
            const string key = "file:C:\\models\\Sales.bim";
            var file = new DiagramLayoutFile();
            file.Layouts.Add(new DiagramLayout
            {
                Zoom = 0.75f, ScrollX = 10, ScrollY = -20,
                Nodes = { new DiagramNodeLayout { Table = "Sales", LineageTag = "abc", X = 1.5f, Y = 2.5f } },
            });

            Assert.IsTrue(DiagramLayoutStore.Save(key, file, folder));
            var loaded = DiagramLayoutStore.Load(key, folder);

            Assert.IsNotNull(loaded);
            var layout = loaded.Layouts.Single();
            Assert.AreEqual(0.75f, layout.Zoom);
            Assert.AreEqual(-20f, layout.ScrollY);
            var node = layout.Nodes.Single();
            Assert.AreEqual("Sales", node.Table);
            Assert.AreEqual(2.5f, node.Y);
        }

        [TestMethod]
        public void EachModelGetsItsOwnFile()
        {
            Assert.AreNotEqual(DiagramLayoutStore.GetPath("file:C:\\a.bim", folder), DiagramLayoutStore.GetPath("file:C:\\b.bim", folder));
            // Windows paths are case-insensitive, so the same model opened with different casing shares its layout.
            Assert.AreEqual(DiagramLayoutStore.GetPath("file:C:\\A.bim", folder), DiagramLayoutStore.GetPath("file:c:\\a.bim", folder));
        }

        [TestMethod]
        public void MissingDamagedOrForeignFilesFallBackToNull()
        {
            Assert.IsNull(DiagramLayoutStore.Load("file:C:\\missing.bim", folder));

            const string key = "file:C:\\damaged.bim";
            Directory.CreateDirectory(folder);
            File.WriteAllText(DiagramLayoutStore.GetPath(key, folder), "{ not json");
            Assert.IsNull(DiagramLayoutStore.Load(key, folder));

            // A file whose stored key is a different model (a hash collision) must not be used.
            const string other = "file:C:\\other.bim";
            DiagramLayoutStore.Save(other, new DiagramLayoutFile(), folder);
            File.Copy(DiagramLayoutStore.GetPath(other, folder), DiagramLayoutStore.GetPath(key, folder), overwrite: true);
            Assert.IsNull(DiagramLayoutStore.Load(key, folder));
        }

        [TestMethod]
        public void CustomLayoutShowsOnlyItsTablesAndTheirRelationships()
        {
            var handler = new TabularModelHandler("AdventureWorks.bim");
            var layout = new DiagramLayout { Name = "Sales" };
            layout.Add("Internet Sales", null);
            layout.Add("Customer", null);
            layout.Add("Product Category", null);

            var graph = DiagramGraph.Build(handler.Model, t => layout.Includes(t.Name, t.LineageTag));

            CollectionAssert.AreEquivalent(new[] { "Customer", "Internet Sales", "Product Category" }, graph.Nodes.Select(n => n.Table.Name).ToList());
            Assert.IsTrue(graph.Edges.Count > 0);
            Assert.IsTrue(graph.Edges.All(e => graph.Nodes.Contains(e.From) && graph.Nodes.Contains(e.To)),
                "Relationships to tables outside the layout must be left out.");
            Assert.IsTrue(new DiagramLayout().Includes("Anything", null), "\"All tables\" includes every table.");
        }

        [TestMethod]
        public void AddingAndRemovingTablesFromALayout()
        {
            var layout = new DiagramLayout { Name = "Custom" };
            Assert.IsTrue(layout.Add("Sales", "tag"));
            Assert.IsFalse(layout.Add("Sales renamed", "tag"), "The same table (by lineage tag) is not added twice.");
            Assert.IsFalse(layout.Find("Sales", "tag").IsPlaced, "New tables wait for auto-layout.");

            Assert.IsTrue(layout.Remove("Sales", "tag"));
            Assert.AreEqual(0, layout.Nodes.Count);

            var all = new DiagramLayout();
            all.Nodes.Add(new DiagramNodeLayout { Table = "Sales" });
            Assert.IsFalse(all.Remove("Sales", null), "Tables cannot be removed from \"All tables\".");
        }

        [TestMethod]
        public void LayoutNamesAreUniqueAndAllTablesIsProtected()
        {
            var file = new DiagramLayoutFile();
            var first = file.AddLayout();
            var second = file.AddLayout();

            Assert.AreEqual(DiagramLayout.AllTables, file.Layouts[0].Name, "\"All tables\" is created first.");
            Assert.AreEqual("Layout 1", first.Name);
            Assert.AreEqual("Layout 2", second.Name);

            Assert.IsNotNull(file.ValidateName(second, "layout 1"), "Names are unique, ignoring case.");
            Assert.IsNotNull(file.ValidateName(second, "  "));
            Assert.IsNotNull(file.ValidateName(file.AllTablesLayout, "Renamed"));
            Assert.IsNull(file.ValidateName(second, "Layout 2"), "Keeping its own name is fine.");
            Assert.IsNull(file.ValidateName(second, "Finance"));

            Assert.IsFalse(file.Remove(file.AllTablesLayout));
            Assert.IsTrue(file.Remove(first));
            Assert.AreEqual("Layout 1", file.AddLayout().Name, "Freed names are reused.");
        }

        [TestMethod]
        public void UnplacedTablesSurviveSaving()
        {
            const string key = "file:C:\\models\\Unplaced.bim";
            var file = new DiagramLayoutFile();
            var custom = file.AddLayout();
            custom.Add("Sales", null);
            custom.Nodes[0].Collapsed = true;
            custom.Nodes[0].Width = 300;

            DiagramLayoutStore.Save(key, file, folder);
            var loaded = DiagramLayoutStore.Load(key, folder).Find("Layout 1").Nodes.Single();

            Assert.IsFalse(loaded.IsPlaced);
            Assert.IsTrue(loaded.Collapsed);
            Assert.AreEqual(300f, loaded.Width);
        }

        [TestMethod]
        public void RelatedTablesFollowRelationshipsBothWays()
        {
            var handler = new TabularModelHandler("AdventureWorks.bim");
            var geography = handler.Model.Tables["Geography"];

            var related = DiagramGraph.RelatedTables(geography).Select(t => t.Name).ToList();

            CollectionAssert.Contains(related, "Customer", "Many side pointing at Geography.");
            CollectionAssert.Contains(related, "Sales Territory", "One side Geography points at.");
            CollectionAssert.DoesNotContain(related, "Geography");
            Assert.AreEqual(related.Count, related.Distinct().Count());
        }

        [TestMethod]
        public void CollapsedCardsShowKeyFieldsAndKeepTheCustomHeight()
        {
            var graph = LoadGraph(out _);
            var node = graph.Nodes.First(n => n.Fields.Count(f => f.IsKey) >= 1 && n.Fields.Count > 5);
            var keys = node.Fields.Count(f => f.IsKey);

            node.HasCustomSize = true;
            node.CustomHeight = 400;
            node.FitHeight();
            Assert.AreEqual(400f, node.Size.Height);

            node.Collapsed = true;
            node.FitHeight();
            Assert.AreEqual(keys, node.DisplayFields.Count);
            Assert.AreEqual(CardMetrics.HeightFor(keys), node.Size.Height);

            node.Collapsed = false;
            node.FitHeight();
            Assert.AreEqual(400f, node.Size.Height, "Expanding restores the height the user chose.");
        }

        [TestMethod]
        public void ShortCardsShowAMoreRow()
        {
            var graph = LoadGraph(out _);
            var node = graph.Nodes.First(n => n.Fields.Count > 6);
            node.HasCustomSize = true;
            node.CustomHeight = CardMetrics.HeaderHeight + 4 * CardMetrics.RowHeight + CardMetrics.Padding;
            node.FitHeight();

            var rows = node.VisibleFieldRows(out var hasMore);

            Assert.IsTrue(hasMore);
            Assert.AreEqual(3, rows, "Four rows fit: three fields and the \"+ N more\" row.");
        }

        private static Column Col(Model model, string table, string column) => model.Tables[table].Columns[column];

        [TestMethod]
        public void InvalidRelationshipsAreRejected()
        {
            var model = new TabularModelHandler("AdventureWorks.bim").Model;

            Assert.IsNotNull(RelationshipEdits.Validate(new RelationshipSpec { Column1 = Col(model, "Customer", "CustomerKey") }), "Both columns are required.");
            Assert.IsNotNull(RelationshipEdits.Validate(new RelationshipSpec
            { Column1 = Col(model, "Customer", "CustomerKey"), Column2 = Col(model, "Customer", "GeographyKey") }), "Same table.");
            Assert.IsNotNull(RelationshipEdits.Validate(new RelationshipSpec
            { Column1 = Col(model, "Customer", "CustomerKey"), Column2 = Col(model, "Product", "Color") }), "Different data types.");

            var existing = model.Relationships.OfType<SingleColumnRelationship>().First();
            var duplicate = new RelationshipSpec { Column1 = existing.ToColumn, Column2 = existing.FromColumn };
            Assert.IsNotNull(RelationshipEdits.Validate(duplicate), "The same pair of columns, either way round, is a duplicate.");
            Assert.IsNull(RelationshipEdits.Validate(RelationshipSpec.From(existing), existing), "Editing a relationship is not a duplicate of itself.");

            var security = RelationshipSpec.From(existing);
            security.SecurityFiltering = SecurityFilteringBehavior.BothDirections;
            security.CrossFiltering = CrossFilteringBehavior.OneDirection;
            Assert.IsNotNull(RelationshipEdits.Validate(security, existing), "Security filtering both ways needs cross filtering both ways.");
        }

        [TestMethod]
        public void OneToManyIsStoredWithTheManySideAsFrom()
        {
            var model = new TabularModelHandler("AdventureWorks.bim").Model;
            var spec = new RelationshipSpec
            {
                Column1 = Col(model, "Customer", "CustomerKey"),
                Column2 = Col(model, "Internet Sales", "CustomerKey"),
                Cardinality = RelationshipCardinality.OneToMany,
            };

            Assert.AreSame(spec.Column2, spec.FromColumn);
            Assert.AreSame(spec.Column1, spec.ToColumn);
            Assert.AreEqual(RelationshipEndCardinality.Many, spec.FromCardinality);
            Assert.AreEqual(RelationshipEndCardinality.One, spec.ToCardinality);

            spec.Cardinality = RelationshipCardinality.ManyToMany;
            Assert.AreEqual(RelationshipEndCardinality.Many, spec.ToCardinality);
            spec.Cardinality = RelationshipCardinality.OneToOne;
            Assert.AreEqual(RelationshipEndCardinality.One, spec.FromCardinality);
        }

        [TestMethod]
        public void NewRelationshipBetweenAlreadyRelatedTablesStartsInactive()
        {
            var model = new TabularModelHandler("AdventureWorks.bim").Model;
            var active = model.Relationships.OfType<SingleColumnRelationship>().First(r => r.IsActive);
            var a = active.FromColumn.Table;
            var b = active.ToColumn.Table;

            Assert.IsTrue(RelationshipEdits.ConflictsWithActiveRelationship(a, b));
            Assert.IsTrue(RelationshipEdits.ConflictsWithActiveRelationship(b, a));
            Assert.IsFalse(RelationshipEdits.ConflictsWithActiveRelationship(a, b, active), "The relationship being edited does not conflict with itself.");

            var other = a.Columns.First(c => c != active.FromColumn && b.Columns.Any(d => d.DataType == c.DataType));
            var target = b.Columns.First(d => d.DataType == other.DataType && d != active.ToColumn);
            Assert.IsFalse(RelationshipEdits.Suggest(other, target).IsActive);
        }

        [TestMethod]
        public void CreatingAndEditingAreSingleUndoSteps()
        {
            var handler = new TabularModelHandler("AdventureWorks.bim");
            var model = handler.Model;
            var before = model.Relationships.Count;
            var spec = new RelationshipSpec
            {
                Column1 = Col(model, "Customer", "CustomerKey"),
                Column2 = Col(model, "Product", "ProductKey"),
                Cardinality = RelationshipCardinality.ManyToMany,
                CrossFiltering = CrossFilteringBehavior.BothDirections,
                IsActive = false,
            };
            Assert.IsNull(RelationshipEdits.Validate(spec), RelationshipEdits.Validate(spec));

            var created = RelationshipEdits.Create(spec);
            Assert.AreEqual(before + 1, model.Relationships.Count);
            Assert.AreSame(spec.Column1, created.FromColumn);
            Assert.AreEqual(RelationshipEndCardinality.Many, created.ToCardinality);
            Assert.AreEqual(CrossFilteringBehavior.BothDirections, created.CrossFilteringBehavior);
            Assert.IsFalse(created.IsActive);

            var edit = RelationshipSpec.From(created);
            edit.Cardinality = RelationshipCardinality.ManyToOne;
            edit.CrossFiltering = CrossFilteringBehavior.OneDirection;
            RelationshipEdits.Update(created, edit);
            Assert.AreEqual(RelationshipEndCardinality.One, created.ToCardinality);
            Assert.AreEqual(CrossFilteringBehavior.OneDirection, created.CrossFilteringBehavior);

            handler.UndoManager.Undo();
            Assert.AreEqual(RelationshipEndCardinality.Many, created.ToCardinality, "One undo reverts the whole edit.");
            Assert.AreEqual(CrossFilteringBehavior.BothDirections, created.CrossFilteringBehavior);

            handler.UndoManager.Undo();
            Assert.AreEqual(before, model.Relationships.Count, "One undo removes the created relationship.");
        }

        [TestMethod]
        public void DeployableModelHasNoAmbiguousPaths()
        {
            // AdventureWorks deploys to Analysis Services, which rejects ambiguous filter paths.
            // Several fact tables sharing Date, Product, etc. form loops, but not ambiguity.
            var model = new TabularModelHandler("AdventureWorks.bim").Model;
            var found = RelationshipEdits.FindAmbiguities(model);
            Assert.AreEqual(0, found.Count, found.FirstOrDefault()?.Describe());
        }

        [TestMethod]
        public void ActivatingAnyInactiveRelationshipIsRejected()
        {
            // Every inactive relationship in AdventureWorks is inactive because activating it
            // would give some table two filter paths to another.
            var model = new TabularModelHandler("AdventureWorks.bim").Model;
            var inactive = model.Relationships.OfType<SingleColumnRelationship>().Where(r => !r.IsActive).ToList();
            Assert.IsTrue(inactive.Count > 0);
            foreach (var r in inactive)
            {
                var spec = RelationshipSpec.From(r);
                spec.IsActive = true;
                Assert.IsNotNull(RelationshipEdits.FindNewAmbiguity(spec, r), r.Name);
            }
        }

        [TestMethod]
        public void BothDirectionsOnASharedDimensionIsAmbiguous()
        {
            // Date filters Reseller Sales directly. Filtering Product from Internet Sales would add
            // a second route: Date → Internet Sales → Product → Reseller Sales.
            var model = new TabularModelHandler("AdventureWorks.bim").Model;
            var toProduct = model.Relationships.OfType<SingleColumnRelationship>()
                .Single(r => r.IsActive && r.FromColumn.Table.Name == "Internet Sales" && r.ToColumn.Table.Name == "Product");

            var spec = RelationshipSpec.From(toProduct);
            spec.CrossFiltering = CrossFilteringBehavior.BothDirections;
            var message = RelationshipEdits.FindNewAmbiguity(spec, toProduct);

            Assert.IsNotNull(message);
            StringAssert.Contains(message, "Reseller Sales");
            spec.IsActive = false;
            Assert.IsNull(RelationshipEdits.FindNewAmbiguity(spec, toProduct), "Inactive relationships carry no filters.");
        }

        [TestMethod]
        public void UnchangedRelationshipIsNotReportedAsAmbiguous()
        {
            var model = new TabularModelHandler("AdventureWorks.bim").Model;
            foreach (var r in model.Relationships.OfType<SingleColumnRelationship>())
                Assert.IsNull(RelationshipEdits.FindNewAmbiguity(RelationshipSpec.From(r), r), r.Name);
        }

        [TestMethod]
        public void DraggedRelationshipStartsInactiveWhenActiveWouldBeAmbiguous()
        {
            // Employee and Sales Territory have no active relationship between them, so the direct
            // check allows an active one; only the path check sees that Sales Territory already
            // reaches Reseller Sales directly, and would reach it again through Employee.
            var model = new TabularModelHandler("AdventureWorks.bim").Model;
            var employee = Col(model, "Employee", "SalesTerritoryKey");
            var territory = Col(model, "Sales Territory", "SalesTerritoryKey");
            Assert.IsFalse(RelationshipEdits.ConflictsWithActiveRelationship(employee.Table, territory.Table));

            var spec = RelationshipEdits.Suggest(employee, territory);

            Assert.IsFalse(spec.IsActive);
            spec.IsActive = true;
            StringAssert.Contains(RelationshipEdits.FindNewAmbiguity(spec), "Reseller Sales");
        }

        [TestMethod]
        public void AmbiguitySearchIsBounded()
        {
            // Every table filtering every other both ways has a huge number of paths; the
            // search must still return promptly.
            var model = new TabularModelHandler("AdventureWorks.bim").Model;
            var tables = model.Tables.ToList();
            var edges = tables.SelectMany(a => tables.Where(b => b != a)
                .Select(b => new RelationshipEdits.FilterEdge { Source = a, Target = b })).ToList();

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var found = RelationshipEdits.FindAmbiguities(edges);
            watch.Stop();

            Assert.IsTrue(found.Count > 0);
            Assert.IsTrue(watch.ElapsedMilliseconds < 3000, $"Took {watch.ElapsedMilliseconds} ms");
        }

        [TestMethod]
        public void SavedNodeIsFoundByLineageTagThenName()
        {
            var layout = new DiagramLayout
            {
                Nodes =
                {
                    new DiagramNodeLayout { Table = "Old name", LineageTag = "tag-1", X = 1 },
                    new DiagramNodeLayout { Table = "Customer", X = 2 },
                },
            };

            Assert.AreEqual(1f, layout.Find("New name", "tag-1").X, "A renamed table keeps its position.");
            Assert.AreEqual(2f, layout.Find("customer", null).X, "Names match case-insensitively.");
            Assert.IsNull(layout.Find("Product", "tag-2"));
        }

        [TestMethod]
        public void AddLayoutWithPreferredNameDeduplicatesCleanly()
        {
            var file = new DiagramLayoutFile();
            var first = file.AddLayout("Sales");
            var second = file.AddLayout("Sales");
            var third = file.AddLayout("Sales");
            var fallback = file.AddLayout();

            Assert.AreEqual("Sales", first.Name);
            Assert.AreEqual("Sales (2)", second.Name);
            Assert.AreEqual("Sales (3)", third.Name);
            Assert.AreEqual("Layout 1", fallback.Name);
        }

        [TestMethod]
        public void AutoLayoutCentersRelatedTablesNearTheirAnchorTable()
        {
            var handler = new TabularModelHandler("AdventureWorks.bim");
            var anchorTable = handler.Model.Tables.First(t => DiagramGraph.RelatedTables(t).Any());
            var relatedTables = DiagramGraph.RelatedTables(anchorTable).ToHashSet();
            var graph = DiagramGraph.Build(handler.Model, t => t == anchorTable || relatedTables.Contains(t));
            foreach (var n in graph.Nodes) n.FitHeight();

            var anchor = graph.Find(anchorTable);
            var related = graph.Nodes.Where(n => n != anchor).ToList();

            // Place anchor far to the right so we verify related tables center under it instead of X=0
            anchor.Location = new PointF(1200f, 100f);
            AutoLayout.Arrange(graph, related);

            var anchorCenter = anchor.Bounds.Left + anchor.Bounds.Width / 2f;
            var relatedCenter = (related.Min(n => n.Bounds.Left) + related.Max(n => n.Bounds.Right)) / 2f;
            Assert.IsTrue(Math.Abs(relatedCenter - anchorCenter) < 5f,
                $"Related tables center ({relatedCenter}) should align under anchor center ({anchorCenter}).");
            Assert.AreEqual(anchor.Bounds.Bottom + AutoLayout.VerticalGap, related.Min(n => n.Location.Y), 0.1f);
        }

        [TestMethod]
        public void RelationshipEditsAppliesAndReadsJoinOnDateBehaviorForDateTimeColumns()
        {
            var handler = new TabularModelHandler(1500);
            var fact = handler.Model.AddTable("Fact");
            var factDate = fact.AddDataColumn("OrderDate", dataType: DataType.DateTime);
            var cal = handler.Model.AddTable("Calendar");
            var calDate = cal.AddDataColumn("Date", dataType: DataType.DateTime);

            var spec = new RelationshipSpec
            {
                Column1 = factDate,
                Column2 = calDate,
                Cardinality = RelationshipCardinality.ManyToOne,
                JoinOnDateBehavior = DateTimeRelationshipBehavior.DatePartOnly
            };

            var rel = RelationshipEdits.Create(spec);
            Assert.AreEqual(DateTimeRelationshipBehavior.DatePartOnly, rel.JoinOnDateBehavior);

            var roundTrip = RelationshipSpec.From(rel);
            Assert.AreEqual(DateTimeRelationshipBehavior.DatePartOnly, roundTrip.JoinOnDateBehavior);
        }
    }
}
