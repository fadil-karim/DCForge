using System;
using System.Collections.Generic;
using System.IO;

namespace DCAccelerate.Loader
{
    /// <summary>
    /// Finds the DCAccelerate build a Revit session should run. Plain file-system
    /// logic with no Revit types, so the unit tests compile this very file.
    ///
    ///   %APPDATA%\DCAccelerate\current.txt
    ///       the NAME of the active version folder
    ///   %APPDATA%\DCAccelerate\versions\&lt;folder&gt;\bin\R&lt;year&gt;\DCAccelerate.&lt;version&gt;.dll
    ///       the build for one Revit year in that folder
    ///
    /// The setup and Install Update write current.txt (Updater.SetCurrent).
    /// Without a usable pointer the newest version that has a build for the
    /// running Revit is taken, so a damaged pointer never keeps DCAccelerate out;
    /// and the other installed versions stand by in case the first one
    /// cannot start.
    /// </summary>
    internal static class Locator
    {
        /// <summary>The add-in's application class - the one name every DCAccelerate build must keep.</summary>
        public const string AppClass = "DCAccelerate.Framework.App";
        public const string ProductFolder = "DCAccelerate";
        public const string PointerName = "current.txt";
        public const string AssemblyPrefix = "DCAccelerate.";
        public const string AssemblyPattern = AssemblyPrefix + "*.dll";

        /// <summary>%APPDATA%\DCAccelerate.</summary>
        public static string DefaultRoot()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ProductFolder);
        }

        /// <summary>
        /// The add-in DLL to start in Revit <paramref name="year"/>, or null
        /// when nothing installed under <paramref name="root"/> has one.
        /// </summary>
        public static string FindBuild(string root, string year)
        {
            List<string> all = Candidates(root, year);
            return all.Count > 0 ? all[0] : null;
        }

        /// <summary>
        /// Every installed build for Revit <paramref name="year"/>, in the
        /// order to try them: the version current.txt names first, then the
        /// others from the newest down. The loader starts the first one that
        /// comes up, so a release that cannot start falls back to the
        /// version before it instead of leaving Revit without DCAccelerate.
        /// </summary>
        public static List<string> Candidates(string root, string year)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(year)) return found;
            string versions = Path.Combine(root, "versions");
            if (!Directory.Exists(versions)) return found;

            string named = ReadPointer(root);
            string first = named != null ? BuildIn(Path.Combine(versions, named), year) : null;
            if (first != null) found.Add(first);

            var rest = new List<KeyValuePair<string, string>>();        // (folder, dll)
            string[] dirs;
            try { dirs = Directory.GetDirectories(versions); }
            catch (Exception) { return found; }
            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                if (!IsFolderName(name)) continue;                      // ".__" work folders and the like
                string dll = BuildIn(dir, year);
                if (dll == null) continue;
                if (first != null && string.Equals(dll, first, StringComparison.OrdinalIgnoreCase)) continue;
                rest.Add(new KeyValuePair<string, string>(dir, dll));
            }
            rest.Sort((a, b) =>
            {
                int order = Compare(VersionKey(Path.GetFileName(b.Key)), VersionKey(Path.GetFileName(a.Key)));
                if (order != 0) return order;
                order = WriteTime(b.Key).CompareTo(WriteTime(a.Key));
                return order != 0 ? order : string.CompareOrdinal(b.Key, a.Key);
            });
            foreach (KeyValuePair<string, string> pair in rest) found.Add(pair.Value);
            return found;
        }

        private static DateTime WriteTime(string dir)
        {
            try { return Directory.GetLastWriteTimeUtc(dir); }
            catch (Exception) { return DateTime.MinValue; }
        }

        /// <summary>The version folder a build's DLL sits in ("v1.2" for ...\versions\v1.2\bin\R2024\DCAccelerate.1.2.dll).</summary>
        public static string FolderOf(string dll)
        {
            try { return Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(dll)))); }
            catch (Exception) { return ""; }
        }

        /// <summary>The folder name in current.txt, or null when there is none worth following.</summary>
        public static string ReadPointer(string root)
        {
            try
            {
                string path = Path.Combine(root, PointerName);
                if (!File.Exists(path)) return null;
                string text = File.ReadAllText(path);
                int end = text.IndexOf('\n');
                string name = (end >= 0 ? text.Substring(0, end) : text).Trim().TrimStart((char)0xFEFF).Trim();
                return IsFolderName(name) ? name : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>A plain folder name - nothing that could step outside the versions folder.</summary>
        public static bool IsFolderName(string name)
        {
            if (string.IsNullOrEmpty(name) || name[0] == '.' || name.Length > 200) return false;
            foreach (char ch in name)
                if (ch < ' ' || "\\/:*?\"<>|".IndexOf(ch) >= 0) return false;
            return true;
        }

        /// <summary>
        /// The add-in DLL of one version folder for one Revit year, or null.
        /// The add-in is DCAccelerate.&lt;version&gt;.dll - the name goes on with a
        /// digit. Anything else a build ships beside it (DCAccelerate.Something.dll)
        /// is not the loader's to start.
        /// </summary>
        public static string BuildIn(string versionDir, string year)
        {
            try
            {
                string dir = Path.Combine(versionDir, "bin", "R" + year);
                if (!Directory.Exists(dir)) return null;
                string[] files = Directory.GetFiles(dir, AssemblyPattern);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                string best = null;
                int[] bestKey = null;
                foreach (string file in files)
                {
                    string name = Path.GetFileName(file);
                    if (!name.StartsWith(AssemblyPrefix, StringComparison.OrdinalIgnoreCase) ||
                        !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                    string version = name.Substring(AssemblyPrefix.Length, name.Length - AssemblyPrefix.Length - 4);
                    if (version.Length == 0 || version[0] < '0' || version[0] > '9') continue;
                    int[] key = VersionKey(version);
                    if (best == null || Compare(key, bestKey) >= 0)
                    {
                        best = file;
                        bestKey = key;
                    }
                }
                return best;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The leading version of a folder name as numbers: "v1.10" and
        /// "v1.10_20261216_101500" give [1, 10]; a name that starts with no
        /// number gives an empty key, which sorts below every version.
        /// </summary>
        public static int[] VersionKey(string name)
        {
            var parts = new List<int>();
            if (string.IsNullOrEmpty(name)) return parts.ToArray();
            int i = (name[0] == 'v' || name[0] == 'V') ? 1 : 0;
            while (i < name.Length)
            {
                int start = i;
                long value = 0;
                while (i < name.Length && name[i] >= '0' && name[i] <= '9' && value < 100000000)
                {
                    value = value * 10 + (name[i] - '0');
                    i++;
                }
                if (i == start) break;
                parts.Add((int)value);
                if (i < name.Length && name[i] == '.' && i + 1 < name.Length && name[i + 1] >= '0' && name[i + 1] <= '9') i++;
                else break;
            }
            return parts.ToArray();
        }

        /// <summary>Number by number, then the longer key: [1, 2] &lt; [1, 2, 0] &lt; [1, 10].</summary>
        public static int Compare(int[] a, int[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
                if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            return a.Length.CompareTo(b.Length);
        }
    }
}
