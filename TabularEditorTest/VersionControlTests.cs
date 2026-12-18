using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.VersionControl;
using TabularEditor.UIServices;

namespace TabularEditor
{
    [TestClass]
    public class VersionControlTests
    {
        private string tempDir;

        [TestInitialize]
        public void Setup()
        {
            tempDir = Path.Combine(Path.GetTempPath(), "TE_VC_Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }

        [TestMethod]
        public void ComputeModelKeyIsStableForPowerBiDesktopAndNullForUnsavedNewModel()
        {
            var handler = new TabularModelHandler(1500);

            var pbiRun1 = new LocalInstance("SalesModel", 51234, LocalInstanceType.PowerBI);
            var pbiRun2 = new LocalInstance("salesmodel", 62987, LocalInstanceType.PowerBI);

            var key1 = VersionHistoryStore.ComputeModelKey(handler, pbiRun1, null);
            var key2 = VersionHistoryStore.ComputeModelKey(handler, pbiRun2, null);
            Assert.AreEqual("pbi-desktop:salesmodel", key1);
            Assert.AreEqual(key1, key2, "Power BI Desktop key must remain identical across port/session restarts.");

            var fileKey = VersionHistoryStore.ComputeModelKey(handler, null, @"C:\Models\Sales.bim");
            Assert.AreEqual(@"file:c:\models\sales.bim", fileKey);

            var unsavedKey = VersionHistoryStore.ComputeModelKey(handler, null, null);
            Assert.IsNull(unsavedKey, "Unsaved File > New model must not have a persisted key until first Save.");
        }

        [TestMethod]
        public void SnapshotDifferDetectsAddedModifiedDeletedAndRenamedWithoutRowNumber()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var sales = model.AddTable("Sales");
            var amount = sales.AddDataColumn("Amount");
            amount.SourceColumn = "AmtSrc";
            var total = sales.AddMeasure("Total", "SUM(Sales[Amount])");
            var obsolete = sales.AddMeasure("OldMeasure", "1");

            var before = ModelSnapshot.Capture(model);
            Assert.IsFalse(before.Objects.Keys.Any(k => k.IndexOf("RowNumber", StringComparison.OrdinalIgnoreCase) >= 0));

            // 1. Modify measure expression
            total.Expression = "SUM(Sales[NetAmount])";
            // 2. Rename DataColumn (no LineageTag needed — matched by SourceColumn)
            amount.Name = "NetAmount";
            // 3. Delete measure
            obsolete.Delete();
            // 4. Add new measure
            sales.AddMeasure("Margin", "[Total] * 0.2");

            var after = ModelSnapshot.Capture(model);
            var changes = ModelSnapshotDiffer.Diff(before, after);

            Assert.IsTrue(changes.Any(c => c.ChangeKind == VersionChangeKind.Modified && c.ObjectName == "Total" && c.PropertyDiffs.Any(p => p.Property == "Expression")));
            Assert.IsTrue(changes.Any(c => c.ChangeKind == VersionChangeKind.Renamed && c.OldObjectName == "Amount" && c.ObjectName == "NetAmount"));
            Assert.IsTrue(changes.Any(c => c.ChangeKind == VersionChangeKind.Deleted && c.ObjectName == "OldMeasure"));
            Assert.IsTrue(changes.Any(c => c.ChangeKind == VersionChangeKind.Added && c.ObjectName == "Margin"));

            // Zero diff when nothing changed
            Assert.AreEqual(0, ModelSnapshotDiffer.Diff(after, ModelSnapshot.Capture(model)).Count);
        }

        [TestMethod]
        public void StoreEnforces100EntryCapAndMergesAcrossTwoInstances()
        {
            var storeA = new VersionHistoryStore(tempDir);
            var storeB = new VersionHistoryStore(tempDir);
            var key = "file:c:\\models\\sales.bim";

            var baseTime = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
            for (var i = 1; i <= 101; i++)
            {
                var entry = new VersionEntry
                {
                    Id = "v" + i,
                    TimestampUtc = baseTime.AddMinutes(i),
                    SaveTarget = "File",
                    Summary = "Save " + i
                };
                if (i % 2 == 0) storeA.Append(key, "Sales", entry, maxEntries: 100);
                else storeB.Append(key, "Sales", entry, maxEntries: 100);
            }

            var loaded = storeA.Load(key);
            Assert.AreEqual(100, loaded.Entries.Count, "Store must retain at most 100 entries.");
            Assert.AreEqual("v101", loaded.Entries.First().Id, "Newest entry must be first.");
            Assert.IsFalse(loaded.Entries.Any(e => e.Id == "v1"), "Oldest entry (v1) must be pruned.");
            Assert.IsTrue(loaded.Entries.Any(e => e.Id == "v2"), "Second oldest entry (v2) must be kept.");
        }

        [TestMethod]
        public void ServiceRecordsSaveSkipsZeroDiffRefreshesExternalBaselineAndNeverThrowsOnIoFailure()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var sales = model.AddTable("Sales");
            sales.AddDataColumn("Amount");

            var store = new VersionHistoryStore(tempDir);
            var service = new VersionHistoryService(store);
            var filePath = Path.Combine(tempDir, "Model.bim");

            service.OnModelLoaded(handler, null, filePath);
            Assert.AreEqual(0, service.Entries.Count);

            // Save with zero changes -> no entry
            Assert.IsNull(service.RecordSave(handler, null, filePath, "File"));
            Assert.AreEqual(0, service.Entries.Count);

            // External refresh updates baseline without creating a version entry
            sales.AddMeasure("ExternalMeasure", "42");
            service.OnExternalRefresh(handler);
            Assert.IsNull(service.RecordSave(handler, null, filePath, "File"));
            Assert.AreEqual(0, service.Entries.Count);

            // Real edit -> recorded
            sales.AddMeasure("MyMeasure", "SUM(Sales[Amount])");
            var recorded = service.RecordSave(handler, null, filePath, "File");
            Assert.IsNotNull(recorded);
            Assert.AreEqual(1, service.Entries.Count);

            // Unwritable path (file path used as directory) must NEVER throw
            var blockingFile = Path.Combine(tempDir, "not_a_dir");
            File.WriteAllText(blockingFile, "lock");
            var brokenService = new VersionHistoryService(new VersionHistoryStore(blockingFile));
            brokenService.OnModelLoaded(handler, null, filePath);
            sales.AddMeasure("Another", "1");
            brokenService.RecordSave(handler, null, filePath, "File");
            Assert.IsFalse(string.IsNullOrWhiteSpace(brokenService.LastWarning));
        }

