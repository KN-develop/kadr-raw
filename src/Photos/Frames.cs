using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.ComponentModel;

namespace RawDesk
{
    internal sealed class Frame : INotifyPropertyChanged
    {
        static readonly string[] OtherRawTypes = { "NEF", "CR2", "CR3", "ARW", "SR2", "SRF", "DNG", "RAW" };
        static readonly string[] OtherRasterTypes = { "PNG", "BMP", "TIF", "TIFF" };
        public static readonly string CullFormats = string.Join(", ",OtherRawTypes);
        public static readonly string RawFormats = "RAF, " + CullFormats;
        string filePath;
        public string FilePath
        {
            get { return filePath; }
            set { filePath=value; Kind=FileKind(value); }
        }
        public string Name { get { return Path.GetFileName(FilePath); } }
        public string Stem { get { return Path.GetFileNameWithoutExtension(FilePath); } }
        public string CompactStem
        {
            get
            {
                string stem=Stem;
                var number=Regex.Match(stem,@"[0-9]{4}(?:_[1-9][0-9]*)?$");
                return number.Success?number.Value:stem;
            }
        }
        public string Kind { get; private set; }
        internal long Length, WriteUtcTicks;
        public bool IsRaf { get { return Kind=="RAF"; } }
        public bool IsJpeg { get { return Kind=="JPG" || Kind=="JPEG"; } }
        public bool IsCullOnly { get { return Array.IndexOf(OtherRawTypes,Kind)>=0; } }
        public bool IsRaw { get { return IsRaf || IsCullOnly; } }
        public bool IsRaster { get { return !IsRaw; } }
        public bool HasImageDraft { get; private set; }
        internal void ShowDraft(bool active)
        {
            if(IsRaf || HasImageDraft==active) return;
            HasImageDraft=active;
            Changed("HasImageDraft");
        }
        public string PreviewTitle { get { return IsRaw ? L.F("Превью {0}",Kind) : IsJpeg?"JPEG":Kind=="TIF"?"TIFF":Kind; } }
        // A valid embedded preview can survive damage to the sensor data.
        internal RafStatus Integrity { get; private set; }
        internal void SetIntegrity(RafStatus status)
        {
            if(!IsRaf || status==Integrity) return;
            Integrity=status;
            Changed("IntegritySign"); Changed("IntegrityHint"); Changed("CardHint");
        }
        internal bool SuspectRaf
        {
            get
            {
                switch(Integrity)
                {
                    case RafStatus.InvalidHeader:
                    case RafStatus.Truncated:
                    case RafStatus.InvalidSamples:
                    case RafStatus.RepeatedBlock:
                    case RafStatus.ShiftedRows: return true;
                    default: return false;
                }
            }
        }
        public string IntegritySign { get { return SuspectRaf?"!":Integrity==RafStatus.Unreadable?"?":null; } }
        public string IntegrityHint
        {
            get
            {
                if(!IsRaf) return null;
                switch(Integrity)
                {
                    case RafStatus.NoIssues: return L.T("Признаков повреждения RAF не обнаружено");
                    case RafStatus.HeaderOnly: return L.T("Проверен только заголовок RAF");
                    case RafStatus.InvalidHeader: return L.T("Возможно повреждение RAF · Неверный заголовок");
                    case RafStatus.Truncated: return L.T("Возможно повреждение RAF · Файл неполный");
                    case RafStatus.InvalidSamples: return L.T("Возможно повреждение RAF · Ошибка в данных матрицы");
                    case RafStatus.RepeatedBlock: return L.T("Возможно повреждение RAF · Повтор блока данных матрицы");
                    case RafStatus.ShiftedRows: return L.T("Возможно повреждение RAF · Сдвиг строк матрицы");
                    case RafStatus.Unreadable: return L.T("Не удалось прочитать RAF для проверки");
                    default: return L.T("Целостность RAF не проверена");
                }
            }
        }
        public int Label;
        public bool IsCurrent { get; private set; }
        public void SetCurrent(bool value)
        {
            if(IsCurrent==value) return;
            IsCurrent=value; Changed("IsCurrent");
        }
        public static readonly string[] Colors = {"#858990","#F16F6C","#F6C952","#62CD91","#67A8FF","#BC91F1"};
        public static string[] Names { get { return new[] {L.T("Без метки"),L.T("Красная"),L.T("Жёлтая"),L.T("Зелёная"),L.T("Синяя"),L.T("Фиолетовая")}; } }
        public static readonly int[] Keys = {0,6,7,8,9,5};
        public Brush Dot { get { return Label==0 ? Brushes.Transparent : Shell.Ink(Colors[Label]); } }
        public void Mark(int label) { Label=label; Changed("Dot"); }
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string name) { if (PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs(name)); }
        internal ThumbQueue Queue;
        internal BitmapSource Small;
        // Only the active viewer lends its uncropped proof to the filmstrip.
        internal BitmapSource ActiveProof;
        internal int ThumbEdge;
        internal bool Error;
        public BitmapSource Thumb
        {
            get
            {
                if (Queue!=null) Queue.Ask(this);
                return Small;
            }
        }
        internal void Notify() { Changed("Thumb"); }
        static string FileKind(string path)
        {
            string ext=Path.GetExtension(path);
            return ext.Length==0?"":ext.Substring(1).ToUpperInvariant();
        }
        public static bool CullOnly(string path) { return Array.IndexOf(OtherRawTypes,FileKind(path))>=0; }
        internal static string OtherRaster(string path)
        {
            string kind=FileKind(path);
            return Array.IndexOf(OtherRasterTypes,kind)>=0?kind:null;
        }
        public static bool Supports(string path)
        {
            string kind=FileKind(path);
            return kind=="RAF" || kind=="JPG" || kind=="JPEG" || Array.IndexOf(OtherRawTypes,kind)>=0 ||
                Array.IndexOf(OtherRasterTypes,kind)>=0;
        }
        public Frame PairRaw { get; private set; }
        internal Frame[] LinkedJpegs { get; private set; }
        public string PairHint
        {
            get
            {
                if(PairRaw==null) return null;
                return IsRaw ? L.T("Связанные JPEG\n")+string.Join("\n",LinkedJpegs.Select(f=>f.Name)) :
                    L.F("Исходный {0}  ·  {1}",PairRaw.Kind,PairRaw.Name);
            }
        }
        public string CardHint
        {
            get
            {
                string pair=PairHint;
                return Name+(IsRaf?"\n"+IntegrityHint:"")+(pair==null?"":"\n"+pair)+
                    L.T("\nCtrl — отдельные кадры  ·  Shift — диапазон");
            }
        }
        public bool LinkLeft { get; private set; }
        public bool LinkRight { get; private set; }
        // Keep the badge for a hidden companion, but only draw a line from a visible RAW.
        public static void LinkVisible(List<Frame> visible)
        {
            Frame previous=null;
            foreach(var frame in visible)
            {
                frame.LinkLeft=previous!=null && frame.PairRaw!=null && frame.PairRaw==previous.PairRaw &&
                    (previous==frame.PairRaw || previous.LinkLeft);
                frame.LinkRight=false;
                if(frame.LinkLeft) previous.LinkRight=true;
                previous=frame;
            }
        }

