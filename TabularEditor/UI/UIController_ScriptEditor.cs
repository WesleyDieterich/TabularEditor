using Aga.Controls.Tree;
using Microsoft.CSharp;
using System;
using System.CodeDom;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.Tree;
using TabularEditor.Scripting;

namespace TabularEditor.UI
{
    public partial class UIController
    {
        private EditorCompletionPopup scriptCompletion;
        private bool scriptEditorErrorsVisible;
        private int scriptDotAnchor = -1;

        readonly IntellisenseCollection currentContext = new IntellisenseCollection();

        private void ApplyScriptEditorTheme()
        {
            scriptCompletion?.ApplyTheme();
        }

        private void ScriptEditor_Init()
        {
            UI.ScriptEditor.DragEnter += ScriptEditor_DragEnter;
            UI.ScriptEditor.DragLeave += ScriptEditor_DragLeave;
            UI.ScriptEditor.TextChanged += ScriptEditor_TextChanged;
            UI.ScriptEditor.KeyDown += ScriptEditor_KeyDown;
            UI.ScriptEditor.LostFocus += (s, e) => scriptCompletion?.Close();
            UI.ScriptEditor.MouseDown += (s, e) => scriptCompletion?.Close();

            scriptCompletion = new EditorCompletionPopup(UI.ScriptEditor)
            {
                ImageList = FormMain.Singleton.tabularTreeImages
            };
            scriptCompletion.ItemAccepted += ScriptEditor_CompletionAccepted;
        }

        public void ScriptEditor_HideErrors()
        {
            if (scriptEditorErrorsVisible)
            {
                UI.ScriptEditor.ClearErrorHighlights();
                scriptEditorErrorsVisible = false;
            }
        }

