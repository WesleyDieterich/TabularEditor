using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;

namespace TabularEditor.UI
{
    internal sealed class DaxQueryTabs : UserControl
    {
        private readonly Func<TabularModelHandler> getHandler;
        private readonly bool previewOnly;
        private readonly List<QueryTab> tabs = new List<QueryTab>();
        private readonly Panel bar = new Panel { Dock = DockStyle.Top, Height = AppTheme.SubTabBarHeight, Padding = new Padding(4, 2, 4, 0) };
        private readonly FlowLayoutPanel strip = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true
        };
        private readonly Panel content = new Panel { Dock = DockStyle.Fill };
        private readonly Label emptyPrompt;
        private readonly Button addButton;
        private readonly ToolTip toolTip = new ToolTip();
        private readonly ContextMenuStrip queryMenu = new ContextMenuStrip();
        private QueryTab menuTab;
        private QueryTab active;
        private int nextNumber = 1;

        public DaxQueryTabs(Func<TabularModelHandler> getHandler, bool previewOnly = false)
        {
            this.getHandler = getHandler;
            this.previewOnly = previewOnly;
            Dock = DockStyle.Fill;
            if (!previewOnly)
            {
                addButton = HeaderButton("+", "New query");
                addButton.Margin = new Padding(2, 2, 0, 0);
                addButton.FlatAppearance.BorderSize = 0;
                addButton.Paint += PaintSeparator;
                addButton.Click += (sender, args) => AddTab();
                toolTip.SetToolTip(addButton, "New query");
                strip.Controls.Add(addButton);
            }
            else
            {
                emptyPrompt = new Label
                {
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Text = "Right-click a table and choose Preview Data to explore its rows."
                };
                content.Controls.Add(emptyPrompt);
            }
            strip.HandleCreated += (sender, args) => AppTheme.ApplyScrollBarTheme(strip);
            bar.Controls.Add(strip);
            bar.Paint += (sender, args) =>
            {
                using (var pen = new Pen(AppTheme.DividerColor))
                    args.Graphics.DrawLine(pen, 0, bar.Height - 1, bar.Width - 1, bar.Height - 1);
            };
            strip.Paint += (sender, args) =>
            {
                using (var pen = new Pen(AppTheme.DividerColor))
                    args.Graphics.DrawLine(pen, 0, strip.Height - 1, strip.Width - 1, strip.Height - 1);
            };
            Controls.Add(content);
            Controls.Add(bar);
            strip.SizeChanged += (sender, args) => SizeTabStrip();
            Disposed += (sender, args) =>
            {
                toolTip.Dispose();
                queryMenu.Dispose();
            };
            ConfigureQueryMenu();
            if (!previewOnly) AddTab();
            else bar.Hide();
        }

        public DaxQueryEditor ActiveEditor => active?.Editor;
        public event EventHandler Emptied;

        public void SaveActiveScript()
        {
            if (!previewOnly && active != null) SaveTab(active);
        }

        public void CloseActiveTab()
        {
            if (active != null) CloseTab(active);
        }

        public void ApplyTheme()
        {
            BackColor = bar.BackColor = strip.BackColor = TabBackColor(false);
            if (emptyPrompt != null)
            {
                emptyPrompt.BackColor = AppTheme.SurfaceBackColor;
                emptyPrompt.ForeColor = AppTheme.TextMutedColor;
            }
            bar.Invalidate();
            AppTheme.ApplyScrollBarTheme(strip);
            strip.Invalidate();
            AppTheme.ApplyToolTip(toolTip);
            AppTheme.ApplyContextMenu(queryMenu);
            if (addButton != null) StyleButton(addButton);
            foreach (var tab in tabs)
            {
                StyleTab(tab);
                tab.Editor.ApplyTheme();
            }
        }

        public void ClearResults()
        {
            if (previewOnly)
            {
                RemoveTabs(tabs.ToArray(), null, 0);
                return;
            }
            foreach (var tab in tabs) tab.Editor.ClearResults();
        }

