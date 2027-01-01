using System;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RawDesk
{
    internal interface IImageClipboard
    {
        IDataObject Read();
        void Write(IDataObject data);
    }

    internal sealed class WindowsImageClipboard : IImageClipboard
    {
        public IDataObject Read() { return Clipboard.GetDataObject(); }
        public void Write(IDataObject data) { Clipboard.SetDataObject(data,true); }
    }

    internal sealed partial class Shell
    {
        internal IImageClipboard ImageClipboard=new WindowsImageClipboard();
        bool CanPasteImages
        {
            get { return folderRequest>0 && !busy && !readingFolder && !Cropping && !string.IsNullOrEmpty(State.Folder); }
        }

        internal bool FileShortcut(Key key,ModifierKeys modifiers,bool repeat)
        {
            if(Editing && modifiers==(ModifierKeys.Control|ModifierKeys.Shift) && (key==Key.C || key==Key.V))
            {
                if(!repeat && CanTransferEdits)
                {
                    if(key==Key.C) CopyPhotoEdits(current);
                    else PastePhotoEdits(SelectedFrames());
                }
                return true;
            }
            if(modifiers!=ModifierKeys.Control || (key!=Key.C && key!=Key.V)) return false;
            if(!repeat)
            {
                if(key==Key.C) CopyImages(SelectedFrames());
                else PasteImages();
            }
            return true;
        }

        void CopyImages(Frame[] selection)
        {
            if(Cropping || deleting || readingFolder || selection.Length==0) return;
            try
            {
                var files=new StringCollection();
                files.AddRange(selection.Select(f=>f.FilePath).ToArray());
                var data=new DataObject();
                data.SetFileDropList(files);
                ImageClipboard.Write(data);
                Note(L.F("Файлов в буфере обмена  ·  {0}",files.Count));
            }
            catch(Exception e) { Note(L.F("Не удалось скопировать файлы в буфер обмена. {0}",e.Message)); }
        }

        async void PasteImages()
        {
            if(!CanPasteImages || PastingAdjustments)
            {
                if(string.IsNullOrEmpty(State.Folder)) Note(L.T("Сначала откройте папку для вставки файлов."));
                return;
            }
            int request=folderRequest;
            string folder=State.Folder;
            string[] paths;
            try
            {
                // Request only native file drops, never a bitmap or a text conversion.
                var data=ImageClipboard.Read();
                paths=data==null?null:data.GetData(DataFormats.FileDrop,false) as string[];
            }
            catch(Exception e) { Note(L.F("Не удалось прочитать буфер обмена. {0}",e.Message)); return; }
            if(paths==null || paths.Length==0)
            {
                Note(L.T("В буфере обмена нет файлов. Скопируйте файлы RAW или JPEG."));
                return;
            }
            if(request!=folderRequest || !CanPasteImages) return;
            bool batch=paths.Length>1,active=true;
            int processed=0;
            Busy(true,batch);
            Activity(L.T("Копирование файлов…"));
            string summary,detail=null,firstError=null;
            try
            {
                IProgress<string> progress=new Progress<string>(name=>
                {
                    if(active) Activity(L.F("Копирование  ·  {0} из {1}  ·  {2}",++processed,paths.Length,name));
                });
                var result=await Task.Run(()=>PhotoCopies.Save(folder,paths,progress.Report,()=>stop));
                summary=(stop?L.T("Остановлено")+"  ·  ":"")+L.F("Вставлено файлов  ·  {0} из {1}",result.Files.Length,paths.Length);
                if(result.Skipped>0) summary+="  ·  "+L.F("Пропущено  ·  {0}",result.Skipped);
                if(result.Errors.Length>0)
                {
                    summary+="  ·  "+L.F("Ошибок  ·  {0}",result.Errors.Length);
                    firstError=result.Errors[0];
                    detail=string.Join("\n",result.Errors);
                }
                if(request==folderRequest && result.Files.Length>0) IncludeCopies(result.Files);
            }
            catch(Exception e) { summary=L.F("Не удалось вставить файлы. {0}",e.Message); }
            finally { active=false; Busy(false,false); }
            T("Status").Text=summary;
            T("Status").ToolTip=folder+"\n"+(detail??summary);
            if(request!=folderRequest) summary+="\n"+folder;
            Note(firstError==null?summary:summary+"\n"+firstError);
        }

        // Opening a context menu must not read the user's clipboard.
        void AddFileActions(ContextMenu menu,Style style,Frame[] selection)
        {
            int request=folderRequest;
            var copy=new MenuItem { Name="CopyFiles",Header=L.T("Копировать файлы"),Icon="\uE8A5",
                Style=style,InputGestureText="Ctrl+C",IsEnabled=selection.Length>0 && !readingFolder };
            copy.Click+=delegate
            {
                menu.IsOpen=false;
                if(copy.IsEnabled && request==folderRequest) CopyImages(selection);
            };
            var paste=new MenuItem { Name="PasteFiles",Header=L.T("Вставить файлы"),Icon="\uE896",
                Style=style,InputGestureText="Ctrl+V",IsEnabled=CanPasteImages };
            paste.Click+=delegate
            {
                menu.IsOpen=false;
                if(paste.IsEnabled && request==folderRequest) PasteImages();
            };
            menu.Items.Add(copy);
            menu.Items.Add(paste);
        }
    }
}
