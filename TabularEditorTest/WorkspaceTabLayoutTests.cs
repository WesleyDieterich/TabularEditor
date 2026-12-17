using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.UI;
using TabularEditor.UIServices;

namespace TabularEditor
{
    [TestClass]
    public class WorkspaceTabLayoutTests
    {
        private static readonly string[] DefaultTabs =
        {
            "ExpressionEditor",
            "CSharpScript",
            "DaxQuery",
            "ExploreData",
            "ModelDiagram",
            "PivotTable",
            "RefreshHistory"
        };

        [TestMethod]
        public void DefaultLayoutShowsAllTabsIncludingExploreData()
        {
            var layout = new WorkspaceTabLayout(DefaultTabs);
            CollectionAssert.AreEqual(DefaultTabs, layout.VisibleIds.ToArray());
            Assert.AreEqual(0, layout.HiddenIds.Count);
        }

        [TestMethod]
        public void HideAndShowPreservesTabOrderAndNeverHidesLastTab()
        {
            var layout = new WorkspaceTabLayout(DefaultTabs);

            Assert.IsTrue(layout.Hide("ExploreData"));
            Assert.IsTrue(layout.IsHidden("ExploreData"));
            CollectionAssert.DoesNotContain(layout.VisibleIds.ToArray(), "ExploreData");
            CollectionAssert.AreEqual(new[] { "ExploreData" }, layout.HiddenIds.ToArray());

            // Hide all remaining tabs except one
            foreach (var id in DefaultTabs.Skip(1).Where(id => id != "ExploreData"))
                Assert.IsTrue(layout.Hide(id));

            Assert.AreEqual(1, layout.VisibleIds.Count);
            Assert.IsFalse(layout.CanHide("ExpressionEditor"));
            Assert.IsFalse(layout.Hide("ExpressionEditor"));

            // Showing ExploreData restores it in its original slot
            Assert.IsTrue(layout.Show("ExploreData"));
            CollectionAssert.AreEqual(new[] { "ExpressionEditor", "ExploreData" }, layout.VisibleIds.ToArray());
        }

        [TestMethod]
        public void MoveVisibleReordersTabsWhilePreservingHiddenSlot()
        {
            var layout = new WorkspaceTabLayout(new[] { "A", "B", "C", "D" });
            Assert.IsTrue(layout.Hide("B"));

            // Visible tabs are A, C, D. Move D to index 0 (before A).
            Assert.IsTrue(layout.MoveVisible("D", 0));
            CollectionAssert.AreEqual(new[] { "D", "A", "C" }, layout.VisibleIds.ToArray());

            // Showing B puts it back between A and C.
            Assert.IsTrue(layout.Show("B"));
            CollectionAssert.AreEqual(new[] { "D", "A", "B", "C" }, layout.VisibleIds.ToArray());

            // Move D to the end (index 3)
            Assert.IsTrue(layout.MoveVisible("D", 3));
            CollectionAssert.AreEqual(new[] { "A", "B", "C", "D" }, layout.VisibleIds.ToArray());
        }

        [TestMethod]
        public void ResetRestoresDefaultOrderAndVisibility()
        {
            var layout = new WorkspaceTabLayout(DefaultTabs);
            layout.MoveVisible("RefreshHistory", 0);
            layout.Hide("CSharpScript");
            layout.Hide("ExploreData");

            layout.Reset();

            CollectionAssert.AreEqual(DefaultTabs, layout.Order.ToArray());
            CollectionAssert.AreEqual(DefaultTabs, layout.VisibleIds.ToArray());
            Assert.AreEqual(0, layout.HiddenIds.Count);
        }

        [TestMethod]
        public void LoadIgnoresUnknownIdsAppendsMissingAndKeepsAtLeastOneVisible()
        {
            var layout = new WorkspaceTabLayout(new[] { "A", "B", "C" });
            layout.Load(
                savedOrder: new[] { "C", "Unknown", "C", "A" },
                savedHidden: new[] { "A", "B", "C", "Unknown" });

            // Order normalized: C, A, B; all hidden -> first tab (C) forced visible.
            CollectionAssert.AreEqual(new[] { "C", "A", "B" }, layout.Order.ToArray());
            CollectionAssert.AreEqual(new[] { "C" }, layout.VisibleIds.ToArray());
            CollectionAssert.AreEqual(new[] { "A", "B" }, layout.HiddenIds.ToArray());
        }

        [TestMethod]
        public void PreferencesLoadsWorkspaceTabSettingsFromJson()
        {
            const string json = @"{
                ""WorkspaceTabOrder"": [""DaxQuery"", ""ExpressionEditor"", ""ExploreData""],
                ""HiddenWorkspaceTabs"": [""CSharpScript""]
            }";

            var loaded = Preferences.Load(json);

            CollectionAssert.AreEqual(
                new[] { "DaxQuery", "ExpressionEditor", "ExploreData" },
                loaded.WorkspaceTabOrder.ToArray());
            CollectionAssert.AreEqual(
                new[] { "CSharpScript" },
                loaded.HiddenWorkspaceTabs.ToArray());
        }

        [TestMethod]
        public void LoadInsertsNewlyAddedTabAtDefaultPosition()
        {
            var newDefaults = new[]
            {
                "ExpressionEditor", "CSharpScript", "DaxQuery", "ExploreData",
                "ModelDiagram", "ModelOverview", "Lineage", "PivotTable", "RefreshHistory"
            };
            var olderSaved = new[]
            {
                "ExpressionEditor", "CSharpScript", "DaxQuery", "ExploreData",
                "ModelDiagram", "Lineage", "PivotTable", "RefreshHistory"
            };

            var layout = new WorkspaceTabLayout(newDefaults);
            layout.Load(olderSaved, savedHidden: null);

            CollectionAssert.AreEqual(newDefaults, layout.Order.ToArray());
        }
    }
}
