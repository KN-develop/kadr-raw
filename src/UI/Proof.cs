using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;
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
        int proofRevision;
        bool proofFast;
        bool CurrentProof { get { return proof!=null && proofRevision==revision && proofFast==State.FastProof; } }
        readonly DispatcherTimer proofDelay=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };

        void SetProofControls()
        {
            Click("Proof",delegate { RequestProof(false); });
            Click("ResetProof",delegate
            {
                ClearProof();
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
            State.FastProof=fast;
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
            if(!State.AutoProof || CurrentProof || (runningProof!=null && !runningProof.Discard &&
                runningProof.Revision==revision && runningProof.Fast==State.FastProof)) return;
            QueueProof();
        }
        void CancelQueuedProof()
        {
            proofDelay.Stop();
            UpdateProofBadge();
        }
        void ClearProof()
        {
            if(runningProof!=null) runningProof.Discard=true;
            if(proof!=null) cropCache.Remove(proof);
            comparing=false; proof=null; proofHistogram=null;
            CancelQueuedProof();
        }
        void UpdateProofBadge()
        {
            bool pending=proofDelay.IsEnabled || (runningProof!=null && !runningProof.Discard);
            Show("ResetProof",proof!=null || pending);
            if(current==null) return;
            string source=current.PreviewTitle;
            if(proof!=null && shownSource==proof)
            {
                string title=proofFast?L.T("Быстрое превью"):L.T("Предпросмотр");
                source=pending?L.F("{0}   ·   Обновление…",title):
                    CurrentProof?L.F("{0}   ·   Пробел для сравнения",title):L.F("{0}   ·   Настройки изменены",title);
            }
            else if(comparing && (proof!=null || pending)) source=L.T("Оригинал   ·   Превью RAF");
            else if(pending) source=L.F("{0}   ·   Обновление…",source);
            if(local!=null && !local.Crop.IsEmpty) source=L.F("{0}   ·   Кадрировано",source);
            T("SourceText").Text=source+(fullscreen?"    /    "+current.Name:"");
        }
        async void RequestProof(bool automatic)
        {
            if(busy || current==null || !edit || !current.IsRaf) return;
            proofDelay.Stop();
            var frame=current;
            var recipe=DevelopmentSettings();
            var run=runningProof=new ProofRun { Automatic=automatic, Revision=revision, Fast=State.FastProof };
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
                        string path=Develop.Render(camera,frame.FilePath,recipe,false,Path.Combine(Store.Root,"proof"),
                            progress.Report,(wanted,actual)=>limited=L.F("DR{0} → DR{1} по RAF",wanted,actual),fastPreview:run.Fast);
                        try
                        {
                            var image=Preview.Decode(path,0);
                            int[][] histogram=null;
                            try { histogram=DisplayFrame.Histogram(image); }
                            catch { } // An unavailable chart should not hide a valid proof.
                            return new { Image=image, Histogram=histogram };
                        }
                        finally { File.Delete(path); }
                    }
                });
                if(run.Discard || current!=frame || run.Revision!=revision) return;
                if(proof!=null) cropCache.Remove(proof);
                proof=result.Image; proofHistogram=result.Histogram; proofRevision=run.Revision; proofFast=run.Fast;
                RefreshImage();
                if(limited!="") Note(limited);
            }
            catch(OperationCanceledException) { SetUsbModel(null); }
            catch(Exception e)
            {
                SetUsbModel(null);
                failure=e.Message;
            }
            finally
            {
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
