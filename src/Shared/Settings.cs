using System;
using System.Collections.Generic;
using System.IO;

namespace Kvanity
{
    /// <summary>Small key=value store in %AppData%\Kvanity. Losing it is harmless, so errors are ignored.</summary>
    internal static class Settings
    {
        private static readonly Dictionary<string, string> Values = new Dictionary<string, string>();
        private static string _path;

        public static void Load(string appName)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kvanity");
                _path = Path.Combine(dir, appName + ".ini");
                if (!File.Exists(_path)) return;
                foreach (var line in File.ReadAllLines(_path))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) Values[line.Substring(0, eq)] = line.Substring(eq + 1);
                }
            }
            catch { }
        }

        public static string Get(string key, string fallback = "") => Values.TryGetValue(key, out var v) ? v : fallback;

        public static int GetInt(string key, int fallback, int min, int max) =>
            int.TryParse(Get(key), out int v) && v >= min && v <= max ? v : fallback;

        public static void Set(string key, object value)
        {
            string v = (value?.ToString() ?? "").Replace("\r", " ").Replace("\n", " ");
            if (Get(key, null) == v) return;
            Values[key] = v;
            if (_path == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                var lines = new List<string>();
                foreach (var kv in Values) lines.Add(kv.Key + "=" + kv.Value);
                File.WriteAllLines(_path, lines);
            }
            catch { }
        }
    }
}
