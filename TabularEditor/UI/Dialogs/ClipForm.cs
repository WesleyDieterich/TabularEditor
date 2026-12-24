using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TabularEditor.UI.Dialogs
{
    public partial class ClipForm : Form
    {
        private Font codeFont;

        public ClipForm()
        {
            InitializeComponent();
            codeFont = AppTheme.CreateCodeFont(9.5f);
            txtCode.Font = codeFont;
            Disposed += (s, e) => codeFont?.Dispose();
            DialogTheme.Apply(this);
            txtCode.BackColor = AppTheme.EditorBackColor;
            DialogTheme.EnsureScrollBarTheme(txtCode);
        }

        private void btnCopy_Click(object sender, EventArgs e)
        {
            Clipboard.SetData(DataFormats.Text, txtCode.Text);
        }
    }
}
