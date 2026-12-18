using System;
using System.Collections.Generic;
using System.Linq;
using TabularEditor.TOMWrapper;

namespace TabularEditor.UI.VersionControl
{
    internal enum RevertActionKind
    {
        Delete,
        Rename,
        Restore,
        Recreate,
        Skipped
    }

    internal sealed class PlannedRevertAction
    {
        public string ObjectKey { get; set; }
        public string ObjectKind { get; set; }
        public string ObjectName { get; set; }
        public string TableName { get; set; }
        public RevertActionKind ActionKind { get; set; }
        public bool HasConflict { get; set; }
        public string Reason { get; set; }
        public ObjectSnapshot TargetBeforeSnapshot { get; set; }
        public ObjectSnapshot ExpectedAfterSnapshot { get; set; }
        public string RenameFromName { get; set; }
        public string RenameToName { get; set; }

        public bool CanApply => ActionKind != RevertActionKind.Skipped;
    }

    internal static class VersionRevertPlanner
    {
        private sealed class NetTrack
        {
            public string CurrentKey;
            public string ObjectKind;
            public string CurrentName;
            public string TableName;
            public ObjectSnapshot LatestAfter;
            public ObjectSnapshot EarliestBefore;
            public VersionChangeKind LatestKind;
            public VersionChangeKind EarliestKind;
            public bool HadRename;
        }

