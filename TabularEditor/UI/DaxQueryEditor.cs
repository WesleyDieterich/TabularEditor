using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.TextServices;
using TabularEditor.UI.Extensions;
using TabularEditor.UIServices;
using CancellationTokenSource = System.Threading.CancellationTokenSource;
using CodeEditor = TabularEditor.UI.ScintillaCodeEditor;
using Database = TabularEditor.TOMWrapper.Database;
using TabularModelHandler = TabularEditor.TOMWrapper.TabularModelHandler;

namespace TabularEditor.UI
{
    internal sealed class DaxQueryEditor : UserControl
    {
        private readonly Func<TabularModelHandler> getHandler;
        private readonly Func<string> previewQuery;
        private readonly CodeEditor editor;
        private readonly DaxIntelliSense intelliSense;
        private readonly SplitContainer split;
        private readonly DataGridView grid;
        private Font gridHeaderFont;
        private readonly Font typeIconFont;
        private readonly Label typeToolTip = new Label
        {
            AutoSize = true, Visible = false, BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(6, 3, 6, 3)
        };
        private readonly ModernCommandBar editorCommands;
        private readonly ModernCommandBar resultCommands;
        private readonly ModernCommandBar collapsedResultsCommands;
        private readonly ModernDropdown resultSelector;
        private readonly Label rowCount;
        private readonly ModernButton runButton;
        private readonly ModernButton cancelButton;
        private readonly ModernButton formatButton;
        private readonly ModernButton saveScriptButton;
        private readonly ModernButton exportButton;
        private readonly ModernButton hideResultsButton;
        private readonly ModernButton showResultsButton;
        private readonly Timer executionTimer = new Timer { Interval = 100 };
        private readonly Stopwatch executionClock = new Stopwatch();
        private CancellationTokenSource runningQuery;
        private Task<string> cancellationRequest;
        private readonly Dictionary<int, HashSet<object>> filters = new Dictionary<int, HashSet<object>>();
        private readonly Dictionary<int, ColumnCondition> conditions = new Dictionary<int, ColumnCondition>();
        private int sortColumn = -1;
        private SortOrder sortOrder = SortOrder.None;
        private readonly Timer highlight = new Timer { Interval = 180 };
        private int highlightGeneration;
        private DataSet results;
        private DataTable table;
        private DataRow[] visibleRows = Array.Empty<DataRow>();
        private bool resultsPaneSized;
        private string executedQuery = string.Empty;
        private TimeSpan executionTime;
        private Form filterPopup;

        public DaxQueryEditor(Func<TabularModelHandler> getHandler, Func<string> previewQuery = null)
        {
            this.getHandler = getHandler;
            this.previewQuery = previewQuery;
            Dock = DockStyle.Fill;
            split = new SplitContainer
            {
                Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6,
                Size = new Size(640, 450), Panel1MinSize = 60, Panel2MinSize = 60, Panel2Collapsed = true
            };
            Font codeFont = null;
            if (previewQuery == null)
            {
                codeFont = AppTheme.CreateCodeFont(9.5f);
                editor = new CodeEditor
                {
                    Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
                    EditorLanguage = EditorLanguage.Dax,
                    Font = codeFont
                };
                intelliSense = new DaxIntelliSense(editor, () => true, () => getHandler()?.Model, queryEditor: true);
                highlight.Tick += (sender, args) =>
                {
                    highlight.Stop();
                    if (!editor.IsDisposed && editor.IsHandleCreated)
                    {
                        var generation = ++highlightGeneration;
                        var text = editor.Text;
                        _ = ExpressionParser.SyntaxHighlightAsync(
                            editor,
                            text,
                            Preferences.Current.UseSemicolonsAsSeparators,
                            Preferences.Current.ShowColorDecorators,
                            () => generation != highlightGeneration);
                    }
                };
                editor.TextChanged += (sender, args) => ScheduleHighlight();
                editor.TextChanged += (sender, args) => ScriptChanged?.Invoke(this, EventArgs.Empty);
                editor.VisibleChanged += (sender, args) => { if (editor.Visible) ScheduleHighlight(); };
                editor.EditorContextMenuOpening += (sender, args) =>
                {
                    var model = getHandler()?.Model;
                    var target = UIController.ResolveDaxObjectAt(model, editor.Text, args.CharPosition);
                    if (target == null) return;
                    if (target is TOMWrapper.Measure measure)
                    {
                        args.Menu.Items.Add(new ToolStripMenuItem("Go to Measure", null, (s, ev) => UIController.Current.ExpressionEditor_Edit(measure)));
                        args.Menu.Items.Add(new ToolStripMenuItem("Open Measure in Background Tab", null, (s, ev) => UIController.Current.OpenExpressionTabInBackground(measure)));
                    }
                    args.Menu.Items.Add(new ToolStripMenuItem("Go to Lineage", null, (s, ev) => FormMain.Singleton?.ShowLineage(target)));
                };
                editor.Text = "EVALUATE\r\n";
                EditorWordWrap.Attach(editor);
                EditorColorPicker.Attach(editor);
            }

            runButton = new ModernButton(previewQuery == null ? "Run (F5)" : "Refresh", primary: true)
            {
                IconKind = previewQuery == null ? IconKind.Run : IconKind.Refresh
            };
            runButton.Click += async (sender, args) => await ExecuteAsync();
            cancelButton = new ModernButton("Cancel", primary: false) { Enabled = false, Ghost = true, IconKind = IconKind.Cancel };
            cancelButton.Click += (sender, args) => CancelExecution();

            if (previewQuery == null)
            {
                formatButton = new ModernButton("Format DAX", primary: false) { Ghost = true, IconKind = IconKind.FormatDax };
                formatButton.Click += (sender, args) => FormatDax();
                saveScriptButton = new ModernButton("Save Script", primary: false) { Ghost = true, IconKind = IconKind.Save };
                saveScriptButton.Click += (sender, args) => SaveRequested?.Invoke(this, EventArgs.Empty);
                editorCommands = new ModernCommandBar();
                editorCommands.Controls.AddRange(new Control[] { runButton, cancelButton, formatButton, saveScriptButton });
                editorCommands.Resize += (s, e) => LayoutEditorCommands();
                split.Panel1.Controls.Add(editor);
                split.Panel1.Controls.Add(editorCommands);
            }

            collapsedResultsCommands = new ModernCommandBar
            {
                Dock = DockStyle.Bottom,
                DrawTopBorder = true,
                DrawBottomBorder = false,
                Visible = false
            };
            showResultsButton = new ModernButton("Show results", primary: false) { SubtlePill = true };
            showResultsButton.Click += (sender, args) => ShowResultsPane();
            collapsedResultsCommands.Controls.Add(showResultsButton);
            collapsedResultsCommands.Resize += (s, e) => LayoutCollapsedResultsBar();
            split.Panel1.Controls.Add(collapsedResultsCommands);

            grid = new QueryResultGrid
            {
                Dock = DockStyle.Fill, ReadOnly = true, VirtualMode = true,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                AllowUserToResizeColumns = true, RowHeadersVisible = false, BorderStyle = BorderStyle.None,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, ShowCellToolTips = true
            };
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            typeIconFont = new Font(grid.Font.FontFamily, Math.Max(8f, grid.Font.SizeInPoints * 0.78f), FontStyle.Bold);
            grid.CellBorderStyle = DataGridViewCellBorderStyle.Single;
            grid.Paint += (sender, args) =>
            {
                if (grid.Columns.Count > 0 && grid.ColumnHeadersVisible)
                {
                    using (var pen = new Pen(AppTheme.DividerColor))
                        args.Graphics.DrawLine(pen, 0, grid.ColumnHeadersHeight - 1, grid.ClientSize.Width, grid.ColumnHeadersHeight - 1);
                }
            };
            grid.CellValueNeeded += (sender, args) =>
            {
                if (args.RowIndex >= 0 && args.RowIndex < visibleRows.Length &&
                    args.ColumnIndex >= 0 && args.ColumnIndex < visibleRows[args.RowIndex].Table.Columns.Count)
                    args.Value = visibleRows[args.RowIndex][args.ColumnIndex];
            };
            grid.CellPainting += PaintColumnHeader;
            grid.MouseMove += UpdateTypeToolTip;
            grid.MouseLeave += (sender, args) => HideTypeToolTip();
            grid.Scroll += (sender, args) => HideTypeToolTip();
            grid.ColumnWidthChanged += (sender, args) => HideTypeToolTip();
            grid.VisibleChanged += (sender, args) => { if (!grid.Visible) HideTypeToolTip(); };
            grid.CellMouseDown += OpenHeaderFilter;

            resultSelector = new ModernDropdown { Visible = false, Width = 112 };
            resultSelector.SelectedIndexChanged += (sender, args) =>
            {
                if (results != null && resultSelector.SelectedIndex >= 0 && resultSelector.SelectedIndex < results.Tables.Count)
                    ShowTable(results.Tables[resultSelector.SelectedIndex]);
            };
            rowCount = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleLeft };
            resultCommands = new ModernCommandBar { DrawTopBorder = previewQuery == null, DrawBottomBorder = true };
            exportButton = new ModernButton("Export to Excel", primary: false) { Enabled = false, Ghost = true, IconKind = IconKind.ExportExcel };
            exportButton.Click += (sender, args) => Export();

