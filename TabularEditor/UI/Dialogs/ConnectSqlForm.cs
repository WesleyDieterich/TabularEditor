using System;
using System.Windows.Forms;
using TabularEditor.PropertyGridUI;
using TabularEditor.UIServices;

namespace TabularEditor.UI.Dialogs
{
    public partial class ConnectSqlForm : ICustomEditor
    {
        public ConnectSqlForm()
        {
        }

        public void New()
        {
            using (var dlg = new ProviderConnectionDialog())
            {
                if (dlg.ShowDialog(Form.ActiveForm) == DialogResult.OK)
                {
                    _ = TypedDataSource.GetFromConnectionDialog(dlg);
                }
            }
        }

        public object Edit(object instance, string property, object value, out bool cancel)
        {
            if (!(instance is TOMWrapper.ProviderDataSource)) throw new NotSupportedException("This data source is not supported by Tabular Editor Next.");
            cancel = true;

            var tabularDs = instance as TOMWrapper.ProviderDataSource;
            if (tabularDs is null) return value;

            var ds = TypedDataSource.GetFromTabularDs(tabularDs);
            var initialProvider = ProviderType.Sql;
            var initialConnString = string.Empty;

            if (!string.IsNullOrEmpty(value as string))
            {
                if (ds.ProviderType != ProviderType.Unknown)
                {
                    initialProvider = ds.ProviderType;
                    initialConnString = ds.ProviderString;
                }
                else
                {
                    var mbResult = AppMessageBox.Show(
                        "The provider and/or connection string used by this data source is not directly recognized by Tabular Editor Next. Do you want to edit it anyway?",
                        "Unknown provider",
                        MessageBoxButtons.OKCancel,
                        MessageBoxIcon.Warning);
                    if (mbResult == DialogResult.Cancel) return value;
                    initialConnString = value as string;
                }
            }

            using (var dlg = new ProviderConnectionDialog(initialProvider, initialConnString))
            {
                if (dlg.ShowDialog(Form.ActiveForm) == DialogResult.OK)
                {
                    cancel = false;
                    return dlg.ApplyToTabularDs(tabularDs);
                }
            }

            return value;
        }
    }
}