        public static List<PlannedRevertAction> PlanRevert(TabularModelHandler handler, IReadOnlyList<VersionEntry> selectedVersions)
        {
            var planned = new List<PlannedRevertAction>();
            if (handler?.Model == null || selectedVersions == null || selectedVersions.Count == 0)
                return planned;

            // Process selected versions newest -> oldest so we collapse multi-version chains per object cleanly.
            var ordered = selectedVersions
                .Where(v => v != null && v.Changes != null)
                .OrderByDescending(v => v.TimestampUtc)
                .ToList();

            var tracksByKey = new Dictionary<string, NetTrack>(StringComparer.OrdinalIgnoreCase);

            foreach (var version in ordered)
            {
                foreach (var change in version.Changes)
                {
                    if (change == null || string.IsNullOrWhiteSpace(change.ObjectKey)) continue;

                    // Look up existing track by after-key (for reverse traversal, a newer version's Before.ObjectKey
                    // matches an older version's After.ObjectKey / ObjectKey).
                    NetTrack track = null;
                    tracksByKey.TryGetValue(change.ObjectKey, out track);
                    if (track == null && change.After != null && !string.IsNullOrWhiteSpace(change.After.ObjectKey))
                        tracksByKey.TryGetValue(change.After.ObjectKey, out track);

                    if (track == null)
                    {
                        track = new NetTrack
                        {
                            CurrentKey = change.ObjectKey,
                            ObjectKind = change.ObjectKind,
                            CurrentName = change.ObjectName,
                            TableName = change.TableName,
                            LatestAfter = change.After,
                            EarliestBefore = change.Before,
                            LatestKind = change.ChangeKind,
                            EarliestKind = change.ChangeKind,
                            HadRename = change.ChangeKind == VersionChangeKind.Renamed
                        };
                        tracksByKey[change.ObjectKey] = track;
                    }
                    else
                    {
                        track.EarliestBefore = change.Before;
                        track.EarliestKind = change.ChangeKind;
                        if (change.ChangeKind == VersionChangeKind.Renamed)
                            track.HadRename = true;
                    }

                    // If this change was a rename, alias the previous key to the same track so older versions link up.
                    if (change.ChangeKind == VersionChangeKind.Renamed && change.Before != null && !string.IsNullOrWhiteSpace(change.Before.ObjectKey))
                        tracksByKey[change.Before.ObjectKey] = track;
                }
            }

            var uniqueTracks = tracksByKey.Values.Distinct().ToList();
            var liveSnapshot = ModelSnapshot.Capture(handler.Model);
            var governance = handler.PowerBIGovernance;

            foreach (var track in uniqueTracks)
            {
                // Added and then Deleted within the same selected period -> net no-op
                if (track.EarliestBefore == null && track.LatestAfter == null)
                    continue;

                var liveObj = FindLiveSnapshot(liveSnapshot, track);

                // Case 1: Net Added in selected period -> Revert = Delete
                if (track.EarliestBefore == null && track.LatestAfter != null)
                {
                    if (liveObj == null)
                    {
                        planned.Add(new PlannedRevertAction
                        {
                            ObjectKey = track.CurrentKey,
                            ObjectKind = track.ObjectKind,
                            ObjectName = track.CurrentName,
                            TableName = track.TableName,
                            ActionKind = RevertActionKind.Skipped,
                            HasConflict = true,
                            Reason = "Already deleted from the current model"
                        });
                        continue;
                    }

                    var tomType = MapObjectKindToTomType(track.ObjectKind);
                    if (governance != null && tomType != null && !governance.AllowDelete(tomType))
                    {
                        planned.Add(new PlannedRevertAction
                        {
                            ObjectKey = liveObj.ObjectKey,
                            ObjectKind = track.ObjectKind,
                            ObjectName = liveObj.Name,
                            TableName = liveObj.TableName,
                            ActionKind = RevertActionKind.Skipped,
                            Reason = "Blocked by Power BI governance mode"
                        });
                        continue;
                    }

                    var liveModifiedAfter = !SnapshotsEquivalent(liveObj, track.LatestAfter);
                    planned.Add(new PlannedRevertAction
                    {
                        ObjectKey = liveObj.ObjectKey,
                        ObjectKind = track.ObjectKind,
                        ObjectName = liveObj.Name,
                        TableName = liveObj.TableName,
                        ActionKind = RevertActionKind.Delete,
                        HasConflict = liveModifiedAfter,
                        Reason = liveModifiedAfter
                            ? "Modified after this period — deleting will discard newer edits"
                            : "Undo creation (delete from model)",
                        ExpectedAfterSnapshot = track.LatestAfter
                    });
                    continue;
                }

                // Case 2: Net Deleted in selected period -> Revert = Recreate
                if (track.EarliestBefore != null && track.LatestAfter == null)
                {
                    if (liveObj != null)
                    {
                        planned.Add(new PlannedRevertAction
                        {
                            ObjectKey = liveObj.ObjectKey,
                            ObjectKind = track.ObjectKind,
                            ObjectName = liveObj.Name,
                            TableName = liveObj.TableName,
                            ActionKind = RevertActionKind.Skipped,
                            HasConflict = true,
                            Reason = "An object with this name already exists in the current model"
                        });
                        continue;
                    }

                    if (track.EarliestBefore.IsSourceBoundDataObject)
                    {
                        planned.Add(new PlannedRevertAction
                        {
                            ObjectKey = track.EarliestBefore.ObjectKey,
                            ObjectKind = track.ObjectKind,
                            ObjectName = track.EarliestBefore.Name,
                            TableName = track.EarliestBefore.TableName,
                            ActionKind = RevertActionKind.Skipped,
                            Reason = "Source-bound data table/column cannot be recreated without a full schema restore"
                        });
                        continue;
                    }

                    var tomType = MapObjectKindToTomType(track.ObjectKind);
                    if (governance != null && tomType != null && !governance.AllowCreate(tomType))
                    {
                        planned.Add(new PlannedRevertAction
                        {
                            ObjectKey = track.EarliestBefore.ObjectKey,
                            ObjectKind = track.ObjectKind,
                            ObjectName = track.EarliestBefore.Name,
                            TableName = track.EarliestBefore.TableName,
                            ActionKind = RevertActionKind.Skipped,
                            Reason = "Recreation blocked by Power BI governance mode"
                        });
                        continue;
                    }

                    planned.Add(new PlannedRevertAction
                    {
                        ObjectKey = track.EarliestBefore.ObjectKey,
                        ObjectKind = track.ObjectKind,
                        ObjectName = track.EarliestBefore.Name,
                        TableName = track.EarliestBefore.TableName,
                        ActionKind = RevertActionKind.Recreate,
                        HasConflict = false,
                        Reason = "Recreate deleted object from snapshot",
                        TargetBeforeSnapshot = track.EarliestBefore
                    });
                    continue;
                }

                // Case 3: Net Renamed and/or Modified -> Revert = Rename (and/or Restore properties)
                if (track.EarliestBefore != null && track.LatestAfter != null)
                {
                    if (liveObj == null)
                    {
                        planned.Add(new PlannedRevertAction
                        {
                            ObjectKey = track.CurrentKey,
                            ObjectKind = track.ObjectKind,
                            ObjectName = track.CurrentName,
                            TableName = track.TableName,
                            ActionKind = RevertActionKind.Skipped,
                            HasConflict = true,
                            Reason = "Object no longer exists in the current model"
                        });
                        continue;
                    }

                    var diffProps = GetDifferingProperties(liveObj, track.EarliestBefore);
                    var nameChanged = !string.Equals(track.EarliestBefore.Name, liveObj.Name, StringComparison.Ordinal);
                    var propsDifferFromBefore = diffProps.Count > 0;
                    if (!nameChanged && !propsDifferFromBefore)
                        continue; // Already at target state

                    var liveModifiedAfter = !SnapshotsEquivalent(liveObj, track.LatestAfter) ||
                                            !string.Equals(liveObj.Name, track.LatestAfter.Name, StringComparison.Ordinal);

                    var objType = ToObjectType(track.ObjectKind);
                    if (governance != null)
                    {
                        var blockedProp = FindGovernanceBlockedProperty(governance, objType, nameChanged, diffProps);
                        if (blockedProp != null)
                        {
                            planned.Add(new PlannedRevertAction
                            {
                                ObjectKey = liveObj.ObjectKey,
                                ObjectKind = track.ObjectKind,
                                ObjectName = liveObj.Name,
                                TableName = liveObj.TableName,
                                ActionKind = RevertActionKind.Skipped,
                                Reason = $"Blocked by Power BI governance mode ({blockedProp})"
                            });
                            continue;
                        }
                    }

                    var actionKind = nameChanged ? RevertActionKind.Rename : RevertActionKind.Restore;
                    var defaultReason = nameChanged
                        ? $"Rename \"{liveObj.Name}\" back to \"{track.EarliestBefore.Name}\"" + (propsDifferFromBefore ? " and restore properties" : "")
                        : "Restore properties to state before selected period";

                    planned.Add(new PlannedRevertAction
                    {
                        ObjectKey = liveObj.ObjectKey,
                        ObjectKind = track.ObjectKind,
                        ObjectName = liveObj.Name,
                        TableName = liveObj.TableName,
                        ActionKind = actionKind,
                        HasConflict = liveModifiedAfter,
                        Reason = liveModifiedAfter
                            ? "Modified after this period — reverting will overwrite newer edits"
                            : defaultReason,
                        TargetBeforeSnapshot = track.EarliestBefore,
                        ExpectedAfterSnapshot = track.LatestAfter,
                        RenameFromName = liveObj.Name,
                        RenameToName = track.EarliestBefore.Name
                    });
                }
            }

            planned.Sort((a, b) =>
            {
                var cCmp = a.ActionKind.CompareTo(b.ActionKind);
                if (cCmp != 0) return cCmp;
                var tCmp = StringComparer.OrdinalIgnoreCase.Compare(a.TableName, b.TableName);
                if (tCmp != 0) return tCmp;
                return StringComparer.OrdinalIgnoreCase.Compare(a.ObjectName, b.ObjectName);
            });

            return planned;
        }

