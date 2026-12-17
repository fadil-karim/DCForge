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
    /// Parameters > Replicate Parameter (port of
    /// 05_Parameters.panel/ReplicateParameter.pushbutton/script.py).
    ///
    /// Workflow:
    ///   1. Pick a family TYPE from a searchable list (only its instances are used).
    ///   2. Pick a SOURCE parameter from a searchable list of that type's parameters.
    ///   3. Pick a TARGET parameter from a searchable list (writable instance params).
    ///   4. UNITS: Revit stores measured values in internal units - angles in
    ///      RADIANS, lengths in FEET - while Properties shows project units
    ///      (degrees, mm). Copying a measured value into a plain number / text
    ///      parameter therefore asks whether to write it AS SHOWN (degrees, mm -
    ///      the default; angles snap to the standard bend series 11.25 / 22.5 /
    ///      45 / 90 and 5-degree steps, other values round to 2 dp) or as the raw
    ///      internal number; copying a plain number INTO a measured parameter
    ///      asks whether that number is in the shown units (converted in) or
    ///      already internal. Measured-to-measured of the same kind copies raw,
    ///      which Revit displays correctly.
    ///   5. For every instance of that type, read the source value and write it
    ///      to the target. Storage types must be compatible; mismatches are
    ///      reported, not forced.
    ///
    /// The pure helpers (_snap_std_angle, _num_text, _is_angle_unit and the
    /// constants) live in ReplicateParameterLogic.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ReplicateParameterCommand : DcaCommand
    {
        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------

        private static string TypeLabel(Element sym)
        {
            string fam, tname;
            try
            {
                fam = ((FamilySymbol)sym).Family.Name;
            }
            catch (Exception)
            {
                fam = "?";
            }
            try
            {
                tname = sym.Name;
            }
            catch (Exception)
            {
                tname = "?";
            }
            return Py.Fmt("{0} : {1}", fam, tname);
        }

        /// <summary>A short human-readable value for preview.</summary>
        private static string ParamValueRepr(Parameter p)
        {
            try
            {
                StorageType st = p.StorageType;
                if (st == StorageType.String)
                {
                    string v = p.AsString();
                    return v != null ? v : "";
                }
                if (st == StorageType.Double)
                {
                    // what Properties shows (degrees, mm) - the raw number is
                    // radians / feet and misleads
                    try
                    {
                        string vs = p.AsValueString();
                        if (!string.IsNullOrEmpty(vs))
                            return vs;
                    }
                    catch (Exception) { }
                    return Py.Fmt("{0:.4f}", p.AsDouble());
                }
                if (st == StorageType.Integer)
                    return Py.Str(p.AsInteger());
                if (st == StorageType.ElementId)
                {
                    ElementId eid = p.AsElementId();
                    return eid != null ? Py.Str(RevitUtil.IdValue(eid)) : "";
                }
            }
            catch (Exception) { }
            return "";
        }

        /// <summary>(storage_type, value) for copying.</summary>
        private static (StorageType st, object value) ReadValue(Parameter p)
        {
            StorageType st = p.StorageType;
            if (st == StorageType.String)
                return (st, p.AsString());
            if (st == StorageType.Double)
                return (st, p.AsDouble());
            if (st == StorageType.Integer)
                return (st, p.AsInteger());
            if (st == StorageType.ElementId)
                return (st, p.AsElementId());
            return (st, null);
        }

        /// <summary>
        /// A comparable handle for the parameter's data type (spec), or
        /// null - two measured parameters of the SAME spec copy raw.
        /// </summary>
        private static (string, string)? SpecOf(Parameter p)
        {
            Definition d = p.Definition;
            // "GetDataType" (2022+), then "GetSpecTypeId" (2021)
            try
            {
                ForgeTypeId sp = d.GetDataType();
                if (sp != null && !string.IsNullOrEmpty(sp.TypeId))
                    return ("forge", sp.TypeId);
            }
            catch (Exception) { }
#if !REVIT2023_OR_GREATER
#pragma warning disable CS0618
            try
            {
                ForgeTypeId sp = d.GetSpecTypeId();
                if (sp != null && !string.IsNullOrEmpty(sp.TypeId))
                    return ("forge", sp.TypeId);
            }
            catch (Exception) { }
            try                                                 // <= 2020
            {
                return ("legacy", d.ParameterType.ToString());
            }
            catch (Exception)
            {
                return null;
            }
#pragma warning restore CS0618
#else
            // Definition.ParameterType is gone: the Python's lookup failed and it answered None
            return null;
#endif
        }

        /// <summary>
        /// The unit Properties SHOWS this parameter in (degrees, mm, ...),
        /// or null when it is unitless - a plain number, text or integer.
        /// </summary>
        private static ForgeTypeId DisplayUnit(Parameter p)
        {
            try
            {
                if (p.StorageType != StorageType.Double)
                    return null;
            }
            catch (Exception)
            {
                return null;
            }
            try                                    // Revit 2021+
            {
                ForgeTypeId u = p.GetUnitTypeId();
                if (u != null && !string.IsNullOrEmpty(u.TypeId))
                    return u;
            }
            catch (Exception) { }
            // Revit <= 2020 (p.DisplayUnitType) does not exist in any year built here
            return null;
        }

        private static string UnitLabel(ForgeTypeId unit)
        {
            try
            {
                return LabelUtils.GetLabelForUnit(unit);
            }
            catch (Exception)
            {
                // LabelUtils.GetLabelFor(DisplayUnitType) - not for a ForgeTypeId
                return "project units";
            }
        }

        private static double ToDisplay(object value, ForgeTypeId unit)
        {
            return UnitUtils.ConvertFromInternalUnits(Py.Float(value), unit);
        }

        private static double ToInternal(object value, ForgeTypeId unit)
        {
            return UnitUtils.ConvertToInternalUnits(Py.Float(value), unit);
        }

        /// <summary>p.Set(value) the way IronPython picked the overload by the value's type.</summary>
        private static void SetObj(Parameter p, object value)
        {
            if (value is string) p.Set((string)value);
            else if (value is double) p.Set((double)value);
            else if (value is int) p.Set((int)value);
            else if (value is ElementId) p.Set((ElementId)value);
            // None: IronPython could not choose between Set(str) and Set(ElementId)
            else throw new ArgumentException("Multiple targets could match: Set(ElementId), Set(str)");
        }

        /// <summary>Writes value into p; (true, null) on success. Storage types must match.</summary>
        private static (bool ok, string err) WriteValue(Parameter p, StorageType st, object value)
        {
            if (p.IsReadOnly)
                return (false, "target is read-only");
            if (p.StorageType != st)
            {
                // Allow a couple of safe coercions.
                try
                {
                    if (p.StorageType == StorageType.String)
                    {
                        if (value == null)
                            p.Set("");
                        else if (value is double)
                            p.Set(ReplicateParameterLogic.NumText(value));
                        else
                            p.Set(Py.Str(value));
                        return (true, null);
                    }
                    if (p.StorageType == StorageType.Double
                        && (st == StorageType.Integer || st == StorageType.String))
                    {
                        p.Set(Py.Float(value));
                        return (true, null);
                    }
                    if (p.StorageType == StorageType.Integer
                        && (st == StorageType.Double || st == StorageType.String))
                    {
                        p.Set(Py.RoundInt(Py.Float(value)));
                        return (true, null);
                    }
                }
                catch (Exception ex)
                {
                    return (false, Py.Fmt("type mismatch ({0})", ex.Message));
                }
                return (false, Py.Fmt("type mismatch (source {0} -> target {1})", st.ToString(), p.StorageType.ToString()));
            }
            try
            {
                if (value == null && st == StorageType.String)
                    p.Set("");
                else
                    SetObj(p, value);
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        /// <summary>{param_name: Parameter} for an instance's parameters (first of a name wins).</summary>
        private static Dictionary<string, Parameter> InstanceParams(Element inst)
        {
            var outD = new Dictionary<string, Parameter>();
            foreach (Parameter p in inst.Parameters)
            {
                string nm;
                try
                {
                    nm = p.Definition.Name;
                }
                catch (Exception)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(nm) && !outD.ContainsKey(nm))
                    outD[nm] = p;
            }
            return outD;
        }

        private sealed class TypeOption
        {
            public string Label;
            public long TypeId;
            public Element Symbol;
        }

        private sealed class PlanRow
        {
            public Element Inst;
            public Parameter SrcParam;
            public Parameter TgtParam;
            public StorageType St;
            public object Val;
            public string SrcDisp;
            public string WriteDisp;
            public string TgtOld;
        }

        // units decision - module globals in the Python
        private string _unitMode = "raw";           // raw | display | to_internal
        private ForgeTypeId _srcUnit;
        private ForgeTypeId _tgtUnit;

        /// <summary>(storage type to write as, value) after the units decision.</summary>
        private (StorageType st, object val) Convert(StorageType st, object val)
        {
            if (val == null)
                return (st, val);
            try
            {
                if (_unitMode == "display")
                {
                    // as shown in Properties: angles snap onto the standard
                    // bend series (11.25 / 22.5 / 45 / 90 print exactly so),
                    // everything else rounds to 2 dp
                    double shown = ToDisplay(val, _srcUnit);
                    if (ReplicateParameterLogic.IsAngleUnit(_srcUnit))
                        return (StorageType.Double, ReplicateParameterLogic.SnapStdAngle(shown));
                    return (StorageType.Double, Py.Round(shown, ReplicateParameterLogic.DISPLAY_DP));
                }
                if (_unitMode == "to_internal")
                    return (StorageType.Double, ToInternal(val, _tgtUnit));
            }
            catch (Exception)
            {
                return (st, val);
            }
            return (st, val);
        }

        private static string WriteDisp(StorageType st, object val)
        {
            if (val == null)
                return "";
            if (st == StorageType.Double)
                return ReplicateParameterLogic.NumText(val);
            return Py.Str(val);
        }

        protected override void Run()
        {
            Document doc = Doc;
            Output @out = Script.GetOutput();

            // -------------------------------------------------------------
            // 1) Pick the family TYPE (searchable)
            // -------------------------------------------------------------
            IList<Element> instCollector = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilyInstance))
                .WhereElementIsNotElementType()
                .ToElements();

            var instByTypeid = new Dictionary<long, List<Element>>();
            var symByTypeid = new Dictionary<long, Element>();
            foreach (Element fi in instCollector)
            {
                ElementId tid = fi.GetTypeId();
                if (tid == null || tid == ElementId.InvalidElementId)
                    continue;
                long key = RevitUtil.IdValue(tid);
                Py.SetDefault(instByTypeid, key, new List<Element>());
                instByTypeid[key].Add(fi);
                if (!symByTypeid.ContainsKey(key))
                    symByTypeid[key] = doc.GetElement(tid);
            }

            if (instByTypeid.Count == 0)
            {
                Forms.Alert("No placed family instances found in this model.", exitscript: true);
                throw Script.Exit();
            }

            var typeOptions = new List<TypeOption>();
            foreach (KeyValuePair<long, List<Element>> kv in instByTypeid)
            {
                Element sym = Py.Get(symByTypeid, kv.Key, null);
                if (sym == null)
                    continue;
                typeOptions.Add(new TypeOption
                {
                    Label = Py.Fmt("{0}   ({1} placed)", TypeLabel(sym), kv.Value.Count),
                    TypeId = kv.Key,
                    Symbol = sym,
                });
            }
            Py.Sort(typeOptions, d => d.Label.ToLowerInvariant());

            string pickedFam = Forms.SelectFromList(
                typeOptions.Select(d => d.Label).ToList(),
                title: "Select family TYPE (type to search)",
                buttonName: "Use this family type");
            if (string.IsNullOrEmpty(pickedFam))
                throw Script.Exit();

            TypeOption famChoice = null;
            foreach (TypeOption d in typeOptions)
            {
                if (d.Label == pickedFam)
                {
                    famChoice = d;
                    break;
                }
            }

            List<Element> instances = instByTypeid[famChoice.TypeId];

            // -------------------------------------------------------------
            // 2) Pick the SOURCE parameter (searchable)
            // -------------------------------------------------------------
            // Use the first instance to enumerate available parameter names.
            Element sample = instances[0];
            Dictionary<string, Parameter> sampleParams = InstanceParams(sample);
            if (sampleParams.Count == 0)
            {
                Forms.Alert("Selected family type exposes no readable instance parameters.", exitscript: true);
                throw Script.Exit();
            }

            List<string> sortedNames = Py.Sorted(sampleParams.Keys, s => s.ToLowerInvariant());
            var srcLabels = new List<string>();
            foreach (string nm in sortedNames)
            {
                Parameter p = sampleParams[nm];
                string ro = p.IsReadOnly ? " [read-only]" : "";
                srcLabels.Add(Py.Fmt("{0}   = {1}{2}", nm, ParamValueRepr(p), ro));
            }

            var labelToName = new Dictionary<string, string>();
            foreach (string nm in sampleParams.Keys)
            {
                Parameter p = sampleParams[nm];
                string ro = p.IsReadOnly ? " [read-only]" : "";
                labelToName[Py.Fmt("{0}   = {1}{2}", nm, ParamValueRepr(p), ro)] = nm;
            }

            string pickedSrc = Forms.SelectFromList(
                srcLabels,
                title: "Select SOURCE parameter to copy FROM (type to search)",
                buttonName: "Use as source");
            if (string.IsNullOrEmpty(pickedSrc))
                throw Script.Exit();
            string srcName = labelToName[pickedSrc];

            // -------------------------------------------------------------
            // 3) Pick the TARGET parameter (searchable, writable only)
            // -------------------------------------------------------------
            var tgtLabels = new List<string>();
            var tgtLabelToName = new Dictionary<string, string>();
            foreach (string nm in sortedNames)
            {
                if (nm == srcName)
                    continue;
                Parameter p = sampleParams[nm];
                if (p.IsReadOnly)
                    continue;
                string lbl = Py.Fmt("{0}   (now: {1})", nm, ParamValueRepr(p));
                tgtLabels.Add(lbl);
                tgtLabelToName[lbl] = nm;
            }

            if (tgtLabels.Count == 0)
            {
                Forms.Alert("No writable target parameters available on this family type.", exitscript: true);
                throw Script.Exit();
            }

            string pickedTgt = Forms.SelectFromList(
                tgtLabels,
                title: "Select TARGET parameter to write TO (type to search)",
                buttonName: "Use as target");
            if (string.IsNullOrEmpty(pickedTgt))
                throw Script.Exit();
            string tgtName = tgtLabelToName[pickedTgt];

            // -------------------------------------------------------------
            // 3b) UNITS - degrees or radians, mm or feet?
            // -------------------------------------------------------------
            // Revit keeps measured values in INTERNAL units (angles in radians,
            // lengths in feet); Properties shows PROJECT units (degrees, mm). A
            // measured value copied into a plain number / text parameter would
            // land as radians unless converted, so ask - as shown is the default.
            Parameter srcP = sampleParams[srcName];
            Parameter tgtP = sampleParams[tgtName];
            _srcUnit = DisplayUnit(srcP);
            _tgtUnit = DisplayUnit(tgtP);
            (string, string)? srcSpec = SpecOf(srcP), tgtSpec = SpecOf(tgtP);
            bool sameMeasure = _srcUnit != null && _tgtUnit != null &&
                               srcSpec != null && srcSpec.Equals(tgtSpec);

            _unitMode = "raw";
            string unitNote = "";
            if (_srcUnit != null && !sameMeasure)
            {
                string lbl = UnitLabel(_srcUnit);
                string kind = tgtP.StorageType == StorageType.String ? "TEXT"
                            : tgtP.StorageType == StorageType.Integer ? "whole-number"
                            : tgtP.StorageType == StorageType.Double ? "plain number"
                            : "plain";
                string choice = Forms.Alert(
                    Py.Fmt("'{0}' is a MEASURED value - Properties shows it in {1}, but " +
                           "Revit stores it internally in other units (angles in radians, " +
                           "lengths in feet).\n\n'{2}' is a {3} parameter. Which number " +
                           "should it receive?", srcName, lbl, tgtName, kind),
                    new[] { Py.Fmt("As shown ({0})", lbl), "Raw internal value", "Cancel" },
                    title: "Units");
                if (string.IsNullOrEmpty(choice) || choice == "Cancel")
                    throw Script.Exit();
                if (Py.StartsWith(choice, "As shown"))
                {
                    _unitMode = "display";
                    unitNote = Py.Fmt("converted to {0} (as shown in Properties)", lbl);
                }
                else
                {
                    unitNote = "raw internal value (radians / feet)";
                }
            }
            else if (_tgtUnit != null && _srcUnit == null &&
                     (srcP.StorageType == StorageType.Double ||
                      srcP.StorageType == StorageType.Integer ||
                      srcP.StorageType == StorageType.String))
            {
                string lbl = UnitLabel(_tgtUnit);
                string choice = Forms.Alert(
                    Py.Fmt("'{0}' is a MEASURED parameter shown in {1}; '{2}' is a plain " +
                           "value.\n\nIs that plain value written in {1} (it will be " +
                           "converted into Revit's internal units), or is it already an " +
                           "internal value (radians / feet)?", tgtName, lbl, srcName),
                    new[] { Py.Fmt("It is in {0}", lbl), "Already internal", "Cancel" },
                    title: "Units");
                if (string.IsNullOrEmpty(choice) || choice == "Cancel")
                    throw Script.Exit();
                if (Py.StartsWith(choice, "It is in"))
                {
                    _unitMode = "to_internal";
                    unitNote = Py.Fmt("read as {0}, converted to internal units", lbl);
                }
                else
                {
                    unitNote = "taken as an internal value";
                }
            }
            else if (sameMeasure)
            {
                unitNote = "same kind of measure - copied as is";
            }

            // -------------------------------------------------------------
            // 4) Build plan + preview
            // -------------------------------------------------------------
            var plan = new List<PlanRow>();
            var skipped = new List<(long id, string why)>();
            foreach (Element fi in instances)
            {
                Dictionary<string, Parameter> @params = InstanceParams(fi);
                Parameter sp = Py.Get(@params, srcName, null);
                Parameter tp = Py.Get(@params, tgtName, null);
                if (sp == null || tp == null)
                {
                    skipped.Add((RevitUtil.IdValue(fi.Id), "missing source or target param"));
                    continue;
                }
                var read = ReadValue(sp);
                var conv = Convert(read.st, read.value);
                plan.Add(new PlanRow
                {
                    Inst = fi,
                    SrcParam = sp,
                    TgtParam = tp,
                    St = conv.st,
                    Val = conv.val,
                    SrcDisp = ParamValueRepr(sp),
                    WriteDisp = WriteDisp(conv.st, conv.val),
                    TgtOld = ParamValueRepr(tp),
                });
            }

            if (plan.Count == 0)
            {
                Forms.Alert("No instances had both parameters.", exitscript: true);
                throw Script.Exit();
            }

            @out.PrintMd("### Copy parameter preview");
            @out.PrintMd(Py.Fmt("**Family type:** {0}", TypeLabel(famChoice.Symbol)));
            @out.PrintMd(Py.Fmt("**Copy:** `{0}`  ->  `{1}`  on {2} instance(s)",
                srcName, tgtName, plan.Count));
            if (unitNote.Length > 0)
                @out.PrintMd(Py.Fmt("**Units:** {0}", unitNote));

            var rows = new List<object[]>();
            foreach (PlanRow r in Py.Slice(plan, 0, 200))
            {
                rows.Add(new object[] { Py.Str(RevitUtil.IdValue(r.Inst.Id)), r.SrcDisp,
                                        r.WriteDisp, r.TgtOld });
            }
            @out.PrintTable(
                rows,
                new[] { "Element Id", "Source (as shown)", "Value to write",
                        "Target value (current)" });
            if (plan.Count > 200)
                @out.PrintMd(Py.Fmt("_Showing first 200 of {0}._", plan.Count));
            if (skipped.Count > 0)
                @out.PrintMd(Py.Fmt("**{0} instance(s) skipped** (missing a parameter).", skipped.Count));

            if (!Forms.Alert(
                    Py.Fmt("Copy '{0}' into '{1}' for {2} instance(s)?{3}",
                        srcName, tgtName, plan.Count,
                        unitNote.Length > 0 ? Py.Fmt("\n\nUnits: {0}.", unitNote) : ""),
                    yes: true, no: true))
                throw Script.Exit();

            // -------------------------------------------------------------
            // 5) Apply
            // -------------------------------------------------------------
            int written = 0;
            var errors = new List<string>();
            using (var t = new Transaction(doc, Brand.Text("Copy parameter value")))
            {
                t.Start();
                try
                {
                    foreach (PlanRow r in plan)
                    {
                        var res = WriteValue(r.TgtParam, r.St, r.Val);
                        if (res.ok)
                            written += 1;
                        else
                            errors.Add(Py.Fmt("Id {0}: {1}", RevitUtil.IdValue(r.Inst.Id), res.err));
                    }
                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    Forms.Alert(Py.Fmt("Transaction failed, no changes made:\n{0}", ex.Message),
                                exitscript: true);
                    throw Script.Exit();
                }
            }

            @out.PrintMd(Py.Fmt("**Done. Wrote {0} of {1} instances.**", written, plan.Count));
            if (errors.Count > 0)
            {
                @out.PrintMd(Py.Fmt("**{0} errors:**", errors.Count));
                foreach (string e in Py.Slice(errors, 0, 50))
                    @out.PrintMd("- " + e);
                if (errors.Count > 50)
                    @out.PrintMd(Py.Fmt("_...and {0} more._", errors.Count - 50));
            }
        }
    }
}
