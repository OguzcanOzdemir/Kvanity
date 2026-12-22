using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Kvanity
{
    internal static class SaveFiles
    {
        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        public static string Downloads()
        {
            try
            {
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out IntPtr p) == 0)
                {
                    string s = Marshal.PtrToStringUni(p);
                    Marshal.FreeCoTaskMem(p);
                    return s;
                }
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        /// <summary>
        /// The name comes from the other PC, so it is reduced to a plain file name: no folders,
        /// no invisible or direction-changing characters, no reserved device names.
        /// </summary>
        public static string SafeName(string name)
        {
            const string fallback = "received_file.bin";
            name = (name ?? "").Replace('\\', '/').Split('/').Last();
            var bad = Path.GetInvalidFileNameChars().Concat("<>:\"|?*").ToArray();
            name = new string(name.Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format).Select(c => bad.Contains(c) || char.IsControl(c) ? '_' : c).ToArray());
            name = name.Trim().TrimEnd('.', ' ');
            if (name.Length == 0) return fallback;
            string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
            bool device = stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                          stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]);
            return device ? "_" + name : name;
        }

        public static string NameFor(ReceivedItem it) => it.IsFile ? SafeName(it.Name) : "Received text " + it.Time.ToString("yyyy-MM-dd HH.mm.ss") + ".txt";

        /// <summary>Never overwrites: adds (1), (2) and so on.</summary>
        public static string WriteNew(string dir, string name, byte[] data)
        {
            Directory.CreateDirectory(dir);
            string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
            for (int i = 0; ; i++)
            {
                string path = Path.Combine(dir, i == 0 ? name : $"{stem} ({i}){ext}");
                if (File.Exists(path)) continue;
                using (var f = new FileStream(path, FileMode.CreateNew)) f.Write(data, 0, data.Length);
                return path;
            }
        }
    }
}
