using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Utils;

namespace TabularEditor.TOMWrapper.Undo
{
    /// <summary>
    /// UndoManager implements an undo/redo handling system. The system implements two stacks: One for undoable operations (i.e. "going back"),
    /// and one for redoable operations (i.e. undoable operations that has been undone, "going forward"). The UndoManager supports setting
    /// checkpoints, rolling all changes back, etc.
    /// 
    /// To register an undoable operation, call the "Add" method. Use the public methods "Undo()", "Redo()", "Clear()", etc. to control the
    /// stack of operations. Use "BeginBatch()" and "EndBatch()" to register batch of undoable operations that will be undone/redone together
    /// in a single batch.
    /// </summary>
    public sealed class PendingChangeEntry
    {
        public int Index { get; }
        public string Operation { get; }
        public string Summary { get; }
        public bool IsUndone { get; }
        public string ObjectName { get; }
        public string ObjectType { get; }
        public string PropertyName { get; }
        public string OldValue { get; }
        public string NewValue { get; }
        internal IUndoAction RevertSourceAction { get; }
        public bool CanSelectiveUndo => RevertSourceAction != null;

        public PendingChangeEntry(
            int index,
            string operation,
            string summary,
            bool isUndone,
            string objectName = null,
            string objectType = null,
            string propertyName = null,
            string oldValue = null,
            string newValue = null)
            : this(index, operation, summary, isUndone, objectName, objectType, propertyName, oldValue, newValue, null)
        {
        }

        internal PendingChangeEntry(
            int index,
            string operation,
            string summary,
            bool isUndone,
            string objectName,
            string objectType,
            string propertyName,
            string oldValue,
            string newValue,
            IUndoAction revertSourceAction)
        {
            Index = index;
            Operation = operation ?? string.Empty;
            Summary = summary ?? string.Empty;
            IsUndone = isUndone;
            ObjectName = objectName;
            ObjectType = objectType;
            PropertyName = propertyName;
            OldValue = oldValue;
            NewValue = newValue;
            RevertSourceAction = revertSourceAction;
        }
    }

    public sealed class UndoManager
    {
        TabularModelHandler _handler;
        Stack<IUndoAction> _UndoStack = new Stack<IUndoAction>();
        Stack<IUndoAction> _RedoStack = new Stack<IUndoAction>();

        /// <summary>
        /// Whether or not the undo manager is collecting operations.
        /// </summary>
        public bool Enabled => SuspendCount == 0;
        public void Suspend()
        {
            SuspendCount++;
        }
        public void Resume()
        {
            SuspendCount--;
        }
        private int SuspendCount = 0;

        /// <summary>
        /// Rolls back all changes done to the model.
        /// </summary>
        /// <param name="toCheckPoint">If this is set to true, the model is only rolled back to the last set checkpoint (typically when the model was last saved).</param>
        public void Rollback(bool toCheckPoint = false)
        {
            while((toCheckPoint && !AtCheckpoint) || (!toCheckPoint && UndoSize > 0))
            {
                XDo(false, true);
            }
        }

        /// <summary>
        /// Call this method to indicate that a change was applied, even when it might not be undoable (such as annotation changes).
        /// </summary>
        public void FlagChange()
        {
            checkPointCount--;
        }
        int checkPointCount = 0;
        /// <summary>
        /// Sets the checkpoint. You can use the <see cref="AtCheckpoint"/> property to determine
        /// if the undo stack is currently at the checkpoint (meaning no changes have been done).
        /// </summary>
        public void SetCheckpoint()
        {
            checkPointCount = _UndoStack.Count;
        }
        /// <summary>
        /// Returns true if no changes have been done relative to the last checkpoint set.
        /// </summary>
        public bool AtCheckpoint
        {
            get
            {
                if (_UndoStack.Count == checkPointCount) return true;
                if (_UndoStack.Count > checkPointCount && _UndoStack.Take(_UndoStack.Count - checkPointCount).All(u => u is UndoBatchAction uba && uba.Begin)) return true;
                else return false;
            }
        }

