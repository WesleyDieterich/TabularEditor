using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;
using TabularEditor.UI.Tree;

namespace TabularEditor.UI
{
    internal enum IconKind
    {
        OpenFile,
        OpenDatabase,
        Save,
        SavePending,
        SaveToDB,
        SaveToDBPending,
        SaveFolder,
        SaveFolderPending,
        PendingChanges,
        PendingChangesActive,
        Deploy,
        Delete,
        Accept,
        Cancel,
        FormatDax,
        GoToDef,
        Find,
        Replace,
        Comment,
        Uncomment,
        Back,
        Forward,
        Run,
        Add,
        Filter,
        FlatList,
        SearchParent,
        SearchChild,
        ExpandAll,
        CollapseAll,
        SortAlpha,
        Hidden,
        AllObjectTypes,
        InfoColumns,
        Cut,
        Copy,
        Paste,
        Bpa,
        Undo,
        Redo,
        User,
        SignOut,
        Refresh,
        Update,
        Clear,
        ExportExcel,
        FitView,
        AutoLayout,
        ZoomIn,
        ZoomOut,
        Swap,
        Compare,
        Scan,
        Details,
        History,
        Expand,
        Focus,
        CodeScript,
        Repair,
        // Model tree icons
        Folder,
        FolderOpen,
        FolderCalc,
        FolderOpenCalc,
        FolderCalendar,
        FolderOpenCalendar,
        Table,
        CalcTable,
        TimeTable,
        CalcTimeTable,
        CalcGroupTable,
        Column,
        CalcColumn,
        FieldColumn,
        Measure,
        Calculator,
        Hierarchy,
        Level,
        Cube,
        Relationship,
        DataSource,
        Partition,
        Role,
        Perspective,
        Culture,
        Kpi,
        Function,
        Calendar,
        WarningBadge,
        QuestionBadge
    }

    internal static class ModernIcons
    {
        internal static readonly object GeneratedTag = new object();
        private static readonly Dictionary<(IconKind Kind, bool Dark, int Size, int? TintArgb), Bitmap> Cache =
            new Dictionary<(IconKind, bool, int, int?), Bitmap>();

        private struct Palette
        {
            public Color Neutral;
            public Color Muted;
            public Color Blue;
            public Color Amber;
            public Color Green;
            public Color Red;
            public Color Purple;
            public Color Teal;
            public Color Surface;
        }

        private static Palette GetPalette(bool dark) => dark
            ? new Palette
            {
                Neutral = Color.FromArgb(212, 220, 230),
                Muted = Color.FromArgb(143, 160, 181),
                Blue = Color.FromArgb(107, 182, 255),
                Amber = Color.FromArgb(234, 184, 92),
                Green = Color.FromArgb(92, 201, 138),
                Red = Color.FromArgb(236, 108, 108),
                Purple = Color.FromArgb(182, 149, 248),
                Teal = Color.FromArgb(90, 200, 200),
                Surface = AppTheme.Window
            }
            : new Palette
            {
                Neutral = Color.FromArgb(59, 70, 84),
                Muted = Color.FromArgb(110, 123, 139),
                Blue = Color.FromArgb(0, 103, 192),
                Amber = Color.FromArgb(194, 130, 10),
                Green = Color.FromArgb(16, 124, 65),
                Red = Color.FromArgb(196, 43, 28),
                Purple = Color.FromArgb(116, 77, 169),
                Teal = Color.FromArgb(3, 131, 135),
                Surface = SystemColors.Window
            };

        internal static Bitmap Get(IconKind kind, int size = 16) => Get(kind, size, null);

        internal static Bitmap Get(IconKind kind, int size, Color? colorOverride)
        {
            var dark = AppTheme.IsDark;
            var effectiveOverride = colorOverride.HasValue && !colorOverride.Value.IsEmpty ? colorOverride : null;
            var key = (kind, dark, size, effectiveOverride?.ToArgb());
            if (Cache.TryGetValue(key, out var cached))
                return cached;

            var bmp = Render(kind, dark, size, effectiveOverride);
            bmp.Tag = GeneratedTag;
            Cache[key] = bmp;
            return bmp;
        }

        internal static Bitmap GetTreeIcon(int iconIndex, int size = 16)
        {
            if (TryMapTreeIcon(iconIndex, out var kind))
                return Get(kind, size);
            return null;
        }

        internal static bool TryMapTreeIcon(int iconIndex, out IconKind kind)
        {
            switch (iconIndex)
            {
                case TabularIcons.ICON_FOLDER: kind = IconKind.Folder; return true;
                case TabularIcons.ICON_FOLDEROPEN: kind = IconKind.FolderOpen; return true;
                case TabularIcons.ICON_FOLDERCALC: kind = IconKind.FolderCalc; return true;
                case TabularIcons.ICON_FOLDEROPENCALC: kind = IconKind.FolderOpenCalc; return true;
                case TabularIcons.ICON_FOLDERCALENDAR: kind = IconKind.FolderCalendar; return true;
                case TabularIcons.ICON_FOLDEROPENCALENDAR: kind = IconKind.FolderOpenCalendar; return true;
                case TabularIcons.ICON_TABLE: kind = IconKind.Table; return true;
                case TabularIcons.ICON_CALCTABLE: kind = IconKind.CalcTable; return true;
                case TabularIcons.ICON_TIMETABLE: kind = IconKind.TimeTable; return true;
                case TabularIcons.ICON_CALCTIMETABLE: kind = IconKind.CalcTimeTable; return true;
                case TabularIcons.ICON_TABLECALC: kind = IconKind.CalcGroupTable; return true;
                case TabularIcons.ICON_COLUMN: kind = IconKind.Column; return true;
                case TabularIcons.ICON_CALCCOLUMN: kind = IconKind.CalcColumn; return true;
                case TabularIcons.ICON_FIELDCOLUMN:
                case TabularIcons.ICON_FIELD: kind = IconKind.FieldColumn; return true;
                case TabularIcons.ICON_MEASURE: kind = IconKind.Measure; return true;
                case TabularIcons.ICON_CALCULATOR: kind = IconKind.Calculator; return true;
                case TabularIcons.ICON_HIERARCHY: kind = IconKind.Hierarchy; return true;
                case TabularIcons.ICON_LEVEL: kind = IconKind.Level; return true;
                case TabularIcons.ICON_CUBE: kind = IconKind.Cube; return true;
                case TabularIcons.ICON_LINK: kind = IconKind.Relationship; return true;
                case TabularIcons.ICON_DATASOURCE:
                case TabularIcons.ICON_DATABASE: kind = IconKind.DataSource; return true;
                case TabularIcons.ICON_PARTITION: kind = IconKind.Partition; return true;
                case TabularIcons.ICON_ROLE: kind = IconKind.Role; return true;
                case TabularIcons.ICON_PERSPECTIVE: kind = IconKind.Perspective; return true;
                case TabularIcons.ICON_CULTURE:
                case TabularIcons.ICON_TRANSLATION: kind = IconKind.Culture; return true;
                case TabularIcons.ICON_KPI: kind = IconKind.Kpi; return true;
                case TabularIcons.ICON_EFFECTS: kind = IconKind.Function; return true;
                case TabularIcons.ICON_CALENDAR: kind = IconKind.Calendar; return true;
                case TabularIcons.ICON_WARNING: kind = IconKind.WarningBadge; return true;
                case TabularIcons.ICON_QUESTION: kind = IconKind.QuestionBadge; return true;
                default:
                    if (iconIndex >= TabularIcons.ICON_LEVEL1 && iconIndex <= TabularIcons.ICON_LEVEL12)
                    {
                        kind = IconKind.Level;
                        return true;
                    }
                    kind = default;
                    return false;
            }
        }

