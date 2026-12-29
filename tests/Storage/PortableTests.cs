using System;
using System.IO;

namespace RawDesk
{
    internal static class PortableTests
    {
        static void Check(bool success, string reason)
        {
            if(!success) throw new Exception("Portable data: "+reason);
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
                string first=Path.Combine(temp.FullName,"Копия 1","data");
                Store.Root=first;
                Store.EnsureWritable();
                Check(Directory.GetFileSystemEntries(first).Length==0,"write probe left a file");
                var state=Store.LoadWorkspace();
                state.Language="en";
                state.Add(new Recipe { Name="Morning" });
                Store.SaveWorkspace(state,true);
                Check(Store.Labels(temp.FullName).StartsWith(Path.Combine(first,"labels")+Path.DirectorySeparatorChar) &&
                    Store.Exports==Path.Combine(first,"exports"),"labels or exports outside data");
                Store.Root=Path.Combine(temp.FullName,"Копия 2","data");
                Store.EnsureWritable();
                Check(Store.LoadWorkspace().Presets.Count==0,"separate installations shared a library");
                Store.Root=first;
                var reopened=Store.LoadWorkspace();
                Check(reopened.Language=="en" && reopened.Presets.Count==1 && reopened.Presets[0].Name=="Morning",
                    "reopening the first installation");
                Store.Root=Store.Settings; // A file in the way of the data directory.
                try { Store.EnsureWritable(); throw new Exception("Unexpected fallback for an unusable data path"); }
                catch(IOException) { }
                Console.WriteLine("Portable data OK: EXE-relative paths, write checks and independent libraries.");
            }
            finally { Store.Root=original; temp.Delete(true); }
        }
    }
}
