using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Shared helpers for the Associate / Update Chamber Sections buttons
    /// (port of lib/pymep_chamber_links.py). This half is pure - the links
    /// file and the chamber-frame maths; the Revit half lives in
    /// src/DCAccelerate/Lib/ChamberLinks.Revit.cs.
    ///
    /// Stores, per project, the relative placement of each chamber section
    /// view with respect to its chamber family instance: the section origin
    /// expressed in the chamber's LOCAL (rotation-corrected) frame, plus the
    /// section's own rotation relative to the chamber. This lets Update
    /// re-place sections after a chamber is moved or rotated.
    ///
    /// JSON lives at %APPDATA%\pyRevit\pyMEP_exports\&lt;model&gt;\chamber_section_links.json
    /// - the durable home an update never touches - keyed by section
    /// ElementId (as a string). Each record also stores the chamber Mark and
    /// ElementId so the chamber can be re-found even if its ElementId
    /// changes. A file left by an older version inside the extension folder
    /// is copied in on first use.
    /// </summary>
    public static partial class ChamberLinks
    {
        public const double MM_PER_FOOT = 304.8;
        public const string LINK_FILENAME = "chamber_section_links.json";

        /// <summary>
        /// What the links file needs to know of a document: its title. The
        /// Revit half wraps a Document in it; tests hand in a stand-in.
        /// </summary>
        public interface ILinksDoc
        {
            string Title { get; }
        }

        // ---------------------------------------------------------------------------
        // JSON path + load/save
        // ---------------------------------------------------------------------------

        /// <summary>A model title as the OLD folder name: anything but letters, digits, space, _ - . becomes "_"; "model" when nothing is left.</summary>
        public static string SafeName(string text)
        {
            var keep = new StringBuilder(text.Length);
            foreach (char ch in text)
            {
                if (char.IsLetterOrDigit(ch) || ch == ' ' || ch == '_' || ch == '-' || ch == '.') keep.Append(ch);
                else keep.Append('_');
            }
            string name = Py.Strip(keep.ToString());
            return name.Length > 0 ? name : "model";
        }

        /// <summary>The document's title, "" when it has none or cannot be read.</summary>
        public static string Title(ILinksDoc doc)
        {
            try
            {
                string title = doc.Title;
                return Py.Fmt("{0}", string.IsNullOrEmpty(title) ? "" : title);
            }
            catch (Exception)
            {
                return "";
            }
        }

        // os.path.exists
        private static bool PathExists(string path)
        {
            return File.Exists(path) || Directory.Exists(path);
        }

        /// <summary>
        /// The project's links file in the durable per-model home
        /// (%APPDATA%\pyRevit\pyMEP_exports\&lt;model&gt;\), created on demand.
        ///
        /// Older versions kept it inside the extension folder, which an update
        /// replaces - and the updater's rescue copied it under the old folder
        /// naming. The first time the durable file is missing, either of those
        /// is copied in; an existing durable file is never overwritten.
        /// </summary>
        public static string LinksPath(ILinksDoc doc)
        {
            string folder = Config.GetExportFolder(doc.Title);
            string path = Path.Combine(folder, LINK_FILENAME);
            if (!PathExists(path))
            {
                string oldName = SafeName(Title(doc));
                foreach (string legacyDir in new[]
                         {
                             Path.Combine(Config.LegacyExportsRoot, oldName),
                             Path.Combine(Config.ExportsRoot, oldName),
                         })
                {
                    string old = Path.Combine(legacyDir, LINK_FILENAME);
                    bool same;
                    try
                    {
                        same = Path.GetFullPath(old) == Path.GetFullPath(path);
                    }
                    catch (Exception)
                    {
                        same = false;
                    }
                    if (same || !File.Exists(old)) continue;
                    try
                    {
                        // shutil.copy2: the data and the file times
                        File.Copy(old, path, true);
                        try { File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(old)); } catch (Exception) { }
                        break;
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
            }
            return path;
        }

        /// <summary>
        /// Raised when the links file EXISTS but cannot be read or parsed.
        ///
        /// Callers must NOT save over the file in this case - doing so would
        /// wipe every stored association just because the file was locked,
        /// corrupt or an unsynced OneDrive placeholder.
        /// </summary>
        public class LinksReadError : Exception
        {
            public LinksReadError() { }
            public LinksReadError(string message) : base(message) { }
            public LinksReadError(string message, Exception inner) : base(message, inner) { }
        }

        /// <summary>
        /// Raised when the temp-file swap in SaveLinks fails.
        ///
        /// The message names the surviving .tmp path so callers can tell the
        /// user 'associations not saved - recover from &lt;path&gt;.tmp'.
        /// </summary>
        public class LinksWriteError : Exception
        {
            public LinksWriteError() { }
            public LinksWriteError(string message) : base(message) { }
            public LinksWriteError(string message, Exception inner) : base(message, inner) { }
        }

        /// <summary>
        /// The stored links, keyed by section ElementId (as text).
        /// File absent -> empty dict (nothing stored yet, safe to save fresh).
        /// File present but unreadable/unparseable -> LinksReadError (do NOT save).
        /// </summary>
        public static JObj LoadLinks(ILinksDoc doc)
        {
            string path = LinksPath(doc);
            if (!PathExists(path)) return new JObj();
            object data;
            try
            {
                data = Json.Load(path);
            }
            catch (Exception ex)
            {
                throw new LinksReadError(Py.Fmt(
                    "Links file exists but could not be read/parsed: {0} ({1})", path, ex.Message), ex);
            }
            var obj = data as JObj;
            if (obj == null)
                throw new LinksReadError(Py.Fmt("Links file does not contain a JSON object: {0}", path));
            return obj;
        }

        /// <summary>
        /// Write the links file; returns its path. Raises LinksWriteError when
        /// the file could not be swapped into place.
        /// </summary>
        public static string SaveLinks(ILinksDoc doc, JObj data)
        {
            // Write to a temp file first, then swap it in, so a crash mid-write can
            // never leave a truncated links file behind.
            string path = LinksPath(doc);
            string tmp = path + ".tmp";
            Json.Dump(data, tmp, 2, true);
            // The remove -> rename swap is guarded: if the rename fails AFTER the live
            // file was removed, try to restore the live file from the temp copy (which
            // holds the full merged data) so nothing is lost, then raise a
            // LinksWriteError naming the surviving .tmp file for manual recovery.
            try
            {
                if (PathExists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex)
            {
                bool restored = false;
                if (!PathExists(path))
                {
                    try
                    {
                        string content = PyFile.Read(tmp);
                        PyFile.Write(path, content);
                        restored = true;
                    }
                    catch (Exception)
                    {
                        restored = false;
                    }
                }
                string note = restored
                    ? "the live file was restored from the temp copy"
                    : "the live file could NOT be restored";
                throw new LinksWriteError(Py.Fmt(
                    "Failed to swap the links file into place: {0} ({1}); {2}. " +
                    "Associations not saved - recover from {3}", path, ex.Message, note, tmp), ex);
            }
            return path;
        }

        // ---------------------------------------------------------------------------
        // Geometry: chamber frame (the maths of the Revit half, on plain tuples)
        // ---------------------------------------------------------------------------

        /// <summary>Express worldPt in the chamber's local frame: R(-theta) * (P - C). Returns (lx, ly, dz).</summary>
        public static (double lx, double ly, double dz) WorldToLocal(
            (double x, double y, double z) chamberOrigin, double chamberAngle, (double x, double y, double z) worldPt)
        {
            double dx = worldPt.x - chamberOrigin.x;
            double dy = worldPt.y - chamberOrigin.y;
            double dz = worldPt.z - chamberOrigin.z;
            double ca = Math.Cos(-chamberAngle);
            double sa = Math.Sin(-chamberAngle);
            double lx = dx * ca - dy * sa;
            double ly = dx * sa + dy * ca;
            return (lx, ly, dz);
        }

        /// <summary>Inverse of WorldToLocal: C + R(theta) * local.</summary>
        public static (double x, double y, double z) LocalToWorld(
            (double x, double y, double z) chamberOrigin, double chamberAngle, (double lx, double ly, double lz) localXyz)
        {
            double lx = localXyz.lx, ly = localXyz.ly, lz = localXyz.lz;
            double ca = Math.Cos(chamberAngle);
            double sa = Math.Sin(chamberAngle);
            double wx = chamberOrigin.x + (lx * ca - ly * sa);
            double wy = chamberOrigin.y + (lx * sa + ly * ca);
            double wz = chamberOrigin.z + lz;
            return (wx, wy, wz);
        }

        /// <summary>
        /// The record of a section's pose relative to its chamber, from plain
        /// numbers (the Revit half reads them off the view and the instance):
        /// section_name, chamber_mark, chamber_eid, local_offset_ft [3],
        /// rel_angle_rad, local_offset_mm [3], rel_angle_deg.
        /// </summary>
        public static JObj MakeRecord(string sectionName, object chamberMark, long chamberEid,
                                      (double x, double y, double z) chamberOrigin, double chamberAngle,
                                      (double x, double y, double z) sectionOrigin, double sectionAngle)
        {
            var local = WorldToLocal(chamberOrigin, chamberAngle, sectionOrigin);
            double relAngle = sectionAngle - chamberAngle;
            return new JObj
            {
                { "section_name", sectionName },
                { "chamber_mark", Py.Truthy(chamberMark) ? chamberMark : "" },
                { "chamber_eid", chamberEid },
                { "local_offset_ft", new JArr { local.lx, local.ly, local.dz } },
                { "rel_angle_rad", relAngle },
                // Stored for reference/debugging (mm, degrees).
                { "local_offset_mm", new JArr { local.lx * MM_PER_FOOT, local.ly * MM_PER_FOOT, local.dz * MM_PER_FOOT } },
                { "rel_angle_deg", Py.Degrees(relAngle) },
            };
        }

        // a stored coordinate in arithmetic: a number, or the TypeError Python raises for anything else
        private static double Number(object value)
        {
            if (value is double) return (double)value;
            if (value is long) return (long)value;
            if (value is int) return (int)value;
            if (value is bool) return (bool)value ? 1.0 : 0.0;
            if (value is float) return (float)value;
            throw new InvalidOperationException(Py.Fmt(
                "local_offset_ft holds something that is not a number: {0}", Py.Repr(value)));
        }

        /// <summary>
        /// Given a stored record and the (current) chamber pose, the section's
        /// desired world origin and world angle; null when the record has no
        /// usable local_offset_ft.
        /// </summary>
        public static ((double x, double y, double z) targetOrigin, double targetAngle)? TargetPoseFromRecord(
            JObj rec, (double x, double y, double z) chamberOrigin, double chamberAngle)
        {
            object local = rec.Get("local_offset_ft");
            if (!Py.Truthy(local)) return null;
            // len(local) != 3
            int count;
            var text = local as string;
            var dict = local as IDictionary<string, object>;
            var list = local as IList;
            if (text != null) count = text.Length;
            else if (dict != null) count = dict.Count;
            else if (list != null) count = list.Count;
            else throw new InvalidOperationException(Py.Fmt("local_offset_ft has no length: {0}", Py.Repr(local)));
            if (count != 3) return null;
            if (list == null || text != null || dict != null)
                throw new InvalidOperationException(Py.Fmt("local_offset_ft is not a list of numbers: {0}", Py.Repr(local)));
            var targetOrigin = LocalToWorld(chamberOrigin, chamberAngle, (Number(list[0]), Number(list[1]), Number(list[2])));
            double targetAngle = chamberAngle + Py.Float(rec.Get("rel_angle_rad", 0.0));
            return (targetOrigin, targetAngle);
        }
    }
}
