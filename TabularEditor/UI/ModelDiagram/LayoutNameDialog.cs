using System;
using System.Drawing;
using System.Windows.Forms;

namespace TabularEditor.UI.ModelDiagram
{
    /// <summary>Asks for a layout name. The validator returns an error message, or null to accept.</summary>
    internal sealed class LayoutNameDialog : Form
    {
        private readonly TextBox name = new TextBox { Dock = DockStyle.Top };
        private readonly Label error = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 22, ForeColor = Color.Firebrick };
        private readonly Func<string, string> validate;

        private LayoutNameDialog(string title, string initial, Func<string, string> validate)
        {
            this.validate = validate;
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            ClientSize = new Size(360, 148);
            Font = new Font("Segoe UI", 9f);

            var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(AppTheme.DialogPadding, AppTheme.DialogSectionSpacing, AppTheme.DialogPadding, 8) };
            error.ForeColor = AppTheme.ErrorTextColor;
            content.Controls.Add(error);
            content.Controls.Add(name);
            content.Controls.Add(new Label { Text = "Layout name:", Dock = DockStyle.Top, Height = 22 });

            var ok = new ModernButton("OK", primary: true) { Width = 84 };
            var cancel = new ModernButton("Cancel", primary: false) { DialogResult = DialogResult.Cancel, Width = 84 };
            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Height = 48,
                Padding = new Padding(AppTheme.DialogPadding, 9, AppTheme.DialogPadding, 9),
                WrapContents = false
            };
            ok.Margin = new Padding(0, 0, 8, 0);
            cancel.Margin = Padding.Empty;
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            AppTheme.ApplyDialogFooter(buttons);

            Controls.Add(content);
            Controls.Add(buttons);
            AcceptButton = ok;
            CancelButton = cancel;

            name.Text = initial;
            name.TextChanged += (s, e) => error.Text = "";
            ok.Click += (s, e) =>
            {
                var message = validate(name.Text);
                if (message == null) DialogResult = DialogResult.OK;
                else
                {
                    error.Text = message;
                    name.Focus();
                }
            };
            Shown += (s, e) => name.SelectAll();
            AppTheme.Apply(this);
            error.ForeColor = AppTheme.ErrorTextColor;
            AppTheme.ApplyDialogFooter(buttons);
            ok.ApplyTheme();
            cancel.ApplyTheme();
        }

        public static string Ask(IWin32Window owner, string title, string initial, Func<string, string> validate)
        {
            using (var dialog = new LayoutNameDialog(title, initial, validate))
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.name.Text.Trim() : null;
        }
    }
}