        private static ObjectSnapshot FindLiveSnapshot(ModelSnapshot live, NetTrack track)
        {
            if (live == null) return null;
            if (live.Objects.TryGetValue(track.CurrentKey, out var direct))
                return direct;

            var tag = track.LatestAfter?.LineageTag ?? track.EarliestBefore?.LineageTag;
            if (!string.IsNullOrWhiteSpace(tag))
            {
                var byTag = live.Objects.Values.FirstOrDefault(o =>
                    string.Equals(o.ObjectKind, track.ObjectKind, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(o.LineageTag, tag, StringComparison.OrdinalIgnoreCase));
                if (byTag != null) return byTag;
            }

            return null;
        }

        private static List<string> GetDifferingProperties(ObjectSnapshot a, ObjectSnapshot b)
        {
            var diffs = new List<string>();
            if (a == null || b == null) return diffs;
            var keys = new HashSet<string>(a.Properties.Keys, StringComparer.Ordinal);
            foreach (var k in b.Properties.Keys) keys.Add(k);
            foreach (var k in keys)
            {
                a.Properties.TryGetValue(k, out var va);
                b.Properties.TryGetValue(k, out var vb);
                if (!string.Equals(va ?? string.Empty, vb ?? string.Empty, StringComparison.Ordinal))
                    diffs.Add(k);
            }
            return diffs;
        }

        private static string FindGovernanceBlockedProperty(
            TOMWrapper.PowerBI.PowerBIGovernance governance,
            ObjectType objType,
            bool nameChanged,
            List<string> diffProps)
        {
            if (nameChanged && !governance.AllowEditProperty(objType, "Name"))
                return "Name";

            foreach (var prop in diffProps)
            {
                if (objType == ObjectType.Hierarchy && string.Equals(prop, "Levels", StringComparison.Ordinal))
                {
                    if (!governance.AllowCreate(typeof(Level)) || !governance.AllowDelete(typeof(Level)))
                        return "Levels";
                    continue;
                }
                if (!governance.AllowEditProperty(objType, prop))
                    return prop;
            }
            return null;
        }

        private static bool SnapshotsEquivalent(ObjectSnapshot a, ObjectSnapshot b)
        {
            if (a == null || b == null) return a == b;
            return GetDifferingProperties(a, b).Count == 0;
        }

        private static Type MapObjectKindToTomType(string kind)
        {
            switch (kind)
            {
                case "Table": return typeof(Table);
                case "Calculated Table": return typeof(CalculatedTable);
                case "Calculation Group": return typeof(CalculationGroupTable);
                case "Column": return typeof(DataColumn);
                case "Calculated Column": return typeof(CalculatedColumn);
                case "Measure": return typeof(Measure);
                case "Hierarchy": return typeof(Hierarchy);
                case "Calculation Item": return typeof(CalculationItem);
                case "Relationship": return typeof(SingleColumnRelationship);
                case "Role": return typeof(ModelRole);
                case "Shared Expression": return typeof(NamedExpression);
                case "Function": return typeof(Function);
                default: return null;
            }
        }

        private static ObjectType ToObjectType(string kind)
        {
            switch (kind)
            {
                case "Table":
                case "Calculated Table": return ObjectType.Table;
                case "Calculation Group": return ObjectType.CalculationGroupTable;
                case "Column":
                case "Calculated Column": return ObjectType.Column;
                case "Measure": return ObjectType.Measure;
                case "Hierarchy": return ObjectType.Hierarchy;
                case "Calculation Item": return ObjectType.CalculationItem;
                case "Relationship": return ObjectType.Relationship;
                case "Role": return ObjectType.Role;
                case "Shared Expression": return ObjectType.Expression;
                case "Function": return ObjectType.Function;
                default: return ObjectType.Model;
            }
        }
    }

