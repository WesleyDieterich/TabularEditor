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
                new PendingChangeEntry(1, "Edit Expression", "Measure 'Total'", false),
                new PendingChangeEntry(2, "Add Measure", "Measure 'Margin'", false)
            };

            using (var confirmNoDrafts = new SaveModelConfirmDialog("Sales", pending, 0))
            {
                Assert.AreEqual(SaveConfirmChoice.Cancel, confirmNoDrafts.Choice);
            }

            using (var confirmWithDrafts = new SaveModelConfirmDialog("Sales", pending, 2))
            {
                Assert.AreEqual(SaveConfirmChoice.Cancel, confirmWithDrafts.Choice);
            }

            using (var conflict = new SaveConflictDialog(42, DateTime.UtcNow, 40))
            {
                Assert.AreEqual(SaveConflictChoice.Cancel, conflict.Choice);
            }
        }
    }
}
