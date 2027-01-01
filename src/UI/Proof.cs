using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        // The on-screen proof, the next edit and the USB transfer have different
        // lifetimes. An obsolete transfer must still finish its camera cleanup.
        sealed class ProofRun
        {
            public bool Automatic, Discard, Fast;
            public int Revision;
        }
        ProofRun runningProof;
        readonly ProofCache proofCache=new ProofCache(Store.Root);
        readonly object proofDecode=new object();
        volatile int proofRead;
        bool readingProof,clearingProofCache;
        sealed class ProofView
        {
            internal string Path;
            internal BitmapSource Image;
            internal int[][] Histogram;
        }
        // Most often the photographer steps back one frame. Keep at most two
        // decoded proofs, including the current one. Older JPEGs stay on disk.
        ProofView recentProof,previousProof;
        int proofRevision;
        bool proofFast,proofSaved;
        bool CurrentProof { get { return proof!=null && proofRevision==revision && proofFast==State.FastProof; } }
        readonly DispatcherTimer proofDelay=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };

        void SetProofControls()
        {
            Click("Proof",delegate { RequestProof(false); });
            Click("ResetProof",delegate
            {
                ClearProof(forget:true);
                RefreshImage();
                if(zoom>0 && detail==null && local!=null) Detail();
            });
            var auto=Q<CheckBox>("AutoProof");
            auto.IsChecked=State.AutoProof;
            auto.Checked+=delegate { State.AutoProof=true; Dirty(); if(frameEdited || proof!=null) QueueRestoredProof(); };
            auto.Unchecked+=delegate
            {
                State.AutoProof=false; Dirty();
                if(runningProof!=null && runningProof.Automatic) runningProof.Discard=true;
                CancelQueuedProof();
            };
            var fast=Q<CheckBox>("FastProof");
            fast.IsChecked=State.FastProof;
            fast.Checked+=delegate { SetProofSize(true); };
            fast.Unchecked+=delegate { SetProofSize(false); };
        }

        void SetProofSize(bool fast)
        {
            CancelProofRead();
            State.FastProof=fast;
            RefreshCachedThumbnails();
            Dirty();
            // Quality is a viewer preference. It must not edit a RAF or cancel a bank selection.
            if(State.AutoProof && (frameEdited || proof!=null || (runningProof!=null && !runningProof.Discard)))
            {
                if(runningProof!=null && runningProof.Fast!=fast) runningProof.Discard=true;
                proofDelay.Stop();
                QueueRestoredProof();
            }
            UpdateProofBadge();
        }

        void RefreshCachedThumbnails()
        {
            if(frames.Count==0) return;
            frames[0].Queue.FastProof=State.FastProof;
            foreach(var frame in frames)
                if(frame.IsRaf && frame.ActiveProof==null) frame.Queue.Invalidate(frame);
        }

        // The timer survives a language change, unlike the window's controls.
        void SetupProofDelay()
        {
            proofDelay.Tick+=delegate
            {
                // Keep one pending request until the device and the editor are free.
                if(busy || Win.OwnedWindows.Count>0 || !Win.IsEnabled) return;
                proofDelay.Stop();
                if(State.AutoProof) RequestProof(true);
            };
        }
        void QueueProof()
        {
            proofDelay.Stop();
            if(State.AutoProof && edit && current!=null && current.IsRaf) proofDelay.Start();
            UpdateProofBadge();
        }
        void QueueRestoredProof()
        {
            // Switching modes can retain a finished proof or a live transfer.
            if(readingProof || !State.AutoProof || CurrentProof || (runningProof!=null && !runningProof.Discard &&
                runningProof.Revision==revision && runningProof.Fast==State.FastProof)) return;
            QueueProof();
        }
        void CancelQueuedProof()
        {
            proofDelay.Stop();
            UpdateProofBadge();
        }
        void ClearProof(bool forget=false)
        {
            CancelProofRead();
            if(forget && current!=null && current.IsRaf)
            {
                if(!proofCache.Forget(new[]{current})) Note(L.T("Не удалось удалить часть превью из кэша."));
                recentProof=previousProof=null;
            }
            if(runningProof!=null) runningProof.Discard=true;
            if(proof!=null) cropCache.Remove(proof);
            if(current!=null && current.IsRaf)
            {
                current.ActiveProof=null;
                // While editing, retain the last result just like the viewer. Once
                // we leave, only a proof matching this RAF's saved settings may stay.
                if(forget || (proof!=null && (!CurrentProof || !proofSaved))) current.Queue.Invalidate(current);
            }
            comparing=false; proof=null; proofHistogram=null;
            CancelQueuedProof();
        }
        void UpdateProofBadge()
        {
            bool pending=readingProof || proofDelay.IsEnabled || (runningProof!=null && !runningProof.Discard);
            Show("ResetProof",!Editing && (proof!=null || pending));
            if(current==null) return;
            string source=current.PreviewTitle;
            if(Editing)
            {
                if(comparing) source=L.T("До коррекции");
                else if(local!=null && local.Crop.Edits.ChangesPixels) source+="   ·   "+L.T("С коррекцией");
            }
            else if(proof!=null && shownSource==proof)
            {
                string title=proofFast?L.T("Быстрое превью"):L.T("Предпросмотр");
                source=pending?L.F("{0}   ·   Обновление…",title):
                    CurrentProof?L.F("{0}   ·   Пробел для сравнения",title):L.F("{0}   ·   Настройки изменены",title);
            }
            else if(comparing && (proof!=null || pending)) source=L.T("Оригинал   ·   Превью RAF");
            else if(pending) source=L.F("{0}   ·   Обновление…",source);
            if(local!=null && local.Crop.HasFraming) source=L.F("{0}   ·   Кадрировано",source);
            if(local!=null && !local.Crop.Perspective.IsIdentity) source+="   ·   "+L.T("Перспектива");
            T("SourceText").Text=source+(fullscreen?"    /    "+current.Name:"");
        }
        void CancelProofRead()
        {
            proofRead++;
            readingProof=false;
        }

        static ProofView DecodeProof(string path)
        {
            var view=new ProofView { Image=Preview.Decode(path,0) };
            try { view.Histogram=DisplayFrame.Histogram(view.Image); }
            catch { } // An unavailable chart should not hide a valid proof.
            return view;
        }

        void DisplayProof(ProofView view,string path,bool fast)
        {
            if(proof!=null) cropCache.Remove(proof);
            if(path!=null)
            {
                view.Path=path;
                if(recentProof!=null && recentProof.Path!=path) previousProof=recentProof;
                recentProof=view;
            }
            proof=view.Image; proofHistogram=view.Histogram; proofRevision=revision; proofFast=fast;
            proofSaved=path!=null;
            current.ActiveProof=proof;
            current.Queue.Invalidate(current);
            // Wait for this RAF's own crop before showing an uncropped cache hit.
            if(local!=null) RefreshImage();
        }

        string ProofPath(Frame frame,Recipe settings,bool fast)
        {
            // For an untouched RAF every field is inherited, even before its
            // MakerNote arrives. A manual preview can be restored in that case too.
            return proofCache.PathFor(frame,frameEdited?settings:new Recipe(),fast);
        }

        async void RestoreFrameProof()
        {
            if(readingProof || CurrentProof || (runningProof!=null && !runningProof.Discard)) return;
            var frame=current;
            bool fast=State.FastProof;
            string path=ProofPath(frame,DevelopmentSettings(),fast);
            if(proof==null && !clearingProofCache && proofCache.Available(frame,path))
            {
                proofDelay.Stop();
                var view=recentProof!=null && recentProof.Path==path?recentProof:
                    previousProof!=null && previousProof.Path==path?previousProof:null;
                if(view==null)
                {
                    int request=++proofRead;
                    readingProof=true;
                    UpdateProofBadge();
                    // Coalesce rapid navigation. Only one full JPEG is decoded at a time.
                    view=await Task.Run(delegate
                    {
                        lock(proofDecode)
                        {
                            if(request!=proofRead) return null;
                            try { return DecodeProof(path); }
                            catch(Exception) { return null; }
                        }
                    });
                    if(request!=proofRead) return;
                    readingProof=false;
                    if(!Win.IsVisible || current!=frame || !edit || fast!=State.FastProof)
                    {
                        UpdateProofBadge();
                        return;
                    }
                    // A file can be replaced or evicted while WIC is decoding it.
                    if(view!=null && (!proofCache.Available(frame,path) ||
                        path!=ProofPath(frame,DevelopmentSettings(),fast))) view=null;
                }
                if(view!=null)
                {
                    proofCache.Touch(path);
                    DisplayProof(view,path,fast);
                    return;
                }
                UpdateProofBadge();
            }
            if(frameEdited) QueueRestoredProof();
        }

        long ProofCacheLimit { get { return State.ProofCacheGB*1024L*1024*1024; } }
        async void TrimProofCache()
        {
            long limit=ProofCacheLimit;
            if(!await Task.Run(()=>proofCache.Trim(limit))) Note(L.T("Не удалось удалить часть превью из кэша."));
            RefreshCachedThumbnails();
        }
        async void ClearProofCache()
        {
            if(clearingProofCache) return;
            clearingProofCache=true;
            CancelProofRead();
            recentProof=previousProof=null;
            UpdateProofBadge();
            bool cleared=await Task.Run(()=>proofCache.Trim(0));
            clearingProofCache=false;
            proofSaved=false;
            RefreshCachedThumbnails();
            Note(cleared?L.T("Кэш превью очищен."):L.T("Не удалось удалить часть превью из кэша."));
        }

        async void RequestProof(bool automatic)
        {
            if(busy || current==null || !edit || !current.IsRaf) return;
            CancelProofRead();
            proofDelay.Stop();
            var frame=current;
            var recipe=DevelopmentSettings();
            var run=runningProof=new ProofRun { Automatic=automatic, Revision=revision, Fast=State.FastProof };
            string cached=ProofPath(frame,recipe,run.Fast),temporary=null;
            Busy(true,false);
            UpdateProofBadge();
            B("Proof").Content=L.T("Обработка…");
            Activity(L.T("Подключение к камере…"));
            string limited="",failure=null;
            try
            {
                IProgress<string> progress=new Progress<string>(text=>{ if(runningProof==run) Activity(text); });
                var result=await Task.Run(delegate
                {
                    using(var camera=OpenCamera(automatic:automatic))
                    {
                        temporary=Develop.Render(camera,frame.FilePath,recipe,false,Path.Combine(Store.Root,"proof"),
                            progress.Report,(wanted,actual)=>limited=L.F("DR{0} → DR{1} по RAF",wanted,actual),fastPreview:run.Fast);
                        return DecodeProof(temporary);
                    }
                });
                if(run.Discard || current!=frame || run.Revision!=revision) return;
                bool saved=proofCache.Save(frame,cached,temporary);
                if(saved) temporary=null;
                DisplayProof(result,saved?cached:null,run.Fast);
                if(limited!="") Note(limited);
                if(saved)
                {
                    long limit=ProofCacheLimit;
                    await Task.Run(()=>proofCache.Trim(limit,cached));
                }
            }
            catch(OperationCanceledException) { SetUsbModel(null); }
            catch(Exception e)
            {
                SetUsbModel(null);
                failure=e.Message;
            }
            finally
            {
                if(temporary!=null)
                {
                    try { File.Delete(temporary); }
                    catch(IOException) { }
                    catch(UnauthorizedAccessException) { }
                }
                runningProof=null;
                B("Proof").Content=L.T("Предпросмотр");
                var apply=stop?null:pendingBank;
                pendingBank=null;
                Busy(false,false); UpdateProofBadge();
                if(apply!=null) apply();
            }
            if(failure==null || run.Discard || current!=frame) return;
            if(automatic)
            {
                // An unplugged camera must not open modal dialogs on each keystroke.
                T("Status").Text=L.F("Не удалось обновить предпросмотр. {0}",failure);
                T("Status").ToolTip=failure;
                Note(L.F("Предпросмотр не обновлён. {0}",failure));
            }
            else Error(frame.Name+"\n"+failure);
        }
    }
}