    internal static class VersionRevertExecutor
    {
        public static void Apply(TabularModelHandler handler, IEnumerable<PlannedRevertAction> actions)
        {
            if (handler?.Model == null || actions == null) return;
            var applicable = actions.Where(a => a != null && a.CanApply).ToList();
            if (applicable.Count == 0) return;

            var model = handler.Model;

            // Strict dependency order:
            // 1. Deletes (leaf-first)
            // 2. Renames (tables first, then children)
            // 3. Recreates (parents first: Role/Expression/Table -> Columns/Measures/Hierarchies/CalcItems -> Relationships/Functions)
            // 4. Property restores (after all parents/columns exist)
            var deletes = applicable.Where(a => a.ActionKind == RevertActionKind.Delete)
                .OrderBy(a => GetDeleteOrder(a.ObjectKind)).ToList();
            var renames = applicable.Where(a => a.ActionKind == RevertActionKind.Rename)
                .OrderBy(a => GetRenameOrder(a.ObjectKind)).ToList();
            var recreates = applicable.Where(a => a.ActionKind == RevertActionKind.Recreate)
                .OrderBy(a => GetRecreateOrder(a.ObjectKind)).ToList();
            var restores = applicable.Where(a => a.ActionKind == RevertActionKind.Restore).ToList();

            var renamedTables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            handler.BeginUpdate("Revert version changes");
            try
            {
                foreach (var action in deletes)
                    ApplyDelete(model, action, renamedTables);

                foreach (var action in renames)
                    ApplyRenameAndRestore(model, action, renamedTables);

                foreach (var action in recreates)
                    ApplyRecreate(model, action);

                foreach (var action in restores)
                    ApplyRestore(model, action, renamedTables);

                handler.EndUpdate();
            }
            catch
            {
                handler.EndUpdate(rollback: true);
                throw;
            }
        }

