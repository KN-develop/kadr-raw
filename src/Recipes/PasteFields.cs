using System;

namespace RawDesk
{
    // Stored in workspace.json. Keep these bits stable when reordering the dialog.
    [Flags]
    public enum PasteFields
    {
        Exposure=1, Film=1<<1, WhiteBalance=1<<2, DynamicRange=1<<3,
        Highlights=1<<4, Shadows=1<<5, Color=1<<6, Sharpness=1<<7, Noise=1<<8,
        Clarity=1<<9, Grain=1<<10, GrainSize=1<<11, Chrome=1<<12, ChromeBlue=1<<13,
        LensModulation=1<<14, MonoWC=1<<15, MonoMG=1<<16,
        Correction=(1<<17)-1, Crop=1<<17, Perspective=1<<18
    }

    internal static class CorrectionPaste
    {
        // A whole recipe can keep its source link even when EV stays local to the target.
        static bool WholeRecipe(PasteFields fields)
        {
            return ((fields | PasteFields.Exposure) & PasteFields.Correction)==PasteFields.Correction;
        }

        internal static FrameEdits.Snapshot Merge(FrameEdits.Snapshot source, FrameEdits.Snapshot target,
            Recipe asShot, PasteFields fields)
        {
            var before=target==null?asShot:target.Settings;
            if(WholeRecipe(fields))
            {
                var settings=source.Settings.CorrectionsOn(source.Original,asShot);
                settings.Exposure=(fields & PasteFields.Exposure)!=0?source.Settings.Exposure:before.Exposure;
                return new FrameEdits.Snapshot { Settings=settings, Original=source.Original==null?null:asShot,
                    CameraBank=source.CameraBank, PresetId=source.PresetId };
            }

            // Partial paste behaves like editing the checked controls on each destination.
            // Resolve relative corrections against this photo, including its own WB matrix.
            var from=source.Settings.CorrectionsOn(source.Original,before);
            var to=before.Copy();
            if((fields & PasteFields.Exposure)!=0) to.Exposure=source.Settings.Exposure;
            if((fields & PasteFields.Film)!=0) to.Film=from.Film;
            if((fields & PasteFields.WhiteBalance)!=0)
            {
                to.WB=from.WB; to.Kelvin=from.Kelvin; to.Shifts=from.Shifts;
            }
            if((fields & PasteFields.DynamicRange)!=0)
            {
                to.DynamicRange=from.DynamicRange; to.WideDR=from.WideDR;
            }
            if((fields & PasteFields.Highlights)!=0) to.Highlights=from.Highlights;
            if((fields & PasteFields.Shadows)!=0) to.Shadows=from.Shadows;
            if((fields & PasteFields.Color)!=0) to.Color=from.Color;
            if((fields & PasteFields.Sharpness)!=0) to.Sharpness=from.Sharpness;
            if((fields & PasteFields.Noise)!=0) to.Noise=from.Noise;
            if((fields & PasteFields.Clarity)!=0) to.Clarity=from.Clarity;
            if((fields & PasteFields.Grain)!=0) to.Grain=from.Grain;
            if((fields & PasteFields.GrainSize)!=0) to.GrainSize=from.GrainSize;
            if((fields & PasteFields.Chrome)!=0) to.Chrome=from.Chrome;
            if((fields & PasteFields.ChromeBlue)!=0) to.ChromeBlue=from.ChromeBlue;
            if((fields & PasteFields.LensModulation)!=0) to.LensModulation=from.LensModulation;
            if((fields & PasteFields.MonoWC)!=0) to.MonoWC=from.MonoWC;
            if((fields & PasteFields.MonoMG)!=0) to.MonoMG=from.MonoMG;
            return new FrameEdits.Snapshot { Settings=to, Original=target==null?asShot:target.Original,
                CameraBank=target==null?0:target.BankOrigin, PresetId=target==null?null:target.PresetId };
        }
    }
}
