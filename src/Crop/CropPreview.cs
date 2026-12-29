using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        sealed class CroppedView
        {
            public BitmapSource Image;
            public int[][] Histogram;
        }
        readonly Dictionary<BitmapSource,CroppedView> cropCache=new Dictionary<BitmapSource,CroppedView>();
        bool croppingPreview;
        BitmapSource shownSource;
        int[][] shownHistogram;

        void ClearCropCache()
        {
            cropCache.Clear();
            shownSource=null;
            shownHistogram=null;
        }
        // Keep the full image for the handles and for undo. The same saved
        // rectangle applies to the camera proof and the embedded preview.
        bool ShowImage(BitmapSource source)
        {
            var image=source;
            var histogram=source!=null && source==proof?proofHistogram:local==null?null:local.Hist;
            if(source!=null && local!=null && !local.Crop.IsEmpty)
            {
                CroppedView cached;
                if(!cropCache.TryGetValue(source,out cached))
                {
                    if(!croppingPreview) PrepareCrop(source,local.Crop);
                    return false;
                }
                image=cached.Image; histogram=cached.Histogram;
            }
            shownSource=source;
            // Applying an unchanged frame clears the histogram cache but keeps the same bitmap.
            if(picture.Source!=image || shownHistogram!=histogram)
            {
                picture.Source=image;
                shownHistogram=histogram;
                if(!Cropping) DrawHistogram();
            }
            return true;
        }
        async void PrepareCrop(BitmapSource source,Crop crop)
        {
            croppingPreview=true;
            try
            {
                var result=await Task.Run(delegate
                {
                    var image=CropRenderer.Apply(source,crop);
                    return new CroppedView { Image=image, Histogram=DisplayFrame.Histogram(image) };
                });
                if(local!=null && local.Crop==crop && (source==proof || source==detail || source==local.Image))
                {
                    if(cropCache.Count>=3) cropCache.Clear();
                    cropCache[source]=result;
                }
            }
            catch(Exception e)
            {
                if(local!=null && local.Crop==crop)
                {
                    local.Crop=new Crop(); local.CropError=e.Message;
                    Note(L.T("Не удалось показать кадрирование. ")+e.Message);
                }
            }
            finally { croppingPreview=false; }
            RefreshImage();
        }
        Size CropPixels(Size source)
        {
            if(local==null || local.Crop.IsEmpty) return source;
            var c=local.Crop;
            bool turn=c.Turns%2!=0;
            return new Size(Math.Max(1,Math.Round((turn?source.Height:source.Width)*c.Width,MidpointRounding.AwayFromZero)),
                Math.Max(1,Math.Round((turn?source.Width:source.Height)*c.Height,MidpointRounding.AwayFromZero)));
        }
    }
}
