using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Manhole Plan > Export Manholes (port of
    /// 10_ManholePlan.panel/ExportManholes.pushbutton/script.py) - the
    /// manhole family's named reference planes and every placed instance's
    /// transform to a JSON file for the Manhole Plan drawing board.
    ///
    /// WHAT it writes (millimetres; the web tool's importer depends on the
    /// shape, see ManholeExport):
    ///   * per family carrying the plane convention: the planes named a1-a7,
    ///     b1-b7, z1-z6 and (axis)_conduit_boundary_1/2, each with its normal,
    ///     its signed offset from the family origin along that normal and a
    ///     point on it;
    ///   * per placed instance: element id, Mark, type name, origin, family X
    ///     and Y axes, rotation of the family X axis in project XY, mirrored,
    ///     and the Yes/No obstacle flags; per family the same flags'
    ///     defaults, read from the family document.
    ///
    /// WHERE it runs:
    ///   * In a PROJECT: every distinct placed family is opened once with
    ///     EditFamily (in-place and non-editable families skipped, the family
    ///     document always closed without saving); the ones that carry at
    ///     least one wanted plane are written with all their instances.
    ///   * In a FAMILY document: that family's planes with an empty instance
    ///     list.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ExportManholesCommand : DcaCommand
    {
        private Output _output;
        private Document _doc;

        protected override void Run()
        {
            Output output = Script.GetOutput();
            _output = output;
            _doc = Doc;

            output.PrintMd("### Export Manholes");

            string modelPath;
            try
            {
                modelPath = _doc.PathName ?? "";
            }
            catch (Exception)
            {
                modelPath = "";
            }
            string initDir = modelPath.Length > 0 ? ExportManholesLogic.DirName(modelPath) : "";
            string path = Forms.SaveFile(fileExt: "json",
                                         defaultName: ManholeExport.DefaultFileName(NameOfDoc()),
                                         initDir: initDir);
            if (string.IsNullOrEmpty(path)) throw Script.Exit();
            path = ManholeExport.EnsureJsonExt(path);

            bool isFamily;
            try
            {
                isFamily = _doc.IsFamilyDocument;
            }
            catch (Exception)
            {
                isFamily = false;
            }

            List<JObj> families = isFamily ? CollectFamily() : CollectProject();
            JObj data = ManholeExport.ExportDocument(modelPath.Length > 0 ? modelPath : NameOfDoc(), families);
            var kept = (JArr)data["families"];
            int nInstances = 0;
            foreach (object f in kept) nInstances += ((JArr)((JObj)f)["instances"]).Count;

            if (kept.Count > 0)
            {
                PyFile.Write(path, Py.Fmt("{0}", Json.Dumps(data, indent: 2)));
                output.PrintMd(Py.Fmt("Written: `{0}`", path));
            }
            else
            {
                output.PrintMd(Py.Fmt("No family carries the plane convention - nothing " +
                                      "written. Expected planes: {0}.", ManholeExport.EXPECTED_PLANES));
            }

            Forms.Alert(ManholeExport.SummaryText(kept.Count, nInstances, path, familyDoc: isFamily),
                        title: "Export Manholes");
        }

        // ---------------------------------------------------------------------
        // Version shims
        // ---------------------------------------------------------------------

        private static double ToMm(double v)
        {
            try
            {
                return Py.Round(UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.Millimeters), 2);
            }
            catch (Exception)
            {
                return ManholeExport.FeetToMm(v);
            }
        }

        private static long Eid(ElementId elementId)
        {
            return RevitUtil.IdValue(elementId);
        }

        private static string Name(Element el)
        {
            // el.Name, then Element.Name read through the base class - one and the same property in C#
            try
            {
                string n = el.Name;
                if (!string.IsNullOrEmpty(n)) return Py.Fmt("{0}", n);
            }
            catch (Exception)
            {
            }
            try
            {
                return Py.Fmt("{0}", ((Element)el).Name);
            }
            catch (Exception)
            {
                return "";
            }
        }

        private static (double X, double Y, double Z) Xyz(XYZ p)
        {
            return (p.X, p.Y, p.Z);
        }

        /// <summary>
        /// (origin, normal) of a reference plane. The Python fell back to the
        /// bubble end and Normal where GetPlane() is missing (an
        /// AttributeError on pre-2018 builds); every supported Revit has it.
        /// </summary>
        private static ((double X, double Y, double Z) Origin, (double X, double Y, double Z) Normal) PlaneGeometry(ReferencePlane rp)
        {
            Plane pl = rp.GetPlane();
            return (Xyz(pl.Origin), Xyz(pl.Normal));
        }

        // ---------------------------------------------------------------------
        // Records
        // ---------------------------------------------------------------------
        private List<JObj> PlaneRecords(Document famdoc)
        {
            var res = new List<JObj>();
            foreach (ReferencePlane rp in new FilteredElementCollector(famdoc).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>())
            {
                string name = Name(rp);
                if (!ManholeExport.PlaneWanted(name)) continue;
                ((double X, double Y, double Z) Origin, (double X, double Y, double Z) Normal) g;
                try
                {
                    g = PlaneGeometry(rp);
                }
                catch (Exception ex)
                {
                    _output.PrintMd(Py.Fmt("- plane '{0}': could not read its geometry " +
                                           "({1})", name, ex.Message));
                    continue;
                }
                res.Add(ManholeExport.PlaneRecord(name, g.Origin, g.Normal, ToMm));
            }
            return ManholeExport.SortPlanes(res);
        }

        /// <summary>{parameter name: int | None} of the instance's obstacle flags.</summary>
        private static JObj ObstacleValues(Element inst)
        {
            var res = new JObj();
            List<Parameter> ps;
            try
            {
                ps = inst.Parameters.Cast<Parameter>().ToList();
            }
            catch (Exception)
            {
                return res;
            }
            foreach (Parameter p in ps)
            {
                string name;
                try
                {
                    name = p.Definition.Name;
                }
                catch (Exception)
                {
                    continue;
                }
                if (ManholeExport.ParamKey(name) == null) continue;
                try
                {
                    res[name] = p.HasValue ? (object)p.AsInteger() : null;
                }
                catch (Exception)
                {
                    res[name] = null;
                }
            }
            return res;
        }

        /// <summary>
        /// {parameter name: int | None} of the family's obstacle flag
        /// defaults - the "(default)" column of the Family Types dialog.
        /// </summary>
        private static JObj ObstacleDefaults(Document famdoc)
        {
            var res = new JObj();
            FamilyType current;
            List<FamilyParameter> fparams;
            try
            {
                FamilyManager fm = famdoc.FamilyManager;
                current = fm.CurrentType;
                fparams = fm.Parameters.Cast<FamilyParameter>().ToList();
            }
            catch (Exception)
            {
                return res;
            }
            foreach (FamilyParameter fp in fparams)
            {
                string name;
                try
                {
                    name = fp.Definition.Name;
                }
                catch (Exception)
                {
                    continue;
                }
                if (ManholeExport.ParamKey(name) == null) continue;
                try
                {
                    int? v = current != null && current.HasValue(fp) ? current.AsInteger(fp) : null;
                    res[name] = v.HasValue ? (object)v.Value : null;
                }
                catch (Exception)
                {
                    res[name] = null;
                }
            }
            return res;
        }

        private static JObj InstanceRecord(FamilyInstance inst)
        {
            Transform t = inst.GetTransform();
            string mark = null;
            try
            {
                Parameter p = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                if (p != null && p.HasValue) mark = p.AsString();
            }
            catch (Exception)
            {
                mark = null;
            }
            bool mirrored;
            try
            {
                mirrored = inst.Mirrored;
            }
            catch (Exception)
            {
                mirrored = false;
            }
            return ManholeExport.InstanceRecord(Eid(inst.Id), mark, Name(inst.Symbol),
                                                Xyz(t.Origin), Xyz(t.BasisX), Xyz(t.BasisY),
                                                mirrored, ToMm, ObstacleValues(inst));
        }

        /// <summary>Why a family is not opened: in-place, not editable, or annotation.</summary>
        private static string SkipReason(Family fam)
        {
            try
            {
                if (fam.IsInPlace) return "in-place";
            }
            catch (Exception)
            {
            }
            try
            {
                if (!fam.IsEditable) return "not editable";
            }
            catch (Exception)
            {
                return "not editable";
            }
            try
            {
                Category cat = fam.FamilyCategory;
                if (cat != null && cat.CategoryType == CategoryType.Annotation) return "annotation";
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>
        /// (wanted planes, obstacle flag defaults) of a loadable family, read
        /// from its own document which is always closed again without saving.
        /// </summary>
        private (List<JObj> Planes, JObj Defaults) FamilyPlanes(Family fam)
        {
            Document famdoc = _doc.EditFamily(fam);
            try
            {
                return (PlaneRecords(famdoc), ObstacleDefaults(famdoc));
            }
            finally
            {
                try
                {
                    famdoc.Close(false);
                }
                catch (Exception)
                {
                }
            }
        }

        // ---------------------------------------------------------------------
        // Collect
        // ---------------------------------------------------------------------

        /// <summary>The family records, opening each distinct family once.</summary>
        private List<JObj> CollectProject()
        {
            List<FamilyInstance> instances = new FilteredElementCollector(_doc)
                .OfClass(typeof(FamilyInstance))
                .WhereElementIsNotElementType()
                .Cast<FamilyInstance>().ToList();
            var byFamily = new Dictionary<long, (Family Fam, List<FamilyInstance> Insts)>();
            var order = new List<long>();
            foreach (FamilyInstance inst in instances)
            {
                Family fam;
                long key;
                try
                {
                    fam = inst.Symbol.Family;
                    key = Eid(fam.Id);
                }
                catch (Exception)
                {
                    continue;
                }
                if (!byFamily.ContainsKey(key))
                {
                    byFamily[key] = (fam, new List<FamilyInstance>());
                    order.Add(key);
                }
                byFamily[key].Insts.Add(inst);
            }
            _output.PrintMd(Py.Fmt("**{0}** placed instance(s) in **{1}** family(ies) - " +
                                   "opening each family once to look for the planes.",
                                   instances.Count, order.Count));
            var found = new List<JObj>();
            int skipped = 0;
            int failed = 0;
            for (int i = 0; i < order.Count; i++)
            {
                (Family fam, List<FamilyInstance> insts) = byFamily[order[i]];
                string fname = Name(fam);
                try
                {
                    _output.UpdateProgress(i + 1, order.Count);
                }
                catch (Exception)
                {
                }
                string why = SkipReason(fam);
                if (!string.IsNullOrEmpty(why))
                {
                    skipped += 1;
                    continue;
                }
                List<JObj> planes;
                JObj defaults;
                try
                {
                    (planes, defaults) = FamilyPlanes(fam);
                }
                catch (Exception ex)
                {
                    failed += 1;
                    _output.PrintMd(Py.Fmt("- '{0}': could not be opened ({1})", fname, ex.Message));
                    continue;
                }
                if (planes.Count == 0) continue;
                var records = new List<JObj>();
                foreach (FamilyInstance inst in insts)
                {
                    try
                    {
                        records.Add(InstanceRecord(inst));
                    }
                    catch (Exception ex)
                    {
                        _output.PrintMd(Py.Fmt("- '{0}' instance {1}: skipped ({2})", fname, Eid(inst.Id), ex.Message));
                    }
                }
                _output.PrintMd(Py.Fmt("- **{0}**: {1} plane(s), {2} instance(s)", fname, planes.Count, records.Count));
                found.Add(ManholeExport.FamilyRecord(fname, planes, records, defaults));
            }
            if (skipped != 0)
            {
                _output.PrintMd(Py.Fmt("- {0} family(ies) skipped (in-place, not editable " +
                                       "or annotation)", skipped));
            }
            if (failed != 0)
                _output.PrintMd(Py.Fmt("- {0} family(ies) could not be opened", failed));
            return found;
        }

        private List<JObj> CollectFamily()
        {
            List<JObj> planes = PlaneRecords(_doc);
            _output.PrintMd(Py.Fmt("Family document **{0}**: {1} wanted plane(s).", NameOfDoc(), planes.Count));
            if (planes.Count == 0) return new List<JObj>();
            return new List<JObj> { ManholeExport.FamilyRecord(NameOfDoc(), planes, new JObj[0], ObstacleDefaults(_doc)) };
        }

        private string NameOfDoc()
        {
            try
            {
                return Py.Fmt("{0}", _doc.Title);
            }
            catch (Exception)
            {
                return "family";
            }
        }
    }
}
