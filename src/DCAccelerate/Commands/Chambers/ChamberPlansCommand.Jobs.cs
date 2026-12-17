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
    // Chamber Plans: the jobs - one per chamber Mark - built live for the
    // dialog's preview and again for the run (script section 2).
    public sealed partial class ChamberPlansCommand
    {
        /// <summary>One chamber Mark's job (the script's job dict).</summary>
        internal sealed class Job
        {
            public Element Inst;
            public string Mark;
            public string Base;
            public XYZ Centre;
            public Element Box;
            public string BoxNote = "-";
            public string ViewNote = "-";
            public double? Zmin;
            public double? Zmax;
            public string BoxState;
            public string ViewState;
        }

        /// <summary>_build_jobs' result: (jobs, no_mark, dup_marks).</summary>
        internal sealed class JobSet
        {
            public List<Job> Jobs = new List<Job>();
            /// <summary>(ident, instance).</summary>
            public List<(string ident, Element inst)> NoMark = new List<(string ident, Element inst)>();
            /// <summary>(mark, instance) sharing a Mark with a job.</summary>
            public List<(string mark, Element inst)> DupMarks = new List<(string mark, Element inst)>();
        }

        // (half_x, half_y, note) of the exact crop for a chamber, in feet, in
        // the chamber's own frame.
        private (double halfX, double halfY, string note) CropHalves(Element inst, double angle)
        {
            if (Ext.CropSizeMode == CS.SIZE_PARAMS)
            {
                var (hx, hy) = ChamberPlanHalfspan(inst, angle);
                var missing = new List<string>();
                double? dx = ParamLenFt(inst, Ext.CropParamX);
                if (dx == null)
                {
                    dx = 2.0 * hx;
                    missing.Add(Ext.CropParamX);
                }
                double? dy = ParamLenFt(inst, Ext.CropParamY);
                if (dy == null)
                {
                    dy = 2.0 * hy;
                    missing.Add(Ext.CropParamY);
                }
                var (halfX, halfY) = CS.PlanCropFromDims(dx.Value, dy.Value, Ext.CropClearFt);
                return (halfX, halfY, L.MissingParamsNote(missing));
            }
            return (Ext.CropWFt * 0.5, Ext.CropDFt * 0.5, "");
        }

        internal JobSet BuildJobs(IEnumerable<Element> instances, Element seed)
        {
            var res = new JobSet();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Element inst in instances)
            {
                string mark = GetMark(inst);
                if (string.IsNullOrEmpty(mark))
                {
                    res.NoMark.Add((Py.Fmt("Id {0} ({1})", RevitUtil.IdValue(inst.Id), ElemName(inst)), inst));
                    continue;
                }
                string @base = L.JobBase(mark);     // the whole Mark, trimmed
                if (seen.Contains(@base))
                {
                    res.DupMarks.Add((mark, inst));
                    continue;
                }
                seen.Add(@base);
                var (zmin, zmax) = ZRange(inst);
                var job = new Job
                {
                    Inst = inst, Mark = mark, Base = @base, Centre = WorldCentre(inst),
                    Box = null, BoxNote = "-", ViewNote = "-", Zmin = zmin, Zmax = zmax,
                };
                if (Ext.Mode == CS.EXTENTS_CROP)
                {
                    job.BoxState = "none";
                }
                else
                {
                    Element sb = Py.Get(SbByName, @base, null);
                    if (sb == null || (seed != null && RevitUtil.IdValue(sb.Id) == RevitUtil.IdValue(seed.Id)))
                    {
                        job.BoxState = "create";
                    }
                    else
                    {
                        job.Box = sb;
                        bool? over = BoxOverPoint(sb, job.Centre);
                        job.BoxState = over == false ? "misplaced" : "exists";
                    }
                }
                job.ViewState = ViewNames.Contains(@base) ? "exists" : "create";
                res.Jobs.Add(job);
            }
            return res;
        }

        internal string PlanText(JobSet js)
        {
            return L.PlanText(js.Jobs.Select(j => (j.Base, j.BoxState, j.ViewState)).ToList(),
                              js.NoMark.Select(n => n.ident).ToList(),
                              js.DupMarks.Select(d => d.mark).ToList(),
                              Ext, _cutZ != null, _preferFresh,
                              SrcLevel != null ? ElemName(SrcLevel) : "?", SrcKind);
        }
    }
}
