using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.PropertyGridUI;
using TabularEditor.Scripting;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.PowerBI;
using TabularEditor.TOMWrapper.Utils;
using TabularEditor.UI.Dialogs;
using TabularEditor.UIServices;
using TOM = Microsoft.AnalysisServices.Tabular;

namespace TabularEditor.UI.Actions
{
    public class ModelActionManager : List<IBaseAction>
    {
        public bool HandleKeyPress(Keys cmdKeys)
        {
            if (ShortcutActions.TryGetValue(cmdKeys, out var acts))
            {
                foreach (var act in acts)
                {
                    if (!act.Enabled(null)) continue;
                    act.Execute(null);
                    return true;
                }
            }
            return false;
        }

        public void RegisterShortcut(Keys shortcut, Action action)
        {
            if (!ShortcutActions.TryGetValue(shortcut, out var list))
            {
                list = new List<Action>();
                ShortcutActions[shortcut] = list;
            }
            list.Add(action);
        }

        // TODO: Refactor how adding actions with a shortcut works, to avoid singleton references and so on...
        public Dictionary<Keys, List<Action>> ShortcutActions = new Dictionary<Keys, List<Action>>();

        public void RemoveMacros()
        {
            for(var i = this.Count - 1; i >= 0; i--)
            {
                if (this[i] is MacroAction) this.RemoveAt(i);
            }
        }

        /// <summary>
        /// When an Action is executed, it will set this field.
        /// </summary>
        public Action LastActionExecuted = null;

        public List<ITabularNamedObject> SelectObjects = new List<ITabularNamedObject>();

        public Action Delete { get; private set; }

        public TabularModelHandler Handler { get { return UI.UIController.Current.Handler; } }

        private PowerBIGovernance Governance => Handler.PowerBIGovernance;

