using System;
using System.Data.Common;
using System.Data.SqlClient;
using System.Drawing;
using System.Windows.Forms;
using TabularEditor.UIServices;

namespace TabularEditor.UI.Dialogs
{
    public sealed class ProviderConnectionDialog : Form
    {
        private readonly ComboBox cmbProvider;
        private readonly Panel pnlSqlFields;
        private readonly TextBox txtServer;
        private readonly TextBox txtDatabase;
        private readonly CheckBox chkIntegrated;
        private readonly TextBox txtUser;
        private readonly TextBox txtPassword;
        private readonly TextBox txtConnectionString;
        private readonly Button btnTest;
        private readonly Button btnOk;
        private readonly Button btnCancel;
        private bool syncing;

        private sealed class ProviderOption
        {
            public ProviderType Type { get; }
            public string DisplayName { get; }
            public string ProviderInvariantName { get; }

            public ProviderOption(ProviderType type, string displayName, string providerInvariantName)
            {
                Type = type;
                DisplayName = displayName;
                ProviderInvariantName = providerInvariantName;
            }

            public override string ToString() => DisplayName;
        }

        private static readonly ProviderOption[] Providers =
        {
            new ProviderOption(ProviderType.Sql, "SQL Server (System.Data.SqlClient)", "System.Data.SqlClient"),
            new ProviderOption(ProviderType.OleDb, "OLE DB (System.Data.OleDb)", "System.Data.OleDb"),
            new ProviderOption(ProviderType.ODBC, "ODBC (System.Data.Odbc)", "System.Data.Odbc"),
            new ProviderOption(ProviderType.Oracle, "Oracle (System.Data.OracleClient)", "System.Data.OracleClient")
        };

        public ProviderType SelectedProviderType => (cmbProvider.SelectedItem as ProviderOption)?.Type ?? ProviderType.Sql;
        public string SelectedProviderName => (cmbProvider.SelectedItem as ProviderOption)?.ProviderInvariantName ?? "System.Data.SqlClient";
        public string ConnectionString
        {
            get => txtConnectionString.Text.Trim();
            set
            {
                syncing = true;
                txtConnectionString.Text = value ?? string.Empty;
                syncing = false;
                PopulateSqlFieldsFromConnectionString();
            }
        }

