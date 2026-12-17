using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;

using P3 = (double x, double y, double z);

namespace DCAccelerate.Lib
{
    // Revit half of lib/pymep_replace_structure.py (the pure geometry lives in
    // src/DCAccelerate.Core/Lib/ReplaceStructure.cs).
    public static partial class ReplaceStructure
    {
        // pymep_lines_to_pipes and Update Pipes take the warning swallower from this module (it re-exports pymep_revit.quiet)
        public static void Quiet(Transaction t)
        {
            RevitUtil.Quiet(t);
        }

        // ---------------------------------------------------------------------------
        // Revit API access
        // ---------------------------------------------------------------------------

        public static double? NamedDouble(Element inst, IEnumerable<string> names)
        {
            foreach (string nm in names)
            {
                try
                {
                    Parameter p = inst.LookupParameter(nm);
                    if (p != null && p.HasValue && p.StorageType == StorageType.Double)
                        return p.AsDouble();
                }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>The instance's piping System Type id, or null.</summary>
        public static ElementId SystemTypeId(Element inst)
        {
            try
            {
                Parameter p = inst.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
                if (p != null && p.StorageType == StorageType.ElementId)
                {
                    ElementId eid = p.AsElementId();
                    if (eid != null && eid != ElementId.InvalidElementId) return eid;
                }
            }
            catch (Exception) { }
            try
            {
                Parameter p = inst.LookupParameter("System Type");
                if (p != null && p.StorageType == StorageType.ElementId)
                {
                    ElementId eid = p.AsElementId();
                    if (eid != null && eid != ElementId.InvalidElementId) return eid;
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>Everything needed to rebuild one cylinder as a pipe - what ReadCylinder returns.</summary>
        public sealed class CylinderInfo
        {
            public double DiaFt { get; set; }
            public double HeightFt { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
            public double BaseZ { get; set; }
            public ElementId SystemTypeId { get; set; }
            public ElementId LevelId { get; set; }
            public string Mark { get; set; }
            public string Comments { get; set; }
        }

        /// <summary>
        /// Everything needed to rebuild one cylinder as a pipe, or null with
        /// a reason. Returns (info, null) or (null, reason).
        /// </summary>
        public static (CylinderInfo info, string reason) ReadCylinder(Element inst)
        {
            double? dia = NamedDouble(inst, DIA_NAMES);
            double? h = NamedDouble(inst, H_NAMES);
            if (dia == null || h == null)
                return (null, Py.Fmt("'{}' has no {}/{} parameter - not a DIA/H " +
                                     "cylinder",
                                     RevitUtil.SafeName(inst),
                                     dia == null ? "DIA" : "",
                                     h == null ? "H" : "").Replace("//", "/"));
            if (dia.Value <= 0 || h.Value <= 0)
                return (null, Py.Fmt("'{}' has a zero DIA or H", RevitUtil.SafeName(inst)));

            XYZ loc = null;
            try
            {
                loc = ((LocationPoint)inst.Location).Point;
            }
            catch (Exception) { }
            BoundingBoxXYZ bb = null;
            try
            {
                bb = inst.get_BoundingBox(null);
            }
            catch (Exception) { }
            double x, y;
            if (loc != null)
            {
                x = loc.X; y = loc.Y;
            }
            else if (bb != null)
            {
                x = (bb.Min.X + bb.Max.X) / 2.0;
                y = (bb.Min.Y + bb.Max.Y) / 2.0;
            }
            else
            {
                return (null, Py.Fmt("'{}' has no location", RevitUtil.SafeName(inst)));
            }
            double baseZ = bb != null ? bb.Min.Z : (loc != null ? loc.Z : 0.0);

            ElementId levelId = null;
            try
            {
                ElementId lid = inst.LevelId;
                if (lid != null && lid != ElementId.InvalidElementId) levelId = lid;
            }
            catch (Exception) { }

            Func<BuiltInParameter, string> str = bip =>
            {
                try
                {
                    Parameter p = inst.get_Parameter(bip);
                    if (p != null && p.HasValue) return p.AsString() ?? "";
                }
                catch (Exception) { }
                return "";
            };

            return (new CylinderInfo
            {
                DiaFt = dia.Value,
                HeightFt = h.Value,
                X = x,
                Y = y,
                BaseZ = baseZ,
                SystemTypeId = SystemTypeId(inst),
                LevelId = levelId,
                Mark = str(BuiltInParameter.ALL_MODEL_MARK),
                Comments = str(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS),
            }, null);
        }

        /// <summary>
        /// A PipeType to build with: the preferred one by name, else the
        /// first in the model. null when the model has no pipe types.
        /// </summary>
        public static PipeType ResolvePipeType(Document doc, string preferredName = null)
        {
            if (!string.IsNullOrEmpty(preferredName))
                foreach (Element pt in new FilteredElementCollector(doc).OfClass(typeof(PipeType)))
                    if (RevitUtil.SafeName(pt) == preferredName) return (PipeType)pt;
            foreach (Element pt in new FilteredElementCollector(doc).OfClass(typeof(PipeType)))
                return (PipeType)pt;
            return null;
        }

        public static ElementId FirstLevelId(Document doc)
        {
            foreach (Element l in new FilteredElementCollector(doc).OfClass(typeof(Level)))
                return l.Id;
            return null;
        }

        public static ElementId FirstSystemTypeId(Document doc)
        {
            foreach (Element st in new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)))
                return st.Id;
            return null;
        }

        /// <summary>One replaced cylinder: the new pipe and the size it was given.</summary>
        public sealed class ReplaceSummary
        {
            public ElementId NewId { get; set; }
            public double DiaFt { get; set; }
            public double HeightFt { get; set; }
        }

        /// <summary>
        /// The replacement itself, WITHOUT a transaction of its own: build
        /// the pipe, carry the cylinder's data over, delete the cylinder.
        /// Returns (summary, old_name, info) or raises. The caller owns the
        /// transaction, so many of these can share one.
        /// </summary>
        public static (ReplaceSummary summary, string oldName, CylinderInfo info) BuildPipe(Document doc, Element inst,
                                                                                           Element pipeType)
        {
            (CylinderInfo info, string reason) = ReadCylinder(inst);
            if (info == null) throw new ValueError(reason);

            ElementId sysId = info.SystemTypeId ?? FirstSystemTypeId(doc);
            if (sysId == null)
                throw new RuntimeError("No piping system type available to build the " +
                                       "pipe (the cylinder has none and the model " +
                                       "defines none).");
            ElementId lvlId = info.LevelId ?? FirstLevelId(doc);
            if (lvlId == null)
                throw new RuntimeError("The model has no levels - cannot create a pipe.");

            (P3 p0, P3 p1) = VerticalEndpoints(info.X, info.Y, info.BaseZ,
                                               info.HeightFt);
            // capture the name NOW - after doc.Delete + commit the instance is
            // gone and reading its .Name throws "referenced object is not valid"
            ElementId oldId = inst.Id;
            string oldName = RevitUtil.SafeName(inst);

            Pipe pipe = Pipe.Create(doc, sysId, pipeType.Id, lvlId,
                                    new XYZ(p0.x, p0.y, p0.z),
                                    new XYZ(p1.x, p1.y, p1.z));
            Parameter dp = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            if (dp != null && !dp.IsReadOnly)
                dp.Set(info.DiaFt);
            foreach ((BuiltInParameter bip, string val) in new[]
                     {
                         (BuiltInParameter.ALL_MODEL_MARK, info.Mark),
                         (BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, info.Comments),
                     })
            {
                if (string.IsNullOrEmpty(val)) continue;
                try
                {
                    Parameter q = pipe.get_Parameter(bip);
                    if (q != null && !q.IsReadOnly)
                        q.Set(val);
                }
                catch (Exception) { }
            }
            doc.Delete(oldId);

            return (new ReplaceSummary { NewId = pipe.Id, DiaFt = info.DiaFt, HeightFt = info.HeightFt },
                    oldName, info);
        }

        /// <summary>The report line of one replaced cylinder.</summary>
        public static string Line(string oldName, CylinderInfo info)
        {
            return Py.Fmt("  {} (DIA {:.0f}, H {:.0f} mm) -> pipe {:.0f} mm x {:.0f} mm " +
                          "long", oldName, RevitUtil.Ft2Mm(info.DiaFt),
                          RevitUtil.Ft2Mm(info.HeightFt), RevitUtil.Ft2Mm(info.DiaFt),
                          RevitUtil.Ft2Mm(info.HeightFt));
        }

        /// <summary>
        /// Replace ONE cylinder instance with a vertical pipe of the same
        /// diameter and length, in its own transaction. Returns a summary,
        /// or raises (transaction rolled back, original untouched).
        /// </summary>
        public static ReplaceSummary ReplaceWithPipe(Document doc, Element inst, Element pipeType,
                                                     Action<string> log = null)
        {
            var t = new Transaction(doc, Brand.Text("Replace structure with pipe"));
            RevitUtil.Quiet(t);
            t.Start();
            ReplaceSummary res;
            string oldName;
            CylinderInfo info;
            try
            {
                (res, oldName, info) = BuildPipe(doc, inst, pipeType);
                t.Commit();
            }
            catch (Exception)
            {
                t.RollBack();
                throw;
            }

            if (log != null)
                log(Line(oldName, info));
            return res;
        }

        /// <summary>What ReplaceAllWithPipes did.</summary>
        public sealed class ReplaceAllResult
        {
            public int Done { get; set; }
            public int Failed { get; set; }
            /// <summary>(cylinder name, why it was not replaced).</summary>
            public List<(string name, string error)> Failures { get; set; }
            public List<ReplaceSummary> Results { get; set; }
        }

        /// <summary>
        /// Replace EVERY cylinder in <paramref name="instances"/> in ONE
        /// transaction - one undo step, and Revit's warning dialogs are
        /// dismissed as they come, so a big selection never stops to ask.
        ///
        /// A cylinder that cannot be read or built is reported and skipped;
        /// the rest still land. Raises only when the whole transaction fails
        /// (rolled back, model untouched).
        /// </summary>
        public static ReplaceAllResult ReplaceAllWithPipes(Document doc, IEnumerable<Element> instances,
                                                           Element pipeType, Action<string> log = null)
        {
            Action<string> say = m => { if (log != null) log(m); };

            var results = new List<ReplaceSummary>();
            var failures = new List<(string name, string error)>();

            var t = new Transaction(doc, Brand.Text("Replace structures with pipes"));
            RevitUtil.Quiet(t);
            t.Start();
            try
            {
                foreach (Element inst in instances)
                {
                    string name = RevitUtil.SafeName(inst);
                    ReplaceSummary res;
                    string oldName;
                    CylinderInfo info;
                    try
                    {
                        (res, oldName, info) = BuildPipe(doc, inst, pipeType);
                    }
                    catch (Exception ex)
                    {
                        failures.Add((name, ex.Message));
                        say(Py.Fmt("  ! {} not replaced: {}", name, ex.Message));
                        continue;
                    }
                    results.Add(res);
                    say(Line(oldName, info));
                }
                t.Commit();
            }
            catch (Exception)
            {
                if (t.HasStarted() && !t.HasEnded())
                    t.RollBack();
                throw;
            }

            return new ReplaceAllResult
            {
                Done = results.Count,
                Failed = failures.Count,
                Failures = failures,
                Results = results,
            };
        }
    }
}
