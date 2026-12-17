using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Cut a Toposolid upward using the bottom outlines of selected MEP
    /// elements (port of lib/pymep_topo_cut.py). This half is pure - the
    /// result container, the numbers and the template search; the Revit
    /// half lives in src/DCAccelerate/Lib/TopoCut.Revit.cs.
    ///
    /// Entry point:
    ///     CutToposolidFromElements(doc, elementIds, toposolid, topClearanceMm, log) -> CutResult
    ///
    /// Approach (deliberately chosen for reliability against Revit's flaky
    /// native Toposolid cutting - see the module notes at the bottom of the
    /// Revit half):
    ///
    ///   1. For each selected element, collect its solid geometry and find
    ///      the lowest point (min Z over all solid vertices).
    ///   2. Project the solid straight down onto a horizontal plane at that
    ///      min Z using ExtrusionAnalyzer - this returns the *true bottom
    ///      outline* (the plan silhouette / shadow boundary) as a Face, for
    ///      any cross-section (round conduit, sloped runs, boxy equipment)
    ///      without us having to find a flat bottom face that may not exist.
    ///   3. Build ONE in-memory generic-model void family whose void
    ///      extrusion is that outline, extruded from the element's min Z up
    ///      to just above the top of the Toposolid (so the cut fully clears
    ///      the solid). The family's "Cut with Voids When Loaded" flag is
    ///      set so the void is *unattached* and therefore usable by
    ///      InstanceVoidCutUtils.
    ///   4. Load the family, place an instance at the origin (the void
    ///      carries its own world coordinates), and call
    ///         InstanceVoidCutUtils.AddInstanceVoidCut(doc, toposolid, instance)
    ///      gating on InstanceVoidCutUtils.CanBeCutWithVoid(toposolid) first.
    ///
    /// One void family *type* is generated per element (each has a unique
    /// outline and height), all under a single family document that is
    /// reloaded per type. The instances are left in the model joined to the
    /// Toposolid as the cutters - deleting them would remove the cut, so
    /// they are kept (and tagged via a shared comment so a future "uncut"
    /// button can find and remove them).
    ///
    /// No 45 deg batter here - the cut is a straight vertical prism. The
    /// slope is a later step.
    /// </summary>
    public static partial class TopoCut
    {
        // Comment stamped on every cutter instance so they can be found / removed later.
        public const string CUTTER_MARK = "pyMEP_TopoCut";

        // -----------------------------------------------------------------
        // Small result container
        // -----------------------------------------------------------------

        /// <summary>
        /// What a cut run did. <typeparamref name="TId"/> is the element id
        /// type: the add-in works with TopoCut.CutResult, which is this
        /// class over Revit's ElementId.
        /// </summary>
        public class CutResult<TId>
        {
            public int CutCount;                                    // elements that successfully cut the topo
            public List<TId> NoGeometry = new List<TId>();          // element ids with no usable solid
            public List<TId> SilhouetteFailed = new List<TId>();    // element ids where ExtrusionAnalyzer failed
            public List<TId> CutFailed = new List<TId>();           // element ids where AddInstanceVoidCut threw
            public List<TId> FamilyFailed = new List<TId>();        // element ids where family build/load failed
            public List<TId> CutterIds = new List<TId>();           // ElementIds of placed void cutter instances

            public int TotalAttempted()
            {
                return CutCount + NoGeometry.Count +
                       SilhouetteFailed.Count + CutFailed.Count +
                       FamilyFailed.Count;
            }
        }

        // -----------------------------------------------------------------
        // Geometry helpers (the numbers)
        // -----------------------------------------------------------------

        /// <summary>
        /// (min, max) of the Z values of every solid's bounding-box corners,
        /// or (null, null) when there are none - the fold inside
        /// _solids_min_z_and_top, which feeds it the eight transformed
        /// corners of each solid in turn.
        /// </summary>
        public static (double? lo, double? hi) MinZAndTop(IEnumerable<double> zs)
        {
            double? lo = null;
            double? hi = null;
            foreach (double z in zs)
            {
                lo = lo == null || z < lo ? z : lo;
                hi = hi == null || z > hi ? z : hi;
            }
            return (lo, hi);
        }

        /// <summary>
        /// Given projected loops (outer boundary + any holes), keep the loops
        /// that form the outer boundary. For a bottom-cut we want a *solid*
        /// prism, so we drop interior holes: return the single largest-area
        /// loop, plus any other loops that are disjoint outer boundaries
        /// (multiple separate solids).
        ///
        /// Heuristic: compute each loop's signed plan area; treat loops with
        /// the largest absolute areas as outers. To stay simple and robust we
        /// return all loops whose area is positive after normalising
        /// orientation, which for the silhouette of a single element is the
        /// outer boundary. Holes (negative orientation) are discarded so the
        /// cut is a full prism.
        /// </summary>
        public static List<T> OuterLoopOnly<T>(IList<T> loops, Func<T, double> loopPlanArea)
        {
            var keep = new List<(double a, T cl)>();
            foreach (T cl in loops)
            {
                double a = loopPlanArea(cl);
                if (a > 0) keep.Add((a, cl));
            }
            if (keep.Count == 0)
            {
                // All came back negative (orientation); flip the decision and keep
                // the largest by absolute area.
                var alled = new List<(double a, T cl)>();
                foreach (T cl in loops) alled.Add((Math.Abs(loopPlanArea(cl)), cl));
                Py.Sort(alled, t => t.a, reverse: true);
                return alled.Count > 0 ? new List<T> { alled[0].cl } : new List<T>();
            }
            Py.Sort(keep, t => t.a, reverse: true);
            return keep.Select(t => t.cl).ToList();
        }

        /// <summary>
        /// Signed area of a loop projected to XY (shoelace on its
        /// tessellation): <paramref name="pts"/> are the tessellation points
        /// of the loop's curves, one curve after the other.
        /// </summary>
        public static double LoopPlanArea(IList<(double X, double Y)> pts)
        {
            if (pts.Count < 3) return 0.0;
            double area = 0.0;
            int n = pts.Count;
            for (int i = 0; i < n; i++)
            {
                double x1 = pts[i].X, y1 = pts[i].Y;
                double x2 = pts[(i + 1) % n].X, y2 = pts[(i + 1) % n].Y;
                area += (x1 * y2 - x2 * y1);
            }
            return area * 0.5;
        }

        /// <summary>
        /// Model Z (feet) every void rises to: the top of the Toposolid's
        /// bounding box plus the clearance, so the cut clears the surface
        /// everywhere.
        /// </summary>
        public static double ZTop(double topoTopFt, double topClearanceMm)
        {
            double clearanceFt = RevitUtil.Mm2Ft(topClearanceMm);
            return topoTopFt + clearanceFt;
        }

        // -----------------------------------------------------------------
        // Void family generation (names and files)
        // -----------------------------------------------------------------

        /// <summary>
        /// The name of the void family generated for one cutting element
        /// (its element id number). A data name: models already hold
        /// families called this.
        /// </summary>
        public static string VoidFamilyName(long elementId)
        {
            return Py.Fmt("pyMEP_TopoCutVoid_{}", elementId);
        }

        /// <summary>
        /// Locate a Generic Model family template (.rft). Tries the app's
        /// family template path (<paramref name="base"/>) for common
        /// localised names; raises if none found.
        /// </summary>
        public static string VoidFamilyTemplatePath(string @base)
        {
            @base = @base ?? "";
            string[] candidates =
            {
                "Metric Generic Model.rft",
                "Generic Model.rft",
                "Metric Generic Model face based.rft",
            };
            var searchDirs = new List<string>();
            if (@base.Length > 0)
            {
                searchDirs.Add(@base);
                // English/Metric library layouts often nest templates one level down.
                searchDirs.Add(OsPathJoin(@base, "English"));
                searchDirs.Add(OsPathJoin(@base, "English_I"));
                searchDirs.Add(OsPathJoin(@base, "Metric"));
            }
            foreach (string d in searchDirs)
            {
                foreach (string name in candidates)
                {
                    string p = OsPathJoin(d, name);
                    if (File.Exists(p)) return p;
                }
            }
            // Last resort: walk the template dir for the first Generic Model template.
            if (@base.Length > 0 && Directory.Exists(@base))
            {
                string hit = WalkForTemplate(@base);
                if (hit != null) return hit;
            }
            throw new IOException(
                "Could not find a Generic Model family template (.rft). Set the Revit " +
                "family template path in Options, or check your library install.");
        }

        /// <summary>
        /// The search over os.walk(top): the first file (folder by folder,
        /// top down, a folder's own files before its sub-folders, each in
        /// the order the system lists them) whose lower-cased name ends in
        /// ".rft" and mentions "generic model"; null when there is none.
        /// </summary>
        private static string WalkForTemplate(string top)
        {
            string[] entries;
            try { entries = Directory.GetFileSystemEntries(top); }      // os.listdir, same order
            catch (Exception) { return null; }                           // os.walk skips what it cannot list
            var dirs = new List<string>();
            var files = new List<string>();
            foreach (string entry in entries)
            {
                string name = Path.GetFileName(entry);
                if (Directory.Exists(OsPathJoin(top, name))) dirs.Add(name);
                else files.Add(name);
            }
            foreach (string f in files)
            {
                string fl = f.ToLowerInvariant();
                if (Py.EndsWith(fl, ".rft") && Py.In("generic model", fl)) return OsPathJoin(top, f);
            }
            foreach (string name in dirs)
            {
                // on Windows os.walk goes into every folder, linked ones included
                string hit = WalkForTemplate(OsPathJoin(top, name));
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>
        /// os.path.join(path, name) for a plain relative <paramref name="name"/>
        /// (no drive, no leading separator) - the only kind this module
        /// joins. Unlike Path.Combine it never throws, whatever the path
        /// holds, so a template path full of rubbish still ends in the
        /// module's own "could not find" error. <paramref name="windows"/>
        /// picks the flavour (ntpath / posixpath); by default it is the
        /// system's.
        /// </summary>
        public static string OsPathJoin(string path, string name, bool? windows = null)
        {
            bool nt = windows ?? (Path.DirectorySeparatorChar == '\\');
            if (!nt)
            {
                // posixpath.join
                if (path.Length == 0 || path[path.Length - 1] == '/') return path + name;
                return path + "/" + name;
            }

            // ntpath.join
            string drive, rest;
            SplitDrive(path, out drive, out rest);
            // Second path is relative to the first
            if (rest.Length > 0 && rest[rest.Length - 1] != '\\' && rest[rest.Length - 1] != '/') rest = rest + "\\";
            rest = rest + name;
            // add separator between UNC and non-absolute path
            if (rest.Length > 0 && rest[0] != '\\' && rest[0] != '/' &&
                drive.Length > 0 && drive[drive.Length - 1] != ':')
                return drive + "\\" + rest;
            return drive + rest;
        }

        /// <summary>
        /// ntpath.splitdrive(p): a drive letter with its colon ("c:") or a
        /// UNC share ("\\host\share") and the rest; drive + rest is always p.
        /// </summary>
        private static void SplitDrive(string p, out string drive, out string rest)
        {
            drive = "";
            rest = p;
            if (p.Length <= 1) return;
            string normp = p.Replace('/', '\\');
            if (normp.StartsWith("\\\\", StringComparison.Ordinal) && !(normp.Length > 2 && normp[2] == '\\'))
            {
                // is a UNC path:
                // vvvvvvvvvvvvvvvvvvvv drive letter or UNC path
                // \\machine\mountpoint\directory\etc\...
                //           directory ^^^^^^^^^^^^^^^
                int index = normp.IndexOf('\\', 2);
                if (index == -1) return;
                int index2 = normp.IndexOf('\\', index + 1);
                // a UNC path can't have two slashes in a row
                // (after the initial two)
                if (index2 == index + 1) return;
                if (index2 == -1) index2 = p.Length;
                drive = p.Substring(0, index2);
                rest = p.Substring(index2);
                return;
            }
            if (normp[1] == ':')
            {
                drive = p.Substring(0, 2);
                rest = p.Substring(2);
            }
        }

        private static readonly Random TempNames = new Random();

        /// <summary>
        /// tempfile.mkdtemp(prefix=...): a new, empty folder of its own in
        /// the temp folder, named <paramref name="prefix"/> plus six random
        /// characters. The caller removes it.
        /// </summary>
        public static string MkDTemp(string prefix)
        {
            const string characters = "abcdefghijklmnopqrstuvwxyz" +
                                      "ABCDEFGHIJKLMNOPQRSTUVWXYZ" +
                                      "0123456789_";
            string dir = Path.GetTempPath();
            for (int seq = 0; seq < 10000; seq++)
            {
                var letters = new char[6];
                lock (TempNames)
                {
                    for (int i = 0; i < letters.Length; i++) letters[i] = characters[TempNames.Next(characters.Length)];
                }
                string name = new string(letters);
                // os.path.normcase: Windows names come out lower-cased
                if (Path.DirectorySeparatorChar == '\\') name = name.ToLowerInvariant();
                string file = Path.Combine(dir, prefix + name);
                if (Directory.Exists(file) || File.Exists(file)) continue;      // try again
                Directory.CreateDirectory(file);
                return file;
            }
            throw new IOException("No usable temporary directory name found");
        }
    }
}
