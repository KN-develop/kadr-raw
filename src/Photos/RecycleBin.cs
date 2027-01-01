using System;
using System.IO;
using System.Runtime.InteropServices;

namespace RawDesk
{
    // Called on an STA thread. A batch supplies no owner and draws its own progress.
    internal static class RecycleBin
    {
        const uint FOF_SILENT=0x4, FOF_NOERRORUI=0x400, FOFX_EARLYFAILURE=0x100000;
        const uint FOF_NOCONFIRMATION=0x10, FOF_ALLOWUNDO=0x40, FOF_NO_CONNECTED_ELEMENTS=0x2000, FOF_WANTNUKEWARNING=0x4000,
            FOFX_RECYCLEONDELETE=0x80000, FOFX_ADDUNDORECORD=0x20000000;
        const uint TSF_DELETE_RECYCLE_IF_POSSIBLE=0x80;
        const int E_ABORT=unchecked((int)0x80004004);

        public static bool Move(string path, IntPtr owner)
        {
            if(!File.Exists(path) || !Frame.Supports(path))
                throw new IOException(L.F("Выберите существующий файл {0} или JPEG.",Frame.RawFormats));
            path=Path.GetFullPath(path);
            if(path.IndexOf(':',2)>=0 || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException(L.T("Выберите обычный файл фотографии без ссылки или дополнительного потока."));
            if(path.StartsWith(@"\\",StringComparison.Ordinal) ||
                new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
                throw new NotSupportedException(L.T("Для этого диска корзина Windows недоступна."));

            var guard=new Guard(path);
            IFileOperation operation=null;
            IntPtr item=IntPtr.Zero;
            try
            {
                var iid=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"); // IShellItem
                SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item);
                operation=(IFileOperation)new FileOperation();
                uint flags=FOFX_RECYCLEONDELETE | FOF_ALLOWUNDO | FOFX_ADDUNDORECORD |
                    FOF_NO_CONNECTED_ELEMENTS | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING;
                // A shell dialog owned by the viewer can reactivate it on every file.
                // Keep the permanent-delete veto and warning even for background moves.
                if(owner!=IntPtr.Zero) operation.SetOwnerWindow(owner);
                else flags|=FOF_SILENT | FOF_NOERRORUI | FOFX_EARLYFAILURE;
                operation.SetOperationFlags(flags);
                operation.DeleteItem(item,guard);
                int result=operation.PerformOperations();
                if(guard.Refused) throw new NotSupportedException(L.T("Windows не может поместить этот файл в корзину."));
                if(guard.Result<0) result=guard.Result;
                if(result==E_ABORT || (uint)result==0x800704C7 || (uint)result==0x80270000 ||
                    (uint)result==0x80270001 || guard.Result==0x00270005) return false;
                if(result<0) throw new IOException(L.T("Ошибка перемещения в корзину Windows (0x")+result.ToString("X8")+").");
                if(operation.GetAnyOperationsAborted() && owner!=IntPtr.Zero) return false;
                if(!guard.Recycled || File.Exists(path))
                    throw new IOException(L.T("Windows не подтвердила перемещение файла в корзину. Проверьте папку и корзину."));
                return true;
            }
            catch(COMException e) { throw new IOException(L.T("Не удалось переместить файл в корзину Windows. ")+e.Message,e); }
            finally
            {
                if(operation!=null) Marshal.ReleaseComObject(operation);
                if(item!=IntPtr.Zero) Marshal.Release(item);
            }
        }

        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
        static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IntPtr item);

        [ComImport,Guid("3AD05575-8857-4850-9277-11B85BDB8E09")]
        class FileOperation { }

        // Keep the native vtable order. Only the single-item operation is used.
        [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            void Advise(); void Unadvise();
            void SetOperationFlags(uint flags);
            void SetProgressMessage(); void SetProgressDialog(); void SetProperties();
            void SetOwnerWindow(IntPtr owner);
            void ApplyPropertiesToItem(); void ApplyPropertiesToItems(); void RenameItem(); void RenameItems();
            void MoveItem(); void MoveItems(); void CopyItem(); void CopyItems();
            void DeleteItem(IntPtr item,IFileOperationProgressSink sink);
            void DeleteItems(); void NewItem();
            [PreserveSig] int PerformOperations();
            [return:MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
        }

        [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
        sealed class Guard : IFileOperationProgressSink
        {
            readonly string path;
            public Guard(string path) { this.path=path; }
            public bool Refused, Recycled;
            public int Result;
            public int PreDeleteItem(uint flags,IntPtr item)
            {
                if(!File.Exists(path)) return E_ABORT; // A folder must never replace a file in a queued request.
                // Veto a permanent delete before the shell touches the file.
                Refused=(flags & TSF_DELETE_RECYCLE_IF_POSSIBLE)==0;
                return Refused ? E_ABORT : 0;
            }
            public void PostDeleteItem(uint flags,IntPtr item,int result,IntPtr recycled)
            {
                Result=result;
                Recycled=result>=0 && recycled!=IntPtr.Zero;
            }
            public void StartOperations() { }
            public void FinishOperations(int hr) { }
            public void PreRenameItem(uint flags,IntPtr item,IntPtr name) { }
            public void PostRenameItem(uint flags,IntPtr item,IntPtr name,int hr,IntPtr dest) { }
            public void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name) { }
            public void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int hr,IntPtr dest) { }
            public void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name) { }
            public void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int hr,IntPtr dest) { }
            public void PreNewItem(uint flags,IntPtr folder,IntPtr name) { }
            public void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr template,uint attrs,int hr,IntPtr dest) { }
            public void UpdateProgress(uint total,uint done) { }
            public void ResetTimer() { }
            public void PauseTimer() { }
            public void ResumeTimer() { }
        }
    }

    [ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperationProgressSink
    {
        void StartOperations();
        void FinishOperations(int hr);
        void PreRenameItem(uint flags,IntPtr item,IntPtr name);
        void PostRenameItem(uint flags,IntPtr item,IntPtr name,int hr,IntPtr dest);
        void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);
        void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int hr,IntPtr dest);
        void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);
        void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int hr,IntPtr dest);
        [PreserveSig] int PreDeleteItem(uint flags,IntPtr item);
        void PostDeleteItem(uint flags,IntPtr item,int result,IntPtr recycled);
        void PreNewItem(uint flags,IntPtr folder,IntPtr name);
        void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr template,uint attrs,int hr,IntPtr dest);
        void UpdateProgress(uint total,uint done);
        void ResetTimer();
        void PauseTimer();
        void ResumeTimer();
    }
}