        private static Bitmap Render(IconKind kind, bool dark, int size, Color? colorOverride = null)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            var p = colorOverride.HasValue
                ? new Palette
                {
                    Neutral = colorOverride.Value,
                    Muted = colorOverride.Value,
                    Blue = colorOverride.Value,
                    Amber = colorOverride.Value,
                    Green = colorOverride.Value,
                    Red = colorOverride.Value,
                    Purple = colorOverride.Value,
                    Teal = colorOverride.Value,
                    Surface = Color.Transparent
                }
                : GetPalette(dark);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                // Pixel-aligned orthogonal grid icons stay razor-sharp without fractional boost.
                var isPixelAligned = kind == IconKind.Table || kind == IconKind.CalcTable ||
                    kind == IconKind.TimeTable || kind == IconKind.CalcTimeTable ||
                    kind == IconKind.CalcGroupTable || kind == IconKind.Column ||
                    kind == IconKind.CalcColumn || kind == IconKind.FieldColumn;

                var baseScale = size / 16f;
                if (isPixelAligned)
                {
                    if (size != 16) g.ScaleTransform(baseScale, baseScale);
                }
                else
                {
                    var glyphBoost = (kind == IconKind.WarningBadge || kind == IconKind.QuestionBadge) ? 1.0f : 1.14f;
                    g.TranslateTransform(size / 2f, size / 2f);
                    g.ScaleTransform(baseScale * glyphBoost, baseScale * glyphBoost);
                    g.TranslateTransform(-8f, -8f);
                }

