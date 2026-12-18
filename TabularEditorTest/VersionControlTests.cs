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
    }
}
