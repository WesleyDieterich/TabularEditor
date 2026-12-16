using System;
using System.Drawing;
using System.Windows.Forms;
using TabularEditor.TextServices;

namespace TabularEditor.UI
{
    /// <summary>
    /// Ctrl+click on a hex color in a DAX string opens a <see cref="ColorPickerPopup"/>.
    /// The text follows the picker live; a whole picker session is a single undo step,
    /// and Esc puts the original color back.
    /// </summary>
    internal static class EditorColorPicker
    {
        public static void Attach(ScintillaCodeEditor editor)
        {
            if (editor == null) return;
            Point? pressedAt = null;
            var colorTip = new ToolTip();
            var colorTipVisible = false;

            editor.DwellStart += (sender, args) =>
            {
                if (!editor.Enabled || editor.ReadOnly) return;
                var point = new Point(args.X, args.Y);
                if (editor.TryGetColorSpanAt(point, out _))
                {
                    AppTheme.ApplyToolTip(colorTip);
                    colorTipVisible = true;
                    colorTip.Show("Ctrl+click to open the color picker", editor, args.X, args.Y + 18, 6000);
                }
            };
            editor.DwellEnd += (sender, args) =>
            {
                if (!colorTipVisible || !editor.IsHandleCreated) return;
                colorTipVisible = false;
                colorTip.Hide(editor);
            };
            editor.Disposed += (sender, args) => colorTip.Dispose();

            editor.MouseDown += (sender, args) =>
                pressedAt = args.Button == MouseButtons.Left && CtrlOnly ? args.Location : (Point?)null;

            editor.MouseUp += (sender, args) =>
            {
                var pressed = pressedAt;
                pressedAt = null;
                if (pressed == null || args.Button != MouseButtons.Left || !CtrlOnly) return;
                var drag = SystemInformation.DragSize;
                if (Math.Abs(args.X - pressed.Value.X) > drag.Width || Math.Abs(args.Y - pressed.Value.Y) > drag.Height) return;
                if (editor.TryGetColorSpanAt(args.Location, out var span)) Open(editor, span);
            };

            // Show a hand over a color while Ctrl is held, like a link.
            var hand = false;
            var defaultCursor = editor.Cursor;
            editor.MouseMove += (sender, args) =>
            {
                var overColor = args.Button == MouseButtons.None && CtrlOnly && editor.TryGetColorSpanAt(args.Location, out _);
                if (overColor == hand) return;
                hand = overColor;
                editor.Cursor = hand ? Cursors.Hand : defaultCursor;
            };
            editor.MouseLeave += (sender, args) =>
            {
                if (!hand) return;
                hand = false;
                editor.Cursor = defaultCursor;
            };
        }

        private static bool CtrlOnly => (Control.ModifierKeys & (Keys.Control | Keys.Shift | Keys.Alt)) == Keys.Control;

        private static void Open(ScintillaCodeEditor editor, EditorColorSpan span)
        {
            if (editor.ReadOnly || span.Start < 0 || span.Start + span.Length > editor.TextLength) return;
            var original = editor.GetTextRange(span.Start, span.Length);
            if (!ColorLiterals.TryParse(original, out var color)) return;

            var start = span.Start;
            var anchor = new Point(editor.PointXFromPosition(start), editor.PointYFromPosition(start));
            var lineHeight = editor.GetLineHeight(editor.LineFromPosition(start));
            var written = original;

            var popup = new ColorPickerPopup(color, original.Length == 9, c => ColorLiterals.Format(c, original), editor.DeviceDpi);

            void Write(string text, Color liveColor)
            {
                // Undo the previous step first, so the history only ever holds one edit from this picker.
                if (written != original) editor.Undo();
                written = original;
                if (text != original)
                {
                    editor.BeginUndoAction();
                    try
                    {
                        editor.SetSelection(start + original.Length, start);
                        editor.ReplaceSelection(text);
                    }
                    finally
                    {
                        editor.EndUndoAction();
                    }
                    written = text;
                }
                editor.ApplyLiveColorChip(start, written.Length, liveColor);
            }

            popup.ColorChanged += (sender, args) => Write(ColorLiterals.Format(popup.Color, original), popup.Color);
            popup.FormClosed += (sender, args) =>
            {
                if (!popup.Committed) Write(original, color);
                popup.Dispose();
                if (editor.IsDisposed || popup.ClickedAway) return;
                editor.GotoPosition(start + written.Length);
                editor.Focus();
            };

            var area = Screen.FromControl(editor).WorkingArea;
            var below = editor.PointToScreen(new Point(anchor.X, anchor.Y + lineHeight + 2));
            var above = editor.PointToScreen(new Point(anchor.X, anchor.Y - popup.Height - 2));
            var y = below.Y + popup.Height <= area.Bottom ? below.Y : above.Y;
            popup.Location = new Point(
                Math.Max(area.Left, Math.Min(below.X, area.Right - popup.Width)),
                Math.Max(area.Top, Math.Min(y, area.Bottom - popup.Height)));
            popup.Show(editor.FindForm());
        }
    }
}
