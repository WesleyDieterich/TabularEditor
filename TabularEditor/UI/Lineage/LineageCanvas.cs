using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using TabularEditor.TextServices;
using TabularEditor.TOMWrapper;
using TabularEditor.UIServices;

namespace TabularEditor.UI.Lineage
{
    internal sealed class LineageCanvas : Control
    {
        private const float MinZoom = 0.25f;
        private const float MaxZoom = 2.5f;
        private const float DragThreshold = 4f;

        private LineageGraph graph;
        private float zoom = 1f;
        private PointF pan = PointF.Empty;
        private LineageNode selectedNode;
        private LineageNode hoveredNode;

        private bool isPanning;
        private bool isDragOver;
        private LineageNode draggingNode;
        private Point lastMouse;
        private Point mouseDownPoint;
        private bool movedDuringDrag;

        private readonly LineagePreviewCard previewCard;
        private readonly ContextMenuStrip nodeMenu = new ContextMenuStrip();
        private LineageNode menuNode;

        private readonly Font titleFont;
        private readonly Font subtitleFont;
        private readonly Font badgeFont;
        private readonly Font emptyFont;

        public event Action<ITabularNamedObject> FocusObjectRequested;
        public event Action<IExpressionObject> EditObjectRequested;
        public event Action<IReadOnlyList<ITabularNamedObject>> ObjectsDropped;

        public LineageCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            Dock = DockStyle.Fill;
            AllowDrop = true;
            AccessibleName = "Object lineage diagram";
            AccessibleDescription = "Use arrow keys to pan, Page Up/Down to cycle nodes, Enter to inspect, Ctrl+Plus/Minus/0 to zoom, Shift+F10 for context menu.";

