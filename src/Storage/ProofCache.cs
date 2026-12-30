using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RawDesk
{
    // Keep the original camera JPEG, before any local crop. The file name
    // identifies the RAF, requested quality and actual development parameters.
    internal sealed class ProofCache
    {
        readonly string directory;
        readonly object gate=new object();
        static readonly Regex Owned=new Regex(@"\A[A-F0-9]{64}-[FS]-[A-F0-9]{64}\.jpg\z");

        internal ProofCache(string root)
        {
            directory=Path.GetFullPath(Path.Combine(root,"preview-cache"));
        }

        internal string PathFor(Frame frame,Recipe settings,bool fast)
        {
            var recipe=settings.Copy();
            // Renaming/moving a recipe or changing its notes does not change the image.
            recipe.Name=recipe.Folder=recipe.Notes=recipe.SourceUrl=null;
            string key=Store.KeyHash(FrameEdits.FileKey(frame));
            string profile=Store.KeyHash("1\n"+Store.Encode(recipe));
            return Path.Combine(directory,key+(fast?"-S-":"-F-")+profile+".jpg");
        }

        static bool Unchanged(Frame frame)
        {
            var file=new FileInfo(frame.FilePath);
            return file.Exists && file.Length==frame.Length && file.LastWriteTimeUtc.Ticks==frame.WriteUtcTicks;
        }

        bool IsCacheDirectory()
        {
            var dir=new DirectoryInfo(directory);
            return dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint)==0;
        }

        internal bool Available(Frame frame,string path)
        {
            try
            {
                if(!File.Exists(path) || !IsCacheDirectory() || !Unchanged(frame)) return false;
                var file=new FileInfo(path);
                return (file.Attributes & FileAttributes.ReparsePoint)==0 && file.Length>=4 && file.Length<=256L*1024*1024;
            }
            catch(Exception) { return false; }
        }

        internal void Touch(string path)
        {
            try { File.SetLastWriteTimeUtc(path,DateTime.UtcNow); }
            catch(Exception) { } // Read-only media can still serve a cached image.
        }

        // Moving the verified temporary JPEG on the same volume avoids
        // re-encoding and makes the replacement visible in one step.
        internal bool Save(Frame frame,string path,string temporary)
        {
            try
            {
                if(!Unchanged(frame)) return false;
                Directory.CreateDirectory(directory);
                if(!IsCacheDirectory()) return false;
                if(File.Exists(path)) File.Replace(temporary,path,null,true);
                else File.Move(temporary,path);
                return true;
            }
            catch(Exception) { return false; } // A cache miss must never prevent previewing.
        }

        internal bool Forget(IEnumerable<Frame> frames)
        {
            var removed=new HashSet<string>(frames.Where(f=>f.IsRaf).Select(f=>Store.KeyHash(FrameEdits.FileKey(f))));
            return removed.Count==0 || Prune(long.MaxValue,name=>removed.Contains(name.Split('-')[0]));
        }

        internal bool Trim(long bytes,string newest=null)
        {
            if(newest==null) return Prune(bytes,name=>bytes==0);
            string keep=Path.GetFileName(newest);
            string prefix=keep.Substring(0,keep.LastIndexOf('-')+1);
            return Prune(bytes,name=>name!=keep && name.StartsWith(prefix,StringComparison.Ordinal));
        }

        // Remove superseded versions of the same quality first, then the
        // least recently viewed images. Leave all unrelated files alone.
        bool Prune(long bytes,Func<string,bool> obsolete)
        {
            lock(gate)
            {
                try
                {
                    if(!IsCacheDirectory()) return !Directory.Exists(directory);
                    var entries=new DirectoryInfo(directory).EnumerateFiles("*.jpg")
                        .Where(f=>Owned.IsMatch(f.Name) && (f.Attributes & FileAttributes.ReparsePoint)==0)
                        .ToArray();
                    long used=entries.Sum(f=>f.Length);
                    bool ok=true;
                    foreach(var f in entries.OrderByDescending(f=>obsolete(f.Name)).ThenBy(f=>f.LastWriteTimeUtc))
                    {
                        if(used<=bytes && !obsolete(f.Name)) break;
                        try
                        {
                            long length=f.Length;
                            f.Delete();
                            used-=length;
                        }
                        catch(Exception) { ok=false; }
                    }
                    return ok;
                }
                catch(Exception) { return false; }
            }
        }
    }
}
