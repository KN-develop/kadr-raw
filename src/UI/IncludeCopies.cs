using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        // Keep existing frame identities, edits and undo history. Reopening the
        // folder would discard them and present the integrity prompt again.
        internal void IncludeCopies(string[] paths)
        {
            if(paths.Length==0 || string.IsNullOrEmpty(State.Folder)) return;
            var comparer=StringComparer.OrdinalIgnoreCase;
            string folder=State.Folder.TrimEnd('\\');
            var queue=frames.Count>0?frames[0].Queue:
                hiddenRaws!=null && hiddenRaws.Length>0?hiddenRaws[0].Queue:
                new ThumbQueue(Win.Dispatcher,frameEdits,proofCache,rafScan)
                    { Edge=thumbnailEdge,FastProof=State.FastProof,LocalPreview=Editing };
            var copies=new List<Frame>();
            foreach(var path in paths.Distinct(comparer))
            {
                var file=new FileInfo(path);
                if(!comparer.Equals(file.DirectoryName.TrimEnd('\\'),folder) || !Frame.Supports(file.Name) || !file.Exists)
                    continue;
                copies.Add(new Frame { FilePath=file.FullName,Length=file.Length,
                    WriteUtcTicks=file.LastWriteTimeUtc.Ticks,Queue=queue });
            }
            if(copies.Count==0) return;
            if(edit && copies.Any(f=>f.IsCullOnly)) Mode(WorkspaceMode.Cull);
            var byPath=frames.ToDictionary(f=>f.FilePath,comparer);
            var stale=new HashSet<Frame>();
            foreach(var frame in copies)
            {
                // A name may have disappeared from disk since the roll opened.
                // Do not let its old card or colour follow the newly copied file.
                Frame previous;
                if(byPath.TryGetValue(frame.FilePath,out previous)) stale.Add(previous);
                byPath[frame.FilePath]=frame;
                if(marks.Remove(frame.Name)) Dirty(true);
            }
            if(stale.Count!=0)
            {
                ForgetHistory(stale);
                foreach(var jpeg in originByJpeg.Where(pair=>stale.Contains(pair.Key) || stale.Contains(pair.Value))
                    .Select(pair=>pair.Key).ToArray()) originByJpeg.Remove(jpeg);
            }
            frames=Frame.Ordered(byPath.Values,originByJpeg).ToList();
            if(copies.Any(f=>f.IsRaf))
            {
                rafCount=frames.Count(f=>f.IsRaf);
                CancelRafCheck();
            }
            CountLabels();
            if(!MatchesLabel(0)) labelFilter.Clear();
            if(copies.Any(f=>!MatchesType(f))) fileFilter=FileFilter.All;
            Rebind(0,copies.ToArray());
        }
    }
}