        private static string ResolveTableName(string tableName, Dictionary<string, string> renamedTables)
        {
            if (string.IsNullOrEmpty(tableName) || renamedTables == null) return tableName;
            return renamedTables.TryGetValue(tableName, out var mapped) ? mapped : tableName;
        }

        private static void ApplyDelete(Model model, PlannedRevertAction action, Dictionary<string, string> renamedTables)
        {
            var tableName = ResolveTableName(action.TableName, renamedTables);
            var obj = FindLiveTomObject(model, action.ObjectKind, tableName, action.ObjectName, action.ObjectKey);
            if (obj != null && !obj.IsRemoved && obj.CanDelete())
                obj.Delete();
        }

        private static void ApplyRenameAndRestore(Model model, PlannedRevertAction action, Dictionary<string, string> renamedTables)
        {
            var tableName = ResolveTableName(action.TableName, renamedTables);
            var obj = FindLiveTomObject(model, action.ObjectKind, tableName, action.RenameFromName ?? action.ObjectName, action.ObjectKey);
            if (obj == null || obj.IsRemoved) return;

            var oldName = obj.Name;
            if (!string.IsNullOrWhiteSpace(action.RenameToName) &&
                !string.Equals(obj.Name, action.RenameToName, StringComparison.Ordinal))
            {
                obj.Name = action.RenameToName;
                if (obj is Table && !string.IsNullOrEmpty(oldName))
                    renamedTables[oldName] = obj.Name;
            }

            if (action.TargetBeforeSnapshot != null)
                RestoreObjectProperties(model, obj, action.TargetBeforeSnapshot);
        }

        private static void ApplyRestore(Model model, PlannedRevertAction action, Dictionary<string, string> renamedTables)
        {
            var tableName = ResolveTableName(action.TableName, renamedTables);
            var obj = FindLiveTomObject(model, action.ObjectKind, tableName, action.ObjectName, action.ObjectKey);
            if (obj == null || obj.IsRemoved || action.TargetBeforeSnapshot == null) return;
            RestoreObjectProperties(model, obj, action.TargetBeforeSnapshot);
        }

