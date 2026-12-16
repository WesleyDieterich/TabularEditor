using System;
using System.Linq;
using System.Windows.Forms;

namespace TabularEditor.UI
{
    public class SaveAsDialog : IDisposable
    {
        private NativeFileDialog dlg;
        private bool hasSfaCheckbox;

        public string FileName => dlg.FileName;
        public bool UseSerializationFromAnnotations => hasSfaCheckbox && dlg.CheckBoxChecked;

        public string FileType
        {
            get
            {
                if (dlg.Filters.Count == 0) return null;
                var idx = Math.Max(0, Math.Min(dlg.SelectedFilterIndex - 1, dlg.Filters.Count - 1));
                var spec = dlg.Filters[idx].Spec;
                return spec.TrimStart('*', '.');
            }
        }

        public void Dispose()
        {
            dlg?.Dispose();
        }

        private void AddSfaCheckbox()
        {
            hasSfaCheckbox = true;
            dlg.CheckBoxText = "Use serialization settings from annotations";
            dlg.CheckBoxChecked = true;
        }

        public static SaveAsDialog CreateFileDialog(bool showSfaCheckbox, string defaultFileName, bool allowPbit)
        {
            var result = new SaveAsDialog
            {
                dlg = new NativeFileDialog
                {
                    IsSaveDialog = true,
                    DefaultFileName = defaultFileName
                }
            };
            if (showSfaCheckbox) result.AddSfaCheckbox();
            if (allowPbit) result.dlg.Filters.Add(("Power BI Template", "*.pbit"));
            result.dlg.Filters.Add(("Tabular Model Files", "*.bim"));
            result.dlg.Filters.Add(("All files", "*.*"));
            return result;
        }

        public static SaveAsDialog CreateFolderDialog(bool showSfaCheckbox)
        {
            var result = new SaveAsDialog
            {
                dlg = new NativeFileDialog
                {
                    IsFolderPicker = true
                }
            };
            if (showSfaCheckbox) result.AddSfaCheckbox();
            return result;
        }

        public DialogResult ShowDialog() => dlg.ShowDialog();
    }
}
