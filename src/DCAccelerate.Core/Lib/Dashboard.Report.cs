using System;
using System.Collections.Generic;
using System.Linq;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // The pure pieces of place_dashboard_structures' report and of the Place
    // Structures dialog / button flow (lib/pymep_dashboard.py) - the text and
    // the choices, kept here so they can be tested without Revit.
    public static partial class Dashboard
    {
        // -----------------------------------------------------------------
        // the button flow's fixed texts (run_place)
        // -----------------------------------------------------------------

        public const string ACTIVE = "(active workset)";
        public const string SKIP_PARAM = "(skip - do not write)";
        public static readonly string[] ORIGIN_ITEMS =
        {
            "Auto-detect (probe the family)", "Base - grows up", "Top - grows down", "Mid-height",
        };
        /// <summary>The Origin combo's text -> anchor ('Auto-detect' has none).</summary>
        public static readonly Dictionary<string, string> ORIGIN_VALUES = new Dictionary<string, string>
        {
            { "Base - grows up", "base" }, { "Top - grows down", "top" }, { "Mid-height", "center" },
        };
        public const string COORD_MODEL = "Model's Revit coordinates (Manage > Coordinates)";
        public const string DATUM_SETTINGS = "(numeric Z offset from Settings / coordinates)";
        public const string COORD_SETTINGS = "pyMEP Settings offsets (E/N/Z/rotation)";

        /// <summary>The 'Family vertical origin' dialog's options (_resolve_anchor).</summary>
        public static readonly string[] ANCHOR_OPTIONS = { "Base - grows up", "Top - grows down", "Mid-height", "Cancel" };

        /// <summary>What the placement Z basis log calls each anchor.</summary>
        public static readonly Dictionary<string, string> ANCHOR_BASIS = new Dictionary<string, string>
        {
            { "base", "SUMP" }, { "top", "RIM" }, { "center", "mid-height" },
        };

        // -----------------------------------------------------------------
        // the dialog's pure choices
        // -----------------------------------------------------------------

        /// <summary>
        /// Parameter names ordered for a mapping combo / prompt: exact match
        /// of <paramref name="key"/> first, then names containing it, then
        /// the rest - case-insensitively alphabetical within each group.
        /// </summary>
        public static List<string> OrderParamNames(IEnumerable<string> names, string key)
        {
            return Py.Sorted(names, n => (n.ToUpperInvariant() == key ? 0 : (n.ToUpperInvariant().Contains(key) ? 1 : 2),
                                          n.ToLowerInvariant()));
        }

        /// <summary>
        /// The mapping combo's initial index (_fill_params): 1 (the first
        /// ordered name, after the skip entry) when it matches the key, else
        /// 0 (skip).
        /// </summary>
        public static int ParamDefaultIndex(IList<string> ordered, string key)
        {
            if (ordered.Count > 0 && (ordered[0].ToUpperInvariant() == key || ordered[0].ToUpperInvariant().Contains(key)))
                return 1;
            return 0;
        }

        /// <summary>
        /// The datum combo's initial pick: the remembered level when it still
        /// exists, the Settings entry when that was remembered or no level
        /// mentions 'datum', else the first 'datum' level. (index 0, null) =
        /// SelectedIndex 0; (-1, name) = SelectedItem name.
        /// </summary>
        public static (int index, string item) DatumDefault(IList<string> lvlNames, string remembered)
        {
            List<string> datumish = lvlNames.Where(n => n.ToLowerInvariant().Contains("datum")).ToList();
            if (!string.IsNullOrEmpty(remembered) && lvlNames.Contains(remembered))
                return (-1, remembered);
            if (remembered == DATUM_SETTINGS || datumish.Count == 0)
                return (0, null);
            return (-1, datumish[0]);
        }

        /// <summary>One row of the dialog's layer list.</summary>
        public sealed class LayerTally
        {
            public string Layer;
            public int Box;
            public int Cyl;
        }

        /// <summary>
        /// The per-layer box / cylinder counts of the dialog's layer list,
        /// layers sorted case-insensitively (on_browse's tally).
        /// </summary>
        public static List<LayerTally> TallyLayers(IEnumerable<StructRow> rows)
        {
            var tally = new Dictionary<string, LayerTally>();
            var order = new List<string>();
            foreach (StructRow r in rows)
            {
                LayerTally t;
                if (!tally.TryGetValue(r.Layer, out t))
                {
                    t = new LayerTally { Layer = r.Layer };
                    tally[r.Layer] = t;
                    order.Add(r.Layer);
                }
                // t[r["shape"]] += 1 - only box / cyl rows reach the tally
                if (r.Shape == "box") t.Box += 1;
                else if (r.Shape == "cyl") t.Cyl += 1;
                else throw new KeyError(Py.Repr(r.Shape));
            }
            return Py.Sorted(order, s => s.ToLowerInvariant()).Select(l => tally[l]).ToList();
        }

        /// <summary>A count cell of the layer list: str(n or "").</summary>
        public static string CountCell(int n)
        {
            return n != 0 ? Py.Str(n) : "";
        }

        /// <summary>
        /// The workset a layer starts on: the export's map, then the saved
        /// map, else "" (active) - and "" when the model has worksets but none
        /// of that name.
        /// </summary>
        public static string LayerWorkset(string layer, IDictionary<string, object> exportMap,
                                          IDictionary<string, object> savedMap, IList<string> worksets)
        {
            object v = exportMap != null ? Py.Get(exportMap, layer) : null;
            if (!Py.Truthy(v)) v = savedMap != null ? Py.Get(savedMap, layer) : null;
            if (!Py.Truthy(v)) v = "";
            string ws = Py.Str(v);
            if (ws.Length > 0 && worksets != null && worksets.Count > 0 && !worksets.Contains(ws))
                ws = "";
            return ws;
        }

        // -----------------------------------------------------------------
        // place_dashboard_structures' report
        // -----------------------------------------------------------------

        /// <summary>The top three placement errors, most frequent first.</summary>
        public static List<string> PlacementErrorLines(IEnumerable<KeyValuePair<string, int>> errors)
        {
            return Py.Sorted(errors, kv => -kv.Value).Take(3)
                     .Select(kv => Py.Fmt("  - x{}: {}", kv.Value, kv.Key)).ToList();
        }

        /// <summary>The height read-back report (hExpected = rows with a derivable H).</summary>
        public static List<string> HeightReport(int hExpected, int hOk, int hMissing, IList<(string mark, string why)> hBad)
        {
            var lines = new List<string>();
            if (hExpected > 0)
            {
                lines.Add(Py.Fmt("Height (H) verified on **{}** of {} instance(s){}.", hOk, hExpected,
                                 hMissing != 0
                                     ? Py.Fmt("; **{}** row(s) had no rim/sump/depth to derive a height from", hMissing)
                                     : ""));
                if (hBad.Count > 0)
                {
                    lines.Add(Py.Fmt("**{} height write(s) FAILED** - the base of " +
                                     "those chambers is wherever the family default " +
                                     "puts it:", hBad.Count));
                    foreach (var b in hBad.Take(10))
                        lines.Add(Py.Fmt("  - {}: {}", b.mark, b.why));
                    if (hBad.Count > 10)
                        lines.Add(Py.Fmt("  - ... and {} more", hBad.Count - 10));
                }
            }
            else if (hMissing != 0)
            {
                lines.Add(Py.Fmt("NOTE: no row carried rim/sump/depth - no heights were written ({} row(s)).", hMissing));
            }
            return lines;
        }

        /// <summary>One instance the geometry QA checked: its expected levels and its bounding box Z (feet).</summary>
        public struct QaInput
        {
            public string Mark;
            public double Rim;
            public double Sump;
            public double Origin;
            public double Pz;
            public double BbMaxZ;
            public double BbMinZ;
        }

        /// <summary>
        /// The geometry QA report: does the SOLID actually span sump..rim?
        /// <paramref name="checkedItems"/> holds every instance with rim, sump
        /// and a bounding box.
        /// </summary>
        public static List<string> GeometryQaReport(IList<QaInput> checkedItems)
        {
            const double F2M = 0.3048;
            var lines = new List<string>();
            var offend = new List<(string mark, double rim, double sump, double at, double ab, double dt, double db)>();
            foreach (QaInput q in checkedItems)
            {
                double expTopFt = q.Pz + (q.Rim - q.Origin) / F2M;
                double expBotFt = q.Pz + (q.Sump - q.Origin) / F2M;
                double dtMm = (q.BbMaxZ - expTopFt) * F2M * 1000.0;
                double dbMm = (q.BbMinZ - expBotFt) * F2M * 1000.0;
                if (Math.Abs(dtMm) > 10.0 || Math.Abs(dbMm) > 10.0)
                    offend.Add((q.Mark, q.Rim, q.Sump, q.Rim + dtMm / 1000.0, q.Sump + dbMm / 1000.0, dtMm, dbMm));
            }
            int qaChecked = checkedItems.Count;
            if (qaChecked > 0)
            {
                lines.Add(Py.Fmt("Geometry QA: **{}** of {} checked instance(s) span sump..rim within 10 mm.",
                                 qaChecked - offend.Count, qaChecked));
                if (offend.Count > 0)
                {
                    if (QaConstantDelta(offend.Select(d => (d.dt, d.db)).ToList()) && offend.Count == qaChecked)
                        lines.Add(Py.Fmt("Every instance is off by the SAME amount " +
                                         "(top {:+.0f} mm, bottom {:+.0f} mm) - family " +
                                         "geometry does not span origin-to-H (fixed " +
                                         "frame/cone below origin?). Fix the FAMILY, " +
                                         "the placement is consistent.", offend[0].dt, offend[0].db));
                    lines.Add("Offenders (mark: expected rim/sump -> actual top/bottom, delta mm):");
                    foreach (var o in offend.Take(15))
                        lines.Add(Py.Fmt("  - {}: {:.3f}/{:.3f} -> {:.3f}/{:.3f}  (top {:+.0f}, bottom {:+.0f})",
                                         o.mark, o.rim, o.sump, o.at, o.ab, o.dt, o.db));
                    if (offend.Count > 15)
                        lines.Add(Py.Fmt("  - ... and {} more", offend.Count - 15));
                }
            }
            else
            {
                lines.Add("Geometry QA skipped - no row carried both rim and sump.");
            }
            return lines;
        }

        /// <summary>The system-type line(s) (none when no map was used or nothing was attempted).</summary>
        public static List<string> SystemTypeReport(bool hasMap, int sysSet, int sysRo)
        {
            var lines = new List<string>();
            if (hasMap && (sysSet != 0 || sysRo != 0))
            {
                if (sysSet != 0)
                    lines.Add(Py.Fmt("Layer-named system type set on **{}** instance(s){}.", sysSet,
                                     sysRo != 0 ? Py.Fmt(" ({} had no writable system parameter)", sysRo) : ""));
                else
                    lines.Add("This family exposes no writable system-type " +
                              "parameter - the layer name still went to the " +
                              "text parameters above.");
            }
            return lines;
        }

        /// <summary>The 'Hosted on the level' line.</summary>
        public static string HostedLine(int offsetSet, int moved, int markSet)
        {
            return Py.Fmt("Hosted on the level at Z=0; 'Offset from level' driven to " +
                          "the structure Z on **{}** (physically moved: {}). Mark set " +
                          "on **{}**.", offsetSet, moved, markSet);
        }

        /// <summary>The position-span and centroid lines (internal feet in, metres shown).</summary>
        public static List<string> SpanReport(IList<double> xs, IList<double> ys, IList<double> zs)
        {
            const double f2m = 0.3048;
            var lines = new List<string>
            {
                Py.Fmt("Internal position span (m): X {:.1f} .. {:.1f}   Y {:.1f} .. {:.1f}   Z {:.2f} .. {:.2f}",
                       Min(xs) * f2m, Max(xs) * f2m, Min(ys) * f2m, Max(ys) * f2m, Min(zs) * f2m, Max(zs) * f2m),
            };
            double sx = 0.0, sy = 0.0;
            foreach (double x in xs) sx += x;
            foreach (double y in ys) sy += y;
            double cx = sx / xs.Count * f2m;
            double cy = sy / ys.Count * f2m;
            lines.Add(Py.Fmt("Centroid distance from internal origin: **{:.0f} m** (X {:.0f}, Y {:.0f}).",
                             Math.Pow(cx * cx + cy * cy, 0.5), cx, cy));
            return lines;
        }

        /// <summary>The 'Instance params written' line (or the no-match note).</summary>
        public static string HitsLine(IList<KeyValuePair<string, int>> hits)
        {
            if (hits.Count > 0)
                return "Instance params written: " + StructuresPlace.FmtHits(hits);
            return "NOTE: no named size/level parameters matched this family - " +
                   "tell me its parameter names and I'll add them to the " +
                   "candidate lists in pymep_dashboard.py.";
        }

        // -----------------------------------------------------------------
        // run_place's texts
        // -----------------------------------------------------------------

        /// <summary>The 'Param map (family): K -> name, ...' line, keys sorted.</summary>
        public static string ParamMapLine(string famLabel, IDictionary<string, string> paramMap)
        {
            return Py.Fmt("Param map ({}): ", famLabel) + string.Join(", ",
                Py.Sorted(paramMap.Keys).Select(k => Py.Fmt("{} -> {}", k,
                    string.IsNullOrEmpty(paramMap[k]) ? "(skip)" : paramMap[k])));
        }

        /// <summary>The 'missing system types' tail of the system-type log line.</summary>
        public static string SystemTypesFoundLine(int found, int layers, IList<string> missing)
        {
            return Py.Fmt("Layer-named system types found for **{}** of {} layer(s){}.", found, layers,
                          missing.Count > 0
                              ? Py.Fmt(" - missing: {} (run Project Setup from this export to create them)",
                                       string.Join(", ", missing))
                              : "");
        }
    }
}