        private static void ApplyRecreate(Model model, PlannedRevertAction action)
        {
            var snap = action.TargetBeforeSnapshot;
            if (snap == null) return;

            switch (snap.ObjectKind)
            {
                case "Measure":
                    {
                        var table = FindTable(model, snap.TableName);
                        if (table == null || table.Measures.Contains(snap.Name)) return;
                        var m = table.AddMeasure(snap.Name, GetProp(snap, "Expression"));
                        RestoreObjectProperties(model, m, snap);
                        break;
                    }
                case "Calculated Column":
                    {
                        var table = FindTable(model, snap.TableName);
                        if (table == null || table.Columns.Contains(snap.Name)) return;
                        var c = table.AddCalculatedColumn(snap.Name, GetProp(snap, "Expression"));
                        RestoreObjectProperties(model, c, snap);
                        break;
                    }
                case "Calculated Table":
                    {
                        if (model.Tables.Contains(snap.Name)) return;
                        var ct = model.AddCalculatedTable(snap.Name, GetProp(snap, "Expression"));
                        RestoreObjectProperties(model, ct, snap);
                        break;
                    }
                case "Calculation Group":
                    {
                        if (model.Tables.Contains(snap.Name)) return;
                        var cg = model.AddCalculationGroup(snap.Name);
                        RestoreObjectProperties(model, cg, snap);
                        break;
                    }
                case "Calculation Item":
                    {
                        var cg = FindTable(model, snap.TableName) as CalculationGroupTable;
                        if (cg == null || cg.CalculationItems.Contains(snap.Name)) return;
                        var ci = cg.AddCalculationItem(snap.Name, GetProp(snap, "Expression"));
                        RestoreObjectProperties(model, ci, snap);
                        break;
                    }
                case "Hierarchy":
                    {
                        var table = FindTable(model, snap.TableName);
                        if (table == null || table.Hierarchies.Contains(snap.Name)) return;
                        var h = table.AddHierarchy(snap.Name);
                        RestoreObjectProperties(model, h, snap);
                        break;
                    }
                case "Relationship":
                    {
                        var fromTbl = FindTable(model, GetProp(snap, "FromTable"));
                        var toTbl = FindTable(model, GetProp(snap, "ToTable"));
                        var fromCol = fromTbl?.Columns.FirstOrDefault(c => string.Equals(c.Name, GetProp(snap, "FromColumn"), StringComparison.OrdinalIgnoreCase));
                        var toCol = toTbl?.Columns.FirstOrDefault(c => string.Equals(c.Name, GetProp(snap, "ToColumn"), StringComparison.OrdinalIgnoreCase));
                        if (fromCol == null || toCol == null) return;
                        var rel = model.AddRelationship();
                        rel.FromColumn = fromCol;
                        rel.ToColumn = toCol;
                        RestoreObjectProperties(model, rel, snap);
                        break;
                    }
                case "Role":
                    {
                        if (model.Roles.Contains(snap.Name)) return;
                        var role = model.AddRole(snap.Name);
                        RestoreObjectProperties(model, role, snap);
                        break;
                    }
                case "Shared Expression":
                    {
                        if (model.Expressions.Contains(snap.Name)) return;
                        var expr = model.AddExpression(snap.Name, GetProp(snap, "Expression"));
                        RestoreObjectProperties(model, expr, snap);
                        break;
                    }
                case "Function":
                    {
                        if (model.Functions == null || model.Functions.Contains(snap.Name)) return;
                        var fn = model.AddFunction(snap.Name);
                        RestoreObjectProperties(model, fn, snap);
                        break;
                    }
            }
        }

