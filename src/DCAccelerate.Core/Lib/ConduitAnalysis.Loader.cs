using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    public static partial class ConduitAnalysis
    {
        /// <summary>Port of conduit_analysis/loader.py: scan the export folder for pipe/fitting CSV sets.</summary>
        public static class Loader
        {
            /// <summary>An entry of find_export_sets: timestamp, label, pipes, fittings (null = None), n_pipes, n_fittings.</summary>
            public sealed class ExportSet
            {
                public string Timestamp;
                public string Label;
                public string Pipes;
                public string Fittings;
                public int NPipes;
                public int NFittings;
            }

            private static readonly Regex PipeRe = new Regex(@"pipes_(\d{8}_\d{6})\.csv$");
            private static readonly Regex FitRe = new Regex(@"fittings_(\d{8}_\d{6})\.csv$");

            /// <summary>
            /// find_export_sets(export_folder): every pipe/fitting CSV pair (or lone
            /// half) in the folder, newest timestamp first. Paths are
            /// os.path.join(export_folder, name), as glob returned them; a relative
            /// folder is looked up from the process's working directory, like Python.
            /// </summary>
            public static List<ExportSet> FindExportSets(string exportFolder)
            {
                List<string> pipeFiles = Glob(PathJoin(exportFolder, "pipes_*.csv"));
                List<string> fittingFiles = Glob(PathJoin(exportFolder, "fittings_*.csv"));

                var pipeTs = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string f in pipeFiles)
                {
                    Match m = PipeRe.Match(f);
                    if (m.Success) pipeTs[m.Groups[1].Value] = f;
                }
                var fitTs = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string f in fittingFiles)
                {
                    Match m = FitRe.Match(f);
                    if (m.Success) fitTs[m.Groups[1].Value] = f;
                }

                var sets = new List<ExportSet>();
                var all = new List<string>(new HashSet<string>(pipeTs.Keys.Concat(fitTs.Keys), StringComparer.Ordinal));
                all.Sort(StringComparer.Ordinal);
                all.Reverse();                                   // sorted(..., reverse=True): the keys are distinct
                foreach (string ts in all)
                {
                    // 20260417_095106 -> 2026-04-17 09:51:06
                    string label = Num.Fmt("{}-{}-{} {}:{}:{}", Py.Slice(ts, 0, 4), Py.Slice(ts, 4, 6), Py.Slice(ts, 6, 8),
                                           Py.Slice(ts, 9, 11), Py.Slice(ts, 11, 13), Py.Slice(ts, 13, 15));
                    var entry = new ExportSet
                    {
                        Timestamp = ts,
                        Label = label,
                        Pipes = Py.Get(pipeTs, ts),
                        Fittings = Py.Get(fitTs, ts),
                    };
                    entry.NPipes = (!string.IsNullOrEmpty(entry.Pipes) && Exists(entry.Pipes)) ? CountLines(entry.Pipes) - 1 : 0;
                    entry.NFittings = (!string.IsNullOrEmpty(entry.Fittings) && Exists(entry.Fittings)) ? CountLines(entry.Fittings) - 1 : 0;
                    sets.Add(entry);
                }
                return sets;
            }

            /// <summary>format_dropdown_options(sets): {display label: timestamp}, e.g. "2026-04-17 09:51:06 (12 pipes, 4 fittings)".</summary>
            public static Dictionary<string, string> FormatDropdownOptions(IEnumerable<ExportSet> sets)
            {
                var options = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (ExportSet s in sets)
                {
                    var parts = new List<string>();
                    if (s.NPipes != 0) parts.Add(Num.Fmt("{} pipes", s.NPipes));
                    if (s.NFittings != 0) parts.Add(Num.Fmt("{} fittings", s.NFittings));
                    string detail = parts.Count > 0 ? string.Join(", ", parts) : "empty";
                    string key = Num.Fmt("{} ({})", s.Label, detail);
                    options[key] = s.Timestamp;
                }
                return options;
            }

            // -------------------------------------------------------------
            // os.path / glob of CPython 3, as far as this module uses them
            // -------------------------------------------------------------

            private static bool Windows { get { return Path.DirectorySeparatorChar == '\\'; } }

            private static bool IsSep(char c)
            {
                return c == '/' || (Windows && c == '\\');
            }

            /// <summary>os.path.exists(path).</summary>
            private static bool Exists(string path)
            {
                return File.Exists(path) || Directory.Exists(path);
            }

            /// <summary>sum(1 for _ in open(path)): the lines of a text file, universal newlines.</summary>
            private static int CountLines(string path)
            {
                string text = Parser.ReadText(path);
                if (text.Length == 0) return 0;
                int n = 0;
                foreach (char c in text) if (c == '\n') n++;
                if (text[text.Length - 1] != '\n') n++;
                return n;
            }

            /// <summary>The drive part of os.path.splitdrive ("" on POSIX; "C:" or "\\server\share" on Windows).</summary>
            private static string Drive(string p)
            {
                if (!Windows || p.Length < 2) return "";
                if (p[1] == ':') return p.Substring(0, 2);
                if (IsSep(p[0]) && IsSep(p[1]) && (p.Length < 3 || !IsSep(p[2])))
                {
                    // UNC: \\server\share
                    int i = 2;
                    while (i < p.Length && !IsSep(p[i])) i++;
                    if (i >= p.Length) return p;
                    int j = i + 1;
                    while (j < p.Length && !IsSep(p[j])) j++;
                    return p.Substring(0, j);
                }
                return "";
            }

            /// <summary>os.path.join(a, b) for a plain name b.</summary>
            internal static string PathJoin(string a, string b)
            {
                if (b.Length > 0 && IsSep(b[0])) return Windows ? Drive(a) + b : b;
                if (a.Length == 0) return b;
                if (IsSep(a[a.Length - 1])) return a + b;
                if (Windows && Drive(a) == a && a.Length == 2) return a + b;   // "C:" + "x" -> "C:x"
                return a + Path.DirectorySeparatorChar + b;
            }

            /// <summary>os.path.split(p).</summary>
            private static void PathSplit(string p, out string head, out string tail)
            {
                string d = Drive(p);
                string rest = p.Substring(d.Length);
                int i = rest.Length;
                while (i > 0 && !IsSep(rest[i - 1])) i--;
                head = rest.Substring(0, i);
                tail = rest.Substring(i);
                string stripped = head.TrimEnd('/', Windows ? '\\' : '/');
                if (stripped.Length > 0) head = stripped;
                head = d + head;
            }

            private static bool HasMagic(string s)
            {
                return s.IndexOfAny(new[] { '*', '?', '[' }) >= 0;
            }

            /// <summary>
            /// glob.glob(pattern) without recursion: magic characters (* ? [...]) in
            /// any path component are matched against the directory listings
            /// (fnmatch; case-insensitive on Windows), names starting with "." only
            /// by a pattern that starts with ".".
            /// </summary>
            internal static List<string> Glob(string pattern, bool dironly = false)
            {
                var res = new List<string>();
                string dirname, basename;
                PathSplit(pattern, out dirname, out basename);
                if (!HasMagic(pattern))
                {
                    if (basename.Length > 0 ? Exists(pattern) : Directory.Exists(dirname)) res.Add(pattern);
                    return res;
                }
                if (dirname.Length == 0)
                {
                    if (HasMagic(basename)) res.AddRange(Glob1("", basename, dironly));
                    else res.AddRange(Glob0("", basename));
                    return res;
                }
                List<string> dirs;
                if (dirname != pattern && HasMagic(dirname)) dirs = Glob(dirname, true);
                else dirs = new List<string> { dirname };
                foreach (string d in dirs)
                {
                    List<string> names = HasMagic(basename) ? Glob1(d, basename, dironly) : Glob0(d, basename);
                    foreach (string name in names) res.Add(PathJoin(d, name));
                }
                return res;
            }

            private static List<string> Glob0(string dirname, string basename)
            {
                var res = new List<string>();
                if (basename.Length > 0)
                {
                    if (Exists(PathJoin(dirname, basename))) res.Add(basename);
                }
                else if (Directory.Exists(dirname.Length > 0 ? dirname : ".")) res.Add(basename);
                return res;
            }

            private static List<string> Glob1(string dirname, string pattern, bool dironly)
            {
                var res = new List<string>();
                string dir = dirname.Length > 0 ? dirname : ".";
                IEnumerable<string> entries;
                try
                {
                    if (!Directory.Exists(dir)) return res;
                    entries = dironly ? Directory.EnumerateDirectories(dir) : Directory.EnumerateFileSystemEntries(dir);
                    entries = entries.ToList();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return res;                                  // _listdir swallows OSError
                }
                Regex rx = FnmatchRegex(pattern);
                bool hiddenOk = pattern.Length > 0 && pattern[0] == '.';
                foreach (string full in entries)
                {
                    string name = Path.GetFileName(full);
                    if (!hiddenOk && name.Length > 0 && name[0] == '.') continue;
                    if (rx.IsMatch(Windows ? name.ToLowerInvariant() : name)) res.Add(name);
                }
                return res;
            }

            /// <summary>fnmatch.translate(pattern) (after os.path.normcase), anchored at both ends.</summary>
            private static Regex FnmatchRegex(string pat)
            {
                if (Windows) pat = pat.ToLowerInvariant().Replace('/', '\\');
                var sb = new StringBuilder("^(?s:");
                int i = 0, n = pat.Length;
                while (i < n)
                {
                    char c = pat[i++];
                    if (c == '*')
                    {
                        while (i < n && pat[i] == '*') i++;
                        sb.Append(".*");
                    }
                    else if (c == '?') sb.Append('.');
                    else if (c == '[')
                    {
                        int j = i;
                        if (j < n && pat[j] == '!') j++;
                        if (j < n && pat[j] == ']') j++;
                        while (j < n && pat[j] != ']') j++;
                        if (j >= n) { sb.Append("\\["); continue; }
                        string stuff = pat.Substring(i, j - i);
                        i = j + 1;
                        if (stuff.Length == 0) { sb.Append("(?!)"); continue; }       // [] matches nothing
                        if (stuff == "!") { sb.Append('.'); continue; }               // [!] matches any character
                        bool neg = stuff[0] == '!';
                        if (neg) stuff = stuff.Substring(1);
                        var cls = new StringBuilder();
                        for (int k = 0; k < stuff.Length; k++)
                        {
                            char ch = stuff[k];
                            if (k + 2 < stuff.Length && stuff[k + 1] == '-')
                            {
                                char hi = stuff[k + 2];
                                if (hi >= ch) cls.Append(EscClass(ch)).Append('-').Append(EscClass(hi));
                                k += 2;
                                continue;
                            }
                            cls.Append(EscClass(ch));
                        }
                        if (cls.Length == 0) { sb.Append(neg ? "." : "(?!)"); continue; }
                        sb.Append('[').Append(neg ? "^" : "").Append(cls).Append(']');
                    }
                    else sb.Append(Regex.Escape(c.ToString()));
                }
                sb.Append(")\\z");
                return new Regex(sb.ToString(), RegexOptions.CultureInvariant);
            }

            private static string EscClass(char c)
            {
                return (c == '\\' || c == ']' || c == '[' || c == '^' || c == '-') ? "\\" + c : c.ToString();
            }
        }
    }
}
