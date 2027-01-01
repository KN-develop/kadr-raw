using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace RawDesk
{
    internal static class Store
    {
        const int MaxFileSize = 16*1024*1024;
        // Only the all-users installer creates this marker. The working directory
        // and the current user's write permissions must not select a different profile.
        internal static string Root = ResolveRoot(AppDomain.CurrentDomain.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

        internal static string ResolveRoot(string appDirectory, string localAppData)
        {
            if (!File.Exists(Path.Combine(appDirectory, "KadrRAW.installed.ini")))
                return Path.Combine(appDirectory, "data");
            // Windows can return an empty path when the special folder is unavailable.
            if (!Path.IsPathRooted(localAppData)) return null;
            return Path.Combine(localAppData, "KadrRaw", "data");
        }

        internal static string Settings { get { return Path.Combine(Root, "workspace.json"); } }
        internal static string Library { get { return Path.Combine(Root, "presets.json"); } }
        internal static string LegacyBackup { get { return Path.Combine(Root, "workspace.v1.json"); } }
        internal static string Exports { get { return Path.Combine(Root, "exports"); } }

        internal static void EnsureWritable()
        {
            if (Root == null) throw new DirectoryNotFoundException("LocalApplicationData");
            Directory.CreateDirectory(Root);
            // Check existing read-only installations too, before accepting edits.
            using (new FileStream(Path.Combine(Root, Path.GetRandomFileName()), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose)) { }
        }

        internal static string PathKey(string path)
        {
            return KeyHash(Path.GetFullPath(path).TrimEnd('\\').ToUpperInvariant());
        }
        internal static string KeyHash(string key)
        {
            using (var h = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","");
        }
        public static string Labels(string folder)
        {
            return Path.Combine(Root, "labels", PathKey(folder) + ".json");
        }

        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = MaxFileSize, RecursionLimit = 12 }; }
        public static string Encode(object data) { return Json().Serialize(data); }
        public static T Read<T>(string path)
        {
            // A thumbnail can read a saved edit while autosave atomically replaces it.
            string text;
            using (var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            {
                if (file.Length > MaxFileSize) throw new InvalidDataException(L.T("Слишком большой файл параметров."));
                using (var reader = new StreamReader(file,Encoding.UTF8)) text=reader.ReadToEnd();
            }
            T result = Json().Deserialize<T>(text);
            if (result == null) throw new InvalidDataException(L.T("Пустой файл параметров."));
            return result;
        }

        public static void Save(string path, object data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, Encode(data), new UTF8Encoding(false));
                if (new FileInfo(temp).Length > MaxFileSize) throw new InvalidDataException(L.T("Слишком большой файл параметров."));
                if (File.Exists(path)) File.Replace(temp, path, path == Settings || path == Library ? path + ".bak" : null, true);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        sealed class LibraryFile
        {
            public int Version { get; set; }
            public List<Recipe> Presets { get; set; }
            public string MigratedFrom { get; set; }
            public Dictionary<string,string[]> PresetIds { get; set; }

            // Folder cannot contain a newline. A slash is legal in a legacy recipe name.
            static string Key(Recipe recipe) { return recipe.Folder+"\n"+recipe.Name; }

            internal void RestoreIds()
            {
                if(PresetIds==null) return;
                foreach(var group in Presets.GroupBy(Key))
                {
                    string[] ids;
                    if(!PresetIds.TryGetValue(group.Key,out ids)) continue;
                    if(ids==null || ids.Length!=group.Count() || ids.Any(id=>id==null))
                        throw new InvalidDataException(L.T("Неизвестный формат библиотеки рецептов."));
                    int i=0;
                    foreach(var recipe in group) recipe.LocalId=ids[i++];
                }
                CheckIds();
            }

            void CheckIds()
            {
                var seen=new HashSet<Guid>();
                foreach(var recipe in Presets)
                {
                    Guid id;
                    if(recipe.LocalId!=null && (recipe.LocalId.Length!=32 ||
                        !Guid.TryParseExact(recipe.LocalId,"N",out id) || id==Guid.Empty || !seen.Add(id)))
                        throw new InvalidDataException(L.T("Неизвестный формат библиотеки рецептов."));
                }
            }

            internal void Write(Workspace state)
            {
                // Preserve distinct entries even if an old file contains identical paths.
                PresetIds=Presets.GroupBy(Key).ToDictionary(g=>g.Key,g=>g.Select(p=>p.LocalId??state.PresetId(p)).ToArray());
                CheckIds();
                Save(Library,this);
            }
        }

        sealed class LegacyLibrary
        {
            public List<Recipe> Presets = new List<Recipe>();
            public bool XTransIVInstalled { get; set; }
        }

        // Only offer to omit a complete, unedited 0.6 collection. The digest
        // covers paths, names, notes and all settings, regardless of list order.
        internal static Recipe[] LegacyCollection(Workspace state)
        {
            var old = state.Presets.Where(p => p.Folder.StartsWith("X-Trans-IV/", StringComparison.Ordinal)).ToArray();
            if (old.Length != 216) return null;
            // JSON object field order depends on reflection. Use a fixed sequence
            // of values so a workspace and an exported copy compare identically.
            var values = old.Select(p => Encode(new object[] {
                p.Name, p.Folder, p.Notes, p.SourceUrl, p.Film, p.WB, p.Kelvin, p.Exposure, p.DynamicRange,
                p.Highlights, p.Shadows, p.Color, p.Sharpness, p.Noise, p.Clarity, p.Grain, p.GrainSize,
                p.Chrome, p.ChromeBlue, p.MonoWC, p.MonoMG, p.LensModulation, p.WideDR,
                p.Shifts.Select(s => new[] { s.Mode, s.R, s.B }).ToArray()
            }));
            var data = string.Join("\n", values.OrderBy(s => s, StringComparer.Ordinal));
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(data))) ==
                    "XfY+TShXbJrtRTIfLMimiwKqa4dv/41GCleix+1YfqM=" ? old : null;
        }

        public static Workspace LoadWorkspace(Action<Workspace> reviewLegacy = null)
        {
            var state = File.Exists(Settings) ? Read<Workspace>(Settings) : new Workspace();
            var library = File.Exists(Library) ? Read<LibraryFile>(Library) :
                new LibraryFile { Version = 1, Presets = new List<Recipe>() };
            if (library.Version != 1 || library.Presets == null)
                throw new InvalidDataException(L.T("Неизвестный формат библиотеки рецептов."));
            bool migrate = state.Version == 1;
            if (migrate) state.Version = Workspace.CurrentVersion;
            state.Presets = library.Presets;
            state.Check();
            library.RestoreIds();
            if (!migrate) return state;

            var old = Read<LegacyLibrary>(Settings);
            state.Presets = old.Presets;
            state.Check();
            string id = BackUpLegacyWorkspace();
            // Write the library first. If replacing workspace.json failed last
            // time, keep the already reviewed selection, even an empty one.
            if (old.Presets.Count > 0 && library.MigratedFrom != id)
            {
                if (old.XTransIVInstalled && reviewLegacy != null) reviewLegacy(state);
                var accepted = state.Presets;
                state.Presets = library.Presets;
                foreach (var recipe in accepted)
                {
                    var existing = state.FindPreset(recipe.Folder, recipe.Name);
                    if (existing == null || Encode(existing) != Encode(recipe)) state.Add(recipe);
                }
                library.MigratedFrom = id;
                library.Write(state);
            }
            state.Presets = library.Presets;
            Save(Settings, state);
            return state;
        }

        static string BackUpLegacyWorkspace()
        {
            byte[] data = File.ReadAllBytes(Settings);
            string id;
            using (var h = System.Security.Cryptography.SHA256.Create())
                id = Convert.ToBase64String(h.ComputeHash(data));
            string path = LegacyBackup;
            for (int i = 2; File.Exists(path); i++)
            {
                if (new FileInfo(path).Length == data.Length && File.ReadAllBytes(path).SequenceEqual(data)) return id;
                path = Path.Combine(Root, "workspace.v1." + i + ".json");
            }
            File.Copy(Settings, path);
            return id;
        }

        public static void SaveWorkspace(Workspace state, bool presetsChanged)
        {
            state.Check(presetsChanged);
            if (presetsChanged) new LibraryFile { Version = 1, Presets = state.Presets }.Write(state);
            Save(Settings, state);
        }

        public static Recipe Import(string path)
        {
            if (Path.GetExtension(path).Equals(".fp1",StringComparison.OrdinalIgnoreCase)) return FujiFile.Read(path);
            var raw = Read<Dictionary<string,object>>(path);
            object value;
            var profile = raw.TryGetValue("Preset",out value) ? value as Dictionary<string,object> : null;
            if (profile == null || !profile.ContainsKey("Shifts") || !profile.ContainsKey("WB") || !profile.ContainsKey("Name"))
                throw new InvalidDataException(L.T("Неполный рецепт. Требуется матрица сдвигов ББ."));
            var file = Json().ConvertToType<PresetFile>(raw);
            if (file.Format != "KADR/1" || file.Preset == null)
                throw new InvalidDataException(L.T("Выберите рецепт KADR или X RAW Studio (.FP1)."));
            file.Preset.Check();
            return file.Preset;
        }
    }
}
