using System;
using System.IO;
using System.Linq;

namespace RawDesk
{
    internal static class LibraryTests
    {
        static void Require(bool ok, string reason)
        {
            if (!ok) throw new Exception("Preset library: " + reason);
        }

        static void EmptyAndManual()
        {
            Require(!typeof(Store).Assembly.GetManifestResourceNames().Contains("XTransIV.json"), "embedded catalogue");
            string path = Path.Combine(Store.Root, "copy.kadr");
            var sample = new Recipe { Name = "Личный", Folder = "Мои/Лето", WB = 4, Red = 3, Blue = -2 };
            sample.Pair(2).B = 7;
            Store.Save(path, new PresetFile { Format = "KADR/1", Preset = sample });
            var state = Store.LoadWorkspace();
            Require(state.Presets.Count == 0, "a file was imported without user action");
            Store.SaveWorkspace(state, false);
            Require(!File.Exists(Store.Library), "unnecessary library on first run");
            state.Add(Store.Import(path));
            Store.SaveWorkspace(state, true);
            File.Delete(path);
            string settings = File.ReadAllText(Store.Settings);
            Require(!settings.Contains("\"Presets\"") && !settings.Contains(sample.Name), "library leaked into settings");
            state = Store.LoadWorkspace();
            Require(Store.Encode(state.Presets.Single()) == Store.Encode(sample), "manual import lost settings");
            state.LastFile = "FRAME.RAF";
            state.Banks[0].Name = "Банк";
            Store.SaveWorkspace(state, false);
            Require(!File.Exists(Store.Library + ".bak") && !File.ReadAllText(Store.Library).Contains("FRAME.RAF"),
                "photo navigation rewrote the library");
            state.Presets.Clear();
            Store.SaveWorkspace(state, true);
            Require(File.ReadAllText(Store.Library + ".bak").Contains(sample.Name), "missing library backup");
            Require(Store.LoadWorkspace().Presets.Count == 0, "last deletion undone at startup");
        }

        static string WriteLegacy(bool installed, params Recipe[] presets)
        {
            var banks = new Workspace().Banks;
            banks[1].Name = "C2";
            banks[1].Pair(4).R = 5;
            var json = Store.Encode(new {
                Version = 1, XTransIVInstalled = installed, Banks = banks, Active = 1,
                LastFile = "OLD.RAF", Advance = true, Presets = presets
            });
            File.WriteAllText(Store.Settings, json);
            return json;
        }

        static void LibraryIdentity()
        {
            var first=new Recipe {Name="A/B",WB=2,Red=1};
            var nested=new Recipe {Folder="A",Name="B",WB=2,Red=2};
            var duplicate=nested.Copy();
            duplicate.Red=3;
            string old=Store.Encode(new {Version=1,Presets=new[]{first,nested,duplicate}});
            File.WriteAllText(Store.Library,old);
            var state=Store.LoadWorkspace();
            Require(state.Presets.All(r=>r.LocalId==null) && state.PresetById(null)==null,"eager legacy IDs");
            Require(state.PresetId(state.Banks[0])==null && state.Banks[0].LocalId==null,"ID assigned to a working bank");
            string firstId=state.PresetId(state.Presets[0]);
            Guid parsed;
            Require(Guid.TryParseExact(firstId,"N",out parsed) && parsed!=Guid.Empty &&
                state.PresetId(state.Presets[0])==firstId,"unstable ID during first use");
            Store.SaveWorkspace(state,false);
            Require(File.ReadAllText(Store.Library)==old && !File.Exists(Store.Library+".bak") &&
                !File.ReadAllText(Store.Settings).Contains(firstId),"viewing a library rewrote it or leaked an ID");

            Store.SaveWorkspace(state,true);
            var ids=state.Presets.Select(r=>r.LocalId).ToArray();
            Require(ids.All(id=>id!=null) && ids.Distinct().Count()==3 && ids[0]==firstId,"duplicate library IDs");
            state=Store.LoadWorkspace();
            for(int i=0;i<ids.Length;i++)
                Require(state.PresetById(ids[i]).Red==i+1,"legacy path collision or lost ID");
            var saved=state.PresetById(firstId);
            Require(saved.Copy().LocalId==null && Store.Encode(saved)==Store.Encode(first),"ID leaked into recipe data");
            string file=Path.Combine(Store.Root,"independent.kadr");
            Store.Save(file,new PresetFile {Format="KADR/1",Preset=saved});
            Require(!File.ReadAllText(file).Contains(firstId) && Store.Import(file).LocalId==null,"ID exported");

            saved.Folder="Moved";
            saved.Name="Sunset";
            saved.Red=7;
            state.Presets.Reverse();
            Store.SaveWorkspace(state,true);
            state=Store.LoadWorkspace();
            Require(state.PresetById(firstId)==state.FindPreset("Moved","Sunset") &&
                state.PresetById(firstId).Red==7 && state.PresetById(ids[1]).Red==2,
                "rename, update or reorder broke identity");
            state.Presets.Remove(state.PresetById(ids[2]));
            state.Add(duplicate);
            Require(state.Presets.Last().LocalId==null,"add assigned an ID before saving");
            state.Presets.Remove(state.PresetById(firstId));
            state.Add(saved);
            Require(state.Presets.Last().LocalId==null,"copy inherited its source ID");
            state.Add(Store.Import(file));
            Store.SaveWorkspace(state,true);
            state=Store.LoadWorkspace();
            Require(state.PresetById(firstId)==null && state.PresetById(ids[2])==null &&
                state.PresetById(ids[1]).Red==2 && state.Presets.All(r=>r.LocalId!=null),
                "deletion and reimport redirected an old reference");
        }

