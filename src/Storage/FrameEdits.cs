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
            // Null for a whole preset or bank. For individual corrections keep
            // the baseline so ChangesFrom works even before the RAF is decoded.
            public Recipe Original;
        }

        // A frame can be revisited before the autosave timer fires. Null is a
        // pending reset and must also take precedence over the on-disk copy.
        readonly Dictionary<Frame,Snapshot> pending=new Dictionary<Frame,Snapshot>();

        internal static string PathFor(Frame frame)
        {
            string key=Store.PathKey(frame.FilePath)+"-"+frame.Length.ToString("X")+"-"+frame.WriteUtcTicks.ToString("X");
            return Path.Combine(Store.Root,"edits",key+".json");
        }

        internal Snapshot Read(Frame frame)
        {
            Snapshot saved;
            if(pending.TryGetValue(frame,out saved)) return saved;
            string path=PathFor(frame);
            if(!File.Exists(path)) return null;
            saved=Store.Read<Snapshot>(path);
            if(saved.Version!=1 || saved.Settings==null)
                throw new InvalidDataException(L.T("Неизвестный формат настроек кадра."));
            saved.Settings.Check();
            if(saved.Original!=null) saved.Original.Check();
            return saved;
        }

        internal void Remember(Frame frame,Recipe settings,Recipe original)
        {
            pending[frame]=new Snapshot { Version=1, Settings=settings.Copy(), Original=original };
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
