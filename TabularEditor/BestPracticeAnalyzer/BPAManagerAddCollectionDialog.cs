using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using TabularEditor.UI;
using TabularEditor.UI.Dialogs;
using TabularEditor.UIServices;

namespace TabularEditor.BestPracticeAnalyzer
{
    public partial class BPAManagerAddCollectionDialog : Form
    {
        public BPAManagerAddCollectionDialog()
        {
            InitializeComponent();
            DialogTheme.Apply(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if(Policies.Instance.DisableBpaDownload)
            {
                rdbUrl.Enabled = false;
            }
        }

        Analyzer analyzer;
        Form parent;

        static public bool Show(Analyzer analyzer, Form parent)
        {
            var form = new BPAManagerAddCollectionDialog();
            form.analyzer = analyzer;
            form.parent = parent;
            
            if (form.ShowDialog(parent) == DialogResult.Cancel) return false;

            if (form.rdbNewFile.Checked) return form.NewFile();
            if (form.rdbLocalFile.Checked) return form.LocalFile();
            if (form.rdbUrl.Checked) return form.Url();

            return true;
        }

        public bool NewFile()
        {
            using (var sfd = new NativeFileDialog
            {
                IsSaveDialog = true,
                Title = "New Rule File",
                InitialDirectory = analyzer.BasePath,
                DefaultFileName = "BPARules.json",
                DefaultExtension = "json"
            })
            {
                sfd.Filters.Add(("JSON file", "*.json"));
                sfd.Filters.Add(("All files", "*.*"));

                var allowRelative = UIController.Current.File_Current != null;
                if (allowRelative)
                {
                    sfd.CheckBoxText = "Use relative path";
                    sfd.CheckBoxChecked = true;
                }

                parent.Enabled = false;
                if (sfd.ShowDialog(parent) == DialogResult.OK)
                {
                    parent.Enabled = true;

                    try
                    {
                        File.WriteAllText(sfd.FileName, "[]");
                    }
                    catch (Exception ex)
                    {
                        AppMessageBox.Show(ex.Message, "Unable to create rule file", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return false;
                    }

                    var relativePath = allowRelative ? FileSystemHelper.GetRelativePath(analyzer.BasePath, sfd.FileName) : null;
                    var canUseRelative = allowRelative && sfd.CheckBoxChecked &&
                        !(relativePath != null && relativePath.Length >= 2 && relativePath[1] == ':');
                    var fileName = canUseRelative ? relativePath : sfd.FileName;

                    if (!analyzer.ExternalRuleCollections.Any(
                        rc => rc.FilePath != null && FileSystemHelper.GetAbsolutePath(analyzer.BasePath, rc.FilePath).EqualsI(sfd.FileName)
                        ))
                        analyzer.ExternalRuleCollections.Add(BestPracticeCollection.GetCollectionFromFile(analyzer.BasePath, fileName));
                    return true;
                }
            }
            parent.Enabled = true;
            return false;
        }
        public bool LocalFile()
        {
            var startDir = FileSystemHelper.DirectoryFromPath(UIController.Current.File_Current) ?? Environment.CurrentDirectory;

            using (var sfd = new NativeFileDialog
            {
                Title = "Open Rule File",
                EnsureFileExists = true,
                InitialDirectory = startDir,
                DefaultExtension = "json"
            })
            {
                sfd.Filters.Add(("JSON file", "*.json"));
                sfd.Filters.Add(("All files", "*.*"));

                var allowRelative = UIController.Current.File_Current != null;
                if (allowRelative)
                {
                    sfd.CheckBoxText = "Use relative path";
                    sfd.CheckBoxChecked = true;
                }

                parent.Enabled = false;
                if (sfd.ShowDialog(parent) == DialogResult.OK)
                {
                    parent.Enabled = true;
                    var relativePath = allowRelative ? FileSystemHelper.GetRelativePath(startDir, sfd.FileName) : null;
                    var canUseRelative = allowRelative && sfd.CheckBoxChecked &&
                        !(relativePath != null && relativePath.Length >= 2 && relativePath[1] == ':');
                    var fileName = canUseRelative ? relativePath : sfd.FileName;

                    if (!analyzer.ExternalRuleCollections.Any(
                        rc => rc.FilePath != null && FileSystemHelper.GetAbsolutePath(analyzer.BasePath, rc.FilePath).EqualsI(sfd.FileName)
                        ))
                        analyzer.ExternalRuleCollections.Add(BestPracticeCollection.GetCollectionFromFile(analyzer.BasePath, fileName));
                    return true;
                }
            }
            parent.Enabled = true;
            return false;
        }
        public bool Url()
        {
            if (UrlInputDialog.Show(out string url))
            {
                if(!analyzer.ExternalRuleCollections.Any(rc => rc.Url != null && rc.Url.EqualsI(url)))
                    analyzer.ExternalRuleCollections.Add(BestPracticeCollection.GetCollectionFromUrl(url));
                return true;
            }
            else
                return false;
                
        }
    }
}
