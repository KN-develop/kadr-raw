using System;
using System.IO;

namespace RawDesk
{
    internal static class PortableTests
    {
        static void Check(bool success, string reason)
        {
            if(!success) throw new Exception("Data paths: "+reason);
        }

        static void CheckInstalledProfiles(string temp)
        {
            string app=Directory.CreateDirectory(Path.Combine(temp,"Program Files","Kadr RAW")).FullName;
            string alice=Path.Combine(temp,"Alice","AppData","Local");
            string bob=Path.Combine(temp,"Bob","AppData","Local");
            File.WriteAllText(Path.Combine(app,"KadrRAW.installed.ini"),"[Install]");
            Store.Root=Store.ResolveRoot(app,alice);
            Check(Store.Root==Path.Combine(alice,"KadrRaw","data"),"wrong installed profile");
            Store.EnsureWritable();
            var state=Store.LoadWorkspace();
            state.Language="en";
            state.Add(new Recipe { Name="Studio" });
            Store.SaveWorkspace(state,true);

            Store.Root=Store.ResolveRoot(app,bob);
            Check(Store.Root==Path.Combine(bob,"KadrRaw","data"),"wrong second profile");
            Store.EnsureWritable();
            Check(!File.Exists(Store.Settings) && Store.LoadWorkspace().Presets.Count==0,
                "users shared settings or recipes");
            Store.Root=Store.ResolveRoot(app,alice);
            var reopened=Store.LoadWorkspace();
            Check(reopened.Language=="en" && reopened.Presets.Count==1 && reopened.Presets[0].Name=="Studio",
                "reopening the installed profile");

            Store.Root=Store.ResolveRoot(app,"");
            try { Store.EnsureWritable(); throw new Exception("Unexpected fallback for a missing profile"); }
            catch(DirectoryNotFoundException) { }
            Check(!Directory.Exists(Path.Combine(app,"data")),"installed app wrote beside the EXE");
        }

        internal static void Run()
        {
            string original=Store.Root;
            string expected=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data");
            Check(original==expected && Store.Settings==Path.Combine(expected,"workspace.json") &&
                Store.Library==Path.Combine(expected,"presets.json"),"default paths must follow the EXE");
            var temp=Directory.CreateDirectory(Path.Combine("build","portable-"+Guid.NewGuid().ToString("N")));
            try
            {
                string app=Path.Combine(temp.FullName,"Копия 1");
                string first=Path.Combine(app,"data");
                Store.Root=Store.ResolveRoot(app,Path.Combine(temp.FullName,"Alice","AppData","Local"));
                Check(Store.Root==first,"unmarked copy must use its own data folder");
                Store.EnsureWritable();
                Check(Directory.GetFileSystemEntries(first).Length==0,"write probe left a file");
                var state=Store.LoadWorkspace();
                state.Language="en";
                state.Add(new Recipe { Name="Morning" });
                Store.SaveWorkspace(state,true);
                Check(Store.Labels(temp.FullName).StartsWith(Path.Combine(first,"labels")+Path.DirectorySeparatorChar) &&
                    Store.Exports==Path.Combine(first,"exports"),"labels or exports outside data");
                Store.Root=Store.ResolveRoot(Path.Combine(temp.FullName,"Копия 2"),"");
                Store.EnsureWritable();
                Check(Store.LoadWorkspace().Presets.Count==0,"separate installations shared a library");
                Store.Root=Store.ResolveRoot(app,"");
                var reopened=Store.LoadWorkspace();
                Check(reopened.Language=="en" && reopened.Presets.Count==1 && reopened.Presets[0].Name=="Morning",
                    "reopening the first installation");
                Store.Root=Store.Settings; // A file in the way of the data directory.
                try { Store.EnsureWritable(); throw new Exception("Unexpected fallback for an unusable data path"); }
                catch(IOException) { }
                CheckInstalledProfiles(temp.FullName);
                Console.WriteLine("Data paths OK: independent portable copies and installed user profiles.");
            }
            finally { Store.Root=original; TestSuite.DeleteTestDirectory(temp.FullName); }
        }
    }
}
