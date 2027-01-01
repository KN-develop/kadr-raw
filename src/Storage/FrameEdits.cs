using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RawDesk
{
    internal sealed class FrameEdits
    {
        internal sealed class Snapshot
        {
            public int Version;
            public Recipe Settings;
            // Only the last explicitly applied bank can become active again after undoing edits.
            public int CameraBank;
            public int PreviousBank;
            public string PresetId;
            internal int BankOrigin { get { return CameraBank!=0?CameraBank:PreviousBank; } }
            // Null for a whole preset or bank. For individual corrections keep
            // the baseline so ChangesFrom works even before the RAF is decoded.
            public Recipe Original;
        }

        // A frame can be revisited before the autosave timer fires. Null is a
        // pending reset and must also take precedence over the on-disk copy.
        readonly Dictionary<Frame,Snapshot> pending=new Dictionary<Frame,Snapshot>();

        internal static string FileKey(Frame frame)
        {
            return Store.PathKey(frame.FilePath)+"-"+frame.Length.ToString("X")+"-"+frame.WriteUtcTicks.ToString("X");
        }

        internal static string PathFor(Frame frame)
        {
            return Path.Combine(Store.Root,"edits",FileKey(frame)+".json");
        }

        internal Snapshot Read(Frame frame)
        {
            Snapshot saved;
            return TryPending(frame,out saved)?saved:ReadSaved(frame);
        }

        // Snapshot pending changes on the UI thread before a thumbnail worker reads the disk.
        internal bool TryPending(Frame frame,out Snapshot saved)
        {
            return pending.TryGetValue(frame,out saved);
        }

        internal static Snapshot ReadSaved(Frame frame)
        {
            string path=PathFor(frame);
            if(!File.Exists(path)) return null;
            var saved=Store.Read<Snapshot>(path);
            if(saved.Version!=1 || saved.Settings==null || saved.CameraBank<0 || saved.CameraBank>7 ||
                saved.PreviousBank<0 || saved.PreviousBank>7 || (saved.CameraBank!=0 && saved.PreviousBank!=0) ||
                (saved.PresetId!=null && saved.BankOrigin!=0))
                throw new InvalidDataException(L.T("Неизвестный формат настроек кадра."));
            saved.Settings.Check();
            if(saved.Original!=null) saved.Original.Check();
            return saved;
        }

        internal static int LinkedBank(Recipe settings,int origin,Recipe[] camera)
        {
            return origin>0 && camera!=null && settings.SameAdjustments(camera[origin-1])?origin:0;
        }

        // Work on a private copy even when the previous change is still pending.
        internal Snapshot Draft(Frame frame)
        {
            var saved=Read(frame);
            if(saved!=null) return new Snapshot { Settings=saved.Settings.Copy(), Original=saved.Original,
                CameraBank=saved.CameraBank, PreviousBank=saved.PreviousBank, PresetId=saved.PresetId };
            var original=Preview.AsShot(frame.FilePath);
            return new Snapshot { Settings=original.Copy(), Original=original };
        }

        internal void Remember(Frame frame,Recipe settings,Recipe original,int bankOrigin,string presetId,Recipe[] camera)
        {
            int linked=LinkedBank(settings,bankOrigin,camera);
            pending[frame]=new Snapshot { Version=1, Settings=settings.Copy(), Original=original,
                CameraBank=linked, PreviousBank=linked==0?bankOrigin:0, PresetId=presetId };
            if(frame.Queue!=null && frame.ActiveProof==null) frame.Queue.Invalidate(frame);
        }

        internal void Reset(Frame frame) { pending[frame]=null; }

        internal void Flush()
        {
            foreach(var pair in pending.ToArray())
            {
                string path=PathFor(pair.Key);
                if(pair.Value!=null) Store.Save(path,pair.Value);
                else if(File.Exists(path)) File.Delete(path);
                pending.Remove(pair.Key);
            }
        }
    }
}