        public Task OpenPreviewAsync(Table table)
        {
            var existing = tabs.FirstOrDefault(tab => ReferenceEquals(tab.SourceTable, table));
            if (existing != null)
            {
                SelectTab(existing);
                return Task.CompletedTask;
            }

            var editor = new DaxQueryEditor(getHandler,
                () => table.IsRemoved ? null : $"EVALUATE TOPN({DaxQueryEditor.PreviewRowLimit}, {table.DaxObjectFullName})");
            AddTab(new QueryTab(editor, table.Name, table));
            return editor.ExecuteAsync();
        }

        /// <summary>Adds a query-scoped definition to the active query tab, opening a new tab if none is open.</summary>
        public void InsertDefinition(string definition)
        {
            if (previewOnly) return;
            if (active == null) AddTab();
            active.Editor.InsertDefinition(definition);
        }

        private void AddTab() => AddTab(new QueryTab(new DaxQueryEditor(getHandler), $"Query {nextNumber++}"));

        private void AddTab(QueryTab tab)
        {
            tabs.Add(tab);
            if (previewOnly)
            {
                bar.Show();
                if (emptyPrompt != null) emptyPrompt.Visible = false;
            }
            tab.Editor.Visible = false;
            if (!previewOnly)
                tab.Editor.SaveRequested += (sender, args) => SaveTab(tab);
            content.Controls.Add(tab.Editor);
            tab.Editor.ApplyTheme();
            strip.Controls.Add(tab.Header);
            if (addButton != null) strip.Controls.SetChildIndex(addButton, strip.Controls.Count - 1);
            tab.Header.ContextMenuStrip = queryMenu;
            foreach (Control button in tab.Header.Controls) button.ContextMenuStrip = queryMenu;
            tab.Title.Click += (sender, args) => SelectTab(tab);
            if (!previewOnly)
            {
                tab.DirtyIndicator.Click += (sender, args) => SelectTab(tab);
                tab.Editor.ScriptChanged += (sender, args) => UpdateDirtyIndicator(tab);
                tab.Title.DoubleClick += (sender, args) => RenameTab(tab);
                toolTip.SetToolTip(tab.Title, "Double-click to rename");
            }
            tab.Pin.Click += (sender, args) => TogglePin(tab);
            tab.Close.Click += (sender, args) => CloseTab(tab);
            toolTip.SetToolTip(tab.Close, previewOnly ? "Close preview" : "Close query");
            Point? dragStart = null;
            tab.Title.MouseDown += (sender, args) =>
            {
                if (args.Button != MouseButtons.Left) return;
                SelectTab(tab);
                dragStart = tab.Title.PointToScreen(args.Location);
            };
            tab.Title.MouseMove += (sender, args) =>
            {
                if (dragStart.HasValue && args.Button == MouseButtons.Left &&
                    OutsideDragThreshold(dragStart.Value, tab.Title.PointToScreen(args.Location)))
                    tab.Title.Cursor = Cursors.SizeWE;
            };
            tab.Title.MouseUp += (sender, args) =>
            {
                if (args.Button != MouseButtons.Left || !dragStart.HasValue) return;
                var point = tab.Title.PointToScreen(args.Location);
                if (OutsideDragThreshold(dragStart.Value, point)) MoveTab(tab, point);
                dragStart = null;
                tab.Title.Cursor = Cursors.Default;
            };
            tab.Title.MouseCaptureChanged += (sender, args) =>
            {
                if (Control.MouseButtons == MouseButtons.None) tab.Title.Cursor = Cursors.Default;
            };
            SelectTab(tab);
            SizeTabStrip();
            if (addButton != null) strip.ScrollControlIntoView(addButton);
        }