        [TestMethod]
        public void FilterByPeriodAndAccentInsensitiveSearchReturnsNewestFirst()
        {
            var nowLocal = new DateTime(2026, 12, 18, 15, 0, 0, DateTimeKind.Local);
            var e1 = new VersionEntry
            {
                Id = "today",
                TimestampUtc = new DateTime(2026, 12, 18, 14, 0, 0, DateTimeKind.Local).ToUniversalTime(),
                Summary = "Updated Calendário"
            };
            var e2 = new VersionEntry
            {
                Id = "yesterday",
                TimestampUtc = new DateTime(2026, 12, 17, 14, 30, 0, DateTimeKind.Local).ToUniversalTime(),
                Summary = "Sales measure",
                Changes = { new VersionObjectChange { ObjectName = "Receita Líquida", TableName = "Vendas", ObjectKind = "Measure" } }
            };
            var e3 = new VersionEntry
            {
                Id = "old",
                TimestampUtc = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Local).ToUniversalTime(),
                Summary = "Old change"
            };
            var all = new[] { e3, e1, e2 };

            var todayOnly = VersionHistoryFilter.Filter(all, VersionPeriodPreset.Today, null, null, null, nowLocal);
            Assert.AreEqual(1, todayOnly.Count);
            Assert.AreEqual("today", todayOnly[0].Id);

            var custom = VersionHistoryFilter.Filter(all, VersionPeriodPreset.Custom, new DateTime(2026, 12, 17), new DateTime(2026, 12, 17), null, nowLocal);
            Assert.AreEqual(1, custom.Count);
            Assert.AreEqual("yesterday", custom[0].Id);

