using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;
using TabularEditor.TOMWrapper.Utils;
using TabularEditor.TextServices;
using TabularEditor.UI.Extensions;

namespace TabularEditor.UI
{
    internal sealed class PivotView : UserControl
    {
        private const int GroupLimit = 10000;
        private const int ColumnLimit = 250;
        private readonly Func<TabularModelHandler> getHandler;
        private readonly FieldShelf rows = new FieldShelf("Rows", "Add row...", axis: true);
        private readonly FieldShelf columns = new FieldShelf("Columns", "Add column...", axis: true);
        private readonly FieldShelf filters = new FieldShelf("Filters", "Add filter...", isFilter: true);
        private readonly FieldShelf measures = new FieldShelf("Measures", "Add measure...");
        private readonly TableLayoutPanel shelves = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 188,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(10, 10, 10, 8),
            Margin = Padding.Empty
        };
        private readonly Panel commandBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 42,
            Padding = new Padding(14, 0, 14, 0)
        };
        private readonly MatrixGrid grid = new MatrixGrid
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            VirtualMode = true,
            RowHeadersVisible = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            AllowUserToOrderColumns = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.Single,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
            SelectionMode = DataGridViewSelectionMode.CellSelect,
            EnableHeadersVisualStyles = false
        };
        private readonly PivotActionButton run = new PivotActionButton("Calculate", primary: true);
        private readonly PivotActionButton cancel = new PivotActionButton("Cancel", primary: false) { Enabled = false };
        private readonly PivotActionButton clearAll = new PivotActionButton("Clear", primary: false);
        private readonly CheckBox useLocalMeasures = new CheckBox
        {
            Text = "Use local measure expressions",
            AutoSize = true,
            AccessibleDescription = "Use measure edits applied in Tabular Editor for this query. Clear to use measures saved on the server."
        };
        private readonly Label status = new Label
        {
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        private readonly ToolTip toolTip = new ToolTip();
        private readonly List<Dictionary<int, object>> matrix = new List<Dictionary<int, object>>();
        private CancellationTokenSource execution;
        private Task cancellation;
        private int modelVersion;

        public PivotView(Func<TabularModelHandler> getHandler)
        {
            this.getHandler = getHandler;
            Dock = DockStyle.Fill;
            DoubleBuffered = true;

            foreach (var shelf in new[] { rows, columns, filters, measures })
            {
                shelves.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
                shelves.Controls.Add(shelf);
                shelf.PickerOpening += RefreshFields;
                shelf.Changed += OnShelfChanged;
            }
            shelves.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            filters.EditFilter = EditFilter;

            toolTip.SetToolTip(run, "Calculate pivot table (F5)");
            toolTip.SetToolTip(cancel, "Cancel running query");
            toolTip.SetToolTip(clearAll, "Clear all fields and results");

            commandBar.Paint += PaintCommandBar;
            commandBar.Resize += (s, e) => LayoutCommandBar();
            commandBar.Controls.AddRange(new Control[] { run, cancel, clearAll, useLocalMeasures, status });

            Controls.Add(grid);
            Controls.Add(commandBar);
            Controls.Add(shelves);

            run.Click += async (sender, args) => await ExecuteAsync();
            cancel.Click += (sender, args) => CancelExecution();
            clearAll.Click += (sender, args) => ClearAllShelves();
            useLocalMeasures.CheckedChanged += (sender, args) => ClearResults();
            grid.CellValueNeeded += (sender, args) =>
            {
                if (args.RowIndex >= 0 && args.RowIndex < matrix.Count &&
                    matrix[args.RowIndex].TryGetValue(args.ColumnIndex, out var value))
                    args.Value = value;
            };
            Disposed += (sender, args) =>
            {
                CancelExecution();
                toolTip.Dispose();
            };

            LayoutCommandBar();
            ApplyTheme();
            ClearResults();
            UpdateButtons();
        }

        private void PaintCommandBar(object sender, PaintEventArgs e)
        {
            using (var pen = new Pen(AppTheme.DividerColor))
            {
                e.Graphics.DrawLine(pen, 0, 0, commandBar.Width, 0);
                e.Graphics.DrawLine(pen, 0, commandBar.Height - 1, commandBar.Width, commandBar.Height - 1);
            }
        }

        private void LayoutCommandBar()
        {
            var scale = DeviceDpi / 96.0;
            var btnH = Math.Max(26, (int)Math.Round(28 * scale));
            var y = (commandBar.Height - btnH) / 2;
            var x = commandBar.Padding.Left;
            var gap = Math.Max(6, (int)Math.Round(8 * scale));

            run.SetBounds(x, y, Math.Max(84, (int)Math.Round(90 * scale)), btnH);
            x = run.Right + gap;

            cancel.SetBounds(x, y, Math.Max(68, (int)Math.Round(74 * scale)), btnH);
            x = cancel.Right + gap;

            clearAll.SetBounds(x, y, Math.Max(62, (int)Math.Round(66 * scale)), btnH);
            x = clearAll.Right + gap * 2;

            var cbSize = useLocalMeasures.PreferredSize;
            useLocalMeasures.SetBounds(x, (commandBar.Height - cbSize.Height) / 2, cbSize.Width, cbSize.Height);
            x = useLocalMeasures.Right + gap * 2;

            var statusSize = status.PreferredSize;
            status.Location = new Point(x, (commandBar.Height - statusSize.Height) / 2);
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            shelves.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            commandBar.BackColor = dark ? AppTheme.PaneHeaderBackColor : AppTheme.LightSurface;
            useLocalMeasures.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
            useLocalMeasures.BackColor = commandBar.BackColor;
            status.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            status.BackColor = commandBar.BackColor;

            foreach (var shelf in new[] { rows, columns, filters, measures })
                shelf.ApplyTheme();

            run.ApplyTheme();
            cancel.ApplyTheme();
            clearAll.ApplyTheme();
            grid.ApplyTheme();
            AppTheme.ApplyToolTip(toolTip);
            commandBar.Invalidate();
            Invalidate(true);
        }

        private void OnShelfChanged()
        {
            ClearResults();
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            var running = execution != null;
            var hasAny = rows.Fields.Length > 0 || columns.Fields.Length > 0 ||
                filters.Fields.Length > 0 || measures.Fields.Length > 0;
            run.Enabled = !running;
            cancel.Enabled = running;
            clearAll.Enabled = !running && hasAny;
        }

        private void ClearAllShelves()
        {
            foreach (var shelf in new[] { rows, columns, filters, measures }) shelf.Reset();
            ClearResults();
            UpdateButtons();
        }

        public void ResetModel()
        {
            modelVersion++;
            CancelExecution();
            foreach (var shelf in new[] { rows, columns, filters, measures }) shelf.Reset();
            ClearResults();
            UpdateButtons();
        }

        private void RefreshFields(FieldShelf shelf)
        {
            var model = getHandler()?.Model;
            if (model == null)
            {
                shelf.SetChoices(Enumerable.Empty<Field>());
                return;
            }

            var axes = rows.Fields.Concat(columns.Fields).Select(field => field.Object);
            IEnumerable<Field> choices;
            if (shelf == measures)
            {
                choices = model.AllMeasures.Where(measure => !measure.IsHidden)
                    .Select(measure => new Field(measure, measure.Table.DaxTableName + measure.DaxObjectName))
                    .Concat(model.AllColumns.Where(column => !column.IsHidden && ParameterReference(column) != null)
                        .Select(column => new Field(column, $"{column.DaxObjectFullName} (Field parameter)")));
            }
            else
                choices = model.AllColumns.Where(column => !column.IsHidden)
                    .Where(column => shelf == filters || !axes.Contains(column))
                    .Select(column => new Field(column, column.DaxObjectFullName));
            shelf.SetChoices(choices.OrderBy(field => field.Label, StringComparer.CurrentCultureIgnoreCase));
        }

        private void ClearResults()
        {
            grid.RowCount = 0;
            grid.Columns.Clear();
            grid.SetColumnLevels(Array.Empty<string>(), 0);
            matrix.Clear();
            status.Text = getHandler()?.IsConnected == true
                ? "Add measures and click Calculate (F5)."
                : "Connect to a semantic model to calculate the pivot table.";
            LayoutCommandBar();
        }

        public async Task ExecuteAsync()
        {
            if (execution != null) return;
            var handler = getHandler();
            ClearResults();
            if (handler?.IsConnected != true || measures.Fields.Length == 0) return;

            var rowFields = rows.Fields;
            var columnFields = columns.Fields;
            var valueFields = measures.Fields;
            var filterFields = filters.Fields;
            var axes = rowFields.Concat(columnFields).ToArray();
            var fields = axes.Concat(valueFields).Concat(filterFields);
            if (fields.Any(field => field.Object.IsRemoved))
            {
                status.Text = "Remove fields that are no longer in the model.";
                LayoutCommandBar();
                return;
            }

            var version = modelVersion;
            var previewLocal = useLocalMeasures.Checked;
            var tokenSource = execution = new CancellationTokenSource();
            shelves.Enabled = useLocalMeasures.Enabled = false;
            UpdateButtons();
            status.Text = "Calculating…";
            LayoutCommandBar();
            try
            {
                var catalog = handler.Database.Name;
                var connectionString = handler.GetQueryConnectionString(catalog);
                var tokenProvider = handler.AccessTokenProvider;
                if (valueFields.Any(field => field.Object is Column))
                {
                    valueFields = await ResolveMeasuresAsync(handler.Model, connectionString, valueFields, filterFields, tokenSource.Token, tokenProvider);
                    if (!CanShowResult(handler, version) || cancellation != null) return;
                    if (valueFields.Length == 0)
                    {
                        status.Text = "The selected field parameters contain no matching measures.";
                        LayoutCommandBar();
                        return;
                    }
                }
                var rowGroups = GroupingColumns(rowFields.Select(field => (Column)field.Object));
                var columnLevels = columnFields.Select((field, index) =>
                    GroupingColumns(columnFields.Take(index + 1).Select(item => (Column)item.Object))).ToArray();
                var columnGroups = columnLevels.LastOrDefault() ?? Array.Empty<Column>();
                var columnOrder = AxisOrder(columnFields).Concat(columnGroups).Distinct().ToArray();
                var axisOrder = AxisOrder(rowFields).Concat(rowGroups).Concat(columnOrder).Distinct().ToArray();
                var groups = axes.Select(field => (Column)field.Object).Concat(rowGroups).Concat(columnGroups)
                    .Concat(GroupingColumns(axisOrder)).Distinct().ToArray();
                var display = axes.Concat(valueFields).Select(field => DisplayExpression(field, previewLocal)).ToArray();
                var query = BuildQuery(groups, axisOrder, valueFields, filterFields, display);
                if (previewLocal) query = DefineLocalMeasures(valueFields, query);
                using (var data = await Task.Run(() => Database.ExecuteDax(connectionString, query, tokenSource.Token, tokenProvider)))
                {
                    if (CanShowResult(handler, version) && cancellation == null)
                        ShowMatrix(data.Tables[0], rowFields, columnFields, valueFields, groups.Length,
                            rowGroups.Select(column => Array.IndexOf(groups, column)).ToArray(),
                            columnLevels.Select(level => level.Select(column => Array.IndexOf(groups, column)).ToArray()).ToArray(),
                            columnOrder.Select(column => Array.IndexOf(groups, column)).ToArray(),
                            display, handler.Model.Culture);
                }
            }
            catch (Exception error)
            {
                if (CanShowResult(handler, version) && cancellation == null)
                {
                    status.Text = "Calculation failed.";
                    LayoutCommandBar();
                    AppMessageBox.Show(this, error.GetBaseException().Message, "Pivot table",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (cancellation != null)
                {
                    try
                    {
                        await cancellation;
                        if (CanShowResult(handler, version)) status.Text = "Calculation canceled.";
                    }
                    catch (Exception error)
                    {
                        if (CanShowResult(handler, version)) status.Text = error.GetBaseException().Message;
                    }
                }
                cancellation = null;
                execution = null;
                tokenSource.Dispose();
                if (!IsDisposed && !Disposing)
                {
                    shelves.Enabled = useLocalMeasures.Enabled = true;
                    UpdateButtons();
                    LayoutCommandBar();
                }
            }
        }

        private bool CanShowResult(TabularModelHandler handler, int version) =>
            !IsDisposed && !Disposing && modelVersion == version && ReferenceEquals(handler, getHandler());

        private void CancelExecution()
        {
            if (execution == null || cancellation != null) return;
            var tokenSource = execution;
            cancellation = Task.Run(() => tokenSource.Cancel());
            if (IsDisposed || Disposing) return;
            cancel.Enabled = false;
            status.Text = "Canceling…";
            LayoutCommandBar();
        }

        private static string DefineLocalMeasures(Field[] fields, string query)
        {
            var selected = new HashSet<Measure>(fields.Select(field => (Measure)field.Object));
            var definitions = new List<Measure>(selected);
            var included = new HashSet<Measure>(selected);
            for (var index = 0; index < definitions.Count; index++)
            {
                var measure = definitions[index];
                foreach (var dependency in measure.DependsOn)
                    if (dependency.Key is Measure referenced && dependency.Value.Any(reference =>
                        reference.property == DAXProperty.Expression ||
                        (selected.Contains(measure) && reference.property == DAXProperty.FormatStringExpression)) &&
                        included.Add(referenced))
                        definitions.Add(referenced);
            }

            return "DEFINE\n" + string.Join("\n", definitions.Select(measure =>
                $"    MEASURE {measure.Table.DaxTableName}{measure.DaxObjectName} = (\n{measure.Expression}\n)")) +
                "\n" + query;
        }

        private static string DisplayExpression(Field field, bool previewLocal)
        {
            string value, format;
            if (field.Object is Column column)
            {
                var aggregate = column.GroupByColumns?.Count > 0 ? "MAX" : "SELECTEDVALUE";
                value = $"{aggregate}({column.DaxObjectFullName})";
                format = string.IsNullOrEmpty(column.FormatString) ? null : DaxString(column.FormatString);
            }
            else
            {
                var measure = (Measure)field.Object;
                value = measure.DaxObjectName;
                format = string.IsNullOrWhiteSpace(measure.FormatStringExpression)
                    ? (string.IsNullOrEmpty(measure.FormatString) ? null : DaxString(measure.FormatString))
                    : previewLocal ? LocalFormatExpression(measure)
                    : $"{measure.Table.DaxTableName}[_{measure.Name.Replace("]", "]]")} FormatString]";
            }
            return format == null ? null : $"IGNORE(IF(ISBLANK({value}), BLANK(), FORMAT({value}, {format})))";
        }

        private static string LocalFormatExpression(Measure measure)
        {
            var expression = measure.FormatStringExpression;
            var lexer = new DAXLexer(new DAXCharStream(expression, false));
            lexer.RemoveErrorListeners();
            var tokens = lexer.GetDefaultTokens().ToArray();
            var formatted = new StringBuilder(expression);
            // SELECTEDMEASURE is available in a model format string but not in the query expression.
            for (var index = tokens.Length - 3; index >= 0; index--)
                if (string.Equals(tokens[index].Text, "SELECTEDMEASURE", StringComparison.OrdinalIgnoreCase) &&
                    tokens[index + 1].Text == "(" && tokens[index + 2].Text == ")")
                    formatted.Remove(tokens[index].StartIndex, tokens[index + 2].StopIndex - tokens[index].StartIndex + 1)
                        .Insert(tokens[index].StartIndex, measure.DaxObjectName);
            return $"(\n{formatted}\n)";
        }

        internal static string DaxString(string text) => $"\"{text.Replace("\"", "\"\"")}\"";

        private PivotFilterDialog.Filter EditFilter(Column column, PivotFilterDialog.Filter previous)
        {
            var handler = getHandler();
            var loadValuesFromModel = handler?.IsConnected == true && (previous == null || previous.LoadModelValues);

            Func<CancellationToken, Task<object[]>> loadValues = null;
            if (loadValuesFromModel)
            {
                var connection = handler.GetQueryConnectionString(handler.Database.Name);
                var tokenProvider = handler.AccessTokenProvider;
                var order = AxisOrder(new[] { new Field(column, column.DaxObjectFullName) });
                var groups = GroupingColumns(new[] { column }.Concat(order));
                var names = groups.Select(group => group.DaxObjectFullName).ToArray();
                var query = LimitQuery($"SUMMARIZECOLUMNS({string.Join(", ", names)})",
                    order.Select(group => group.DaxObjectFullName).Concat(names).Distinct(), GroupLimit);
                loadValues = token => Task.Run(() =>
                {
                    using (var data = Database.ExecuteDax(connection, query, token, tokenProvider))
                    {
                        var items = data.Tables[0].Rows;
                        if (items.Count > GroupLimit)
                            throw new InvalidOperationException($"More than {GroupLimit:N0} values. Use Advanced to enter a condition.");
                        return items.Cast<DataRow>().Select(row => row[0]).Distinct().ToArray();
                    }
                }, token);
            }

            var cultureName = handler?.Model.Culture;
            var culture = string.IsNullOrEmpty(cultureName) ? CultureInfo.CurrentCulture : CultureInfo.GetCultureInfo(cultureName);
            using (var dialog = new PivotFilterDialog(column, culture, loadValues, previous))
                return dialog.ShowDialog(this) == DialogResult.OK && ReferenceEquals(handler, getHandler()) && !column.IsRemoved
                    ? dialog.Result : null;
        }

        private static Column ParameterReference(Column label) =>
            label.GroupByColumns?.FirstOrDefault(column => column.HasExtendedProperty("ParameterMetadata"));

        private static async Task<Field[]> ResolveMeasuresAsync(Model model, string connectionString,
            Field[] selected, Field[] filters, CancellationToken token, Func<(string Token, DateTimeOffset ExpiresOn)> tokenProvider)
        {
            var byReference = model.AllMeasures.ToDictionary(
                measure => measure.Table.DaxTableName + measure.DaxObjectName, StringComparer.OrdinalIgnoreCase);
            var resolved = new List<Field>();
            foreach (var field in selected)
            {
                if (!(field.Object is Column parameter))
                {
                    resolved.Add(field);
                    continue;
                }

                var reference = ParameterReference(parameter);
                if (reference == null)
                    throw new InvalidOperationException($"{parameter.Name} is no longer a field parameter.");
                var order = parameter.SortByColumn;
                var groups = GroupingColumns(new[] { parameter, reference, order }.Where(column => column != null));
                var grouping = string.Join(", ", groups.Select(column => column.DaxObjectFullName));
                var query = $"SUMMARIZECOLUMNS({grouping})";
                query = ApplyFilters(query, filters.Where(filter => ((Column)filter.Object).Table == parameter.Table));
                var ordering = groups.OrderBy(column => column == order ? 0 : 1).Select(column => column.DaxObjectFullName);
                query = LimitQuery(query, ordering, GroupLimit);
                using (var data = await Task.Run(() => Database.ExecuteDax(connectionString, query, token, tokenProvider)))
                {
                    token.ThrowIfCancellationRequested();
                    var rows = data.Tables[0].Rows;
                    if (rows.Count > GroupLimit)
                        throw new InvalidOperationException($"The field parameter {parameter.Name} has more than {GroupLimit:N0} entries. Apply a filter.");
                    foreach (DataRow row in rows)
                        if (row[1] is string name && byReference.TryGetValue(name, out var measure))
                            resolved.Add(new Field(measure, name, displayName: row[0] as string));
                }
            }
            return resolved.ToArray();
        }

        private static IEnumerable<Column> AxisOrder(IEnumerable<Field> fields)
        {
            foreach (var field in fields)
            {
                var column = (Column)field.Object;
                if (column.SortByColumn != null) yield return column.SortByColumn;
                yield return column;
            }
        }

        private static Column[] GroupingColumns(IEnumerable<Column> columns)
        {
            var groups = columns.Distinct().ToList();
            var added = new HashSet<Column>(groups);
            for (var index = 0; index < groups.Count; index++)
            {
                var related = groups[index].GroupByColumns;
                if (related == null) continue;
                foreach (var column in related)
                    if (added.Add(column)) groups.Add(column);
            }
            return groups.ToArray();
        }

        private static string BuildQuery(Column[] groups, Column[] axisOrder, Field[] measures, Field[] filters, string[] display)
        {
            var values = measures.Select((field, index) => $"\"__PivotValue{index}\", {((Measure)field.Object).DaxObjectName}");
            var formattedValues = display.Select((expression, index) =>
                expression == null ? null : $"\"__PivotDisplay{index}\", {expression}").Where(expression => expression != null);
            var groupNames = groups.Select(column => column.DaxObjectFullName);
            var query = $"SUMMARIZECOLUMNS({string.Join(",\n    ", groupNames.Concat(values).Concat(formattedValues))})";
            query = ApplyFilters(query, filters);
            return LimitQuery(query, axisOrder.Concat(groups).Distinct().Select(column => column.DaxObjectFullName), GroupLimit);
        }

        private static string ApplyFilters(string query, IEnumerable<Field> filters)
        {
            var filterExpressions = filters.Select(field =>
            {
                var filterColumn = (Column)field.Object;
                var filterGroups = string.Join(", ", GroupingColumns(new[] { filterColumn }).Select(group => group.DaxObjectFullName));
                var comparison = field.Filter.Predicate(filterColumn.DaxObjectFullName);
                return $"KEEPFILTERS(FILTER(ALL({filterGroups}), {comparison}))";
            }).ToArray();
            return filterExpressions.Length == 0 ? query : $"CALCULATETABLE({query},\n    {string.Join(",\n    ", filterExpressions)})";
        }

        private static string LimitQuery(string query, IEnumerable<string> order, int limit)
        {
            var ordering = order.ToArray();
            if (ordering.Length == 0) return $"EVALUATE\n{query}";
            var topOrder = string.Join(", ", ordering.Select(group => $"{group}, ASC"));
            var resultOrder = string.Join(", ", ordering.Select(group => $"{group} ASC"));
            return $"EVALUATE\nTOPN({limit + 1}, {query}, {topOrder})\nORDER BY {resultOrder}";
        }

        private void ShowMatrix(DataTable data, Field[] rowFields, Field[] columnFields, Field[] valueFields,
            int groupCount, int[] rowKeyColumns, int[][] columnKeyColumns, int[] columnOrder, string[] display, string modelCulture)
        {
            if (data.Rows.Count > GroupLimit)
            {
                status.Text = $"More than {GroupLimit:N0} combinations. Apply filters or remove fields.";
                LayoutCommandBar();
                return;
            }

            var rowKeys = new Dictionary<object[], int>(new AxisComparer());
            var columnKeys = new Dictionary<object[], int>(new AxisComparer());
            var headers = rowFields.Select(field => field.Object.Name).ToList();
            var columnHeaders = new Dictionary<int, MatrixHeader>();
            var columnSortKeys = new List<(int Start, object[] Key)>();
            if (columnFields.Length == 0)
                headers.AddRange(valueFields.Select(field => field.DisplayName));

            var firstMeasure = rowFields.Length + columnFields.Length;
            var nextDisplayColumn = groupCount + valueFields.Length;
            var displayColumns = display.Select((expression, index) => expression != null ? nextDisplayColumn++
                : index < firstMeasure ? index : groupCount + index - firstMeasure).ToArray();
            var culture = string.IsNullOrEmpty(modelCulture) ? CultureInfo.CurrentCulture : CultureInfo.GetCultureInfo(modelCulture);
            var lastColumnKey = columnKeyColumns.LastOrDefault() ?? Array.Empty<int>();
            var result = new List<Dictionary<int, object>>();
            foreach (DataRow record in data.Rows)
            {
                var values = record.ItemArray;
                var rowKey = rowKeyColumns.Select(index => values[index]).ToArray();
                var columnKey = lastColumnKey.Select(index => values[index]).ToArray();
                if (!rowKeys.TryGetValue(rowKey, out var rowIndex))
                {
                    rowIndex = result.Count;
                    rowKeys.Add(rowKey, rowIndex);
                    var row = new Dictionary<int, object>();
                    for (var index = 0; index < rowFields.Length; index++) row.Add(index, values[displayColumns[index]]);
                    result.Add(row);
                }
                if (!columnKeys.TryGetValue(columnKey, out var firstValueColumn))
                {
                    firstValueColumn = rowFields.Length + columnKeys.Count * valueFields.Length;
                    if (firstValueColumn + valueFields.Length > ColumnLimit)
                    {
                        status.Text = $"More than {ColumnLimit:N0} result columns. Apply filters or remove fields.";
                        LayoutCommandBar();
                        return;
                    }
                    columnKeys.Add(columnKey, firstValueColumn);
                    if (columnFields.Length > 0)
                    {
                        columnSortKeys.Add((firstValueColumn, columnOrder.Select(index => values[index]).ToArray()));
                        var labels = displayColumns.Skip(rowFields.Length).Take(columnFields.Length)
                            .Select(index => values[index] == DBNull.Value ? "(Blank)" : Convert.ToString(values[index], culture)).ToArray();
                        var keys = columnKeyColumns.Select(level => level.Select(index => values[index]).ToArray()).ToArray();
                        var header = new MatrixHeader(labels, keys);
                        foreach (var valueField in valueFields)
                        {
                            columnHeaders.Add(headers.Count, header);
                            headers.Add(valueField.DisplayName);
                        }
                    }
                }
                for (var index = 0; index < valueFields.Length; index++)
                    result[rowIndex].Add(firstValueColumn + index, values[displayColumns[firstMeasure + index]]);
            }

            if (result.Count == 0)
            {
                status.Text = "No results.";
                LayoutCommandBar();
                return;
            }
            grid.SetColumnLevels(columnFields.Select(field => field.Object.Name).ToArray(), rowFields.Length);
            for (var index = 0; index < headers.Count; index++)
            {
                columnHeaders.TryGetValue(index, out var header);
                var isValueCol = index >= rowFields.Length;
                var col = new DataGridViewTextBoxColumn
                {
                    HeaderText = headers[index],
                    Tag = header,
                    SortMode = DataGridViewColumnSortMode.NotSortable,
                    DefaultCellStyle = new DataGridViewCellStyle
                    {
                        FormatProvider = culture,
                        Alignment = isValueCol ? DataGridViewContentAlignment.MiddleRight : DataGridViewContentAlignment.MiddleLeft
                    }
                };
                col.HeaderCell.Style.Alignment = isValueCol ? DataGridViewContentAlignment.MiddleRight : DataGridViewContentAlignment.MiddleLeft;
                grid.Columns.Add(col);
            }
            // The query is ordered by the row axis first. A column group may first appear in a later row.
            var columnComparer = Comparer<object[]>.Create((left, right) => CompareSortKeys(left, right, culture));
            var displayIndex = rowFields.Length;
            foreach (var group in columnSortKeys.OrderBy(group => group.Key, columnComparer))
                for (var index = 0; index < valueFields.Length; index++)
                    grid.Columns[group.Start + index].DisplayIndex = displayIndex++;
            matrix.AddRange(result);
            grid.RowCount = matrix.Count;
            grid.FitColumns(matrix, culture);
            status.Text = $"{matrix.Count:N0} rows · {headers.Count:N0} columns";
            LayoutCommandBar();
        }

        private static int CompareSortKeys(object[] left, object[] right, CultureInfo culture)
        {
            for (var index = 0; index < left.Length; index++)
            {
                var a = left[index];
                var b = right[index];
                if (Equals(a, b)) continue;
                if (a == DBNull.Value) return -1;
                if (b == DBNull.Value) return 1;
                var result = a is string text && b is string other
                    ? culture.CompareInfo.Compare(text, other, CompareOptions.IgnoreCase)
                    : ((IComparable)a).CompareTo(b);
                if (result != 0) return result;
            }
            return 0;
        }

        private sealed class AxisComparer : IEqualityComparer<object[]>
        {
            public bool Equals(object[] left, object[] right) => StructuralComparisons.StructuralEqualityComparer.Equals(left, right);
            public int GetHashCode(object[] key) => StructuralComparisons.StructuralEqualityComparer.GetHashCode(key);
        }

        private sealed class MatrixHeader
        {
            public MatrixHeader(string[] labels, object[][] keys)
            {
                Labels = labels;
                Keys = keys;
            }

            public string[] Labels { get; }
            public object[][] Keys { get; }
        }

        private sealed class PivotActionButton : Control
        {
            private readonly bool primary;
            private bool hovered;
            private bool pressed;

            public PivotActionButton(string text, bool primary)
            {
                this.primary = primary;
                Text = text;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                Cursor = Cursors.Hand;
                TabStop = true;
            }

            public void ApplyTheme() => Invalidate();

            protected override void OnEnabledChanged(EventArgs e)
            {
                base.OnEnabledChanged(e);
                Cursor = Enabled ? Cursors.Hand : Cursors.Default;
                if (!Enabled) { hovered = false; pressed = false; }
                Invalidate();
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (Enabled) { hovered = true; Invalidate(); } }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; pressed = false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (Enabled && e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (pressed) { pressed = false; Invalidate(); } }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
                {
                    OnClick(EventArgs.Empty);
                    e.Handled = true;
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var dark = AppTheme.IsDark;
                e.Graphics.Clear(Parent?.BackColor ?? (dark ? AppTheme.PaneHeaderBackColor : AppTheme.LightSurface));

                Color fill, border, fg;
                if (primary)
                {
                    if (!Enabled)
                    {
                        fill = dark ? AppTheme.Raised : Color.FromArgb(214, 222, 232);
                        border = AppTheme.DividerColor;
                        fg = dark ? AppTheme.Muted : AppTheme.LightMuted;
                    }
                    else
                    {
                        fill = pressed
                            ? Color.FromArgb(42, 114, 188)
                            : hovered
                                ? Color.FromArgb(72, 152, 232)
                                : AppTheme.AccentColor;
                        border = fill;
                        fg = Color.White;
                    }
                }
                else
                {
                    if (!Enabled)
                    {
                        fill = dark ? AppTheme.Surface : AppTheme.LightSurface;
                        border = AppTheme.DividerColor;
                        fg = dark ? AppTheme.Muted : AppTheme.LightMuted;
                    }
                    else
                    {
                        fill = pressed
                            ? (dark ? AppTheme.Selection : AppTheme.LightSelection)
                            : hovered
                                ? (dark ? AppTheme.Raised : AppTheme.LightHover)
                                : (dark ? AppTheme.Window : SystemColors.Window);
                        border = hovered ? AppTheme.AccentColor : AppTheme.DividerColor;
                        fg = dark ? AppTheme.Text : SystemColors.ControlText;
                    }
                }

                var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(rect, 4))
                    {
                        using (var brush = new SolidBrush(fill))
                            e.Graphics.FillPath(brush, path);
                        using (var pen = new Pen(border))
                            e.Graphics.DrawPath(pen, path);
                    }
                }
                finally
                {
                    e.Graphics.SmoothingMode = prev;
                }

                using (var font = new Font(Font, primary ? FontStyle.Bold : FontStyle.Regular))
                {
                    TextRenderer.DrawText(e.Graphics, Text, font, new Rectangle(0, 0, Width, Height), fg,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                }
            }
        }

        private sealed class MatrixGrid : QueryResultGrid
        {
            private const TextFormatFlags HeaderTextFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping;
            private string[] levels = Array.Empty<string>();
            private int rowAxisCount;
            private int headerRowHeight;
            private Font headerFont;
            private int CellPadding => Math.Max(12, 16 * DeviceDpi / 96);

            public MatrixGrid()
            {
                RowTemplate.Height = Math.Max(26, Font.Height + 10);
                DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
                ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
                HandleCreated += (s, e) => ModernUi.ApplyGridScrollBarTheme(this);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) headerFont?.Dispose();
                base.Dispose(disposing);
            }

            public void ApplyTheme()
            {
                var dark = AppTheme.IsDark;
                headerFont?.Dispose();
                headerFont = new Font(Font, FontStyle.Bold);

                BackgroundColor = dark ? AppTheme.Window : SystemColors.Window;
                GridColor = dark ? Color.FromArgb(48, 54, 64) : Color.FromArgb(228, 232, 238);
                EnableHeadersVisualStyles = false;

                DefaultCellStyle.BackColor = dark ? AppTheme.Window : SystemColors.Window;
                DefaultCellStyle.ForeColor = dark ? AppTheme.Text : Color.FromArgb(28, 34, 42);
                DefaultCellStyle.SelectionBackColor = dark ? AppTheme.Selection : AppTheme.LightSelection;
                DefaultCellStyle.SelectionForeColor = dark ? AppTheme.Text : Color.FromArgb(20, 26, 34);
                DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);

                AlternatingRowsDefaultCellStyle.BackColor = dark ? Color.FromArgb(30, 34, 40) : Color.FromArgb(248, 250, 252);
                AlternatingRowsDefaultCellStyle.ForeColor = DefaultCellStyle.ForeColor;
                AlternatingRowsDefaultCellStyle.SelectionBackColor = DefaultCellStyle.SelectionBackColor;
                AlternatingRowsDefaultCellStyle.SelectionForeColor = DefaultCellStyle.SelectionForeColor;

                ColumnHeadersDefaultCellStyle.BackColor = dark ? AppTheme.Raised : Color.FromArgb(241, 244, 248);
                ColumnHeadersDefaultCellStyle.ForeColor = dark ? AppTheme.Text : Color.FromArgb(38, 46, 58);
                ColumnHeadersDefaultCellStyle.SelectionBackColor = ColumnHeadersDefaultCellStyle.BackColor;
                ColumnHeadersDefaultCellStyle.SelectionForeColor = ColumnHeadersDefaultCellStyle.ForeColor;
                ColumnHeadersDefaultCellStyle.Font = headerFont;
                ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);

                RowTemplate.Height = Math.Max(26, Font.Height + 10);
                ModernUi.ApplyGridScrollBarTheme(this);
                SetColumnLevels(levels, rowAxisCount);
                Invalidate();
            }

            public void SetColumnLevels(string[] labels, int rowAxisColumns)
            {
                levels = labels ?? Array.Empty<string>();
                rowAxisCount = rowAxisColumns;
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
                headerRowHeight = Math.Max(28, Math.Max(Font.Height, ColumnHeadersDefaultCellStyle.Font?.Height ?? 0) + 12);
                ColumnHeadersHeight = headerRowHeight * (levels.Length + 1);
            }

            public void FitColumns(IEnumerable<Dictionary<int, object>> rows, CultureInfo culture)
            {
                var hFont = ColumnHeadersDefaultCellStyle.Font ?? Font;
                var cellFont = DefaultCellStyle.Font ?? Font;
                int Measure(string text, Font font) =>
                    TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + CellPadding + 8;
                var widths = Columns.Cast<DataGridViewColumn>().Select(column => Measure(column.HeaderText, hFont)).ToArray();
                var measured = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var row in rows)
                    foreach (var cell in row)
                    {
                        if (cell.Value == null || cell.Value == DBNull.Value) continue;
                        var text = Convert.ToString(cell.Value, culture);
                        if (!measured.TryGetValue(text, out var width))
                            measured.Add(text, width = Measure(text, cellFont));
                        widths[cell.Key] = Math.Max(widths[cell.Key], width);
                    }

                var ordered = OrderedColumns();
                for (var level = 0; level < levels.Length; level++)
                {
                    if (ordered.Length > 0 && ordered[0].Tag == null)
                        widths[ordered[0].Index] = Math.Max(widths[ordered[0].Index], Measure(levels[level], hFont));
                    foreach (var span in HeaderSpans(ordered, level))
                    {
                        var width = 0;
                        for (var index = span.First; index <= span.Last; index++) width += widths[ordered[index].Index];
                        widths[ordered[span.First].Index] += Math.Max(0, Measure(span.Label, hFont) - width);
                    }
                }
                foreach (DataGridViewColumn column in Columns)
                    column.Width = Math.Min(65536, Math.Max(Math.Max(70, column.MinimumWidth), widths[column.Index]));
            }

            protected override void OnScroll(ScrollEventArgs e)
            {
                base.OnScroll(e);
                if (e.ScrollOrientation == ScrollOrientation.HorizontalScroll)
                    Invalidate(new Rectangle(0, 0, ClientSize.Width, ColumnHeadersHeight + 2));
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var ordered = OrderedColumns();
                if (ordered.Length == 0) return;

                if (levels.Length > 0 && e.ClipRectangle.Top < ColumnHeadersHeight + 2)
                {
                    var bounds = ordered.Select(column => GetCellDisplayRectangle(column.Index, -1, true)).ToArray();
                    var style = ColumnHeadersDefaultCellStyle;
                    var font = style.Font ?? Font;
                    var dark = AppTheme.IsDark;
                    var groupBg = dark ? AppTheme.PaneHeaderBackColor : Color.FromArgb(234, 239, 245);
                    using (var background = new SolidBrush(style.BackColor))
                    using (var groupBackground = new SolidBrush(groupBg))
                    using (var border = new Pen(GridColor))
                    {
                        void Draw(Rectangle rect, string label, bool isGroup, bool rightAlign)
                        {
                            if (rect.Width <= 0 || rect.Height <= 0 || !e.ClipRectangle.IntersectsWith(rect)) return;
                            e.Graphics.FillRectangle(isGroup ? groupBackground : background, rect);
                            e.Graphics.DrawLine(border, rect.Left, rect.Bottom - 1, rect.Right - 1, rect.Bottom - 1);
                            e.Graphics.DrawLine(border, rect.Right - 1, rect.Top, rect.Right - 1, rect.Bottom - 1);
                            var text = Rectangle.Inflate(rect, -CellPadding / 2, 0);
                            if (text.Width > 0 && !string.IsNullOrEmpty(label))
                            {
                                var flags = HeaderTextFlags | (rightAlign ? TextFormatFlags.Right : TextFormatFlags.Left);
                                TextRenderer.DrawText(e.Graphics, label, font, text, style.ForeColor, flags);
                            }
                        }

                        for (var index = 0; index < ordered.Length; index++)
                        {
                            var rect = bounds[index];
                            if (rect.Width <= 0) continue;
                            var isValueCol = ordered[index].Index >= rowAxisCount;
                            Draw(new Rectangle(rect.Left, rect.Top + levels.Length * headerRowHeight, rect.Width, headerRowHeight),
                                ordered[index].HeaderText, false, isValueCol);
                            if (ordered[index].Tag != null) continue;
                            for (var level = 0; level < levels.Length; level++)
                                Draw(new Rectangle(rect.Left, rect.Top + level * headerRowHeight, rect.Width, headerRowHeight),
                                    index == 0 ? levels[level] : string.Empty, true, false);
                        }

                        for (var level = 0; level < levels.Length; level++)
                            foreach (var span in HeaderSpans(ordered, level))
                            {
                                var first = span.First;
                                var last = span.Last;
                                while (first <= last && bounds[first].Width <= 0) first++;
                                while (last >= first && bounds[last].Width <= 0) last--;
                                if (first > last) continue;
                                var rect = bounds[first];
                                Draw(new Rectangle(rect.Left, rect.Top + level * headerRowHeight,
                                    bounds[last].Right - rect.Left, headerRowHeight), span.Label, true, false);
                            }
                    }
                }

                // Draw a crisp bottom border under the header band and a subtle divider between row axis and values
                using (var dividerPen = new Pen(AppTheme.DividerColor))
                {
                    e.Graphics.DrawLine(dividerPen, 0, ColumnHeadersHeight - 1, ClientSize.Width, ColumnHeadersHeight - 1);
                    if (rowAxisCount > 0 && rowAxisCount < ordered.Length)
                    {
                        var lastAxisRect = GetCellDisplayRectangle(ordered[rowAxisCount - 1].Index, -1, true);
                        if (lastAxisRect.Width > 0)
                            e.Graphics.DrawLine(dividerPen, lastAxisRect.Right - 1, 0, lastAxisRect.Right - 1, ClientSize.Height);
                    }
                }
            }

            private DataGridViewColumn[] OrderedColumns() =>
                Columns.Cast<DataGridViewColumn>().Where(column => column.Visible).OrderBy(column => column.DisplayIndex).ToArray();

            private static IEnumerable<(int First, int Last, string Label)> HeaderSpans(DataGridViewColumn[] ordered, int level)
            {
                for (var first = 0; first < ordered.Length;)
                {
                    if (!(ordered[first].Tag is MatrixHeader header))
                    {
                        first++;
                        continue;
                    }
                    var last = first;
                    while (last + 1 < ordered.Length && ordered[last + 1].Tag is MatrixHeader next &&
                        StructuralComparisons.StructuralEqualityComparer.Equals(header.Keys[level], next.Keys[level]))
                        last++;
                    yield return (first, last, header.Labels[level]);
                    first = last + 1;
                }
            }
        }

        internal static bool MatchesFuzzyInOrder(string label, string[] terms, CompareInfo comparison)
        {
            if (string.IsNullOrEmpty(label)) return false;
            var start = 0;
            foreach (var term in terms)
            {
                var index = comparison.IndexOf(label, term, start, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
                if (index < 0) return false;
                start = Math.Min(label.Length, index + term.Length);
            }
            return true;
        }

        internal static readonly Regex FuzzySearchTerms = new Regex(@"[\p{L}\p{M}\p{N}]+", RegexOptions.Compiled);

        private sealed class Field
        {
            public Field(TabularNamedObject item, string label, PivotFilterDialog.Filter filter = null, string displayName = null)
            {
                Object = item;
                Label = label;
                Filter = filter;
                DisplayName = displayName ?? item.Name;
            }

            public TabularNamedObject Object { get; }
            public string Label { get; }
            public PivotFilterDialog.Filter Filter { get; }
            public string DisplayName { get; }
            public override string ToString() => Filter == null ? Label : $"{Label} {Filter.Summary}";
        }

        private sealed class DoubleBufferedListBox : ListBox
        {
            public DoubleBufferedListBox()
            {
                DoubleBuffered = true;
                HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(this);
            }

            protected override void OnPaintBackground(PaintEventArgs pevent)
            {
                // Handled per-item / empty area in WndProc or DrawItem to eliminate flicker
            }
        }

        /// <summary>
        /// Rounded searchable dropdown matching the Workspace / Semantic Model dropdowns in PowerBiBrowserPanel,
        /// with built-in fuzzy (MatchesInOrder) search.
        /// </summary>
        private sealed class FieldPickerDropdown : Control
        {
            private readonly ToolStripDropDown popup;
            private readonly ToolStripControlHost popupHost;
            private readonly Panel popupContent;
            private readonly Panel searchHost;
            private readonly TextBox searchBox;
            private readonly DoubleBufferedListBox listBox;
            private readonly string placeholder;
            private List<Field> allItems = new List<Field>();
            private List<Field> filteredItems = new List<Field>();
            private bool hovered;
            private int hoveredListIndex = -1;

            public event Action PopupOpening;
            public event Action<Field> ItemChosen;

            public FieldPickerDropdown(string placeholder)
            {
                this.placeholder = placeholder;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                Cursor = Cursors.Hand;
                Height = 27;
                TabStop = true;

                searchBox = new TextBox
                {
                    BorderStyle = BorderStyle.None,
                    Anchor = AnchorStyles.Left | AnchorStyles.Right
                };
                searchHost = new Panel
                {
                    Dock = DockStyle.Top,
                    Height = 28
                };
                searchHost.Controls.Add(searchBox);
                searchHost.Paint += PaintSearchHost;
                searchHost.Resize += (s, e) => CenterSearchBox();
                searchBox.FontChanged += (s, e) => CenterSearchBox();
                CenterSearchBox();

                listBox = new DoubleBufferedListBox
                {
                    Dock = DockStyle.Fill,
                    BorderStyle = BorderStyle.None,
                    IntegralHeight = false,
                    DrawMode = DrawMode.OwnerDrawFixed,
                    ItemHeight = 24
                };

                var spacer = new Panel { Dock = DockStyle.Top, Height = 5 };
                popupContent = new Panel { Padding = new Padding(6) };
                popupContent.Controls.Add(listBox);
                popupContent.Controls.Add(spacer);
                popupContent.Controls.Add(searchHost);

                popupHost = new ToolStripControlHost(popupContent)
                {
                    Margin = Padding.Empty,
                    Padding = Padding.Empty,
                    AutoSize = false
                };
                popup = new ToolStripDropDown
                {
                    Padding = new Padding(1),
                    AutoSize = true,
                    DropShadowEnabled = true
                };
                popup.Items.Add(popupHost);
                popup.Opened += (s, e) =>
                {
                    searchBox.Text = string.Empty;
                    ApplyFilter();
                    searchBox.Focus();
                    Invalidate();
                };
                popup.Closed += (s, e) =>
                {
                    hoveredListIndex = -1;
                    Invalidate();
                };

                searchBox.TextChanged += (s, e) => ApplyFilter();
                searchBox.KeyDown += OnSearchKeyDown;
                listBox.DrawItem += OnDrawListItem;
                listBox.MouseMove += OnListMouseMove;
                listBox.MouseLeave += (s, e) =>
                {
                    var prev = hoveredListIndex;
                    hoveredListIndex = -1;
                    InvalidateListItem(prev);
                };
                listBox.MouseClick += (s, e) => CommitSelectionFromIndex(listBox.IndexFromPoint(e.Location));
                listBox.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter)
                    {
                        CommitSelectionFromIndex(listBox.SelectedIndex);
                        e.Handled = true;
                    }
                    else if (e.KeyCode == Keys.Escape)
                    {
                        popup.Close();
                        e.Handled = true;
                    }
                };

                Disposed += (s, e) => popup.Dispose();
                ApplyTheme();
            }

            public void SetItems(IEnumerable<Field> items)
            {
                allItems = items?.ToList() ?? new List<Field>();
                ApplyFilter();
            }

            public void ClosePopup()
            {
                if (popup.Visible) popup.Close();
            }

            public void ApplyTheme()
            {
                var dark = AppTheme.IsDark;
                popup.BackColor = AppTheme.DividerColor;
                popupContent.BackColor = dark ? AppTheme.Surface : SystemColors.Window;
                searchHost.BackColor = popupContent.BackColor;
                searchBox.BackColor = dark ? AppTheme.Window : SystemColors.Window;
                searchBox.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
                CenterSearchBox();
                listBox.BackColor = dark ? AppTheme.Surface : SystemColors.Window;
                listBox.ForeColor = dark ? AppTheme.Text : SystemColors.WindowText;
                AppTheme.ApplyScrollBarTheme(listBox);
                searchBox.SetCueBanner("Search fields...");
                Invalidate();
                popupContent.Invalidate(true);
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || !Enabled) return;
                Focus();
                TogglePopup();
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (!Enabled) return;
                if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
                {
                    TogglePopup();
                    e.Handled = true;
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var dark = AppTheme.IsDark;
                var bg = !Enabled
                    ? (dark ? AppTheme.Surface : AppTheme.LightSurface)
                    : (popup.Visible || hovered)
                        ? (dark ? AppTheme.Raised : AppTheme.LightHover)
                        : (dark ? AppTheme.Surface : Color.FromArgb(248, 250, 252));
                var border = popup.Visible
                    ? AppTheme.AccentColor
                    : hovered
                        ? (dark ? Color.FromArgb(90, 102, 118) : Color.FromArgb(180, 192, 206))
                        : AppTheme.DividerColor;

                e.Graphics.Clear(Parent?.BackColor ?? (dark ? AppTheme.Window : SystemColors.Window));
                var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(rect, 4))
                    {
                        using (var fill = new SolidBrush(bg))
                            e.Graphics.FillPath(fill, path);
                        using (var pen = new Pen(border))
                            e.Graphics.DrawPath(pen, path);
                    }

                    var arrowColor = !Enabled
                        ? (dark ? AppTheme.Muted : AppTheme.LightMuted)
                        : (dark ? AppTheme.Muted : Color.FromArgb(90, 100, 114));
                    var cx = Width - 13;
                    var cy = Height / 2;
                    using (var pen = new Pen(arrowColor, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        e.Graphics.DrawLines(pen, new[] { new PointF(cx - 3.5f, cy - 1.5f), new PointF(cx, cy + 2f), new PointF(cx + 3.5f, cy - 1.5f) });
                }
                finally
                {
                    e.Graphics.SmoothingMode = prev;
                }

                var textColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
                var textBounds = new Rectangle(8, 1, Math.Max(0, Width - 26), Math.Max(0, Height - 2));
                TextRenderer.DrawText(e.Graphics, placeholder, Font, textBounds, textColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }

            private void TogglePopup()
            {
                if (popup.Visible)
                {
                    popup.Close();
                    return;
                }

                PopupOpening?.Invoke();
                var scale = DeviceDpi / 96.0;
                listBox.ItemHeight = Math.Max(22, (int)Math.Round(24 * scale));
                var maxTextWidth = allItems.Select(f => TextRenderer.MeasureText(f.Label, Font).Width + 32)
                    .DefaultIfEmpty(Width).Max();
                var popupWidth = Math.Min((int)Math.Round(420 * scale), Math.Max(Width, Math.Max((int)Math.Round(240 * scale), maxTextWidth)));
                var visibleRows = Math.Max(1, Math.Min(10, Math.Max(filteredItems.Count, allItems.Count)));
                var popupHeight = searchHost.Height + 5 + visibleRows * listBox.ItemHeight + 14;
                popupContent.Size = new Size(popupWidth, popupHeight);
                popupHost.Size = popupContent.Size;
                ApplyTheme();
                popup.Show(this, new Point(0, Height + 2));
            }

            private void ApplyFilter()
            {
                var text = (searchBox.Text ?? string.Empty).Trim();
                var terms = string.IsNullOrEmpty(text)
                    ? Array.Empty<string>()
                    : FuzzySearchTerms.Matches(text).Cast<Match>().Select(m => m.Value).ToArray();
                var comparison = CultureInfo.CurrentCulture.CompareInfo;

                filteredItems = terms.Length == 0
                    ? allItems.ToList()
                    : allItems.Where(item => MatchesFuzzyInOrder(item.Label, terms, comparison)).ToList();

                listBox.BeginUpdate();
                try
                {
                    listBox.Items.Clear();
                    foreach (var item in filteredItems)
                        listBox.Items.Add(item);
                    if (filteredItems.Count > 0)
                        listBox.SelectedIndex = 0;
                }
                finally
                {
                    listBox.EndUpdate();
                }
            }

            private void OnSearchKeyDown(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Down)
                {
                    if (listBox.Items.Count > 0)
                        listBox.SelectedIndex = Math.Min(listBox.Items.Count - 1, listBox.SelectedIndex + 1);
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Up)
                {
                    if (listBox.Items.Count > 0)
                        listBox.SelectedIndex = Math.Max(0, listBox.SelectedIndex - 1);
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Enter)
                {
                    CommitSelectionFromIndex(listBox.SelectedIndex);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    popup.Close();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            }

            private void CommitSelectionFromIndex(int index)
            {
                if (index < 0 || index >= filteredItems.Count) return;
                var chosen = filteredItems[index];
                popup.Close();
                ItemChosen?.Invoke(chosen);
            }

            private void OnListMouseMove(object sender, MouseEventArgs e)
            {
                var idx = listBox.IndexFromPoint(e.Location);
                if (idx != hoveredListIndex)
                {
                    var prev = hoveredListIndex;
                    hoveredListIndex = idx;
                    InvalidateListItem(prev);
                    InvalidateListItem(idx);
                }
            }

            private void InvalidateListItem(int index)
            {
                if (index >= 0 && index < listBox.Items.Count)
                    listBox.Invalidate(listBox.GetItemRectangle(index));
            }

            private void OnDrawListItem(object sender, DrawItemEventArgs e)
            {
                var dark = AppTheme.IsDark;
                var bg = dark ? AppTheme.Surface : SystemColors.Window;
                using (var clear = new SolidBrush(bg))
                    e.Graphics.FillRectangle(clear, e.Bounds);

                if (e.Index < 0 || e.Index >= filteredItems.Count) return;

                var isSelected = (e.State & DrawItemState.Selected) != 0;
                var isHovered = e.Index == hoveredListIndex;
                if (isSelected || isHovered)
                {
                    var fill = isSelected
                        ? (dark ? AppTheme.Selection : AppTheme.LightSelection)
                        : (dark ? AppTheme.Raised : AppTheme.LightHover);
                    var pill = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 1, Math.Max(1, e.Bounds.Width - 5), Math.Max(1, e.Bounds.Height - 2));
                    var prev = e.Graphics.SmoothingMode;
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    try
                    {
                        using (var path = AppTheme.CreateRoundedRect(pill, 4))
                        using (var brush = new SolidBrush(fill))
                            e.Graphics.FillPath(brush, path);
                    }
                    finally
                    {
                        e.Graphics.SmoothingMode = prev;
                    }
                }

                var textColor = dark ? AppTheme.Text : SystemColors.WindowText;
                var textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, filteredItems[e.Index].Label, Font, textRect, textColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }

            private void CenterSearchBox()
            {
                const int padX = 8;
                var tbHeight = searchBox.PreferredHeight;
                var y = Math.Max(2, (searchHost.Height - tbHeight) / 2);
                searchBox.SetBounds(padX, y, Math.Max(20, searchHost.Width - padX * 2), tbHeight);
            }

            private void PaintSearchHost(object sender, PaintEventArgs e)
            {
                var dark = AppTheme.IsDark;
                var rect = new Rectangle(0, 0, Math.Max(1, searchHost.Width - 1), Math.Max(1, searchHost.Height - 1));
                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(rect, 4))
                    {
                        using (var fill = new SolidBrush(dark ? AppTheme.Window : SystemColors.Window))
                            e.Graphics.FillPath(fill, path);
                        using (var pen = new Pen(AppTheme.DividerColor))
                            e.Graphics.DrawPath(pen, path);
                    }
                }
                finally
                {
                    e.Graphics.SmoothingMode = prev;
                }
            }
        }

        private sealed class FieldShelf : Panel
        {
            private readonly string title;
            private readonly bool isFilter;
            private readonly bool axis;
            private readonly FieldPickerDropdown picker;
            private readonly DoubleBufferedListBox list;
            private Point dragStart;
            private int dragIndex = -1;
            private int insertionIndex = -1;
            private int hoveredIndex = -1;
            private int hoveredAction; // 0 = none, 1 = remove, 2 = edit
            private Rectangle clearBounds;
            private bool clearHovered;
            private Field pendingChoice;

            public FieldShelf(string title, string placeholder, bool isFilter = false, bool axis = false)
            {
                this.title = title;
                this.isFilter = isFilter;
                this.axis = axis;

                DoubleBuffered = true;
                Dock = DockStyle.Fill;
                Margin = new Padding(4, 0, 4, 0);
                Padding = new Padding(10, 30, 10, 8);

                picker = new FieldPickerDropdown(placeholder) { Dock = DockStyle.Top };
                var spacer = new Panel { Dock = DockStyle.Top, Height = 6 };
                list = new DoubleBufferedListBox
                {
                    Dock = DockStyle.Fill,
                    BorderStyle = BorderStyle.None,
                    IntegralHeight = false,
                    DrawMode = DrawMode.OwnerDrawFixed,
                    AllowDrop = true
                };

                Controls.Add(list);
                Controls.Add(spacer);
                Controls.Add(picker);

                picker.AccessibleName = $"Search {title.ToLowerInvariant()} fields";
                list.AccessibleName = "Selected " + title.ToLowerInvariant();
                list.AccessibleDescription = isFilter
                    ? "Press Enter to edit the selected filter or Delete to remove it."
                    : "Drag to reorder fields. Press Delete to remove the selected field.";

                picker.PopupOpening += () => PickerOpening?.Invoke(this);
                picker.ItemChosen += CommitChoice;

                list.FontChanged += (sender, args) => list.ItemHeight = Math.Max(26, list.Font.Height + 10);
                list.ItemHeight = Math.Max(26, list.Font.Height + 10);
                list.DrawItem += DrawField;
                list.MouseDown += StartDrag;
                list.MouseDoubleClick += OnListDoubleClick;
                list.MouseMove += OnListMouseMove;
                list.MouseLeave += (sender, args) =>
                {
                    if (hoveredIndex != -1 || hoveredAction != 0)
                    {
                        var prev = hoveredIndex;
                        hoveredIndex = -1;
                        hoveredAction = 0;
                        InvalidateListItem(prev);
                    }
                };
                list.MouseUp += (sender, args) => dragIndex = -1;
                list.DragOver += UpdateDropTarget;
                list.DragLeave += (sender, args) => SetInsertionIndex(-1);
                list.DragDrop += DropField;
                list.KeyDown += (sender, args) =>
                {
                    if (list.SelectedIndex < 0) return;
                    if (args.KeyCode == Keys.Delete) RemoveField(list.SelectedIndex);
                    else if (args.KeyCode == Keys.Enter && isFilter) QueueFilterEdit((Field)list.SelectedItem);
                    else return;
                    args.SuppressKeyPress = true;
                };
                list.Paint += (s, e) => DrawEmptyHint(e.Graphics);

                MouseMove += OnHeaderMouseMove;
                MouseLeave += (s, e) =>
                {
                    if (clearHovered) { clearHovered = false; Cursor = Cursors.Default; Invalidate(); }
                };
                MouseDown += OnHeaderMouseDown;
            }

            public void ApplyTheme()
            {
                var dark = AppTheme.IsDark;
                BackColor = dark ? AppTheme.Window : SystemColors.Window;
                ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;
                list.BackColor = BackColor;
                list.ForeColor = ForeColor;
                foreach (Control c in Controls)
                    if (c is Panel) c.BackColor = BackColor;
                AppTheme.ApplyScrollBarTheme(list);
                picker.ApplyTheme();
                Invalidate(true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var dark = AppTheme.IsDark;
                var outerBg = Parent?.BackColor ?? (dark ? AppTheme.Surface : AppTheme.LightSurface);
                e.Graphics.Clear(outerBg);

                var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
                var prev = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(rect, 6))
                    {
                        using (var fill = new SolidBrush(BackColor))
                            e.Graphics.FillPath(fill, path);
                        using (var pen = new Pen(AppTheme.DividerColor))
                            e.Graphics.DrawPath(pen, path);
                    }
                }
                finally
                {
                    e.Graphics.SmoothingMode = prev;
                }

                // Card header title + count pill + Clear action
                var headerRect = new Rectangle(10, 6, Math.Max(0, Width - 20), 20);
                using (var titleFont = new Font(Font, FontStyle.Bold))
                {
                    var titleColor = dark ? AppTheme.Text : Color.FromArgb(38, 46, 58);
                    TextRenderer.DrawText(e.Graphics, title, titleFont, headerRect, titleColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                    if (list.Items.Count > 0)
                    {
                        var titleSize = TextRenderer.MeasureText(e.Graphics, title, titleFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        var countText = list.Items.Count.ToString(CultureInfo.InvariantCulture);
                        var pillW = Math.Max(18, TextRenderer.MeasureText(countText, Font).Width + 6);
                        var pillRect = new Rectangle(headerRect.Left + titleSize.Width + 2, headerRect.Top + 2, pillW, 16);
                        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                        using (var pillPath = AppTheme.CreateRoundedRect(pillRect, 8))
                        using (var pillBrush = new SolidBrush(dark ? AppTheme.Selection : AppTheme.LightSelection))
                            e.Graphics.FillPath(pillBrush, pillPath);
                        e.Graphics.SmoothingMode = prev;
                        TextRenderer.DrawText(e.Graphics, countText, Font, pillRect,
                            dark ? AppTheme.AccentColor : Color.FromArgb(30, 95, 168),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                        var clearSize = TextRenderer.MeasureText("Clear", Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        clearBounds = new Rectangle(headerRect.Right - clearSize.Width - 2, headerRect.Top, clearSize.Width + 2, headerRect.Height);
                        var clearColor = clearHovered ? AppTheme.AccentColor : (dark ? AppTheme.Muted : AppTheme.LightMuted);
                        TextRenderer.DrawText(e.Graphics, "Clear", Font, clearBounds, clearColor,
                            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    }
                    else
                    {
                        clearBounds = Rectangle.Empty;
                    }
                }
            }

            private void OnHeaderMouseMove(object sender, MouseEventArgs e)
            {
                var hit = !clearBounds.IsEmpty && clearBounds.Contains(e.Location);
                if (hit != clearHovered)
                {
                    clearHovered = hit;
                    Cursor = hit ? Cursors.Hand : Cursors.Default;
                    Invalidate(clearBounds);
                }
            }

            private void OnHeaderMouseDown(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && !clearBounds.IsEmpty && clearBounds.Contains(e.Location))
                {
                    list.Items.Clear();
                    Invalidate();
                    PickerOpening?.Invoke(this);
                    Changed?.Invoke();
                }
            }

            private void DrawEmptyHint(Graphics g)
            {
                if (list.Items.Count > 0) return;
                var hint = isFilter ? "No filters applied" : "No fields selected";
                var color = AppTheme.IsDark ? Color.FromArgb(100, 110, 124) : Color.FromArgb(152, 162, 176);
                TextRenderer.DrawText(g, hint, Font, list.ClientRectangle, color,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }

            private static Rectangle ChipBounds(Rectangle item) =>
                new Rectangle(item.Left, item.Top + 2, Math.Max(1, item.Width - 2), Math.Max(1, item.Height - 4));

            private static Rectangle RemoveBounds(Rectangle item)
            {
                var chip = ChipBounds(item);
                var size = chip.Height - 2;
                return new Rectangle(chip.Right - size - 2, chip.Top + 1, size, size);
            }

            private static Rectangle EditBounds(Rectangle item)
            {
                var remove = RemoveBounds(item);
                return new Rectangle(remove.Left - remove.Width - 2, remove.Top, remove.Width, remove.Height);
            }

            private void DrawField(object sender, DrawItemEventArgs args)
            {
                var dark = AppTheme.IsDark;
                using (var clear = new SolidBrush(list.BackColor))
                    args.Graphics.FillRectangle(clear, args.Bounds);

                if (args.Index < 0 || args.Index >= list.Items.Count) return;

                var selected = (args.State & DrawItemState.Selected) != 0;
                var hovered = args.Index == hoveredIndex;
                var chip = ChipBounds(args.Bounds);
                var chipFill = selected
                    ? (dark ? AppTheme.Selection : AppTheme.LightSelection)
                    : hovered
                        ? (dark ? AppTheme.Raised : AppTheme.LightHover)
                        : (dark ? AppTheme.Surface : Color.FromArgb(245, 247, 250));
                var chipBorder = selected
                    ? AppTheme.AccentColor
                    : AppTheme.DividerColor;
                var foreground = dark ? AppTheme.Text : Color.FromArgb(28, 34, 42);

                var prev = args.Graphics.SmoothingMode;
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    using (var path = AppTheme.CreateRoundedRect(chip, 4))
                    {
                        using (var fill = new SolidBrush(chipFill))
                            args.Graphics.FillPath(fill, path);
                        using (var pen = new Pen(chipBorder))
                            args.Graphics.DrawPath(pen, path);
                    }
                }
                finally
                {
                    args.Graphics.SmoothingMode = prev;
                }

                var remove = RemoveBounds(args.Bounds);
                var field = (Field)list.Items[args.Index];
                var edit = EditBounds(args.Bounds);
                var label = Rectangle.FromLTRB(chip.Left + 8, chip.Top,
                    (field.Filter == null ? remove.Left : edit.Left) - 2, chip.Bottom);
                var textFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
                if (label.Width > 0)
                    TextRenderer.DrawText(args.Graphics, field.ToString(), args.Font, label, foreground,
                        textFlags | TextFormatFlags.EndEllipsis);

                if (hovered && hoveredAction == 1)
                {
                    using (var hoverBrush = new SolidBrush(dark ? Color.FromArgb(90, 220, 76, 76) : Color.FromArgb(35, 210, 50, 50)))
                        args.Graphics.FillRectangle(hoverBrush, remove);
                }
                var removeColor = (hovered && hoveredAction == 1)
                    ? (dark ? Color.FromArgb(255, 130, 130) : Color.FromArgb(196, 43, 28))
                    : (dark ? AppTheme.Muted : AppTheme.LightMuted);
                TextRenderer.DrawText(args.Graphics, "×", args.Font, remove, removeColor,
                    textFlags | TextFormatFlags.HorizontalCenter);

                if (field.Filter != null)
                {
                    if (hovered && hoveredAction == 2)
                    {
                        using (var hoverBrush = new SolidBrush(dark ? Color.FromArgb(70, 86, 156, 214) : Color.FromArgb(30, 0, 103, 192)))
                            args.Graphics.FillRectangle(hoverBrush, edit);
                    }
                    var editColor = (hovered && hoveredAction == 2)
                        ? AppTheme.AccentColor
                        : (dark ? AppTheme.Muted : AppTheme.LightMuted);
                    TextRenderer.DrawText(args.Graphics, "✎", args.Font, edit, editColor,
                        textFlags | TextFormatFlags.HorizontalCenter);
                }

                if (insertionIndex == args.Index || (insertionIndex == list.Items.Count && args.Index == list.Items.Count - 1))
                {
                    var y = insertionIndex == args.Index ? args.Bounds.Top + 1 : args.Bounds.Bottom - 2;
                    using (var pen = new Pen(AppTheme.AccentColor, 2))
                        args.Graphics.DrawLine(pen, args.Bounds.Left + 2, y, args.Bounds.Right - 4, y);
                }
            }

            private void InvalidateListItem(int index)
            {
                if (index >= 0 && index < list.Items.Count)
                    list.Invalidate(list.GetItemRectangle(index));
            }

            private void OnListMouseMove(object sender, MouseEventArgs args)
            {
                if (dragIndex >= 0 && args.Button == MouseButtons.Left)
                {
                    DragField(sender, args);
                    return;
                }

                var idx = list.IndexFromPoint(args.Location);
                var action = 0;
                if (idx >= 0 && idx < list.Items.Count)
                {
                    var bounds = list.GetItemRectangle(idx);
                    var field = (Field)list.Items[idx];
                    if (RemoveBounds(bounds).Contains(args.Location)) action = 1;
                    else if (field.Filter != null && EditBounds(bounds).Contains(args.Location)) action = 2;
                }

                if (idx != hoveredIndex || action != hoveredAction)
                {
                    var prev = hoveredIndex;
                    hoveredIndex = idx;
                    hoveredAction = action;
                    list.Cursor = action != 0 ? Cursors.Hand : Cursors.Default;
                    InvalidateListItem(prev);
                    InvalidateListItem(idx);
                }
            }

            private void OnListDoubleClick(object sender, MouseEventArgs args)
            {
                if (!isFilter) return;
                var idx = list.IndexFromPoint(args.Location);
                if (idx >= 0 && idx < list.Items.Count)
                    QueueFilterEdit((Field)list.Items[idx]);
            }

            private void StartDrag(object sender, MouseEventArgs args)
            {
                if (args.Button != MouseButtons.Left) return;
                var index = list.IndexFromPoint(args.Location);
                if (index < 0) return;
                var bounds = list.GetItemRectangle(index);
                var field = (Field)list.Items[index];
                if (RemoveBounds(bounds).Contains(args.Location))
                {
                    RemoveField(index);
                    return;
                }
                if (field.Filter != null && EditBounds(bounds).Contains(args.Location))
                {
                    QueueFilterEdit(field);
                    return;
                }
                dragStart = args.Location;
                dragIndex = index;
            }

            private void DragField(object sender, MouseEventArgs args)
            {
                if (dragIndex < 0 || args.Button != MouseButtons.Left ||
                    !DaxQueryTabs.OutsideDragThreshold(dragStart, args.Location)) return;
                var drag = new FieldDrag(this, (Field)list.Items[dragIndex]);
                dragIndex = -1;
                list.DoDragDrop(drag, DragDropEffects.Move);
            }

            private void UpdateDropTarget(object sender, DragEventArgs args)
            {
                if (!(args.Data.GetData(typeof(FieldDrag)) is FieldDrag drag) ||
                    (drag.Source != this && !(axis && drag.Source.axis)))
                {
                    args.Effect = DragDropEffects.None;
                    return;
                }
                var point = list.PointToClient(new Point(args.X, args.Y));
                if (list.Items.Count > 0 && list.TopIndex > 0 && point.Y < list.ItemHeight / 2)
                    list.TopIndex--;
                else if (list.Items.Count > 0 && point.Y > list.ClientSize.Height - list.ItemHeight / 2 &&
                    list.TopIndex + Math.Max(1, list.ClientSize.Height / list.ItemHeight) < list.Items.Count)
                    list.TopIndex++;
                var index = list.IndexFromPoint(point);
                if (index < 0) index = list.Items.Count;
                else
                {
                    var bounds = list.GetItemRectangle(index);
                    if (point.Y >= bounds.Top + bounds.Height / 2) index++;
                }
                SetInsertionIndex(index);
                args.Effect = DragDropEffects.Move;
            }

            private void DropField(object sender, DragEventArgs args)
            {
                var target = insertionIndex;
                SetInsertionIndex(-1);
                if (target < 0 || !(args.Data.GetData(typeof(FieldDrag)) is FieldDrag drag)) return;
                var source = drag.Source.list.Items.IndexOf(drag.Field);
                if (source < 0) return;
                if (drag.Source == this && source < target) target--;
                if (drag.Source == this && source == target) return;
                drag.Source.list.Items.RemoveAt(source);
                list.Items.Insert(target, drag.Field);
                list.SelectedIndex = target;
                drag.Source.Invalidate();
                Invalidate();
                drag.Source.PickerOpening?.Invoke(drag.Source);
                if (drag.Source != this) PickerOpening?.Invoke(this);
                Changed?.Invoke();
            }

            private void SetInsertionIndex(int index)
            {
                if (insertionIndex == index) return;
                insertionIndex = index;
                list.Invalidate();
            }

            private void RemoveField(int index)
            {
                list.Items.RemoveAt(index);
                if (list.Items.Count > 0) list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
                Invalidate();
                PickerOpening?.Invoke(this);
                Changed?.Invoke();
            }

            private void QueueFilterEdit(Field field)
            {
                if (field.Filter == null) return;
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed || !list.Items.Contains(field) || field.Object.IsRemoved) return;
                    var edited = EditFilter?.Invoke((Column)field.Object, field.Filter);
                    var index = list.Items.IndexOf(field);
                    if (edited == null || index < 0) return;
                    list.Items[index] = new Field(field.Object, field.Label, edited);
                    list.SelectedIndex = index;
                    Changed?.Invoke();
                }));
            }

            private sealed class FieldDrag
            {
                public FieldDrag(FieldShelf source, Field field)
                {
                    Source = source;
                    Field = field;
                }

                public FieldShelf Source { get; }
                public Field Field { get; }
            }

            public Field[] Fields => list.Items.Cast<Field>().ToArray();
            public event Action<FieldShelf> PickerOpening;
            public event Action Changed;
            public Func<Column, PivotFilterDialog.Filter, PivotFilterDialog.Filter> EditFilter { get; set; }

            private void CommitChoice(Field choice)
            {
                if (pendingChoice != null || choice == null) return;
                pendingChoice = choice;
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed || !ReferenceEquals(pendingChoice, choice)) return;
                    pendingChoice = null;
                    var filter = EditFilter?.Invoke((Column)choice.Object, null);
                    if (EditFilter != null && filter == null) return;
                    list.SelectedIndex = list.Items.Add(new Field(choice.Object, choice.Label, filter));
                    Invalidate();
                    PickerOpening?.Invoke(this);
                    Changed?.Invoke();
                }));
            }

            public void SetChoices(IEnumerable<Field> choices)
            {
                var added = new HashSet<TabularNamedObject>(Fields.Select(field => field.Object));
                var available = choices.Where(field => !added.Contains(field.Object)).ToArray();
                picker.SetItems(available);
            }

            public void Reset()
            {
                pendingChoice = null;
                picker.ClosePopup();
                picker.SetItems(Array.Empty<Field>());
                list.Items.Clear();
                Invalidate();
            }
        }
    }
}
