using System.Windows.Forms;

namespace TabularEditor.UI.Actions
{
    /// <summary>
    /// A wrapper that implements ITextBox, representing either a TextBoxBase derivative or a ScintillaCodeEditor.
    /// </summary>
    public class TextboxWrapper : ITextBox
    {
        private readonly TextBoxBase tb;
        private readonly ScintillaCodeEditor sci;
        private readonly bool isSci;

        public Control Parent => isSci ? sci.Parent : tb.Parent;

        public TextboxWrapper(TextBoxBase textBox)
        {
            tb = textBox;
            isSci = false;
        }

        public TextboxWrapper(ScintillaCodeEditor editor)
        {
            sci = editor;
            isSci = true;
        }

        public bool ReadOnly => isSci ? sci.ReadOnly : tb.ReadOnly;

        public int SelectionLength => isSci ? sci.SelectionLength : tb.SelectionLength;

        public bool HasSelection => isSci ? sci.HasSelection : tb.SelectionLength > 0;

        public void Cut()
        {
            if (isSci) sci.Cut(); else tb.Cut();
        }

        public void Undo()
        {
            if (isSci) sci.Undo(); else tb.Undo();
        }

        public void Redo()
        {
            if (isSci) sci.Redo(); else (tb as RichTextBox)?.Redo();
        }

        public void Copy()
        {
            if (isSci) sci.Copy(); else tb.Copy();
        }

        public void Paste()
        {
            if (isSci) sci.Paste(); else tb.Paste();
        }

        public void Clear()
        {
            if (isSci) sci.Clear(); else tb.Clear();
        }

        public void SelectAll()
        {
            if (isSci) sci.SelectAll(); else tb.SelectAll();
        }

        public bool CanSelect => isSci ? sci.CanSelect : tb.CanSelect;

        public bool CanUndo => isSci ? sci.UndoEnabled : tb.CanUndo;

        public bool CanRedo => isSci ? sci.RedoEnabled : (tb as RichTextBox)?.CanRedo ?? false;

        public string SelectedText
        {
            get => isSci ? sci.SelectedText : tb.SelectedText;
            set { if (isSci) sci.SelectedText = value; else tb.SelectedText = value; }
        }

        public string Text
        {
            get => isSci ? sci.Text : tb.Text;
            set { if (isSci) sci.Text = value; else tb.Text = value; }
        }
    }
}
