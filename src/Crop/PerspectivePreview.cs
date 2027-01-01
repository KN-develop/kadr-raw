using System;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        sealed class WarpPreview
        {
            public BitmapSource Source,Image;
            public Crop Crop;
            public PerspectiveMap Map;
            public int[][] Histogram;
            public bool SameSource(BitmapSource source,Crop crop)
            {
                return Source==source && Crop.Turns==crop.Turns && Crop.FlipX==crop.FlipX && Crop.FlipY==crop.FlipY;
            }
            public bool Matches(BitmapSource source,Crop crop)
            {
                var p=Crop.Perspective;
                var q=crop.Perspective;
                return SameSource(source,crop) && p.A==q.A && p.B==q.B && p.P==q.P && p.Q==q.Q &&
                    p.Vertical==q.Vertical && p.Horizontal==q.Horizontal && p.Rotate==q.Rotate &&
                    p.Aspect==q.Aspect && p.Scale==q.Scale && p.OffsetX==q.OffsetX && p.OffsetY==q.OffsetY &&
                    p.Projection==q.Projection && p.Constrain==q.Constrain;
            }
        }

        WarpPreview wantedWarp,readyWarp,displayedWarp;
        bool renderingWarp;

        void ResetWarp()
        {
            wantedWarp=readyWarp=displayedWarp=null;
        }

        // The frame, rotation and grid remain live on the dispatcher. Only the
        // perspective pixels need a new background render during a slider drag.
        WarpPreview PreviewWarp(BitmapSource source)
        {
            if(BeforePerspective || draft.Perspective.IsIdentity)
            {
                wantedWarp=null;
                return null;
            }
            if(readyWarp!=null && readyWarp.Matches(source,draft)) wantedWarp=readyWarp;
            else if(wantedWarp==null || !wantedWarp.Matches(source,draft))
                wantedWarp=new WarpPreview { Source=source,Crop=draft.Copy() };
            RenderNextWarp();
            return readyWarp!=null && readyWarp.Image!=null && readyWarp.SameSource(source,draft)?readyWarp:null;
        }

        async void RenderNextWarp()
        {
            if(renderingWarp || wantedWarp==null || readyWarp==wantedWarp || !Cropping) return;
            var request=wantedWarp;
            renderingWarp=true;
            try
            {
                await Task.Run(delegate
                {
                    var source=request.Source;
                    double scale=1440.0/Math.Max(source.PixelWidth,source.PixelHeight);
                    if(scale<1)
                    {
                        source=new TransformedBitmap(source,new ScaleTransform(scale,scale));
                        source.Freeze();
                    }
                    var upright=CropRenderer.Orthogonal(source,request.Crop);
                    var p=request.Crop.Perspective;
                    request.Image=CropRenderer.Warp(upright,p);
                    request.Map=new PerspectiveMap(p,upright.PixelWidth,upright.PixelHeight);
                    request.Histogram=DisplayFrame.Histogram(request.Image);
                });
            }
            catch(Exception e)
            {
                if(request==wantedWarp) Note(L.T("Не удалось показать исправление перспективы. ")+e.Message);
            }
            finally { renderingWarp=false; }
            if(!Cropping || !Win.IsVisible) return;
            // While dragging, show intermediate results rather than waiting
            // for a quiet interval. Never mix sources, rolls or orientations.
            if(request==wantedWarp || (wantedWarp!=null && wantedWarp!=readyWarp && request.Image!=null &&
                request.SameSource(wantedWarp.Source,wantedWarp.Crop)))
            {
                readyWarp=request;
                if(!guideDragging) DrawCrop();
            }
            RenderNextWarp();
        }
    }
}
