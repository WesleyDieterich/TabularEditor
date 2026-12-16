using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TabularEditor.UI
{
    internal sealed class NativeFileDialog : IDisposable
    {
        public bool IsSaveDialog { get; set; }
        public bool IsFolderPicker { get; set; }
        public bool EnsureFileExists { get; set; } = true;
        public string Title { get; set; }
        public string InitialDirectory { get; set; }
        public string DefaultFileName { get; set; }
        public string DefaultExtension { get; set; }
        public string CheckBoxText { get; set; }
        public bool CheckBoxChecked { get; set; }
        public List<(string Name, string Spec)> Filters { get; } = new List<(string Name, string Spec)>();

        public string FileName { get; private set; }
        public int SelectedFilterIndex { get; private set; } = 1;

        public DialogResult ShowDialog(IWin32Window owner = null)
        {
            var clsid = IsSaveDialog
                ? new Guid("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B")
                : new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
            var dialog = (IWinFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
            try
            {
                dialog.GetOptions(out var options);
                options |= 0x00000040; // FOS_FORCEFILESYSTEM
                if (IsFolderPicker) options |= 0x00000020; // FOS_PICKFOLDERS
                if (EnsureFileExists && !IsSaveDialog) options |= 0x00001000; // FOS_FILEMUSTEXIST
                if (IsSaveDialog) options |= 0x00000002; // FOS_OVERWRITEPROMPT
                dialog.SetOptions(options);

                if (!string.IsNullOrEmpty(Title)) dialog.SetTitle(Title);
                if (!string.IsNullOrEmpty(DefaultFileName)) dialog.SetFileName(DefaultFileName);
                if (!string.IsNullOrEmpty(DefaultExtension)) dialog.SetDefaultExtension(DefaultExtension);

                if (!string.IsNullOrEmpty(InitialDirectory) && Directory.Exists(InitialDirectory))
                {
                    var iidShellItem = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
                    if (SHCreateItemFromParsingName(InitialDirectory, IntPtr.Zero, ref iidShellItem, out var folderItem) == 0 && folderItem != null)
                    {
                        dialog.SetFolder(folderItem);
                        Marshal.ReleaseComObject(folderItem);
                    }
                }

                if (!IsFolderPicker && Filters.Count > 0)
                {
                    var specs = new FilterSpec[Filters.Count];
                    for (var i = 0; i < Filters.Count; i++)
                        specs[i] = new FilterSpec { Name = Filters[i].Name, Spec = Filters[i].Spec };
                    dialog.SetFileTypes((uint)specs.Length, specs);
                    dialog.SetFileTypeIndex(1);
                }

                const uint CheckBoxId = 1001;
                IWinFileDialogCustomize customize = null;
                if (!string.IsNullOrEmpty(CheckBoxText))
                {
                    customize = dialog as IWinFileDialogCustomize;
                    customize?.AddCheckButton(CheckBoxId, CheckBoxText, CheckBoxChecked);
                }

                var hwnd = owner?.Handle ?? (Form.ActiveForm?.Handle ?? IntPtr.Zero);
                var hr = dialog.Show(hwnd);
                if (hr == unchecked((int)0x800704C7)) // ERROR_CANCELLED
                    return DialogResult.Cancel;
                if (hr < 0)
                    Marshal.ThrowExceptionForHR(hr);

                dialog.GetResult(out var resultItem);
                if (resultItem != null)
                {
                    try
                    {
                        resultItem.GetDisplayName(0x80058000, out var path); // SIGDN_FILESYSPATH
                        FileName = path;
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(resultItem);
                    }
                }

                if (!IsFolderPicker && Filters.Count > 0)
                {
                    dialog.GetFileTypeIndex(out var idx);
                    SelectedFilterIndex = (int)idx;
                }

                if (customize != null)
                {
                    customize.GetCheckButtonState(CheckBoxId, out var isChecked);
                    CheckBoxChecked = isChecked;
                }

                return DialogResult.OK;
            }
            finally
            {
                Marshal.ReleaseComObject(dialog);
            }
        }

        public void Dispose() { }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IWinShellItem ppv);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FilterSpec
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string Name;
            [MarshalAs(UnmanagedType.LPWStr)] public string Spec;
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWinShellItem
        {
            void BindToHandler();
            void GetParent();
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes();
            void Compare();
        }

        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWinFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cFileTypes, [MarshalAs(UnmanagedType.LPArray)] FilterSpec[] rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise();
            void Unadvise();
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IWinShellItem psi);
            void SetFolder(IWinShellItem psi);
            void GetFolder(out IWinShellItem ppsi);
            void GetCurrentSelection(out IWinShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IWinShellItem ppsi);
            void AddPlace();
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter();
        }

        [ComImport, Guid("E6FDD21A-163F-4975-9C8C-A69F1BA37034"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWinFileDialogCustomize
        {
            void EnableOpenDropDown(uint dwIDCtl);
            void AddMenu(uint dwIDCtl, [MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void AddPushButton(uint dwIDCtl, [MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void AddComboBox(uint dwIDCtl);
            void AddRadioButtonList(uint dwIDCtl);
            void AddCheckButton(uint dwIDCtl, [MarshalAs(UnmanagedType.LPWStr)] string pszLabel, bool bChecked);
            void AddEditBox(uint dwIDCtl, [MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void AddSeparator(uint dwIDCtl);
            void AddText(uint dwIDCtl, [MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetControlLabel(uint dwIDCtl, [MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetControlState(uint dwIDCtl, out uint pdwState);
            void SetControlState(uint dwIDCtl, uint dwState);
            void GetEditBoxText(uint dwIDCtl, out IntPtr ppszText);
            void SetEditBoxText(uint dwIDCtl, [MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void GetCheckButtonState(uint dwIDCtl, out bool pbChecked);
            void SetCheckButtonState(uint dwIDCtl, bool bChecked);
        }
    }
}
