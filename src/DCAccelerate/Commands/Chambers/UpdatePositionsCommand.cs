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
    /// Chamber Sections > Update Section Positions
    ///
    /// Reads the per-project chamber-section association JSON (written by
    /// Create Sections and Match Sections) and moves/rotates each section view
    /// back to its stored position relative to its chamber. Use after a
    /// chamber has been moved or rotated so its sections follow.
    ///
    /// Chamber re-find order: Mark first, then ElementId backup.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class UpdatePositionsCommand : DcaCommand
    {
        private const double MM_PER_FOOT = 304.8;

        // one entry of the plan: a section, its chamber and where the section belongs
        private sealed class PlanItem
        {
            public View View;
            public Element Chamber;
            public string How;
            public XYZ TargetOrigin;
            public double TargetAngle;
            public double MoveMm;
            public double RotDeg;
            public string Name;
            public object Mark;
        }

        // ---------------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------------
        private static string GetMark(Element inst)
        {
            Parameter p = inst.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            if (p != null)
            {
                string v = p.AsString();
                if (!string.IsNullOrEmpty(v)) return Py.Strip(v);
            }
            return null;
        }

        // Mark -> list of family instances carrying that Mark.
        private Dictionary<string, List<FamilyInstance>> BuildMarkIndex()
        {
            var idx = new Dictionary<string, List<FamilyInstance>>(StringComparer.Ordinal);
            IList<Element> coll = new FilteredElementCollector(Doc)
                .OfClass(typeof(FamilyInstance))
                .WhereElementIsNotElementType()
                .ToElements();
            foreach (Element el in coll)
            {
                var fi = (FamilyInstance)el;
                if (!(fi.Location is LocationPoint)) continue;
                string m = GetMark(fi);
                if (string.IsNullOrEmpty(m)) continue;
                List<FamilyInstance> list;
                if (!idx.TryGetValue(m, out list))
                {
                    list = new List<FamilyInstance>();
                    idx[m] = list;
                }
                list.Add(fi);
            }
            return idx;
        }

        // make_id(n): an id too big for this Revit raised in the Python as well
        private static ElementId MakeId(long n)
        {
#if !REVIT2024_OR_GREATER
            if (n < int.MinValue || n > int.MaxValue)
                throw new OverflowException("long int too large to convert to int");
#endif
            return RevitUtil.MakeId(n);
        }

        // make_id(value) for a chamber_eid out of the links file: a whole number as
        // it stands, a float cut like int(), text read like int(text); anything else
        // raised in the Python too.
        private static ElementId StoredId(object value)
        {
            if (value is long) return MakeId((long)value);
            if (value is bool) return MakeId((bool)value ? 1L : 0L);
            if (value is double)
            {
                double d = (double)value;
                if (double.IsNaN(d)) throw new ValueError("cannot convert float NaN to integer");
                d = Math.Truncate(d);
                if (double.IsInfinity(d) || d < -9.2233720368547758E+18 || d >= 9.2233720368547758E+18)
                    throw new OverflowException("cannot convert float to an id");
                return MakeId((long)d);
            }
            long n;
            if (value is string && TryWhole((string)value, out n)) return MakeId(n);
            if (value is string) Py.Long((string)value);     // raises IronPython's ValueError
            throw new ValueError("invalid literal for int() with base 10: " + Py.Repr(value));
        }

        // int(text): false where Python raises ValueError. Digits beyond 64 bits made
        // a long in the Python, which make_id then failed on - raised here as well.
        private static bool TryWhole(string text, out long n)
        {
            if (Py.TryInt(text, out n)) return true;
            string t = Py.Strip(text ?? "");
            int start = t.Length > 0 && (t[0] == '+' || t[0] == '-') ? 1 : 0;
            if (t.Length > start && t.Skip(start).All(c => c >= '0' && c <= '9'))
                throw new OverflowException("long int too large to convert to an id");
            return false;
        }

        // id_value(fi.Id) == eid, as Python compares a whole number with a stored value
        private static bool SameId(long id, object eid)
        {
            if (eid is long) return id == (long)eid;
            if (eid is bool) return id == ((bool)eid ? 1L : 0L);
            if (eid is double)
            {
                double d = (double)eid;
                return d == Math.Truncate(d) && d >= -9.2233720368547758E+18 && d < 9.2233720368547758E+18 &&
                       id == (long)d;
            }
            return false;
        }

        // Try Mark first; if unique, use it. Else fall back to stored ElementId.
        private (Element chamber, string how) FindChamber(JObj rec, Dictionary<string, List<FamilyInstance>> markIndex)
        {
            object mark = rec.Get("chamber_mark");
            if (Py.Truthy(mark))
            {
                // a list or a dict cannot be looked up in the Python's dict either
                if (!(mark is string) && (mark is System.Collections.IEnumerable))
                    throw new InvalidOperationException("unhashable type: " + Py.Repr(mark));
                List<FamilyInstance> hits;
                if (!(mark is string) || !markIndex.TryGetValue((string)mark, out hits))
                    hits = new List<FamilyInstance>();
                if (hits.Count == 1) return (hits[0], "mark");
                if (hits.Count > 1)
                {
                    // Ambiguous mark; fall through to ElementId to disambiguate.
                    object stored = rec.Get("chamber_eid");
                    if (stored != null)
                    {
                        foreach (FamilyInstance fi in hits)
                            if (SameId(RevitUtil.IdValue(fi.Id), stored)) return (fi, "mark+eid");
                    }
                    // Still ambiguous: return null so it is reported, not guessed.
                    return (null, "ambiguous-mark");
                }
            }
            object eid = rec.Get("chamber_eid");
            if (eid != null)
            {
                var el = Doc.GetElement(StoredId(eid)) as FamilyInstance;
                if (el != null) return (el, "eid");
            }
            return (null, "not-found");
        }

        // Delegate to the shared helper, which tries MoveElement/RotateElement and
        // measures what actually happened. Returns (ok, message, achieved).
        private static (bool ok, string message, ChamberLinks.Achieved achieved) MoveSection(
            View view, XYZ targetOrigin, double targetAngle)
        {
            return ChamberLinks.SetSectionPose(view, targetOrigin, targetAngle);
        }

        protected override void Run()
        {
            Document doc = Doc;
            Output output = Script.GetOutput();

            // ---------------------------------------------------------------------------
            // Load associations
            // ---------------------------------------------------------------------------
            JObj data;
            try
            {
                data = ChamberLinks.LoadLinks(doc);
            }
            catch (ChamberLinks.LinksReadError ex)
            {
                Forms.Alert(Py.Fmt(
                    "The chamber-section links file exists but is unreadable or " +
                    "corrupt:\n\n{0}\n\nNothing was changed. Fix or delete the file, " +
                    "then re-associate the sections (Create Sections / Match Sections) " +
                    "and run again.", ex.Message),
                    exitscript: true);
                throw Script.Exit();
            }
            if (data.Count == 0)
            {
                Forms.Alert(
                    "No stored associations found for this model.\n\n" +
                    "Run 'Create Sections' (auto-associates) or 'Match Sections' first.",
                    exitscript: true);
                throw Script.Exit();
            }

            Dictionary<string, List<FamilyInstance>> markIndex = BuildMarkIndex();

            // Resolve each record to (view, chamber, target pose) before applying.
            var plan = new List<PlanItem>();
            var missingSection = new List<object>();
            var missingChamber = new List<(object name, object mark, string how)>();
            int badRecords = 0;
            foreach (KeyValuePair<string, object> kv in data)
            {
                string sidStr = kv.Key;
                var rec = kv.Value as JObj;
                if (rec == null)
                {
                    badRecords += 1;
                    continue;
                }
                long sid;
                if (!TryWhole(sidStr, out sid))
                {
                    badRecords += 1;
                    continue;
                }
                var view = doc.GetElement(MakeId(sid)) as ViewSection;
                if (view == null)
                {
                    missingSection.Add(rec.Get("section_name", sidStr));
                    continue;
                }

                var found = FindChamber(rec, markIndex);
                Element chamber = found.chamber;
                string how = found.how;
                if (chamber == null)
                {
                    missingChamber.Add((rec.Get("section_name", sidStr), rec.Get("chamber_mark", ""), how));
                    continue;
                }

                var tp = ChamberLinks.TargetPoseFromRecord(rec, chamber);
                if (tp == null)
                {
                    missingChamber.Add((rec.Get("section_name", sidStr), rec.Get("chamber_mark", ""), "bad-record"));
                    continue;
                }
                XYZ targetOrigin = tp.Value.targetOrigin;
                double targetAngle = tp.Value.targetAngle;

                // Current vs target delta for preview.
                XYZ cur = ChamberLinks.SectionOrigin(view);
                double dft = Math.Pow(Math.Pow(targetOrigin.X - cur.X, 2) +
                                      Math.Pow(targetOrigin.Y - cur.Y, 2) +
                                      Math.Pow(targetOrigin.Z - cur.Z, 2), 0.5);
                double dang = Py.Degrees(targetAngle - ChamberLinks.SectionAngleFromCrop(view));
                while (dang > 180.0) dang -= 360.0;
                while (dang < -180.0) dang += 360.0;

                plan.Add(new PlanItem
                {
                    View = view,
                    Chamber = chamber,
                    How = how,
                    TargetOrigin = targetOrigin,
                    TargetAngle = targetAngle,
                    MoveMm = dft * MM_PER_FOOT,
                    RotDeg = dang,
                    Name = view.Name,
                    Mark = rec.Get("chamber_mark", ""),
                });
            }

            if (plan.Count == 0)
            {
                string msg = "Nothing to update.";
                if (missingSection.Count > 0)
                    msg += Py.Fmt("\n\n{0} stored section(s) no longer exist.", missingSection.Count);
                if (missingChamber.Count > 0)
                    msg += Py.Fmt("\n\n{0} chamber(s) could not be re-found.", missingChamber.Count);
                Forms.Alert(msg, exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------------------
            // Preview
            // ---------------------------------------------------------------------------
            output.PrintMd("### Update section positions - preview");
            var rows = new List<List<object>>();
            foreach (PlanItem r in plan)
            {
                rows.Add(new List<object>
                {
                    r.Name,
                    Py.Truthy(r.Mark) ? r.Mark : "<no mark>",
                    r.How,
                    Py.Fmt("{0:.0f} mm", r.MoveMm),
                    Py.Fmt("{0:.1f} deg", r.RotDeg),
                });
            }
            output.PrintTable(
                rows,
                new[] { "Section", "Chamber Mark", "Found by", "Will move", "Will rotate" });
            if (missingSection.Count > 0)
                output.PrintMd(Py.Fmt("**{0} stored section(s) no longer exist** (skipped).", missingSection.Count));
            if (missingChamber.Count > 0)
            {
                output.PrintMd(Py.Fmt("**{0} chamber(s) not re-found** (skipped):", missingChamber.Count));
                foreach (var miss in missingChamber.Take(20))
                    output.PrintMd(Py.Fmt("- {0}  (mark '{1}', {2})", miss.name, miss.mark, miss.how));
            }
            if (badRecords != 0)
            {
                output.PrintMd(Py.Fmt("**{0} malformed record(s) in the links file** " +
                                      "(skipped).", badRecords));
            }

            if (!Forms.Alert(
                    Py.Fmt("Reposition {0} section(s) to match their chambers?", plan.Count),
                    yes: true, no: true))
            {
                throw Script.Exit();
            }

            // ---------------------------------------------------------------------------
            // Apply
            // ---------------------------------------------------------------------------
            int moved = 0;
            var errors = new List<string>();
            var diagRows = new List<List<object>>();
            using (var t = new Transaction(doc, Brand.Text("Update section positions")))
            {
                t.Start();
                try
                {
                    foreach (PlanItem r in plan)
                    {
                        try
                        {
                            var res = MoveSection(r.View, r.TargetOrigin, r.TargetAngle);
                            ChamberLinks.Achieved ach = res.achieved;
                            if (res.ok) moved += 1;
                            else errors.Add(Py.Fmt("{0}: {1}", r.Name, res.message));
                            diagRows.Add(new List<object>
                            {
                                r.Name,
                                Py.Fmt("{0:.0f}", ach.MovedMm),
                                Py.Fmt("{0:.0f}", ach.MissMm),
                                Py.Fmt("{0:.1f}", ach.RotatedDeg),
                                ach.Method,
                            });
                        }
                        catch (Exception ex)
                        {
                            errors.Add(Py.Fmt("{0}: {1}", r.Name, ex.Message));
                            diagRows.Add(new List<object> { r.Name, "-", "-", "-", Py.Pct("EXCEPTION: %s", ex.Message) });
                        }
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

            output.PrintMd(Py.Fmt("**Done. Repositioned {0} of {1} section(s).**", moved, plan.Count));

            // Diagnostic: what actually happened to each section (achieved move/rotate and
            // which API method was used). This is how we tell if the move really took.
            output.PrintMd("#### What actually moved");
            output.PrintTable(
                diagRows,
                new[] { "Section", "Moved (mm)", "Off target (mm)", "Rotated (deg)", "Method" });

            if (errors.Count > 0)
            {
                output.PrintMd(Py.Fmt("**{0} not fully placed:**", errors.Count));
                foreach (string e in errors.Take(50))
                    output.PrintMd("- " + e);
            }
        }
    }
}
