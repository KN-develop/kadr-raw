using System;
using System.Windows;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;

namespace RawDesk
{
    public sealed class WindowLayout
    {
        public double Left, Top, Width, Height;
        public bool Maximized;

        internal bool IsValid
        {
            get { return Width>0 && Width<100000 && Height>0 && Height<100000 &&
                Math.Abs(Left)<100000 && Math.Abs(Top)<100000; }
        }

        // Screen uses device pixels. WPF sizes and positions use logical units.
        internal Rect WorkArea(Window window)
        {
            var dpi=VisualTreeHelper.GetDpi(window);
            var bounds=new System.Drawing.Rectangle((int)(Left*dpi.DpiScaleX),(int)(Top*dpi.DpiScaleY),
                (int)(Width*dpi.DpiScaleX),(int)(Height*dpi.DpiScaleY));
            var area=Screen.FromRectangle(bounds).WorkingArea;
            return new Rect(area.Left/dpi.DpiScaleX,area.Top/dpi.DpiScaleY,
                area.Width/dpi.DpiScaleX,area.Height/dpi.DpiScaleY);
        }
    }

    internal sealed partial class Shell
    {
        bool lastMaximized;

        void RestoreWindowLayout()
        {
            var saved=State.MainWindow;
            bool restore=saved!=null && saved.IsValid;
            var area=restore ? saved.WorkArea(Win) : SystemParameters.WorkArea;
            Win.MinWidth=Math.Min(Win.MinWidth,area.Width);
            Win.MinHeight=Math.Min(Win.MinHeight,area.Height);
            Win.Width=Math.Max(Win.MinWidth,Math.Min(restore?saved.Width:Win.Width,area.Width));
            Win.Height=Math.Max(Win.MinHeight,Math.Min(restore?saved.Height:Win.Height,area.Height));
            if(restore)
            {
                Win.WindowStartupLocation=WindowStartupLocation.Manual;
                Win.Left=Math.Max(area.Left,Math.Min(saved.Left,area.Right-Win.Width));
                Win.Top=Math.Max(area.Top,Math.Min(saved.Top,area.Bottom-Win.Height));
            }
            lastMaximized=restore ? saved.Maximized : Win.Width>=area.Width*.92 || Win.Height>=area.Height*.94;
            if(lastMaximized) Win.WindowState=WindowState.Maximized;
            Win.StateChanged+=delegate
            {
                if(!fullscreen && Win.WindowState!=WindowState.Minimized)
                    lastMaximized=Win.WindowState==WindowState.Maximized;
            };
        }

        void RememberWindowLayout()
        {
            // F11 is temporary. Keep the last normal bounds even when closing
            // maximized or minimized, so Restore Down returns to the same size.
            if(fullscreen) return;
            var bounds=Win.RestoreBounds;
            if(bounds.IsEmpty || bounds.Width<=0 || bounds.Height<=0) return;
            bool maximized=Win.WindowState==WindowState.Minimized ? lastMaximized : Win.WindowState==WindowState.Maximized;
            var previous=State.MainWindow;
            if(previous!=null && previous.Left==bounds.Left && previous.Top==bounds.Top &&
                previous.Width==bounds.Width && previous.Height==bounds.Height && previous.Maximized==maximized) return;
            State.MainWindow=new WindowLayout { Left=bounds.Left, Top=bounds.Top,
                Width=bounds.Width, Height=bounds.Height, Maximized=maximized };
            Dirty();
        }
    }
}
