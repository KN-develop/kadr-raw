using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RawDesk
{
    // FileDrop contains original files, never rendered previews or edit settings.
    internal static class PhotoCopies
    {
        internal sealed class Result
        {
            public string[] Files,Errors;
            public int Skipped;
        }

        // May also be called by the menu. Do not query removable/network media here.
        internal static bool Supported(string path)
        {
            if(string.IsNullOrEmpty(path) || path.Length<3 || path.IndexOf(':',2)>=0) return false;
            try
            {
                string root=Path.GetPathRoot(path);
                return root.Length>=3 && !root.StartsWith(@"\\.\",StringComparison.Ordinal) &&
                    !root.StartsWith(@"\\?\",StringComparison.Ordinal) && Frame.Supports(path) &&
                    Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars())<0;
            }
            catch(ArgumentException) { return false; }
            catch(NotSupportedException) { return false; }
            catch(PathTooLongException) { return false; }
        }

        static string Destination(string folder,string source,int number)
        {
            string name=number==0?Path.GetFileName(source):
                Path.GetFileNameWithoutExtension(source)+"_"+number+Path.GetExtension(source);
            return Path.Combine(folder,name);
        }

        static bool Taken(string path) { return File.Exists(path) || Directory.Exists(path); }

        static string Copy(string folder,string source,int number,byte[] buffer)
        {
            // Only publish after closing and flushing the complete copy. A
            // short read, full disk or sharing violation cannot leave a RAF
            // with a valid-looking name. File.Move never replaces a collision.
            string temporary=Path.Combine(folder,Guid.NewGuid().ToString("N")+".part");
            bool created=false;
            try
            {
                using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        created=true;
                        int count;
                        while((count=input.Read(buffer,0,buffer.Length))>0) output.Write(buffer,0,count);
                        if(output.Length!=input.Length) throw new EndOfStreamException();
                        output.Flush(true);
                    }
                    File.SetLastWriteTimeUtc(temporary,File.GetLastWriteTimeUtc(source));
                }
                for(;;number++)
                {
                    string path=Destination(folder,source,number);
                    if(Taken(path)) continue;
                    try { File.Move(temporary,path); created=false; return path; }
                    catch(IOException) { if(!Taken(path)) throw; }
                }
            }
            finally { if(created) File.Delete(temporary); }
        }

        internal static Result Save(string folder,string[] paths,Action<string> progress=null,Func<bool> stop=null)
        {
            var files=new List<string>();
            var errors=new List<string>();
            var buffer=new byte[128*1024];
            // A RAW and its companion JPEG keep the same stem even when only
            // one of the proposed names already exists in the destination.
            var groups=paths.Where(Supported).Distinct(StringComparer.OrdinalIgnoreCase)
                .GroupBy(path=>Path.ChangeExtension(path,null),StringComparer.OrdinalIgnoreCase).ToArray();
            int skipped=paths.Length-groups.Sum(group=>group.Count());
            foreach(var group in groups)
            {
                int number=0;
                bool chosen=false;
                foreach(string source in group)
                {
                    if(stop!=null && stop()) break;
                    try
                    {
                        if(Directory.Exists(source)) { skipped++; continue; }
                        if(progress!=null) progress(Path.GetFileName(source));
                        if(!chosen)
                        {
                            while(group.Any(path=>Taken(Destination(folder,path,number)))) number++;
                            chosen=true;
                        }
                        files.Add(Copy(folder,source,number,buffer));
                    }
                    catch(Exception e) { errors.Add(source+"  ·  "+e.Message); }
                }
                if(stop!=null && stop()) break;
            }
            return new Result { Files=files.ToArray(),Errors=errors.ToArray(),Skipped=skipped };
        }
    }
}
