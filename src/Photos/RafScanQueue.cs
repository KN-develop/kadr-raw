using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;

namespace RawDesk
{
    // The dispatcher owns the list. Only one file is handed to a worker, even
    // when another folder opens before the previous read has been cancelled.
    internal sealed class RafScanQueue
    {
        readonly Dispatcher ui;
        readonly DispatcherTimer delay;
        readonly Func<Frame,CancellationToken,RafStatus> check;
        readonly LinkedList<Frame> pending=new LinkedList<Frame>();
        readonly Dictionary<Frame,LinkedListNode<Frame>> nodes=new Dictionary<Frame,LinkedListNode<Frame>>();
        Frame selected,reading;
        CancellationTokenSource request;
        Action<Frame> progress;
        Action completed;
        internal int Remaining { get { return pending.Count+(reading!=null && !request.IsCancellationRequested?1:0); } }

        internal RafScanQueue(Dispatcher ui,Func<Frame,CancellationToken,RafStatus> check=null)
        {
            this.ui=ui;
            this.check=check??RafIntegrity.Check;
            delay=new DispatcherTimer(DispatcherPriority.Background,ui) { Interval=TimeSpan.FromMilliseconds(90) };
            delay.Tick+=delegate { delay.Stop(); Next(); };
        }

        internal void Stop()
        {
            delay.Stop();
            if(request!=null) request.Cancel();
            pending.Clear();
            nodes.Clear();
            selected=null;
            progress=null;
            completed=null;
        }

        internal void Start(IEnumerable<Frame> frames,Frame current,Action<Frame> progress,Action completed)
        {
            Stop();
            foreach(var frame in frames)
                if(frame.IsRaf) nodes.Add(frame,pending.AddLast(frame));
            selected=current;
            this.progress=progress;
            this.completed=completed;
            delay.Start();
        }

        internal void Select(Frame frame)
        {
            if(selected==frame || pending.Count==0) return;
            selected=frame;
            // Give the viewer a head start on a slow card. Do not restart the
            // timer on each keystroke or holding an arrow could starve the scan.
            if(!delay.IsEnabled) delay.Start();
        }

        internal void Prioritize(Frame frame)
        {
            LinkedListNode<Frame> node;
            if(frame==null || !nodes.TryGetValue(frame,out node) || pending.First==node) return;
            pending.Remove(node);
            pending.AddFirst(node);
        }

        internal void Forget(Frame frame)
        {
            if(reading==frame) request.Cancel();
            LinkedListNode<Frame> node;
            if(!nodes.TryGetValue(frame,out node)) return;
            pending.Remove(node);
            nodes.Remove(frame);
        }

        void Next()
        {
            if(reading!=null || delay.IsEnabled) return;
            if(pending.Count==0)
            {
                var done=completed;
                Stop();
                if(done!=null) done();
                return;
            }
            Prioritize(selected);
            var frame=pending.First.Value;
            Forget(frame);
            reading=frame;
            var source=request=new CancellationTokenSource();
            ThreadPool.QueueUserWorkItem(delegate
            {
                RafStatus status=RafStatus.Unreadable;
                try
                {
                    source.Token.ThrowIfCancellationRequested();
                    status=check(frame,source.Token);
                }
                catch(Exception) { } // A single unreadable RAF must not stop the rest of the roll.
                ui.BeginInvoke(DispatcherPriority.Background,new Action(delegate
                {
                    reading=null;
                    request=null;
                    bool cancelled=source.IsCancellationRequested;
                    source.Dispose();
                    if(!cancelled)
                    {
                        frame.SetIntegrity(status);
                        if(progress!=null) progress(frame);
                    }
                    Next();
                }));
            });
        }
    }
}
