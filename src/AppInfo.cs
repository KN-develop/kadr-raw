using System.IO;
using System.Reflection;
using System.Runtime.Versioning;

[assembly: AssemblyTitle("Kadr RAW")]
[assembly: AssemblyProduct("Kadr RAW")]
[assembly: AssemblyDescription("Отбор фотографий, рецепты и проявка RAF для камер FUJIFILM")]
[assembly: AssemblyCopyright(RawDesk.AppInfo.Copyright)]
[assembly: AssemblyVersion(RawDesk.AppInfo.Version + ".0")]
[assembly: AssemblyFileVersion(RawDesk.AppInfo.Version + ".0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName=".NET Framework 4.8")]

namespace RawDesk
{
    internal static class AppInfo
    {
        internal const string Version = "0.10.0";
        internal const string Email = "n_13@bk.ru";
        internal const string Copyright = "© 2026 Николай Иванов";

        internal static string LicenseText()
        {
            using (var stream = typeof(AppInfo).Assembly.GetManifestResourceStream("LICENSE.txt"))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }
    }
}
