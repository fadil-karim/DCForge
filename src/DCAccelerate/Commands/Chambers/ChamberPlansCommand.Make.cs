using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using CS = DCAccelerate.Lib.ChamberSections;
using L = DCAccelerate.Lib.ChamberPlansLogic;

namespace DCAccelerate.Commands
{
    // Chamber Plans: the run (script section 5: one transaction, (a) a scope
    // box per chamber, (b) a plan view per box) and the report (section 6).
    public sealed partial class ChamberPlansCommand
    {
        private void MakeAndReport(JobSet js, Element seed, string worksetName, WorksetId worksetId,
                                   string pickedTypeLabel, string tmplLabel)
        {
            List<Job> jobs = js.Jobs;
            double seedSkew = 0.0;
            double? seedH = null;
            double? seedZmin = null;
            XYZ seedCentre = null;
            if (Ext.Mode == CS.EXTENTS_SCOPE)
            {
                double? skew = ScopeboxPlanAngle(seed);
                seedSkew = skew ?? 0.0;
                var (z0, z1) = ZRange(seed);
                seedZmin = z0;
                seedH = z0 != null ? z1 - z0 : null;
                seedCentre = ScopeboxCentre(seed);
                if (seedCentre == null)
                {
                    Forms.Alert(Py.Fmt("The seed scope box '{0}' has no readable bounding box, " +
                                       "so copies can't be positioned. Pick another seed.", ElemName(seed)),
                                exitscript: true);
                    throw Script.Exit();
                }
            }

            int createdSb = 0;
            int movedSb = 0;
            int existingSb = 0;
            int createdViews = 0;
            int viewFailed = 0;
            _templateNotes = new List<(string name, string why)>();   // (view name, why the template was not applied)

            using (var t = new Transaction(Doc, Brand.Text(Py.Fmt("pyMEP: Chamber plans ({0} chamber(s))",
                                                                  jobs.Count))))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    // --- (a) a scope box per chamber (scope-box route only) ---
                    foreach (Job job in jobs)
                    {
                        string @base = job.Base;
                        XYZ centre = job.Centre;
                        if (centre == null)
                        {
                            job.Box = null;
                            job.BoxNote = "no centre";
                            continue;
                        }

                        if (job.BoxState == "none")
                        {
                            job.BoxNote = "exact crop (no scope box)";
                            continue;
                        }

                        if (job.BoxState == "exists")
                        {
                            existingSb += 1;
                            job.BoxNote = "exists: " + @base;
                            continue;
                        }

                        if (job.BoxState == "misplaced")
                        {
                            Element sb = job.Box;
                            try
                            {
                                XYZ sbC = ScopeboxCentre(sb);
                                var (b0, b1) = ZRange(sb);
                                var (dz, znote) = Drop(b0, b0 != null ? b1 - b0 : null, job.Zmin);
                                var move = new XYZ(centre.X - sbC.X, centre.Y - sbC.Y, dz);
                                ElementTransformUtils.MoveElement(Doc, sb.Id, move);
                                movedSb += 1;
                                string wsn = SetWorkset(sb, worksetId);
                                if (!string.IsNullOrEmpty(wsn)) znote += "; " + wsn;
                                job.BoxNote = L.MovedNote(move.X, move.Y, @base, znote);
                            }
                            catch (Exception ex)
                            {
                                job.Box = null;
                                job.BoxNote = Py.Fmt("misplaced and the move failed - left " +
                                                     "alone ({0})", ex.Message);
                            }
                            continue;
                        }

                        var pose = ChamberPose(job.Inst);
                        if (pose == null)
                        {
                            job.BoxNote = "no location point";
                            continue;
                        }
                        double angle = pose.Value.angle;

                        // Copy the seed scope box.
                        Element newSb;
                        try
                        {
                            ICollection<ElementId> ids = ElementTransformUtils.CopyElement(
                                Doc, seed.Id, new XYZ(0, 0, 0));
                            newSb = ids != null && ids.Count > 0 ? Doc.GetElement(ids.First()) : null;
                        }
                        catch (Exception ex)
                        {
                            job.BoxNote = Py.Fmt("copy scopebox failed: {0}", ex.Message);
                            continue;
                        }
                        if (newSb == null)
                        {
                            job.BoxNote = "copy returned nothing";
                            continue;
                        }

                        var notes = new List<string>();

                        // Move it so its centre sits on the chamber centre in plan,
                        // and as low as this plan's cut plane allows in height. The
                        // copy starts exactly on the seed (zero-offset copy), so the
                        // seed's centre and bottom are the reliable origins - a
                        // just-copied element's own bounding box can read back empty
                        // before regeneration.
                        try
                        {
                            var (dz, znote) = Drop(seedZmin, seedH, job.Zmin);
                            var move = new XYZ(centre.X - seedCentre.X,
                                               centre.Y - seedCentre.Y,
                                               dz);
                            ElementTransformUtils.MoveElement(Doc, newSb.Id, move);
                            notes.Add(znote);
                        }
                        catch (Exception ex)
                        {
                            notes.Add(Py.Fmt("move failed: {0}", ex.Message));
                        }

                        // Rotate it about the chamber centre so the chamber face
                        // nearest 'up' sits at the top of the plan (a rotated scope
                        // box turns its plan view with it). The seed's own skew, if
                        // any, is taken out.
                        double phi = CS.UprightRotation(angle, _upRef);
                        double turn = phi - seedSkew;
                        try
                        {
                            if (Math.Abs(turn) > 1.0e-6)
                            {
                                Line axis = Line.CreateBound(
                                    new XYZ(centre.X, centre.Y, centre.Z),
                                    new XYZ(centre.X, centre.Y, centre.Z + 1.0));
                                ElementTransformUtils.RotateElement(Doc, newSb.Id, axis, turn);
                            }
                            notes.Add(L.RotationNote(phi, angle));
                        }
                        catch (Exception ex)
                        {
                            notes.Add(Py.Fmt("rotate failed: {0}", ex.Message));
                        }

                        // Rename it to the chamber Mark. If the rename fails, do NOT
                        // keep the auto-named copy: it would produce duplicate boxes
                        // on re-runs.
                        try
                        {
                            newSb.Name = @base;
                        }
                        catch (Exception ex)
                        {
                            DeleteQuietly(newSb);
                            job.BoxNote = Py.Fmt("rename failed - box removed ({0})", ex.Message);
                            continue;
                        }

                        string wsn2 = SetWorkset(newSb, worksetId);
                        if (!string.IsNullOrEmpty(wsn2)) notes.Add(wsn2);
                        job.Box = newSb;
                        createdSb += 1;
                        string note = "created: " + @base;
                        if (notes.Count > 0) note += "  (" + string.Join("; ", notes) + ")";
                        job.BoxNote = note;
                    }

                    // Make sure the boxes' geometry is current before views use them.
                    try { Doc.Regenerate(); }
                    catch (Exception) { }

                    // --- (b) a plan view per chamber ---
                    foreach (Job job in jobs)
                    {
                        if (job.ViewState == "exists")
                        {
                            job.ViewNote = "view exists";
                            continue;
                        }
                        if (Ext.Mode == CS.EXTENTS_CROP)
                        {
                            if (job.Centre == null)
                            {
                                job.ViewNote = "-";
                                continue;
                            }
                            var pose = ChamberPose(job.Inst);
                            double angle = pose != null ? pose.Value.angle : 0.0;
                            var (halfX, halfY, dnote) = CropHalves(job.Inst, angle);
                            var made = MakePlanCrop(job.Base, job.Centre, angle, halfX, halfY);
                            if (made.nv == null)
                            {
                                job.ViewNote = "NOT created - " + made.reasons;
                                viewFailed += 1;
                                continue;
                            }
                            createdViews += 1;
                            job.BoxNote = L.CropNote(halfX, halfY, made.phiDeg, dnote);
                            job.ViewNote = L.CreatedNote(made.how);
                            continue;
                        }
                        if (job.Box == null)
                        {
                            job.ViewNote = "-";
                            continue;
                        }
                        var (nv, how, reasons) = MakePlan(job.Base, job.Box);
                        if (nv == null)
                        {
                            job.ViewNote = "NOT created - " + reasons;
                            viewFailed += 1;
                            continue;
                        }
                        createdViews += 1;
                        job.ViewNote = L.CreatedNote(how);
                    }

                    t.Commit();
                }
                catch (Exception ex) when (!(ex is ScriptExit))
                {
                    t.RollBack();
                    Forms.Alert(Py.Fmt("Failed, no changes made:\n\n{0}", ex.Message), exitscript: true);
                    throw Script.Exit();
                }
            }