            var searchAccent = VersionHistoryFilter.Filter(all, VersionPeriodPreset.All, null, null, "calendario", nowLocal);
            Assert.AreEqual(1, searchAccent.Count);
            Assert.AreEqual("today", searchAccent[0].Id);

            var searchObj = VersionHistoryFilter.Filter(all, VersionPeriodPreset.All, null, null, "liquida", nowLocal);
            Assert.AreEqual(1, searchObj.Count);
            Assert.AreEqual("yesterday", searchObj[0].Id);
        }

        [TestMethod]
        public void ClearCurrentModelHistoryDeletesOnlyActiveModelFile()
        {
            var store = new VersionHistoryStore(tempDir);
            var keyA = "file:c:\\models\\a.bim";
            var keyB = "file:c:\\models\\b.bim";
            store.Append(keyA, "A", new VersionEntry { Id = "a1", TimestampUtc = DateTime.UtcNow, Summary = "A" });
            store.Append(keyB, "B", new VersionEntry { Id = "b1", TimestampUtc = DateTime.UtcNow, Summary = "B" });

            var handler = new TabularModelHandler(1500);
            var svc = new VersionHistoryService(store);
            svc.OnModelLoaded(handler, null, @"c:\models\a.bim");
            Assert.AreEqual(1, svc.Entries.Count);

            svc.ClearCurrentModelHistory();
            Assert.AreEqual(0, svc.Entries.Count);
            Assert.AreEqual(0, store.Load(keyA).Entries.Count);
            Assert.AreEqual(1, store.Load(keyB).Entries.Count, "Other model's history must remain untouched.");
        }

        [TestMethod]
        public void SurgicalRevertUndoesSelectedChangesLeavesUnrelatedUntouchedAndSupportsSingleUndo()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var sales = model.AddTable("Sales");
            var amount = sales.AddDataColumn("Amount");
            amount.SourceColumn = "AmtSrc";
            var salesDate = sales.AddDataColumn("DateKey");
            var total = sales.AddMeasure("Total", "SUM(Sales[Amount])");
            var toDelete = sales.AddMeasure("ToDelete", "100");
            var unrelated = sales.AddMeasure("Unrelated", "1");

            var cal = model.AddTable("Calendar");
            var calDate = cal.AddDataColumn("DateKey");
            var rel = model.AddRelationship();
            rel.FromColumn = salesDate;
            rel.ToColumn = calDate;

            var store = new VersionHistoryStore(tempDir);
            var service = new VersionHistoryService(store);
            var filePath = Path.Combine(tempDir, "Sales.bim");
            service.OnModelLoaded(handler, null, filePath);

            // V1: modify Total, rename Amount -> NetAmount, add NewMeasure, delete ToDelete, delete relationship
            total.Expression = "SUM(Sales[NetAmount])";
            amount.Name = "NetAmount";
            sales.AddMeasure("NewMeasure", "42");
            toDelete.Delete();
            rel.Delete();
            var v1 = service.RecordSave(handler, null, filePath, "File");
            Assert.IsNotNull(v1);

            // V2: unrelated edit outside V1
            unrelated.Expression = "999";
            var v2 = service.RecordSave(handler, null, filePath, "File");
            Assert.IsNotNull(v2);

            // Clear undo/unsaved state to simulate post-save state
            handler.UndoManager.Clear();
            Assert.IsFalse(handler.HasUnsavedChanges);

            // Plan & apply surgical revert of V1 only
            var plan = VersionRevertPlanner.PlanRevert(handler, new[] { v1 });
            var applicable = plan.Where(p => p.CanApply).ToList();
            Assert.IsTrue(applicable.Count >= 5, "Expected revert actions for Total, NetAmount, NewMeasure, ToDelete, and Relationship.");
            Assert.IsFalse(applicable.Any(p => p.HasConflict), "None of V1 objects were touched in V2.");

            VersionRevertExecutor.Apply(handler, applicable);

