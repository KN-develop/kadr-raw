using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Threading;

namespace RawDesk
{
    internal static class RafScanQueueTests
    {
        static void Check(bool success,string detail)
        {
            if(!success) throw new Exception("RAF scan: "+detail);
        }

        static void Priority()
        {
            var ui=Dispatcher.CurrentDispatcher;
            var files=new[]{"first.raf","delete.raf","preview.jpg","other.nef","done.raf","visible.raf","selected.raf"}
                .Select(name=>new Frame { FilePath=name }).ToArray();
            var first=files[0];
            var visible=files[5];
            var selected=files[6];
            files[4].SetIntegrity(RafStatus.HeaderOnly);
            var reads=new ConcurrentQueue<Frame>();
            var reports=new List<Frame>();
            int finished=0;
            bool worker=true,notified=false;
            selected.PropertyChanged+=delegate { notified=ui.CheckAccess(); };
            var scan=new RafScanQueue(ui,(frame,token)=>
            {
                reads.Enqueue(frame);
                worker&=!ui.CheckAccess();
                if(frame==visible) throw new IOException("Test read failure");
                return frame==selected?RafStatus.ShiftedRows:RafStatus.NoIssues;
            });
            scan.Start(files,first,frame=>
            {
                Check(ui.CheckAccess() && frame.Integrity!=RafStatus.Pending,"Progress before publication");
                reports.Add(frame);
            },()=>finished++);
            Check(files[4].Integrity==RafStatus.HeaderOnly,"Recheck cleared the previous result");
            scan.Select(selected);
            scan.Forget(files[1]);
            // Even a recycled card with a cached bitmap takes priority.
            var thumbs=new ThumbQueue(ui,scan:scan);
            visible.ThumbEdge=int.MaxValue;
            thumbs.Ask(visible);
            thumbs.Ask(visible);
            TestSuite.Wait(()=>finished==1,"Background RAF check");
            Check(reads.SequenceEqual(new[]{selected,visible,first,files[4]}) && reports.SequenceEqual(reads),
                "Priority, deduplication, file eligibility or progress");
            Check(worker && notified,"Read or notification on the wrong thread");
            Check(selected.Integrity==RafStatus.ShiftedRows && visible.Integrity==RafStatus.Unreadable &&
                files[4].Integrity==RafStatus.NoIssues,
                "The result or the read failure was lost");
            scan.Start(new[]{first},first,null,()=>finished++);
            scan.Forget(first);
            TestSuite.Wait(()=>finished==2,"Deletion of the last pending RAF did not finish the check");
            Check(reads.Count==4,"Checked a deleted file");
            scan.Stop();
        }

        static void Cancel(bool changeFolder)
        {
            var old=new Frame { FilePath="old.raf" };
            var next=new Frame { FilePath="next.raf" };
            var started=new ManualResetEventSlim();
            var release=new ManualResetEventSlim();
            bool cancelled=false;
            int calls=0,finished=0,reports=0;
            var scan=new RafScanQueue(Dispatcher.CurrentDispatcher,(frame,token)=>
            {
                Interlocked.Increment(ref calls);
                if(frame==old)
                {
                    started.Set();
                    release.Wait(5000);
                    cancelled=token.IsCancellationRequested;
                    return RafStatus.InvalidHeader; // Simulate a result racing cancellation.
                }
                return RafStatus.NoIssues;
            });
            try
            {
                scan.Start(changeFolder?new[]{old}:new[]{old,next},old,frame=>reports++,()=>finished++);
                TestSuite.Wait(()=>started.IsSet,"First RAF check did not start");
                if(changeFolder) scan.Start(new[]{next},next,frame=>reports++,()=>finished++);
                else scan.Forget(old);
                TestSuite.Pump(160);
                Check(calls==1,"Concurrent reads after cancellation");
                release.Set();
                TestSuite.Wait(()=>next.Integrity==RafStatus.NoIssues && finished==1,"Scan did not resume");
                Check(cancelled && old.Integrity==RafStatus.Pending && calls==2 && reports==1,
                    "Stale result after cancellation");
            }
            finally { release.Set(); scan.Stop(); }
        }

        internal static void Run()
        {
            Priority();
            Cancel(true);
            Cancel(false);
            Console.WriteLine("RAF scan queue OK: selection, recycling, cancellation and recovery.");
        }
    }
}