        /// <summary>
        /// Returns a structured list of changes accepted in the model since the last checkpoint (Save / Load).
        /// </summary>
        public List<PendingChangeEntry> GetPendingChanges()
        {
            var rawItems = new List<(PendingChangeEntry Entry, TabularObject TargetObject, UndoAddRemoveActionType? AddRemoveKind)>();
            if (AtCheckpoint) return new List<PendingChangeEntry>();

            var seq = 1;
            if (_UndoStack.Count > checkPointCount)
            {
                var safeCount = Math.Max(0, checkPointCount);
                var pendingCount = _UndoStack.Count - safeCount;
                var pendingActions = _UndoStack.Take(pendingCount).Reverse().ToList();
                var batchNames = new Stack<string>();

                foreach (var act in pendingActions)
                {
                    if (act is UndoBatchAction batchAct)
                    {
                        if (batchAct.Begin)
                            batchNames.Push(batchAct.ActionName);
                        else if (batchNames.Count > 0)
                            batchNames.Pop();
                        continue;
                    }

                    var op = batchNames.Count > 0 && !string.IsNullOrWhiteSpace(batchNames.Peek())
                        ? batchNames.Peek()
                        : act.ActionName;
                    rawItems.Add(BuildPendingItem(seq++, op, act, isUndone: false));
                }
            }
            else if (_UndoStack.Count < checkPointCount)
            {
                var undoneCount = Math.Min(_RedoStack.Count, checkPointCount - _UndoStack.Count);
                foreach (var act in _RedoStack.Take(undoneCount))
                {
                    if (act is UndoBatchAction) continue;
                    rawItems.Add(BuildPendingItem(seq++, "Undone: " + act.ActionName, act, isUndone: true));
                }
            }

            if (rawItems.Count == 0 && !AtCheckpoint)
            {
                return new List<PendingChangeEntry>
                {
                    new PendingChangeEntry(1, "Metadata change", "Model has unsaved metadata or annotation changes.", isUndone: false)
                };
            }

            return CollapsePendingItems(rawItems);
        }

        private static string FormatObjectDisplayName(TabularObject target)
        {
            if (target is TabularNamedObject named)
            {
                var tblName = (target as ITabularTableObject)?.Table?.Name;
                return !string.IsNullOrEmpty(tblName) && !string.Equals(tblName, named.Name, StringComparison.OrdinalIgnoreCase)
                    ? $"{tblName}[{named.Name}]"
                    : named.Name;
            }
            return target?.GetType().Name ?? string.Empty;
        }

        private static string FormatLiveObjectDetails(TabularObject target)
        {
            if (target == null) return string.Empty;
            var sb = new StringBuilder();
            if (target is IExpressionObject exprObj && !string.IsNullOrEmpty(exprObj.Expression))
            {
                sb.AppendLine(exprObj.Expression);
            }

            var meta = new List<string>();
            if (target is Measure mObj && !string.IsNullOrEmpty(mObj.FormatString))
                meta.Add($"FormatString: {mObj.FormatString}");
            else if (target is Column cObj && !string.IsNullOrEmpty(cObj.FormatString))
                meta.Add($"FormatString: {cObj.FormatString}");
            if (target is IFolderObject fo && !string.IsNullOrEmpty(fo.DisplayFolder))
                meta.Add($"DisplayFolder: {fo.DisplayFolder}");
            if (target is IHideableObject ho && ho.IsHidden)
                meta.Add("IsHidden: true");
            if (target is IDescriptionObject desc && !string.IsNullOrEmpty(desc.Description))
                meta.Add($"Description: {desc.Description}");

            if (meta.Count > 0)
            {
                if (sb.Length > 0) sb.AppendLine();
                foreach (var line in meta) sb.AppendLine("// " + line);
            }

            if (sb.Length == 0)
                return target is TabularNamedObject n ? $"{n.ObjectTypeName}: {n.Name}" : target.GetType().Name;
            return sb.ToString().TrimEnd();
        }