        private void ConfigureQueryMenu()
        {
            var pin = queryMenu.Items.Add("Pin", null, (sender, args) => TogglePin(menuTab));
            if (!previewOnly)
            {
                queryMenu.Items.Add("Save…", null, (sender, args) => SaveTab(menuTab));
                queryMenu.Items.Add("Rename…", null, (sender, args) => RenameTab(menuTab));
            }
            queryMenu.Items.Add(new ToolStripSeparator());
            queryMenu.Items.Add("Close tab", null, (sender, args) => CloseTab(menuTab));
            var closeOthers = queryMenu.Items.Add("Close all other tabs", null, (sender, args) =>
                CloseMany(tabs.Where(tab => tab != menuTab).ToArray(), menuTab,
                    previewOnly ? "Close all other preview tabs?" : "Close all other query tabs?"));
            queryMenu.Items.Add("Close all tabs", null, (sender, args) =>
                CloseMany(tabs.ToArray(), null, previewOnly ? "Close all preview tabs?" : "Close all query tabs?"));
            queryMenu.Opening += (sender, args) =>
            {
                var source = queryMenu.SourceControl;
                menuTab = tabs.FirstOrDefault(tab => source == tab.Header || source?.Parent == tab.Header);
                args.Cancel = menuTab == null;
                if (args.Cancel) return;
                pin.Text = menuTab.Pinned ? "Unpin" : "Pin";
                closeOthers.Enabled = tabs.Count > 1;
            };
        }

        private void SelectTab(QueryTab tab)
        {
            var previous = active;
            if (previous != tab)
            {
                if (previous != null) previous.Editor.Hide();
                active = tab;
                if (previous != null) StyleTab(previous);
                tab.Editor.Show();
                tab.Editor.BringToFront();
            }
            StyleTab(tab);
            strip.ScrollControlIntoView(tab.Header);
        }

        private void TogglePin(QueryTab tab)
        {
            tabs.Remove(tab);
            tab.Pinned = !tab.Pinned;
            var pinnedCount = tabs.Count(item => item.Pinned);
            tabs.Insert(tab.Pinned ? 0 : pinnedCount, tab);
            strip.Controls.SetChildIndex(tab.Header, tabs.IndexOf(tab));
            StyleTab(tab);
            SizeTabStrip();
        }

        internal static bool OutsideDragThreshold(Point start, Point current) =>
            Math.Abs(current.X - start.X) >= SystemInformation.DragSize.Width / 2 ||
            Math.Abs(current.Y - start.Y) >= SystemInformation.DragSize.Height / 2;

        private void MoveTab(QueryTab tab, Point screenPoint)
        {
            var point = strip.PointToClient(screenPoint);
            if (!strip.ClientRectangle.Contains(point)) return;
            tabs.Remove(tab);
            var index = tabs.FindIndex(item => point.X < item.Header.Left + item.Header.Width / 2);
            if (index < 0) index = tabs.Count;
            var pinnedCount = tabs.Count(item => item.Pinned);
            index = tab.Pinned ? Math.Min(index, pinnedCount) : Math.Max(index, pinnedCount);
            tabs.Insert(index, tab);
            strip.Controls.SetChildIndex(tab.Header, index);
        }

