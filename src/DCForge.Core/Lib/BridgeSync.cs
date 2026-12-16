using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Bring a bridge in the model to a design on its posts, keeping element
    /// ids - the one path Build Bridge and Update Bridges both take, so the
    /// dimensions and tags on a bridge survive design changes as well as post
    /// moves (port of lib/pymep_bridge_sync.py).
    ///
    /// Every tracked framing member whose key is still in the design is put on
    /// its new line, re-typed, re-justified and rolled in place; members the
    /// design no longer has are deleted and new ones made. The deck floor is
    /// kept when its outline and fall are unchanged (re-typed in place if the
    /// floor type changed), moved with its hosted elements when it only slid or
    /// turned, and rebuilt only when its outline, fall or level changed - its
    /// stiffeners and railings are then made again on it; otherwise they are
    /// kept, moved onto their new lines and re-typed. The posts are set to the
    /// top chord's top of steel.
    ///
    /// This is the pure half: the result record and its report lines, the
    /// confirmation text, the design files on disk and the "newer design"
    /// status. The Revit half (resolve, sync, remove) is
    /// src/DCForge/Lib/BridgeSync.Revit.cs.
    /// </summary>
    public static partial class BridgeSync
    {
        public static readonly string[] HOSTED = { "stiffener", "railing" };

        /// <summary>
        /// What Sync returns (the Python's res dict). A key the dict starts with
        /// has its starting value here; PostSize is null until Sync sets it.
        /// </summary>
        public sealed class SyncResult
        {
            /// <summary>"recurved": members kept and put on their new lines.</summary>
            public int Recurved;
            /// <summary>"retyped"</summary>
            public int Retyped;
            /// <summary>"created"</summary>
            public int Created;
            /// <summary>"deleted"</summary>
            public int Deleted;
            /// <summary>"hosted_kept": stiffeners / railings kept.</summary>
            public int HostedKept;
            /// <summary>"ends_moved": keys of members still off their lines.</summary>
            public List<string> EndsMoved = new List<string>();
            /// <summary>"not_ours": recorded ids that point at other elements.</summary>
            public int NotOurs;
            /// <summary>"reseated": members put back on their lines.</summary>
            public int Reseated;
            /// <summary>"joins_left_off": keys of members left unjoined.</summary>
            public List<string> JoinsLeftOff = new List<string>();
            /// <summary>"into_posts": (key, depth in metres) of steel past the post faces.</summary>
            public List<(string key, double depth)> IntoPosts = new List<(string key, double depth)>();
            /// <summary>"chord_extension_typed"</summary>
            public bool ChordExtensionTyped;
            /// <summary>"steel_unchecked": members whose steel at the posts could not be read.</summary>
            public int SteelUnchecked;
            /// <summary>"chord_ext_into": how far (metres) a typed chord extension runs into the posts.</summary>
            public double ChordExtInto;
            /// <summary>"post_size": (size along x, size across, "geometry" | "parameters"); null = None.</summary>
            public (double size, double sizeT, string from)? PostSize;
            /// <summary>"hosted_made"</summary>
            public int HostedMade;
            /// <summary>"rails_made"</summary>
            public int RailsMade;
            /// <summary>"rails_hosted"</summary>
            public int RailsHosted;
            /// <summary>"failed": (member, why); the deck fails as a member keyed "deck".</summary>
            public List<(Bridge.Member m, string why)> Failed = new List<(Bridge.Member m, string why)>();
            /// <summary>"deck": what happened to the deck.</summary>
            public string Deck = "";
            /// <summary>"posts": what happened to the posts.</summary>
            public string Posts = "";
            /// <summary>"member_ids": member key -> element id.</summary>
            public Dictionary<string, long> MemberIds;
            /// <summary>"floor_id": the deck's element id; null = None.</summary>
            public long? FloorId;
            /// <summary>"members": the design's members in the model.</summary>
            public List<Bridge.Member> Members;
        }

        // =================================================================
        // the report lines
        // =================================================================

        /// <summary>The warnings of a build or update alone ("" when none).</summary>
        public static string ProblemLine(SyncResult res)
        {
            var parts = new List<string>();
            if (res.JoinsLeftOff.Count > 0)
                parts.Add(Py.Fmt("{0} member(s) left unjoined because a Revit join moved them again: {1}",
                                 res.JoinsLeftOff.Count, string.Join(", ", res.JoinsLeftOff)));
            if (res.EndsMoved.Count > 0)
                parts.Add(Py.Fmt("STILL OFF THEIR LINES - check these: {0}", string.Join(", ", res.EndsMoved)));
            if (res.IntoPosts.Count > 0 || res.ChordExtInto != 0.0)
                parts.Add(IntoText(res));
            if (res.PostSize != null && res.PostSize.Value.from != "geometry")
                parts.Add("the posts' geometry could not be read: their size came from the type's parameters " +
                          "and the steel at the posts was not checked");
            else if (res.SteelUnchecked != 0)
                parts.Add(Py.Fmt("the steel of {0} member(s) at the posts could not be read, so was not checked",
                                 res.SteelUnchecked));
            return string.Join("; ", parts);
        }

        /// <summary>The posts' size along x across the span and where it came from.</summary>
        public static string PostLine(SyncResult res)
        {
            if (res.PostSize == null)
                return "";
            var ps = res.PostSize.Value;
            return Py.Fmt("posts {0:.0f} x {1:.0f} mm ({2})",
                          ps.size * 1000.0, ps.sizeT * 1000.0,
                          ps.from == "geometry" ? "measured from their geometry" : "from the type's size parameters");
        }

        /// <summary>_into_text</summary>
        public static string IntoText(SyncResult res)
        {
            var parts = new List<string>();
            if (res.IntoPosts.Count > 0)
                parts.Add(Py.Fmt("INTO THE POSTS - steel past the post faces: {0}", string.Join(", ",
                    res.IntoPosts.Select(kd => Py.Fmt("{0} ({1:.0f} mm)", kd.key, kd.depth * 1000.0)))));
            if (res.ChordExtInto != 0.0)
                parts.Add(Py.Fmt("the chord extension is typed (the 'ext' value on the elevation), running the chords " +
                                 "{0:.0f} mm into the posts: blank it to stop them at the post faces",
                                 res.ChordExtInto * 1000.0));
            else if (res.IntoPosts.Count > 0 && res.ChordExtensionTyped)
                parts.Add("the chord extension is typed (the 'ext' value on the elevation): blank it to stop " +
                          "the chords at the post faces");
            return string.Join(" - ", parts);
        }

        /// <summary>One line for a report.</summary>
        public static string SummaryLine(SyncResult res)
        {
            string line = Py.Fmt("{0} kept and re-aligned ({1} re-typed), {2} added, {3} removed; {4}; " +
                                 "{5} stiffener(s)/railing(s) kept, {6} made",
                                 res.Recurved, res.Retyped, res.Created, res.Deleted, res.Deck,
                                 res.HostedKept, res.HostedMade);
            if (res.NotOurs != 0)
                line += Py.Fmt("; {0} recorded id(s) pointed at elements that are not this bridge's (not marked with " +
                               "its name) - left alone, those members made new", res.NotOurs);
            if (res.Reseated != 0)
                line += Py.Fmt("; {0} member(s) Revit had pulled off their lines put back", res.Reseated);
            if (res.JoinsLeftOff.Count > 0)
                line += Py.Fmt("; {0} member(s) left unjoined because a Revit join moved them again: {1}",
                               res.JoinsLeftOff.Count, string.Join(", ", res.JoinsLeftOff));
            if (res.EndsMoved.Count > 0)
                line += Py.Fmt("; STILL OFF THEIR LINES - check these: {0}", string.Join(", ", res.EndsMoved));
            if (res.IntoPosts.Count > 0 || res.ChordExtInto != 0.0)
                line += "; " + IntoText(res);
            if (PostLine(res).Length > 0)
                line += "; " + PostLine(res);
            if (res.PostSize != null && res.PostSize.Value.from != "geometry")
                line += " - the steel at the posts was not checked";
            else if (res.SteelUnchecked != 0)
                line += Py.Fmt("; the steel of {0} member(s) at the posts could not be read", res.SteelUnchecked);
            return line;
        }

        // =================================================================
        // deleting / forgetting: the confirmation
        // =================================================================

        /// <summary>
        /// What deleting (or forgetting) the named bridges will do, for the
        /// confirmation. bridgeElements(rec, name, others) is
        /// BridgeRevit.BridgeElements against the model.
        /// </summary>
        public static string RemovalText(JObj registry, IEnumerable<string> names, bool deleteElements,
                                         Func<JObj, string, List<object>, (List<long> ours, int gone, List<long> other)> bridgeElements)
        {
            var lines = new List<string>();
            JObj bridges = Bridges(registry);
            foreach (string name in names)
            {
                JObj rec = bridges.Get(name) as JObj;
                if (rec == null)
                    continue;
                var others = new List<object>();
                foreach (string n in bridges.Keys)
                {
                    if (n != name) others.Add(n);
                }
                var be = bridgeElements(rec, name, others);
                string line;
                if (deleteElements)
                {
                    line = Py.Fmt("{0}: {1} element(s) deleted", name, be.ours.Count);
                    if (be.gone != 0)
                        line += Py.Fmt(" ({0} already gone)", be.gone);
                    if (be.other.Count > 0)
                        line += Py.Fmt("; {0} left alone - not marked '{1}' in Comments", be.other.Count, name);
                }
                else
                {
                    line = Py.Fmt("{0}: no longer tracked; its {1} element(s) stay in the model", name,
                                  be.ours.Count + be.other.Count);
                }
                lines.Add(line);
            }
            string tail;
            if (deleteElements)
                tail = "The posts are not touched. One undo step per bridge - but undo brings the elements " +
                       "back without the tracking: build the bridge again (or use Forget instead) if unsure.";
            else
                tail = "Nothing in the model changes. Its posts are free for a new bridge, and Update " +
                       "Bridges no longer moves it.";
            return string.Join("\n", lines) + "\n\n" + tail;
        }

        /// <summary>
        /// The note Remove gives a deleted bridge: how many elements went, how
        /// many were already gone and which recorded ids were left alone.
        /// </summary>
        public static string DeletedNote(string name, int deleted, int gone, IList<long> kept)
        {
            string note = Py.Fmt("{0} element(s) deleted", deleted);
            if (gone != 0)
                note += Py.Fmt(", {0} were already gone", gone);
            if (kept.Count > 0)
            {
                string shown = string.Join(", ", kept.Take(8).Select(i => Py.Fmt("{0}", i)));
                note += Py.Fmt("; {0} left alone - not marked '{1}' in Comments ({2}{3})",
                               kept.Count, name, shown, kept.Count > 8 ? ", ..." : "");
            }
            return note + "; the posts are untouched";
        }

        // =================================================================
        // the design files on disk
        // =================================================================

        /// <summary>
        /// [(path, mtime, parsed design file)] for every readable bridge_*.json
        /// in folders.
        /// </summary>
        public static List<(string path, double mtime, JObj parsed)> DesignCandidates(IEnumerable<string> folders)
        {
            var output = new List<(string path, double mtime, JObj parsed)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string folder in folders)
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                    continue;
                foreach (string p in Glob(folder, "bridge_*.json"))
                {
                    string key = NormCase(Path.GetFullPath(p));
                    if (seen.Contains(key))
                        continue;
                    seen.Add(key);
                    try
                    {
                        JObj parsed = Bridge.ParseDesignFile(ReadText(p));
                        output.Add((p, GetMtime(p), parsed));
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            return output;
        }

        /// <summary>
        /// Where design files are looked for: Downloads and the folders of the
        /// design files the bridges were last built from.
        /// </summary>
        public static List<string> DesignFolders(JObj registry)
        {
            var folders = new List<string>();
            try
            {
                folders.Add(Config.GetDownloadsFolder());
            }
            catch (Exception)
            {
            }
            foreach (var kv in Bridges(registry))
            {
                var rec = kv.Value as JObj;
                object p = rec != null ? rec.Get("design_file") : null;
                if (Py.Truthy(p))
                    folders.Add(Dirname(Py.Fmt("{0}", p)));
            }
            return folders;
        }

        /// <summary>
        /// The Bridges dialog rows (BridgeRevit.BridgeRows), the status also
        /// saying when a newer design has been saved for a bridge than the one
        /// built. The rows are changed in place and returned.
        /// </summary>
        public static List<BridgeRevit.BridgeRow> BridgeRows(List<BridgeRevit.BridgeRow> rows, JObj registry,
                                                             IList<(string path, double mtime, JObj parsed)> candidates)
        {
            JObj bridges = Bridges(registry);
            foreach (BridgeRevit.BridgeRow r in rows)
            {
                JObj rec = bridges.Get(r.Name) as JObj ?? new JObj();
                if (NewerDesign(rec, candidates) != null)
                    r.Status = r.Status == "unchanged" ? "newer design saved" : r.Status + ", newer design saved";
            }
            return rows;
        }

        /// <summary>
        /// The design file saved for this bridge since it was last built or
        /// updated, when it differs from the built design: (path, mtime, parsed)
        /// or null.
        /// </summary>
        public static (string path, double mtime, JObj parsed)? NewerDesign(
            JObj rec, IEnumerable<(string path, double mtime, JObj parsed)> candidates)
        {
            object mt = rec.Get("design_mtime");
            object src = rec.Get("source", new JObj());
            var pick = Bridge.PickDesignFile(candidates, src as JObj,
                                             Py.Float(Py.Truthy(mt) ? mt : 0.0));
            if (pick == null)
                return null;
            object built = rec.Get("design");
            if (!Bridge.DesignDiffers(pick.Value.parsed["design"] as JObj, Py.Truthy(built) ? built as JObj : new JObj()))
                return null;
            return pick;
        }

        // =================================================================
        // small Python helpers
        // =================================================================

        /// <summary>registry.get("bridges", {})</summary>
        private static JObj Bridges(JObj registry)
        {
            return registry.Get("bridges", new JObj()) as JObj ?? new JObj();
        }

        /// <summary>
        /// io.open(p, "r", encoding="utf-8").read() as IronPython 2.7 does it:
        /// strict UTF-8 (bytes that are not UTF-8 raise), a byte-order mark at
        /// the very start dropped (one later in the text stays), newlines read
        /// as "\n".
        /// </summary>
        public static string ReadText(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            int skip = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            string text = new UTF8Encoding(false, true).GetString(raw, skip, raw.Length - skip);
            return text.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        /// <summary>
        /// os.path.getmtime(path) as IronPython 2.7.12 gives it: WHOLE seconds
        /// since the epoch (its stat truncates the file time to an int), so a
        /// recorded design_mtime is written as an integer and compares as pyMEP's.
        /// </summary>
        public static double GetMtime(string path)
        {
            DateTime t;
            if (File.Exists(path))
                t = File.GetLastWriteTimeUtc(path);
            else if (Directory.Exists(path))
                t = Directory.GetLastWriteTimeUtc(path);
            else
                throw new IOException(Py.Fmt("[Errno 2] No such file or directory: '{0}'", path));
            return Math.Truncate((t - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
        }

        /// <summary>time.time(): seconds since the epoch, now.</summary>
        public static double TimeNow()
        {
            return (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        /// <summary>glob.glob(os.path.join(folder, pattern)) for a plain file pattern.</summary>
        public static List<string> Glob(string folder, string pattern)
        {
            try
            {
                return Directory.GetFiles(folder, pattern).ToList();
            }
            catch (Exception)
            {
                return new List<string>();
            }
        }

        /// <summary>os.path.normcase: lower case with backslashes on Windows, unchanged elsewhere.</summary>
        private static string NormCase(string p)
        {
            if (Path.DirectorySeparatorChar != '\\')
                return p;
            return p.Replace('/', '\\').ToLowerInvariant();
        }

        /// <summary>os.path.dirname (ntpath on Windows, posixpath elsewhere).</summary>
        public static string Dirname(string p)
        {
            bool nt = Path.DirectorySeparatorChar == '\\';
            Func<char, bool> sep = c => c == '/' || (nt && c == '\\');
            string drive = "";
            if (nt && p.Length >= 2 && p[1] == ':')
            {
                drive = p.Substring(0, 2);
                p = p.Substring(2);
            }
            else if (nt && p.Length > 2 && sep(p[0]) && sep(p[1]) && !sep(p[2]))
            {
                // a UNC drive: \\server\share
                int a = 2;
                while (a < p.Length && !sep(p[a])) a++;
                int b = a + 1;
                if (a < p.Length && !(b < p.Length && sep(p[b])))
                {
                    while (b < p.Length && !sep(p[b])) b++;
                    drive = p.Substring(0, b);
                    p = p.Substring(b);
                }
            }
            int i = p.Length;
            while (i > 0 && !sep(p[i - 1]))
                i--;
            string head = p.Substring(0, i);
            string trimmed = head;
            while (trimmed.Length > 0 && sep(trimmed[trimmed.Length - 1]))
                trimmed = trimmed.Substring(0, trimmed.Length - 1);
            if (trimmed.Length > 0)
                head = trimmed;
            return drive + head;
        }

        /// <summary>os.path.basename</summary>
        public static string Basename(string p)
        {
            bool nt = Path.DirectorySeparatorChar == '\\';
            int i = p.Length;
            while (i > 0 && !(p[i - 1] == '/' || (nt && (p[i - 1] == '\\' || (i == 2 && p[1] == ':')))))
                i--;
            return p.Substring(i);
        }

        /// <summary>int(v) of a stored id: whole numbers as they are, floats truncated, text parsed.</summary>
        public static long PyInt(object v)
        {
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is bool) return (bool)v ? 1L : 0L;
            if (v is double) return (long)Math.Truncate((double)v);
            var s = v as string;
            if (s != null)
            {
                return Py.Long(s);
            }
            throw new InvalidCastException("int() argument must be a string or a number, not '" +
                                           (v == null ? "NoneType" : v.GetType().Name) + "'");
        }
    }
}
