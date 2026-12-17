using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // transform solving (validated BEFORE anything is created) - port of
    // solve_points in lib/pymep_dashboard.py.
    public static partial class Dashboard
    {
        /// <summary>
        /// One solved structure (the Python's (XYZ(x, y, 0), z_internal_ft,
        /// row) tuple): the plan position at Z=0 in internal feet, the
        /// internal Z (feet) of the row's z_m, and the row.
        /// </summary>
        public sealed class SolvedPoint
        {
            public double X;
            public double Y;
            public double Pz;
            public StructRow Row;
        }

        /// <summary>
        /// Solve the survey->internal transform for <paramref name="rows"/>:
        /// the Settings offset first, then the model's own project position.
        /// Every attempt is logged with the resulting distance. Returns (pts,
        /// mode, offsets) where offsets is (off_e_m, off_n_m, off_z_m,
        /// rot_deg). Raises with the full numbers if nothing lands within the
        /// sanity limit - in that case NOTHING has been created or modified.
        ///
        /// <paramref name="offZM"/> overrides the VERTICAL datum on every
        /// candidate (including forceOffset): pass -level_elevation_m to
        /// measure the export's site levels above a picked datum level - the
        /// same convention Place Pipes uses, so the two placers stay level.
        /// <paramref name="datumFromLevel"/> (true when offZM came from a
        /// picked level) folds the model's shared elevation of the internal
        /// origin into the datum on every candidate, so a georeferenced model
        /// doesn't count the site height twice - identical to
        /// place_landxml_pipes.
        ///
        /// <paramref name="surveyTransform"/> stands in for
        /// pymep_config.get_landxml_survey_transform (null = Config's).
        /// </summary>
        public static (List<SolvedPoint> pts, string mode, (double e, double n, double z, double rot) offs) SolvePoints(
            LandXmlPlace2.ISurveyDoc doc, IList<StructRow> rows, Action<string> log = null,
            (double e, double n, double z, double rot)? forceOffset = null, bool preferModel = false,
            double? offZM = null, bool datumFromLevel = false, Func<double[]> surveyTransform = null)
        {
            if (rows == null || rows.Count == 0)
                throw new ValueError("No structures to place.");
            (double e, double n, double z, double rot) sOff;
            try
            {
                double[] s = surveyTransform != null ? surveyTransform() : Config.GetLandXmlSurveyTransform();
                sOff = (s[0], s[1], s[2], s[3]);
            }
            catch (Exception)
            {
                sOff = (LandXmlPlace2.HEL18_OFF_E_M, LandXmlPlace2.HEL18_OFF_N_M,
                        LandXmlPlace2.HEL18_OFF_Z_M, LandXmlPlace2.HEL18_ROT_DEG);
            }

            double sx = 0.0, sy = 0.0;
            foreach (StructRow r in rows) sx += r.X;
            foreach (StructRow r in rows) sy += r.Y;
            double cx = sx / rows.Count;
            double cy = sy / rows.Count;
            Say(log, Py.Fmt("Export centroid: E **{:.1f}**  N **{:.1f}**", cx, cy));

            Func<LandXmlPlace2.SurveyFn, (List<SolvedPoint> pts, double mAbs)> transformAll = fn =>
            {
                var output = new List<SolvedPoint>();
                double mAbs = 0.0;
                foreach (StructRow r in rows)
                {
                    var p = fn(r.X, r.Y, r.ZM);
                    output.Add(new SolvedPoint { X = p.X, Y = p.Y, Pz = p.Z, Row = r });
                    double ax = Math.Abs(p.X), ay = Math.Abs(p.Y);
                    double mm = ay > ax ? ay : ax;
                    if (mm > mAbs) mAbs = mm;
                }
                return (output, mAbs);
            };

            // explicit_fn(e0, n0, z0, rd) is make_survey_fn(e0, n0, rd, z0)
            // to the bit - the same formula, written out twice in the Python
            Func<double, double, double, double, LandXmlPlace2.SurveyFn> explicitFn =
                (e0, n0, z0, rd) => LandXmlPlace2.MakeSurveyFn(e0, n0, rd, z0);

            var candidates = new List<(string name, (double e, double n, double z, double rot) off)>
            {
                ("Settings offset", sOff),
            };
            (double e, double n, double z, double rot)? pp = null;
            double elev0M = 0.0;
            try
            {
                // E/N and rotation from ModelSurveyPosition - it MEASURES the
                // shared->internal rotation direction with a probe point
                // instead of trusting ProjectPosition.Angle's sign (which
                // rotated the site the wrong way round the origin). Z stays
                // the Settings offset: the pipe placer keeps Settings off_z on
                // its model transform too, so structures and pipes always
                // share one vertical datum whichever coordinate source is
                // picked.
                var mp = LandXmlPlace2.ModelSurveyPosition(doc);
                if (mp != null)
                {
                    pp = (mp.Value.e0M, mp.Value.n0M, sOff.z, mp.Value.rotDeg);
                    elev0M = mp.Value.elev0M;
                    candidates.Add(("model project position", pp.Value));
                }
            }
            catch (Exception)
            {
            }

            if (preferModel && pp != null)
                candidates.Reverse();

            if (forceOffset != null)
                candidates = new List<(string name, (double e, double n, double z, double rot) off)>
                {
                    ("export origin (site at internal origin)", forceOffset.Value),
                };

            if (offZM != null)
            {
                var swapped = new List<(string name, (double e, double n, double z, double rot) off)>();
                foreach (var c in candidates) swapped.Add((c.name, (c.off.e, c.off.n, offZM.Value, c.off.rot)));
                candidates = swapped;
            }

            if (datumFromLevel && Math.Abs(elev0M) > 1e-9)
            {
                // single-count the site height (same correction as
                // place_landxml_pipes): the shared coordinates already raise
                // internal Z=0 by elev0_m, so measuring the site levels above
                // the datum level on top of that would display everything
                // doubled
                var lifted = new List<(string name, (double e, double n, double z, double rot) off)>();
                foreach (var c in candidates) lifted.Add((c.name, (c.off.e, c.off.n, c.off.z + elev0M, c.off.rot)));
                candidates = lifted;
                Say(log, Py.Fmt("Vertical datum: this model's shared coordinates already " +
                                "raise the internal origin by {:+.3f} m - counted ONCE, " +
                                "not added on top of the datum level.", elev0M));
            }

            var tried = new List<(string name, (double e, double n, double z, double rot) off, double km)>();
            foreach (var c in candidates)
            {
                (List<SolvedPoint> pts, double m) = transformAll(explicitFn(c.off.e, c.off.n, c.off.z, c.off.rot));
                double km = m * 0.0003048;
                tried.Add((c.name, c.off, km));
                Say(log, Py.Fmt("{}: E {:.3f}  N {:.3f}  rot {:.2f} deg -> max |XY| **{:.2f} km**",
                                c.name, c.off.e, c.off.n, c.off.rot, km));
                if (m <= LandXmlPlace2.LIMIT_FT)
                {
                    Say(log, Py.Fmt("Transform used: **{}**", c.name));
                    if (Math.Abs(c.off.rot) > 0.01)
                        Say(log, Py.Fmt("(a **{:.2f} deg** plan rotation is applied to every instance)", c.off.rot));
                    return (pts, c.name, c.off);
                }
            }

            var lines = new List<string>
            {
                Py.Fmt("No transform brings the structures within {:.1f} km of the " +
                       "model origin - NOTHING was created.", LandXmlPlace2.LIMIT_FT * 0.0003048),
                Py.Fmt("Export centroid: E {:.1f}  N {:.1f}", cx, cy),
            };
            foreach (var t in tried)
                lines.Add(Py.Fmt("  {}: E {:.3f}  N {:.3f}  rot {:.2f} -> {:.1f} km",
                                 t.name, t.off.e, t.off.n, t.off.rot, t.km));
            if (pp != null)
                lines.Add(Py.Fmt("Fix: Settings > Pipes-Coordinates should hold the OS " +
                                 "coordinates of this model's internal origin. The " +
                                 "model itself reports E {:.3f}  N {:.3f}  rot {:.2f} " +
                                 "deg - enter those.", pp.Value.e, pp.Value.n, pp.Value.rot));
            else
                lines.Add(Py.Fmt("Fix: set Settings > Pipes-Coordinates E/N to the OS " +
                                 "coordinates of this model's internal origin (near " +
                                 "E {:.0f}  N {:.0f} if the origin sits on the site).", cx, cy));
            throw new RuntimeError(string.Join("\n", lines));
        }
    }
}