        private static string FormatDeletedJsonDetails(string json, TabularObject fallbackObj)
        {
            if (string.IsNullOrWhiteSpace(json))
                return FormatLiveObjectDetails(fallbackObj);

            try
            {
                var jo = JObject.Parse(json);
                var sb = new StringBuilder();

                var exprToken = jo["expression"];
                if (exprToken != null)
                {
                    var exprText = exprToken.Type == JTokenType.Array
                        ? string.Join("\n", exprToken.Select(t => t.ToString()))
                        : exprToken.ToString();
                    if (!string.IsNullOrEmpty(exprText))
                        sb.AppendLine(exprText);
                }

                var meta = new List<string>();
                void AddMeta(string jsonKey, string label)
                {
                    var tok = jo[jsonKey];
                    if (tok != null && !string.IsNullOrEmpty(tok.ToString()))
                        meta.Add($"{label}: {tok}");
                }
                AddMeta("formatString", "FormatString");
                AddMeta("displayFolder", "DisplayFolder");
                AddMeta("isHidden", "IsHidden");
                AddMeta("description", "Description");
                AddMeta("dataType", "DataType");
                AddMeta("sourceColumn", "SourceColumn");
                AddMeta("fromTable", "FromTable");
                AddMeta("fromColumn", "FromColumn");
                AddMeta("toTable", "ToTable");
                AddMeta("toColumn", "ToColumn");
                AddMeta("filterExpression", "FilterExpression");

                if (meta.Count > 0)
                {
                    if (sb.Length > 0) sb.AppendLine();
                    foreach (var line in meta) sb.AppendLine("// " + line);
                }

                if (sb.Length > 0)
                    return sb.ToString().TrimEnd();

                return jo.ToString(Newtonsoft.Json.Formatting.Indented);
            }
            catch
            {
                return json;
            }
        }

        private static (PendingChangeEntry Entry, TabularObject TargetObject, UndoAddRemoveActionType? AddRemoveKind) BuildPendingItem(
            int index,
            string operation,
            IUndoAction act,
            bool isUndone)
        {
            if (act is UndoAddRemoveAction addRemove)
            {
                var target = addRemove.TargetObject;
                var effectiveKind = isUndone
                    ? (addRemove.ActionType == UndoAddRemoveActionType.Add ? UndoAddRemoveActionType.Remove : UndoAddRemoveActionType.Add)
                    : addRemove.ActionType;
                var objName = FormatObjectDisplayName(target);
                var objType = (target as TabularNamedObject)?.ObjectTypeName ?? target?.ObjectTypeName ?? target?.GetType().Name;

                if (effectiveKind == UndoAddRemoveActionType.Add)
                {
                    var newText = target != null && !target.IsRemoved
                        ? FormatLiveObjectDetails(target)
                        : FormatDeletedJsonDetails(addRemove.SerializedJson, target);
                    var entry = new PendingChangeEntry(
                        index,
                        "Added",
                        $"{objType} · Created",
                        isUndone,
                        objName,
                        objType,
                        "Object",
                        oldValue: string.Empty,
                        newValue: newText,
                        revertSourceAction: addRemove);
                    return (entry, target, UndoAddRemoveActionType.Add);
                }
                else
                {
                    var oldText = FormatDeletedJsonDetails(addRemove.SerializedJson, target);
                    var entry = new PendingChangeEntry(
                        index,
                        "Deleted",
                        $"{objType} · Deleted",
                        isUndone,
                        objName,
                        objType,
                        "Object",
                        oldValue: oldText,
                        newValue: string.Empty,
                        revertSourceAction: addRemove);
                    return (entry, target, UndoAddRemoveActionType.Remove);
                }
            }

            if (act is UndoPropertyChangedAction propAct)
            {
                var target = propAct.TargetObject;
                var objName = FormatObjectDisplayName(target);
                var objType = (target as TabularNamedObject)?.ObjectTypeName ?? target?.GetType().Name;
                var before = isUndone ? propAct.NewValueText : propAct.OldValueText;
                var after = isUndone ? propAct.OldValueText : propAct.NewValueText;
                var entry = new PendingChangeEntry(index, operation, act.GetSummary(), isUndone, objName, objType, propAct.PropertyName, before, after, propAct);
                return (entry, target, null);
            }

            return (new PendingChangeEntry(index, operation, act.GetSummary(), isUndone), null, null);
        }