            // Surgical result: V1 undone, V2 untouched
            Assert.AreEqual("SUM(Sales[Amount])", sales.Measures["Total"].Expression);
            Assert.IsTrue(sales.Columns.Contains("Amount"));
            Assert.IsFalse(sales.Columns.Contains("NetAmount"));
            Assert.IsFalse(sales.Measures.Contains("NewMeasure"));
            Assert.IsTrue(sales.Measures.Contains("ToDelete"));
            Assert.AreEqual("100", sales.Measures["ToDelete"].Expression);
            Assert.IsTrue(model.Relationships.Any(r => r.FromColumn == salesDate && r.ToColumn == calDate), "Deleted relationship must be recreated.");
            Assert.AreEqual("999", sales.Measures["Unrelated"].Expression, "Unrelated V2 edit must NOT be overwritten.");

            // Pending save, history intact, single Undo reverses entire revert
            Assert.IsTrue(handler.HasUnsavedChanges, "Revert must leave model pending save.");
            Assert.AreEqual(2, service.Entries.Count, "Revert must not delete or truncate history.");

            handler.UndoManager.Undo();
            Assert.AreEqual("SUM(Sales[NetAmount])", sales.Measures["Total"].Expression);
            Assert.IsTrue(sales.Columns.Contains("NetAmount"));
            Assert.IsTrue(sales.Measures.Contains("NewMeasure"));
            Assert.IsFalse(sales.Measures.Contains("ToDelete"));
            Assert.AreEqual("999", sales.Measures["Unrelated"].Expression);
        }

        [TestMethod]
        public void RevertPlannerFlagsConflictsWhenObjectEditedAfterSelectedVersion()
        {
            var handler = new TabularModelHandler(1500);
            var sales = handler.Model.AddTable("Sales");
            var m = sales.AddMeasure("M", "1");

            var store = new VersionHistoryStore(tempDir);
            var service = new VersionHistoryService(store);
            var filePath = Path.Combine(tempDir, "Conflict.bim");
            service.OnModelLoaded(handler, null, filePath);

            m.Expression = "2";
            var v1 = service.RecordSave(handler, null, filePath, "File");
            m.Expression = "3";
            var v2 = service.RecordSave(handler, null, filePath, "File");

            // Reverting only V1 must flag a conflict because M was changed again in V2
            var planV1Only = VersionRevertPlanner.PlanRevert(handler, new[] { v1 });
            Assert.AreEqual(1, planV1Only.Count);
            Assert.IsTrue(planV1Only[0].HasConflict, "Must flag conflict when object was modified after V1.");

            // Reverting both V1 and V2 collapses the chain cleanly with no conflict and restores "1"
            var planBoth = VersionRevertPlanner.PlanRevert(handler, new[] { v1, v2 });
            Assert.AreEqual(1, planBoth.Count);
            Assert.IsFalse(planBoth[0].HasConflict, "Collapsing V1 + V2 should match current state without conflict.");

            VersionRevertExecutor.Apply(handler, planBoth);
            Assert.AreEqual("1", sales.Measures["M"].Expression);

            // Saving after revert appends a new version without deleting V1 or V2
            var v3 = service.RecordSave(handler, null, filePath, "File");
            Assert.IsNotNull(v3);
            Assert.AreEqual(3, service.Entries.Count);
        }

        [TestMethod]
        public void RevertPlannerSkipsDeletedSourceBoundDataTableAndDataColumn()
        {
            var handler = new TabularModelHandler(1500);
            var orders = handler.Model.AddTable("Orders");
            var orderId = orders.AddDataColumn("OrderId");
            orderId.SourceColumn = "OrderId";

            var store = new VersionHistoryStore(tempDir);
            var service = new VersionHistoryService(store);
            var filePath = Path.Combine(tempDir, "SourceBound.bim");
            service.OnModelLoaded(handler, null, filePath);

            orderId.Delete();
            orders.Delete();
            var v1 = service.RecordSave(handler, null, filePath, "File");

            var plan = VersionRevertPlanner.PlanRevert(handler, new[] { v1 });
            Assert.IsTrue(plan.Count >= 2);
            Assert.IsTrue(plan.All(a => a.ActionKind == RevertActionKind.Skipped && !a.CanApply),
                "Deleted source-bound data tables and columns must be planned as Skipped.");
        }
    }
}
