using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Serialization;
using TabularEditor.TOMWrapper.Undo;
using TabularEditor.UI;
using TabularEditor.UI.Dialogs;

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
    }
}