            if (previewQuery != null)
            {
                resultCommands.Controls.Add(runButton);
                resultCommands.Controls.Add(cancelButton);
                split.Panel2Collapsed = false;
                split.Panel1Collapsed = true;
            }
            resultCommands.Controls.Add(exportButton);
            resultCommands.Controls.Add(resultSelector);
            resultCommands.Controls.Add(rowCount);
            if (previewQuery == null)
            {
                hideResultsButton = new ModernButton("Hide results", primary: false) { SubtlePill = true };
                hideResultsButton.Click += (sender, args) =>
                {
                    split.Panel2Collapsed = true;
                    collapsedResultsCommands.Show();
                    LayoutCollapsedResultsBar();
                };
                resultCommands.Controls.Add(hideResultsButton);
            }
            resultCommands.Resize += (s, e) => LayoutResultCommands();
            split.Panel2.Controls.Add(grid);
            split.Panel2.Controls.Add(resultCommands);
            split.Panel2.Controls.Add(typeToolTip);
            typeToolTip.BringToFront();
            Controls.Add(split);
            executionTimer.Tick += (sender, args) => UpdateExecutionStatus();

            LayoutEditorCommands();
            LayoutResultCommands();
            LayoutCollapsedResultsBar();
            ApplyTheme();

            Disposed += (sender, args) =>
            {
                CancelExecution();
                executionTimer.Dispose();
                highlight.Dispose();
                typeIconFont.Dispose();
                gridHeaderFont?.Dispose();
                results?.Dispose();
                codeFont?.Dispose();
            };
        }

        private void LayoutEditorCommands()
        {
            if (editorCommands == null) return;
            var scale = DeviceDpi / 96.0;
            var btnH = Math.Max(24, (int)Math.Round(26 * scale));
            var y = (editorCommands.Height - btnH) / 2;
            var x = editorCommands.Padding.Left;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            runButton.SetBounds(x, y, runButton.PreferredWidth(), btnH);
            x = runButton.Right + gap;
            cancelButton.SetBounds(x, y, cancelButton.PreferredWidth(), btnH);
            if (formatButton != null)
            {
                x = cancelButton.Right + gap;
                formatButton.SetBounds(x, y, formatButton.PreferredWidth(), btnH);
                x = formatButton.Right + gap;
            }
            if (saveScriptButton != null)
            {
                saveScriptButton.SetBounds(x, y, saveScriptButton.PreferredWidth(), btnH);
            }
        }

        private void LayoutCollapsedResultsBar()
        {
            if (collapsedResultsCommands == null || showResultsButton == null) return;
            var scale = DeviceDpi / 96.0;
            var btnH = Math.Max(24, (int)Math.Round(26 * scale));
            var w = showResultsButton.PreferredWidth();
            showResultsButton.SetBounds(
                Math.Max(collapsedResultsCommands.Padding.Left, collapsedResultsCommands.Width - collapsedResultsCommands.Padding.Right - w),
                (collapsedResultsCommands.Height - btnH) / 2, w, btnH);
        }

        private void LayoutResultCommands()
        {
            if (resultCommands == null) return;
            var scale = DeviceDpi / 96.0;
            var btnH = Math.Max(24, (int)Math.Round(26 * scale));
            var y = (resultCommands.Height - btnH) / 2;
            var x = resultCommands.Padding.Left;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            if (previewQuery != null)
            {
                runButton.SetBounds(x, y, runButton.PreferredWidth(), btnH);
                x = runButton.Right + gap;
                cancelButton.SetBounds(x, y, cancelButton.PreferredWidth(), btnH);
                x = cancelButton.Right + gap;
            }

            exportButton.SetBounds(x, y, exportButton.PreferredWidth(), btnH);
            x = exportButton.Right + gap;

            if (resultSelector.Visible)
            {
                resultSelector.SetBounds(x, y, Math.Max(104, (int)Math.Round(112 * scale)), btnH);
                x = resultSelector.Right + gap;
            }

            if (hideResultsButton != null)
            {
                var hw = hideResultsButton.PreferredWidth();
                hideResultsButton.SetBounds(
                    Math.Max(x + gap, resultCommands.Width - resultCommands.Padding.Right - hw),
                    y, hw, btnH);
            }

            var rcSize = rowCount.PreferredSize;
            rowCount.Location = new Point(x + 4, (resultCommands.Height - rcSize.Height) / 2);
        }

        public void ApplyTheme()
        {
            BackColor = AppTheme.CanvasBackColor;
            split.BackColor = AppTheme.DividerColor;
            split.Panel1.BackColor = AppTheme.SurfaceBackColor;
            split.Panel2.BackColor = AppTheme.SurfaceBackColor;

            editorCommands?.ApplyTheme();
            resultCommands?.ApplyTheme();
            collapsedResultsCommands?.ApplyTheme();
            runButton?.ApplyTheme();
            cancelButton?.ApplyTheme();
            formatButton?.ApplyTheme();
            saveScriptButton?.ApplyTheme();
            exportButton?.ApplyTheme();
            hideResultsButton?.ApplyTheme();
            showResultsButton?.ApplyTheme();
            resultSelector?.ApplyTheme();

            rowCount.BackColor = resultCommands.BackColor;
            rowCount.ForeColor = AppTheme.TextMutedColor;
            ModernUi.StyleGrid(grid, ref gridHeaderFont, minRowHeight: AppTheme.RowHeight);

            intelliSense?.ApplyTheme();
            typeToolTip.BackColor = AppTheme.ElevatedBackColor;
            typeToolTip.ForeColor = AppTheme.TextPrimaryColor;
            if (editor != null)
            {
                editor.ApplyTheme();
                ScheduleHighlight();
            }
        }

        public void Find() => editor.ShowFindDialog();
        public void Replace() => editor.ShowReplaceDialog();
        public void FormatDax()
        {
            if (editor == null || string.IsNullOrWhiteSpace(editor.Text)) return;
            var formatted = LocalDaxFormatter.Format(
                editor.Text,
                Preferences.Current.UseSemicolonsAsSeparators,
                shortFormat: true,
                skipSpaceAfterFunctionName: Preferences.Current.DaxFormatterSkipSpaceAfterFunctionName);
            if (!string.IsNullOrWhiteSpace(formatted) && formatted != editor.Text)
                editor.Text = formatted;
        }
        public string ScriptText => editor.Text;
        public event EventHandler ScriptChanged;
        public event EventHandler SaveRequested;
        public bool EditorContainsFocus => editor.ContainsFocus;
        public bool CanComment => editor.ContainsFocus && editor.TextLength > 0;
        public void Comment() => editor.InsertLinePrefix("//");
        public void Uncomment() => editor.RemoveLinePrefix("//");
        public void ToggleComment() => editor.ToggleLineComment("//");

