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
            public bool Automatic, Discard;
        }
        ProofRun runningProof;
        int proofRevision;
        readonly DispatcherTimer proofDelay=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };

        void SetProofControls()
        {
            Click("Proof",delegate { RequestProof(false); });
            Click("ResetProof",delegate
            {
                ClearProof();
                if(UsingBank)
                {
                    frameRecipe=Active.Copy();
                    frameEdited=true;
                    Sync(); UpdateBars();
                }
                RefreshImage();
                if(zoom>0 && detail==null && local!=null) Detail();
            });
            var auto=Q<CheckBox>("AutoProof");
            auto.IsChecked=State.AutoProof;
            auto.Checked+=delegate { State.AutoProof=true; Dirty(); QueueProof(); };
            auto.Unchecked+=delegate
            {
                State.AutoProof=false; Dirty();
                if(runningProof!=null && runningProof.Automatic) runningProof.Discard=true;
                CancelQueuedProof();
            };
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
        void SettingsChanged(bool fromEditor=true)
        {
            revision++;
            if(fromEditor) QueueProof();
            else UpdateProofBadge();
        }
        void QueueProof()
        {
            proofDelay.Stop();
            if(State.AutoProof && edit && current!=null && current.IsRaw) proofDelay.Start();
            UpdateProofBadge();
        }
        void CancelQueuedProof()
        {
            proofDelay.Stop();
            UpdateProofBadge();
        }
        void ClearProof()
        {
            if(runningProof!=null) runningProof.Discard=true;
            comparing=false; proof=null; proofHistogram=null;
            CancelQueuedProof();
        }
        void UpdateProofBadge()
        {
            bool pending=proofDelay.IsEnabled || (runningProof!=null && !runningProof.Discard);
            Show("ResetProof",proof!=null || pending);
            if(current==null) return;
            string source=current.IsRaw?L.T("Превью RAF"):"JPEG";
            if(proof!=null && shownSource==proof)
                source=pending?L.T("Предпросмотр   ·   Обновление…"):
                    proofRevision==revision?L.T("Предпросмотр   ·   Пробел для сравнения"):L.T("Предпросмотр   ·   Настройки изменены");
            else if(comparing && (proof!=null || pending)) source=L.T("Оригинал   ·   Превью RAF");
            else if(pending) source=L.F("{0}   ·   Обновление…",source);
            if(local!=null && !local.Crop.IsEmpty) source=L.F("{0}   ·   Кадрировано",source);
            T("SourceText").Text=source+(fullscreen?"    /    "+current.Name:"");
        }
        async void RequestProof(bool automatic)
        {
            if(busy || current==null || !edit || !current.IsRaw) return;
            proofDelay.Stop();
            var frame=current;
            var recipe=DevelopmentSettings();
            int version=revision;
            var run=runningProof=new ProofRun { Automatic=automatic };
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
                    using(var camera=openCamera())
                    {
                        string path=Develop.Render(camera,frame.FilePath,recipe,false,Path.Combine(Store.Root,"proof"),
                            progress.Report,(wanted,actual)=>limited=L.F("DR{0} → DR{1} по RAF",wanted,actual));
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
                T("Usb").Text=FujiTransport.SupportedModel+"   ·   USB";
                if(run.Discard || current!=frame || version!=revision) return;
                proof=result.Image; proofHistogram=result.Histogram; proofRevision=version; RefreshImage();
                if(limited!="") Note(limited);
            }
            catch(Exception e)
            {
                T("Usb").Text=L.T("Проверить USB");
                failure=e.Message;
            }
            finally
            {
                runningProof=null;
                B("Proof").Content=L.T("Предпросмотр");
                Busy(false,false); UpdateProofBadge();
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