        static void InvalidIds()
        {
            var state=new Workspace();
            state.Add(new Recipe {Name="A"});
            state.Add(new Recipe {Name="B"});
            Store.SaveWorkspace(state,true);
            string valid=File.ReadAllText(Store.Library);
            string first=state.Presets[0].LocalId,second=state.Presets[1].LocalId;
            state.Presets[1].LocalId=first;
            try { Store.SaveWorkspace(state,true); throw new Exception("Duplicate preset ID saved"); }
            catch(InvalidDataException) { Require(File.ReadAllText(Store.Library)==valid,"duplicate ID damaged the library"); }
            foreach(string invalid in new[]{first,Guid.Empty.ToString("N"),"bad"})
            {
                string damaged=valid.Replace(second,invalid);
                File.WriteAllText(Store.Library,damaged);
                try { Store.LoadWorkspace(); }
                catch(InvalidDataException)
                {
                    Require(File.ReadAllText(Store.Library)==damaged,"invalid ID changed the original file");
                    continue;
                }
                throw new Exception("Invalid or duplicate preset ID accepted");
            }
        }

        static void Upgrade()
        {
            var sample = new Recipe { Name = "Мой рецепт", Folder = "Вечер", WB = 2, Red = 2,
                Notes = "Мои изменения", SourceUrl = "https://example.org" };
            sample.Pair(4).B = -8;
            string before = WriteLegacy(true, sample);
            var state = Store.LoadWorkspace();
            Require(Store.Encode(state.Presets.Single()) == Store.Encode(sample), "legacy user edits lost");
            Require(state.Active == 1 && state.Banks[1].Pair(4).R == 5 && state.LastFile == "OLD.RAF" &&
                state.Advance, "legacy settings changed");
            Require(!File.ReadAllText(Store.Settings).Contains("XTransIVInstalled"), "obsolete flag saved");
            state.Presets.Clear();
            Store.SaveWorkspace(state, true);
            Store.SaveWorkspace(state, false);
            Require(Store.LoadWorkspace().Presets.Count == 0, "removed recipes reinstalled");
            Require(File.ReadAllText(Store.LegacyBackup) == before, "legacy backup overwritten by autosave");

            WriteLegacy(false, sample);
            state = Store.LoadWorkspace(s => { throw new Exception("unexpected catalogue prompt"); });
            Require(state.Presets.Single().Name == sample.Name && File.ReadAllText(Store.LegacyBackup) == before,
                "ordinary v1 migration");
        }

        static void MergeAndRetry()
        {
            var state = new Workspace();
            var common = new Recipe { Name = "Утро" };
            var local = new Recipe { Name = "День", WB = 4, Blue = 5 };
            state.Add(common);
            state.Add(local);
            Store.SaveWorkspace(state, true);
            var localId=state.FindPreset("","День").LocalId;
            var edited = local.Copy();
            edited.Blue = -4;
            string before = WriteLegacy(true, common, edited, new Recipe { Name = "Исключён" });
            state = Store.LoadWorkspace(s => {
                Require(File.ReadAllText(Store.LegacyBackup) == before, "review before backup");
                s.Presets.RemoveAll(p => p.Name == "Исключён");
            });
            Require(state.Presets.Count == 3 && state.FindPreset("", "День").Blue == 5 &&
                state.FindPreset("", "День (2)").Blue == -4, "merge lost an edit or added duplicates");

            // Simulate interruption between the library and settings replacements.
            File.WriteAllText(Store.Settings, before);
            var retry = Store.LoadWorkspace(s => { throw new Exception("repeated catalogue prompt"); });
            Require(Store.Encode(retry.Presets) == Store.Encode(state.Presets), "retry changed selection");
            Require(retry.PresetById(localId)==retry.FindPreset("","День") &&
                retry.Presets.Select(r=>r.LocalId).SequenceEqual(state.Presets.Select(r=>r.LocalId)),
                "legacy merge or retry changed preset IDs");
            Require(Store.LoadWorkspace().Presets.Count == 3, "repeated migration");
        }

        static void InvalidLibrary()
        {
            string original = WriteLegacy(true, new Recipe { Name = "Личный" });
            const string damaged = "{\"Version\":1,\"Presets\":[null]}";
            File.WriteAllText(Store.Library, damaged);
            try { Store.LoadWorkspace(); }
            catch (InvalidDataException)
            {
                Require(File.ReadAllText(Store.Settings) == original && File.ReadAllText(Store.Library) == damaged,
                    "invalid migration modified existing data");
                return;
            }
            throw new Exception("Invalid library accepted");
        }

        internal static void Check()
        {
            string previous = Store.Root;
            foreach (var test in new Action[] { EmptyAndManual, LibraryIdentity, InvalidIds, Upgrade, MergeAndRetry, InvalidLibrary })
            {
                var dir = Directory.CreateDirectory(Path.Combine("build", "library-" + Guid.NewGuid().ToString("N")));
                Store.Root = dir.FullName;
                try { test(); }
                finally
                {
                    Store.Root = previous;
                    // Windows can briefly retain a replaced file while another
                    // process scans it. Retry only cleanup of our own fixture.
                    for (int attempt = 0; ; attempt++)
                    {
                        try { dir.Delete(true); break; }
                        catch (IOException)
                        {
                            if (attempt == 4) throw;
                            System.Threading.Thread.Sleep(60);
                        }
                    }
                }
            }
            Console.WriteLine("Library OK: empty start, manual import, separate saves, v1 backup, merge and retry.");
        }
    }
}
