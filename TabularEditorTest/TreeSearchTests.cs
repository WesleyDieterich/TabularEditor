using System.Linq;
using Aga.Controls.Tree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.TOMWrapper;
using TabularEditor.UI;

namespace TabularEditor
{
    [TestClass]
    public class TreeSearchTests
    {
        [TestMethod]
        public void ScoreRankedMatchRanksExactPrefixWordSubstringAndTypoInOrder()
        {
            var exact = TabularUITree.ScoreRankedMatch("Calendário", "calendario");
            var prefix = TabularUITree.ScoreRankedMatch("Calendário Comparativo", "calendario");
            var wordBoundary = TabularUITree.ScoreRankedMatch("Dim Calendário", "calendario");
            var substring = TabularUITree.ScoreRankedMatch("MeuCalendárioAnual", "calendario");
            var typo = TabularUITree.ScoreRankedMatch("Calendário", "calndario");
            var unrelated = TabularUITree.ScoreRankedMatch("Vendas", "calendario");

            Assert.IsNotNull(exact);
            Assert.IsNotNull(prefix);
            Assert.IsNotNull(wordBoundary);
            Assert.IsNotNull(substring);
            Assert.IsNotNull(typo);
            Assert.IsNull(unrelated);

            Assert.IsTrue(exact.Value < prefix.Value, "Exact match should outrank prefix match.");
            Assert.IsTrue(prefix.Value < wordBoundary.Value, "Prefix match should outrank word-boundary match.");
            Assert.IsTrue(wordBoundary.Value < substring.Value, "Word-boundary match should outrank mid-word substring match.");
            Assert.IsTrue(substring.Value < typo.Value, "Substring match should outrank typo match.");
        }

        [TestMethod]
        public void TildePrefixReturnsFlatListOrderedByCloseness()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var t = model.AddTable("Medidas");
            t.AddMeasure("Acumulado Receita Bruta", "1");
            t.AddMeasure("Receita Bruta", "1");
            t.AddMeasure("Receita", "1");
            t.AddMeasure("Peso Receita RS", "1");
            t.AddMeasure("Custo Total", "1");

            var tree = new TabularUITree(handler)
            {
                FilterMode = FilterMode.All,
                Filter = "~receita"
            };

            var results = tree.GetChildrenInternal(TreePath.Empty).Select(o => o.Name).ToArray();

            CollectionAssert.AreEqual(
                new[] { "Receita", "Receita Bruta", "Peso Receita RS", "Acumulado Receita Bruta" },
                results);
        }

        [TestMethod]
        public void FlatSecondaryLabelReturnsTableNameOrObjectKind()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var table = model.AddTable("notas_clientes");
            var col = table.AddDataColumn("Valor Total");
            var measure = table.AddMeasure("Receita", "1");
            var shared = model.AddExpression("GoldLakeUrl");

            Assert.AreEqual("notas_clientes", UI.Tree.TabularNodeTextBox.GetFlatSecondaryLabel(col));
            Assert.AreEqual("notas_clientes", UI.Tree.TabularNodeTextBox.GetFlatSecondaryLabel(measure));
            Assert.AreEqual("Table", UI.Tree.TabularNodeTextBox.GetFlatSecondaryLabel(table));
            Assert.AreEqual("Shared Expression", UI.Tree.TabularNodeTextBox.GetFlatSecondaryLabel(shared));
        }

        [TestMethod]
        public void PinnedNewMeasureRemainsVisibleUnderFilterAfterRenameUntilFilterRefreshed()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var table = model.AddTable("Medidas");
            table.AddMeasure("Receita Bruta", "1");

            var tree = new TabularUITree(handler)
            {
                Options = LogicalTreeOptions.Default,
                FilterMode = FilterMode.All,
                Filter = "receita"
            };
            handler.Tree = tree;

            // Add a new measure that does NOT match "receita" and pin it
            var newMeasure = table.AddMeasure("New Measure", "0");
            tree.PinObjectInFilter(newMeasure);

            var visibleAfterCreate = tree.GetChildrenInternal(new TreePath(table)).Select(o => o.Name).ToArray();
            CollectionAssert.Contains(visibleAfterCreate, "New Measure", "Newly created measure must appear even if it does not match active filter.");

            // Rename the measure to another non-matching name -> must remain visible
            newMeasure.Name = "Margem Liquida";
            var visibleAfterRename = tree.GetChildrenInternal(new TreePath(table)).Select(o => o.Name).ToArray();
            CollectionAssert.Contains(visibleAfterRename, "Margem Liquida", "Renamed new measure must remain visible until filter is refreshed.");

            // Also verify Flat and Ranked (~) modes keep it visible while pinned
            tree.FilterMode = FilterMode.Flat;
            CollectionAssert.Contains(tree.GetChildrenInternal(TreePath.Empty).Select(o => o.Name).ToArray(), "Margem Liquida");

            tree.FilterMode = FilterMode.All;
            tree.Filter = "~receita";
            tree.PinObjectInFilter(newMeasure);
            CollectionAssert.Contains(tree.GetChildrenInternal(TreePath.Empty).Select(o => o.Name).ToArray(), "Margem Liquida");

            // Refresh filter -> clear pinned objects -> measure is now filtered out
            tree.ClearFilterPinnedObjects();
            tree.Filter = "receita";
            var visibleAfterRefresh = tree.GetChildrenInternal(new TreePath(table)).Select(o => o.Name).ToArray();
            CollectionAssert.DoesNotContain(visibleAfterRefresh, "Margem Liquida", "Refreshing filter should apply filter to the measure.");
        }
    }
}