        private static readonly System.Text.RegularExpressions.Regex leadingDefine = new System.Text.RegularExpressions.Regex(
            @"\A(?:\s+|//[^\n]*|--[^\n]*|/\*.*?\*/)*DEFINE\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);

        /// <summary>
        /// Adds a query-scoped definition (e.g. "    MEASURE 'T'[M] = ...\r\n") to the query: inside the
        /// existing leading DEFINE block if there is one, otherwise in a new DEFINE block at the top.
        /// The edit is a single undoable step and the caret ends up after the inserted text.
        /// </summary>
        public void InsertDefinition(string definition)
        {
            var text = editor.Text;
            var match = leadingDefine.Match(text);
            int position;
            string insert;
            if (match.Success)
            {
                position = match.Index + match.Length;
                insert = "\r\n" + definition.TrimEnd('\r', '\n');
            }
            else
            {
                position = 0;
                insert = "DEFINE\r\n" + definition + "\r\n";
            }
            editor.GotoPosition(position);
            editor.InsertTextAtCaret(insert);
            editor.ScrollCaret();
            editor.Focus();
        }

        private string QueryText => !editor.HasSelection ? editor.Text : editor.SelectedText;

        private void ScheduleHighlight()
        {
            highlightGeneration++;
            highlight.Stop();
            highlight.Start();
        }

        public void ClearResults()
        {
            CancelExecution();
            executionTimer.Stop();
            ResetResults();
            collapsedResultsCommands.Hide();
            if (previewQuery == null) split.Panel2Collapsed = true;
        }

        private void ResetResults()
        {
            HideTypeToolTip();
            filterPopup?.Close();
            grid.RowCount = 0;
            grid.Columns.Clear();
            table = null;
            visibleRows = Array.Empty<DataRow>();
            filters.Clear();
            conditions.Clear();
            sortColumn = -1;
            sortOrder = SortOrder.None;
            results?.Dispose();
            results = null;
            resultSelector.SetItems(Array.Empty<string>());
            resultSelector.Visible = false;
            exportButton.Enabled = false;
            rowCount.Text = string.Empty;
            LayoutResultCommands();
            executedQuery = string.Empty;
            executionTime = TimeSpan.Zero;
        }

        public async Task ExecuteAsync()
        {
            if (runningQuery != null) return;
            var handler = getHandler();
            if (handler?.IsConnected != true)
            {
                AppMessageBox.Show(this, "Connect to a semantic model before running a DAX query.", "DAX Query",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var query = previewQuery == null ? QueryText : previewQuery();
            if (query == null)
            {
                rowCount.Text = "This table is no longer available.";
                return;
            }
            if (previewQuery == null && Preferences.Current.UseSemicolonsAsSeparators)
                query = ExpressionParser.SemicolonsToCommas(query);
            var lexer = new DAXLexer(new DAXCharStream(query, false));
            lexer.RemoveErrorListeners();
            var firstToken = lexer.GetDefaultTokens().FirstOrDefault()?.Text;
            if (!string.Equals(firstToken, "EVALUATE", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(firstToken, "DEFINE", StringComparison.OrdinalIgnoreCase))
            {
                AppMessageBox.Show(this, "Select or enter a DAX query that starts with EVALUATE or DEFINE.", "DAX Query",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            intelliSense?.Close();
            var catalog = handler.Database.Name;
            var connectionString = handler.GetQueryConnectionString(catalog);
            var tokenProvider = handler.AccessTokenProvider;
            ResetResults();
            if (previewQuery == null) ShowResultsPane();
            var cancellation = runningQuery = new CancellationTokenSource();
            runButton.Enabled = false;
            cancelButton.Enabled = true;
            executionClock.Restart();
            UpdateExecutionStatus();
            executionTimer.Start();

            DataSet data = null;
            Exception failure = null;
            try
            {
                data = await Task.Run(() =>
                {
                    var result = Database.ExecuteDax(connectionString, query, cancellation.Token, tokenProvider);
                    if (previewQuery != null && result.Tables.Count > 0)
                    {
                        var rows = result.Tables[0].Rows;
                        while (rows.Count > PreviewRowLimit) rows.RemoveAt(rows.Count - 1);
                    }
                    return result;
                });
            }
            catch (Exception error)
            {
                failure = error;
            }

            var elapsed = executionClock.Elapsed;
            var cancelError = cancellationRequest == null ? null : await cancellationRequest;
            var canceled = cancellationRequest != null;
            cancellationRequest = null;
            runningQuery = null;
            cancellation.Dispose();
            if (IsDisposed || Disposing)
            {
                data?.Dispose();
                return;
            }

            var showStatus = executionTimer.Enabled && ReferenceEquals(getHandler(), handler);
            executionTimer.Stop();
            executionClock.Stop();
            runButton.Enabled = true;
            cancelButton.Enabled = false;
            if (!showStatus)
            {
                data?.Dispose();
                return;
            }

            if (canceled)
            {
                data?.Dispose();
                rowCount.Text = cancelError == null
                    ? $"Query canceled  ·  {executionClock.Elapsed.TotalSeconds:N1} s"
                    : $"Could not cancel on server: {cancelError}";
            }
            else if (failure != null)
            {
                rowCount.Text = $"Query failed  ·  {elapsed.TotalSeconds:N1} s";
                AppMessageBox.Show(this, failure.Message, "DAX query failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            else ShowResults(data, query, elapsed);
        }

        private void CancelExecution()
        {
            if (runningQuery == null || cancellationRequest != null) return;
            var cancellation = runningQuery;
            cancellationRequest = Task.Run(() =>
            {
                try
                {
                    cancellation.Cancel();
                    return (string)null;
                }
                catch (Exception error)
                {
                    return error.GetBaseException().Message;
                }
            });
            if (IsDisposed || Disposing) return;
            cancelButton.Enabled = false;
            UpdateExecutionStatus();
        }

        private void UpdateExecutionStatus()
        {
            var elapsed = $"{executionClock.Elapsed.TotalSeconds:N1} s";
            if (cancellationRequest == null)
            {
                rowCount.Text = elapsed;
                return;
            }

            var status = "Canceling query…";
            if (cancellationRequest?.Status == TaskStatus.RanToCompletion && cancellationRequest.Result != null)
                status = "Server cancellation failed. Waiting for the query…";
            rowCount.Text = $"{status}  ·  {elapsed}";
        }

        private void ShowResults(DataSet data, string query, TimeSpan elapsed)
        {
            executedQuery = query;
            executionTime = elapsed;
            results = data;
            var labels = Enumerable.Range(1, results.Tables.Count).Select(i => $"Result {i}").ToArray();
            resultSelector.SetItems(labels, 0);
            resultSelector.Visible = results.Tables.Count > 1;
            LayoutResultCommands();
            if (results.Tables.Count > 0) ShowTable(results.Tables[0]);
            else rowCount.Text = "No result sets";
        }

        internal const int PreviewRowLimit = 1000;

        private void ShowResultsPane()
        {
            collapsedResultsCommands.Hide();
            split.Panel2Collapsed = false;
            if (!resultsPaneSized && split.Height >= split.Panel1MinSize + split.Panel2MinSize + split.SplitterWidth)
            {
                split.SplitterDistance = Math.Max(split.Panel1MinSize,
                    Math.Min(split.Height * 3 / 5, split.Height - split.Panel2MinSize - split.SplitterWidth));
                resultsPaneSized = true;
            }
            LayoutResultCommands();
        }

        private void ShowTable(DataTable result)
        {
            HideTypeToolTip();
            filterPopup?.Close();
            grid.RowCount = 0;
            grid.Columns.Clear();
            filters.Clear();
            conditions.Clear();
            sortColumn = -1;
            sortOrder = SortOrder.None;
            table = result;
            exportButton.Enabled = true;
            foreach (DataColumn column in table.Columns)
            {
                var columnType = GetResultType(column);
                var typeKind = GetTypeKind(columnType);
                var iconSize = TypeIconSize(typeKind);
                var iconWidth = TypeIconInset + iconSize.Width + Math.Max(4, 5 * DeviceDpi / 96);
                var gridColumn = new DataGridViewTextBoxColumn
                {
                    HeaderText = DaxQueryWorkbook.ColumnName(column.ColumnName), ValueType = column.DataType,
                    Tag = (Kind: typeKind, Name: GetTypeName(columnType)), MinimumWidth = iconWidth + FilterWidth + 20,
                    SortMode = DataGridViewColumnSortMode.NotSortable
                };
                var format = ResultFormat(column);
                column.ExtendedProperties["DaxFormat"] = format;
                var displayFormat = DisplayFormat(format);
                gridColumn.DefaultCellStyle.Format = IsDate(columnType) ? NormalizeModelDateFormat(displayFormat) : displayFormat;
                gridColumn.DefaultCellStyle.Alignment = IsNumeric(column)
                    ? DataGridViewContentAlignment.MiddleRight
                    : DataGridViewContentAlignment.MiddleLeft;
                var cultureName = getHandler()?.Model.Culture;
                gridColumn.DefaultCellStyle.FormatProvider = string.IsNullOrEmpty(cultureName)
                    ? CultureInfo.CurrentCulture : CultureInfo.GetCultureInfo(cultureName);
                gridColumn.HeaderCell.Style.Padding = new Padding(iconWidth, 0, FilterWidth + 12, 0);
                grid.Columns.Add(gridColumn);
            }
            ApplyFilters();
            // Fit formatted values and headers while bounding the cost for large virtual result sets.
            grid.AutoResizeColumns(DataGridViewAutoSizeColumnsMode.DisplayedCells);
            foreach (DataGridViewColumn column in grid.Columns)
            {
                var headerStyle = column.HeaderCell.InheritedStyle;
                var headerWidth = TextRenderer.MeasureText(column.HeaderText, headerStyle.Font).Width +
                    headerStyle.Padding.Horizontal + Math.Max(6, 6 * DeviceDpi / 96);
                column.Width = Math.Max(column.Width, Math.Min(headerWidth, 65536));
            }
        }

        private void ApplyFilters()
        {
            var rows = table.Rows.Cast<DataRow>()
                .Where(row => filters.All(filter => filter.Value.Contains(row[filter.Key])) &&
                    conditions.All(condition => condition.Value.Matches(row[condition.Key])));
            var comparer = Comparer<object>.Create(CompareValues);
            if (sortOrder == SortOrder.Ascending) rows = rows.OrderBy(row => row[sortColumn], comparer);
            if (sortOrder == SortOrder.Descending) rows = rows.OrderByDescending(row => row[sortColumn], comparer);
            var nextRows = rows.ToArray();
            // Clearing the current rows can validate the old selection and request its values.
            // Keep the old data available until the grid has finished removing those rows.
            grid.CurrentCell = null;
            grid.RowCount = 0;
            visibleRows = nextRows;
            grid.RowCount = visibleRows.Length;
            grid.Invalidate();
            var count = visibleRows.Length == table.Rows.Count
                ? $"{visibleRows.Length:N0} rows"
                : $"{visibleRows.Length:N0} of {table.Rows.Count:N0} rows";
            rowCount.Text = $"{count}  ·  {executionTime.TotalSeconds:N3} s";
        }

        private int FilterWidth => Math.Max(16, 19 * DeviceDpi / 96);
        private int TypeIconInset => Math.Max(5, 5 * DeviceDpi / 96);
        private int TypeIconHoverPadding => Math.Max(2, 2 * DeviceDpi / 96);
        private const TextFormatFlags TypeIconTextFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
            TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;

        private static int CompareValues(object left, object right)
        {
            if (left == DBNull.Value) return right == DBNull.Value ? 0 : -1;
            if (right == DBNull.Value) return 1;
            if (left is string text) return StringComparer.CurrentCultureIgnoreCase.Compare(text, (string)right);
            return ((IComparable)left).CompareTo(right);
        }

        internal static string DisplayFormat(string format)
        {
            switch (format.ToUpperInvariant())
            {
                case "GENERAL NUMBER": return "G";
                case "CURRENCY": return "C";
                case "FIXED": return "F2";
                case "STANDARD": return "N2";
                case "PERCENT": return "P2";
                case "SCIENTIFIC": return "E2";
                case "GENERAL DATE": return "G";
                case "LONG DATE": return "D";
                case "SHORT DATE": return "d";
                default: return format;
            }
        }

        private static readonly Regex DateFormatTokens = new Regex(
            @"'[^']*'|""[^""]*""|\\.|AM/PM|AMPM|([a-zA-Z])\1*|.", RegexOptions.CultureInvariant);

        internal static string NormalizeModelDateFormat(string format)
        {
            if (format.Length <= 1) return format;
            var time = false;
            return DateFormatTokens.Replace(format, match =>
            {
                var token = match.Value;
                switch (token[0])
                {
                    case 'H':
                    case 'h':
                    case 's':
                        time = true;
                        break;
                    case 'd':
                    case 'y':
                    case 'M':
                        time = false;
                        break;
                    case 'n':
                        return new string('m', token.Length);
                    case 'm':
                        return time ? token : token.ToUpperInvariant();
                }
                return token == "AM/PM" || token == "AMPM" ? "tt" : token;
            });
        }

        private string ResultFormat(DataColumn column)
        {
            var model = getHandler()?.Model;
            if (model == null) return string.Empty;
            var source = model.Tables.SelectMany(t => t.Columns)
                .FirstOrDefault(c => c.DaxObjectFullName == column.ColumnName ||
                    c.Table.Name + "[" + c.Name.Replace("]", "]]") + "]" == column.ColumnName);
            if (source != null) return source.FormatString ?? string.Empty;
            var name = DaxQueryWorkbook.ColumnName(column.ColumnName);
            var measureName = name;
            // Named expressions such as "Receita", [Valor Receita] retain the measure's format.
            foreach (Match alias in Regex.Matches(executedQuery,
                "\"(?<alias>(?:[^\"]|\"\")*)\"\\s*,\\s*\\[(?<measure>(?:[^\\]]|\\]\\])+)\\]",
                RegexOptions.CultureInvariant))
                if (alias.Groups["alias"].Value.Replace("\"\"", "\"") == name)
                    measureName = alias.Groups["measure"].Value.Replace("]]", "]");
            var measure = model.Tables.SelectMany(t => t.Measures).FirstOrDefault(m => m.Name == measureName);
            return measure?.FormatString ?? string.Empty;
        }

        private enum ColumnTypeKind
        {
            Date,
            Duration,
            Boolean,
            Text,
            Decimal,
            WholeNumber,
            Guid,
            Binary,
            Unknown
        }

        private Rectangle FilterButton(Rectangle header) =>
            new Rectangle(header.Right - FilterWidth - 3, header.Top, FilterWidth, header.Height);

        private Size TypeIconSize(ColumnTypeKind kind)
        {
            var s = DeviceDpi / 96.0;
            switch (kind)
            {
                case ColumnTypeKind.Date:
                case ColumnTypeKind.Duration:
                case ColumnTypeKind.Boolean:
                    return new Size((int)Math.Round(15 * s), (int)Math.Round(15 * s));
                case ColumnTypeKind.Text:
                case ColumnTypeKind.WholeNumber:
                    return new Size((int)Math.Round(24 * s), (int)Math.Round(15 * s));
                case ColumnTypeKind.Decimal:
                    return new Size((int)Math.Round(22 * s), (int)Math.Round(15 * s));
                case ColumnTypeKind.Guid:
                case ColumnTypeKind.Binary:
                    return new Size((int)Math.Round(19 * s), (int)Math.Round(15 * s));
                default:
                    return new Size((int)Math.Round(15 * s), (int)Math.Round(15 * s));
            }
        }

        private Rectangle TypeIconBounds(Rectangle header, ColumnTypeKind kind)
        {
            var size = TypeIconSize(kind);
            return new Rectangle(header.Left + TypeIconInset,
                header.Top + (header.Height - size.Height) / 2, size.Width, size.Height);
        }

        private void UpdateTypeToolTip(object sender, MouseEventArgs args)
        {
            var hit = grid.HitTest(args.X, args.Y);
            if (hit.Type == DataGridViewHitTestType.ColumnHeader)
            {
                var type = ((ColumnTypeKind Kind, string Name))grid.Columns[hit.ColumnIndex].Tag;
                var header = grid.GetCellDisplayRectangle(hit.ColumnIndex, -1, false);
                var bounds = TypeIconBounds(header, type.Kind);
                var iconRight = bounds.Right;
                bounds.Inflate(TypeIconHoverPadding, TypeIconHoverPadding);
                bounds.Intersect(Rectangle.FromLTRB(header.Left, header.Top, iconRight, header.Bottom));
                if (bounds.Contains(args.Location))
                {
                    typeToolTip.Text = type.Name;
                    typeToolTip.Location = new Point(
                        Math.Max(0, Math.Min(grid.Left + bounds.Left, split.Panel2.ClientSize.Width - typeToolTip.Width)),
                        grid.Top + header.Bottom + 2);
                    typeToolTip.Show();
                    return;
                }
            }
            HideTypeToolTip();
        }

        private void HideTypeToolTip() => typeToolTip.Hide();

        private void DrawColumnTypeIcon(Graphics g, Rectangle bounds, ColumnTypeKind kind)
        {
            var dark = AppTheme.IsDark;
            var prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                switch (kind)
                {
                    case ColumnTypeKind.Date:
                    {
                        var color = dark ? Color.FromArgb(118, 192, 245) : Color.FromArgb(18, 110, 185);
                        var r = new Rectangle(bounds.X + 1, bounds.Y + 2, bounds.Width - 2, bounds.Height - 3);
                        using (var path = AppTheme.CreateRoundedRect(r, 2))
                        using (var pen = new Pen(color, 1.2f))
                        using (var brush = new SolidBrush(color))
                        {
                            g.DrawPath(pen, path);
                            var headerH = Math.Max(3, r.Height / 3);
                            g.FillRectangle(brush, r.X, r.Y, r.Width, headerH);
                            g.DrawLine(pen, r.X + 3, bounds.Y, r.X + 3, r.Y + 1);
                            g.DrawLine(pen, r.Right - 3, bounds.Y, r.Right - 3, r.Y + 1);
                            var dotY = r.Y + headerH + 2;
                            var dotY2 = r.Bottom - 3;
                            g.FillRectangle(brush, r.X + 3, dotY, 2, 2);
                            g.FillRectangle(brush, r.X + r.Width / 2 - 1, dotY, 2, 2);
                            g.FillRectangle(brush, r.Right - 5, dotY, 2, 2);
                            if (dotY2 > dotY + 2)
                            {
                                g.FillRectangle(brush, r.X + 3, dotY2, 2, 2);
                                g.FillRectangle(brush, r.X + r.Width / 2 - 1, dotY2, 2, 2);
                            }
                        }
                        break;
                    }
                    case ColumnTypeKind.Duration:
                    {
                        var color = dark ? Color.FromArgb(108, 206, 200) : Color.FromArgb(14, 128, 122);
                        var r = new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width - 3, bounds.Height - 3);
                        using (var pen = new Pen(color, 1.25f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        {
                            g.DrawEllipse(pen, r);
                            var cx = r.X + r.Width / 2f;
                            var cy = r.Y + r.Height / 2f;
                            g.DrawLine(pen, cx, cy, cx, r.Y + 3f);
                            g.DrawLine(pen, cx, cy, r.Right - 3f, cy + 1f);
                        }
                        break;
                    }
                    case ColumnTypeKind.Boolean:
                    {
                        var color = dark ? Color.FromArgb(178, 148, 240) : Color.FromArgb(110, 68, 190);
                        var r = new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width - 3, bounds.Height - 3);
                        using (var path = AppTheme.CreateRoundedRect(r, 3))
                        using (var pen = new Pen(color, 1.25f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        {
                            g.DrawPath(pen, path);
                            g.DrawLines(pen, new[]
                            {
                                new PointF(r.X + 3f, r.Y + r.Height * 0.54f),
                                new PointF(r.X + r.Width * 0.44f, r.Bottom - 3.2f),
                                new PointF(r.Right - 2.6f, r.Y + 3.2f)
                            });
                        }
                        break;
                    }
                    default:
                    {
                        string label;
                        Color fg, pillBg;
                        switch (kind)
                        {
                            case ColumnTypeKind.Text:
                                label = "Abc";
                                fg = dark ? Color.FromArgb(128, 206, 162) : Color.FromArgb(20, 122, 72);
                                pillBg = dark ? Color.FromArgb(32, 128, 206, 162) : Color.FromArgb(24, 20, 122, 72);
                                break;
                            case ColumnTypeKind.WholeNumber:
                                label = "123";
                                fg = dark ? Color.FromArgb(118, 184, 244) : Color.FromArgb(20, 102, 180);
                                pillBg = dark ? Color.FromArgb(34, 118, 184, 244) : Color.FromArgb(24, 20, 102, 180);
                                break;
                            case ColumnTypeKind.Decimal:
                                label = "1.2";
                                fg = dark ? Color.FromArgb(236, 190, 108) : Color.FromArgb(164, 102, 12);
                                pillBg = dark ? Color.FromArgb(34, 236, 190, 108) : Color.FromArgb(26, 164, 102, 12);
                                break;
                            case ColumnTypeKind.Guid:
                                label = "ID";
                                fg = dark ? Color.FromArgb(178, 148, 240) : Color.FromArgb(110, 68, 190);
                                pillBg = dark ? Color.FromArgb(34, 178, 148, 240) : Color.FromArgb(24, 110, 68, 190);
                                break;
                            case ColumnTypeKind.Binary:
                                label = "01";
                                fg = dark ? Color.FromArgb(168, 176, 190) : Color.FromArgb(88, 98, 112);
                                pillBg = dark ? Color.FromArgb(34, 168, 176, 190) : Color.FromArgb(26, 88, 98, 112);
                                break;
                            default:
                                label = "?";
                                fg = dark ? AppTheme.Muted : AppTheme.LightMuted;
                                pillBg = dark ? Color.FromArgb(30, 160, 170, 185) : Color.FromArgb(24, 110, 120, 134);
                                break;
                        }
                        using (var path = AppTheme.CreateRoundedRect(bounds, 3))
                        using (var fill = new SolidBrush(pillBg))
                            g.FillPath(fill, path);
                        TextRenderer.DrawText(g, label, typeIconFont, bounds, fg,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                        break;
                    }
                }
            }
            finally
            {
                g.SmoothingMode = prev;
            }
        }

        private void PaintColumnHeader(object sender, DataGridViewCellPaintingEventArgs args)
        {
            if (args.RowIndex != -1 || args.ColumnIndex < 0) return;
            args.Paint(args.ClipBounds, args.PaintParts);
            var type = ((ColumnTypeKind Kind, string Name))grid.Columns[args.ColumnIndex].Tag;
            DrawColumnTypeIcon(args.Graphics, TypeIconBounds(args.CellBounds, type.Kind), type.Kind);

            var button = FilterButton(args.CellBounds);
            var isFiltered = filters.ContainsKey(args.ColumnIndex) || conditions.ContainsKey(args.ColumnIndex);
            var dark = AppTheme.IsDark;
            var funnelColor = isFiltered
                ? AppTheme.AccentColor
                : (dark ? AppTheme.Muted : Color.FromArgb(110, 120, 136));
            var cx = button.Left + button.Width / 2f;
            var cy = button.Top + button.Height / 2f;

            var prev = args.Graphics.SmoothingMode;
            args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                if (isFiltered)
                {
                    var pill = new Rectangle((int)(cx - 8), (int)(cy - 8), 16, 16);
                    using (var path = AppTheme.CreateRoundedRect(pill, 4))
                    using (var bg = new SolidBrush(dark ? Color.FromArgb(46, 86, 156, 214) : Color.FromArgb(32, 0, 103, 192)))
                        args.Graphics.FillPath(bg, path);
                }

                var funnelPoints = new[]
                {
                    new PointF(cx - 4.5f, cy - 3.8f),
                    new PointF(cx + 4.5f, cy - 3.8f),
                    new PointF(cx + 1.3f, cy + 0.4f),
                    new PointF(cx + 1.3f, cy + 4.2f),
                    new PointF(cx - 1.3f, cy + 3.1f),
                    new PointF(cx - 1.3f, cy + 0.4f)
                };
                if (isFiltered)
                {
                    using (var brush = new SolidBrush(funnelColor))
                        args.Graphics.FillPolygon(brush, funnelPoints);
                }
                else
                {
                    using (var pen = new Pen(funnelColor, 1.25f) { LineJoin = LineJoin.Round })
                        args.Graphics.DrawPolygon(pen, funnelPoints);
                }

                if (sortColumn == args.ColumnIndex && sortOrder != SortOrder.None)
                {
                    var direction = sortOrder == SortOrder.Ascending ? -1f : 1f;
                    var sortX = button.Left - 6.5f;
                    using (var pen = new Pen(AppTheme.AccentColor, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    {
                        args.Graphics.DrawLines(pen, new[]
                        {
                            new PointF(sortX - 3.2f, cy - direction * 1.6f),
                            new PointF(sortX, cy + direction * 2.0f),
                            new PointF(sortX + 3.2f, cy - direction * 1.6f)
                        });
                    }
                }
            }
            finally
            {
                args.Graphics.SmoothingMode = prev;
            }
            args.Handled = true;
        }

        private void OpenHeaderFilter(object sender, DataGridViewCellMouseEventArgs args)
        {
            if (args.Button != MouseButtons.Left || args.RowIndex != -1 || args.ColumnIndex < 0) return;
            var column = args.ColumnIndex;
            var header = grid.GetCellDisplayRectangle(column, -1, false);
            var button = FilterButton(header);
            if (args.X <= 3 || args.X >= header.Width - 4) return;
            if (!button.Contains(new Point(header.Left + args.X, header.Top + args.Y)))
            {
                sortOrder = sortColumn != column || sortOrder == SortOrder.None ? SortOrder.Ascending
                    : sortOrder == SortOrder.Ascending ? SortOrder.Descending : SortOrder.None;
                sortColumn = column;
                ApplyFilters();
                return;
            }
            filterPopup?.Close();

            var style = grid.Columns[column].DefaultCellStyle;
            var culture = (CultureInfo)style.FormatProvider;
            var values = table.Rows.Cast<DataRow>().Select(row => row[column]).Distinct()
                .Select(value => new FilterValue(value, style.Format, culture))
                .OrderBy(value => value.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
            filters.TryGetValue(column, out var previous);
            var selected = previous == null ? new HashSet<object>(values.Select(value => value.Value)) : new HashSet<object>(previous);
            conditions.TryGetValue(column, out var currentCondition);

            var dark = AppTheme.IsDark;
            var titleLabel = new Label
            {
                Text = grid.Columns[column].HeaderText,
                Dock = DockStyle.Top,
                Height = 22,
                AutoEllipsis = true,
                Font = new Font(Font, FontStyle.Bold)
            };

            var numeric = IsNumeric(table.Columns[column]);
            var type = GetResultType(table.Columns[column]);
            var dateColumn = IsDate(type);

            var mode = new ModernDropdown { Dock = DockStyle.Top, Height = AppTheme.InputHeight };
            var modeItems = new List<string> { "Basic" };
            if (numeric || dateColumn || type == typeof(string)) modeItems.Add("Advanced");
            mode.SetItems(modeItems, 0);
            mode.Visible = modeItems.Count > 1;

            var search = new ModernSearchBox("Search values...") { Dock = DockStyle.Top, Height = AppTheme.InputHeight };
            var all = new CheckBox { Text = "(Select all)", AutoSize = true, AutoCheck = false, ThreeState = true };
            var countLabel = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight };
            var selectBar = new Panel { Dock = DockStyle.Top, Height = 26 };
            selectBar.Controls.Add(all);
            selectBar.Controls.Add(countLabel);
            void LayoutSelectBar()
            {
                all.Location = new Point(2, (selectBar.Height - all.PreferredSize.Height) / 2);
                var cs = countLabel.PreferredSize;
                countLabel.Location = new Point(Math.Max(all.Right + 6, selectBar.Width - cs.Width - 2), (selectBar.Height - cs.Height) / 2);
            }
            selectBar.Resize += (s, e) => LayoutSelectBar();

            var listFrame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
            listFrame.Paint += (s, e) =>
            {
                using (var pen = new Pen(AppTheme.ControlBorderColor))
                    e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, listFrame.Width - 1), Math.Max(0, listFrame.Height - 1));
            };
            var list = new CheckedListBox
            {
                Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false,
                BorderStyle = BorderStyle.None, AccessibleName = "Filter values"
            };
            list.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(list);
            listFrame.Controls.Add(list);

            var basic = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0) };
            basic.Controls.Add(listFrame);
            basic.Controls.Add(selectBar);
            basic.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 4 });
            basic.Controls.Add(search);

            var operation = new ModernDropdown { Dock = DockStyle.Top, Height = AppTheme.InputHeight };
            if (dateColumn)
                operation.SetItems(new[] { "On", "Before", "After", "On or before", "On or after", "Between" }, 0);
            else if (numeric)
                operation.SetItems(new[] { "Equals", "Does not equal", "Greater than", "Greater than or equal", "Less than", "Less than or equal" }, 0);
            else
                operation.SetItems(new[] { "Contains", "Equals", "Does not contain", "Does not equal", "Starts with", "Ends with" }, 0);

            var operand = dateColumn ? null : new ModernSearchBox("Filter value...") { Dock = DockStyle.Top, Height = AppTheme.InputHeight };
            var startDate = dateColumn ? new FilterDateField(culture, style.Format, "Filter date") : null;
            var endDate = dateColumn ? new FilterDateField(culture, style.Format, "End date") : null;
            var calendar = dateColumn ? new FilterCalendar(culture) : null;
            FilterDateField calendarTarget = null;
            var validation = new Label { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 4, 0, 0) };

            var advanced = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(0, 8, 0, 0) };
            advanced.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            advanced.Controls.Add(operation);
            advanced.Controls.Add(new Panel { Height = 6, Margin = Padding.Empty });
            advanced.Controls.Add(dateColumn ? (Control)startDate : operand);
            if (endDate != null) advanced.Controls.Add(endDate);
            if (calendar != null) advanced.Controls.Add(calendar);
            advanced.Controls.Add(validation);

            var footer = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(0, 10, 0, 0) };
            var apply = new ModernButton("Apply", primary: true);
            var cancel = new ModernButton("Cancel", primary: false);
            var clear = new ModernButton("Clear", primary: false) { Visible = previous != null || currentCondition != null, Ghost = true, IconKind = IconKind.Clear };
            footer.Controls.AddRange(new Control[] { clear, cancel, apply });
            void LayoutFooter()
            {
                var h = AppTheme.InputHeight;
                var y = footer.Height - h;
                var aw = Math.Max(68, apply.PreferredWidth());
                var cw = Math.Max(64, cancel.PreferredWidth());
                apply.SetBounds(footer.Width - aw, y, aw, h);
                cancel.SetBounds(apply.Left - 6 - cw, y, cw, h);
                if (clear.Visible)
                    clear.SetBounds(0, y, Math.Max(56, clear.PreferredWidth()), h);
            }
            footer.Resize += (s, e) => LayoutFooter();

            var bodyContainer = new Panel { Dock = DockStyle.Fill };
            bodyContainer.Controls.Add(basic);
            bodyContainer.Controls.Add(advanced);

            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
            panel.Controls.Add(bodyContainer);
            panel.Controls.Add(mode);
            panel.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 4 });
            panel.Controls.Add(titleLabel);
            panel.Controls.Add(footer);

            var popup = new Form
            {
                Text = "Filter " + grid.Columns[column].HeaderText,
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                ShowInTaskbar = false,
                ClientSize = new Size(300, 326),
                MinimizeBox = false,
                MaximizeBox = false,
                AutoScaleMode = AutoScaleMode.Dpi,
                KeyPreview = true
            };
            filterPopup = popup;
            popup.Controls.Add(panel);
            popup.Deactivate += (s, e) =>
            {
                if (mode.IsPopupOpen || operation.IsPopupOpen) return;
                popup.Close();
            };
            popup.Paint += (s, e) =>
            {
                using (var pen = new Pen(AppTheme.ControlBorderColor))
                    e.Graphics.DrawRectangle(pen, 0, 0, popup.ClientSize.Width - 1, popup.ClientSize.Height - 1);
            };
            popup.Padding = new Padding(1);
            popup.FormClosed += (s, e) =>
            {
                titleLabel.Font.Dispose();
                if (ReferenceEquals(filterPopup, popup)) filterPopup = null;
            };
            cancel.Click += (s, e) => popup.Close();
            popup.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    popup.Close();
                    e.Handled = true;
                }
            };

            var position = grid.PointToScreen(new Point(button.Left, header.Bottom + 2));
            var area = Screen.FromControl(grid).WorkingArea;
            void PositionPopup()
            {
                popup.Location = new Point(
                    Math.Max(area.Left, Math.Min(position.X, area.Right - popup.Width)),
                    Math.Max(area.Top, Math.Min(position.Y, area.Bottom - popup.Height)));
            }

            bool refreshing = false;
            bool basicChanged = false;
            void UpdateSelectAll()
            {
                var checkedCount = list.Items.Cast<FilterValue>().Count(value => selected.Contains(value.Value));
                all.Enabled = list.Items.Count != 0;
                all.CheckState = checkedCount == 0 ? CheckState.Unchecked
                    : checkedCount == list.Items.Count ? CheckState.Checked : CheckState.Indeterminate;
                countLabel.Text = $"{selected.Count:N0} / {values.Length:N0}";
                LayoutSelectBar();
            }

            void RefreshValues()
            {
                refreshing = true;
                list.BeginUpdate();
                list.Items.Clear();
                var text = (search.Text ?? string.Empty).Trim();
                var terms = string.IsNullOrEmpty(text)
                    ? Array.Empty<string>()
                    : PivotView.FuzzySearchTerms.Matches(text).Cast<Match>().Select(m => m.Value).ToArray();
                var matches = terms.Length == 0
                    ? values
                    : values.Where(v => PivotView.MatchesFuzzyInOrder(v.Label, terms, culture.CompareInfo));
                foreach (var value in matches)
                    list.Items.Add(value, selected.Contains(value.Value));
                list.EndUpdate();
                refreshing = false;
                UpdateSelectAll();
            }

            list.ItemCheck += (s, e) =>
            {
                if (refreshing) return;
                var value = ((FilterValue)list.Items[e.Index]).Value;
                if (e.NewValue == CheckState.Checked) selected.Add(value);
                else selected.Remove(value);
                basicChanged = true;
                UpdateSelectAll();
            };
            all.Click += (s, e) =>
            {
                var matching = list.Items.Cast<FilterValue>().Select(value => value.Value);
                if (all.CheckState == CheckState.Checked) selected.ExceptWith(matching);
                else selected.UnionWith(matching);
                basicChanged = true;
                RefreshValues();
            };
            search.TextChanged += (s, e) => RefreshValues();
            if (currentCondition != null)
            {
                operation.SelectItem(currentCondition.Operation);
                if (dateColumn)
                {
                    startDate.Input.Text = currentCondition.Text;
                    endDate.Input.Text = currentCondition.UpperText;
                }
                else operand.Text = currentCondition.Text;
            }
            void SetFilterLayout()
            {
                var isBasic = mode.SelectedIndex == 0;
                basic.Visible = isBasic;
                advanced.Visible = !isBasic;
                var between = dateColumn && operation.SelectedText == "Between";
                if (endDate != null) endDate.Visible = between;
                if (calendar != null) calendar.Visible = !isBasic && calendarTarget != null;
                var height = (int)Math.Round((isBasic ? 326 : between ? 228 : 196) * popup.DeviceDpi / 96.0);
                if (!isBasic && calendarTarget != null)
                    height += calendar.Height + calendar.Margin.Vertical - (int)Math.Round(10 * popup.DeviceDpi / 96.0);
                popup.ClientSize = new Size(popup.ClientSize.Width, height);
                LayoutFooter();
                PositionPopup();
                validation.Text = "";
            }
            void ToggleCalendar(FilterDateField field)
            {
                calendarTarget = calendarTarget == field ? null : field;
                if (calendarTarget != null)
                    calendar.ShowDate(field.TryRead(out var value) ? value : (DateTime?)null);
                SetFilterLayout();
            }
            if (dateColumn)
            {
                startDate.CalendarButton.Click += (s, e) => ToggleCalendar(startDate);
                endDate.CalendarButton.Click += (s, e) => ToggleCalendar(endDate);
                calendar.DateChosen += date =>
                {
                    var field = calendarTarget;
                    if (field == null) return;
                    if (date.HasValue) field.SetDate(date.Value);
                    else field.Input.Clear();
                    calendarTarget = null;
                    SetFilterLayout();
                    field.Input.Focus();
                };
            }
            mode.SelectedIndexChanged += (s, e) =>
            {
                calendarTarget = null;
                SetFilterLayout();
                if (popup.Visible)
                {
                    if (mode.SelectedIndex == 0) search.Input.Focus();
                    else operation.Focus();
                }
            };
            operation.SelectedIndexChanged += (s, e) =>
            {
                calendarTarget = null;
                SetFilterLayout();
            };
            if (currentCondition != null && mode.ItemCount > 1) mode.SelectedIndex = 1;
            else mode.SelectedIndex = 0;

            clear.Click += (s, e) =>
            {
                filters.Remove(column);
                conditions.Remove(column);
                ApplyFilters();
                popup.Close();
            };
            void CommitApply()
            {
                if (mode.SelectedIndex == 0)
                {
                    if (currentCondition != null && !basicChanged)
                    {
                        popup.Close();
                        return;
                    }
                    conditions.Remove(column);
                    if (selected.Count == values.Length) filters.Remove(column);
                    else filters[column] = selected;
                }
                else
                {
                    var filterText = dateColumn ? startDate.Input.Text : operand.Text;
                    var between = dateColumn && operation.SelectedText == "Between";
                    var hasValue = dateColumn ? startDate.HasInput || (between && endDate.HasInput) : filterText.Length > 0;
                    decimal number = 0;
                    if (numeric && hasValue && !decimal.TryParse(filterText, NumberStyles.Number | NumberStyles.AllowExponent, culture, out number))
                    {
                        validation.Text = "Enter a valid number.";
                        operand.Input.Focus();
                        return;
                    }
                    DateTime? date = null;
                    DateTime? upperDate = null;
                    if (dateColumn && hasValue)
                    {
                        if (!startDate.TryRead(out var parsedDate))
                        {
                            calendarTarget = null;
                            SetFilterLayout();
                            validation.Text = "Enter a valid date.";
                            startDate.Input.Focus();
                            return;
                        }
                        date = parsedDate.Date;
                        if (between)
                        {
                            if (!endDate.TryRead(out var parsedUpperDate) || parsedUpperDate.Date < date)
                            {
                                calendarTarget = null;
                                SetFilterLayout();
                                validation.Text = "Enter an end date on or after the start date.";
                                endDate.Input.Focus();
                                return;
                            }
                            upperDate = parsedUpperDate.Date;
                        }
                    }
                    filters.Remove(column);
                    if (!hasValue) conditions.Remove(column);
                    else conditions[column] = new ColumnCondition(operation.SelectedText, filterText, numeric, number, culture,
                        date, upperDate, between ? endDate.Input.Text : "");
                }
                ApplyFilters();
                popup.Close();
            }
            apply.Click += (s, e) => CommitApply();
            if (operand != null)
            {
                operand.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { CommitApply(); e.Handled = true; e.SuppressKeyPress = true; }
                };
            }

            RefreshValues();
            AppTheme.Apply(popup);
            popup.BackColor = AppTheme.ElevatedBackColor;
            panel.BackColor = popup.BackColor;
            bodyContainer.BackColor = popup.BackColor;
            basic.BackColor = popup.BackColor;
            advanced.BackColor = popup.BackColor;
            footer.BackColor = popup.BackColor;
            selectBar.BackColor = popup.BackColor;
            titleLabel.BackColor = popup.BackColor;
            titleLabel.ForeColor = AppTheme.TextPrimaryColor;
            all.BackColor = popup.BackColor;
            AppTheme.ApplyCheckBoxTheme(all);
            countLabel.BackColor = popup.BackColor;
            countLabel.ForeColor = AppTheme.TextMutedColor;
            listFrame.BackColor = AppTheme.InputBackColor;
            list.BackColor = listFrame.BackColor;
            list.ForeColor = AppTheme.TextPrimaryColor;
            AppTheme.ApplyScrollBarTheme(list);
            mode.ApplyTheme();
            operation.ApplyTheme();
            search.ApplyTheme();
            operand?.ApplyTheme();
            apply.ApplyTheme();
            cancel.ApplyTheme();
            clear.ApplyTheme();
            calendar?.ApplyPalette();
            validation.ForeColor = AppTheme.ErrorTextColor;
            SetFilterLayout();
            // Let the grid finish handling the mouse press before activating the filter.
            BeginInvoke((MethodInvoker)(() =>
            {
                if (popup.IsDisposed || IsDisposed) return;
                popup.Show(FindForm());
                if (mode.SelectedIndex == 0) search.Input.Focus();
                else if (dateColumn) startDate.Input.Focus();
                else operand.Input.Focus();
            }));
        }

        private void Export()
        {
            if (table == null) return;
            using (var dialog = new SaveFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", FileName = "DAX Results.xlsx" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    DaxQueryWorkbook.Save(dialog.FileName, table.Columns, visibleRows, executedQuery);
                }
                catch (Exception error)
                {
                    AppMessageBox.Show(this, error.Message, "Excel export failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private sealed class FilterValue
        {
            public object Value { get; }
            public string Label { get; }

            public FilterValue(object value, string format, CultureInfo culture)
            {
                Value = value;
                if (value == DBNull.Value || value is string text && text.Length == 0)
                    Label = "(Blank)";
                else if (IsDate(value.GetType()) && value is IFormattable date)
                {
                    try { Label = date.ToString(format, culture); }
                    catch (FormatException) { Label = date.ToString(null, culture); }
                }
                else Label = Convert.ToString(value);
            }

            public override string ToString() => Label;
        }

        private static bool IsNumeric(DataColumn column)
        {
            if (IsNumeric(column.DataType)) return true;
            if (column.DataType != typeof(object)) return false;

            // XMLA can declare a result as Object while returning boxed numeric values.
            var values = column.Table.Rows.Cast<DataRow>().Select(row => row[column])
                .Where(value => value != DBNull.Value);
            bool hasValue = false;
            foreach (var value in values)
            {
                if (!IsNumeric(value.GetType())) return false;
                hasValue = true;
            }
            return hasValue;
        }

        private static Type GetResultType(DataColumn column)
        {
            if (column.DataType != typeof(object)) return column.DataType;

            // Some XMLA results declare Object even when every nonblank value has the same type.
            Type type = null;
            foreach (DataRow row in column.Table.Rows)
            {
                if (row.IsNull(column)) continue;
                var valueType = row[column].GetType();
                if (type != null && type != valueType) return typeof(object);
                type = valueType;
            }
            return type ?? typeof(object);
        }

        private static bool IsDate(Type type) => type == typeof(DateTime) || type == typeof(DateTimeOffset);

        private static ColumnTypeKind GetTypeKind(Type type)
        {
            if (IsDate(type)) return ColumnTypeKind.Date;
            if (type == typeof(TimeSpan)) return ColumnTypeKind.Duration;
            if (type == typeof(bool)) return ColumnTypeKind.Boolean;
            if (type == typeof(string) || type == typeof(char)) return ColumnTypeKind.Text;
            if (type == typeof(decimal) || type == typeof(double) || type == typeof(float)) return ColumnTypeKind.Decimal;
            if (IsNumeric(type)) return ColumnTypeKind.WholeNumber;
            if (type == typeof(Guid)) return ColumnTypeKind.Guid;
            if (type == typeof(byte[])) return ColumnTypeKind.Binary;
            return ColumnTypeKind.Unknown;
        }

        private static string GetTypeName(Type type)
        {
            if (type == typeof(DateTime)) return "Date/time";
            if (type == typeof(DateTimeOffset)) return "Date/time with offset";
            if (type == typeof(TimeSpan)) return "Duration";
            if (type == typeof(string)) return "Text";
            if (type == typeof(bool)) return "Boolean";
            if (type == typeof(byte[])) return "Binary";
            return type.Name;
        }

        private static bool IsNumeric(Type type)
        {
            return type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) ||
                type == typeof(ushort) || type == typeof(int) || type == typeof(uint) ||
                type == typeof(long) || type == typeof(ulong) || type == typeof(float) ||
                type == typeof(double) || type == typeof(decimal);
        }

        internal sealed class FilterDateField : Panel
        {
            private readonly CultureInfo culture;
            private readonly string pattern;
            public readonly MaskedTextBox Input;
            public readonly Button CalendarButton;

            public FilterDateField(CultureInfo culture, string displayFormat, string label)
            {
                this.culture = culture;
                pattern = DateInputPattern(displayFormat, culture);
                var mask = "";
                if (Regex.IsMatch(pattern, @"\A[dMy./ -]+\z") &&
                    !pattern.Contains("ddd") && !pattern.Contains("MMM"))
                {
                    // A mask requires a fixed number of digits for the day and month.
                    pattern = Regex.Replace(pattern, @"d+|M+|y+", token =>
                        token.Value[0] == 'y' ? token.Value.Length == 2 ? "yy" : "yyyy" : new string(token.Value[0], 2));
                    mask = string.Concat(pattern.Select(character => char.IsLetter(character) ? "0"
                        : character == '/' ? string.Concat(culture.DateTimeFormat.DateSeparator.Select(separator => "\\" + separator))
                        : "\\" + character));
                }

                Dock = DockStyle.Fill;
                Height = AppTheme.InputHeight;
                Input = new MaskedTextBox
                {
                    Mask = mask, Culture = culture, TextMaskFormat = MaskFormat.IncludeLiterals,
                    Dock = DockStyle.Fill, AccessibleName = $"{label} ({pattern})"
                };
                if (mask.Length == 0) Input.SetCueBanner(DateTime.Today.ToString(pattern, culture), showWhileFocused: true);
                CalendarButton = new CalendarPickerButton
                {
                    Dock = DockStyle.Right, Width = AppTheme.InputHeight, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                    Cursor = Cursors.Hand, AccessibleName = $"Choose {label.ToLowerInvariant()} from the calendar"
                };
                CalendarButton.FlatAppearance.BorderColor = AppTheme.ControlBorderColor;
                CalendarButton.Paint += PaintCalendarIcon;
                Controls.Add(Input);
                Controls.Add(CalendarButton);
            }

            private sealed class CalendarPickerButton : Button
            {
                protected override bool ShowFocusCues => false;
            }

            private static string DateInputPattern(string format, CultureInfo culture)
            {
                switch (format)
                {
                    case "D":
                    case "f":
                    case "F": return culture.DateTimeFormat.LongDatePattern;
                    case "s":
                    case "o":
                    case "O":
                    case "u": return "yyyy-MM-dd";
                }

                if (format.Length > 1)
                {
                    var tokens = DateFormatTokens.Matches(format).Cast<Match>().ToArray();
                    var dateTokens = tokens.Where(token => "dMy".Contains(token.Value[0])).ToArray();
                    if (dateTokens.Any(token => token.Value == "d" || token.Value == "dd") &&
                        dateTokens.Any(token => token.Value[0] == 'M') &&
                        dateTokens.Any(token => token.Value[0] == 'y'))
                    {
                        var start = dateTokens[0].Index;
                        var last = dateTokens[dateTokens.Length - 1];
                        var date = format.Substring(start, last.Index + last.Length - start);
                        if (!tokens.Any(token => token.Index >= start && token.Index <= last.Index &&
                            "HhmstfFKz".Contains(token.Value[0])))
                            return date;
                    }
                }
                return culture.DateTimeFormat.ShortDatePattern;
            }

            public bool HasInput => Input.Mask.Length == 0 ? !string.IsNullOrWhiteSpace(Input.Text)
                : Input.MaskedTextProvider.AssignedEditPositionCount > 0;

            public bool TryRead(out DateTime date)
            {
                date = default;
                return (Input.Mask.Length == 0 || Input.MaskCompleted) &&
                    DateTime.TryParseExact(Input.Text, pattern, culture, DateTimeStyles.AllowWhiteSpaces, out date);
            }

            public void SetDate(DateTime date) => Input.Text = date.ToString(pattern, culture);

            private void PaintCalendarIcon(object sender, PaintEventArgs args)
            {
                var scale = CalendarButton.DeviceDpi / 96.0;
                var size = (int)Math.Round(12 * scale);
                var x = (CalendarButton.Width - size) / 2;
                var y = (CalendarButton.Height - size) / 2;
                var line = Math.Max(1, size / 4);
                using (var pen = new Pen(CalendarButton.ForeColor))
                {
                    args.Graphics.DrawRectangle(pen, x, y + 1, size, size - 1);
                    args.Graphics.DrawLine(pen, x, y + line + 1, x + size, y + line + 1);
                    args.Graphics.DrawLine(pen, x + line, y - 1, x + line, y + 2);
                    args.Graphics.DrawLine(pen, x + size - line, y - 1, x + size - line, y + 2);
                }
            }
        }

        private sealed class ColumnCondition
        {
            public string Operation { get; }
            public string Text { get; }
            public string UpperText { get; }
            private readonly bool numeric;
            private readonly decimal number;
            private readonly CultureInfo culture;
            private readonly DateTime? date;
            private readonly DateTime? upperDate;

            public ColumnCondition(string operation, string text, bool numeric, decimal number, CultureInfo culture,
                DateTime? date, DateTime? upperDate, string upperText)
            {
                Operation = operation;
                Text = text;
                UpperText = upperText;
                this.numeric = numeric;
                this.number = number;
                this.culture = culture;
                this.date = date;
                this.upperDate = upperDate;
            }

            public bool Matches(object value)
            {
                if (value == DBNull.Value) return false;
                if (date.HasValue)
                {
                    DateTime day;
                    if (value is DateTime timestamp) day = timestamp.Date;
                    else if (value is DateTimeOffset withOffset) day = withOffset.Date;
                    else return false;

                    switch (Operation)
                    {
                        case "On": return day == date.Value;
                        case "Before": return day < date.Value;
                        case "After": return day > date.Value;
                        case "On or before": return day <= date.Value;
                        case "On or after": return day >= date.Value;
                        case "Between": return day >= date.Value && day <= upperDate.Value;
                        default: return false;
                    }
                }
                if (numeric)
                {
                    if (!decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out var actual)) return false;
                    var comparison = actual.CompareTo(number);
                    switch (Operation)
                    {
                        case "Equals": return comparison == 0;
                        case "Does not equal": return comparison != 0;
                        case "Greater than": return comparison > 0;
                        case "Greater than or equal": return comparison >= 0;
                        case "Less than": return comparison < 0;
                        case "Less than or equal": return comparison <= 0;
                        default: return false;
                    }
                }
                var text = Convert.ToString(value, culture);
                var compare = culture.CompareInfo;
                const CompareOptions options = CompareOptions.IgnoreCase;
                switch (Operation)
                {
                    case "Contains": return compare.IndexOf(text, Text, options) >= 0;
                    case "Does not contain": return compare.IndexOf(text, Text, options) < 0;
                    case "Equals": return compare.Compare(text, Text, options) == 0;
                    case "Does not equal": return compare.Compare(text, Text, options) != 0;
                    case "Starts with": return compare.IsPrefix(text, Text, options);
                    case "Ends with": return compare.IsSuffix(text, Text, options);
                    default: return false;
                }
            }
        }
    }
}