        public void CreateStandardActions()
        {
            var csDialog = new CultureSelectDialog();

            // -----------------------------------------------------------------
            // 1. Primary & Data actions
            // -----------------------------------------------------------------

            // Edit in Expression Editor (first item in context menu for expression-bearing objects):
            Add(new Action(
                (s, m) => s.DirectCount == 1 && s.Direct.FirstOrDefault() is IExpressionObject expr && UIController.Current.CanOpenExpressionFromTree(expr),
                (s, m) => UIController.Current.ExpressionEditor_Edit((IExpressionObject)s.Direct.First()),
                (s, m) => "Edit",
                true, Context.SingularObjects ^ Context.Model));

            // Edit column mappings:
            Add(new Action((s, m) => s.DirectCount == 1, (s, m) => EditColumnMappings(s.Calendar), (s, m) => "Edit Column Mappings...", true, Context.Calendar));

            // Preview Data:
            Add(new Action((s, m) => Handler.IsConnected && s.DirectCount == 1 && s.Direct.FirstOrDefault() is Table,
                (s, m) => FormMain.Singleton.PreviewTableData(s.Table), (s, m) => "Preview Data",
                false, Context.Table | Context.CalculationGroupTable));

            // Refresh Data (Model, Tables folder, 1+ Tables, 1+ Partitions, or 1+ Columns -> parent tables):
            const Context refreshContexts = Context.Model | Context.Tables | Context.Table | Context.CalculationGroupTable | Context.Partition | Context.Column;
            foreach (var refreshType in new[] { RefreshType.Full, RefreshType.Calculate, RefreshType.DataOnly,
                RefreshType.Automatic, RefreshType.Defragment, RefreshType.ClearValues })
            {
                Add(new Action(
                    (s, m) =>
                    {
                        if (!Handler.IsConnected) return false;
                        var targets = ResolveRefreshTargets(s, m);
                        if (targets.Length == 0) return false;
                        if (refreshType == RefreshType.Defragment && targets.All(t => t is Partition)) return false;
                        return true;
                    },
                    (s, m) =>
                    {
                        var targets = ResolveRefreshTargets(s, m);
                        if (targets.Length > 0)
                            FormMain.Singleton.RefreshModelData(targets, refreshType, "Manual");
                    },
                    (s, m) => RefreshMenuLabel(s, m) + @"\" + RefreshHistory.ModeName(refreshType),
                    true, refreshContexts));
            }

            // -----------------------------------------------------------------
            // 2. Create & Import
            // -----------------------------------------------------------------
            Add(new Separator());

            // "New > Display Folder"
            Add(new Action((s, m) => Governance.AllowEditProperty(s, TOMWrapper.Properties.DISPLAYFOLDER) && s.Count >= 1 && SingleTable(s),
                (s, m) => {
                    var orgDF = (s.Direct.FirstOrDefault() as IFolderObject)?.GetDisplayFolder(Handler.Tree.Culture);
                    var newDF = string.IsNullOrWhiteSpace(orgDF) ? "New folder" : (orgDF + @"\New folder");
                    Folder.CreateFolder(s.Table, newDF).Edit().Expand();
                    s.ReplaceFolder(orgDF, newDF, Handler.Tree.Culture);
                },
                (s, m) => @"New\Display Folder", true, Context.TableObject));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(CalculationItem)) && s.Count == 1, (s, m) => s.CalculationGroup.AddCalculationItem().Edit(), (s, m) => @"New\Calculation Item", false, Context.CalculationGroupTable));

            Add(new Separator(@"New"));

            // Add measure:
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Measure)) && (s.Count == 1 || s.Context.HasX(Context.TableObject)), (s, m) => s.Table.AddMeasure(displayFolder: s.CurrentFolder).Vis().Edit(), (s, m) => @"New\Measure", true, Context.CalculationGroupTable | Context.Table | Context.TableObject, Keys.Alt | Keys.D1));

            // Add calc column:
            Add(new Action((s, m) => Governance.AllowCreate(typeof(CalculatedColumn)) && (s.Count == 1 || s.Context.HasX(Context.TableObject)), (s, m) => s.Table.AddCalculatedColumn(displayFolder: s.CurrentFolder).Vis().Edit(), (s, m) => @"New\Calculated Column", true, Context.CalculationGroupTable | Context.Table | Context.TableObject, Keys.Alt | Keys.D2));

            // Add calc table column:
            Add(new Action((s, m) => Governance.AllowCreate(typeof(CalculatedTableColumn))
                && Handler.SourceType != ModelSourceType.Database
                && (s.Count == 1 || s.Context.HasX(Context.TableObject))
                && (s.Table is CalculatedTable),
                (s, m) => (s.Table as CalculatedTable).AddCalculatedTableColumn(displayFolder: s.CurrentFolder).Vis().Edit(), (s, m) => @"New\Calculated Table Column", true, Context.Table | Context.TableObject));

            // Add hierarchy:
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Hierarchy)) && (s.Count == 1 || s.Context.HasX(Context.TableObject)) && SingleTable(s),
                (s, m) => s.Table.AddHierarchy(displayFolder: s.CurrentFolder, levels: s.Direct.OfType<Column>().ToArray()).Expand().Vis().Edit(),
                (s, m) => @"New\Hierarchy", true, Context.CalculationGroupTable | Context.Table | Context.TableObject, Keys.Alt | Keys.D3));

            // Add data column:
            Add(new Action((s, m) => Governance.AllowCreate(typeof(DataColumn)) && (s.Count == 1 || s.Context.HasX(Context.TableObject)) && !(s.Table is CalculatedTable), (s, m) => s.Table.AddDataColumn(displayFolder: s.CurrentFolder).Vis().Edit(), (s, m) => @"New\Data Column", true, Context.CalculationGroupTable | Context.Table | Context.TableObject, Keys.Alt | Keys.D4));

            // Add calendar:
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Calendar)) && (s.Count == 1 || s.Context.HasX(Context.TableObject)), (s, m) => s.Table.AddCalendar().Edit(), (s, m) => @"New\Calendar", true, Context.Calendar | Context.CalendarCollection | Context.CalculationGroupTable | Context.Table | Context.TableObject, Keys.Alt | Keys.D7));

            // Add KPI:
            Add(new Action((s, m) => Governance.AllowCreate(typeof(KPI)) && s.Count == 1 && !s.Folders.Any(), (s, m) => s.Measure.AddKPI().Edit(), (s, m) => @"New\KPI", true, Context.Measure));

            Add(new Separator(@"New"));

            Add(new Action(
                (s, m) => Governance.AllowCreate(typeof(Partition)) && s.Count == 1 && s.Table.Partitions.GetSupportedPartitionTypes().Contains(typeof(Partition)),
                (s, m) => Partition.CreateNew(s.Table).Edit(),
                (s, m) => @"New\Partition" + (Handler.CompatibilityLevel >= 1400 ? " (Legacy)" : ""), true, Context.Table));
            Add(new Action(
                (s, m) => Governance.AllowCreate(typeof(MPartition)) && s.Count == 1 && s.Table.Partitions.GetSupportedPartitionTypes().Contains(typeof(MPartition)),
                (s, m) => MPartition.CreateNew(s.Table).Edit(),
                (s, m) => @"New\Partition (Power Query)", true, Context.Table));
            Add(new Action(
                (s, m) => Governance.AllowCreate(typeof(PolicyRangePartition)) && s.Count == 1 && s.Table.Partitions.GetSupportedPartitionTypes().Contains(typeof(PolicyRangePartition)),
                (s, m) => MPartition.CreateNew(s.Table).Edit(),
                (s, m) => @"New\Partition (Policy Range)", true, Context.Table));
            Add(new Action(
                (s, m) => Governance.AllowCreate(typeof(EntityPartition)) && s.Count == 1 && s.Table.Partitions.GetSupportedPartitionTypes().Contains(typeof(EntityPartition)),
                (s, m) => MPartition.CreateNew(s.Table).Edit(),
                (s, m) => @"New\Partition (DQ over AS)", true, Context.Table));

            Add(new Action(
                (s, m) => Governance.AllowCreate(typeof(Partition)) && s.Table.Partitions.GetSupportedPartitionTypes().Contains(typeof(Partition)),
                (s, m) => Partition.CreateNew(s.Table).Edit(),
                (s, m) => @"New Partition" + (Handler.CompatibilityLevel >= 1400 ? " (Legacy)" : ""), true, Context.PartitionCollection | Context.Partition));
            Add(new Action(
                (s, m) => Governance.AllowCreate(typeof(MPartition)) && s.Table.Partitions.GetSupportedPartitionTypes().Contains(typeof(MPartition)),
                (s, m) => MPartition.CreateNew(s.Table).Edit(),
                (s, m) => @"New Partition (Power Query)", true, Context.PartitionCollection | Context.Partition));
            Add(new Action(
                (s, m) => Governance.AllowCreate(typeof(PolicyRangePartition)) && s.Table.Partitions.GetSupportedPartitionTypes().Contains(typeof(PolicyRangePartition)),
                (s, m) => MPartition.CreateNew(s.Table).Edit(),
                (s, m) => @"New Partition (Policy Range)", true, Context.PartitionCollection | Context.Partition));
            Add(new Action(
                (s, m) => Governance.AllowCreate(typeof(EntityPartition)) && s.Table.Partitions.GetSupportedPartitionTypes().Contains(typeof(EntityPartition)),
                (s, m) => MPartition.CreateNew(s.Table).Edit(),
                (s, m) => @"New Partition (DQ over AS)", true, Context.PartitionCollection | Context.Partition));

            Add(new Action((s, m) => Governance.AllowCreate(typeof(Table)) && (m.DataSources.Any() || Handler.CompatibilityLevel >= 1400), (s, m) => m.AddTable().Vis().Edit(), (s, m) => @"New\Table", false, Context.Tables | Context.Model, Keys.Alt | Keys.D5));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(CalculatedTable)), (s, m) => m.AddCalculatedTable().Vis().Edit(), (s, m) => @"New\Calculated Table", false, Context.Tables | Context.Model, Keys.Alt | Keys.D6));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(CalculationGroupTable)) && Handler.CompatibilityLevel >= 1470, (s, m) => m.AddCalculationGroup().Vis().Edit(), (s, m) => @"New\Calculation Group", false, Context.Tables | Context.Model, Keys.Alt | Keys.D8));

            Add(new Action((s, m) => Governance.AllowCreate(typeof(CalculationItem)) && s.Count == 1, (s, m) => s.CalculationGroup.AddCalculationItem().Edit(), (s, m) => @"New Calculation Item", false, Context.CalculationItemCollection));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(CalculationItem)), (s, m) => s.CalculationItems.First().CalculationGroupTable.AddCalculationItem().Edit(), (s, m) => @"New Calculation Item", false, Context.CalculationItem));

            Add(new Action((s, m) => Governance.AllowCreate(typeof(ProviderDataSource)), (s, m) => m.AddDataSource().Edit(), (s, m) => @"New\Data Source (Legacy)", false, Context.DataSources | Context.Model));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(StructuredDataSource)) && Handler.CompatibilityLevel >= 1400, (s, m) => m.AddStructuredDataSource().Edit(), (s, m) => @"New\Data Source (Power Query)", false, Context.DataSources | Context.Model));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Perspective)), (s, m) => m.AddPerspective().Edit(), (s, m) => @"New\Perspective", false, Context.Model | Context.Perspectives | Context.Perspective));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Function)), (s, m) => m.AddFunction().Edit(), (s, m) => @"New\User-Defined Function", false, Context.Model | Context.Functions | Context.Function));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(NamedExpression)), (s, m) => m.AddExpression().Edit(), (s, m) => @"New\Shared Expression", false, Context.Model | Context.Expressions | Context.Expression));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(SingleColumnRelationship)) && m.Tables.Count(t => t.Columns.Any()) >= 2, (s, m) =>
            {
                var result = ModelDiagram.RelationshipDialog.Show(FormMain.Singleton, Handler, new ModelDiagram.RelationshipSpec());
                if (result != null)
                {
                    var created = ModelDiagram.RelationshipEdits.Create(result);
                    created.Select();
                }
            }, (s, m) => @"New\Relationship", false, Context.Relationship | Context.Relationships | Context.Model));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(ModelRole)), (s, m) => m.AddRole().Edit(), (s, m) => @"New\Role", false, Context.Model | Context.Roles | Context.Role));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Culture)), (s, m) => {
                var res = csDialog.ShowDialog();
                if (res == DialogResult.OK)
                {
                    m.AddTranslation(csDialog.SelectedCulture.Name).Edit();
                }
            }, (s, m) => @"New\Translation", true, Context.Model | Context.Translations | Context.Translation));

            Add(new CreateRelationshipAction(CreateRelationshipDirection.To));
            Add(new CreateRelationshipAction(CreateRelationshipDirection.From));

            // "Add to Hierarchy"
            Add(new MultiAction((s, m, p) => Governance.AllowEditProperty(ObjectType.Hierarchy, TOMWrapper.Properties.LEVELS) && SingleTable(s) && (
                ((p == null) && s.Table.Hierarchies.Any()) ||
                ((p != null) && !(p as Hierarchy).Levels.Select(l => l.Column).Intersect(s.Columns).Any())),
                (s, m, p) => (p as Hierarchy).AddLevels(s.Columns),
                (s, m, p) => (p as Hierarchy).Name,
                (s, m) => s.Table.Hierarchies.AsEnumerable(), "Add to Hierarchy", true, Context.Column));

            // Import & Schema submenu:
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Table)), (s, m) => ImportTablesWizard.ShowWizard(m), (s, m) => @"Import && Schema\Import Tables...", true, Context.Model | Context.Tables));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(DataColumn)) && s.DirectCount == 1 && s.DataSource is ProviderDataSource, (s, m) => ImportTablesWizard.ShowWizard(m, s.DataSource as ProviderDataSource), (s, m) => @"Import && Schema\Import Tables...", true, Context.DataSource));
            Add(new Action((s, m) => true, ImportTmdl, (s, m) => @"Import && Schema\Import TMDL...", true, Context.Model | Context.Functions));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(DataColumn)) && s.DirectCount == 1 && s.Table.Partitions.Count > 0 && s.Table.Partitions[0].DataSource is ProviderDataSource, (s, m) => ImportTablesWizard.ShowWizard(s.Table), (s, m) => @"Import && Schema\Select Columns...", true, Context.Table));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(DataColumn)) && m.DataSources.Any(ds => ds.Type == DataSourceType.Provider), (s, m) => ScriptHelper.SchemaCheck(m), (s, m) => @"Import && Schema\Refresh Metadata...", true, Context.Model | Context.Tables));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(DataColumn)) && s.DirectCount == 1 && m.DataSources.Any(ds => ds.Type == DataSourceType.Provider) && s.Table.Partitions.Count > 0 && s.Table.Partitions[0].DataSource is ProviderDataSource, (s, m) => ScriptHelper.SchemaCheck(s.Table), (s, m) => @"Import && Schema\Refresh Metadata...", true, Context.Table));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(DataColumn)) && s.DirectCount == 1 && m.DataSources.Any(ds => ds.Type == DataSourceType.Provider) && s.DataSource is ProviderDataSource, (s, m) => ScriptHelper.SchemaCheck(s.DataSource as ProviderDataSource), (s, m) => @"Import && Schema\Refresh Metadata...", true, Context.DataSource));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(DataColumn)) && s.DirectCount == 1 && m.DataSources.Any(ds => ds.Type == DataSourceType.Provider) && s.Partition.DataSource is ProviderDataSource, (s, m) => ScriptHelper.SchemaCheck(s.Partition), (s, m) => @"Import && Schema\Refresh Metadata...", true, Context.Partition));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Partition)) && s.DirectCount == 1 && s.Table.EnableRefreshPolicy, (s, m) => s.Table.ApplyRefreshPolicy(), (s, m) => @"Import && Schema\Apply Refresh Policy", true, Context.Table));

            // Translations import/export:
            Add(new Action((s, m) => m.Cultures.Count > 0, (s, m) => UIController.Current.Translations_ExportAll(), (s, m) => "Export Translations...", false, Context.Translations | Context.Tool));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Culture)) && true, (s, m) => UIController.Current.Translations_Import(), (s, m) => "Import Translations...", true, Context.Translations | Context.Tool));
            Add(new Action((s, m) => true, (s, m) => UIController.Current.Translations_ExportSelected(), (s, m) => string.Format("Export {0} Translation{1}...", s.Count, s.Count == 1 ? "" : "s"), true, Context.Translation));

            // -----------------------------------------------------------------
            // 3. Organize (Rename, Duplicate, Delete)
            // -----------------------------------------------------------------
            Add(new Separator());

            // Rename single object (inline in Model Explorer):
            Add(new Action(
                (s, m) => s.DirectCount == 1 && s.Direct.FirstOrDefault() is ITabularNamedObject tno && tno.CanEditName(),
                (s, m) => UIController.Current.EditName(s.Direct.First()),
                (s, m) => "Rename",
                true, Context.SingularObjects ^ Context.Model, Keys.F2));

            // Batch Rename
            Add(new Action((s, m) => Governance.AllowEditProperty(s.Direct, TOMWrapper.Properties.NAME) && s.DirectCount > 1, (s, m) =>
            {
                var form = Dialogs.ReplaceForm.Singleton;
                form.Text = "Batch Rename - (" + s.Direct.Summary() + " selected)";
                var res = form.ShowDialog();
                if (res == DialogResult.Cancel) return;
                s.Direct.Rename(form.Pattern, form.ReplaceWith, form.RegEx, form.IncludeTranslations);
            }, (s, m) => "Batch Rename...", true, Context.Function | Context.DataObjects | Context.Level | Context.CalculationItem | Context.Partition, Keys.F2)
            { ToolTip = "Opens a dialog that lets you rename all the selected objects at once. Folders are not renamed, but objects inside folders are." });

            // Batch Rename Children
            Add(new Action((s, m) => CanBatchRenameChildren(s, m), (s, m) =>
            {
                var form = Dialogs.ReplaceForm.Singleton;
                var sel = new UISelectionList<ITabularNamedObject>(
                    s.Direct.OfType<ITabularObjectContainer>().SelectMany(t => t.GetChildren())
                    .Concat(s.Hierarchies.SelectMany(t => t.Levels))
                    .OfType<ITabularNamedObject>());
                form.Text = "Batch Rename - (" + sel.Summary() + ")";
                var res = form.ShowDialog();
                if (res == DialogResult.Cancel) return;
                sel.Rename(form.Pattern, form.ReplaceWith, form.RegEx, form.IncludeTranslations);
            }, (s, m) => "Batch Rename Children...", true, Context.DataObjects | Context.PartitionCollection, Keys.Shift | Keys.F2)
            { ToolTip = "Opens a dialog that lets you rename all children of the selected objects at once. Folders are not renamed, but objects inside folders are." });

            // Duplicate
            Add(new Action((s, m) => Governance.AllowCreate(s),
                (s, m) => s.ForEach(i =>
                {
                    var obj = (i as IClonableObject).Clone(includeTranslations: i is ITranslatableObject && Preferences.Current.Copy_IncludeTranslations);
                    if (s.Count == 1) obj.Edit();
                }),
                (s, m) => "Duplicate", true, Context.TableObject | Context.Calendar | Context.Partition | Context.CalculationItem));

            Add(new Action((s, m) => Governance.AllowCreate(s) && s.Count == 1, (s, m) => s.Table.Clone().Edit(), (s, m) => "Duplicate", true, Context.Table));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(CalculationGroupTable)) && s.Count == 1, (s, m) => s.CalculationGroup.Clone().Edit(), (s, m) => "Duplicate", true, Context.CalculationGroupTable));

            Add(new Action((s, m) => Governance.AllowCreate(typeof(Culture)) && s.Count == 1,
                (s, m) => s.ForEach(i =>
                {
                    var res = csDialog.ShowDialog();
                    if (res == DialogResult.OK) (i as IClonableObject).Clone(csDialog.SelectedCulture.Name, false).Edit();
                }),
                (s, m) => "Duplicate", true, Context.Translation));

            Add(new Action((s, m) => Governance.AllowCreate(typeof(Perspective)) && s.Count == 1, (s, m) => s.ForEach(i => (i as IClonableObject).Clone(null, Preferences.Current.Copy_IncludeTranslations).Edit()), (s, m) => "Duplicate", true, Context.Perspective));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(ModelRole)) && s.Count == 1, (s, m) => s.ForEach(i => (i as IClonableObject).Clone(null, Preferences.Current.Copy_IncludeTranslations).Edit()), (s, m) => "Duplicate", true, Context.Role));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Function)) && s.Count == 1, (s, m) => s.ForEach(i => (i as IClonableObject).Clone(null, Preferences.Current.Copy_IncludeTranslations).Edit()), (s, m) => "Duplicate", true, Context.Function));

            // Delete Action
            Delete = new Action((s, m) => Governance.AllowDelete(s) && s.Count >= 1,
                (s, m) => {
                    var deletable = new List<ITabularNamedObject>();
                    string blockedWarning = null;

                    if (s.Count == 1)
                    {
                        string message;
                        if (!s.First().CanDelete(out message))
                        {
                            AppMessageBox.Show(message, s.Summary() + " cannot be deleted.", MessageBoxButtons.OK, MessageBoxIcon.Stop);
                            return;
                        }
                        deletable.Add(s.First());
                        if (!string.IsNullOrEmpty(message))
                            blockedWarning = message;
                    }
                    else
                    {
                        var anyBlocked = false;
                        foreach (var o in s)
                        {
                            string message;
                            if (o.CanDelete(out message))
                                deletable.Add(o);
                            else
                                anyBlocked = true;
                        }
                        if (deletable.Count == 0)
                        {
                            AppMessageBox.Show("None of the selected objects can be deleted.", s.Summary(), MessageBoxButtons.OK, MessageBoxIcon.Stop);
                            return;
                        }
                        if (anyBlocked)
                            blockedWarning = "One or more of the selected objects cannot be deleted and will be skipped.";
                    }

                    var impacts = DeleteImpactAnalyzer.Analyze(m, deletable);
                    if (impacts.Count > 0)
                    {
                        using (var dlg = new DeleteImpactDialog(s.Summary(), deletable.Count, impacts, blockedWarning))
                        {
                            if (dlg.ShowDialog(FormMain.Singleton) != DialogResult.OK)
                                return;

                            if (dlg.AdditionalObjectsToDelete.Count > 0)
                            {
                                DeleteImpactAnalyzer.ExecuteDeleteWithExtras(
                                    m.Handler,
                                    deletable,
                                    dlg.AdditionalObjectsToDelete,
                                    "delete " + s.Summary());
                                return;
                            }
                        }
                    }
                    else if (!string.IsNullOrEmpty(blockedWarning))
                    {
                        var mr = MessageBox.Show(blockedWarning + "\n\nProceed with deletion?", "Confirm deletion", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                        if (mr == DialogResult.Cancel) return;
                    }
                    else if (s.Count > 1)
                    {
                        var mr = MessageBox.Show("Are you sure you want to delete the selected objects?", s.Summary(), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                        if (mr == DialogResult.Cancel) return;
                    }

                    s.Delete();
                }, (s, m) => "Delete " + s.Summary() + "...", true, Context.SingularObjects ^ Context.Model);
            Add(Delete);

            // -----------------------------------------------------------------
            // 4. Visibility, Perspectives & Properties
            // -----------------------------------------------------------------
            Add(new Separator());

            // Relationship actions:
            Add(new Action((s, m) => Governance.AllowEditProperty(ObjectType.Relationship, TOMWrapper.Properties.ISACTIVE) && s.SingleColumnRelationships.Any(o => !o.IsActive), (s, m) => s.SingleColumnRelationships.IsActive = true, (s, m) => "Activate", true, Context.Relationship));
            Add(new Action((s, m) => Governance.AllowEditProperty(ObjectType.Relationship, TOMWrapper.Properties.ISACTIVE) && s.SingleColumnRelationships.Any(o => o.IsActive), (s, m) => s.SingleColumnRelationships.IsActive = false, (s, m) => "Deactivate", true, Context.Relationship));
            Add(new Action((s, m) => Governance.AllowEditProperty(ObjectType.Relationship, TOMWrapper.Properties.FROMCOLUMN), (s, m) => s.SingleColumnRelationships.ForEach(r => {
                var fc = r.FromColumn; r.FromColumn = null;
                var tc = r.ToColumn; r.ToColumn = null;
                r.FromColumn = tc;
                r.ToColumn = fc;
            }), (s, m) => "Reverse Direction", false, Context.Relationship));

            // Visibility:
            Add(new Action((s, m) => Governance.AllowEditProperty(s, TOMWrapper.Properties.ISHIDDEN) && s.OfType<IHideableObject>().Any(o => o.IsHidden), (s, m) => s.IsHidden = false, (s, m) => "Unhide", true, Context.DataObjects | Context.Function, Keys.Control | Keys.U));
            Add(new Action((s, m) => Governance.AllowEditProperty(s, TOMWrapper.Properties.ISHIDDEN) && s.OfType<IHideableObject>().Any(o => !o.IsHidden), (s, m) => s.IsHidden = true, (s, m) => "Hide", true, Context.DataObjects | Context.Function, Keys.Control | Keys.I));

            // Perspectives (unified submenu):
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Perspective)) && m.Perspectives.Any() && s.OfType<ITabularPerspectiveObject>().Any(), (s, m) => s.ShowInAllPerspectives(), (s, m) => @"Perspectives\Show in All", true, Context.DataObjects));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Perspective)) && m.Perspectives.Any() && s.OfType<ITabularPerspectiveObject>().Any(), (s, m) => s.HideInAllPerspectives(), (s, m) => @"Perspectives\Hide in All", true, Context.DataObjects));
            Add(new Separator(@"Perspectives"));
            Add(new MultiAction((s, m, p) => Governance.AllowCreate(typeof(Perspective)) && s.OfType<ITabularPerspectiveObject>().Any(obj => p == null || !obj.InPerspective[p as Perspective]),
                (s, m, p) => s.ShowInPerspective(p as Perspective),
                (s, m, p) => (p as Perspective).Name,
                (s, m) => m.Perspectives, @"Perspectives\Show in", true, Context.DataObjects));
            Add(new MultiAction((s, m, p) => Governance.AllowCreate(typeof(Perspective)) && s.OfType<ITabularPerspectiveObject>().Any(obj => p == null || obj.InPerspective[p as Perspective]),
                (s, m, p) => s.HideInPerspective(p as Perspective),
                (s, m, p) => (p as Perspective).Name,
                (s, m) => m.Perspectives, @"Perspectives\Hide in", true, Context.DataObjects));

            // Table properties:
            Add(new Action((s, m) => Governance.AllowEditProperty(ObjectType.Column, TOMWrapper.Properties.ISKEY) && Governance.AllowEditProperty(ObjectType.Column, TOMWrapper.Properties.DATACATEGORY) && s.DirectCount == 1 && s.Table.Columns.Any(c => c.DataType == DataType.DateTime), (s, m) => UIController.Current.MarkAsDateTableDialog.Go(s.Table), (s, m) => "Mark as Date Table...", true, Context.Table));

            // -----------------------------------------------------------------
            // 5. Inspect & Script
            // -----------------------------------------------------------------
            Add(new Separator());

            // Dependencies:
            Add(new Action((s, m) => s.DirectCount == 1 && s.Direct.First() is IDaxObject, (s, m) =>
            {
                UIController.Current.ShowDependencies(s.Direct.First() as IDaxObject);
            }, (s, m) => "Dependencies", true, Context.Calendar | Context.Table | Context.TableObject | Context.CalculationItem | Context.Function, Keys.F3));

            // Model Diagram (new focused layout):
            Add(new Action((s, m) => s.DirectCount == 1 && (s.Direct.First() is Table || s.Direct.First() is SingleColumnRelationship), (s, m) =>
            {
                var item = s.Direct.First();
                if (item is Table table)
                    FormMain.Singleton.ShowTableInModelDiagram(table);
                else if (item is SingleColumnRelationship rel)
                    FormMain.Singleton.ShowRelationshipInModelDiagram(rel);
            }, (s, m) => "Model Diagram", true, Context.Table | Context.CalculationGroupTable | Context.Relationship));

            // Object Lineage (visual canvas):
            Add(new Action((s, m) => s.DirectCount == 1 && (s.Direct.First() is IDaxObject || s.Direct.First() is NamedExpression), (s, m) =>
            {
                FormMain.Singleton.ShowLineage(s.Direct.First());
            }, (s, m) => "Object Lineage", true, Context.Calendar | Context.Table | Context.CalculationGroupTable | Context.TableObject | Context.CalculationItem | Context.Function | Context.Expression));

            // Filter Dump Measure (debugging aid):
            const Context filterDumpSelection = Context.Table | Context.CalculationGroupTable | Context.TableObject | Context.Level;
            const Context filterDumpAll = filterDumpSelection | Context.Model | Context.Tables;
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Measure)) && FilterDump.ColumnsFromSelection(s).Count > 0,
                (s, m) => AddFilterDumpMeasure(s, m, FilterDump.ColumnsFromSelection(s)),
                (s, m) => @"Filter Dump Measure\Add to Model (Selection)", true, filterDumpSelection));
            Add(new Action((s, m) => Governance.AllowCreate(typeof(Measure)) && m.Tables.Any(),
                (s, m) => AddFilterDumpMeasure(s, m, FilterDump.AllColumns(m)),
                (s, m) => @"Filter Dump Measure\Add to Model (All Tables)", true, filterDumpAll));
            Add(new Action((s, m) => FilterDump.ColumnsFromSelection(s).Count > 0,
                (s, m) => DefineFilterDumpInQuery(s, m, FilterDump.ColumnsFromSelection(s)),
                (s, m) => @"Filter Dump Measure\Define in DAX Query (Selection)", true, filterDumpSelection));
            Add(new Action((s, m) => m.Tables.Any(),
                (s, m) => DefineFilterDumpInQuery(s, m, FilterDump.AllColumns(m)),
                (s, m) => @"Filter Dump Measure\Define in DAX Query (All Tables)", true, filterDumpAll));

            // Script actions:
            Add(new Action((s, m) => s.DirectCount == 1, (s, m) => UIServices.ClipboardHelper.TrySetText(Scripter.ScriptCreateOrReplace(s.OfType<TabularNamedObject>().FirstOrDefault())), (s, m) => @"Script\Create or Replace\To Clipboard", true, Context.Scriptable));
            Add(new Action((s, m) => s.DirectCount == 1, (s, m) => UIServices.ClipboardHelper.TrySetText(Scripter.ScriptCreate(s.OfType<TabularNamedObject>().FirstOrDefault())), (s, m) => @"Script\Create\To Clipboard", true, Context.Scriptable));
            Add(new Action((s, m) => s.DirectCount == 1, (s, m) => UIServices.ClipboardHelper.TrySetText(Scripter.ScriptAlter(s.OfType<TabularNamedObject>().FirstOrDefault())), (s, m) => @"Script\Alter\To Clipboard", true, Context.Scriptable));
            Add(new Action((s, m) => s.DirectCount == 1, (s, m) => UIServices.ClipboardHelper.TrySetText(Scripter.ScriptDelete(s.OfType<TabularNamedObject>().FirstOrDefault())), (s, m) => @"Script\Delete\To Clipboard", true, Context.Scriptable));
            Add(new Action((s, m) => s.DirectCount == 1, (s, m) => SaveScriptToFile(Scripter.ScriptCreateOrReplace(s.OfType<TabularNamedObject>().FirstOrDefault())), (s, m) => @"Script\Create or Replace\To File...", true, Context.Scriptable));
            Add(new Action((s, m) => s.DirectCount == 1, (s, m) => SaveScriptToFile(Scripter.ScriptCreate(s.OfType<TabularNamedObject>().FirstOrDefault())), (s, m) => @"Script\Create\To File...", true, Context.Scriptable));
            Add(new Action((s, m) => s.DirectCount == 1, (s, m) => SaveScriptToFile(Scripter.ScriptAlter(s.OfType<TabularNamedObject>().FirstOrDefault())), (s, m) => @"Script\Alter\To File...", true, Context.Scriptable));
            Add(new Action((s, m) => s.DirectCount == 1, (s, m) => SaveScriptToFile(Scripter.ScriptDelete(s.OfType<TabularNamedObject>().FirstOrDefault())), (s, m) => @"Script\Delete\To File...", true, Context.Scriptable));

            Add(new Action((s, m) => s.DirectCount > 1, (s, m) => UIServices.ClipboardHelper.TrySetText(Scripter.ScriptMergePartitions(s.OfType<Partition>().ToList())), (s, m) => @"Script\Merge Partitions\To Clipboard", true, Context.Partition));
            Add(new Action((s, m) => s.DirectCount > 1, (s, m) => SaveScriptToFile(Scripter.ScriptMergePartitions(s.OfType<Partition>().ToList())), (s, m) => @"Script\Merge Partitions\To File...", true, Context.Partition));

            Add(new RefreshAction(true));
            Add(new RefreshAction(false));

            // -----------------------------------------------------------------
            // 6. Tree navigation (grouped submenu)
            // -----------------------------------------------------------------
            Add(new Separator());
            var expandContext = Context.Model | Context.Groups | Context.Table | Context.CalculationGroupTable | Context.TableObject | Context.PartitionCollection | Context.CalendarCollection;
            Add(new Action((s, m) => UIController.Current.Tree_HasExpandableSelection, (s, m) => UIController.Current.Tree_ExpandSelected(), (s, m) => @"Tree\Expand", true, expandContext));
            Add(new Action((s, m) => UIController.Current.Tree_HasExpandableSelection, (s, m) => UIController.Current.Tree_CollapseSelected(), (s, m) => @"Tree\Collapse", true, expandContext));
            Add(new Separator(@"Tree"));
            Add(new Action((s, m) => UIController.Current.Tree_HasExpandableSelection, (s, m) => UIController.Current.Tree_ExpandAll(), (s, m) => @"Tree\Expand All", true, expandContext));
            Add(new Action((s, m) => UIController.Current.Tree_HasExpandableSelection, (s, m) => UIController.Current.Tree_CollapseAll(), (s, m) => @"Tree\Collapse All", true, expandContext));
        }

        internal static TabularNamedObject[] ResolveRefreshTargets(UITreeSelection s, Model m)
        {
            if (s == null || m == null) return Array.Empty<TabularNamedObject>();

            if (s.Context == Context.Model || s.Context == Context.Tables)
                return new TabularNamedObject[] { m };

            var direct = s.Direct.ToList();
            if (direct.Count == 0) return Array.Empty<TabularNamedObject>();

            if (direct.All(o => o is Table))
                return direct.OfType<Table>().Cast<TabularNamedObject>().ToArray();

            if (direct.All(o => o is Partition))
                return direct.OfType<Partition>().Cast<TabularNamedObject>().ToArray();

            if (direct.All(o => o is Column))
            {
                return direct.OfType<Column>()
                    .Select(c => c.Table)
                    .Where(t => t != null)
                    .Distinct()
                    .Cast<TabularNamedObject>()
                    .ToArray();
            }

            return Array.Empty<TabularNamedObject>();
        }

        internal static string RefreshMenuLabel(UITreeSelection s, Model m)
        {
            if (s == null || m == null) return "Refresh Data";
            if (s.Context == Context.Tables) return "Refresh Data (All Tables)";

            var targets = ResolveRefreshTargets(s, m);
            if (targets.Length == 0) return "Refresh Data";
            if (targets.Length == 1 && targets[0] is Model) return "Refresh Data";

            if (s.Direct.Any() && s.Direct.All(o => o is Column))
            {
                return targets.Length == 1
                    ? $"Refresh Table ({targets[0].Name})"
                    : $"Refresh Tables ({targets.Length} tables)";
            }

            if (targets.Length > 1)
            {
                return targets.All(t => t is Partition)
                    ? $"Refresh Data ({targets.Length} partitions)"
                    : $"Refresh Data ({targets.Length} tables)";
            }

            return "Refresh Data";
        }

        private bool CanBatchRenameChildren(UITreeSelection s, Model m)
        {
            return Governance.AllowEditProperty(s.Concat(s.Tables.SelectMany(t => t.GetChildren())), TOMWrapper.Properties.NAME)
                && (s.Context == Context.Table || s.Direct.Any(i => i is Folder) || s.Context == Context.PartitionCollection);
        }

        private void ImportTmdl(UITreeSelection s, Model m)
        {
            var tmdlForm = new TmdlInputForm();
            var mr = tmdlForm.ShowDialog();
            if(mr == DialogResult.Cancel || string.IsNullOrEmpty(tmdlForm.Tmdl)) return;

            m.ImportTmdl(tmdlForm.Tmdl, new TmdlImportOptions { Replace = tmdlForm.Replace });
        }

        /// <summary>True when every selected table object belongs to the same table (columns can be selected across tables).</summary>
        private static bool SingleTable(UITreeSelection s) =>
            s.OfType<ITabularTableObject>().Select(o => o.Table).Distinct().Take(2).Count() <= 1;

        private static void AddFilterDumpMeasure(UITreeSelection s, Model m, List<Column> columns)
        {
            var host = FilterDump.HostTable(s, m);
            if (host == null) return;
            host.AddMeasure(FilterDump.UniqueMeasureName(m, host), FilterDump.BuildExpression(columns)).Vis().Edit();
        }

        private static void DefineFilterDumpInQuery(UITreeSelection s, Model m, List<Column> columns)
        {
            var host = FilterDump.HostTable(s, m);
            if (host == null) return;
            FormMain.Singleton.DefineInDaxQuery(
                FilterDump.BuildQueryDefinition(host, FilterDump.UniqueMeasureName(m, host), columns));
        }

        private void EditColumnMappings(Calendar c)
        {
            var editor = new CalendarColumnGroupCollectionEditor();
            var context = TypeDescriptorHelper.GetContext(c, nameof(c.ColumnMappings));
            editor.EditValue(context, context, c.ColumnMappings);
        }

        public static void SaveScriptToFile(string script)
        {
            var sfd = new SaveFileDialog()
            {
                Filter = "Tabular Model Scripting Language|*.tmsl|All files|*.*",
                DefaultExt = "*.tmsl",
                FileName = "script.tmsl",
                Title = "Save script"
            };
            if(sfd.ShowDialog() == DialogResult.OK)
            {
                System.IO.File.WriteAllText(sfd.FileName, script);
            }
        }
    }

    public static class TabularObjectTreeHelper
    {
        /// <summary>
        /// This method flags to the action, that the TreeView should expand the object
        /// after it has been created. For example, when a new hierarchy with predefined
        /// levels have been added, we would like to show the levels immediately after
        /// creation.
        /// </summary>
        public static T Expand<T>(this T obj) where T: ITabularNamedObject
        {
            UIController.Current.Actions.LastActionExecuted.ExpandObject = obj;
            return obj;
        }
        /// <summary>
        /// This method flags to the action, that the TreeView should edit the object name
        /// immediately after it has been created. Useful for actions that add new objects
        /// to the model tree, when you want end users to be able to provide a name for
        /// the new object immediately after creation.
        /// </summary>
        public static T Edit<T>(this T obj) where T: ITabularNamedObject
        {
            UIController.Current.Actions.LastActionExecuted.EditObjectName = obj;
            if (obj is Measure)
                UIController.Current.TreeModel?.PinObjectInFilter(obj);
            return obj;
        }

        /// <summary>
        /// This method flags to the action, that the TreeView should select the object
        /// immediately after it has been created. Useful for actions that add new objects
        /// to the model tree, when you want to visually highlight the newly created object(s)
        /// to the user.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="obj"></param>
        /// <returns></returns>
        public static T Select<T>(this T obj) where T: ITabularNamedObject
        {
            UIController.Current.Actions.SelectObjects.Add(obj);
            return obj;
        }

        /// <summary>
        /// Makes the object visible in the current perspective
        /// </summary>
        public static T Vis<T>(this T obj) where T: ITabularPerspectiveObject
        {
            var currentPerspective = UI.UIController.Current.TreeModel.Perspective;
            if (currentPerspective != null) obj.InPerspective[currentPerspective] = true;
            return obj;
        }
    }
}
