using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace RawDesk
{
    internal static class ModelTests
    {
        private static void Check(bool success, string reason)
        {
            if (!success) throw new Exception("Models: " + reason);
        }

        private static void Reject(Action operation, string description)
        {
            try { operation(); }
            catch (InvalidDataException) { return; }
            catch (ArgumentException) { return; }
            catch (InvalidOperationException) { return; }
            catch (XmlException) { return; }
            throw new Exception("Models: accepted " + description);
        }

        // Distinct R/B combinations, including both extremes of the grid.
        private static int PairCode(int bank, int mode) { return ((bank * 14 + mode) * 11) % 361; }
        private static int Selected(int bank) { return Recipe.Modes[(bank * 2 + 2) % 14]; }

        private static void VerifyBank(Recipe bank, int index)
        {
            Check(bank.WB == Selected(index), "active WB " + index);
            Check(bank.Kelvin == 4200 + index * 100, "temperature " + index);
            for (int j = 13; j >= 0; j--)
            {
                bank.WB = Recipe.Modes[j];
                int code = PairCode(index, j);
                Check(bank.Red == code % 19 - 9 && bank.Blue == code / 19 - 9,
                    "lost shift C" + (index + 1) + " mode " + j);
            }
            bank.WB = Selected(index);
        }

        private static void MatrixRoundTrip()
        {
            var work = new Workspace { Active = 5, Advance = true, LastFile = "DSCF1234.RAF" };
            Check(work.Banks.Length == 7 && Recipe.Modes.Distinct().Count() == 14, "matrix dimensions");
            for (int i = 0; i < 7; i++)
            {
                Recipe bank = work.Banks[i];
                bank.Name = "Плёнка " + (i + 1);
                bank.Kelvin = 4200 + i * 100;
                for (int j = 0; j < 14; j++)
                {
                    bank.WB = Recipe.Modes[j];
                    Check(bank.Red == 0 && bank.Blue == 0, "bank or WB contamination");
                    int code = PairCode(i, j);
                    bank.Red = code % 19 - 9;
                    bank.Blue = code / 19 - 9;
                }
                bank.WB = Selected(i);
                work.Add(bank);
            }
            work.Check();
            Store.SaveWorkspace(work, true);
            string json = File.ReadAllText(Store.Settings);
            Check(!json.Contains("\"Red\":") && !json.Contains("\"Blue\":"), "duplicate active WB state");
            Workspace reopened = Store.LoadWorkspace();
            reopened.Check();
            Check(reopened.Active == 5 && reopened.Advance && reopened.LastFile == work.LastFile, "workspace state");
            Check(reopened.Presets.Count == 7, "preset library");
            for (int i = 0; i < 7; i++)
            {
                VerifyBank(reopened.Banks[i], i);
                VerifyBank(reopened.Presets[i], i);
                Check(reopened.Presets[i].Name == "Плёнка " + (i + 1), "Unicode name");
            }

            var selected = reopened.Banks[0];
            selected.WB = 2;
            selected.Red = 9;
            selected.Blue = 9;
            VerifyBank(reopened.Presets[0], 0);
            selected.WB = Recipe.Shot;
            selected.Red = selected.Blue = 1;
            Check(selected.Red == Recipe.Shot && selected.Blue == Recipe.Shot, "as shot mode");
            selected.WB = 2;
            Check(selected.Red == 9 && selected.Blue == 9, "as shot erased auto WB");
            selected.Name = "ПЛЁНКА 1";
            Check(reopened.Add(selected) == "ПЛЁНКА 1 (2)", "case-insensitive name collision");
            selected.Red = -8;
            Check(reopened.Presets.Last().Red == 9, "named copy alias");
            var copy = reopened.Presets[0].Copy();
            copy.Pair(2).B = 8;
            VerifyBank(reopened.Presets[0], 0);

            reopened.Active = 2;
            Store.SaveWorkspace(reopened, true);
            Check(File.ReadAllText(Store.Settings + ".bak") == json, "previous workspace backup");
            Check(Store.Read<Workspace>(Store.Settings).Active == 2, "replacement");
            selected.Red = -7;
            Store.SaveWorkspace(reopened, false);
            Check(Store.Read<Workspace>(Store.Settings + ".bak").Banks[0].Red == -8, "backup rotation");
            var loop = new List<object>();
            loop.Add(loop);
            Reject(() => Store.Save(Store.Settings, loop), "circular object");
            Check(Store.Read<Workspace>(Store.Settings).Banks[0].Red == -7, "failed save damaged workspace");
            Check(Directory.GetFiles(Store.Root, "*.tmp").Length == 0, "uncommitted temporary file");

            string presetPath = Path.Combine(Store.Root, "copy.kadr");
            var file = new PresetFile { Format = "KADR/1", Preset = reopened.Presets[0] };
            Store.Save(presetPath, file);
            VerifyBank(Store.Import(presetPath), 0);
            file.Preset = reopened.Presets[1];
            Store.Save(presetPath, file);
            VerifyBank(Store.Import(presetPath), 1);
            Check(!File.Exists(presetPath + ".bak"), "unexpected sidecar");
        }

        private static void Corrections()
        {
            var original=new Recipe {Name="Source",Folder="A",Film=3,Exposure=0,Highlights=-2,
                WB=2,Red=3,Blue=-1,Kelvin=4900};
            var destination=new Recipe {Name="Destination",Folder="B",Film=11,Exposure=2,Highlights=3,
                WB=4,Red=-6,Blue=8,Kelvin=7200};
            destination.Pair(2).B=5;
            destination.Pair(8).R=1;
            var source=original.Copy();
            source.Name="Renamed"; source.Folder="Elsewhere";
            source.Film=Recipe.Shot;
            Check(!source.HasCorrections(original) &&
                Store.Encode(source.CorrectionsOn(original,destination))==Store.Encode(destination),
                "labels or inherited settings counted as corrections");
            source.Exposure=-3;
            Check(source.HasCorrections(original),"exposure correction missing");
            var pasted=source.CorrectionsOn(original,destination);
            Check(pasted.Exposure==-3 && pasted.Film==11 && pasted.Highlights==3 && pasted.Name=="Destination" &&
                pasted.Folder=="B" && pasted.WB==4 && pasted.Red==-6 && pasted.Blue==8 && pasted.Kelvin==7200 &&
                pasted.Pair(2).B==5,"source settings leaked into a different RAF");
            Check(pasted.ChangesFrom(destination).WB==Recipe.Shot &&
                pasted.ChangesFrom(destination).Highlights==Recipe.Shot,"paste forced unedited settings on export");

            source.Exposure=0;
            source.Red=-4;
            pasted=source.CorrectionsOn(original,destination);
            Check(pasted.WB==2 && pasted.Red==-4 && pasted.Blue==-1 && pasted.Kelvin==7200 &&
                pasted.Pair(4).R==-6,"active WB mode and pair were split");
            source.Red=original.Red;
            source.WB=4;
            pasted=source.CorrectionsOn(original,destination);
            Check(pasted.WB==4 && pasted.Red==0 && pasted.Blue==0,"mode switch must transfer its zero pair");
            source.WB=0x8007;
            pasted=source.CorrectionsOn(original,destination);
            Check(pasted.Kelvin==source.Kelvin,"Selecting Kelvin mode must carry its active temperature");

            source=original.Copy();
            source.Pair(8).R=-7;
            Check(source.HasCorrections(original) && source.ChangesFrom(original).WB==Recipe.Shot,
                "inactive shift lost or applied as active WB");
            pasted=source.CorrectionsOn(original,destination);
            Check(pasted.WB==4 && pasted.Pair(8).R==-7 && pasted.Pair(2).B==5,"wrong inactive pair transferred");
            source.Pair(8).R=0;
            Check(!source.HasCorrections(original),"reverted shift counted as a correction");
            source.Kelvin=5400;
            Check(source.HasCorrections(original) && source.CorrectionsOn(original,destination).Kelvin==5400 &&
                source.ChangesFrom(original).WB==Recipe.Shot,"inactive temperature handling");
            original.WB=source.WB=0x8007;
            pasted=source.CorrectionsOn(original,destination);
            Check(pasted.WB==0x8007 && pasted.Kelvin==5400 && source.ChangesFrom(original).WB==0x8007,
                "active temperature did not select Kelvin mode");

            var preset=new Recipe {Name="Film",Folder="Library",WB=Recipe.Shot};
            foreach(var pair in preset.Shifts) { pair.R=7; pair.B=-6; }
            var full=preset.CorrectionsOn(null,destination);
            Check(preset.HasCorrections(null) && Store.Encode(full)==Store.Encode(preset),
                "full preset failed to preserve inheritance or its shift table");
            full.Pair(2).R=0; pasted.Pair(4).B=0; pasted.Pair(0x8007).R=9;
            Check(preset.Pair(2).R==7 && destination.Blue==8 && source.Red==0 && original.Red==0,
                "pasted settings share shifts with another recipe");

            var incoming=new FrameEdits.Snapshot { Settings=preset, PresetId="source" };
            var existing=new FrameEdits.Snapshot { Settings=destination, PresetId="destination" };
            preset.Film=16; preset.Exposure=-2; preset.WB=2; preset.Kelvin=6400;
            preset.DynamicRange=200; preset.WideDR=0;
            var film=CorrectionPaste.Merge(incoming,existing,null,PasteFields.Film);
            var expected=destination.Copy();
            expected.Film=16;
            Check(film.PresetId=="destination" && Store.Encode(film.Settings)==Store.Encode(expected),
                "Film-only paste changed unrelated fields or replaced the destination recipe link");
            var balance=CorrectionPaste.Merge(incoming,null,destination,PasteFields.WhiteBalance|PasteFields.DynamicRange);
            Check(balance.Settings.Film==11 && balance.Settings.Exposure==2 && balance.Settings.WB==2 &&
                balance.Settings.Kelvin==6400 && balance.Settings.Pair(8).R==7 && balance.Settings.DynamicRange==200 &&
                balance.Settings.WideDR==0 && balance.Original==destination,"Partial WB and DR lost related parameters");
            balance.Settings.Pair(8).R=1;
            Check(preset.Pair(8).R==7 && destination.Film==11,"Partial paste mutated its inputs");
            var noEv=CorrectionPaste.Merge(incoming,existing,null,PasteFields.Correction & ~PasteFields.Exposure);
            Check(noEv.Settings.Exposure==2 && noEv.PresetId=="source" && noEv.Settings.SameAdjustments(preset),
                "Excluding EV severed a full recipe link");
            var relative=CorrectionPaste.Merge(new FrameEdits.Snapshot { Settings=source,Original=original },
                existing,destination,PasteFields.WhiteBalance|PasteFields.Exposure);
            Check(relative.Settings.Kelvin==5400 && relative.Settings.WB==0x8007 && relative.Settings.Exposure==0 &&
                relative.Settings.Film==11 && relative.Settings.Pair(4).R==-6,"Partial manual paste overwrote the target baseline");
        }

        private static void PresetFolders()
        {
            var workspace=new Workspace();
            var recipe=new Recipe {Name="Вечер", WB=4, Red=2, Blue=-3};
            workspace.Add(recipe);
            recipe.Folder=@" Мои \ Портреты // ";
            recipe.Red=4;
            Check(workspace.Add(recipe)=="Вечер","same name across folders");
            Check(workspace.Presets.Last().Folder=="Мои/Портреты","folder normalization");
            recipe.Folder="мои/портреты";
            recipe.Name="ВЕЧЕР";
            Check(workspace.Add(recipe)=="ВЕЧЕР (2)","collision within a folder");
            Check(workspace.FindPreset("",recipe.Name).Red==2 && workspace.FindPreset(recipe.Folder,recipe.Name).Red==4,
                "case-insensitive lookup by folder and name");
            string path=Path.Combine(Store.Root,"folder.kadr");
            var file=new PresetFile {Format="KADR/1", Preset=workspace.Presets[1]};
            Store.Save(path,file);
            var imported=Store.Import(path);
            Check(imported.Folder==file.Preset.Folder && imported.Red==4 && imported.Blue==-3,"portable nested preset");
            file.Preset=new Recipe {Name="Старое имя / 1"};
            File.WriteAllText(path,Store.Encode(file).Replace("\"Folder\":\"\",",""));
            imported=Store.Import(path);
            Check(imported.Folder=="" && imported.Name==file.Preset.Name,"legacy leaf at root");
            Reject(()=>workspace.Add(new Recipe {Folder="Мои/../Лето"}),"relative library path");
            Reject(()=>workspace.Add(new Recipe {Folder="Мои\nЛето"}),"control character in a folder");
        }

        private static void InvalidData()
        {
            string path = Path.Combine(Store.Root, "bad.json");
            foreach (string json in new[] { "{", "null", "[]", "{\"Format\":\"KADR/1\"}",
                "{\"Format\":\"KADR/1\",\"Preset\":{}}",
                "{\"Format\":\"KADR/1\",\"Preset\":{\"Name\":\"test\",\"WB\":2}}",
                Store.Encode(new PresetFile { Format = "OTHER", Preset = new Recipe() }),
                Store.Encode(new PresetFile { Format = "KADR/1", Preset = new Recipe { Shifts = new Shift[0] } }) })
            {
                File.WriteAllText(path, json);
                Reject(() => Store.Import(path), "invalid preset JSON");
            }
            var invalid = new Recipe { WB = 2 };
            invalid.Pair(0x8021).B = 10;
            Reject(invalid.Check, "out-of-range inactive WB shift");
            invalid.Pair(0x8021).B = -9;
            invalid.Shifts[13].Mode = invalid.Shifts[0].Mode;
            Reject(invalid.Check, "repeated WB mode");
            Reject(new Recipe { WB = 0xDEAD }.Check, "unknown WB mode");
            Reject(new Recipe { Kelvin = 5901 }.Check, "Kelvin step");
            Reject(new Recipe { Shifts = null }.Check, "null WB table");
            Reject(new Workspace { Version = Workspace.CurrentVersion+1 }.Check, "unknown workspace version");
            Reject(new Workspace { Active = 7 }.Check, "out-of-range active bank");
            Reject(new Workspace { Banks = new Recipe[7] }.Check, "null bank");
            Reject(new Workspace { Presets = new List<Recipe> { null } }.Check, "null named preset");
        }

        private static void LabelFiles()
        {
            string folder = Path.Combine(Store.Root, "Съёмка");
            string path = Store.Labels(folder);
            Check(path == Store.Labels(folder.ToLowerInvariant() + "\\"), "same folder with varied case");
            Check(path != Store.Labels(folder + "2"), "different folder identity");
            var labels = new Dictionary<string, int> { { "DSCF0001.RAF", 5 }, { "DSCF0002.JPG", 2 } };
            Store.Save(path, labels);
            labels.Remove("DSCF0001.RAF");
            labels["DSCF0002.JPG"] = 3;
            Store.Save(path, labels);
            var read = Store.Read<Dictionary<string, int>>(path);
            Check(read.Count == 1 && read["DSCF0002.JPG"] == 3, "label replacement");
            Check(!Directory.Exists(folder), "created a directory among photos");
        }

        private static void ImportFuji()
        {
            string path = Path.Combine(Store.Root, "fixture.FP1");
            const string xml = @"<ConversionProfile application='XRFC'>
              <PropertyGroup label='Вечер &amp; свет' device='X-T30II'>
                <FilmSimulation>Eterna</FilmSimulation><DynamicRange>100</DynamicRange>
                <WhiteBalance>Auto_Ambience</WhiteBalance><WBShootCond>OFF</WBShootCond>
                <WBShiftR>-1</WBShiftR><WBShiftB>-6</WBShiftB><WBColorTemp>0K</WBColorTemp>
                <ExposureBias>P0P33</ExposureBias><HighlightTone>-1.5</HighlightTone>
                <ShadowTone>0,5</ShadowTone><NoisReduction>-3</NoisReduction>
                <GrainEffect>WEAK</GrainEffect><GrainEffectSize>SMALL</GrainEffectSize>
                <ChromeEffect>STRONG</ChromeEffect><ColorChromeBlue>WEAK</ColorChromeBlue>
                <LensModulationOpt>ON</LensModulationOpt>
              </PropertyGroup></ConversionProfile>";
            File.WriteAllText(path, xml, Encoding.UTF8);
            var r = Store.Import(path);
            Check(r.Name == "Вечер & свет" && r.Film == 16 && r.DynamicRange == 100, "FP1 profile");
            Check(r.WB == 0x8021 && r.Red == -1 && r.Blue == -6, "FP1 ambience");
            Check(r.Shifts.Where(p => p.Mode != r.WB).All(p => p.R == 0 && p.B == 0), "FP1 copied active WB into inactive modes");
            Check(r.Exposure == 1 && r.Highlights == -3 && r.Shadows == 1 && r.Noise == -3, "FP1 tone units");
            Check(r.Grain == 1 && r.GrainSize == 0 && r.Chrome == 2 && r.ChromeBlue == 1 && r.LensModulation == 1, "FP1 effects");
            File.WriteAllText(path, xml.Replace("Auto_Ambience", "Temperature").Replace("0K", "5300K").Replace("P0P33", "M1P67"));
            r = Store.Import(path);
            Check(r.WB == 0x8007 && r.Kelvin == 5300 && r.Exposure == -5, "FP1 temperature and negative EV");
            File.WriteAllText(path, xml.Replace(">OFF<", ">ON<"));
            Check(Store.Import(path).WB == Recipe.Shot, "FP1 inherited white balance");
            foreach (string bad in new[] { "<broken", "<Wrong><PropertyGroup /></Wrong>",
                "<!DOCTYPE ConversionProfile [<!ENTITY test 'x'>]>" + xml,
                xml.Replace("Auto_Ambience", "Unknown"), xml.Replace(">-6<", ">10<") })
            {
                File.WriteAllText(path, bad);
                Reject(() => Store.Import(path), "malformed or unsupported FP1");
            }
        }

        public static int Main()
        {
            string previous = Store.Root;
            string root = Directory.CreateDirectory(Path.Combine("build", "models-" + Guid.NewGuid().ToString("N"))).FullName;
            Store.Root = root;
            try
            {
                InvalidData();
                Corrections();
                ImportFuji();
                PresetFolders();
                MatrixRoundTrip();
                LabelFiles();
                Console.WriteLine("Models OK: 7 x 14 shifts, active WB, named copies, labels, replacements, backup, JSON and FP1.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                Store.Root = previous;
                foreach (string file in Directory.GetFiles(root)) File.Delete(file);
                string labels = Path.Combine(root, "labels");
                if (Directory.Exists(labels))
                {
                    foreach (string file in Directory.GetFiles(labels)) File.Delete(file);
                    Directory.Delete(labels);
                }
                Directory.Delete(root);
            }
        }
    }
}
