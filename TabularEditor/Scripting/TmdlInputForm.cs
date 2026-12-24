using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;
using TabularEditor.TOMWrapper;

namespace TabularEditor.Scripting
{
    public partial class TmdlInputForm : Form
    {
        private System.Drawing.Font codeFont;

        public TmdlInputForm()
        {
            InitializeComponent();
            codeFont = UI.AppTheme.CreateCodeFont(9.5f);
            txtTmdl.Font = codeFont;
            Disposed += (s, e) => codeFont?.Dispose();
            UI.DialogTheme.Apply(this);
            txtTmdl.BackColor = UI.AppTheme.EditorBackColor;
            UI.DialogTheme.EnsureScrollBarTheme(txtTmdl);
        }

        public bool Replace => chkReplace.Checked;

        public string Tmdl => txtTmdl.Text;
    }
}
