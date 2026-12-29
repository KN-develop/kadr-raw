using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RawDesk
{
    internal static class FolderPicker
    {
        const uint FOS_NOCHANGEDIR = 0x8, FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40,
                   FOS_PATHMUSTEXIST = 0x800, FOS_DONTADDTORECENT = 0x02000000;
        const uint SIGDN_FILESYSPATH = 0x80058000;
        const int Cancelled = unchecked((int)0x800704C7);

        public static string Choose(Window owner, string title, string initialFolder)
        {
            var dialog = (IFileDialog)new FileOpenDialog();
            IShellItem initial = null, selected = null;
            try
            {
                uint flags;
                dialog.GetOptions(out flags);
                dialog.SetOptions(flags | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST |
                                  FOS_NOCHANGEDIR | FOS_DONTADDTORECENT);
                if (!String.IsNullOrWhiteSpace(title)) dialog.SetTitle(title);
                if (Directory.Exists(initialFolder))
                {
                    Guid iid = typeof(IShellItem).GUID;
                    if (SHCreateItemFromParsingName(Path.GetFullPath(initialFolder), IntPtr.Zero, ref iid, out initial) >= 0)
                        dialog.SetFolder(initial);
                }

                int hr = dialog.Show(owner == null ? IntPtr.Zero : new WindowInteropHelper(owner).EnsureHandle());
                if (hr == Cancelled) return null;
                Marshal.ThrowExceptionForHR(hr);
                dialog.GetResult(out selected);
                string path;
                selected.GetDisplayName(SIGDN_FILESYSPATH, out path);
                return Path.GetFullPath(path);
            }
            finally
            {
                if (selected != null) Marshal.ReleaseComObject(selected);
                if (initial != null) Marshal.ReleaseComObject(initial);
                Marshal.ReleaseComObject(dialog);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class FileOpenDialog { }

        // Vtable order from ShObjIdl_core.idl, including IModalWindow.Show.
        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex();
            void Advise(); void Unadvise();
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder();
            void SetFolder(IShellItem folder);
            void GetFolder(); void GetCurrentSelection(); void SetFileName(); void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel(); void SetFileNameLabel();
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(); void GetParent();
            void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }
    }
}
