using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RawDesk
{
    internal sealed class CameraConsentTests
    {
        Shell shell;
        CameraBankTests.Mock camera;

        // A regression in cancellation could open Shell.Error inside the nested
        // message loop. Close only a native dialog owned by this test window.
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint command);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder name,int size);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetDlgItemText(IntPtr dialog,int item,StringBuilder buffer,int size);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,uint message,IntPtr w,IntPtr l);
        internal static bool CloseError(IntPtr owner)
        {
            var popup=GetWindow(owner,6); // GW_ENABLEDPOPUP
            if(popup==IntPtr.Zero || popup==owner) return false;
            var name=new StringBuilder(32);
            GetClassName(popup,name,name.Capacity);
            if(name.ToString()!="#32770") return false;
            var message=new StringBuilder(2048);
            if(GetDlgItemText(popup,0xffff,message,message.Capacity)>0) Console.Error.WriteLine(message);
            return PostMessage(popup,0x10,IntPtr.Zero,IntPtr.Zero); // WM_CLOSE
        }

        // A null answer means that opening the camera should need no prompt.
        void Connect(string model,bool? answer,string id="first")
        {
            camera=new CameraBankTests.Mock { Model=model, DeviceId=id };
            string label=model=="" ? "FUJIFILM" : model;
            var before=shell.State.Camera;
            var connect=shell.Q<Button>("Connect");
            var owner=new WindowInteropHelper(shell.Win).Handle;
            int prompts=0;
            bool valid=true, error=false;
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(20) };
            timer.Tick+=delegate
            {
                var dialog=shell.Win.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible);
                if(dialog==null) { error|=CloseError(owner); return; }
                prompts++;
                var panel=dialog.Content as StackPanel;
                valid&=dialog.Name=="CameraCompatibility" && camera.Reads==0 && panel!=null &&
                    panel.Children.OfType<TextBlock>().Any(t=>t.Text.Contains(label)) &&
                    panel.Children.OfType<TextBlock>().Any(t=>t.Text.Contains("Совместимость с этой моделью не проверена"));
                if(!valid || prompts>1 || !answer.HasValue) { dialog.Close(); return; }
                var action=panel.Children.OfType<DockPanel>().SelectMany(row=>row.Children.OfType<Button>())
                    .FirstOrDefault(b=>answer.Value ? b.Name=="ContinueCamera" : b.IsCancel);
                if(action==null) { valid=false; dialog.Close(); return; }
                action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            };
            timer.Start();
            try
            {
                connect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                TestSuite.Wait(()=>connect.IsEnabled,"Camera check did not finish for "+model);
            }
            finally { timer.Stop(); }
            if(error || !valid || prompts!=(answer.HasValue?1:0) || !camera.Disposed)
                throw new Exception("Unexpected camera consent flow for "+model+", prompts: "+prompts);
            if(answer==false)
            {
                if(camera.Reads!=0 || camera.Writes.Count!=0 || shell.State.Camera!=before)
                    throw new Exception("Cancelled connection accessed camera banks");
            }
            else if(camera.Reads==0 || shell.State.Camera==before || !shell.Q<TextBlock>("Usb").Text.Contains(label))
                throw new Exception("Missing camera banks or USB model for "+model);
        }

        internal static void Run()
        {
            string prior=Store.Root;
            var dir=Directory.CreateDirectory(Path.Combine("build","consent-"+Guid.NewGuid().ToString("N")));
            Store.Root=dir.FullName;
            var test=new CameraConsentTests();
            try
            {
                test.shell=new Shell(new Workspace(),()=>test.camera);
                var win=test.shell.Win;
                win.ShowActivated=false; win.ShowInTaskbar=false;
                win.WindowStartupLocation=WindowStartupLocation.Manual; win.Left=-16000; win.Top=-16000;
                win.WindowState=WindowState.Normal; win.Width=1344; win.Height=904;
                win.Show();
                test.Connect("X-T30 II",null);
                test.Connect("X-T5",false);
                test.Connect("X-T5",true);
                test.Connect("X-T5",null);
                test.Connect("X-T5",true,"second");
                test.Connect("X-S20",true);
                test.Connect("",true);
                test.Connect("X-T30 II",null);
                Console.WriteLine("Camera consent OK: cancel, retry, remembered choice, model change and USB label.");
            }
            finally
            {
                if(test.shell!=null) test.shell.Win.Close();
                Store.Root=prior;
                dir.Delete(true);
            }
        }
    }
}