        private static List<PendingChangeEntry> CollapsePendingItems(
            List<(PendingChangeEntry Entry, TabularObject TargetObject, UndoAddRemoveActionType? AddRemoveKind)> rawItems)
        {
            var result = new List<(PendingChangeEntry Entry, TabularObject TargetObject, bool IsAdded)>();
            var addedIndexByTarget = new Dictionary<TabularObject, int>();
            var removedIndexByTarget = new Dictionary<TabularObject, int>();
            var removedTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var propIndexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in rawItems)
            {
                var target = item.TargetObject;
                if (item.AddRemoveKind == UndoAddRemoveActionType.Remove && target is Table removedTbl && !string.IsNullOrEmpty(removedTbl.Name))
                    removedTableNames.Add(removedTbl.Name);

                // 1a. Object Re-Added (e.g. Undeleted via selective undo) after being Removed in this session -> net no-op.
                if (item.AddRemoveKind == UndoAddRemoveActionType.Add && target != null && removedIndexByTarget.TryGetValue(target, out var remIdx))
                {
                    result[remIdx] = (null, null, false);
                    removedIndexByTarget.Remove(target);
                    continue;
                }

                // 1b. Object Added in this session: track it so subsequent property edits (Rename, DisplayFolder, Expression, etc.)
                //     collapse into the single "Added" entry instead of cluttering the list.
                if (item.AddRemoveKind == UndoAddRemoveActionType.Add && target != null)
                {
                    if (!addedIndexByTarget.ContainsKey(target))
                    {
                        addedIndexByTarget[target] = result.Count;
                        result.Add((item.Entry, target, true));
                    }
                    continue;
                }

                // 2a. Object Deleted after being Added in this same session -> net no-op (cancel out).
                if (item.AddRemoveKind == UndoAddRemoveActionType.Remove && target != null && addedIndexByTarget.TryGetValue(target, out var addedIdx))
                {
                    result[addedIdx] = (null, null, false);
                    addedIndexByTarget.Remove(target);
                    continue;
                }

                // 2b. Track existing object Removed in this session (so a later Undelete cancels it out).
                if (item.AddRemoveKind == UndoAddRemoveActionType.Remove && target != null)
                {
                    if (!removedIndexByTarget.ContainsKey(target))
                    {
                        removedIndexByTarget[target] = result.Count;
                        result.Add((item.Entry, target, false));
                    }
                    continue;
                }

                // 3. Property edit on an object that was Added in this session -> absorb into the Added entry
                //    (the Added entry already captures the object's latest Name and live Expression/properties).
                if (item.AddRemoveKind == null && target != null && addedIndexByTarget.TryGetValue(target, out var existingAddedIdx))
                {
                    var cur = result[existingAddedIdx].Entry;
                    if (cur != null && !target.IsRemoved)
                    {
                        result[existingAddedIdx] = (new PendingChangeEntry(
                            cur.Index,
                            cur.Operation,
                            cur.Summary,
                            cur.IsUndone,
                            FormatObjectDisplayName(target),
                            cur.ObjectType,
                            cur.PropertyName,
                            string.Empty,
                            FormatLiveObjectDetails(target),
                            cur.RevertSourceAction), target, true);
                    }
                    continue;
                }

                // 4. Repeated property edits on an existing object -> collapse to initial OldValue -> final NewValue,
                //    keeping the first RevertSourceAction (which holds the initial OldValue).
                var entry = item.Entry;
                if (item.AddRemoveKind == null && !string.IsNullOrEmpty(entry.ObjectName) && !string.IsNullOrEmpty(entry.PropertyName))
                {
                    var key = $"{entry.ObjectType}|{entry.ObjectName}|{entry.PropertyName}";
                    if (propIndexByKey.TryGetValue(key, out var existingIdx) && result[existingIdx].Entry != null)
                    {
                        var first = result[existingIdx].Entry;
                        result[existingIdx] = (new PendingChangeEntry(
                            first.Index,
                            entry.Operation,
                            entry.Summary,
                            entry.IsUndone,
                            first.ObjectName,
                            first.ObjectType,
                            first.PropertyName,
                            first.OldValue,
                            entry.NewValue,
                            first.RevertSourceAction), target, false);
                        continue;
                    }

                    propIndexByKey[key] = result.Count;
                }

                result.Add((entry, target, false));
            }

