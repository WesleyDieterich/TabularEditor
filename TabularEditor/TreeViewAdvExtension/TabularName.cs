using Aga.Controls.Tree;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Aga.Controls.Tree.NodeControls;
using System.Windows.Forms;
using TabularEditor.TOMWrapper;

namespace TabularEditor.UI.Tree
{
    /// <summary>
    /// NodeControl that will return the translated name of the tabular object,
    /// given a specific Culture.
    /// </summary>
    public class TabularNodeTextBox : Aga.Controls.Tree.NodeControls.NodeTextBox
    {
        private UIController UI;

        protected override bool CanEdit(TreeNodeAdv node)
        {
            return node.Tag is ITabularNamedObject
                && !(node.Tag is LogicalGroup)
                && !(node.Tag is Culture)
                && !(node.Tag is Relationship)
                && !(node.Tag is TablePermission)
                && !(node.Tag is KPI);
        }

        public TabularNodeTextBox(UIController UI)
        {
            this.DrawText += TabularNodeTextBox_DrawText;
            this.UI = UI;
        }

        private void TabularNodeTextBox_DrawText(object sender, DrawEventArgs e)
        {
            // toneBlue is set to 'true' if the current object has a translation applied. This menas that its text should be
            // rendered using a blue color to indicate that a translation exists on the object:
            bool toneBlue = ((e.Node.Tag as ITranslatableObject)?.TranslatedNames?.TranslatedCount > 0);

            // toneDown is set to 'true' if the current object is hidden or disabled (only applies to hideable objects or
            // relationships respectively):
            bool toneDown = (e.Node.Tag as TablePermission)?.NoEffect ?? (e.Node.Tag as IHideableObject)?.IsHidden ?? !((e.Node.Tag as Relationship)?.IsActive ?? true);

            // toneSelect is set to 'true' if the current object has been selected in the tree (and thus will have a blue
            // background applied):
            bool toneSelect = e.Context.DrawSelection == DrawSelectionMode.Active || e.Context.DrawSelection == DrawSelectionMode.FullRowSelect;

            // Key columns should be rendered using a bold font:
            if (e.Node.Tag is Column c && c.IsKey == true) e.Font = BoldFont;

            if (AppTheme.IsDark)
            {
                e.TextColor = toneDown ? AppTheme.Muted : toneBlue ? AppTheme.Accent : AppTheme.Text;
                return;
            }

            e.TextColor =
                toneSelect ?
                    (toneBlue ?
                        (toneDown ? Color.FromArgb(161,161,211) : Color.FromArgb(211, 211, 255)) :
                        (toneDown ? Color.Silver : SystemColors.HighlightText)) :
                    (toneBlue ? 
                        (toneDown ? Color.FromArgb(111,111,191) : Color.FromArgb(0,0,161)) : 
                        (toneDown ? Color.Gray : SystemColors.ControlText));
        }

        private readonly Font BoldFont = new Font(SystemFonts.DefaultFont, FontStyle.Bold);

        private bool ShouldDrawSecondaryLabel(TreeNodeAdv node, out string secondary)
        {
            secondary = null;
            if (node?.Tag == null || UI == null || !UI.IsFlatFilterActive)
                return false;
            if (Parent?.UseColumns == true && FormMain.Singleton?._colTable?.IsVisible == true)
                return false;

            secondary = GetFlatSecondaryLabel(node.Tag);
            return !string.IsNullOrEmpty(secondary);
        }

        internal static string GetFlatSecondaryLabel(object tag)
        {
            if (tag is Level level)
                return level.Hierarchy?.Table?.Name ?? level.Table?.Name;
            if (tag is ITabularTableObject tableObj && !string.IsNullOrEmpty(tableObj.Table?.Name))
                return tableObj.Table.Name;
            if (tag is CalculatedTable) return "Calculated Table";
            if (tag is CalculationGroupTable) return "Calculation Group";
            if (tag is Table) return "Table";
            if (tag is NamedExpression) return "Shared Expression";
            if (tag is Function) return "Function";
            if (tag is Relationship) return "Relationship";
            if (tag is ModelRole) return "Role";
            if (tag is Perspective) return "Perspective";
            if (tag is DataSource) return "Data Source";
            if (tag is Culture) return "Translation";
            if (tag is Model) return "Model";
            return null;
        }

        public override Size MeasureSize(TreeNodeAdv node, DrawContext context)
        {
            var baseSize = base.MeasureSize(node, context);
            if (!ShouldDrawSecondaryLabel(node, out var secondary))
                return baseSize;

            var secSize = TextRenderer.MeasureText(secondary, context.Font, Size.Empty, TextFormatFlags.NoPrefix);
            return new Size(baseSize.Width + 10 + secSize.Width, Math.Max(baseSize.Height, secSize.Height));
        }

        public override void Draw(TreeNodeAdv node, DrawContext context)
        {
            base.Draw(node, context);

            if (context.CurrentEditorOwner == this && node == Parent.CurrentNode)
                return;

            if (!ShouldDrawSecondaryLabel(node, out var secondary))
                return;

            var bounds = GetBounds(node, context);
            var primaryWidth = GetLabelSize(node, context).Width;
            var secX = bounds.X + primaryWidth + 8;
            var secWidth = bounds.Right - secX;
            if (secWidth <= 4)
                return;

            var isSelected = context.DrawSelection == DrawSelectionMode.Active || context.DrawSelection == DrawSelectionMode.FullRowSelect;
            Color secColor;
            if (AppTheme.IsDark)
                secColor = isSelected ? Color.FromArgb(172, 184, 200) : AppTheme.Muted;
            else
                secColor = isSelected ? Color.FromArgb(220, 232, 248) : AppTheme.LightMuted;

            var secRect = new Rectangle(secX, bounds.Y, secWidth, bounds.Height);
            TextRenderer.DrawText(
                context.Graphics,
                secondary,
                context.Font,
                secRect,
                secColor,
                TextFormatFlags.PreserveGraphicsClipping |
                TextFormatFlags.PreserveGraphicsTranslateTransform |
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine);
        }

        public override string GetToolTip(TreeNodeAdv node)
        {
            try
            {
                if (node?.Tag is TabularObject to && to.IsRemoved)
                    return string.Empty;
                var err = (node?.Tag as IErrorMessageObject)?.ErrorMessage;
                return err ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        public override object GetValue(TreeNodeAdv node)
        {
            var level = node?.Tag as Level;
            if(level != null && level.Column != null)
            {
                return string.Format("{0} ({1})", level.GetName(UI.TreeModel?.Culture), level.Column.GetName(UI.TreeModel?.Culture));
            }
            return (node?.Tag as ITabularNamedObject)?.GetName(UI.TreeModel?.Culture);
        }

        public override void SetValue(TreeNodeAdv node, object value)
        {
            (node.Tag as ITabularNamedObject).SetName((string)value, UI.TreeModel?.Culture);
        }

        protected override Control CreateEditor(TreeNodeAdv node)
        {
            var ctr = base.CreateEditor(node) as TextBox;
            if(node?.Tag is Level)
            {
                ctr.Text = (node.Tag as Level).GetName(UI.TreeModel?.Culture);
            }
            return ctr;
        }
    }
}
