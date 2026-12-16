using System;
using System.Collections.Generic;
using System.IO;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Per-project file store - the files a model's workflows depend on,
    /// kept together in one managed folder with a small registry (port of
    /// lib/pymep_project_files.py).
    ///
    /// Layout (inside the model's export folder, so it follows the project):
    ///
    ///     &lt;exports&gt;/&lt;model&gt;/project_files/
    ///         project_files.json      &lt;- the registry: slot -&gt; stored filename
    ///         &lt;the stored files themselves&gt;
    ///
    /// Files are COPIED in (the original stays where it was), stored under
    /// their own filename, and addressed by SLOT - a named role the buttons
    /// look up. The original's path is remembered: RefreshSlot() re-copies
    /// it when it has changed since, so consumers (the dashboard launch)
    /// always see the file's CURRENT content. Slots defined today:
    ///
    ///     dashboard_data   the Civil 3D LandXML the Export Dashboard opens by
    ///                      default (the dashboard's own MODEL-*.json exports
    ///                      can be stored here too for safekeeping, but the
    ///                      dashboard preloads LandXML)
    ///
    /// This module is deliberately REVIT-FREE (files and JSON only), so it
    /// unit-tests as-is; the Project Files button resolves the base folder
    /// from the document and calls in.
    /// </summary>
    public static class ProjectFiles
    {
        public const string REGISTRY = "project_files.json";

        /// <summary>(slot key, label shown in the window) - extend as workflows grow</summary>
        public static readonly (string slot, string label)[] SLOTS =
        {
            ("dashboard_data", "Dashboard data (Civil 3D LandXML)"),
        };

        /// <summary>Python's AttributeError: a registry value that should be an object is something else.</summary>
        public sealed class AttributeError : Exception
        {
            public AttributeError(string message) : base(message) { }
        }

        /// <summary>Python's TypeError: a registry value that should be a file name / path is not text.</summary>
        public sealed class TypeError : Exception
        {
            public TypeError(string message) : base(message) { }
        }

        public static string SlotLabel(string slot)
        {
            foreach (var (k, lbl) in SLOTS)
                if (k == slot)
                    return lbl;
            return slot;
        }

        public static string EnsureDir(string @base)
        {
            if (!Directory.Exists(@base))
                Directory.CreateDirectory(@base);
            return @base;
        }

        private static string RegistryPath(string @base)
        {
            return Path.Combine(@base, REGISTRY);
        }

        /// <summary>
        /// The registry dict ({"slots": {slot: {"file": name, "added":
        /// iso}}}); missing/corrupt -> a fresh empty one (never raises).
        /// </summary>
        public static JObj LoadRegistry(string @base)
        {
            try
            {
                var reg = Json.Load(RegistryPath(@base)) as JObj;
                if (reg != null && reg.Get("slots") is JObj)
                    return reg;
            }
            catch (Exception) { }
            var fresh = new JObj();
            fresh["slots"] = new JObj();
            return fresh;
        }

        public static void SaveRegistry(string @base, JObj reg)
        {
            EnsureDir(@base);
            Json.Dump(reg, RegistryPath(@base), 2, true);
        }

        /// <summary>
        /// Copy <paramref name="srcPath"/> into the store and point
        /// <paramref name="slot"/> at it. Replaces the slot's previous file
        /// (the previous copy is deleted when no other slot still references
        /// it). The ORIGINAL's path is recorded so RefreshSlot can re-copy it
        /// when it changes - a re-exported LandXML reaches the dashboard
        /// without a manual re-store. Returns the stored path.
        /// </summary>
        public static string StoreFile(string @base, string slot, string srcPath)
        {
            if (!File.Exists(srcPath))
                throw new ValueError(Py.Fmt("Not a file: {}", srcPath));
            EnsureDir(@base);
            string name = Path.GetFileName(srcPath);
            string dest = Path.Combine(@base, name);
            JObj reg = LoadRegistry(@base);
            JObj slots = (JObj)reg["slots"];
            object old = Dict(slots.Get(slot, new JObj())).Get("file");
            if (AbsPath(srcPath) != AbsPath(dest))
                Copy2(srcPath, dest);
            var entry = new JObj();
            entry["file"] = name;
            entry["source"] = AbsPath(srcPath);
            entry["added"] = IsoNow();
            slots[slot] = entry;
            SaveRegistry(@base, reg);
            if (Py.Truthy(old) && !PyEq(old, name))
                DeleteIfUnreferenced(@base, reg, old);
            return dest;
        }

        /// <summary>
        /// True when the slot's recorded original exists, is a different
        /// file, and has changed since it was copied in (newer mtime or a
        /// different size). Null when there is no usable source to compare.
        /// </summary>
        private static bool? SourceIsNewer(JObj entry, string dest)
        {
            object src = entry.Get("source");
            if (!Py.Truthy(src) || !File.Exists(PathText(src)))
                return null;
            string srcPath = (string)src;
            if (AbsPath(srcPath) == AbsPath(dest))
                return false;
            FileStat s, d;
            try
            {
                s = Stat(srcPath);
                d = Stat(dest);
            }
            catch (Exception)
            {
                return null;
            }
            return s.Mtime > d.Mtime + 1.0 || s.Size != d.Size;
        }

        /// <summary>
        /// Bring the slot's stored copy up to date with the file it was
        /// stored FROM, then return (path, status). The dashboard launches
        /// through this, so an XML re-exported over the original shows its
        /// NEW content without re-storing it by hand. Status:
        ///
        /// 'empty'     - slot unset, or the stored copy is gone from disk
        /// 'fresh'     - the stored copy already matches the original
        /// 'refreshed' - the original changed -> stored copy re-copied
        /// 'no_source' - the original is unknown (stored by an older pyMEP)
        ///               or has moved/renamed - the stored copy is used as-is
        /// 'failed'    - the original changed but could not be re-copied
        ///               (locked/unreadable) - the OLD stored copy is used
        /// </summary>
        public static (string path, string status) RefreshSlot(string @base, string slot)
        {
            JObj reg = LoadRegistry(@base);
            JObj slots = (JObj)reg["slots"];
            object stored = slots.Get(slot);
            JObj entry = Dict(Py.Truthy(stored) ? stored : new JObj());
            object name = entry.Get("file");
            if (!Py.Truthy(name))
                return (null, "empty");
            string dest = JoinName(@base, name);
            if (!File.Exists(dest))
                return (null, "empty");
            bool? newer = SourceIsNewer(entry, dest);
            if (newer == null)
                return (dest, "no_source");
            if (!newer.Value)
                return (dest, "fresh");
            try
            {
                Copy2(PathText(entry["source"]), dest);
                entry["added"] = IsoNow();
                slots[slot] = entry;
                SaveRegistry(@base, reg);
                return (dest, "refreshed");
            }
            catch (Exception)
            {
                return (dest, "failed");
            }
        }

        /// <summary>
        /// The stored file's absolute path, or null (unset, or the file has
        /// gone missing on disk).
        /// </summary>
        public static string SlotFile(string @base, string slot)
        {
            JObj reg = LoadRegistry(@base);
            object name = Dict(((JObj)reg["slots"]).Get(slot, new JObj())).Get("file");
            if (!Py.Truthy(name))
                return null;
            string path = JoinName(@base, name);
            return File.Exists(path) ? path : null;
        }

        /// <summary>
        /// Unset the slot and delete its stored copy (when nothing else
        /// references it). Returns true when something was removed.
        /// </summary>
        public static bool RemoveSlot(string @base, string slot)
        {
            JObj reg = LoadRegistry(@base);
            object entry = ((JObj)reg["slots"]).Pop(slot, null);
            if (entry == null)
                return false;       // also a slot stored as JSON null: popped, but the registry is not saved (as in the Python)
            SaveRegistry(@base, reg);
            object name = Dict(entry).Get("file");
            if (Py.Truthy(name))
                DeleteIfUnreferenced(@base, reg, name);
            return true;
        }

        private static void DeleteIfUnreferenced(string @base, JObj reg, object name)
        {
            foreach (object e in ((JObj)reg["slots"]).Values)
                if (PyEq(Dict(e).Get("file"), name))
                    return;
            try
            {
                File.Delete(JoinName(@base, name));
            }
            catch (Exception) { }
        }

        /// <summary>
        /// One row per defined slot: [(slot, label, filename or null,
        /// exists_on_disk, source_is_newer), ...] - what the window shows.
        /// <c>stale</c> flags a stored copy whose original has changed
        /// since (the dashboard refreshes it automatically on launch).
        /// </summary>
        public static List<(string slot, string label, string name, bool exists, bool stale)> ListEntries(string @base)
        {
            JObj reg = LoadRegistry(@base);
            var @out = new List<(string slot, string label, string name, bool exists, bool stale)>();
            foreach (var (slot, lbl) in SLOTS)
            {
                JObj entry = Dict(((JObj)reg["slots"]).Get(slot, new JObj()));
                object name = entry.Get("file");
                string dest = Py.Truthy(name) ? JoinName(@base, name) : null;
                bool exists = Py.Truthy(name) && File.Exists(dest);
                bool stale = exists && SourceIsNewer(entry, dest) == true;
                // a name that is not text is falsy by now (anything else raised above): reported as null
                @out.Add((slot, lbl, name as string, exists, stale));
            }
            return @out;
        }

        // -----------------------------------------------------------------
        // Python behaviour the port has to spell out
        // -----------------------------------------------------------------

        /// <summary>value.get(..): the object itself, or Python's AttributeError for any other JSON value.</summary>
        private static JObj Dict(object value)
        {
            var o = value as JObj;
            if (o == null)
                throw new AttributeError(Py.Fmt("'{}' object has no attribute 'get'", TypeName(value)));
            return o;
        }

        /// <summary>
        /// os.path.join(base, name) with a file name read from the registry:
        /// ntpath.join under IronPython 2.7 fails on anything but text, each
        /// kind of value in its own way.
        /// </summary>
        private static string JoinName(string @base, object name)
        {
            if (name is string s)
                return Path.Combine(@base, s);
            if (name is JArr)
                throw new TypeError("unsupported operand type(s) for +: 'str' and 'list'");
            if (name is JObj)
                throw new KeyError("0");
            throw new TypeError(Py.Fmt("object of type '{}' has no len()", TypeName(name)));
        }

        /// <summary>A source path read from the registry: os.path.isfile / os.stat raise on anything but text.</summary>
        private static string PathText(object value)
        {
            var s = value as string;
            if (s == null)
                throw new TypeError(Py.Fmt("expected str, got {}", TypeName(value)));
            return s;
        }

        /// <summary>type(value).__name__ of a JSON value under IronPython.</summary>
        private static string TypeName(object value)
        {
            if (value == null) return "NoneType";
            if (value is bool) return "bool";
            if (value is long) return (long)value >= int.MinValue && (long)value <= int.MaxValue ? "int" : "long";
            if (value is int) return "int";
            if (value is double) return "float";
            if (value is string) return "str";
            if (value is JArr) return "list";
            if (value is JObj) return "dict";
            return value.GetType().Name;
        }

        /// <summary>a == b for two JSON values, the way Python compares them (1 == 1.0 == True; lists and dicts by content).</summary>
        private static bool PyEq(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (IsNumber(a) || IsNumber(b))
            {
                if (!IsNumber(a) || !IsNumber(b)) return false;
                if (a is double || b is double) return ToDouble(a) == ToDouble(b);
                return ToLong(a) == ToLong(b);
            }
            var sa = a as string;
            if (sa != null) return sa == (b as string);
            var la = a as JArr;
            if (la != null)
            {
                var lb = b as JArr;
                if (lb == null || la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++)
                    if (!PyEq(la[i], lb[i])) return false;
                return true;
            }
            var oa = a as JObj;
            if (oa != null)
            {
                var ob = b as JObj;
                if (ob == null || oa.Count != ob.Count) return false;
                foreach (var kv in oa)
                {
                    object v;
                    if (!ob.TryGetValue(kv.Key, out v) || !PyEq(kv.Value, v)) return false;
                }
                return true;
            }
            return Equals(a, b);
        }

        private static bool IsNumber(object o) { return o is bool || o is long || o is int || o is double; }
        private static long ToLong(object o) { return o is bool ? ((bool)o ? 1L : 0L) : Convert.ToInt64(o, Py.Inv); }
        private static double ToDouble(object o) { return o is bool ? ((bool)o ? 1.0 : 0.0) : Convert.ToDouble(o, Py.Inv); }

        /// <summary>
        /// os.path.abspath(path) on Windows: the full path (a path Windows
        /// rejects stays as it is, an empty one is the current directory).
        /// </summary>
        private static string AbsPath(string path)
        {
            if (path.Length == 0) return Directory.GetCurrentDirectory();
            try { return Path.GetFullPath(path); }
            catch (Exception) { return path; }
        }

        /// <summary>What IronPython's os.stat() reports: whole seconds and a byte count.</summary>
        private struct FileStat
        {
            public long Atime;
            public long Mtime;
            public long Size;
            public bool ReadOnly;
        }

        /// <summary>
        /// os.stat(path) as IronPython 2.7 implements it: raises when the
        /// path does not exist, and the times are WHOLE seconds since 1970
        /// (the fraction is cut off) - so "newer" is decided on full seconds.
        /// </summary>
        private static FileStat Stat(string path)
        {
            var info = new FileInfo(path);
            var st = new FileStat();
            if (Directory.Exists(path))
                st.Size = 0;
            else
            {
                if (!File.Exists(path))
                    throw new FileNotFoundException("file does not exist: " + path);
                st.Size = info.Length;
            }
            st.ReadOnly = (info.Attributes & FileAttributes.ReadOnly) != 0;
            st.Atime = Timestamp(info.LastAccessTimeUtc);
            st.Mtime = Timestamp(info.LastWriteTimeUtc);
            return st;
        }

        private const double TicksPerSecond = 10000000.0;
        private const long EpochSeconds = 62135596800L;     // 0001-01-01 -> 1970-01-01

        private static long Timestamp(DateTime utc)
        {
            return (long)((double)utc.Ticks / TicksPerSecond - (double)EpochSeconds);
        }

        private static DateTime FromTimestamp(long seconds)
        {
            return new DateTime((seconds + EpochSeconds) * 10000000L, DateTimeKind.Utc);
        }

        /// <summary>
        /// shutil.copy2(src, dst) as it runs under IronPython 2.7: refuses to
        /// copy a file onto itself, copies the bytes (the source may be open
        /// in another program), then gives the copy the source's times - cut
        /// to whole seconds, see Stat - and its read-only flag.
        /// </summary>
        private static void Copy2(string src, string dst)
        {
            if (Directory.Exists(dst))
                dst = Path.Combine(dst, Path.GetFileName(src));
            if (NormCase(AbsPath(src)) == NormCase(AbsPath(dst)))
                throw new IOException(Py.Fmt("`{}` and `{}` are the same file", src, dst));
            using (var fsrc = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var fdst = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                fsrc.CopyTo(fdst, 16 * 1024);
            FileStat st = Stat(src);
            File.SetLastAccessTimeUtc(dst, FromTimestamp(st.Atime));
            File.SetLastWriteTimeUtc(dst, FromTimestamp(st.Mtime));
            var copy = new FileInfo(dst);
            if (st.ReadOnly) copy.Attributes |= FileAttributes.ReadOnly;
            else copy.Attributes &= ~FileAttributes.ReadOnly;
        }

        /// <summary>os.path.normcase: Windows file names ignore case and the slash direction.</summary>
        private static string NormCase(string path)
        {
            if (Path.DirectorySeparatorChar != '\\') return path;
            return path.Replace('/', '\\').ToLowerInvariant();
        }

        /// <summary>
        /// datetime.datetime.now().isoformat() under IronPython 2.7: local
        /// time with millisecond precision, the fraction (six digits) left
        /// out when it is zero.
        /// </summary>
        private static string IsoNow()
        {
            DateTime now = DateTime.Now;
            string text = now.ToString("yyyy-MM-dd'T'HH:mm:ss", Py.Inv);
            int microsecond = now.Millisecond * 1000;
            if (microsecond != 0)
                text += "." + microsecond.ToString("D6", Py.Inv);
            return text;
        }
    }
}
