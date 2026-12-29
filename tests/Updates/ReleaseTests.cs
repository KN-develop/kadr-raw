using System;
using System.IO;

namespace RawDesk
{
    internal static class ReleaseTests
    {
        static void Check(bool ok,string detail) { if (!ok) throw new Exception("Release: "+detail); }
        static void Reject(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception("An invalid update was accepted");
        }

        internal static void Run()
        {
            string hash="sha256:"+new string('a',64);
            string asset=Store.Encode(new { name=Updates.Installer, state="uploaded", size=1256, digest=hash });
            string json="{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v0.10.0\",\"assets\":["+asset+"]}";
            var release=Updates.Parse(json);
            Check(release.Version>new Version("0.9.9") && release.Version<new Version("1.0.0"),"Numeric version comparison");
            Check(Updates.PageUrl(release.Version)=="https://github.com/KN-develop/kadr-raw/releases/tag/v0.10.0","Release link");
            Check(release.Package(Updates.Edition.Machine).digest==hash &&
                release.Package(Updates.Edition.Personal).name==Updates.Installer,"Installer selection");
            Reject(()=>release.Package(Updates.Edition.Zip));
            Check(Updates.Parse(json.Replace(Updates.Installer,Updates.Portable)).Package(Updates.Edition.Zip).name==Updates.Portable,
                "ZIP selection");
            foreach (var tag in new[]{"0.10.0","v0.10","v00.10.0","v0.10.0-beta","v0.10.0.1","v0.10.0/other","v65536.0.0"})
                Reject(()=>Updates.Parse(json.Replace("v0.10.0",tag)));
            Reject(()=>Updates.Parse(json.Replace("\"draft\":false","\"draft\":true")));
            Reject(()=>Updates.Parse(json.Replace("\"prerelease\":false","\"prerelease\":true")));
            foreach (var bad in new[]{json.Replace("uploaded","new"),json.Replace(hash,"sha256:123"),json.Replace(hash,""),
                json.Replace("1256","0"),json.Replace("1256","999999999"),json.Replace(asset,asset+","+asset)})
                Reject(()=>Updates.Parse(bad).Package(Updates.Edition.Personal));

            Check(Updates.SameFolder(@"D:\Kadr RAW\",@"d:\kadr raw") && !Updates.SameFolder(@"D:\Kadr RAW",@"D:\Kadr RAW 2") &&
                !Updates.SameFolder(null,@"D:\Kadr RAW"),"Registered install directory");
            Check(Updates.AllowedRedirect(new Uri("https://release-assets.githubusercontent.com/download")),"Asset host");
            foreach (var url in new[]{"http://release-assets.githubusercontent.com/file","https://example.org",
                "https://objects.githubusercontent.com.example.org","https://objects.githubusercontent.com:4000"})
                Check(!Updates.AllowedRedirect(new Uri(url)),"Unexpected download host");
            string exe=Path.Combine("build","KadrRAW.exe");
            string actual;
            using (var file=File.OpenRead(exe)) actual=Updates.Digest(file);
            var current=new Version(AppInfo.Version);
            UpdateJob.Verify(exe,current,actual,Updates.Edition.Machine);
            Reject(()=>UpdateJob.Verify(exe,current,hash,Updates.Edition.Machine));
            Reject(()=>UpdateJob.Verify(exe,new Version(99,99,99),actual,Updates.Edition.Personal));
            Console.WriteLine("Releases OK: numeric tags, release status, edition, digest, version and download origins.");
        }
    }
}