        private void ScriptEditor_KeyDown(object sender, KeyEventArgs e)
        {
            if (scriptCompletion != null && scriptCompletion.HandleKeyDown(e))
                return;

            if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Space)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                ShowScriptCompletion();
            }
        }

        private void ScriptEditor_TextChanged(object sender, EventArgs e)
        {
            ScriptEditor_HideErrors();

            var pos = UI.ScriptEditor.CurrentPosition;
            if (pos > 0 && UI.ScriptEditor.GetCharAt(pos - 1) == '.')
            {
                scriptDotAnchor = pos;
                currentContext.Update(UI.ScriptEditor.Text, pos);
                if (currentContext.Count > 0)
                    scriptCompletion.Show(currentContext, pos);
                else
                    scriptCompletion.Close();
                return;
            }

            if (scriptCompletion != null && scriptCompletion.IsOpen)
            {
                if (scriptDotAnchor < 0 || pos < scriptDotAnchor || pos > UI.ScriptEditor.TextLength)
                {
                    scriptCompletion.Close();
                    return;
                }
                var prefix = UI.ScriptEditor.GetTextRange(scriptDotAnchor, pos - scriptDotAnchor);
                if (prefix.Any(c => !char.IsLetterOrDigit(c) && c != '_'))
                {
                    scriptCompletion.Close();
                    return;
                }
                var filtered = currentContext
                    .Where(item => item.DisplayText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (filtered.Count > 0)
                    scriptCompletion.Show(filtered, scriptDotAnchor);
                else
                    scriptCompletion.Close();
            }
        }

        private void ShowScriptCompletion()
        {
            var pos = UI.ScriptEditor.CurrentPosition;
            var text = UI.ScriptEditor.Text;
            var start = pos;
            while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_'))
                start--;
            if (start > 0 && text[start - 1] == '.')
            {
                scriptDotAnchor = start;
                currentContext.Update(text, start);
                var prefix = text.Substring(start, pos - start);
                var filtered = string.IsNullOrEmpty(prefix)
                    ? currentContext.ToList()
                    : currentContext.Where(item => item.DisplayText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
                if (filtered.Count > 0)
                    scriptCompletion.Show(filtered, start);
                else
                    scriptCompletion.Close();
            }
        }

        private void ScriptEditor_CompletionAccepted(EditorCompletionItem item)
        {
            if (scriptDotAnchor < 0) return;
            var pos = UI.ScriptEditor.CurrentPosition;
            if (pos < scriptDotAnchor || pos > UI.ScriptEditor.TextLength) return;

            var replacement = item.AppendParentheses ? item.InsertText + "()" : item.InsertText;
            UI.ScriptEditor.BeginUndoAction();
            try
            {
                UI.ScriptEditor.SetSelection(pos, scriptDotAnchor);
                UI.ScriptEditor.ReplaceSelection(replacement);
                if (item.AppendParentheses)
                    UI.ScriptEditor.GotoPosition(scriptDotAnchor + replacement.Length - 1);
            }
            finally
            {
                UI.ScriptEditor.EndUndoAction();
            }
            scriptDotAnchor = -1;
        }

        #region Drag drop operations
        private void ScriptEditor_DragEnter(object sender, DragEventArgs e)
        {
            Tree_CurrentDragObject = e.Data;
            if (draggedNodes != null)
            {
                Tree_DragBackup = (string)e.Data.GetData("Text");
                if (draggedNodes.Any(n => n.Tag is TabularNamedObject))
                {
                    e.Data.SetData(string.Join("\n", draggedNodes.Select(n => n.Tag).OfType<TabularNamedObject>().Select(obj => obj.GetLinqPath())));
                }
                else
                {
                    e.Data.SetData(typeof(string), null);
                    e.Effect = DragDropEffects.None;
                }
            }
        }

        private void ScriptEditor_DragLeave(object sender, EventArgs e)
        {
            if (Tree_DragBackup != null)
            {
                Tree_CurrentDragObject.SetData(Tree_DragBackup);
            }
        }
        #endregion

        public bool ScriptEditor_IsExecuting { get; private set; }

        public void ExecuteScript(string script, int offset = 0, bool undoErrors = false)
        {
            var dyn = ScriptEngine.CompileScript(script, out var compilerResults);
            if (compilerResults.Errors.Count > 0)
            {
                var outputMessages = new List<string>();
                foreach (System.CodeDom.Compiler.CompilerError error in compilerResults.Errors)
                {
                    var line = error.Line + offset - 1;
                    if (line >= 0 && line < UI.ScriptEditor.LinesCount)
                    {
                        UI.ScriptEditor.HighlightErrorLine(line);
                        scriptEditorErrorsVisible = true;
                        outputMessages.Add($"({ line + 1 },{ error.Column }) {(error.IsWarning ? "warning" : "error") } { error.ErrorNumber }: { error.ErrorText }");
                    }
                }
                if (outputMessages.Count > 1)
                {
                    Scripting.ScriptOutputForm.ShowObject(outputMessages, "Compile errors", false);
                }
                else
                {
                    var error = compilerResults.Errors[0];
                    AppMessageBox.Show($"{ error.ErrorNumber } - { error.ErrorText }", "Error compiling code", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            if (dyn == null) return;

            Handler.BeginUpdate("script");
            try
            {
                ScriptHelper.BeforeScriptExecution();
                ScriptEditor_IsExecuting = true;
                dyn.Invoke(Handler.Model, Selection);
                var actionCount = Handler.EndUpdateAll();
                UI.StatusExLabel.Text = string.Format("Script executed successfully. {0} model change{1}.", actionCount, actionCount == 1 ? "" : "s");
                UI.TreeView.Focus();
            }
            catch (ScriptCanceledException)
            {
                UI.StatusExLabel.Text = "Script cancelled.";
            }
            catch (Exception ex)
            {
                var st = new StackTrace(ex, true);
                var msg = ex.Message;
                if (st.FrameCount >= 2)
                {
                    var frame = st.GetFrame(st.FrameCount - 2);
                    var line = frame.GetFileLineNumber() + offset - 1;
                    if (line >= 0 && line < UI.ScriptEditor.LinesCount)
                    {
                        msg = string.Format("Error on line {0}\n\n{1}\n{2}", line + 1, ex.GetType().Name, msg);
                        UI.ScriptEditor.HighlightErrorLine(line);
                        scriptEditorErrorsVisible = true;
                    }
                }
                var actionCount = Handler.EndUpdateAll(undoErrors);

                AppMessageBox.Show(msg, "Error executing code", MessageBoxButtons.OK, MessageBoxIcon.Error);
                UI.StatusExLabel.Text = string.Format("Script execution failed. {0} model change{1}.", actionCount, actionCount == 1 ? "" : "s");
            }
            finally
            {
                Handler.Model.Database.CloseReader();
                ScriptEditor_IsExecuting = false;
                ScriptHelper.AfterScriptExecution();
            }
        }

        public void ScriptEditor_ExecuteScript(bool undoErrors)
        {
            using (new Hourglass())
            {
                ScriptEditor_HideErrors();
                Scripting.ScriptOutputForm.Reset();

                var hasSelection = UI.ScriptEditor.HasSelection;
                var script = hasSelection ? UI.ScriptEditor.SelectedText : UI.ScriptEditor.Text;
                var offset = hasSelection
                    ? UI.ScriptEditor.LineFromPosition(Math.Min(UI.ScriptEditor.SelectionStart, UI.ScriptEditor.SelectionEnd))
                    : 0;

                ExecuteScript(script, offset, undoErrors);
            }
        }
    }

    internal class IntellisenseCollection : List<EditorCompletionItem>
    {
        readonly TextServices.ScriptParser parser;

        private static readonly Dictionary<Type, string> TypeAliases = new Dictionary<Type, string>
        {
            { typeof(bool), "bool" },
            { typeof(byte), "byte" },
            { typeof(char), "char" },
            { typeof(decimal), "decimal" },
            { typeof(double), "double" },
            { typeof(float), "float" },
            { typeof(int), "int" },
            { typeof(long), "long" },
            { typeof(object), "object" },
            { typeof(sbyte), "sbyte" },
            { typeof(short), "short" },
            { typeof(string), "string" },
            { typeof(uint), "uint" },
            { typeof(ulong), "ulong" },
            { typeof(void), "void" }
        };

        private static string TypeNameOrAlias(Type type) =>
            TypeAliases.TryGetValue(type, out var alias) ? alias : type.Name;

        internal static string ParameterDisplayName(ParameterInfo info)
        {
            var isParams = info.GetCustomAttributes(typeof(ParamArrayAttribute), false).Length > 0;
            if (info.IsOptional) return $"[{TypeNameOrAlias(info.ParameterType)} {info.Name}]";
            return $"{(isParams ? "params " : "")}{TypeNameOrAlias(info.ParameterType)} {info.Name}";
        }

        public IntellisenseCollection()
        {
            parser = new TextServices.ScriptParser();
            parser.Types.Add("Selected", typeof(UITreeSelection));
            parser.Types.Add("Model", typeof(Model));
            parser.Types.Add("DaxToken", typeof(TOMWrapper.Utils.DaxToken));
            foreach (var t in typeof(Model).Assembly.ExportedTypes.Where(t => t.IsEnum)) parser.Types.Add(t.Name, t);
            foreach (var t in typeof(Model).Assembly.ExportedTypes.Where(t => t.IsClass)) parser.Classes.Add(t.Name, t);
        }

        public void Update(string script, int pos)
        {
            parser.Lex(script);
            var type = parser.GetTypeAtPos(pos);
            PopulateFromType(type);
        }

        public void PopulateFromType(Type type)
        {
            Clear();
            if (type == null) return;
            var compiler = new CSharpCodeProvider();
            EditorCompletionItem last = null;

            if (type.IsEnum)
            {
                AddRange(type.GetEnumNames().Select(s => new EditorCompletionItem(s) { ImageIndex = TabularIcons.ICON_ENUM }));
                Add(new EditorCompletionItem("HasFlag")
                {
                    ToolTipTitle = "bool Enum.HasFlag(Enum flag)",
                    ToolTipText = "Determines whether one or more bits are set in the bit mask.",
                    ImageIndex = TabularIcons.ICON_METHOD,
                    AppendParentheses = true
                });
                return;
            }

            foreach (var mi in type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => !m.IsSpecialName && m.DeclaringType != typeof(object)).OrderBy(m => m.Name))
            {
                if (mi.GetCustomAttribute<IntelliSenseAttribute>() == null) continue;
                if (mi.Name == "GetEnumerator") continue;

                var methodName = mi.Name;
                string returnTypeName;
                if (mi.ReturnType == typeof(void)) returnTypeName = "void";
                else
                {
                    var returnType = new CodeTypeReference(mi.ReturnType);
                    returnTypeName = compiler.GetTypeOutput(returnType)
                        .Replace("TabularEditor.UI.UISelectionList", "IEnumerable")
                        .Replace("TabularEditor.TOMWrapper.", "");
                }

                var methodSyntax = returnTypeName + " " + mi.Name + "(" + string.Join(", ", mi.GetParameters().Select(ParameterDisplayName).ToArray()) + ")";

                if (last?.DisplayText == methodName)
                    last.ToolTipText = "(overload) " + methodSyntax + Environment.NewLine + last.ToolTipText;
                else
                {
                    last = new EditorCompletionItem(methodName)
                    {
                        ToolTipTitle = methodSyntax,
                        ToolTipText = mi.GetCustomAttribute<IntelliSenseAttribute>()?.Description ?? string.Empty,
                        ImageIndex = TabularIcons.ICON_METHOD,
                        AppendParentheses = true
                    };
                    Add(last);
                }
            }

            foreach (var fi in type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy))
            {
                if (fi.IsLiteral)
                {
                    Add(new EditorCompletionItem(fi.Name)
                    {
                        ToolTipTitle = $"(constant) int DaxToken.{fi.Name} = {fi.GetRawConstantValue()}",
                        ImageIndex = TabularIcons.ICON_PROPERTY
                    });
                }
            }

            if (type.GetInterface("IEnumerable") != null)
            {
                Add(new EditorCompletionItem("Select")
                {
                    ToolTipTitle = "object Select(selector)",
                    ToolTipText = "Projects each item of the collection into something else using a lambda expression.\nExample: .Select(Measure => Measure.Table)",
                    ImageIndex = TabularIcons.ICON_EXMETHOD,
                    AppendParentheses = true
                });
                Add(new EditorCompletionItem("Any")
                {
                    ToolTipTitle = "bool Any(predicate)",
                    ToolTipText = "Determines if the collection contains any items. Specify a lambda expression to determine if the collection contains any items satisfying the given condition.\nExample: .Any(Measure => Measure.Description == \"\")",
                    ImageIndex = TabularIcons.ICON_EXMETHOD,
                    AppendParentheses = true
                });
                Add(new EditorCompletionItem("All")
                {
                    ToolTipTitle = "bool All(predicate)",
                    ToolTipText = "Determines if all items in the collection satisfies the given condition.\nExample: .All(Measure => Measure.Description == \"\")",
                    ImageIndex = TabularIcons.ICON_EXMETHOD,
                    AppendParentheses = true
                });
                Add(new EditorCompletionItem("First")
                {
                    ToolTipTitle = type.Name + " First(predicate)",
                    ToolTipText = "Returns the first element of the sequence, satisfying the (optionally) specified condition.",
                    ImageIndex = TabularIcons.ICON_EXMETHOD,
                    AppendParentheses = true
                });
                Add(new EditorCompletionItem("Last")
                {
                    ToolTipTitle = type.Name + " Last(predicate)",
                    ToolTipText = "Returns the last element of the sequence, satisfying the (optionally) specified condition.",
                    ImageIndex = TabularIcons.ICON_EXMETHOD,
                    AppendParentheses = true
                });
                Add(new EditorCompletionItem("Take")
                {
                    ToolTipTitle = "IEnumerable<" + type.Name + "> Take(count)",
                    ToolTipText = "Returns a specified number of contiguous elements from the start of a sequence.",
                    ImageIndex = TabularIcons.ICON_EXMETHOD,
                    AppendParentheses = true
                });
                Add(new EditorCompletionItem("Skip")
                {
                    ToolTipTitle = "IEnumerable<" + type.Name + "> Skip(count)",
                    ToolTipText = "Bypasses a specified number of elements in a sequence and then returns the remaining elements.",
                    ImageIndex = TabularIcons.ICON_EXMETHOD,
                    AppendParentheses = true
                });
            }

            foreach (var pi in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (pi.GetCustomAttribute<IntelliSenseAttribute>() == null &&
                    pi.GetCustomAttribute<DisplayNameAttribute>() == null &&
                    pi.GetCustomAttribute<BrowsableAttribute>() == null) continue;
                var propType = new CodeTypeReference(pi.PropertyType);
                var propTypeName = compiler.GetTypeOutput(propType)
                    .Replace("TabularEditor.UI.UISelectionList", "IEnumerable")
                    .Replace("TabularEditor.TOMWrapper.", "");

                var canRead = pi.CanRead && pi.GetMethod.IsPublic;
                var canWrite = pi.CanWrite && pi.SetMethod.IsPublic;

                Add(new EditorCompletionItem(pi.Name)
                {
                    ToolTipTitle = string.Format("{0} {1} {{ {2}}}", propTypeName, pi.Name, (canRead ? "get; " : "") + (canWrite ? "set; " : "")),
                    ToolTipText = pi.GetCustomAttribute<IntelliSenseAttribute>()?.Description ?? string.Empty,
                    ImageIndex = TabularIcons.ICON_PROPERTY
                });
            }

            Sort((a, b) => string.Compare(a.DisplayText, b.DisplayText, StringComparison.Ordinal));
        }
    }
}