            titleFont = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9.25f);
            subtitleFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 8.5f);
            badgeFont = FormMain.CreateWorkspaceFont("Cascadia Mono", "Consolas", 8.25f);
            emptyFont = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 9.75f);

            previewCard = new LineagePreviewCard();
            previewCard.Visible = false;
            previewCard.CloseRequested += () => HidePreviewCard();
            previewCard.EditRequested += obj =>
            {
                HidePreviewCard();
                EditObjectRequested?.Invoke(obj);
            };
            previewCard.FocusLineageRequested += obj =>
            {
                HidePreviewCard();
                FocusObjectRequested?.Invoke(obj);
            };
            Controls.Add(previewCard);

            BuildNodeMenu();
            Disposed += (s, e) =>
            {
                titleFont.Dispose();
                subtitleFont.Dispose();
                badgeFont.Dispose();
                emptyFont.Dispose();
                nodeMenu.Dispose();
            };

            ApplyTheme();
        }

        private void BuildNodeMenu()
        {
            var miEdit = new ToolStripMenuItem("Edit in Expression Editor", ModernIcons.Get(IconKind.GoToDef), (s, e) =>
            {
                if (menuNode?.Target is IExpressionObject expr)
                {
                    HidePreviewCard();
                    EditObjectRequested?.Invoke(expr);
                }
            });
            var miFocus = new ToolStripMenuItem("Focus Lineage Here", ModernIcons.Get(IconKind.Focus), (s, e) =>
            {
                if (menuNode?.Target != null)
                {
                    HidePreviewCard();
                    FocusObjectRequested?.Invoke(menuNode.Target);
                }
            });
            var miCopy = new ToolStripMenuItem("Copy Expression", ModernIcons.Get(IconKind.Copy), (s, e) =>
            {
                var expr = menuNode?.ExpressionText;
                if (!string.IsNullOrEmpty(expr))
                    ClipboardHelper.TrySetText(expr);
            });
            var miSelectTree = new ToolStripMenuItem("Select in Model Explorer", ModernIcons.Get(IconKind.Find), (s, e) =>
            {
                if (menuNode?.Target != null)
                    UIController.Current?.Goto(menuNode.Target);
            });

            nodeMenu.Items.AddRange(new ToolStripItem[]
            {
                miEdit, miFocus, new ToolStripSeparator(), miCopy, miSelectTree
            });

            nodeMenu.Opening += (s, e) =>
            {
                if (menuNode == null) { e.Cancel = true; return; }
                miEdit.Image = ModernIcons.Get(IconKind.GoToDef);
                miFocus.Image = ModernIcons.Get(IconKind.Focus);
                miCopy.Image = ModernIcons.Get(IconKind.Copy);
                miSelectTree.Image = ModernIcons.Get(IconKind.Find);
                miEdit.Visible = menuNode.Target is IExpressionObject;
                miFocus.Visible = graph == null || !ReferenceEquals(menuNode, graph.Root);
                miCopy.Visible = menuNode.HasExpression;
                AppTheme.ApplyContextMenu(nodeMenu);
            };
        }

        public void SetGraph(LineageGraph newGraph, bool fitToView = true)
        {
            HidePreviewCard();
            graph = newGraph;
            selectedNode = newGraph?.Root;
            hoveredNode = null;
            if (fitToView)
                FitToView();
            else
                Invalidate();
        }

        public void FitToView()
        {
            HidePreviewCard();
            if (graph == null || graph.Nodes.Count == 0 || ClientSize.Width <= 20 || ClientSize.Height <= 20)
            {
                zoom = 1f;
                pan = new PointF(ClientSize.Width / 2f, ClientSize.Height / 2f);
                Invalidate();
                return;
            }

            var bounds = graph.GetBounds();
            const float margin = 48f;
            var availW = Math.Max(40f, ClientSize.Width - margin * 2f);
            var availH = Math.Max(40f, ClientSize.Height - margin * 2f);
            var scaleX = availW / Math.Max(1f, bounds.Width);
            var scaleY = availH / Math.Max(1f, bounds.Height);
            zoom = Math.Max(MinZoom, Math.Min(1.05f, Math.Min(scaleX, scaleY)));

            var centerX = bounds.Left + bounds.Width / 2f;
            var centerY = bounds.Top + bounds.Height / 2f;
            pan = new PointF(
                ClientSize.Width / 2f - centerX * zoom,
                ClientSize.Height / 2f - centerY * zoom);
            Invalidate();
        }

        public void ApplyTheme()
        {
            BackColor = AppTheme.IsDark ? AppTheme.Window : Color.FromArgb(248, 249, 251);
            previewCard.ApplyTheme();
            AppTheme.ApplyContextMenu(nodeMenu);
            Invalidate();
        }

        public void HidePreviewCard()
        {
            if (previewCard.Visible)
                previewCard.Visible = false;
        }

        private PointF ScreenToWorld(Point pt) => new PointF((pt.X - pan.X) / zoom, (pt.Y - pan.Y) / zoom);

        private Point WorldToScreen(PointF pt) => new Point((int)Math.Round(pt.X * zoom + pan.X), (int)Math.Round(pt.Y * zoom + pan.Y));

        private LineageNode HitTestNode(Point screenPt)
        {
            if (graph == null) return null;
            var world = ScreenToWorld(screenPt);
            for (var i = graph.Nodes.Count - 1; i >= 0; i--)
            {
                if (graph.Nodes[i].Bounds.Contains(world))
                    return graph.Nodes[i];
            }
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            mouseDownPoint = e.Location;
            lastMouse = e.Location;
            movedDuringDrag = false;

            var hit = HitTestNode(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                menuNode = hit;
                if (hit != null)
                {
                    selectedNode = hit;
                    Invalidate();
                    nodeMenu.Show(this, e.Location);
                }
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                if (hit != null)
                {
                    draggingNode = hit;
                    selectedNode = hit;
                    Invalidate();
                }
                else
                {
                    HidePreviewCard();
                    selectedNode = null;
                    isPanning = true;
                    Cursor = Cursors.SizeAll;
                    Invalidate();
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var dx = e.X - lastMouse.X;
            var dy = e.Y - lastMouse.Y;

            if (!movedDuringDrag && (Math.Abs(e.X - mouseDownPoint.X) > DragThreshold || Math.Abs(e.Y - mouseDownPoint.Y) > DragThreshold))
            {
                movedDuringDrag = true;
                if (draggingNode != null || isPanning)
                    HidePreviewCard();
            }

            if (draggingNode != null && movedDuringDrag)
            {
                draggingNode.Position = new PointF(draggingNode.Position.X + dx / zoom, draggingNode.Position.Y + dy / zoom);
                draggingNode.HasManualPosition = true;
                lastMouse = e.Location;
                Invalidate();
                return;
            }

            if (isPanning)
            {
                pan = new PointF(pan.X + dx, pan.Y + dy);
                lastMouse = e.Location;
                Invalidate();
                return;
            }

            lastMouse = e.Location;
            var hit = HitTestNode(e.Location);
            if (!ReferenceEquals(hit, hoveredNode))
            {
                hoveredNode = hit;
                Cursor = hit != null ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var clickedNode = draggingNode;
            draggingNode = null;

            if (isPanning)
            {
                isPanning = false;
                Cursor = Cursors.Default;
            }

            if (e.Button == MouseButtons.Left && clickedNode != null && !movedDuringDrag)
            {
                selectedNode = clickedNode;
                if (clickedNode.HasExpression)
                    ShowPreviewCardFor(clickedNode);
                else
                    HidePreviewCard();
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            var hit = HitTestNode(e.Location);
            if (hit == null) return;

            if (hit.Target is IExpressionObject expr)
            {
                HidePreviewCard();
                EditObjectRequested?.Invoke(expr);
            }
            else if (graph == null || !ReferenceEquals(hit, graph.Root))
            {
                HidePreviewCard();
                FocusObjectRequested?.Invoke(hit.Target);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (graph == null || graph.Nodes.Count == 0) return;

            HidePreviewCard();
            var factor = e.Delta > 0 ? 1.12f : 1f / 1.12f;
            var nextZoom = Math.Max(MinZoom, Math.Min(MaxZoom, zoom * factor));
            if (Math.Abs(nextZoom - zoom) < 0.0001f) return;

            var worldBefore = ScreenToWorld(e.Location);
            zoom = nextZoom;
            pan = new PointF(
                e.X - worldBefore.X * zoom,
                e.Y - worldBefore.Y * zoom);
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override bool IsInputKey(Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            if (key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down ||
                key == Keys.PageUp || key == Keys.PageDown)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            const float panStep = 60f;
            switch (e.KeyCode)
            {
                case Keys.Escape:
                    if (!previewCard.Visible) return;
                    HidePreviewCard();
                    break;
                case Keys.Left:
                    if (e.Control) CycleSelectedNode(-1);
                    else { pan = new PointF(pan.X + panStep, pan.Y); Invalidate(); }
                    break;
                case Keys.Right:
                    if (e.Control) CycleSelectedNode(1);
                    else { pan = new PointF(pan.X - panStep, pan.Y); Invalidate(); }
                    break;
                case Keys.Up:
                    pan = new PointF(pan.X, pan.Y + panStep);
                    Invalidate();
                    break;
                case Keys.Down:
                    pan = new PointF(pan.X, pan.Y - panStep);
                    Invalidate();
                    break;
                case Keys.PageDown:
                    CycleSelectedNode(1);
                    break;
                case Keys.PageUp:
                    CycleSelectedNode(-1);
                    break;
                case Keys.Add:
                case Keys.Oemplus:
                    if (!e.Control) return;
                    ZoomAroundCenter(1.25f);
                    break;
                case Keys.Subtract:
                case Keys.OemMinus:
                    if (!e.Control) return;
                    ZoomAroundCenter(0.8f);
                    break;
                case Keys.D0:
                case Keys.NumPad0:
                    if (!e.Control) return;
                    FitToView();
                    break;
                case Keys.Enter:
                case Keys.Space:
                    if (selectedNode == null) return;
                    ShowPreviewCardFor(selectedNode);
                    break;
                case Keys.Apps:
                case Keys.F10 when e.Shift:
                    if (selectedNode == null) return;
                    menuNode = selectedNode;
                    var pt = WorldToScreen(new PointF(
                        selectedNode.Bounds.Left + selectedNode.Bounds.Width / 2f,
                        selectedNode.Bounds.Top + selectedNode.Bounds.Height / 2f));
                    AppTheme.ApplyContextMenu(nodeMenu);
                    nodeMenu.Show(this, new Point(
                        Math.Max(8, Math.Min(ClientSize.Width - 8, (int)pt.X)),
                        Math.Max(8, Math.Min(ClientSize.Height - 8, (int)pt.Y))));
                    break;
                default:
                    return;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        private void ZoomAroundCenter(float factor)
        {
            var nextZoom = Math.Max(MinZoom, Math.Min(MaxZoom, zoom * factor));
            if (Math.Abs(nextZoom - zoom) < 0.001f) return;
            var cx = ClientSize.Width / 2f;
            var cy = ClientSize.Height / 2f;
            var worldX = (cx - pan.X) / zoom;
            var worldY = (cy - pan.Y) / zoom;
            zoom = nextZoom;
            pan = new PointF(cx - worldX * zoom, cy - worldY * zoom);
            HidePreviewCard();
            Invalidate();
        }

        private void CycleSelectedNode(int delta)
        {
            if (graph == null || graph.Nodes.Count == 0) return;
            var idx = selectedNode != null ? graph.Nodes.IndexOf(selectedNode) : -1;
            var nextIdx = idx < 0
                ? (delta > 0 ? 0 : graph.Nodes.Count - 1)
                : (idx + delta + graph.Nodes.Count) % graph.Nodes.Count;
            selectedNode = graph.Nodes[nextIdx];
            var centerX = selectedNode.Bounds.Left + selectedNode.Bounds.Width / 2f;
            var centerY = selectedNode.Bounds.Top + selectedNode.Bounds.Height / 2f;
            pan = new PointF(ClientSize.Width / 2f - centerX * zoom, ClientSize.Height / 2f - centerY * zoom);
            HidePreviewCard();
            Invalidate();
        }

        private void ShowPreviewCardFor(LineageNode node)
        {
            var canFocus = graph != null && !ReferenceEquals(node, graph.Root);
            previewCard.ShowNode(node, canFocus);

            var nodeRightTop = WorldToScreen(new PointF(node.Bounds.Right, node.Bounds.Top));
            var nodeLeftTop = WorldToScreen(new PointF(node.Bounds.Left, node.Bounds.Top));
            const int gap = 12;

            var x = nodeRightTop.X + gap;
            if (x + previewCard.Width > ClientSize.Width - 10)
                x = nodeLeftTop.X - previewCard.Width - gap;
            x = Math.Max(10, Math.Min(x, Math.Max(10, ClientSize.Width - previewCard.Width - 10)));

            var y = Math.Max(10, Math.Min(nodeRightTop.Y, Math.Max(10, ClientSize.Height - previewCard.Height - 10)));
            previewCard.Location = new Point(x, y);
            previewCard.Visible = true;
            previewCard.BringToFront();
        }

        protected override void OnDragEnter(DragEventArgs drgevent)
        {
            base.OnDragEnter(drgevent);
            var dragged = GetDroppableTreeObjects();
            if (dragged.Count > 0)
            {
                drgevent.Effect = DragDropEffects.Copy;
                isDragOver = true;
                Invalidate();
            }
            else
            {
                drgevent.Effect = DragDropEffects.None;
            }
        }

        protected override void OnDragOver(DragEventArgs drgevent)
        {
            base.OnDragOver(drgevent);
            var dragged = GetDroppableTreeObjects();
            drgevent.Effect = dragged.Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            if (isDragOver)
            {
                isDragOver = false;
                Invalidate();
            }
        }

        protected override void OnDragDrop(DragEventArgs drgevent)
        {
            base.OnDragDrop(drgevent);
            isDragOver = false;
            var dragged = GetDroppableTreeObjects();
            if (dragged.Count > 0)
                ObjectsDropped?.Invoke(dragged);
            Invalidate();
        }

        private static List<ITabularNamedObject> GetDroppableTreeObjects()
        {
            var objs = UIController.Current?.TreeDragObjects;
            if (objs == null || objs.Count == 0) return new List<ITabularNamedObject>();
            return objs
                .Where(o => o != null && !o.IsRemoved && (o is IDaxObject || o is NamedExpression))
                .ToList();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var dark = AppTheme.IsDark;
            g.Clear(BackColor);

            DrawBackgroundGrid(g, dark);

            if (graph == null || graph.Nodes.Count == 0)
            {
                var msg = "Drag a measure, column, or table here from the Model Explorer\n— or right-click an object and choose \"Object Lineage\".";
                var rect = new Rectangle(24, 24, Math.Max(10, ClientSize.Width - 48), Math.Max(10, ClientSize.Height - 48));
                TextRenderer.DrawText(g, msg, emptyFont, rect, SystemInformation.HighContrast ? SystemColors.WindowText : dark ? AppTheme.Muted : AppTheme.LightMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                if (isDragOver) DrawDropHighlight(g);
                if (Focused && ShowFocusCues)
                {
                    using (var pen = new Pen(AppTheme.AccentColor, 2f))
                        g.DrawRectangle(pen, 1, 1, Math.Max(1, ClientSize.Width - 3), Math.Max(1, ClientSize.Height - 3));
                }
                return;
            }

            var focusNode = selectedNode ?? hoveredNode;
            HashSet<LineageNode> connectedNodes = null;
            if (focusNode != null)
            {
                connectedNodes = new HashSet<LineageNode> { focusNode };
                foreach (var edge in graph.Edges)
                {
                    if (ReferenceEquals(edge.From, focusNode)) connectedNodes.Add(edge.To);
                    else if (ReferenceEquals(edge.To, focusNode)) connectedNodes.Add(edge.From);
                }
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            var saved = g.Save();
            g.TranslateTransform(pan.X, pan.Y);
            g.ScaleTransform(zoom, zoom);

            // Compute distributed start/end ports so multiple edges never overlap on the same card side
            var ports = ComputeEdgePorts(graph);

            // Draw non-highlighted edges first, then highlighted edges on top
            foreach (var drawHighlighted in new[] { false, true })
            {
                foreach (var edge in graph.Edges)
                {
                    var highlighted = focusNode != null && (ReferenceEquals(edge.From, focusNode) || ReferenceEquals(edge.To, focusNode));
                    if (highlighted != drawHighlighted) continue;
                    var dimmed = focusNode != null && !highlighted;
                    var (startPt, endPt) = ports[edge];
                    DrawEdge(g, edge, startPt, endPt, dark, highlighted, dimmed);
                }
            }

            // Draw nodes
            foreach (var node in graph.Nodes)
            {
                var isSelected = ReferenceEquals(node, selectedNode);
                var isHovered = ReferenceEquals(node, hoveredNode);
                var dimmed = connectedNodes != null && !connectedNodes.Contains(node);
                DrawNode(g, node, dark, isSelected, isHovered, dimmed);
            }

            g.Restore(saved);
            if (isDragOver) DrawDropHighlight(g);
            if (Focused && ShowFocusCues)
            {
                using (var pen = new Pen(AppTheme.AccentColor, 2f))
                    g.DrawRectangle(pen, 1, 1, Math.Max(1, ClientSize.Width - 3), Math.Max(1, ClientSize.Height - 3));
            }
        }

        private void DrawDropHighlight(Graphics g)
        {
            using (var pen = new Pen(AppTheme.AccentColor, 2f) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(pen, 3, 3, Math.Max(1, ClientSize.Width - 7), Math.Max(1, ClientSize.Height - 7));
        }

        private void DrawBackgroundGrid(Graphics g, bool dark)
        {
            var step = 24f * zoom;
            if (step < 12f) return;

            var dotColor = dark ? Color.FromArgb(46, 53, 63) : Color.FromArgb(224, 229, 236);
            var offsetX = ((pan.X % step) + step) % step;
            var offsetY = ((pan.Y % step) + step) % step;

            using (var brush = new SolidBrush(dotColor))
            {
                for (var x = offsetX; x < ClientSize.Width; x += step)
                {
                    for (var y = offsetY; y < ClientSize.Height; y += step)
                    {
                        g.FillRectangle(brush, x, y, 1.5f, 1.5f);
                    }
                }
            }
        }

        private static Dictionary<LineageEdge, (PointF Start, PointF End)> ComputeEdgePorts(LineageGraph g)
        {
            var startY = new Dictionary<LineageEdge, float>();
            var endY = new Dictionary<LineageEdge, float>();

            foreach (var group in g.Edges.GroupBy(e => e.From))
            {
                var node = group.Key;
                var list = group
                    .OrderBy(e => (!e.IsCircular && !e.From.HasManualPosition && !e.To.HasManualPosition && e.Waypoints.Count > 0)
                        ? e.Waypoints[0].Y
                        : e.To.Bounds.Top + e.To.Bounds.Height / 2f)
                    .ToList();
                var ys = DistributePortY(node.Bounds, list.Count);
                for (var i = 0; i < list.Count; i++)
                    startY[list[i]] = ys[i];
            }

            foreach (var group in g.Edges.GroupBy(e => e.To))
            {
                var node = group.Key;
                var list = group
                    .OrderBy(e => (!e.IsCircular && !e.From.HasManualPosition && !e.To.HasManualPosition && e.Waypoints.Count > 0)
                        ? e.Waypoints[e.Waypoints.Count - 1].Y
                        : e.From.Bounds.Top + e.From.Bounds.Height / 2f)
                    .ToList();
                var ys = DistributePortY(node.Bounds, list.Count);
                for (var i = 0; i < list.Count; i++)
                    endY[list[i]] = ys[i];
            }

            var result = new Dictionary<LineageEdge, (PointF Start, PointF End)>(g.Edges.Count);
            foreach (var edge in g.Edges)
            {
                var sy = startY.TryGetValue(edge, out var y1) ? y1 : edge.From.Bounds.Top + edge.From.Bounds.Height / 2f;
                var ey = endY.TryGetValue(edge, out var y2) ? y2 : edge.To.Bounds.Top + edge.To.Bounds.Height / 2f;
                result[edge] = (
                    new PointF(edge.From.Bounds.Right, sy),
                    new PointF(edge.To.Bounds.Left, ey));
            }
            return result;
        }

        private static float[] DistributePortY(RectangleF bounds, int count)
        {
            var ys = new float[count];
            if (count <= 0) return ys;
            if (count == 1)
            {
                ys[0] = bounds.Top + bounds.Height / 2f;
                return ys;
            }

            var pad = Math.Min(14f, bounds.Height * 0.25f);
            var top = bounds.Top + pad;
            var bottom = bounds.Bottom - pad;
            var step = (bottom - top) / (count - 1);
            for (var i = 0; i < count; i++)
                ys[i] = top + i * step;
            return ys;
        }

        private static void DrawEdge(Graphics g, LineageEdge edge, PointF start, PointF end, bool dark, bool highlighted, bool dimmed)
        {
            Color lineColor;
            if (edge.IsCircular)
                lineColor = Color.FromArgb(dimmed ? 90 : 220, 235, 95, 90);
            else if (highlighted)
                lineColor = AppTheme.AccentColor;
            else
                lineColor = dark
                    ? Color.FromArgb(dimmed ? 55 : 150, 145, 160, 178)
                    : Color.FromArgb(dimmed ? 60 : 165, 110, 124, 140);

            using (var pen = new Pen(lineColor, highlighted ? 2.1f : 1.35f))
            {
                if (edge.IsCircular)
                    pen.DashStyle = DashStyle.Dash;

                var useWaypoints = !edge.IsCircular &&
                    !edge.From.HasManualPosition &&
                    !edge.To.HasManualPosition &&
                    edge.Waypoints.Count >= 2;

                if (useWaypoints)
                {
                    using (var path = new GraphicsPath())
                    {
                        var current = start;
                        for (var i = 0; i < edge.Waypoints.Count; i += 2)
                        {
                            var laneIn = edge.Waypoints[i];
                            var laneOut = (i + 1 < edge.Waypoints.Count) ? edge.Waypoints[i + 1] : laneIn;

                            var dx = Math.Max(22f, Math.Abs(laneIn.X - current.X) * 0.5f);
                            path.AddBezier(
                                current,
                                new PointF(current.X + dx, current.Y),
                                new PointF(laneIn.X - dx, laneIn.Y),
                                laneIn);

                            if (Math.Abs(laneOut.X - laneIn.X) > 0.5f || Math.Abs(laneOut.Y - laneIn.Y) > 0.5f)
                                path.AddLine(laneIn, laneOut);

                            current = laneOut;
                        }

                        var finalDx = Math.Max(22f, Math.Abs(end.X - current.X) * 0.5f);
                        path.AddBezier(
                            current,
                            new PointF(current.X + finalDx, current.Y),
                            new PointF(end.X - finalDx, end.Y),
                            end);

                        g.DrawPath(pen, path);
                    }
                }
                else
                {
                    var dx = Math.Max(42f, Math.Abs(end.X - start.X) * 0.45f);
                    var c1 = new PointF(start.X + dx, start.Y);
                    var c2 = new PointF(end.X - dx, end.Y);
                    g.DrawBezier(pen, start, c1, c2, end);
                }
            }

            // Arrowhead at end
            const float arrowLen = 7f;
            const float arrowHalfW = 3.5f;
            var arrowPts = new[]
            {
                end,
                new PointF(end.X - arrowLen, end.Y - arrowHalfW),
                new PointF(end.X - arrowLen, end.Y + arrowHalfW)
            };
            using (var brush = new SolidBrush(lineColor))
                g.FillPolygon(brush, arrowPts);
        }

        private void DrawNode(Graphics g, LineageNode node, bool dark, bool isSelected, bool isHovered, bool dimmed)
        {
            var rect = Rectangle.Round(node.Bounds);
            var alpha = dimmed ? 130 : 255;

            var highContrast = SystemInformation.HighContrast;
            var cardBg = highContrast
                ? (isSelected ? SystemColors.Highlight : SystemColors.Window)
                : dark
                    ? (isSelected ? Color.FromArgb(alpha, 46, 56, 68) : isHovered ? Color.FromArgb(alpha, 42, 49, 58) : Color.FromArgb(alpha, 35, 40, 47))
                    : (isSelected ? Color.FromArgb(alpha, 236, 244, 253) : isHovered ? Color.FromArgb(alpha, 243, 246, 251) : Color.FromArgb(alpha, 255, 255, 255));

            var borderColor = node.IsRoot || isSelected
                ? Color.FromArgb(alpha, AppTheme.AccentColor)
                : highContrast
                    ? SystemColors.WindowText
                    : dark
                        ? Color.FromArgb(alpha, AppTheme.ControlBorderColor)
                    : Color.FromArgb(alpha, AppTheme.LightBorder);

            var accent = Color.FromArgb(alpha, GetKindColor(node.Kind, dark));

            using (var path = AppTheme.CreateRoundedRect(rect, 6))
            {
                using (var fill = new SolidBrush(cardBg))
                    g.FillPath(fill, path);

                // Left accent stripe clipped to rounded card
                var clip = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                using (var stripe = new SolidBrush(accent))
                    g.FillRectangle(stripe, rect.Left, rect.Top, 4, rect.Height);
                g.Restore(clip);

                using (var pen = new Pen(borderColor, node.IsRoot || isSelected ? 1.8f : 1f))
                    g.DrawPath(pen, path);
            }

            // Title & subtitle
            var titleColor = highContrast
                ? (isSelected ? SystemColors.HighlightText : SystemColors.WindowText)
                : Color.FromArgb(alpha, dark ? AppTheme.Text : SystemColors.ControlText);
            var subColor = highContrast
                ? (isSelected ? SystemColors.HighlightText : SystemColors.WindowText)
                : Color.FromArgb(alpha, dark ? AppTheme.Muted : AppTheme.LightMuted);

            var badgeWidth = node.HasExpression ? 34 : 0;
            var titleRect = new RectangleF(rect.Left + 12, rect.Top + 8, rect.Width - 20 - badgeWidth, 20);
            var subRect = new RectangleF(rect.Left + 12, rect.Top + 30, rect.Width - 20, 18);

            using (var titleBrush = new SolidBrush(titleColor))
            using (var subBrush = new SolidBrush(subColor))
            using (var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(node.Title, titleFont, titleBrush, titleRect, fmt);
                g.DrawString(node.Subtitle, subtitleFont, subBrush, subRect, fmt);
            }

            // Code badge on nodes with expression
            if (node.HasExpression)
            {
                var badgeRect = new Rectangle(rect.Right - 36, rect.Top + 7, 28, 17);
                var badgeBg = highContrast
                    ? (isSelected ? SystemColors.Window : SystemColors.Control)
                    : dark ? Color.FromArgb(alpha, 50, 59, 70) : Color.FromArgb(alpha, 232, 238, 246);
                var badgeFg = highContrast
                    ? SystemColors.WindowText
                    : Color.FromArgb(alpha, dark ? AppTheme.Accent : AppTheme.LightAccent);
                using (var bPath = AppTheme.CreateRoundedRect(badgeRect, 3))
                using (var bFill = new SolidBrush(badgeBg))
                using (var bText = new SolidBrush(badgeFg))
                using (var bFmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(bFill, bPath);
                    g.DrawString(node.IsDaxExpression ? "DAX" : "M", badgeFont, bText, badgeRect, bFmt);
                }
            }
        }

        private static Color GetKindColor(LineageNodeKind kind, bool dark)
        {
            switch (kind)
            {
                case LineageNodeKind.Measure:
                    return dark ? Color.FromArgb(245, 176, 65) : Color.FromArgb(217, 130, 11);
                case LineageNodeKind.CalculatedColumn:
                case LineageNodeKind.CalculatedTable:
                    return dark ? Color.FromArgb(179, 136, 255) : Color.FromArgb(124, 77, 255);
                case LineageNodeKind.Column:
                    return dark ? Color.FromArgb(79, 195, 247) : Color.FromArgb(2, 136, 209);
                case LineageNodeKind.Table:
                    return dark ? Color.FromArgb(92, 156, 230) : Color.FromArgb(0, 103, 192);
                case LineageNodeKind.SharedExpression:
                    return dark ? Color.FromArgb(77, 182, 172) : Color.FromArgb(0, 137, 123);
                case LineageNodeKind.Partition:
                    return dark ? Color.FromArgb(102, 187, 106) : Color.FromArgb(46, 125, 50);
                default:
                    return dark ? AppTheme.Muted : AppTheme.LightMuted;
            }
        }
    }

    internal sealed class LineagePreviewCard : Panel
    {
        private readonly Panel headerPanel;
        private readonly Label lblTitle;
        private readonly Button btnClose;
        private readonly ScintillaCodeEditor codeEditor;
        private readonly Panel footerPanel;
        private readonly ModernButton btnCopy;
        private readonly ModernButton btnEdit;
        private readonly ModernButton btnFocus;
        private readonly Timer copyFeedbackTimer = new Timer { Interval = 1300 };

        private LineageNode currentNode;
        private int highlightGen;

        public event Action CloseRequested;
        public event Action<IExpressionObject> EditRequested;
        public event Action<ITabularNamedObject> FocusLineageRequested;

        public LineagePreviewCard()
        {
            Size = new Size(460, 270);
            Padding = new Padding(1);
            Font = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 9f);

            headerPanel = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(10, 0, 6, 0) };
            lblTitle = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Font = FormMain.CreateWorkspaceFont("Segoe UI Semibold", "Segoe UI", 9f)
            };
            btnClose = new Button
            {
                Text = "×",
                Dock = DockStyle.Right,
                Width = 28,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Font = new Font("Segoe UI", 11f)
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.Click += (s, e) => CloseRequested?.Invoke();
            headerPanel.Controls.Add(lblTitle);
            headerPanel.Controls.Add(btnClose);

            codeEditor = new ScintillaCodeEditor
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                WordWrap = true,
                CaretLineVisible = false,
                Font = FormMain.CreateWorkspaceFont("Cascadia Mono", "Consolas", 9.25f)
            };

            footerPanel = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(8, 6, 8, 6) };
            btnCopy = new ModernButton("Copy", primary: false) { IconKind = IconKind.Copy, Width = 86, Height = 28, Dock = DockStyle.Left };
            btnCopy.Click += OnCopyClick;

            btnFocus = new ModernButton("Focus Lineage", primary: false) { IconKind = IconKind.Focus, Width = 128, Height = 28, Dock = DockStyle.Left };
            btnFocus.Click += (s, e) =>
            {
                if (currentNode?.Target != null)
                    FocusLineageRequested?.Invoke(currentNode.Target);
            };

            btnEdit = new ModernButton("Edit in Expression Editor", primary: true) { IconKind = IconKind.GoToDef, Width = 192, Height = 28, Dock = DockStyle.Right };
            btnEdit.Click += (s, e) =>
            {
                if (currentNode?.Target is IExpressionObject expr)
                    EditRequested?.Invoke(expr);
            };

            var spacer = new Panel { Dock = DockStyle.Left, Width = 6 };
            footerPanel.Controls.Add(btnEdit);
            footerPanel.Controls.Add(btnFocus);
            footerPanel.Controls.Add(spacer);
            footerPanel.Controls.Add(btnCopy);

            var inner = new Panel { Dock = DockStyle.Fill };
            inner.Controls.Add(codeEditor);
            inner.Controls.Add(headerPanel);
            inner.Controls.Add(footerPanel);
            Controls.Add(inner);

            copyFeedbackTimer.Tick += (s, e) =>
            {
                copyFeedbackTimer.Stop();
                btnCopy.Text = "Copy";
            };

            Disposed += (s, e) =>
            {
                copyFeedbackTimer.Stop();
                copyFeedbackTimer.Dispose();
            };

            ApplyTheme();
        }

        public void ShowNode(LineageNode node, bool canFocusLineage)
        {
            currentNode = node;
            var expr = node.ExpressionText ?? string.Empty;

            lblTitle.Text = $"{node.Title}  ·  {node.Subtitle}";
            btnFocus.Visible = canFocusLineage;
            btnEdit.Visible = node.Target is IExpressionObject;
            btnCopy.Text = "Copy";
            copyFeedbackTimer.Stop();
            UpdateFooterButtonSizes();

            codeEditor.EditorLanguage = node.IsDaxExpression ? EditorLanguage.Dax : EditorLanguage.Plain;
            codeEditor.Text = expr;
            codeEditor.GotoPosition(0);

            if (node.IsDaxExpression && !string.IsNullOrEmpty(expr))
            {
                var gen = ++highlightGen;
                _ = ExpressionParser.SyntaxHighlightAsync(
                    codeEditor,
                    expr,
                    Preferences.Current.UseSemicolonsAsSeparators,
                    Preferences.Current.ShowColorDecorators,
                    () => gen != highlightGen);
            }

            // Adapt card height and width cleanly to content and DPI
            var lineCount = Math.Max(3, Math.Min(16, expr.Split('\n').Length));
            var desiredHeight = 34 + 38 + 18 + lineCount * 18;
            var minFooterW = btnCopy.Width + (btnFocus.Visible ? btnFocus.Width + 6 : 0) + (btnEdit.Visible ? btnEdit.Width + 12 : 0) + 24;
            var desiredWidth = Math.Max((int)Math.Round(470 * DeviceDpi / 96.0), minFooterW);
            Size = new Size(desiredWidth, Math.Max(180, Math.Min(360, desiredHeight)));
        }

        private void UpdateFooterButtonSizes()
        {
            btnCopy.Width = btnCopy.PreferredWidth();
            btnFocus.Width = btnFocus.PreferredWidth();
            btnEdit.Width = btnEdit.PreferredWidth();
        }

        private void OnCopyClick(object sender, EventArgs e)
        {
            var expr = currentNode?.ExpressionText;
            if (string.IsNullOrEmpty(expr)) return;
            if (ClipboardHelper.TrySetText(expr))
            {
                btnCopy.Text = "Copied!";
                btnCopy.Width = btnCopy.PreferredWidth();
                copyFeedbackTimer.Stop();
                copyFeedbackTimer.Start();
            }
        }

        public void ApplyTheme()
        {
            var dark = AppTheme.IsDark;
            BackColor = AppTheme.AccentColor;
            headerPanel.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            footerPanel.BackColor = dark ? AppTheme.Surface : AppTheme.LightSurface;
            lblTitle.ForeColor = dark ? AppTheme.Text : SystemColors.ControlText;

            btnClose.BackColor = headerPanel.BackColor;
            btnClose.ForeColor = dark ? AppTheme.Muted : AppTheme.LightMuted;
            btnClose.FlatAppearance.MouseOverBackColor = dark ? AppTheme.Raised : AppTheme.LightHover;

            btnCopy.ApplyTheme();
            btnFocus.ApplyTheme();
            btnEdit.ApplyTheme();

            codeEditor.ApplyTheme();
        }
    }
}
