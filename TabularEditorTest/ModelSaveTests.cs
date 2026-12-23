using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Serialization;
using TabularEditor.TOMWrapper.Undo;
using TabularEditor.UI;
using TabularEditor.UI.Dialogs;
using TabularEditor.UI.VersionControl;

namespace TabularEditor
{
    [TestClass]
    public class ModelSaveTests
    {
        private string tempDir;

        [TestInitialize]
        public void Setup()
        {
            tempDir = Path.Combine(Path.GetTempPath(), "TE_Save_Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }

        [TestMethod]
        public void GetLastDirChangeDetectsTmdlAndJsonModifications()
        {
            var tmdlDir = Path.Combine(tempDir, "definition", "tables");
            Directory.CreateDirectory(tmdlDir);

            var tmdlFile = Path.Combine(tmdlDir, "Sales.tmdl");
            File.WriteAllText(tmdlFile, "table Sales\n");
            var t1 = new DateTime(2026, 12, 20, 10, 0, 0);
            File.SetLastWriteTime(tmdlFile, t1);

            var initial = UIController.GetLastDirChange(tempDir);
            Assert.AreEqual(t1, initial, "GetLastDirChange must detect .tmdl files.");

            var t2 = t1.AddMinutes(5);
            File.SetLastWriteTime(tmdlFile, t2);

            var updated = UIController.GetLastDirChange(tempDir, initial);
            Assert.IsTrue(updated > initial, "External .tmdl modification must be detected as newer.");
        }

        [TestMethod]
        public void SaveBimWritesAtomicallyWithoutLeavingTempFiles()
        {
            var handler = new TabularModelHandler(1500);
            var sales = handler.Model.AddTable("Sales");
            sales.AddMeasure("Total", "1");

            var bimPath = Path.Combine(tempDir, "Model.bim");
            handler.Save(bimPath, SaveFormat.ModelSchemaOnly, SerializeOptions.Default, false, true);
            Assert.IsTrue(File.Exists(bimPath));
            Assert.AreEqual(0, Directory.GetFiles(tempDir, "*.tmp").Length, "No leftover .tmp files after initial save.");

            sales.Measures["Total"].Expression = "2";
            handler.Save(bimPath, SaveFormat.ModelSchemaOnly, SerializeOptions.Default, false, true);
            Assert.AreEqual(0, Directory.GetFiles(tempDir, "*.tmp").Length, "No leftover .tmp files after overwrite save.");

            var content = File.ReadAllText(bimPath);
            Assert.IsTrue(content.Contains("\"expression\": \"2\""), "Updated expression must be persisted in Model.bim.");
        }

        [TestMethod]
        public void SaveDialogsConstructCleanlyWithPendingChangesAndDrafts()
        {
            var pending = new[]
            {
                new PendingChangeEntry(1, "Edit Expression", "Set 'Expression' on Measure 'Total'", false),
                new PendingChangeEntry(2, "Add Measure", "Add Measure 'Margin' to Table 'Sales'", false)
            };
            var drafts = new[]
            {
                new UIController.PendingDraftInfo
                {
                    ObjectName = "Sales[Revenue]",
                    ObjectType = "Measure",
                    TableName = "Sales",
                    Details = "Unapplied edit in Expression Editor tab"
                }
            };

            var rows = PendingChangeRowFormatter.BuildRows(pending, drafts);
            Assert.AreEqual(3, rows.Count);
            Assert.AreEqual("Accepted", rows[0].Status);
            Assert.AreEqual("Accepted", rows[1].Status);
            Assert.AreEqual("Draft", rows[2].Status);

            using (var confirmNoDrafts = new SaveModelConfirmDialog("Sales", pending, Array.Empty<UIController.PendingDraftInfo>()))
            {
                Assert.AreEqual(SaveConfirmChoice.Cancel, confirmNoDrafts.Choice);
            }

            using (var confirmWithDrafts = new SaveModelConfirmDialog("Sales", pending, drafts))
            {
                Assert.AreEqual(SaveConfirmChoice.Cancel, confirmWithDrafts.Choice);
            }

            using (var conflict = new SaveConflictDialog(42, DateTime.UtcNow, 40, null))
            {
                Assert.AreEqual(SaveConflictChoice.Cancel, conflict.Choice);
            }

            using (var diff = new ModelDiffDialog("Compare", "Service (Current)", "Local (Your Changes)", new System.Collections.Generic.List<TabularEditor.UI.VersionControl.VersionObjectChange>()))
            {
                Assert.IsNotNull(diff);
            }
        }

        [TestMethod]
        public void CaptureFromTomMatchesModelSnapshotDiffForServiceComparison()
        {
            var handler = new TabularModelHandler(1500);
            var sales = handler.Model.AddTable("Sales");
            sales.AddDataColumn("Amt");
            var m = sales.AddMeasure("Total", "SUM(Sales[Amt])");

            var tomSnap = TabularEditor.UI.VersionControl.ModelSnapshot.CaptureFromHandlerTom(handler);
            var wrapperSnap = TabularEditor.UI.VersionControl.ModelSnapshot.Capture(handler.Model);
            var initDiffs = TabularEditor.UI.VersionControl.ModelSnapshotDiffer.Diff(tomSnap, wrapperSnap);
            var diffSummary = string.Join("; ", initDiffs.Select(d => $"{d.ChangeKind} {d.ObjectKind} {d.ObjectName}: " + string.Join(", ", d.PropertyDiffs.Select(p => $"{p.Property}('{p.OldValue}'->'{p.NewValue}')"))));
            Assert.AreEqual(0, initDiffs.Count, "CaptureFromTom and Capture must produce identical snapshots. Diffs: " + diffSummary);

            m.Expression = "SUM(Sales[Amt]) * 2";
            var modifiedSnap = TabularEditor.UI.VersionControl.ModelSnapshot.Capture(handler.Model);
            var diffs = TabularEditor.UI.VersionControl.ModelSnapshotDiffer.Diff(tomSnap, modifiedSnap);
            Assert.AreEqual(1, diffs.Count);
            Assert.AreEqual("Total", diffs[0].ObjectName);
        }

        [TestMethod]
        public void FormatConnectionErrorTranslatesCommonXmlaAndAuthFailures()
        {
            var xmla = UIController.FormatConnectionError(new Exception("XMLA endpoint is disabled for this workspace"), "Sales");
            Assert.IsTrue(xmla.IndexOf("Premium/Fabric/PPU", StringComparison.OrdinalIgnoreCase) >= 0);

            var auth = UIController.FormatConnectionError(new Exception("HTTP 401 Unauthorized"), "Sales");
            Assert.IsTrue(auth.IndexOf("sign-in", StringComparison.OrdinalIgnoreCase) >= 0);

            var perm = UIController.FormatConnectionError(new Exception("403 Forbidden: Access denied"), "Sales");
            Assert.IsTrue(perm.IndexOf("Build or Write", StringComparison.OrdinalIgnoreCase) >= 0);

            var pbi = UIController.FormatConnectionError(new Exception("A connection cannot be made. Actively refused"), "Sales");
            Assert.IsTrue(pbi.IndexOf(".pbix", StringComparison.OrdinalIgnoreCase) >= 0);

            Assert.IsTrue(UIController.IsAuthenticationError(new Exception("HTTP 401 Unauthorized")));
            Assert.IsFalse(UIController.IsAuthenticationError(new Exception("XMLA endpoint is disabled")));

            using (var errDlg = new ConnectionErrorDialog("Error", auth, offerSignInAgain: true))
            {
                Assert.AreEqual(ConnectionErrorChoice.Close, errDlg.Choice);
            }
        }

        [TestMethod]
        public void GetPendingChangesCollapsesRepeatedEditsToSameObjectProperty()
        {
            var handler = new TabularModelHandler(1500);
            var sales = handler.Model.AddTable("Sales");
            var m = sales.AddMeasure("Total", "1");
            handler.UndoManager.SetCheckpoint();

            // Edit same measure expression twice: "1" -> "2" -> "3"
            m.Expression = "2";
            m.Expression = "3";

            var pending = handler.UndoManager.GetPendingChanges();
            Assert.AreEqual(1, pending.Count, "Repeated edits to the same measure property must collapse into a single entry.");
            Assert.AreEqual("1", pending[0].OldValue, "OldValue must reflect the initial value before the first edit.");
            Assert.AreEqual("3", pending[0].NewValue, "NewValue must reflect the final value after the last edit.");

            // Reverting manually back to "1" produces zero net changes
            m.Expression = "1";
            Assert.AreEqual(0, handler.UndoManager.GetPendingChanges().Count, "Net no-op edit back to initial value must disappear.");
        }

        [TestMethod]
        public void GetPendingChangesShowsDeletedObjectCodeAndCollapsesNewObjectEdits()
        {
            var handler = new TabularModelHandler(1500);
            var sales = handler.Model.AddTable("Sales");
            var existing = sales.AddMeasure("OldMeasure", "SUM(Sales[Amount])");
            existing.FormatString = "#,0.00";
            handler.UndoManager.SetCheckpoint();

            // 1. Delete existing measure -> Before must contain its expression and metadata
            existing.Delete();

            // 2. Create a new measure, rename it, set DisplayFolder and Expression -> must collapse to a SINGLE "Added" entry
            var created = sales.AddMeasure("New Measure", "");
            created.Name = "Receita";
            created.DisplayFolder = "Financeiro";
            created.Expression = "SUM(Sales[Valor])";

            var pending = handler.UndoManager.GetPendingChanges();
            Assert.AreEqual(2, pending.Count, "Expected only 1 Deleted entry and 1 collapsed Added entry.");

            var del = pending.First(p => p.Operation == "Deleted");
            Assert.IsTrue(del.OldValue.Contains("SUM(Sales[Amount])"), "Deleted measure Before diff must contain its expression.");
            Assert.IsTrue(del.OldValue.Contains("#,0.00"), "Deleted measure Before diff must contain its FormatString.");

            var add = pending.First(p => p.Operation == "Added");
            Assert.AreEqual("Sales[Receita]", add.ObjectName, "Collapsed Added entry must show the final renamed object name.");
            Assert.IsTrue(add.NewValue.Contains("SUM(Sales[Valor])"), "Collapsed Added entry must show the final expression.");
            Assert.IsTrue(add.NewValue.Contains("Financeiro"), "Collapsed Added entry must show the final DisplayFolder.");
        }

        [TestMethod]
        public void UndoSelectedPendingChangesRestoresDeletedMeasureWithoutTouchingOtherEdits()
        {
            var handler = new TabularModelHandler(1500);
            var sales = handler.Model.AddTable("Sales");
            var m1 = sales.AddMeasure("ToDelete", "SUM(Sales[A])");
            var m2 = sales.AddMeasure("ToEdit", "1");
            handler.UndoManager.SetCheckpoint();

            // Delete m1 and modify m2
            m1.Delete();
            m2.Expression = "2";

            var pendingBefore = handler.UndoManager.GetPendingChanges();
            Assert.AreEqual(2, pendingBefore.Count);
            var deletedEntry = pendingBefore.First(p => p.Operation == "Deleted");
            Assert.IsTrue(deletedEntry.CanSelectiveUndo);

            // Selectively undo ONLY the deleted measure
            var undone = handler.UndoManager.UndoSelectedPendingChanges(new[] { deletedEntry });
            Assert.AreEqual(1, undone);

            // m1 is restored and disappears from pending changes; m2 stays modified!
            Assert.IsTrue(sales.Measures.Contains("ToDelete"), "Deleted measure must be restored.");
            Assert.AreEqual("SUM(Sales[A])", sales.Measures["ToDelete"].Expression);
            Assert.AreEqual("2", sales.Measures["ToEdit"].Expression, "Unselected pending edit must remain untouched.");

            var pendingAfter = handler.UndoManager.GetPendingChanges();
            Assert.AreEqual(1, pendingAfter.Count, "Restored measure must cancel out of pending changes.");
            Assert.AreEqual("Sales[ToEdit]", pendingAfter[0].ObjectName);
        }

        [TestMethod]
        public void SaveConflictAnalyzerClassifiesRefreshNonOverlappingAndRealConflicts()
        {
            // Base model: table Sales with measures A and B
            var baseHandler = new TabularModelHandler(1500);
            var baseSales = baseHandler.Model.AddTable("Sales");
            baseSales.AddMeasure("MeasureA", "1");
            baseSales.AddMeasure("MeasureB", "2");
            var baseSnap = ModelSnapshot.Capture(baseHandler.Model);

            // Local model: edits MeasureA
            var localHandler = new TabularModelHandler(1500);
            var localSales = localHandler.Model.AddTable("Sales");
            localSales.AddMeasure("MeasureA", "10");
            localSales.AddMeasure("MeasureB", "2");
            var localSnap = ModelSnapshot.Capture(localHandler.Model);

            // 1) Service had data refresh only (no metadata changes: service == base)
            var refreshAnalysis = SaveConflictAnalyzer.Analyze(baseSnap, baseSnap, localSnap);
            Assert.AreEqual(SaveConflictKind.NoMetadataChanges, refreshAnalysis.Kind);
            Assert.AreEqual(0, refreshAnalysis.ServiceChanges.Count);

            // 2) Service edited MeasureB (different object from local MeasureA) -> ExternalChangesNoConflict
            var serviceDiffObj = new TabularModelHandler(1500);
            var srvSales1 = serviceDiffObj.Model.AddTable("Sales");
            srvSales1.AddMeasure("MeasureA", "1");
            srvSales1.AddMeasure("MeasureB", "200");
            var srvSnap1 = ModelSnapshot.Capture(serviceDiffObj.Model);

            var externalAnalysis = SaveConflictAnalyzer.Analyze(baseSnap, srvSnap1, localSnap);
            Assert.AreEqual(SaveConflictKind.ExternalChangesNoConflict, externalAnalysis.Kind);
            Assert.AreEqual(1, externalAnalysis.ServiceChanges.Count);
            Assert.AreEqual("MeasureB", externalAnalysis.ServiceChanges[0].ObjectName);
            Assert.AreEqual(0, externalAnalysis.ConflictingServiceChanges.Count);

            // Construct dialog in ExternalChangesNoConflict mode cleanly
            using (var dlg = new SaveConflictDialog(12, DateTime.UtcNow, 10, null, externalAnalysis))
            {
                Assert.IsTrue(dlg.Text.Contains("No Conflict"));
            }

            // 3) Service edited MeasureA (same object as local) -> RealConflict
            var serviceSameObj = new TabularModelHandler(1500);
            var srvSales2 = serviceSameObj.Model.AddTable("Sales");
            srvSales2.AddMeasure("MeasureA", "999");
            srvSales2.AddMeasure("MeasureB", "2");
            var srvSnap2 = ModelSnapshot.Capture(serviceSameObj.Model);

            var conflictAnalysis = SaveConflictAnalyzer.Analyze(baseSnap, srvSnap2, localSnap);
            Assert.AreEqual(SaveConflictKind.RealConflict, conflictAnalysis.Kind);
            Assert.AreEqual(1, conflictAnalysis.ConflictingServiceChanges.Count);
            Assert.AreEqual("MeasureA", conflictAnalysis.ConflictingServiceChanges[0].ObjectName);

            using (var dlg = new SaveConflictDialog(13, DateTime.UtcNow, 10, null, conflictAnalysis))
            {
                Assert.AreEqual("Change Conflict", dlg.Text);
            }

            // 4) Service deleted table Sales while local edited MeasureA -> RealConflict (structural)
            var serviceDeletedTable = new TabularModelHandler(1500);
            var srvSnap3 = ModelSnapshot.Capture(serviceDeletedTable.Model);

            var structuralConflict = SaveConflictAnalyzer.Analyze(baseSnap, srvSnap3, localSnap);
            Assert.AreEqual(SaveConflictKind.RealConflict, structuralConflict.Kind);
            Assert.IsTrue(structuralConflict.ConflictingServiceChanges.Count > 0);
        }

        [TestMethod]
        public void SelectiveUndoRestoresDeletedTableAndRelationship()
        {
            var handler = new TabularModelHandler(1500);
            var dim = handler.Model.AddTable("DimCustomer");
            var dimId = dim.AddDataColumn("CustomerId", "CustomerId");
            dimId.DataType = DataType.Int64;
            var fact = handler.Model.AddTable("FactSales");
            var factId = fact.AddDataColumn("CustomerId", "CustomerId");
            factId.DataType = DataType.Int64;
            var rel = handler.Model.AddRelationship();
            rel.FromColumn = factId;
            rel.ToColumn = dimId;

            handler.UndoManager.SetCheckpoint();

            // Delete the parent table (which also deletes the relationship first in the batch)
            dim.Delete();
            Assert.IsFalse(handler.Model.Tables.Contains("DimCustomer"));
            Assert.AreEqual(0, handler.Model.Relationships.Count);

            var pending = handler.UndoManager.GetPendingChanges();
            Assert.IsTrue(pending.Count >= 2, "Expected both Relationship and Table deletion entries.");

            // Selective undo in the exact forward order returned by GetPendingChanges() must restore Table before Relationship
            var undone = handler.UndoManager.UndoSelectedPendingChanges(pending);
            Assert.AreEqual(pending.Count, undone);
            Assert.IsTrue(handler.Model.Tables.Contains("DimCustomer"));
            Assert.AreEqual(1, handler.Model.Relationships.Count);
            Assert.AreEqual(0, handler.UndoManager.GetPendingChanges().Count);
        }
    }
}