        // Develop writes stem_1.jpg, stem_2.jpg, etc. Strip just one such
        // suffix, preserving camera sequence numbers like IMG_0001.
        static readonly Regex CopySuffix=new Regex(@"_[1-9][0-9]*$");
        static void IndexRaw(Dictionary<string,Frame> index,string key,Frame raw)
        {
            index[key]=index.ContainsKey(key)?null:raw; // Ambiguous name.
        }
        public static IEnumerable<Frame> Ordered(IEnumerable<Frame> frames,IDictionary<Frame,Frame> origins=null)
        {
            var comparer=StringComparer.OrdinalIgnoreCase;
            var sorted=frames.OrderBy(f=>f.Stem,comparer).ThenBy(f=>f.Name,comparer).ToArray();
            var exact=new Dictionary<string,Frame>(comparer);
            var numbered=new Dictionary<string,Frame>(comparer);
            foreach(var file in sorted)
            {
                file.PairRaw=null;
                file.LinkedJpegs=null;
                if(!file.IsRaw) continue;
                string key=Path.ChangeExtension(file.FilePath,null);
                IndexRaw(exact,key,file);
                string stem=CopySuffix.Replace(key,"");
                if(stem!=key) IndexRaw(numbered,stem,file);
            }
            var sources=origins!=null && origins.Count>0 ? new HashSet<Frame>(sorted.Where(f=>f.IsRaw)) : null;
            foreach(var jpeg in sorted.Where(f=>f.IsJpeg))
            {
                Frame raw,source;
                string key=Path.ChangeExtension(jpeg.FilePath,null);
                if(sources!=null && origins.TryGetValue(jpeg,out source) && sources.Contains(source) &&
                    comparer.Equals(Path.GetDirectoryName(source.FilePath),Path.GetDirectoryName(jpeg.FilePath)))
                    jpeg.PairRaw=source;
                else
                {
                    if(!exact.TryGetValue(key,out raw) && !exact.TryGetValue(CopySuffix.Replace(key,""),out raw))
                        numbered.TryGetValue(key,out raw);
                    jpeg.PairRaw=raw;
                }
            }

            // Keep every JPEG selectable. Place all copies immediately after
            // their source, even if unrelated names sort between them.
            var linked=sorted.Where(f=>f.PairRaw!=null).ToLookup(f=>f.PairRaw);
            foreach(var file in sorted)
            {
                if(file.PairRaw!=null) continue;
                var copies=linked[file];
                if(copies.Any())
                {
                    file.PairRaw=file;
                    file.LinkedJpegs=copies.ToArray();
                }
                yield return file;
                foreach(var jpeg in copies) yield return jpeg;
            }
        }
        public static List<Frame> List(string path, ThumbQueue thumbs)
        {
            // Directory enumeration already supplies both values, even on a slow card.
            return Ordered(new DirectoryInfo(path).EnumerateFiles().Where(file=>Supports(file.Name))
                .Select(file=>new Frame { FilePath=file.FullName, Queue=thumbs,
                    Length=file.Length, WriteUtcTicks=file.LastWriteTimeUtc.Ticks })).ToList();
        }
    }

    // Only the currently visible (virtualized) list items request a thumbnail.
    internal sealed class ThumbQueue
    {
        readonly Dispatcher ui;
        readonly FrameEdits edits;
        readonly ProofCache proofs;
        readonly RafScanQueue scan;
        readonly LinkedList<Frame> pending = new LinkedList<Frame>();
        readonly LinkedList<Frame> cached = new LinkedList<Frame>();
        const int MaxPixels=16*1024*1024; // About 64 MiB at 32 bits per pixel.
        int cachedPixels;
        bool running;
        public int Edge { get; set; }
        public bool FastProof { get; set; }
        public bool LocalPreview { get; set; }
        public ThumbQueue(Dispatcher dispatcher,FrameEdits edits=null,ProofCache proofs=null,RafScanQueue scan=null)
        {
            ui=dispatcher; Edge=240; this.edits=edits; this.proofs=proofs; this.scan=scan;
        }
        bool NeedsImage(Frame frame) { return !frame.Error && frame.ThumbEdge<Edge; }
        public void Ask(Frame frame)
        {
            if(scan!=null && frame.IsRaf) scan.Prioritize(frame);
            if (!NeedsImage(frame) || pending.Contains(frame)) return;
            pending.AddFirst(frame);
            if (pending.Count>96) pending.RemoveLast();
            if (!running) Pump();
        }
        public void Invalidate(Frame frame)
        {
            // A batch can include thousands of off-screen RAFs. Let only bound
            // cards ask for a new decode, without displacing visible requests.
            if(frame.ThumbEdge==0) return;
            frame.ThumbEdge=0;
            frame.Error=false;
            frame.Notify();
        }
        BitmapSource CachedProof(Frame frame,int edge,bool fast,FrameEdits.Snapshot saved)
        {
            var settings=saved==null?new Recipe():saved.Settings.ChangesFrom(saved.Original);
            string path=proofs.PathFor(frame,settings,fast);
            if(!proofs.Available(frame,path)) return null;
            var image=Preview.Thumbnail(frame,edge,path);
            // The RAF or the cache entry could change during decoding.
            return proofs.Available(frame,path)?image:null;
        }
        void Keep(Frame frame,BitmapSource image)
        {
            if (frame.Small!=null)
            {
                cached.Remove(frame);
                cachedPixels-=frame.Small.PixelWidth*frame.Small.PixelHeight;
            }
            frame.Small=image;
            // A smaller result is already at native resolution.
            if (Math.Max(image.PixelWidth,image.PixelHeight)<frame.ThumbEdge) frame.ThumbEdge=int.MaxValue;
            cached.AddLast(frame);
            cachedPixels+=image.PixelWidth*image.PixelHeight;
            while (cached.Count>1 && (cached.Count>380 || cachedPixels>MaxPixels))
            {
                var old=cached.First.Value;
                cached.RemoveFirst();
                cachedPixels-=old.Small.PixelWidth*old.Small.PixelHeight;
                old.Small=null;
                old.ThumbEdge=0;
                old.Error=false;
            }
        }
        void Pump()
        {
            // The requested size may change while this item waits for another decode.
            while (pending.Count>0 && !NeedsImage(pending.First.Value)) pending.RemoveFirst();
            running = pending.Count>0;
            if (!running) return;
            var frame=pending.First.Value;
            pending.RemoveFirst();
            int edge=Edge;
            bool fast=FastProof,localPreview=LocalPreview;
            // Editing renders the RAF's embedded preview, including for
            // local JPEG copies. Camera proofs belong to the other modes.
            bool useProof=frame.IsRaf && proofs!=null && !localPreview;
            var active=frame.ActiveProof;
            FrameEdits.Snapshot saved=null;
            bool hasPending=useProof && edits!=null && edits.TryPending(frame,out saved);
            frame.ThumbEdge=edge; // Deduplicate in-flight requests, still allowing a larger one.
            ThreadPool.QueueUserWorkItem(delegate
            {
                BitmapSource small=null;
                bool draft=false;
                if(useProof)
                {
                    try
                    {
                        small=active!=null?Preview.Thumbnail(frame,edge,proof:active):
                            CachedProof(frame,edge,fast,hasPending?saved:FrameEdits.ReadSaved(frame));
                    }
                    catch { } // A stale edit or damaged cached JPEG still has an embedded preview.
                }
                try { if(small==null) small=Preview.Thumbnail(frame,edge,onCrop:c=>draft=c.ChangesPixels); }
                catch { } // An unreadable thumbnail must not hide an otherwise selectable file.
                ui.BeginInvoke(DispatcherPriority.Background,new Action(delegate
                {
                    // A change can invalidate this decode before the next request starts.
                    if(frame.IsRaf && localPreview!=LocalPreview) Invalidate(frame);
                    if (frame.ThumbEdge==0) { Pump(); return; }
                    frame.ShowDraft(draft);
                    frame.Error=small==null;
                    if (small!=null) Keep(frame,small);
                    frame.Notify();
                    Pump();
                }));
            });
        }
    }

    internal sealed class DisplayFrame
    {
        public BitmapSource Image;
        public PhotoInfo Info=new PhotoInfo();
        public string Error;
        public Crop Crop=new Crop();
        public string CropError;
        public int[][] Hist;
        public static int[][] Histogram(BitmapSource source)
        {
            double scale=Math.Min(1.0,380.0 / Math.Max(source.PixelWidth,source.PixelHeight));
            BitmapSource scaled=scale==1 ? source : new TransformedBitmap(source,new ScaleTransform(scale,scale));
            var bitmap=new FormatConvertedBitmap(scaled,PixelFormats.Bgr24,null,0);
            byte[] data=new byte[bitmap.PixelWidth*bitmap.PixelHeight*3];
            bitmap.CopyPixels(data,bitmap.PixelWidth*3,0);
            var hist=new[]{new int[128],new int[128],new int[128]};
            for (int i=0;i<data.Length;i+=3)
                for(int c=0;c<3;c++) hist[2-c][data[i+c]>>1]++;
            return hist;
        }
        public static DisplayFrame Load(Frame f)
        {
            var content=new DisplayFrame();
            try { content.Image=Preview.Decode(f.FilePath,2560,content.Info); }
            catch(Exception e) { content.Error=e.Message; }
            try { content.Crop=CropStore.Read(f); }
            catch(Exception e) { content.CropError=e.Message; }
            if (content.Image!=null) try { content.Hist=Histogram(content.Image); } catch { }
            return content;
        }
    }

    // One foreground request and nearest neighbours. Dropping superseded work
    // keeps holding an arrow key from building an unbounded decode queue.
    internal sealed class ImageCache
    {
        readonly Dispatcher ui;
        readonly List<Frame> targets = new List<Frame>();
        readonly Dictionary<Frame,DisplayFrame> cache = new Dictionary<Frame,DisplayFrame>();
        Frame loading;
        Crop loadingCrop;
        public Action<Frame,DisplayFrame> Ready;
        public ImageCache(Dispatcher dispatcher) { ui=dispatcher; }
        public void Invalidate(Frame frame) { cache.Remove(frame); }
        public void SetCrop(Frame frame,Crop crop)
        {
            // A paste may also hit a prefetched neighbour or a decode still in flight.
            if(loading==frame) loadingCrop=crop;
            DisplayFrame data;
            if(cache.TryGetValue(frame,out data)) { data.Crop=crop; data.CropError=null; }
        }
        public void Request(List<Frame> list,int index,int direction)
        {
            targets.Clear();
            if (index>=0 && index<list.Count)
                foreach (int i in new[]{0,1,-1,2,-2})
                {
                    int n=index+i*direction;
                    if (n>=0 && n<list.Count) targets.Add(list[n]);
                }
            foreach (var f in cache.Keys.Where(f=>!targets.Contains(f)).ToArray()) cache.Remove(f);
            if (targets.Count>0 && cache.ContainsKey(targets[0])) Ready(targets[0],cache[targets[0]]);
            Pump();
        }
        void Pump()
        {
            if (loading!=null) return;
            var f=targets.FirstOrDefault(x=>!cache.ContainsKey(x));
            if (f==null) return;
            loading=f;
            ThreadPool.QueueUserWorkItem(delegate
            {
                var data=DisplayFrame.Load(f);
                ui.BeginInvoke(new Action(delegate
                {
                    if(loadingCrop!=null) { data.Crop=loadingCrop; data.CropError=null; loadingCrop=null; }
                    loading=null;
                    if (targets.Contains(f))
                    {
                        cache[f]=data;
                        if (f==targets[0]) Ready(f,data);
                    }
                    Pump();
                }));
            });
        }
    }
}