        public ProviderConnectionDialog(ProviderType initialProvider = ProviderType.Sql, string initialConnectionString = "")
        {
            Text = "Data Source Connection";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = FormMain.CreateWorkspaceFont("Segoe UI", "Segoe UI", 9f);
            ClientSize = new Size(490, 368);

            var lblProvider = new Label { Text = "Data Provider:", Location = new Point(16, 16), AutoSize = true };
            cmbProvider = new ComboBox
            {
                Location = new Point(120, 13),
                Width = 354,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cmbProvider.Items.AddRange(Providers);
            cmbProvider.SelectedIndex = 0;

            pnlSqlFields = new Panel { Location = new Point(16, 46), Size = new Size(458, 134) };
            var lblServer = new Label { Text = "Server:", Location = new Point(0, 6), AutoSize = true };
            txtServer = new TextBox { Location = new Point(104, 3), Width = 354 };

            var lblDatabase = new Label { Text = "Database:", Location = new Point(0, 36), AutoSize = true };
            txtDatabase = new TextBox { Location = new Point(104, 33), Width = 354 };

            chkIntegrated = new CheckBox
            {
                Text = "Use Windows Authentication (Integrated Security)",
                Location = new Point(104, 62),
                AutoSize = true,
                Checked = true
            };

            var lblUser = new Label { Text = "User ID:", Location = new Point(0, 90), AutoSize = true };
            txtUser = new TextBox { Location = new Point(104, 87), Width = 148, Enabled = false };

            var lblPwd = new Label { Text = "Password:", Location = new Point(262, 90), AutoSize = true };
            txtPassword = new TextBox { Location = new Point(328, 87), Width = 130, UseSystemPasswordChar = true, Enabled = false };

            pnlSqlFields.Controls.AddRange(new Control[]
            {
                lblServer, txtServer, lblDatabase, txtDatabase, chkIntegrated, lblUser, txtUser, lblPwd, txtPassword
            });

            var lblConn = new Label { Text = "Connection String:", Location = new Point(16, 186), AutoSize = true };
            txtConnectionString = new TextBox
            {
                Location = new Point(16, 208),
                Size = new Size(458, 104),
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Font = FormMain.CreateWorkspaceFont("Cascadia Mono", "Consolas", 9f)
            };
            txtConnectionString.HandleCreated += (s, e) => AppTheme.ApplyScrollBarTheme(txtConnectionString);

            btnTest = new Button { Text = "Test Connection", Location = new Point(16, 326), Size = new Size(124, 28) };
            btnOk = new Button { Text = "OK", Location = new Point(310, 326), Size = new Size(78, 28), DialogResult = DialogResult.OK };
            btnCancel = new Button { Text = "Cancel", Location = new Point(396, 326), Size = new Size(78, 28), DialogResult = DialogResult.Cancel };

            Controls.AddRange(new Control[]
            {
                lblProvider, cmbProvider, pnlSqlFields, lblConn, txtConnectionString, btnTest, btnOk, btnCancel
            });

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            cmbProvider.SelectedIndexChanged += (s, e) => UpdateProviderVisibility();
            chkIntegrated.CheckedChanged += (s, e) =>
            {
                txtUser.Enabled = !chkIntegrated.Checked;
                txtPassword.Enabled = !chkIntegrated.Checked;
                RebuildSqlConnectionString();
            };
            txtServer.TextChanged += (s, e) => RebuildSqlConnectionString();
            txtDatabase.TextChanged += (s, e) => RebuildSqlConnectionString();
            txtUser.TextChanged += (s, e) => RebuildSqlConnectionString();
            txtPassword.TextChanged += (s, e) => RebuildSqlConnectionString();
            txtConnectionString.TextChanged += (s, e) => PopulateSqlFieldsFromConnectionString();
            btnTest.Click += (s, e) => TestConnection();

            SelectProvider(initialProvider);
            ConnectionString = initialConnectionString;
            UpdateProviderVisibility();
            AppTheme.Apply(this);
        }

        public void SelectProvider(ProviderType type)
        {
            for (var i = 0; i < Providers.Length; i++)
            {
                if (Providers[i].Type == type)
                {
                    cmbProvider.SelectedIndex = i;
                    return;
                }
            }
            cmbProvider.SelectedIndex = 0;
        }

        private void UpdateProviderVisibility()
        {
            var isSql = SelectedProviderType == ProviderType.Sql;
            pnlSqlFields.Enabled = isSql;
            if (isSql) PopulateSqlFieldsFromConnectionString();
        }

        private void RebuildSqlConnectionString()
        {
            if (syncing || SelectedProviderType != ProviderType.Sql) return;
            syncing = true;
            try
            {
                var builder = new SqlConnectionStringBuilder();
                if (!string.IsNullOrWhiteSpace(txtConnectionString.Text))
                {
                    try { builder.ConnectionString = txtConnectionString.Text; }
                    catch { /* start fresh if current text is partial */ }
                }
                builder.DataSource = txtServer.Text.Trim();
                builder.InitialCatalog = txtDatabase.Text.Trim();
                builder.IntegratedSecurity = chkIntegrated.Checked;
                if (chkIntegrated.Checked)
                {
                    builder.Remove("User ID");
                    builder.Remove("Password");
                }
                else
                {
                    builder.UserID = txtUser.Text.Trim();
                    builder.Password = txtPassword.Text;
                }
                txtConnectionString.Text = builder.ConnectionString;
            }
            finally
            {
                syncing = false;
            }
        }

        private void PopulateSqlFieldsFromConnectionString()
        {
            if (syncing || SelectedProviderType != ProviderType.Sql) return;
            syncing = true;
            try
            {
                if (string.IsNullOrWhiteSpace(txtConnectionString.Text))
                {
                    txtServer.Text = string.Empty;
                    txtDatabase.Text = string.Empty;
                    chkIntegrated.Checked = true;
                    txtUser.Text = string.Empty;
                    txtPassword.Text = string.Empty;
                }
                else
                {
                    var builder = new SqlConnectionStringBuilder(txtConnectionString.Text);
                    txtServer.Text = builder.DataSource;
                    txtDatabase.Text = builder.InitialCatalog;
                    chkIntegrated.Checked = builder.IntegratedSecurity;
                    txtUser.Text = builder.UserID;
                    txtPassword.Text = builder.Password;
                }
                txtUser.Enabled = !chkIntegrated.Checked;
                txtPassword.Enabled = !chkIntegrated.Checked;
            }
            catch
            {
                // Ignore while user is typing an incomplete connection string
            }
            finally
            {
                syncing = false;
            }
        }

        private void TestConnection()
        {
            if (string.IsNullOrWhiteSpace(ConnectionString))
            {
                AppMessageBox.Show("Please enter a connection string first.", "Test Connection", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Cursor = Cursors.WaitCursor;
            try
            {
                var factory = DbProviderFactories.GetFactory(SelectedProviderName);
                using (var conn = factory.CreateConnection())
                {
                    conn.ConnectionString = ConnectionString;
                    conn.Open();
                }
                AppMessageBox.Show("Test connection succeeded.", "Test Connection", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppMessageBox.Show("Connection failed:\n\n" + ex.Message, "Test Connection", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }
    }
}