        private void CloseTab(QueryTab tab)
        {
            var index = tabs.IndexOf(tab);
            if (!previewOnly && !tab.IsSaved && AppMessageBox.Show(this, $"Close “{tab.Title.Text}” without saving?",
                "Close query", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            RemoveTabs(new[] { tab }, active == tab ? null : active, index);
        }

        private void CloseMany(QueryTab[] closing, QueryTab keep, string prompt)
        {
            if (closing.Length == 0) return;
            if (!previewOnly && closing.Any(tab => !tab.IsSaved))
                prompt += "\r\n\r\nUnsaved scripts will be lost.";
            if (AppMessageBox.Show(this, prompt, "Close queries", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                RemoveTabs(closing, keep, 0);
        }

        private void RemoveTabs(QueryTab[] closing, QueryTab keep, int index)
        {
            foreach (var tab in closing)
            {
                if (active == tab) active = null;
                tabs.Remove(tab);
                tab.Editor.Dispose();
                tab.Header.Dispose();
            }
            if (tabs.Count == 0)
            {
                if (previewOnly)
                {
                    bar.Hide();
                    if (emptyPrompt != null) emptyPrompt.Visible = true;
                }
                else AddTab();
            }
            else SelectTab(keep ?? tabs[Math.Min(index, tabs.Count - 1)]);
            SizeTabStrip();
            if (previewOnly && tabs.Count == 0) Emptied?.Invoke(this, EventArgs.Empty);
        }

        private void SaveTab(QueryTab tab)
        {
            if (tab.SavedPath != null)
            {
                SaveScriptFile(tab, tab.SavedPath);
                return;
            }

            var invalidChars = Path.GetInvalidFileNameChars();
            var name = new string(tab.Title.Text.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray());
            using (var dialog = new SaveFileDialog
            {
                Filter = "DAX script (*.dax)|*.dax", DefaultExt = "dax", AddExtension = true,
                FileName = Path.ChangeExtension(name, ".dax"),
                RestoreDirectory = true
            })
            {
                dialog.FileOk += (sender, args) =>
                {
                    if (string.Equals(Path.GetExtension(dialog.FileName), ".dax", StringComparison.OrdinalIgnoreCase)) return;
                    args.Cancel = true;
                    AppMessageBox.Show(this, "Use the .dax extension for query scripts.", "Save query",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                };
                if (dialog.ShowDialog(this) == DialogResult.OK) SaveScriptFile(tab, dialog.FileName);
            }
        }

        private void SaveScriptFile(QueryTab tab, string path)
        {
            try
            {
                var script = tab.Editor.ScriptText;
                var firstSave = tab.SavedPath == null;
                if (tab.HasPendingRename)
                {
                    var renamedPath = Path.Combine(Path.GetDirectoryName(path), tab.Title.Text + Path.GetExtension(path));
                    if (!string.Equals(path, renamedPath, StringComparison.OrdinalIgnoreCase) && File.Exists(renamedPath))
                        throw new IOException($"A file named “{Path.GetFileName(renamedPath)}” already exists.");

                    if (script != tab.SavedScript)
                    {
                        File.WriteAllText(path, script);
                        tab.SavedScript = script;
                    }
                    File.Move(path, renamedPath);
                    path = renamedPath;
                }
                else File.WriteAllText(path, script);

                tab.SavedPath = path;
                tab.SavedScript = script;
                if (firstSave)
                {
                    tab.Title.Text = Path.GetFileNameWithoutExtension(path);
                    SizeTabStrip();
                    if (tab == active) strip.ScrollControlIntoView(tab.Header);
                }
                UpdateDirtyIndicator(tab);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                AppMessageBox.Show(this, error.Message, "Save query failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RenameTab(QueryTab tab)
        {
            var name = PromptForName(this, "Rename query", tab.Title.Text);
            if (name == null) return;
            if (tab.SavedPath != null && name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                AppMessageBox.Show(this, "Enter a name that can be used for a .dax file.", "Rename query",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            tab.Title.Text = name;
            UpdateDirtyIndicator(tab);
            SizeTabStrip();
        }

        internal static string PromptForName(IWin32Window owner, string title, string currentName)
        {
            using (var dialog = new Form
            {
                Text = title, ClientSize = new Size(360, 128), StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                AutoScaleMode = AutoScaleMode.Dpi
            })
            {
                var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(AppTheme.DialogPadding, 16, AppTheme.DialogPadding, 12) };
                var label = new Label { Text = "Query name", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 6) };
                var name = new ModernSearchBox("Query name") { Dock = DockStyle.Top, Height = AppTheme.InputHeight };
                name.Input.MaxLength = 100;
                name.Text = currentName ?? string.Empty;
                body.Controls.Add(name);
                body.Controls.Add(label);

                var footer = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(AppTheme.DialogPadding, 0, AppTheme.DialogPadding, 0) };
                var save = new ModernButton("Rename", primary: true) { DialogResult = DialogResult.OK };
                var cancel = new ModernButton("Cancel", primary: false) { DialogResult = DialogResult.Cancel };
                footer.Controls.AddRange(new Control[] { save, cancel });
                footer.Resize += (s, e) =>
                {
                    var btnH = AppTheme.InputHeight;
                    var y = (footer.Height - btnH) / 2;
                    var cw = Math.Max(76, cancel.PreferredWidth());
                    var sw = Math.Max(84, save.PreferredWidth());
                    cancel.SetBounds(footer.Width - footer.Padding.Right - cw, y, cw, btnH);
                    save.SetBounds(cancel.Left - 8 - sw, y, sw, btnH);
                };

                dialog.Controls.Add(body);
                dialog.Controls.Add(footer);
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                name.TextChanged += (sender, args) => save.Enabled = !string.IsNullOrWhiteSpace(name.Text);
                save.Enabled = !string.IsNullOrWhiteSpace(name.Text);

                AppTheme.Apply(dialog);
                dialog.BackColor = AppTheme.SurfaceBackColor;
                body.BackColor = AppTheme.SurfaceBackColor;
                label.BackColor = AppTheme.SurfaceBackColor;
                label.ForeColor = AppTheme.TextSecondaryColor;
                AppTheme.ApplyDialogFooter(footer);
                name.ApplyTheme();
                save.ApplyTheme();
                cancel.ApplyTheme();
                dialog.Shown += (s, e) => { name.Input.SelectAll(); name.Input.Focus(); };
                return dialog.ShowDialog(owner) == DialogResult.OK && !string.IsNullOrWhiteSpace(name.Text)
                    ? name.Text.Trim() : null;
            }
        }

        private void SizeTabStrip()
        {
            if (strip.Width < 1) return;
            var baseHeight = Math.Max(28, (int)Math.Round(AppTheme.SubTabBarHeight * DeviceDpi / 96.0));
            var needsScroll = tabs.Sum(tab => tab.Header.Width + tab.Header.Margin.Horizontal) +
                (addButton == null ? 0 : addButton.Width + addButton.Margin.Horizontal) > strip.Width;
            bar.Height = baseHeight + (needsScroll ? SystemInformation.HorizontalScrollBarHeight : 0);
        }

        private void StyleTab(QueryTab tab)
        {
            var selected = tab == active;
            tab.Header.Tag = selected;
            tab.Header.BackColor = TabBackColor(selected);
            StyleButton(tab.Title, selected);
            StyleButton(tab.Pin, selected);
            StyleButton(tab.Close, selected);
            StyleDirtyIndicator(tab.DirtyIndicator, selected);
            if (!previewOnly) UpdateDirtyIndicator(tab);
            tab.Pin.ForeColor = tab.Pinned && AppTheme.IsDark ? AppTheme.Accent : tab.Title.ForeColor;
            tab.Pin.AccessibleName = tab.Pinned ? "Unpin query" : "Pin query";
            tab.Pin.Invalidate();
            tab.Header.Invalidate();
            toolTip.SetToolTip(tab.Pin, tab.Pin.AccessibleName);
            tab.Pin.Visible = tab.Pinned;
            tab.Close.Visible = !tab.Pinned;
        }

        private void UpdateDirtyIndicator(QueryTab tab)
        {
            var wasVisible = tab.DirtyIndicator.Visible;
            tab.DirtyIndicator.Visible = !tab.IsSaved;
            if (tab.DirtyIndicator.Visible != wasVisible) SizeTabStrip();
        }

        internal static Label CreateDirtyIndicator() => new Label
        {
            Text = "●", TextAlign = ContentAlignment.MiddleCenter, Size = new Size(14, 24),
            Margin = Padding.Empty, AccessibleName = "Unsaved changes", Visible = false
        };

        internal static void StyleDirtyIndicator(Label indicator, bool selected)
        {
            indicator.BackColor = TabBackColor(selected);
            indicator.ForeColor = selected ? AppTheme.AccentColor : AppTheme.TextMutedColor;
        }

        internal static Color TabSeparatorColor => AppTheme.DividerColor;

        internal static void PaintSeparator(object sender, PaintEventArgs args)
        {
            var control = (Control)sender;
            var selected = control.Tag is bool isSelected && isSelected;
            if (selected)
            {
                using (var accent = new SolidBrush(AppTheme.AccentColor))
                    args.Graphics.FillRectangle(accent, 0, control.Height - 2, control.Width, 2);
            }
            else
            {
                using (var pen = new Pen(TabSeparatorColor))
                {
                    args.Graphics.DrawLine(pen, control.Width - 1, 6, control.Width - 1, control.Height - 7);
                    args.Graphics.DrawLine(pen, 0, control.Height - 1, control.Width - 1, control.Height - 1);
                }
            }
        }

        internal static Color TabBackColor(bool selected) => selected
            ? AppTheme.SurfaceBackColor
            : AppTheme.SubtleBackColor;

        internal static void StyleButton(Button button, bool selected = false)
        {
            button.BackColor = TabBackColor(selected);
            button.ForeColor = selected ? AppTheme.TextPrimaryColor : AppTheme.TextSecondaryColor;
            button.FlatAppearance.MouseOverBackColor = AppTheme.HoverBackColor;
            button.FlatAppearance.MouseDownBackColor = AppTheme.SelectionBackColor;
        }

        internal static Button HeaderButton(string text, string description) =>
            new NoFocusCueButton
            {
                Text = text, AccessibleName = description, FlatStyle = FlatStyle.Flat,
                Size = new Size(26, 26), Margin = Padding.Empty, UseVisualStyleBackColor = false,
                Cursor = Cursors.Hand
            };

        internal static FlowLayoutPanel CreateTabHeader()
        {
            var header = new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
                Margin = Padding.Empty, Padding = new Padding(0, 0, 1, 2)
            };
            header.Paint += PaintSeparator;
            return header;
        }

        internal static Button CreateTabTitle(string name) =>
            new TabTitleButton
            {
                Text = name, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat, MinimumSize = new Size(56, 26), MaximumSize = new Size(220, 26),
                AutoEllipsis = true, Margin = Padding.Empty, UseMnemonic = false, UseVisualStyleBackColor = false,
                Cursor = Cursors.Hand
            };

        private sealed class QueryTab
        {
            public readonly DaxQueryEditor Editor;
            public readonly Table SourceTable;
            public readonly FlowLayoutPanel Header = CreateTabHeader();
            public readonly Button Title;
            public readonly Label DirtyIndicator = CreateDirtyIndicator();
            public readonly Button Pin = HeaderButton(string.Empty, "Pin query");
            public readonly Button Close = HeaderButton("×", "Close query");
            public bool Pinned;
            public string SavedPath;
            public string SavedScript;
            public bool HasPendingRename => SavedPath != null &&
                !string.Equals(Title.Text, Path.GetFileNameWithoutExtension(SavedPath), StringComparison.Ordinal);
            public bool IsSaved => SavedPath != null && !HasPendingRename && Editor.ScriptText == SavedScript;

            public QueryTab(DaxQueryEditor editor, string name, Table sourceTable = null)
            {
                Editor = editor;
                SourceTable = sourceTable;
                Title = CreateTabTitle(name);
                Header.Controls.Add(Title);
                Header.Controls.Add(DirtyIndicator);
                Header.Controls.Add(Pin);
                Header.Controls.Add(Close);
                foreach (var button in new[] { Title, Pin, Close })
                    button.FlatAppearance.BorderSize = 0;
                Pin.Paint += (sender, args) =>
                {
                    var graphics = args.Graphics;
                    var state = graphics.Save();
                    try
                    {
                        graphics.TranslateTransform(Pin.Width / 2f, Pin.Height / 2f);
                        var scale = graphics.DpiX / 96f;
                        graphics.ScaleTransform(scale, scale);
                        using (var pen = new Pen(Pin.ForeColor, 1.25f))
                        {
                            graphics.DrawLines(pen, new[]
                            {
                                new PointF(-3, -5), new PointF(3, -5), new PointF(2, -1),
                                new PointF(4, 2), new PointF(-4, 2), new PointF(-2, -1), new PointF(-3, -5)
                            });
                            graphics.DrawLine(pen, 0, 2, 0, 6);
                        }
                    }
                    finally { graphics.Restore(state); }
                };
            }
        }

        private class NoFocusCueButton : Button
        {
            protected override bool ShowFocusCues => false;
        }

        private sealed class TabTitleButton : NoFocusCueButton
        {
            public TabTitleButton() => SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
        }
    }
}