            // -----------------------------------------------------------------
            // 6. Report
            // -----------------------------------------------------------------
            Output @out = _out;
            @out.PrintMd("### Chamber plans");
            @out.PrintMd(Py.Fmt("**Target:** {0}  |  **Active view:** {1} ({2}{3})",
                                pickedTypeLabel, ElemName(_view), SrcKind,
                                _srcLocked ? ", scope box locked" : ""));
            string extDesc;
            if (Ext.Mode == CS.EXTENTS_CROP)
                extDesc = L.CropExtentsDesc(Ext);
            else
                extDesc = Py.Fmt("scope box copied from '{0}'{1}", ElemName(seed),
                                 !string.IsNullOrEmpty(worksetName) ? Py.Fmt(", workset '{0}'", worksetName) : "");
            @out.PrintMd(Py.Fmt("**Plan extents:** {0}  |  **Plan template:** {1}", extDesc, tmplLabel));
            if (_templateNotes.Count > 0)
            {
                @out.PrintMd(Py.Fmt("**{0} plan view(s) did not take the template:**", _templateNotes.Count));
                foreach (var (nm, why) in _templateNotes) @out.PrintMd(Py.Fmt("- {0}: {1}", nm, why));
            }
            if (Ext.Mode == CS.EXTENTS_CROP)
            {
                // nothing about box heights on the exact-crop route
            }
            else if (_cutZ != null && seedH != null && seedH.Value != 0.0)
            {
                @out.PrintMd(Py.Fmt("**Box height:** seed '{0}' is {1:.1f} m tall; this plan's " +
                                    "cut plane must pass through every box, so each box sits " +
                                    "as low as that allows (500 mm under the chamber when the " +
                                    "seed reaches).", ElemName(seed), seedH.Value * 0.3048));
            }
            else if (_cutZ == null)
            {
                @out.PrintMd("**Box height:** this plan's cut plane could not be read, " +
                             "so boxes keep the seed's height.");
            }
            @out.PrintMd(Py.Fmt("**Up reference for box rotation:** {0}{1}", UpLabel,
                                Math.Abs(seedSkew) > Py.Radians(0.05)
                                    ? Py.Fmt("  |  seed box skew of {0:.1f} deg taken out", Py.Degrees(seedSkew))
                                    : ""));
            @out.PrintMd(Py.Fmt("**Scope boxes created:** {0}  |  **Moved onto chamber:** {1}  |  " +
                                "**Already in place:** {2}  |  **Plan views created:** {3}  |  " +
                                "**Plan views failed:** {4}  |  **Skipped (blank Mark):** {5}",
                                createdSb, movedSb, existingSb, createdViews, viewFailed, js.NoMark.Count));
            if (viewFailed > 0)
                @out.PrintMd(Py.Fmt("**{0} plan view(s) could not take their scope box** - each " +
                                    "row says what was tried. 'read-only' means that kind of " +
                                    "view cannot carry a scope box (callouts, dependents, " +
                                    "assembly views); 'refused' means the box is not visible " +
                                    "in this plan, so its vertical extent must be stretched to " +
                                    "cover this view's level. New boxes keep the SEED box's " +
                                    "vertical extent.", viewFailed));

            var rows = new List<object[]>();
            foreach (Job job in jobs) rows.Add(new object[] { job.Mark, job.BoxNote, job.ViewNote });
            foreach (var (mark, _) in js.DupMarks)
                rows.Add(new object[] { mark, "duplicate Mark - shares the box above", "shares the plan above" });
            foreach (var (ident, _) in js.NoMark)
                rows.Add(new object[] { ident, "SKIPPED - blank Mark", "-" });
            @out.PrintTable(rows, new[] { "Chamber", "Scope box", "Plan view" });

            if (_headless != null)
            {
                _pipe["out_plans"] = new Dictionary<string, object>
                {
                    { "created", createdViews }, { "failed", viewFailed },
                    { "existing", jobs.Count(j => j.ViewState == "exists") },
                    { "no_mark", js.NoMark.Count },
                    { "names", jobs.Select(j => j.Base).ToList() },
                };
            }

            // Keep the output window open.
        }
    }
}