                DrawGlyph(g, kind, p);
            }
            return bmp;
        }

        private static Pen Stroke(Color color, float width = 1.35f) =>
            new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        private static void DrawGlyph(Graphics g, IconKind kind, Palette p)
        {
            switch (kind)
            {
                case IconKind.OpenFile:
                    DrawOpenFolder(g, p.Amber);
                    break;
                case IconKind.FolderOpen:
                    DrawFolder(g, p.Amber, open: true);
                    break;
                case IconKind.Folder:
                    DrawFolder(g, p.Amber, open: false);
                    break;
                case IconKind.FolderCalc:
                    DrawFolder(g, p.Purple, open: false);
                    break;
                case IconKind.FolderOpenCalc:
                    DrawFolder(g, p.Purple, open: true);
                    break;
                case IconKind.FolderCalendar:
                    DrawFolder(g, p.Teal, open: false);
                    break;
                case IconKind.FolderOpenCalendar:
                    DrawFolder(g, p.Teal, open: true);
                    break;
                case IconKind.OpenDatabase:
                    DrawCube(g, p.Teal, p.Blue);
                    break;
                case IconKind.Cube:
                    DrawCube(g, p.Blue, p.Teal);
                    break;
                case IconKind.Save:
                    DrawSave(g, p.Neutral, p.Muted, p.Surface, pending: false, pendingDot: p.Amber);
                    break;
                case IconKind.SavePending:
                    DrawSave(g, p.Blue, p.Neutral, p.Surface, pending: true, pendingDot: p.Amber);
                    break;
                case IconKind.SaveToDB:
                    DrawSave(g, p.Neutral, p.Muted, p.Surface, pending: false, pendingDot: p.Amber, subAccent: p.Teal);
                    break;
                case IconKind.SaveToDBPending:
                    DrawSave(g, p.Blue, p.Neutral, p.Surface, pending: true, pendingDot: p.Amber, subAccent: p.Teal);
                    break;
                case IconKind.SaveFolder:
                    DrawSave(g, p.Neutral, p.Muted, p.Surface, pending: false, pendingDot: p.Amber, subAccent: p.Amber);
                    break;
                case IconKind.SaveFolderPending:
                    DrawSave(g, p.Blue, p.Neutral, p.Surface, pending: true, pendingDot: p.Amber, subAccent: p.Amber);
                    break;
                case IconKind.PendingChanges:
                    DrawPendingChanges(g, p.Neutral, p.Muted, p.Surface, active: false, dotColor: p.Amber);
                    break;
                case IconKind.PendingChangesActive:
                    DrawPendingChanges(g, p.Blue, p.Neutral, p.Surface, active: true, dotColor: p.Amber);
                    break;
                case IconKind.Deploy:
                    DrawDeploy(g, p.Blue, p.Teal);
                    break;
                case IconKind.Delete:
                    DrawDelete(g, p.Red);
                    break;
                case IconKind.Accept:
                    using (var pen = Stroke(p.Green, 1.8f))
                    {
                        g.DrawLines(pen, new[] { new PointF(2.8f, 8.4f), new PointF(6.4f, 12.0f), new PointF(13.2f, 4.4f) });
                    }
                    break;
                case IconKind.Cancel:
                    using (var pen = Stroke(p.Red, 1.7f))
                    {
                        g.DrawLine(pen, 4.0f, 4.0f, 12.0f, 12.0f);
                        g.DrawLine(pen, 12.0f, 4.0f, 4.0f, 12.0f);
                    }
                    break;
                case IconKind.FormatDax:
                    DrawFormatDax(g, p.Neutral, p.Purple);
                    break;
                case IconKind.GoToDef:
                    DrawGoToDef(g, p.Neutral, p.Blue);
                    break;
                case IconKind.Find:
                    using (var pen = Stroke(p.Neutral, 1.4f))
                    {
                        g.DrawEllipse(pen, 2.5f, 2.5f, 8.2f, 8.2f);
                        g.DrawLine(pen, 9.6f, 9.6f, 13.5f, 13.5f);
                    }
                    break;
                case IconKind.Replace:
                    DrawReplace(g, p.Neutral, p.Blue);
                    break;
                case IconKind.Comment:
                    DrawComment(g, p.Neutral, p.Green, uncomment: false);
                    break;
                case IconKind.Uncomment:
                    DrawComment(g, p.Neutral, p.Muted, uncomment: true);
                    break;
                case IconKind.Back:
                    using (var pen = Stroke(p.Neutral, 1.5f))
                    {
                        g.DrawLine(pen, 12.5f, 8f, 3.8f, 8f);
                        g.DrawLines(pen, new[] { new PointF(7.2f, 4.4f), new PointF(3.5f, 8f), new PointF(7.2f, 11.6f) });
                    }
                    break;
                case IconKind.Forward:
                    using (var pen = Stroke(p.Neutral, 1.5f))
                    {
                        g.DrawLine(pen, 3.5f, 8f, 12.2f, 8f);
                        g.DrawLines(pen, new[] { new PointF(8.8f, 4.4f), new PointF(12.5f, 8f), new PointF(8.8f, 11.6f) });
                    }
                    break;
                case IconKind.Run:
                    using (var brush = new SolidBrush(p.Green))
                        g.FillPolygon(brush, new[] { new PointF(4.2f, 2.8f), new PointF(13.2f, 8f), new PointF(4.2f, 13.2f) });
                    break;
                case IconKind.Add:
                    using (var pen = Stroke(p.Blue, 1.7f))
                    {
                        g.DrawLine(pen, 8f, 3.2f, 8f, 12.8f);
                        g.DrawLine(pen, 3.2f, 8f, 12.8f, 8f);
                    }
                    break;
                case IconKind.Update:
                    using (var pen = Stroke(p.Green, 1.4f))
                    {
                        g.DrawEllipse(pen, 2.2f, 2.2f, 11.6f, 11.6f);
                        g.DrawLine(pen, 8f, 4.8f, 8f, 10.6f);
                        g.DrawLines(pen, new[] { new PointF(5.6f, 8.4f), new PointF(8f, 10.9f), new PointF(10.4f, 8.4f) });
                    }
                    break;
                case IconKind.Filter:
                    using (var pen = Stroke(p.Neutral, 1.3f))
                    {
                        g.DrawPolygon(pen, new[]
                        {
                            new PointF(2.2f, 3.2f), new PointF(13.8f, 3.2f),
                            new PointF(9.4f, 8.2f), new PointF(9.4f, 12.8f),
                            new PointF(6.6f, 11.4f), new PointF(6.6f, 8.2f)
                        });
                    }
                    break;
                case IconKind.FlatList:
                    using (var pen = Stroke(p.Neutral, 1.4f))
                    {
                        g.DrawLine(pen, 3f, 4.2f, 13f, 4.2f);
                        g.DrawLine(pen, 3f, 8f, 13f, 8f);
                        g.DrawLine(pen, 3f, 11.8f, 13f, 11.8f);
                    }
                    break;
                case IconKind.SearchParent:
                    DrawBranch(g, p.Blue, p.Neutral, parentMode: true);
                    break;
                case IconKind.SearchChild:
                    DrawBranch(g, p.Blue, p.Neutral, parentMode: false);
                    break;
                case IconKind.ExpandAll:
                    using (var pen = Stroke(p.Neutral, 1.4f))
                    {
                        g.DrawLines(pen, new[] { new PointF(4f, 4.5f), new PointF(8f, 8.2f), new PointF(12f, 4.5f) });
                        g.DrawLines(pen, new[] { new PointF(4f, 8.8f), new PointF(8f, 12.5f), new PointF(12f, 8.8f) });
                    }
                    break;
                case IconKind.CollapseAll:
                    using (var pen = Stroke(p.Neutral, 1.4f))
                    {
                        g.DrawLines(pen, new[] { new PointF(4f, 7.5f), new PointF(8f, 3.8f), new PointF(12f, 7.5f) });
                        g.DrawLines(pen, new[] { new PointF(4f, 11.8f), new PointF(8f, 8.1f), new PointF(12f, 11.8f) });
                    }
                    break;
                case IconKind.SortAlpha:
                    using (var pen = Stroke(p.Neutral, 1.35f))
                    {
                        g.DrawLine(pen, 4.5f, 3f, 4.5f, 13f);
                        g.DrawLines(pen, new[] { new PointF(2.5f, 10.8f), new PointF(4.5f, 13f), new PointF(6.5f, 10.8f) });
                        g.DrawLine(pen, 9f, 4.5f, 13.5f, 4.5f);
                        g.DrawLine(pen, 9f, 8f, 12.3f, 8f);
                        g.DrawLine(pen, 9f, 11.5f, 11f, 11.5f);
                    }
                    break;
                case IconKind.Hidden:
                    using (var pen = Stroke(p.Muted, 1.3f))
                    {
                        g.DrawArc(pen, 2f, 4.5f, 12f, 7f, 180, 180);
                        g.DrawArc(pen, 2f, 4.5f, 12f, 7f, 0, 180);
                        g.DrawEllipse(pen, 6.4f, 6.4f, 3.2f, 3.2f);
                        g.DrawLine(pen, 3f, 13f, 13f, 3f);
                    }
                    break;
                case IconKind.AllObjectTypes:
                    using (var pen = Stroke(p.Neutral, 1.25f))
                    {
                        g.DrawRectangle(pen, 2.5f, 2.5f, 4.5f, 4.5f);
                        g.DrawRectangle(pen, 9f, 2.5f, 4.5f, 4.5f);
                        g.DrawRectangle(pen, 2.5f, 9f, 4.5f, 4.5f);
                        g.DrawRectangle(pen, 9f, 9f, 4.5f, 4.5f);
                    }
                    break;
                case IconKind.InfoColumns:
                    using (var pen = Stroke(p.Neutral, 1.25f))
                    {
                        g.DrawRectangle(pen, 2.2f, 3f, 11.6f, 10f);
                        g.DrawLine(pen, 6.2f, 3f, 6.2f, 13f);
                        g.DrawLine(pen, 10f, 3f, 10f, 13f);
                    }
                    break;
                case IconKind.Cut:
                    using (var pen = Stroke(p.Neutral, 1.3f))
                    {
                        g.DrawEllipse(pen, 2.6f, 10f, 3.2f, 3.2f);
                        g.DrawEllipse(pen, 10.2f, 10f, 3.2f, 3.2f);
                        g.DrawLine(pen, 5.2f, 10.6f, 11.6f, 2.8f);
                        g.DrawLine(pen, 10.8f, 10.6f, 4.4f, 2.8f);
                    }
                    break;
                case IconKind.Copy:
                    using (var pen = Stroke(p.Neutral, 1.25f))
                    {
                        g.DrawRectangle(pen, 5.4f, 5f, 7.6f, 8.6f);
                        g.DrawLines(pen, new[] { new PointF(5.4f, 11f), new PointF(3f, 11f), new PointF(3f, 2.4f), new PointF(10.5f, 2.4f), new PointF(10.5f, 5f) });
                    }
                    break;
                case IconKind.Clear:
                    using (var pen = Stroke(p.Neutral, 1.3f))
                    {
                        g.DrawEllipse(pen, 2.5f, 2.5f, 11f, 11f);
                        g.DrawLine(pen, 5.6f, 5.6f, 10.4f, 10.4f);
                        g.DrawLine(pen, 10.4f, 5.6f, 5.6f, 10.4f);
                    }
                    break;
                case IconKind.ExportExcel:
                    using (var pen = Stroke(p.Green, 1.3f))
                    {
                        g.DrawRectangle(pen, 2.2f, 2.6f, 8.6f, 10.8f);
                        g.DrawLine(pen, 2.2f, 6.2f, 10.8f, 6.2f);
                        g.DrawLine(pen, 5.6f, 6.2f, 5.6f, 13.4f);
                    }
                    using (var pen = Stroke(p.Blue, 1.35f))
                    {
                        g.DrawLine(pen, 8.5f, 9.6f, 13.8f, 9.6f);
                        g.DrawLines(pen, new[] { new PointF(11.6f, 7.4f), new PointF(13.8f, 9.6f), new PointF(11.6f, 11.8f) });
                    }
                    break;
                case IconKind.FitView:
                    using (var pen = Stroke(p.Neutral, 1.35f))
                    {
                        g.DrawLines(pen, new[] { new PointF(2.5f, 5.6f), new PointF(2.5f, 2.5f), new PointF(5.6f, 2.5f) });
                        g.DrawLines(pen, new[] { new PointF(10.4f, 2.5f), new PointF(13.5f, 2.5f), new PointF(13.5f, 5.6f) });
                        g.DrawLines(pen, new[] { new PointF(2.5f, 10.4f), new PointF(2.5f, 13.5f), new PointF(5.6f, 13.5f) });
                        g.DrawLines(pen, new[] { new PointF(10.4f, 13.5f), new PointF(13.5f, 13.5f), new PointF(13.5f, 10.4f) });
                    }
                    break;
                case IconKind.AutoLayout:
                    using (var pen = Stroke(p.Blue, 1.25f))
                    {
                        g.DrawRectangle(pen, 5.6f, 2.2f, 4.8f, 3.2f);
                        g.DrawRectangle(pen, 2.2f, 10.4f, 4.4f, 3.2f);
                        g.DrawRectangle(pen, 9.4f, 10.4f, 4.4f, 3.2f);
                    }
                    using (var pen = Stroke(p.Neutral, 1.2f))
                    {
                        g.DrawLine(pen, 8f, 5.4f, 8f, 8f);
                        g.DrawLine(pen, 4.4f, 8f, 11.6f, 8f);
                        g.DrawLine(pen, 4.4f, 8f, 4.4f, 10.4f);
                        g.DrawLine(pen, 11.6f, 8f, 11.6f, 10.4f);
                    }
                    break;
                case IconKind.ZoomIn:
                    using (var pen = Stroke(p.Neutral, 1.35f))
                    {
                        g.DrawLine(pen, 8f, 3.5f, 8f, 12.5f);
                        g.DrawLine(pen, 3.5f, 8f, 12.5f, 8f);
                    }
                    break;
                case IconKind.ZoomOut:
                    using (var pen = Stroke(p.Neutral, 1.35f))
                    {
                        g.DrawLine(pen, 3.5f, 8f, 12.5f, 8f);
                    }
                    break;
                case IconKind.Swap:
                    using (var pen = Stroke(p.Neutral, 1.35f))
                    {
                        g.DrawLine(pen, 3f, 5.6f, 13f, 5.6f);
                        g.DrawLines(pen, new[] { new PointF(10.5f, 3.4f), new PointF(13f, 5.6f), new PointF(10.5f, 7.8f) });
                        g.DrawLine(pen, 13f, 10.4f, 3f, 10.4f);
                        g.DrawLines(pen, new[] { new PointF(5.5f, 8.2f), new PointF(3f, 10.4f), new PointF(5.5f, 12.6f) });
                    }
                    break;
                case IconKind.Compare:
                    using (var pen = Stroke(p.Blue, 1.25f))
                    {
                        g.DrawRectangle(pen, 2.2f, 2.8f, 4.8f, 10.4f);
                        g.DrawRectangle(pen, 9f, 2.8f, 4.8f, 10.4f);
                    }
                    using (var pen = Stroke(p.Neutral, 1.15f))
                    {
                        g.DrawLine(pen, 3.5f, 6f, 5.7f, 6f);
                        g.DrawLine(pen, 3.5f, 8.6f, 5.7f, 8.6f);
                        g.DrawLine(pen, 10.3f, 6f, 12.5f, 6f);
                        g.DrawLine(pen, 10.3f, 8.6f, 12.5f, 8.6f);
                    }
                    break;
                case IconKind.Scan:
                    using (var pen = Stroke(p.Blue, 1.35f))
                    {
                        g.DrawEllipse(pen, 2.6f, 2.6f, 8.2f, 8.2f);
                        g.DrawLine(pen, 9.6f, 9.6f, 13.4f, 13.4f);
                    }
                    using (var pen = Stroke(p.Neutral, 1.15f))
                    {
                        g.DrawLine(pen, 5f, 6.7f, 8.4f, 6.7f);
                        g.DrawLine(pen, 6.7f, 5f, 6.7f, 8.4f);
                    }
                    break;
                case IconKind.Details:
                    using (var pen = Stroke(p.Neutral, 1.25f))
                    {
                        g.DrawRectangle(pen, 2.8f, 2.4f, 10.4f, 11.2f);
                        g.DrawLine(pen, 5f, 5.6f, 11f, 5.6f);
                        g.DrawLine(pen, 5f, 8.2f, 11f, 8.2f);
                        g.DrawLine(pen, 5f, 10.8f, 8.8f, 10.8f);
                    }
                    break;
                case IconKind.History:
                    using (var pen = Stroke(p.Neutral, 1.35f))
                    {
                        g.DrawArc(pen, 2.8f, 2.8f, 10.4f, 10.4f, -150, 290);
                        g.DrawLines(pen, new[] { new PointF(2.6f, 3.4f), new PointF(2.8f, 6.6f), new PointF(6f, 6.4f) });
                        g.DrawLine(pen, 8f, 5.4f, 8f, 8.2f);
                        g.DrawLine(pen, 8f, 8.2f, 10.2f, 9.6f);
                    }
                    break;
                case IconKind.Expand:
                    using (var pen = Stroke(p.Neutral, 1.35f))
                    {
                        g.DrawLine(pen, 9.2f, 6.8f, 13.2f, 2.8f);
                        g.DrawLines(pen, new[] { new PointF(9.8f, 2.8f), new PointF(13.2f, 2.8f), new PointF(13.2f, 6.2f) });
                        g.DrawLine(pen, 6.8f, 9.2f, 2.8f, 13.2f);
                        g.DrawLines(pen, new[] { new PointF(2.8f, 9.8f), new PointF(2.8f, 13.2f), new PointF(6.2f, 13.2f) });
                    }
                    break;
                case IconKind.Focus:
                    using (var pen = Stroke(p.Blue, 1.3f))
                    {
                        g.DrawEllipse(pen, 4f, 4f, 8f, 8f);
                        g.DrawLine(pen, 8f, 2f, 8f, 4.4f);
                        g.DrawLine(pen, 8f, 11.6f, 8f, 14f);
                        g.DrawLine(pen, 2f, 8f, 4.4f, 8f);
                        g.DrawLine(pen, 11.6f, 8f, 14f, 8f);
                    }
                    break;
                case IconKind.CodeScript:
                    using (var pen = Stroke(p.Blue, 1.35f))
                    {
                        g.DrawLines(pen, new[] { new PointF(5.4f, 4.4f), new PointF(2.2f, 8f), new PointF(5.4f, 11.6f) });
                        g.DrawLines(pen, new[] { new PointF(10.6f, 4.4f), new PointF(13.8f, 8f), new PointF(10.6f, 11.6f) });
                    }
                    using (var pen = Stroke(p.Neutral, 1.25f))
                        g.DrawLine(pen, 9.2f, 3.6f, 6.8f, 12.4f);
                    break;
                case IconKind.Repair:
                    using (var pen = Stroke(p.Amber, 1.45f))
                    {
                        g.DrawArc(pen, 8.2f, 2.2f, 5.4f, 5.4f, -15, 255);
                        g.DrawLine(pen, 8.8f, 7.2f, 3.0f, 13.0f);
                    }
                    break;
                case IconKind.Paste:
                    using (var pen = Stroke(p.Neutral, 1.25f))
                    {
                        g.DrawRectangle(pen, 3f, 3.8f, 10f, 10f);
                        g.DrawRectangle(pen, 5.8f, 2.2f, 4.4f, 2.4f);
                    }
                    break;
                case IconKind.Bpa:
                    using (var pen = Stroke(p.Neutral, 1.25f))
                    {
                        g.DrawRectangle(pen, 3f, 3.2f, 10f, 10.6f);
                        g.DrawRectangle(pen, 5.8f, 1.8f, 4.4f, 2.2f);
                    }
                    using (var pen = Stroke(p.Green, 1.4f))
                        g.DrawLines(pen, new[] { new PointF(5.4f, 8.8f), new PointF(7.4f, 10.8f), new PointF(10.8f, 6.8f) });
                    break;
                case IconKind.Undo:
                    using (var pen = Stroke(p.Neutral, 1.4f))
                    {
                        g.DrawArc(pen, 4f, 5.2f, 8.6f, 7.2f, 240, 210);
                        g.DrawLines(pen, new[] { new PointF(6.2f, 3.2f), new PointF(3.5f, 5.6f), new PointF(6.4f, 7.8f) });
                    }
                    break;
                case IconKind.Redo:
                    using (var pen = Stroke(p.Neutral, 1.4f))
                    {
                        g.DrawArc(pen, 3.4f, 5.2f, 8.6f, 7.2f, 90, 210);
                        g.DrawLines(pen, new[] { new PointF(9.8f, 3.2f), new PointF(12.5f, 5.6f), new PointF(9.6f, 7.8f) });
                    }
                    break;
                case IconKind.User:
                    using (var pen = Stroke(p.Blue, 1.35f))
                    {
                        g.DrawEllipse(pen, 5.4f, 2.4f, 5.2f, 5.2f);
                        g.DrawArc(pen, 2.8f, 9.2f, 10.4f, 6.2f, 180, 180);
                    }
                    break;
                case IconKind.SignOut:
                    using (var pen = Stroke(p.Neutral, 1.35f))
                        g.DrawLines(pen, new[] { new PointF(8.6f, 3f), new PointF(3.4f, 3f), new PointF(3.4f, 13f), new PointF(8.6f, 13f) });
                    using (var pen = Stroke(p.Red, 1.4f))
                    {
                        g.DrawLine(pen, 6.6f, 8f, 13.2f, 8f);
                        g.DrawLines(pen, new[] { new PointF(10.6f, 5.4f), new PointF(13.3f, 8f), new PointF(10.6f, 10.6f) });
                    }
                    break;
                case IconKind.Refresh:
                    using (var pen = Stroke(p.Neutral, 1.4f))
                    {
                        g.DrawArc(pen, 3f, 3f, 10f, 10f, 35, 290);
                        g.DrawLines(pen, new[] { new PointF(10.6f, 2.6f), new PointF(13.2f, 4.6f), new PointF(10.4f, 6.2f) });
                    }
                    break;

                // Model tree glyphs
                case IconKind.Table:
                    DrawTable(g, p.Blue, p.Neutral, p.Muted, p.Surface, badge: null);
                    break;
                case IconKind.CalcTable:
                    DrawTable(g, p.Purple, p.Neutral, p.Muted, p.Surface, badge: p.Amber);
                    break;
                case IconKind.TimeTable:
                    DrawTable(g, p.Teal, p.Neutral, p.Muted, p.Surface, badge: p.Green);
                    break;
                case IconKind.CalcTimeTable:
                    DrawTable(g, p.Teal, p.Neutral, p.Muted, p.Surface, badge: p.Amber);
                    break;
                case IconKind.CalcGroupTable:
                    DrawTable(g, p.Purple, p.Neutral, p.Muted, p.Surface, badge: p.Purple);
                    break;
                case IconKind.Column:
                    DrawColumn(g, p.Blue, p.Surface, calc: false);
                    break;
                case IconKind.CalcColumn:
                    DrawColumn(g, p.Amber, p.Surface, calc: true);
                    break;
                case IconKind.FieldColumn:
                    DrawColumn(g, p.Purple, p.Surface, calc: false);
                    break;
                case IconKind.Measure:
                    DrawSigma(g, p.Amber);
                    break;
                case IconKind.Calculator:
                    DrawCalculator(g, p.Purple, p.Neutral);
                    break;
                case IconKind.Hierarchy:
                    DrawHierarchy(g, p.Teal, p.Neutral);
                    break;
                case IconKind.Level:
                    using (var pen = Stroke(p.Teal, 1.4f))
                    {
                        g.DrawLine(pen, 4f, 4f, 4f, 10f);
                        g.DrawLine(pen, 4f, 10f, 8.5f, 10f);
                    }
                    using (var brush = new SolidBrush(p.Blue))
                        g.FillRectangle(brush, 8.5f, 8.2f, 4.5f, 3.6f);
                    break;
                case IconKind.Relationship:
                    DrawRelationship(g, p.Blue, p.Neutral);
                    break;
                case IconKind.DataSource:
                    DrawDatabase(g, p.Teal);
                    break;
                case IconKind.Partition:
                    DrawPartition(g, p.Blue, p.Teal);
                    break;
                case IconKind.Role:
                    DrawShield(g, p.Green);
                    break;
                case IconKind.Perspective:
                    using (var pen = Stroke(p.Purple, 1.35f))
                    {
                        g.DrawArc(pen, 2f, 4.2f, 12f, 7.6f, 180, 180);
                        g.DrawArc(pen, 2f, 4.2f, 12f, 7.6f, 0, 180);
                    }
                    using (var brush = new SolidBrush(p.Purple))
                        g.FillEllipse(brush, 6.2f, 6.2f, 3.6f, 3.6f);
                    break;
                case IconKind.Culture:
                    using (var pen = Stroke(p.Blue, 1.25f))
                    {
                        g.DrawEllipse(pen, 2.4f, 2.4f, 11.2f, 11.2f);
                        g.DrawEllipse(pen, 5.4f, 2.4f, 5.2f, 11.2f);
                        g.DrawLine(pen, 2.6f, 8f, 13.4f, 8f);
                    }
                    break;
                case IconKind.Kpi:
                    using (var pen = Stroke(p.Neutral, 1.25f))
                        g.DrawRectangle(pen, 5.2f, 2f, 5.6f, 12f);
                    using (var red = new SolidBrush(p.Red))
                        g.FillEllipse(red, 6.8f, 3.3f, 2.4f, 2.4f);
                    using (var amber = new SolidBrush(p.Amber))
                        g.FillEllipse(amber, 6.8f, 6.8f, 2.4f, 2.4f);
                    using (var green = new SolidBrush(p.Green))
                        g.FillEllipse(green, 6.8f, 10.3f, 2.4f, 2.4f);
                    break;
                case IconKind.Function:
                    DrawFx(g, p.Purple);
                    break;
                case IconKind.Calendar:
                    DrawCalendar(g, p.Teal, p.Neutral);
                    break;
                case IconKind.WarningBadge:
                    using (var fill = new SolidBrush(p.Red))
                        g.FillPolygon(fill, new[] { new PointF(11.5f, 6.8f), new PointF(15.4f, 14.8f), new PointF(7.6f, 14.8f) });
                    using (var pen = Stroke(Color.White, 1.25f))
                        g.DrawLine(pen, 11.5f, 9.4f, 11.5f, 11.8f);
                    using (var dot = new SolidBrush(Color.White))
                        g.FillEllipse(dot, 10.8f, 12.7f, 1.4f, 1.4f);
                    break;
                case IconKind.QuestionBadge:
                    using (var fill = new SolidBrush(p.Blue))
                        g.FillEllipse(fill, 7.4f, 7.4f, 7.8f, 7.8f);
                    using (var pen = Stroke(Color.White, 1.15f))
                    {
                        g.DrawArc(pen, 9.9f, 8.9f, 2.8f, 2.4f, 190, 230);
                        g.DrawLine(pen, 11.3f, 11.2f, 11.3f, 12.1f);
                    }
                    using (var dot = new SolidBrush(Color.White))
                        g.FillEllipse(dot, 10.65f, 12.9f, 1.3f, 1.3f);
                    break;
            }
        }

        private static void DrawOpenFolder(Graphics g, Color color)
        {
            var back = new[]
            {
                new PointF(2.0f, 3.6f), new PointF(5.9f, 3.6f), new PointF(7.2f, 5.1f),
                new PointF(12.6f, 5.1f), new PointF(12.6f, 7.2f), new PointF(2.0f, 7.2f)
            };
            var front = new[]
            {
                new PointF(3.2f, 7.1f), new PointF(14.0f, 7.1f), new PointF(12.7f, 12.6f), new PointF(2.0f, 12.6f)
            };

            using (var backFill = new SolidBrush(Color.FromArgb(30, color)))
            using (var frontFill = new SolidBrush(Color.FromArgb(62, color)))
            using (var pen = Stroke(color, 1.15f))
            {
                g.FillPolygon(backFill, back);
                g.DrawLines(pen, new[]
                {
                    new PointF(2.0f, 12.4f), new PointF(2.0f, 3.6f), new PointF(5.9f, 3.6f),
                    new PointF(7.2f, 5.1f), new PointF(12.6f, 5.1f), new PointF(12.6f, 7.1f)
                });
                g.FillPolygon(frontFill, front);
                g.DrawPolygon(pen, front);
            }
        }

        private static void DrawFolder(Graphics g, Color color, bool open)
        {
            using (var fill = new SolidBrush(Color.FromArgb(46, color)))
            using (var pen = Stroke(color, 1.2f))
            {
                var body = new[]
                {
                    new PointF(2.2f, 4.2f), new PointF(6.2f, 4.2f), new PointF(7.6f, 5.6f),
                    new PointF(13.8f, 5.6f), new PointF(13.8f, 12.8f), new PointF(2.2f, 12.8f)
                };
                g.FillPolygon(fill, body);
                g.DrawPolygon(pen, body);
                if (open)
                    g.DrawLine(pen, 2.2f, 8.2f, 13.8f, 8.2f);
            }
        }

        private static void DrawCube(Graphics g, Color primary, Color accent)
        {
            var top = new PointF(8f, 2.3f);
            var right = new PointF(13.1f, 5.1f);
            var bottomRight = new PointF(13.1f, 10.9f);
            var bottom = new PointF(8f, 13.7f);
            var bottomLeft = new PointF(2.9f, 10.9f);
            var left = new PointF(2.9f, 5.1f);
            var center = new PointF(8f, 7.9f);

            using (var topBrush = new SolidBrush(Color.FromArgb(72, primary)))
                g.FillPolygon(topBrush, new[] { top, right, center, left });
            using (var leftBrush = new SolidBrush(Color.FromArgb(26, primary)))
                g.FillPolygon(leftBrush, new[] { left, center, bottom, bottomLeft });
            using (var rightBrush = new SolidBrush(Color.FromArgb(46, accent)))
                g.FillPolygon(rightBrush, new[] { right, bottomRight, bottom, center });
            using (var pen = Stroke(primary, 1.15f))
            {
                g.DrawPolygon(pen, new[] { top, right, bottomRight, bottom, bottomLeft, left });
                g.DrawLine(pen, left, center);
                g.DrawLine(pen, right, center);
                g.DrawLine(pen, center, bottom);
            }
        }

        private static void DrawSave(Graphics g, Color outline, Color detail, Color surface, bool pending, Color pendingDot, Color? subAccent = null)
        {
            var body = new[]
            {
                new PointF(2.6f, 2.6f), new PointF(10.8f, 2.6f), new PointF(13.4f, 5.2f),
                new PointF(13.4f, 13.4f), new PointF(2.6f, 13.4f)
            };

            using (var fill = new SolidBrush(Color.FromArgb(pending ? 64 : 24, outline)))
            using (var pen = Stroke(outline, 1.15f))
            {
                g.FillPolygon(fill, body);
                g.DrawPolygon(pen, body);
            }

            // Top shutter & bottom label
            using (var detailPen = Stroke(pending ? outline : detail, 1.05f))
            {
                g.DrawRectangle(detailPen, 5.0f, 2.6f, 4.4f, 3.2f);
                g.DrawRectangle(detailPen, 4.6f, 8.6f, 6.8f, 4.8f);
            }

            // Subtle target accent line inside bottom label when saving to DB / Folder
            if (subAccent.HasValue)
            {
                using (var accentPen = Stroke(subAccent.Value, 1.25f))
                    g.DrawLine(accentPen, 5.9f, 10.9f, 10.1f, 10.9f);
            }

            // Pending unsaved-changes notification dot in top-right with crisp halo cutout
            if (pending)
            {
                using (var halo = new SolidBrush(surface))
                    g.FillEllipse(halo, 9.6f, 0.8f, 5.8f, 5.8f);
                using (var dot = new SolidBrush(pendingDot))
                    g.FillEllipse(dot, 10.6f, 1.8f, 3.8f, 3.8f);
            }
        }

        private static void DrawPendingChanges(Graphics g, Color primary, Color detail, Color surface, bool active, Color dotColor)
        {
            // Clean document / change-list frame matching Save icon dimensions (2.6..13.4)
            using (var fill = new SolidBrush(Color.FromArgb(active ? 50 : 20, primary)))
            using (var pen = Stroke(primary, 1.15f))
            {
                g.FillRectangle(fill, 2.6f, 2.6f, 10.8f, 10.8f);
                g.DrawRectangle(pen, 2.6f, 2.6f, 10.8f, 10.8f);
            }

            using (var linePen = Stroke(active ? primary : detail, 1.15f))
            {
                g.DrawLine(linePen, 4.8f, 5.6f, 11.2f, 5.6f);
                g.DrawLine(linePen, 4.8f, 8.2f, 11.2f, 8.2f);
                g.DrawLine(linePen, 4.8f, 10.8f, 9.2f, 10.8f);
            }

            if (active)
            {
                using (var halo = new SolidBrush(surface))
                    g.FillEllipse(halo, 9.6f, 0.8f, 5.8f, 5.8f);
                using (var dot = new SolidBrush(dotColor))
                    g.FillEllipse(dot, 10.6f, 1.8f, 3.8f, 3.8f);
            }
        }

        private static void DrawDeploy(Graphics g, Color primary, Color accent)
        {
            using (var pen = Stroke(primary, 1.35f))
            {
                g.DrawLine(pen, 8f, 11.5f, 8f, 3.2f);
                g.DrawLines(pen, new[] { new PointF(4.8f, 6.2f), new PointF(8f, 2.8f), new PointF(11.2f, 6.2f) });
            }
            using (var pen = Stroke(accent, 1.3f))
                g.DrawLines(pen, new[] { new PointF(2.8f, 10.6f), new PointF(2.8f, 13.2f), new PointF(13.2f, 13.2f), new PointF(13.2f, 10.6f) });
        }

        private static void DrawDelete(Graphics g, Color red)
        {
            using (var pen = Stroke(red, 1.3f))
            {
                g.DrawLine(pen, 3f, 4.4f, 13f, 4.4f);
                g.DrawLine(pen, 6f, 2.6f, 10f, 2.6f);
                g.DrawPolygon(pen, new[] { new PointF(4.2f, 4.4f), new PointF(11.8f, 4.4f), new PointF(11.1f, 13.4f), new PointF(4.9f, 13.4f) });
                g.DrawLine(pen, 6.8f, 7f, 6.8f, 11f);
                g.DrawLine(pen, 9.2f, 7f, 9.2f, 11f);
            }
        }

        private static void DrawFormatDax(Graphics g, Color neutral, Color accent)
        {
            using (var pen = Stroke(neutral, 1.3f))
            {
                g.DrawLine(pen, 2.5f, 3.8f, 11f, 3.8f);
                g.DrawLine(pen, 4.5f, 7.6f, 13.5f, 7.6f);
                g.DrawLine(pen, 4.5f, 11.4f, 10.5f, 11.4f);
            }
            using (var brush = new SolidBrush(accent))
            {
                g.FillPolygon(brush, new[]
                {
                    new PointF(12.4f, 9.6f), new PointF(13.1f, 11.3f), new PointF(14.8f, 12f),
                    new PointF(13.1f, 12.7f), new PointF(12.4f, 14.4f), new PointF(11.7f, 12.7f),
                    new PointF(10f, 12f), new PointF(11.7f, 11.3f)
                });
            }
        }

        private static void DrawGoToDef(Graphics g, Color neutral, Color accent)
        {
            using (var pen = Stroke(neutral, 1.25f))
                g.DrawRectangle(pen, 2.4f, 2.6f, 8.6f, 10.8f);
            using (var pen = Stroke(accent, 1.4f))
            {
                g.DrawLine(pen, 6.2f, 8f, 13.4f, 8f);
                g.DrawLines(pen, new[] { new PointF(10.8f, 5.4f), new PointF(13.5f, 8f), new PointF(10.8f, 10.6f) });
            }
        }

        private static void DrawReplace(Graphics g, Color neutral, Color accent)
        {
            using (var pen = Stroke(accent, 1.35f))
            {
                g.DrawLine(pen, 3f, 5.4f, 12.6f, 5.4f);
                g.DrawLines(pen, new[] { new PointF(10f, 3.2f), new PointF(12.8f, 5.4f), new PointF(10f, 7.6f) });
            }
            using (var pen = Stroke(neutral, 1.35f))
            {
                g.DrawLine(pen, 13f, 10.6f, 3.4f, 10.6f);
                g.DrawLines(pen, new[] { new PointF(6f, 8.4f), new PointF(3.2f, 10.6f), new PointF(6f, 12.8f) });
            }
        }

        private static void DrawComment(Graphics g, Color neutral, Color accent, bool uncomment)
        {
            using (var pen = Stroke(accent, 1.4f))
            {
                g.DrawLine(pen, 4.2f, 3.4f, 2.6f, 8.2f);
                g.DrawLine(pen, 6.8f, 3.4f, 5.2f, 8.2f);
            }
            using (var pen = Stroke(neutral, 1.3f))
            {
                g.DrawLine(pen, 8.4f, 5.8f, 13.4f, 5.8f);
                g.DrawLine(pen, 3f, 11.4f, 13.4f, 11.4f);
                if (uncomment)
                    g.DrawLine(pen, 2.4f, 3.4f, 7.2f, 8.2f);
            }
        }

        private static void DrawBranch(Graphics g, Color accent, Color neutral, bool parentMode)
        {
            using (var pen = Stroke(neutral, 1.25f))
            {
                g.DrawLine(pen, 4.4f, 4.4f, 4.4f, 11.6f);
                g.DrawLine(pen, 4.4f, 11.6f, 11.4f, 11.6f);
            }
            using (var topBrush = new SolidBrush(parentMode ? accent : neutral))
                g.FillEllipse(topBrush, 2.6f, 2.4f, 3.6f, 3.6f);
            using (var bottomBrush = new SolidBrush(parentMode ? neutral : accent))
                g.FillEllipse(bottomBrush, 10.2f, 9.8f, 3.6f, 3.6f);
        }

        private static void DrawTable(Graphics g, Color header, Color neutral, Color muted, Color surface, Color? badge)
        {
            var prevSmooth = g.SmoothingMode;
            var prevOffset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Default;
            try
            {
                using (var fill = new SolidBrush(header))
                    g.FillRectangle(fill, 1, 2, 14, 3);
                using (var gridPen = new Pen(muted, 1f))
                {
                    g.DrawLine(gridPen, 2, 8, 13, 8);
                    g.DrawLine(gridPen, 7, 5, 7, 12);
                }
                using (var framePen = new Pen(neutral, 1f))
                {
                    g.DrawRectangle(framePen, 1, 2, 13, 11);
                    g.DrawLine(framePen, 1, 5, 14, 5);
                }
            }
            finally
            {
                g.SmoothingMode = prevSmooth;
                g.PixelOffsetMode = prevOffset;
            }
            if (badge.HasValue)
            {
                using (var cutout = new SolidBrush(surface))
                    g.FillEllipse(cutout, 9.2f, 8.8f, 6.2f, 6.2f);
                using (var brush = new SolidBrush(badge.Value))
                    g.FillEllipse(brush, 10.2f, 9.8f, 4.2f, 4.2f);
            }
        }

        private static void DrawColumn(Graphics g, Color accent, Color surface, bool calc)
        {
            var prevSmooth = g.SmoothingMode;
            var prevOffset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Default;
            try
            {
                using (var headerFill = new SolidBrush(accent))
                    g.FillRectangle(headerFill, 4, 1, 8, 3);
                using (var bodyFill = new SolidBrush(Color.FromArgb(40, accent)))
                    g.FillRectangle(bodyFill, 5, 4, 6, 10);
                using (var pen = new Pen(accent, 1f))
                {
                    g.DrawRectangle(pen, 4, 1, 7, 13);
                    g.DrawLine(pen, 5, 7, 10, 7);
                    g.DrawLine(pen, 5, 11, 10, 11);
                }
            }
            finally
            {
                g.SmoothingMode = prevSmooth;
                g.PixelOffsetMode = prevOffset;
            }
            if (calc)
            {
                using (var cutout = new SolidBrush(surface))
                    g.FillEllipse(cutout, 9.2f, 9.2f, 6.2f, 6.2f);
                using (var brush = new SolidBrush(accent))
                    g.FillEllipse(brush, 10.2f, 10.2f, 4.2f, 4.2f);
            }
        }

        private static void DrawSigma(Graphics g, Color accent)
        {
            using (var pen = Stroke(accent, 1.55f))
            {
                g.DrawLines(pen, new[]
                {
                    new PointF(12.2f, 3.2f), new PointF(4.0f, 3.2f),
                    new PointF(8.6f, 8.0f), new PointF(4.0f, 12.8f),
                    new PointF(12.2f, 12.8f)
                });
            }
        }

        private static void DrawCalculator(Graphics g, Color accent, Color neutral)
        {
            using (var pen = Stroke(neutral, 1.25f))
                g.DrawRectangle(pen, 3.2f, 2.2f, 9.6f, 11.6f);
            using (var fill = new SolidBrush(Color.FromArgb(140, accent)))
                g.FillRectangle(fill, 4.8f, 3.8f, 6.4f, 2.6f);
            using (var brush = new SolidBrush(accent))
            {
                g.FillEllipse(brush, 4.8f, 8f, 1.8f, 1.8f);
                g.FillEllipse(brush, 7.2f, 8f, 1.8f, 1.8f);
                g.FillEllipse(brush, 9.6f, 8f, 1.8f, 1.8f);
                g.FillEllipse(brush, 4.8f, 10.6f, 1.8f, 1.8f);
                g.FillEllipse(brush, 7.2f, 10.6f, 1.8f, 1.8f);
                g.FillEllipse(brush, 9.6f, 10.6f, 1.8f, 1.8f);
            }
        }

        private static void DrawHierarchy(Graphics g, Color accent, Color neutral)
        {
            using (var pen = Stroke(neutral, 1.2f))
            {
                g.DrawLine(pen, 8f, 5.2f, 8f, 8f);
                g.DrawLine(pen, 4.2f, 8f, 11.8f, 8f);
                g.DrawLine(pen, 4.2f, 8f, 4.2f, 10.6f);
                g.DrawLine(pen, 11.8f, 8f, 11.8f, 10.6f);
            }
            using (var brush = new SolidBrush(accent))
            {
                g.FillRectangle(brush, 5.8f, 2.4f, 4.4f, 3f);
                g.FillRectangle(brush, 2.2f, 10.4f, 4f, 3f);
                g.FillRectangle(brush, 9.8f, 10.4f, 4f, 3f);
            }
        }

        private static void DrawRelationship(Graphics g, Color accent, Color neutral)
        {
            using (var pen = Stroke(neutral, 1.3f))
                g.DrawLine(pen, 5.2f, 10.8f, 10.8f, 5.2f);
            using (var pen = Stroke(accent, 1.35f))
            {
                g.DrawEllipse(pen, 2.4f, 9.8f, 3.6f, 3.6f);
                g.DrawEllipse(pen, 10f, 2.6f, 3.6f, 3.6f);
            }
        }

        private static void DrawDatabase(Graphics g, Color accent)
        {
            using (var fill = new SolidBrush(Color.FromArgb(45, accent)))
                g.FillEllipse(fill, 3f, 2.4f, 10f, 3.6f);
            using (var pen = Stroke(accent, 1.3f))
            {
                g.DrawEllipse(pen, 3f, 2.4f, 10f, 3.6f);
                g.DrawLine(pen, 3f, 4.2f, 3f, 11.8f);
                g.DrawLine(pen, 13f, 4.2f, 13f, 11.8f);
                g.DrawArc(pen, 3f, 6.2f, 10f, 3.6f, 0, 180);
                g.DrawArc(pen, 3f, 10f, 10f, 3.6f, 0, 180);
            }
        }

        private static void DrawPartition(Graphics g, Color primary, Color accent)
        {
            using (var pen = Stroke(primary, 1.3f))
            {
                g.DrawPolygon(pen, new[] { new PointF(8f, 2.4f), new PointF(13.4f, 5.2f), new PointF(8f, 8f), new PointF(2.6f, 5.2f) });
            }
            using (var pen = Stroke(accent, 1.3f))
            {
                g.DrawLines(pen, new[] { new PointF(2.6f, 8.2f), new PointF(8f, 11f), new PointF(13.4f, 8.2f) });
                g.DrawLines(pen, new[] { new PointF(2.6f, 10.8f), new PointF(8f, 13.6f), new PointF(13.4f, 10.8f) });
            }
        }

        private static void DrawShield(Graphics g, Color accent)
        {
            var pts = new[]
            {
                new PointF(8f, 2.2f), new PointF(13f, 4.2f), new PointF(12.6f, 9.2f),
                new PointF(8f, 13.6f), new PointF(3.4f, 9.2f), new PointF(3f, 4.2f)
            };
            using (var fill = new SolidBrush(Color.FromArgb(45, accent)))
                g.FillPolygon(fill, pts);
            using (var pen = Stroke(accent, 1.3f))
                g.DrawPolygon(pen, pts);
        }

        private static void DrawFx(Graphics g, Color accent)
        {
            using (var font = new Font("Segoe UI", 8.2f, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Point))
            using (var brush = new SolidBrush(accent))
                g.DrawString("fx", font, brush, 1.4f, 1.2f);
        }

        private static void DrawCalendar(Graphics g, Color accent, Color neutral)
        {
            using (var fill = new SolidBrush(Color.FromArgb(145, accent)))
                g.FillRectangle(fill, 2.6f, 3.8f, 10.8f, 2.8f);
            using (var pen = Stroke(neutral, 1.2f))
            {
                g.DrawRectangle(pen, 2.6f, 3.8f, 10.8f, 9.6f);
                g.DrawLine(pen, 5.4f, 2.2f, 5.4f, 4.6f);
                g.DrawLine(pen, 10.6f, 2.2f, 10.6f, 4.6f);
            }
        }
    }
}
