using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Add pipe sizes to a Revit pipe Segment from LandXML diameters (port of
    /// lib/pymep_pipesizes.py). This half is pure - the arithmetic of
    /// add_sizes_to_segment; the Revit half lives in
    /// src/DCAccelerate/Lib/PipeSizes.Revit.cs.
    ///
    /// A "pipe size" in Revit lives on a PipeSegment (Autodesk.Revit.DB.
    /// Plumbing), not on the PipeType. Each segment carries a list of MEPSize
    /// entries (nominal / inner / outer diameter, all in internal feet).
    /// Making a new size selectable in the type's size dropdown is simply a
    /// matter of adding an MEPSize to the segment that the relevant PipeType
    /// already routes through.
    ///
    /// Entry points (Revit half)
    /// -------------------------
    /// ListPipeSegments(doc)
    ///     -> [(name, PipeSegment), ...] for the picker.
    /// ExistingSegmentSizesMm(segment)
    ///     -> sorted [nominal_mm, ...] already on the segment (for the preview).
    /// AddSizesToSegment(doc, segment, sizes, log)
    ///     sizes: dicts with keys nominal_mm, inner_mm, outer_mm (as produced
    ///     by DashboardPipes.DistinctCircularSizes). Adds the ones not already
    ///     present, inside a single transaction. Returns (added,
    ///     skipped_existing, failed).
    /// </summary>
    public static partial class PipeSizes
    {
        /// <summary>Treat sizes within 0.5 mm as identical.</summary>
        public static readonly double SIZE_TOL_FT = RevitUtil.Mm2Ft(0.5);

        /// <summary>d[key]: KeyError when the size has no such key.</summary>
        private static object Item(IDictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v)) throw new KeyError(key);
            return v;
        }

        /// <summary>d.get(key, dflt).</summary>
        private static object GetOr(IDictionary<string, object> d, string key, object dflt)
        {
            object v;
            return d.TryGetValue(key, out v) ? v : dflt;
        }

        /// <summary>
        /// The first step of add_sizes_to_segment: de-duplicate the incoming
        /// list by nominal (the LandXML can carry the same bore with
        /// different wall thicknesses; for the size list the nominal is what
        /// must be unique) and sort it by nominal. Among entries with one
        /// nominal (to 0.01 mm) the FIRST stays - the most common wall,
        /// because the size list is built sorted/by count upstream - unless a
        /// later one carries a larger count. Nominals of zero or less are
        /// dropped.
        /// </summary>
        public static List<IDictionary<string, object>> WantedSizes(IEnumerable<IDictionary<string, object>> sizes)
        {
            var byNominal = new Dictionary<double, IDictionary<string, object>>();
            foreach (IDictionary<string, object> s in sizes)
            {
                double nm = Py.Round(Py.Float(Item(s, "nominal_mm")), 2);
                if (nm <= 0) continue;
                IDictionary<string, object> prev;
                if (!byNominal.TryGetValue(nm, out prev)) prev = null;
                if (prev == null || Py.Cmp(GetOr(s, "count", 0), GetOr(prev, "count", 0)) > 0)
                    byNominal[nm] = s;
            }
            var wanted = new List<IDictionary<string, object>>();
            foreach (double k in Py.Sorted(byNominal.Keys)) wanted.Add(byNominal[k]);
            return wanted;
        }

        /// <summary>
        /// One wanted size as add_sizes_to_segment reads it, in mm: inner and
        /// outer default to the nominal. Revit requires inner &lt;= nominal
        /// &lt;= outer to be sane; the obviously-bad case (a corrupt outer
        /// below inner) is clamped so AddSize doesn't throw - outer = inner
        /// (no wall).
        /// </summary>
        public static (double nominalMm, double innerMm, double outerMm) SizeMm(IDictionary<string, object> w)
        {
            double nominalMm = Py.Float(Item(w, "nominal_mm"));
            double innerMm = Py.Float(GetOr(w, "inner_mm", nominalMm));
            double outerMm = Py.Float(GetOr(w, "outer_mm", nominalMm));
            if (outerMm < innerMm) outerMm = innerMm;
            return (nominalMm, innerMm, outerMm);
        }
    }
}
