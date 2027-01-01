using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace RawDesk
{
    public sealed class Shift
    {
        public int Mode, R, B;
    }

    public sealed class Recipe
    {
        public const int Shot = -1000;
        public static readonly int[] Modes = {
            2, 0x8020, 0x8021, 4, 0x8006, 0x8001, 0x8002, 0x8003, 6, 8,
            0x8007, 0x8008, 0x8009, 0x800A
        };
        public static string[] ModeNames { get { return new[] {
            L.T("Авто"), L.T("Авто · приоритет белого"), L.T("Авто · приоритет атмосферы"),
            L.T("Дневной свет"), L.T("Тень"), L.T("Флуоресцентный 1"), L.T("Флуоресцентный 2"),
            L.T("Флуоресцентный 3"), L.T("Лампа накаливания"), L.T("Под водой"),
            L.T("Температура (K)"), L.T("Пользовательский 1"), L.T("Пользовательский 2"), L.T("Пользовательский 3")
        }; } }
        public static string[] FilmNames { get { return new[] {
            "PROVIA", "Velvia", "ASTIA", "PRO Neg. Hi", "PRO Neg. Std", L.T("Монохром"),
            L.T("Монохром + Ye"), L.T("Монохром + R"), L.T("Монохром + G"), L.T("Сепия"), "Classic Chrome",
            "ACROS", "ACROS + Ye", "ACROS + R", "ACROS + G", "ETERNA", "Classic Neg.", "ETERNA Bleach Bypass"
        }; } }

        internal const string DefaultName = "Как снято";
        // Only a library entry owns an ID. Recipes used by USB and .kadr keep their existing format.
        [ScriptIgnore]
        internal string LocalId;
        // A quick USB read can return zero outside temperature mode.
        [ScriptIgnore]
        internal bool HiddenKelvin;
        public string Name = DefaultName, Folder = "";
        internal string DisplayName { get { return Name==DefaultName ? L.T(DefaultName) : Name; } }
        public string Notes, SourceUrl;
        public int Film = Shot, WB = Shot, Kelvin = 5500, Exposure = Shot, DynamicRange = Shot,
            Highlights = Shot, Shadows = Shot, Color = Shot, Sharpness = Shot, Noise = Shot,
            Clarity = Shot, Grain = Shot, GrainSize = Shot, Chrome = Shot, ChromeBlue = Shot,
            MonoWC = Shot, MonoMG = Shot, LensModulation = Shot, WideDR = Shot;
        public Shift[] Shifts = Modes.Select(m => new Shift { Mode = m }).ToArray();

        // These are virtual library folders, independent of photo and export paths.
        // Keep the leaf separate so old FP1/KADR names containing a slash stay intact.
        internal string DisplayPath { get { return Folder=="" ? Name : Folder.Replace("/"," / ")+" / "+Name; } }
        internal static string NormalizeFolder(string path)
        {
            if(string.IsNullOrWhiteSpace(path)) return "";
            if(path.Length>512 || path.Any(char.IsControl))
                throw new InvalidDataException(L.T("Путь к папке должен содержать до 512 печатных символов."));
            var parts=path.Split('/','\\').Select(s=>s.Trim()).Where(s=>s!="").ToArray();
            if(parts.Length>24 || parts.Any(s=>s=="." || s==".."))
                throw new InvalidDataException(L.T("Допустимо до 24 уровней папок. Имена «.» и «..» недопустимы."));
            return string.Join("/",parts);
        }

        public Shift Pair(int mode) { return Shifts.First(s => s.Mode == mode); }
        [ScriptIgnore]
        public int Red
        {
            get { return WB == Shot ? Shot : Pair(WB).R; }
            set { if (WB != Shot) Pair(WB).R = value; }
        }
        [ScriptIgnore]
        public int Blue
        {
            get { return WB == Shot ? Shot : Pair(WB).B; }
            set { if (WB != Shot) Pair(WB).B = value; }
        }
        public Recipe Copy()
        {
            var c = (Recipe)MemberwiseClone();
            c.LocalId = null;
            c.Shifts = Shifts.Select(s => new Shift { Mode = s.Mode, R = s.R, B = s.B }).ToArray();
            return c;
        }
        // A source describes the rendering settings, not the photo's EV or library metadata.
        internal bool SameAdjustments(Recipe other)
        {
            if(other==null || Film!=other.Film || WB!=other.WB || Kelvin!=other.Kelvin ||
                DynamicRange!=other.DynamicRange || WideDR!=other.WideDR ||
                Highlights!=other.Highlights || Shadows!=other.Shadows || Color!=other.Color ||
                Sharpness!=other.Sharpness || Noise!=other.Noise || Clarity!=other.Clarity ||
                Grain!=other.Grain || GrainSize!=other.GrainSize || Chrome!=other.Chrome ||
                ChromeBlue!=other.ChromeBlue || MonoWC!=other.MonoWC || MonoMG!=other.MonoMG ||
                LensModulation!=other.LensModulation) return false;
            foreach(var pair in Shifts)
            {
                var match=other.Pair(pair.Mode);
                if(pair.R!=match.R || pair.B!=match.B) return false;
            }
            return true;
        }
        // The editor shows the file's actual settings. Only an explicit edit
        // should override the native profile supplied by each RAF on the camera.
        public Recipe ChangesFrom(Recipe original)
        {
            var c=Copy();
            if(original!=null) CopyChanges(original,c,true);
            return c;
        }
        internal Recipe CorrectionsOn(Recipe original,Recipe destination)
        {
            if(original==null) return Copy(); // A bank or preset already defines a complete recipe.
            var result=destination.Copy();
            CopyChanges(original,result,false);
            return result;
        }
        internal bool HasCorrections(Recipe original)
        {
            return original==null || CopyChanges(original,Copy(),false);
        }
        bool CopyChanges(Recipe original,Recipe target,bool forCamera)
        {
            // Unchanged fields inherit from the receiving RAF. The camera uses
            // the Shot sentinel while the editor displays actual destination values.
            bool changed=false;
            Func<int,int,int,int> field=(value,before,inherited)=>
            {
                if(value==Shot || value==before) return forCamera?Shot:inherited;
                changed=true;
                return value;
            };
            target.Film=field(Film,original.Film,target.Film);
            target.Exposure=field(Exposure,original.Exposure,target.Exposure);
            target.DynamicRange=field(DynamicRange,original.DynamicRange,target.DynamicRange);
            target.Highlights=field(Highlights,original.Highlights,target.Highlights);
            target.Shadows=field(Shadows,original.Shadows,target.Shadows);
            target.Sharpness=field(Sharpness,original.Sharpness,target.Sharpness);
            target.Color=field(Color,original.Color,target.Color);
            target.Noise=field(Noise,original.Noise,target.Noise);
            target.Clarity=field(Clarity,original.Clarity,target.Clarity);
            target.Grain=field(Grain,original.Grain,target.Grain);
            target.GrainSize=field(GrainSize,original.GrainSize,target.GrainSize);
            target.Chrome=field(Chrome,original.Chrome,target.Chrome);
            target.ChromeBlue=field(ChromeBlue,original.ChromeBlue,target.ChromeBlue);
            target.MonoWC=field(MonoWC,original.MonoWC,target.MonoWC);
            target.MonoMG=field(MonoMG,original.MonoMG,target.MonoMG);
            target.LensModulation=field(LensModulation,original.LensModulation,target.LensModulation);
            target.WideDR=field(WideDR,original.WideDR,target.WideDR);

            bool active=WB!=Shot && (WB!=original.WB || Red!=original.Red || Blue!=original.Blue ||
                (WB==0x8007 && Kelvin!=original.Kelvin));
            if(forCamera)
            {
                // ChangesFrom keeps the source's Kelvin and shift table and masks only the mode.
                if(!active) target.WB=Shot;
                return changed || active;
            }
            if(active) target.WB=WB;
            target.Kelvin=active && WB==0x8007?Kelvin:field(Kelvin,original.Kelvin,target.Kelvin);
            foreach(var pair in Shifts)
            {
                var previous=original.Pair(pair.Mode);
                if(!(active && pair.Mode==WB) && pair.R==previous.R && pair.B==previous.B) continue;
                var to=target.Pair(pair.Mode);
                to.R=pair.R; to.B=pair.B;
                changed=true;
            }
            return changed || active;
        }
        public void TakeWhiteBalance(Recipe other)
        {
            other.Check();
            if (other.WB==Shot) throw new InvalidDataException(L.T("У выбранного рецепта ББ берётся из RAF."));
            WB=other.WB;
            Red=other.Red;
            Blue=other.Blue;
            if (WB==0x8007) Kelvin=other.Kelvin;
        }
        public void Check()
        {
            Folder=NormalizeFolder(Folder);
            if (string.IsNullOrWhiteSpace(Name) || Name.Length > 90 || Shifts == null ||
                Shifts.Length != Modes.Length || Shifts.Any(s => s == null || s.R < -9 || s.R > 9 || s.B < -9 || s.B > 9) ||
                Modes.Any(m => !Shifts.Any(s => s.Mode == m)) || (WB != Shot && !Modes.Contains(WB)) ||
                Kelvin < 2500 || Kelvin > 10000 || Kelvin % 10 != 0)
                throw new InvalidDataException(L.T("Проверьте имя и все 14 пар сдвигов ББ в рецепте."));
            ProfileCodec.Validate(this);
        }
    }

    public sealed class Workspace
    {
        public const int CurrentVersion = 2;
        public int Version = CurrentVersion, Active;
        public bool Advance, MarkLinkedJpegs, AutoProof, FastProof, SkipDeleteConfirmation, InfoCollapsed, FoldersCollapsed;
        public bool ExperimentalFeatures;
        public bool? CheckRafOnOpen; // Ask when no preference has been saved.
        public PasteFields PasteSelection=PasteFields.Correction;
        internal static readonly int[] ProofCacheSizes={1,2,5,10,20};
        public int ProofCacheGB=2;
        public double FolderShare=0.6;
        public int LeftPanelWidth=270, RightPanelWidth=318;
        public int StripHeight=135;
        public WindowLayout MainWindow;
        public string Folder = "", LastFile = "", Language = "ru";
        public string LastPresetId;
        public Recipe[] Banks = Enumerable.Range(1,7).Select(i => new Recipe()).ToArray();
        [ScriptIgnore]
        public List<Recipe> Presets = new List<Recipe>();
        public Recipe[] Camera;
        // A full matrix may legitimately contain fourteen zero pairs.
        public bool[] CameraMatrices=new bool[7];
        public string CameraSource;
        public bool[] BankEdited=new bool[7];
        public void Check() { Check(true); }
        internal void Check(bool includePresets)
        {
            PasteSelection&=PasteFields.Correction | PasteFields.Crop | PasteFields.Perspective;
            if(PasteSelection==0) PasteSelection=PasteFields.Correction;
            if(!ProofCacheSizes.Contains(ProofCacheGB)) ProofCacheGB=2;
            if (Version != CurrentVersion || Banks == null || Banks.Length != 7 || Active < 0 || Active > 6 || Presets == null)
                throw new InvalidDataException(L.T("Неизвестный формат настроек."));
            if(BankEdited==null || BankEdited.Length!=7) throw new InvalidDataException(L.T("Ошибочные флаги рабочих банков."));
            if((Camera!=null && Camera.Length!=7) || CameraMatrices==null || CameraMatrices.Length!=7)
                throw new InvalidDataException(L.T("Повреждён список банков камеры."));
            var items = Camera == null ? Banks : Banks.Concat(Camera);
            foreach (var b in includePresets ? items.Concat(Presets) : items)
            {
                if (b==null) throw new InvalidDataException(L.T("Пустой элемент в списке рецептов."));
                b.Check();
            }
        }
        internal Recipe FindPreset(string folder,string name)
        {
            return Presets.FirstOrDefault(p=>string.Equals(p.Folder,folder,StringComparison.OrdinalIgnoreCase) &&
                string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase));
        }
        internal string PresetId(Recipe recipe)
        {
            if(recipe==null || !Presets.Contains(recipe)) return null;
            if(recipe.LocalId==null) recipe.LocalId=Guid.NewGuid().ToString("N");
            return recipe.LocalId;
        }
        internal Recipe PresetById(string id)
        {
            if(string.IsNullOrEmpty(id)) return null;
            return Presets.FirstOrDefault(p=>string.Equals(p.LocalId,id,StringComparison.OrdinalIgnoreCase));
        }
        public string Add(Recipe source)
        {
            var copy = source.Copy();
            copy.Check();
            var stem = copy.Name;
            for (int i = 2; FindPreset(copy.Folder,copy.Name)!=null; i++)
                copy.Name = stem.Substring(0, Math.Min(80, stem.Length)) + " (" + i + ")";
            Presets.Add(copy);
            return copy.Name;
        }
    }

    public sealed class PresetFile
    {
        public string Format;
        public Recipe Preset;
    }
}
