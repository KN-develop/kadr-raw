using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RawDesk
{
    internal sealed partial class Shell
    {
        sealed class CroppedView
        {
            public BitmapSource Image;
            public int[][] Histogram;
            public Adjustments Edits;
        }
        readonly Dictionary<BitmapSource,CroppedView> cropCache=new Dictionary<BitmapSource,CroppedView>();
        BitmapSource geometrySource,adjustedCropSource;
        int[][] adjustedCropHistogram;
        CroppedView geometryView;
        int geometryRevision;
        bool croppingPreview;
        BitmapSource shownSource;
        int[][] shownHistogram;

        void ClearCropCache()
        {
            cropCache.Clear();
            geometryRevision++;
            geometrySource=null;
            geometryView=null;
            shownSource=null;
            shownHistogram=null;
        }
        // Keep the full image for the handles and for undo. The same saved
        // rectangle applies to the camera proof and the embedded preview.
        bool ShowImage(BitmapSource source)
        {
            var image=source;
            var histogram=source!=null && source==proof?proofHistogram:local==null?null:local.Hist;
            if(source!=null && local!=null && local.Crop.ChangesPixels)
            {
                var edits=Editing && comparing?neutralEdits:previewEdits??CurrentEdits;
                CroppedView cached;
                if(!edits.ChangesPixels && source==geometrySource) cached=geometryView;
                else if(!edits.ChangesPixels && !local.Crop.HasFraming && local.Crop.Perspective.IsIdentity)
                    cached=new CroppedView { Image=source,Histogram=histogram };
                else if(!cropCache.TryGetValue(source,out cached) || cached.Edits!=edits)
                {
                    if(!croppingPreview) PrepareCrop(source,local.Crop,edits);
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
                if(Editing && !Cropping) RefreshAdjustmentTools();
            }
            return true;
        }
        async void PrepareCrop(BitmapSource source,Crop crop,Adjustments edits)
        {
            croppingPreview=true;
            int revision=geometryRevision;
            var geometry=source==geometrySource?geometryView:null;
            bool quick=Editing && editGesture;
            try
            {
                var result=await Task.Run(delegate
                {
                    if(geometry==null)
                    {
                        var baseImage=CropRenderer.ApplyGeometry(source,crop);
                        geometry=new CroppedView { Image=baseImage, Histogram=DisplayFrame.Histogram(baseImage) };
                    }
                    var image=geometry.Image;
                    if(quick && edits.ChangesPixels)
                    {
                        double scale=1280.0/Math.Max(image.PixelWidth,image.PixelHeight);
                        if(scale<1)
                        {
                            image=new TransformedBitmap(image,new ScaleTransform(scale,scale));
                            image.Freeze();
                        }
                    }
                    image=AdjustmentRenderer.Apply(image,edits);
                    return new CroppedView { Image=image,Edits=edits,Histogram=image==geometry.Image?
                        geometry.Histogram:DisplayFrame.Histogram(image) };
                });
                if(revision==geometryRevision && local!=null && (source==proof || source==detail || source==local.Image))
                {
                    geometrySource=source; geometryView=geometry;
                    if(local.Crop==crop && (!quick || editGesture) && (edits==CurrentEdits || edits==previewEdits))
                    {
                        if(cropCache.Count>=3) cropCache.Clear();
                        cropCache[source]=result;
                    }
                    else if(quick && editGesture && source==shownSource && !comparing && previewEdits==null)
                    {
                        // Keep the drag moving while the latest request waits.
                        picture.Source=result.Image;
                    }
                }
            }
            catch(Exception e)
            {
                if(local!=null && local.Crop==crop)
                {
                    local.Crop=new Crop(); local.CropError=e.Message;
                    UpdateCropButton();
                    Note(L.T("Не удалось показать правки. ")+e.Message);
                }
            }
            finally { croppingPreview=false; }
            RefreshImage();
        }
        // Handles use the full, unframed picture. Keep the colour treatment
        // visible while changing the rotation or perspective.
        async void PrepareCropColors()
        {
            if(!draft.Edits.ChangesPixels) return;
            var frame=local;
            var source=ViewerProof??frame.Image;
            var edits=draft.Edits;
            try
            {
                var result=await Task.Run(delegate
                {
                    var image=AdjustmentRenderer.Apply(source,edits);
                    return new CroppedView { Image=image,Histogram=DisplayFrame.Histogram(image) };
                });
                if(Cropping && frame==local && source==(ViewerProof??frame.Image) && draft.Edits.Same(edits))
                {
                    adjustedCropSource=result.Image;
                    adjustedCropHistogram=result.Histogram;
                    DrawCrop();
                }
            }
            catch(Exception e) { if(Cropping && frame==local) Note(L.T("Не удалось показать правки. ")+e.Message); }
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
