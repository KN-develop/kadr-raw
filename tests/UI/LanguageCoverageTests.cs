using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml.Linq;

namespace RawDesk
{
    internal static class LanguageCoverageTests
    {
        static readonly Regex Russian = new Regex("[А-Яа-яЁё]");

        // Check ordinary string literals used by L.T/L.F, skipping comments.
        // The only nonliteral lookup, Recipe.DefaultName, is checked separately.
        static readonly Regex Literal = new Regex(
            @"//[^\r\n]*|/\*[\s\S]*?\*/|(?<call>\bL\.[TF]\(\s*)?""(?<text>(?:\\.|[^""\\\r\n])*)""");

        static string[] Arguments(string text)
        {
            var args = Regex.Matches(text, @"\{\d+[^{}]*\}").Cast<Match>()
                .Select(m => m.Value).OrderBy(s => s, StringComparer.Ordinal).ToArray();
            // String.Format also detects stray braces and out-of-range indices.
            try { string.Format(CultureInfo.InvariantCulture, text, new object[args.Length]); }
            catch (FormatException e) { throw new Exception("Invalid translation template: " + text, e); }
            return args;
        }

        static void CheckSource(string path, ISet<string> required)
        {
            string source = File.ReadAllText(path);
            foreach (Match match in Literal.Matches(source))
            {
                string text = match.Groups["text"].Value;
                if (match.Groups["call"].Success)
                {
                    required.Add(Regex.Unescape(text));
                    continue;
                }
                if (!Russian.IsMatch(text)) continue;
                string file = Path.GetFileName(path);
                if (file == "Models.cs" && text == Recipe.DefaultName) continue;
                if (file == "Culling.cs" && (text == "Русский" || text == "Корзина Kadr RAW")) continue;
                if (file == "AppInfo.cs" && (text == AppInfo.Copyright ||
                    source.Substring(0, match.Index).EndsWith("AssemblyDescription(", StringComparison.Ordinal))) continue;
                throw new Exception("Untranslated string in " + file + ": " + text);
            }
        }

        internal static void Check()
        {
            string json = File.ReadAllText(Path.Combine("src", "Languages", "en.json"));
            using (var stream = typeof(L).Assembly.GetManifestResourceStream("Languages.en.json"))
            using (var reader = new StreamReader(stream))
                if (reader.ReadToEnd() != json) throw new Exception("Embedded English dictionary is out of date.");
            var dictionary = new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(json);
            foreach (var pair in dictionary)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value) || Russian.IsMatch(pair.Value))
                    throw new Exception("Missing or untranslated English text: " + pair.Key);
                if (!Arguments(pair.Key).SequenceEqual(Arguments(pair.Value)))
                    throw new Exception("Mismatched translation arguments: " + pair.Key + " → " + pair.Value);
            }

            var required = new HashSet<string>(StringComparer.Ordinal) { Recipe.DefaultName };
            foreach (var file in Directory.GetFiles("src", "*.cs", SearchOption.AllDirectories)) CheckSource(file, required);
            var xaml = XDocument.Load(Path.Combine("src", "Shell.xaml"));
            var translated = new[] { "Text", "Content", "ToolTip", "Value", "AutomationProperties.Name" };
            foreach (var attribute in xaml.Descendants().Attributes().Where(a => Russian.IsMatch(a.Value)))
            {
                if (!translated.Contains(attribute.Name.LocalName))
                    throw new Exception("Unsupported localized XAML attribute: " + attribute);
                required.Add(attribute.Value);
            }
            foreach (var node in xaml.DescendantNodes().OfType<XText>().Where(t => Russian.IsMatch(t.Value)))
                throw new Exception("Untranslated XAML text node: " + node.Value);

            var missing = required.Where(k => !dictionary.ContainsKey(k)).ToArray();
            if (missing.Length != 0) throw new Exception("Missing English translations:\n" + string.Join("\n", missing));
            Console.WriteLine("Language coverage OK: {0} UI strings, embedded dictionary and format arguments.", required.Count);
        }
    }
}
