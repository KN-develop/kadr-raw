using System;

namespace RawDesk
{
    internal static class CameraModel
    {
        internal const string Tested = "X-T30 II";

        static string Name(string value)
        {
            string name = (value ?? "").Trim(' ', '\0');
            const string brand = "FUJIFILM";
            if (name.StartsWith(brand, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(brand.Length).TrimStart();
            return name;
        }

        internal static string Key(string value)
        {
            return Name(value).Replace(" ", "").Replace("-", "").ToUpperInvariant();
        }

        internal static bool Matches(string first, string second)
        {
            string key = Key(first);
            return key.Length != 0 && key == Key(second);
        }

        internal static bool IsTested(string model) { return Matches(model, Tested); }

        // WPD may supply a generic driver description or a user-defined friendly
        // name. A missing model must never grant the tested camera's privileges.
        internal static string FromWindows(string description, string friendly)
        {
            foreach (string value in new[] { description, friendly })
            {
                string name = Name(value);
                if (name.Length == 0 || name.Length > 32 || !char.IsLetter(name[0])) continue;
                bool number = false, valid = true;
                foreach (char c in name)
                {
                    if (char.IsDigit(c)) number = true;
                    if (!char.IsLetterOrDigit(c) && c != ' ' && c != '-') valid = false;
                }
                if (number && valid) return IsTested(name) ? Tested : name;
            }
            return "";
        }
    }
}
