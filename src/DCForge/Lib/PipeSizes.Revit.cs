using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCForge.Core;

namespace DCForge.Lib
{
    // Revit half of lib/pymep_pipesizes.py (the pure steps live in
    // src/DCForge.Core/Lib/PipeSizes.cs). Segment.AddSize and the MEPSize
    // constructor are the same on every Revit year DCForge builds for.
    public static partial class PipeSizes
    {
        /// <summary>Return [(name, PipeSegment), ...] sorted by name (case-insensitive, stable).</summary>
        public static List<(string name, PipeSegment seg)> ListPipeSegments(Document doc)
        {
            var segs = new List<(string name, PipeSegment seg)>();
            foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(PipeSegment)))
            {
                try
                {
                    segs.Add((RevitUtil.SafeName(el), (PipeSegment)el));
                }
                catch (Exception)
                {
                    continue;
                }
            }
            Py.Sort(segs, t => t.name.ToLowerInvariant());
            return segs;
        }

        /// <summary>The segment's MEPSize objects (none when GetSizes fails or gives nothing).</summary>
        private static IEnumerable<MEPSize> IterSizes(Segment segment)
        {
            ICollection<MEPSize> sizes;
            try
            {
                sizes = segment.GetSizes();
            }
            catch (Exception)
            {
                sizes = null;
            }
            if (sizes == null) yield break;
            foreach (MEPSize s in sizes) yield return s;
        }

        /// <summary>Sorted list of nominal sizes (mm, rounded to 0.01) already defined on the segment.</summary>
        public static List<double> ExistingSegmentSizesMm(Segment segment)
        {
            var output = new List<double>();
            foreach (MEPSize s in IterSizes(segment))
            {
                try
                {
                    output.Add(Py.Round(RevitUtil.Ft2Mm(s.NominalDiameter), 2));
                }
                catch (Exception)
                {
                    continue;
                }
            }
            Py.Sort(output);
            return output;
        }

        /// <summary>True when the segment already carries a size within 0.5 mm of <paramref name="nominalFt"/>.</summary>
        private static bool HasNominal(Segment segment, double nominalFt)
        {
            foreach (MEPSize s in IterSizes(segment))
            {
                try
                {
                    if (Math.Abs(s.NominalDiameter - nominalFt) <= SIZE_TOL_FT) return true;
                }
                catch (Exception)
                {
                    continue;
                }
            }
            return false;
        }

        /// <summary>What IronPython raised when the 3-argument MEPSize fallback was tried.</summary>
        private sealed class TypeError : Exception
        {
            public TypeError(string message) : base(message) { }
        }

        /// <summary>
        /// Construct an MEPSize. Revit's documented ctor is
        /// MEPSize(nominalDiameter, innerDiameter, outerDiameter,
        /// usedInSizeLists, usedInSizing). The Python fell back to a 3-arg
        /// overload when that one threw; no Revit build has one, so that
        /// fallback always raised IronPython's TypeError - reproduced here so
        /// the log line reads the same.
        /// </summary>
        private static MEPSize MakeMepsize(double nominalFt, double innerFt, double outerFt)
        {
            try
            {
                return new MEPSize(nominalFt, innerFt, outerFt, true, true);
            }
            catch (Exception)
            {
            }
            throw new TypeError("MEPSize() takes exactly 5 arguments (3 given)");
        }

        /// <summary>
        /// Add each size in <paramref name="sizes"/> to <paramref name="segment"/>
        /// if not already present. sizes: dicts with nominal_mm / inner_mm /
        /// outer_mm (+ optional count). Returns (added, skipped_existing,
        /// failed). Wrapped in one transaction.
        /// </summary>
        public static (int added, int skipped, int failed) AddSizesToSegment(Document doc, Segment segment,
                                                                             IEnumerable<IDictionary<string, object>> sizes,
                                                                             Action<string> log = null)
        {
            void Say(string m)
            {
                if (log != null) log(m);
            }

            List<IDictionary<string, object>> wanted = WantedSizes(sizes);

            string segName = RevitUtil.SafeName(segment);
            Say(Py.Fmt("Target segment: **{}**", segName));
            var nominals = new List<string>();
            foreach (IDictionary<string, object> w in wanted) nominals.Add(Py.Fmt("{:.0f}", Item(w, "nominal_mm")));
            Say(Py.Fmt("Distinct nominal sizes to ensure: **{}** ({})", wanted.Count, string.Join(", ", nominals)));

            int added = 0;
            int skipped = 0;
            int failed = 0;

            using (var t = new Transaction(doc, Brand.Text("LandXML: add pipe sizes")))
            {
                t.Start();
                foreach (IDictionary<string, object> w in wanted)
                {
                    (double nominalMm, double innerMm, double outerMm) = SizeMm(w);

                    double nominalFt = RevitUtil.Mm2Ft(nominalMm);
                    double innerFt = RevitUtil.Mm2Ft(innerMm);
                    double outerFt = RevitUtil.Mm2Ft(outerMm);

                    try
                    {
                        if (HasNominal(segment, nominalFt))
                        {
                            skipped += 1;
                            Say(Py.Fmt("  - {:.0f} mm: already present, skipped", nominalMm));
                            continue;
                        }
                        MEPSize mep = MakeMepsize(nominalFt, innerFt, outerFt);
                        segment.AddSize(mep);
                        added += 1;
                        Say(Py.Fmt("  + {:.0f} mm  (ID {:.0f} / OD {:.0f}): added", nominalMm, innerMm, outerMm));
                    }
                    catch (Exception ex)
                    {
                        failed += 1;
                        Say(Py.Fmt("  ! {:.0f} mm: FAILED - {}", nominalMm, ex.Message));
                    }
                }
                t.Commit();
            }

            Say(Py.Fmt("Done - added **{}**, already-present **{}**, failed **{}**.", added, skipped, failed));
            return (added, skipped, failed);
        }
    }
}