        private static void RestoreObjectProperties(Model model, ITabularNamedObject obj, ObjectSnapshot snap)
        {
            if (obj is Measure m)
            {
                m.Expression = GetProp(snap, "Expression");
                m.FormatString = GetProp(snap, "FormatString");
                m.IsHidden = GetBool(snap, "IsHidden");
                m.DisplayFolder = GetProp(snap, "DisplayFolder");
                m.Description = GetProp(snap, "Description");
                var detailRows = GetProp(snap, "DetailRowsExpression");
                if (!string.IsNullOrEmpty(detailRows) || !string.IsNullOrEmpty(m.DetailRowsExpression))
                    m.DetailRowsExpression = detailRows;
            }
            else if (obj is Column c)
            {
                if (c is CalculatedColumn cc)
                    cc.Expression = GetProp(snap, "Expression");
                c.FormatString = GetProp(snap, "FormatString");
                c.IsHidden = GetBool(snap, "IsHidden");
                c.DisplayFolder = GetProp(snap, "DisplayFolder");
                c.Description = GetProp(snap, "Description");
                c.DataCategory = GetProp(snap, "DataCategory");
                if (Enum.TryParse<DataType>(GetProp(snap, "DataType"), out var dt))
                    c.DataType = dt;
                if (Enum.TryParse<AggregateFunction>(GetProp(snap, "SummarizeBy"), out var agg))
                    c.SummarizeBy = agg;
                var sortByName = GetProp(snap, "SortByColumn");
                if (string.IsNullOrWhiteSpace(sortByName))
                    c.SortByColumn = null;
                else if (c.Table != null && c.Table.Columns.Contains(sortByName))
                    c.SortByColumn = c.Table.Columns[sortByName];
            }
            else if (obj is Table t)
            {
                t.Description = GetProp(snap, "Description");
                t.IsHidden = GetBool(snap, "IsHidden");
                t.DataCategory = GetProp(snap, "DataCategory");
                if (t is CalculatedTable ct)
                    ct.Expression = GetProp(snap, "Expression");
            }
            else if (obj is Hierarchy h)
            {
                h.Description = GetProp(snap, "Description");
                h.IsHidden = GetBool(snap, "IsHidden");
                h.DisplayFolder = GetProp(snap, "DisplayFolder");
                var levelsRaw = GetProp(snap, "Levels");
                if (h.Table != null)
                {
                    var currentLevelsRaw = string.Join("\n", h.Levels.OrderBy(l => l.Ordinal).Select(l => $"{l.Name}|{l.Column?.Name}"));
                    if (!string.Equals(currentLevelsRaw, levelsRaw, StringComparison.Ordinal))
                    {
                        foreach (var existingLevel in h.Levels.ToList())
                            existingLevel.Delete();

                        if (!string.IsNullOrEmpty(levelsRaw))
                        {
                            foreach (var line in levelsRaw.Split('\n'))
                            {
                                var parts = line.Split('|');
                                if (parts.Length >= 2 && h.Table.Columns.Contains(parts[1]))
                                    h.AddLevel(h.Table.Columns[parts[1]], parts[0]);
                            }
                        }
                    }
                }
            }
            else if (obj is CalculationItem ci)
            {
                ci.Expression = GetProp(snap, "Expression");
                ci.FormatStringExpression = GetProp(snap, "FormatStringExpression");
                ci.Description = GetProp(snap, "Description");
                if (int.TryParse(GetProp(snap, "Ordinal"), out var ord))
                    ci.Ordinal = ord;
            }
            else if (obj is SingleColumnRelationship rel)
            {
                rel.IsActive = GetBool(snap, "IsActive");
                if (Enum.TryParse<CrossFilteringBehavior>(GetProp(snap, "CrossFilteringBehavior"), out var cfb))
                    rel.CrossFilteringBehavior = cfb;
                if (Enum.TryParse<RelationshipEndCardinality>(GetProp(snap, "FromCardinality"), out var fc))
                    rel.FromCardinality = fc;
                if (Enum.TryParse<RelationshipEndCardinality>(GetProp(snap, "ToCardinality"), out var tc))
                    rel.ToCardinality = tc;
                if (Enum.TryParse<SecurityFilteringBehavior>(GetProp(snap, "SecurityFilteringBehavior"), out var sfb))
                    rel.SecurityFilteringBehavior = sfb;
            }
            else if (obj is ModelRole role)
            {
                role.Description = GetProp(snap, "Description");
                if (Enum.TryParse<ModelPermission>(GetProp(snap, "ModelPermission"), out var mp))
                    role.ModelPermission = mp;

                var targetRls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var rlsRaw = GetProp(snap, "RowLevelSecurity");
                if (!string.IsNullOrWhiteSpace(rlsRaw))
                {
                    foreach (var chunk in rlsRaw.Split(new[] { "\n---\n" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var eq = chunk.IndexOf('=');
                        if (eq > 0)
                            targetRls[chunk.Substring(0, eq)] = chunk.Substring(eq + 1);
                    }
                }

                foreach (var tbl in model.Tables)
                {
                    if (tbl is CalculationGroupTable) continue;
                    if (targetRls.TryGetValue(tbl.Name, out var expr))
                        role.RowLevelSecurity[tbl] = expr;
                    else if (!string.IsNullOrEmpty(role.RowLevelSecurity[tbl]))
                        role.RowLevelSecurity[tbl] = string.Empty;
                }
            }
            else if (obj is NamedExpression ne)
            {
                ne.Expression = GetProp(snap, "Expression");
                ne.Description = GetProp(snap, "Description");
            }
            else if (obj is Function fn)
            {
                fn.Expression = GetProp(snap, "Expression");
                fn.Description = GetProp(snap, "Description");
            }
        }

        private static ITabularNamedObject FindLiveTomObject(Model model, string kind, string tableName, string objectName, string objectKey)
        {
            switch (kind)
            {
                case "Table":
                case "Calculated Table":
                case "Calculation Group":
                    return FindTable(model, objectName);
                case "Column":
                case "Calculated Column":
                    return FindTable(model, tableName)?.Columns.FirstOrDefault(c => string.Equals(c.Name, objectName, StringComparison.OrdinalIgnoreCase));
                case "Measure":
                    return FindTable(model, tableName)?.Measures.FirstOrDefault(m => string.Equals(m.Name, objectName, StringComparison.OrdinalIgnoreCase));
                case "Hierarchy":
                    return FindTable(model, tableName)?.Hierarchies.FirstOrDefault(h => string.Equals(h.Name, objectName, StringComparison.OrdinalIgnoreCase));
                case "Calculation Item":
                    return (FindTable(model, tableName) as CalculationGroupTable)?.CalculationItems
                        .FirstOrDefault(ci => string.Equals(ci.Name, objectName, StringComparison.OrdinalIgnoreCase));
                case "Relationship":
                    return model.Relationships.OfType<SingleColumnRelationship>().FirstOrDefault(r =>
                        string.Equals($"rel:{r.FromTable?.Name}|{r.FromColumn?.Name}|{r.ToTable?.Name}|{r.ToColumn?.Name}", objectKey, StringComparison.OrdinalIgnoreCase));
                case "Role":
                    return model.Roles.FirstOrDefault(r => string.Equals(r.Name, objectName, StringComparison.OrdinalIgnoreCase));
                case "Shared Expression":
                    return model.Expressions.FirstOrDefault(e => string.Equals(e.Name, objectName, StringComparison.OrdinalIgnoreCase));
                case "Function":
                    return model.Functions?.FirstOrDefault(f => string.Equals(f.Name, objectName, StringComparison.OrdinalIgnoreCase));
                default:
                    return null;
            }
        }

        private static Table FindTable(Model model, string name) =>
            string.IsNullOrWhiteSpace(name) ? null : model.Tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

        private static string GetProp(ObjectSnapshot snap, string key) =>
            snap.Properties != null && snap.Properties.TryGetValue(key, out var v) ? (v ?? string.Empty) : string.Empty;

        private static bool GetBool(ObjectSnapshot snap, string key) =>
            string.Equals(GetProp(snap, key), "true", StringComparison.OrdinalIgnoreCase);

        private static int GetDeleteOrder(string kind)
        {
            switch (kind)
            {
                case "Relationship": return 0;
                case "Hierarchy": return 1;
                case "Calculation Item": return 2;
                case "Measure":
                case "Column":
                case "Calculated Column":
                case "Function": return 3;
                case "Table":
                case "Calculated Table":
                case "Calculation Group": return 4;
                default: return 5;
            }
        }

        private static int GetRenameOrder(string kind) =>
            (kind == "Table" || kind == "Calculated Table" || kind == "Calculation Group") ? 0 : 1;

        private static int GetRecreateOrder(string kind)
        {
            switch (kind)
            {
                case "Role":
                case "Shared Expression": return 0;
                case "Calculated Table":
                case "Calculation Group": return 1;
                case "Calculated Column":
                case "Measure":
                case "Function": return 2;
                case "Hierarchy":
                case "Calculation Item": return 3;
                case "Relationship": return 4;
                default: return 5;
            }
        }
    }
}