            // Drop cancelled entries, internal cleanup side-effects of deleted tables (e.g. Cleared collection RelatedColumnDetails),
            // and net no-ops (OldValue == NewValue on property edits), then re-sequence Index:
            var final = new List<PendingChangeEntry>(result.Count);
            var seq = 1;
            foreach (var r in result)
            {
                var item = r.Entry;
                if (item == null) continue;
                if (item.RevertSourceAction == null && removedTableNames.Count > 0 && IsDeletedTableSideEffect(item.Summary, removedTableNames))
                {
                    continue;
                }
                if (!r.IsAdded &&
                    !string.Equals(item.Operation, "Deleted", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(item.ObjectName) &&
                    !string.IsNullOrEmpty(item.PropertyName) &&
                    string.Equals(item.OldValue ?? string.Empty, item.NewValue ?? string.Empty, StringComparison.Ordinal))
                {
                    continue;
                }
                final.Add(new PendingChangeEntry(
                    seq++,
                    item.Operation,
                    item.Summary,
                    item.IsUndone,
                    item.ObjectName,
                    item.ObjectType,
                    item.PropertyName,
                    item.OldValue,
                    item.NewValue,
                    item.RevertSourceAction));
            }

            return final;
        }

        private static bool IsDeletedTableSideEffect(string summary, HashSet<string> removedTableNames)
        {
            if (string.IsNullOrEmpty(summary)) return false;
            foreach (var tblName in removedTableNames)
            {
                if (summary.IndexOf($"{{Model.T.{tblName}.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    summary.IndexOf($"{{Model.T.[{tblName}].", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Selectively reverts only the specified pending changes inside a single undoable transaction,
        /// leaving all other pending changes untouched.
        /// </summary>
        public int UndoSelectedPendingChanges(IEnumerable<PendingChangeEntry> selectedEntries)
        {
            if (selectedEntries == null) return 0;
            var targets = selectedEntries
                .Where(e => e?.RevertSourceAction != null)
                .OrderBy(GetSelectiveUndoPriority)
                .ThenByDescending(e => e.Index)
                .ToList();
            if (targets.Count == 0) return 0;

            var applied = 0;
            _handler.BeginUpdate("Undo selected pending changes");
            try
            {
                foreach (var entry in targets)
                {
                    var act = entry.RevertSourceAction;
                    if (act is UndoAddRemoveAction addRemove)
                    {
                        if (entry.IsUndone)
                            addRemove.Redo();
                        else
                            addRemove.Undo();
                        applied++;
                    }
                    else if (act is UndoPropertyChangedAction propAct)
                    {
                        if (propAct.TargetObject != null && !propAct.TargetObject.IsRemoved)
                        {
                            if (entry.IsUndone)
                                propAct.Redo();
                            else
                                propAct.Undo();
                            applied++;
                        }
                    }
                }
                _handler.EndUpdate();
            }
            catch
            {
                _handler.EndUpdate(rollback: true);
                throw;
            }

            return applied;
        }

        private static int GetSelectiveUndoPriority(PendingChangeEntry entry)
        {
            if (entry?.RevertSourceAction is UndoAddRemoveAction addRemove)
            {
                var willUndelete = entry.IsUndone
                    ? addRemove.ActionType == UndoAddRemoveActionType.Add
                    : addRemove.ActionType == UndoAddRemoveActionType.Remove;

                if (willUndelete)
                {
                    // Restore parents (Tables, DataSources, Roles) before children and Relationships.
                    if (addRemove.TargetObject is Table || addRemove.TargetObject is DataSource || addRemove.TargetObject is ModelRole)
                        return 10;
                    if (addRemove.TargetObject is Relationship || addRemove.TargetObject is TablePermission)
                        return 30;
                    return 20;
                }
                else
                {
                    // Delete dependents (Relationships, TablePermissions) and children before parent Tables.
                    if (addRemove.TargetObject is Relationship || addRemove.TargetObject is TablePermission)
                        return 50;
                    if (addRemove.TargetObject is Table || addRemove.TargetObject is DataSource || addRemove.TargetObject is ModelRole)
                        return 70;
                    return 60;
                }
            }

            // Revert property changes after objects have been restored, before newly added objects are removed.
            return 40;
        }

        /// <summary>
        /// Returns a string containing the entire history of changes applied to the model
        /// in a human-readable way.
        /// </summary>
        /// <returns></returns>
        public string GetHistory()
        {
            var sb = new StringBuilder();

            var indent = 0;
            foreach(var act in _UndoStack.Reverse())
            {
                if(act is UndoBatchAction && !(act as UndoBatchAction).Begin) indent -= 1;

                sb.Append(new string(' ', indent * 2));
                sb.AppendLine(act.GetSummary());

                if (act is UndoBatchAction && (act as UndoBatchAction).Begin) indent += 1;
            }

            return sb.ToString();
        }

        /// <summary>
        /// Creates the UndoManager. Remember to set 'Enabled' to true after creation.
        /// </summary>
        /// <param name="handler"></param>
        public UndoManager(TabularModelHandler handler)
        {
            _handler = handler;
        }

        bool inProgress;
        public bool UndoInProgress => inProgress;
        public bool IsUndoing { get; private set; }
        public bool IsRedoing { get; private set; }

        internal void XDo(bool redo, bool inversable)
        {
            if (!Enabled) throw new InvalidOperationException("UndoManager is not enabled.");
            //if (undoDepth == -1 && batchDepth != 0) throw new InvalidOperationException("Cannot undo/redo while a batch is in progress.");

            _handler.BeginUpdate(null);

            var stack = redo ? _RedoStack : _UndoStack;
            var inverseStack = redo ? _UndoStack : _RedoStack;

            if (stack.Count > 0)
            {
                inProgress = true;
                IsRedoing = redo;
                IsUndoing = !IsRedoing;

                var item = stack.Pop();
                if (redo) { item.Redo(); }
                else item.Undo();

                if(inversable) inverseStack.Push(item);

                if (item is UndoBatchAction)
                {
                    var batchDepth = (item as UndoBatchAction).Depth;

                    do
                    {
                        item = stack.Pop();
                        if (redo)
                            item.Redo();
                        else item.Undo();

                        if(inversable) inverseStack.Push(item);
                    }
                    while (!(item is UndoBatchAction) || (item as UndoBatchAction).Depth > batchDepth);


                }
                
                IsRedoing = false;
                IsUndoing = false;
                inProgress = false;
            }
            UndoStateChanged?.Invoke(this, new EventArgs());

            _handler.EndUpdate(false);
        }

        public void Undo()
        {
            XDo(false, true);
        }
        public void Redo()
        {
            XDo(true, true);
        }
        public void Clear()
        {
            if (inProgress) throw new InvalidOperationException("Cannot clear undo/redo stack while undo/redo operation is in progress.");
            _UndoStack.Clear();
            _RedoStack.Clear();
            batchDepth = 0;
            batch = null;
        }

        private int batchDepth = 0;
        private int batchSizeCounter = 0;
        public int BatchSize => batchSizeCounter;
        UndoBatchAction batch = null;

        /// <summary>
        /// Begins a batch of undoable operations.
        /// </summary>
        /// <param name="batchName">A descriptive name for the batch.</param>
        public void BeginBatch(string batchName)
        {
            if (!Enabled) return;

            if (inProgress) return;
            if(batchDepth == 0) batchSizeCounter = 0;

            batch = new UndoBatchAction(batchName, BatchDepth, true);
            _UndoStack.Push(batch);

            batchDepth++;
        }

        /// <summary>
        /// Ends a batch of undoable operations.
        /// </summary>
        /// <param name="rollback">Set to true if the batch needs to be undone immediately.</param>
        /// <returns></returns>
        public int EndBatch(bool rollback = false)
        {
            if (!Enabled) return 0;

            if (inProgress) return 0;
            if (batchDepth == 0) throw new InvalidOperationException("EndBatch() called before BeginBatch().");
            batchDepth--;

            if ((_UndoStack.Peek() as UndoBatchAction)?.Begin ?? false)
            {
                // If the last action on the stack is a begin-BatchAction, it means no actions was performed
                // in this batch. Pop the last BatchAction to avoid having an empty batch on the stack.
                var a = _UndoStack.Pop() as UndoBatchAction;

                if (!a.Begin) throw new InvalidOperationException(); // should not happen

                return 0;
            }
            else if ((_UndoStack.Skip(1).FirstOrDefault() as UndoBatchAction)?.Begin ?? false)
            {
                // If the batch action only contains a single non-batch action, we might as well pop the batch
                // and add the non-batch action directly to the stack:
                var a = _UndoStack.Pop();
                var beginBatch = _UndoStack.Pop();
                _UndoStack.Push(a);
            }
            else
            {
                var actionName = _UndoStack.OfType<UndoBatchAction>().First(uba => uba.Depth == batchDepth).ActionName;
                _UndoStack.Push(new UndoBatchAction(actionName, batchDepth, false));
            }

            // Rollback if requested:
            if (rollback)
            {
                XDo(false, false);
                return 0;
            }

            UndoStateChanged?.Invoke(this, new EventArgs());
            return batchSizeCounter;
        }


        public int UndoSize => _UndoStack.Count;
        public int UndoSteps => CountSteps(_UndoStack);
        public int RedoSize => _RedoStack.Count;
        public int RedoSteps => CountSteps(_RedoStack);

        private int CountSteps(Stack<IUndoAction> actions)
        {
            int count = 0;
            int batchDepth = 0;
            foreach (var action in actions)
            {
                if (batchDepth == 0) count++;
                if (action is UndoBatchAction uba)
                {
                    batchDepth += uba.Begin ? 1 : -1;
                }
            }
            return count;
        }


        public int BatchDepth { get { return batchDepth; } }

        public event EventHandler UndoStateChanged;

        /// <summary>
        /// Call this method when an action is performed, that should be undoable
        /// </summary>
        /// <param name="action"></param>
        internal void Add(IUndoAction action)
        {
            if (!Enabled) return;

            if (inProgress) return;
            _UndoStack.Push(action);
            if (CanRedo) _RedoStack.Clear();
            batchSizeCounter++;
            if (!(action is UndoBatchAction) && batchDepth == 0)
                UndoStateChanged?.Invoke(this, new EventArgs());
        }

        public bool CanUndo { get { return _UndoStack.Count > 0; } }
        public bool CanRedo { get { return _RedoStack.Count > 0; } }

        public string UndoText { get { return CanUndo ? _UndoStack.Peek().ActionName : string.Empty; } }
        public string RedoText { get { return CanRedo ? _RedoStack.Peek().ActionName : string.Empty; } }
    }
}
