using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    // 2. One section: analyse + dimension (inside the caller's transaction)
    public sealed partial class DimensionSectionCommand
    {
        // the result dict of one section: view, strings, made, notes, chamber
        private sealed class ViewResult
        {
            public string View;
            public List<string> Strings = new List<string>();
            public int Made;
            public List<string> Notes = new List<string>();
            public string Chamber = "";
        }

        // (el, cross point) of one run
        private struct Duct
        {
            public Element El;
            public XYZ C;

            public Duct(Element el, XYZ c)
            {
                El = el;
                C = c;
            }
        }

        private ViewResult DimensionView(View v, DimensionType dimType, IList<JObj> rules)
        {
            var res = new ViewResult { View = ElemName(v) };
            XYZ right = v.RightDirection;
            XYZ up = v.UpDirection;
            XYZ viewDir = v.ViewDirection;
            XYZ planeOrigin = v.Origin;

            Func<XYZ, double> alongRight = pt => pt.X * right.X + pt.Y * right.Y + pt.Z * right.Z;
            Func<XYZ, double> alongUp = pt => pt.X * up.X + pt.Y * up.Y + pt.Z * up.Z;

            FamilyInstance chamber = FindChamber(v);
            res.Chamber = chamber != null ? ElemName(chamber) : "";

            // The chamber's extent the strings are placed off: its outermost
            // named reference planes where this view can dimension them, else its
            // box. Worked out once per view.
            (double minR, double maxR, double minU, double maxU)? ext = null;
            Func<double, double, XYZ> at = null;
            if (chamber != null)
            {
                var box = VisibleExtent(v, chamber, alongRight, alongUp);
                at = FrameAt(chamber, alongRight, alongUp, right, up);
                if (box != null && at != null && rules != null && rules.Count > 0)
                {
                    var e = PlaneExtent(v, chamber, alongRight, alongUp, right, up, at, box.Value);
                    ext = (e.minR, e.maxR, e.minU, e.maxU);
                    if (e.howR != "planes" || e.howU != "planes")
                        res.Notes.Add(DimensionSectionLogic.ExtentNote(e.howR, e.howU));
                }
                else if (box != null)
                {
                    ext = box;
                }
            }

            // One string per rule, in list order; strings on the same side of the
            // chamber stack outward through the slot counters.
            var slots = new Dictionary<string, int>
            {
                { "vertical", 0 }, { "horizontal", 0 }, { "pipe_col", 0 }, { "pipe_row", 0 },
            };
            foreach (JObj raw in rules ?? new List<JObj>())
            {
                JObj rule = ChamberSections.NormaliseRule(raw);
                if (rule == null) continue;
                string text;
                int n;
                if ((string)rule["kind"] == ChamberSections.RULE_PIPES)
                {
                    var r = DimensionPipes(v, dimType, chamber, rule, alongRight, alongUp, right, up,
                                           planeOrigin, viewDir, slots, res.Notes);
                    text = r.text;
                    n = r.made;
                }
                else
                {
                    text = DimensionRule(v, dimType, chamber, rule, alongRight, alongUp, right, up, slots, ext, at);
                    n = Py.In(": created", text) ? 1 : 0;
                }
                res.Strings.Add(text);
                res.Made += n;
            }
            return res;
        }

        private Dimension NewDim(View v, Line line, ReferenceArray arr, DimensionType dimType)
        {
            if (dimType != null) return Doc.Create.NewDimension(v, line, arr, dimType);
            return Doc.Create.NewDimension(v, line, arr);
        }

        // The centreline strings for one rule, placed close to the bank of
        // runs: the column spacing string just above its top run, the row
        // spacing string just left of its leftmost run (10 mm on paper, times
        // the scale; further rules step outward). With setting-out on, a
        // separate dimension on the same line runs from a named reference
        // plane of the chamber to the nearest run: an x or y plane on the
        // column line, a z plane on the row line. Returns (row text,
        // dimensions created).
        private (string text, int made) DimensionPipes(
            View v, DimensionType dimType, FamilyInstance chamber, JObj rule,
            Func<XYZ, double> alongRight, Func<XYZ, double> alongUp, XYZ right, XYZ up,
            XYZ planeOrigin, XYZ viewDir, Dictionary<string, int> slots, List<string> notes)
        {
            var ruleCats = (JArr)rule["cats"];
            string label = DimensionSectionLogic.PipesLabel(ruleCats);
            var cats = new HashSet<long>(ruleCats.Select(c => CatByKey((string)c)));
            double marginFt = DimensionSectionLogic.DUCT_MARGIN_MM / MM_PER_FOOT;
            var ducts = new List<Duct>();
            int rejected = 0;
            foreach (Element el in new FilteredElementCollector(Doc, v.Id).WhereElementIsNotElementType())
            {
                long? cat = CatInt(el);
                if (cat == null || !cats.Contains(cat.Value)) continue;
                XYZ c = SectionCrossPoint(el, planeOrigin, viewDir);
                if (c == null) continue;
                if (!InsideModelBb(chamber, c, marginFt))
                {
                    rejected += 1;
                    continue;
                }
                ducts.Add(new Duct(el, c));
            }
            if (rejected != 0) notes.Add(DimensionSectionLogic.RejectedNote(rejected, label));
            if (ducts.Count == 0) return (Py.Fmt("{0}: none in view", label), 0);

            Py.Sort(ducts, d => alongRight(d.C));
            var columns = DimensionSectionLogic.Group(ducts, d => alongRight(d.C),
                                                      DimensionSectionLogic.COL_TOL_MM / MM_PER_FOOT);
            var rows = DimensionSectionLogic.Group(ducts, d => alongUp(d.C),
                                                   DimensionSectionLogic.ROW_TOL_MM / MM_PER_FOOT);

            // One representative per column (its topmost run) and per row (its
            // leftmost run), so each chain shows one spacing only.
            List<Duct> colReps = Py.Sorted(columns.Select(cl => Py.MaxBy(cl.Items, d => alongUp(d.C))),
                                           d => alongRight(d.C));
            List<Duct> rowReps = Py.Sorted(rows.Select(rw => Py.MinBy(rw.Items, d => alongRight(d.C))),
                                           d => alongUp(d.C));

            double bankTopU = ducts.Select(d => alongUp(d.C)).Max();
            double bankLeftR = ducts.Select(d => alongRight(d.C)).Min();
            int scale = ViewScale(v);
            XYZ anchor = ducts[0].C;
            double aR = alongRight(anchor);
            double aU = alongUp(anchor);
            var anchorT = T(anchor);
            var rightT = T(right);
            var upT = T(up);

            XYZ At(double rVal, double uVal)
            {
                return P(DimensionSectionLogic.At(anchorT, rightT, upT, aR, aU, rVal, uVal));
            }

            (ReferenceArray arr, List<XYZ> pts, int missing) RefsOf(List<Duct> reps)
            {
                var arr = new ReferenceArray();
                var pts = new List<XYZ>();
                int missing = 0;
                foreach (Duct d in reps)
                {
                    Reference r = GetCentrelineRef(d.El, v);
                    if (r == null)
                    {
                        missing += 1;
                        continue;
                    }
                    arr.Append(r);
                    pts.Add(d.C);
                }
                return (arr, pts, missing);
            }

            Dimension Make(XYZ p0, XYZ p1, ReferenceArray arr)
            {
                Line line = Line.CreateBound(p0, p1);
                return NewDim(v, line, arr, dimType);
            }

            // The spacing string through the representatives. (text, made)
            (string, int) Chain(string what, List<Duct> reps, Func<XYZ, double> along, double onLine, bool horizontal)
            {
                if (reps.Count < 2) return (DimensionSectionLogic.ChainSkippedText(what), 0);
                var refs = RefsOf(reps);
                if (refs.missing != 0) notes.Add(DimensionSectionLogic.NoCentrelineNote(refs.missing, what));
                if (refs.arr.Size < 2) return (Py.Fmt("{0} NOT created - fewer than two references", what), 0);
                double lo = along(refs.pts[0]), hi = along(refs.pts[refs.pts.Count - 1]);
                XYZ p0 = horizontal ? At(lo, onLine) : At(onLine, lo);
                XYZ p1 = horizontal ? At(hi, onLine) : At(onLine, hi);
                Dimension d;
                try
                {
                    d = Make(p0, p1, refs.arr);
                }
                catch (Exception ex)
                {
                    return (Py.Fmt("{0} NOT created - {1}", what, ex.Message), 0);
                }
                if (d == null) return (Py.Fmt("{0} NOT created", what), 0);
                return (Py.Fmt("{0} created", what), 1);
            }

            // One dimension from the first plane in `spec` this view can take
            // to the nearest run, on the string's line. (text, made)
            (string, int) SettingOut(string spec, List<Duct> reps, Func<XYZ, double> along, XYZ axisVec,
                                     double onLine, bool horizontal)
            {
                if (chamber == null) return (Py.Fmt("setting-out {0}: no chamber in view", spec), 0);
                var tried = new List<string>();
                foreach (var an in ChamberSections.ParsePlaneNames(spec) ?? new List<(string axis, long n)>())
                {
                    NamedPlane hit;
                    if (!NamedPlanes(chamber, an.axis).TryGetValue(an.n, out hit))
                    {
                        tried.Add(Py.Fmt("{0}{1} not in the family", an.axis, an.n));
                        continue;
                    }
                    string nm = hit.Name;
                    var geo = PlaneGeometry(hit.Ref);
                    if (geo == null)
                    {
                        tried.Add(Py.Fmt("{0} has no geometry", nm));
                        continue;
                    }
                    XYZ normal = geo.Value.normal, origin = geo.Value.origin;
                    bool faces;
                    try
                    {
                        faces = Math.Abs(normal.DotProduct(axisVec)) > 0.99;
                    }
                    catch (Exception)
                    {
                        faces = false;
                    }
                    if (!faces)
                    {
                        tried.Add(Py.Fmt("{0} does not face this view", nm));
                        continue;
                    }
                    double pPos = along(origin);
                    Duct near = Py.MinBy(reps, d => Math.Abs(along(d.C) - pPos));
                    Reference cref = GetCentrelineRef(near.El, v);
                    if (cref == null)
                    {
                        tried.Add(Py.Fmt("nearest run to {0} has no centreline reference", nm));
                        continue;
                    }
                    double rPos = along(near.C);
                    var arr = new ReferenceArray();
                    arr.Append(hit.Ref);
                    arr.Append(cref);
                    XYZ p0 = horizontal ? At(pPos, onLine) : At(onLine, pPos);
                    XYZ p1 = horizontal ? At(rPos, onLine) : At(onLine, rPos);
                    Dimension dim;
                    try
                    {
                        dim = Make(p0, p1, arr);
                    }
                    catch (Exception ex)
                    {
                        tried.Add(Py.Fmt("{0}: {1}", nm, ex.Message));
                        continue;
                    }
                    if (dim == null)
                    {
                        tried.Add(Py.Fmt("{0}: nothing made", nm));
                        continue;
                    }
                    return (Py.Fmt("setting-out from {0} created", nm), 1);
                }
                return (DimensionSectionLogic.SettingOutNotCreatedText(spec, tried), 0);
            }

            var parts = new List<string> { DimensionSectionLogic.BankText(ducts.Count, columns.Count, rows.Count) };
            int made = 0;
            bool setout = Py.Truthy(rule.Get("setout"));
            string across = rule.Get("across") as string ?? "";
            string upward = rule.Get("up") as string ?? "";
            bool wantCols = Py.Truthy(rule["cols"]);
            bool wantRows = Py.Truthy(rule["rows"]);

            // --- the column line, just above the bank ---
            if (wantCols || (setout && across.Length > 0))
            {
                double lineU = bankTopU + ChamberSections.StringOffsetMm(scale, slots["pipe_col"]) / MM_PER_FOOT;
                int drawn = 0;
                if (wantCols)
                {
                    var r = Chain("columns", colReps, alongRight, lineU, true);
                    parts.Add(r.Item1);
                    drawn += r.Item2;
                }
                if (setout && across.Length > 0)
                {
                    var r = SettingOut(across, colReps, alongRight, right, lineU, true);
                    parts.Add(r.Item1);
                    drawn += r.Item2;
                }
                made += drawn;
                if (drawn != 0) slots["pipe_col"] += 1;
            }

            // --- the row line, just left of the bank ---
            if (wantRows || (setout && upward.Length > 0))
            {
                double lineR = bankLeftR - ChamberSections.StringOffsetMm(scale, slots["pipe_row"]) / MM_PER_FOOT;
                int drawn = 0;
                if (wantRows)
                {
                    var r = Chain("rows", rowReps, alongUp, lineR, false);
                    parts.Add(r.Item1);
                    drawn += r.Item2;
                }
                if (setout && upward.Length > 0)
                {
                    var r = SettingOut(upward, rowReps, alongUp, up, lineR, false);
                    parts.Add(r.Item1);
                    drawn += r.Item2;
                }
                made += drawn;
                if (drawn != 0) slots["pipe_row"] += 1;
            }
            return (Py.Fmt("{0}: {1}", label, string.Join(", ", parts)), made);
        }

        // One dimension along `line` through `planes` [(name, ref)], honouring
        // the rule's chain / direct mode. When Revit refuses and the rule says
        // 'dimension anyway', each plane is probed with a throwaway dimension
        // and the ones this view can take are used. Returns
        // (dimension or null, planes used, names skipped, error text).
        private (Dimension d, List<NamedPlane> used, List<string> skipped, string err) MakeString(
            View v, DimensionType dimType, Line line, List<NamedPlane> planes, JObj rule)
        {
            bool chain = (string)rule["mode"] == ChamberSections.Z_CHAIN;

            Dimension Make(List<NamedPlane> refs)
            {
                var arr = new ReferenceArray();
                List<NamedPlane> picked = chain ? refs : new List<NamedPlane> { refs[0], refs[refs.Count - 1] };
                foreach (NamedPlane np in picked) arr.Append(np.Ref);
                return NewDim(v, line, arr, dimType);
            }

            string err;
            try
            {
                Dimension d = Make(planes);
                if (d != null) return (d, planes, new List<string>(), "");
                err = "NewDimension returned nothing";
            }
            catch (Exception ex)
            {
                err = ex.Message;
            }
            if (!Py.Truthy(rule["skip"])) return (null, planes, new List<string>(), err);
            var usable = new List<NamedPlane>();
            for (int i = 0; i < planes.Count; i++)
            {
                NamedPlane p = planes[i];
                for (int j = 0; j < planes.Count; j++)
                {
                    if (i == j) continue;
                    NamedPlane q = planes[j];
                    Dimension probe;
                    try
                    {
                        var arr = new ReferenceArray();
                        arr.Append(p.Ref);
                        arr.Append(q.Ref);
                        probe = Doc.Create.NewDimension(v, line, arr);
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (probe != null)
                    {
                        try
                        {
                            Doc.Delete(probe.Id);
                        }
                        catch (Exception)
                        {
                        }
                        usable.Add(p);
                        break;
                    }
                }
            }
            List<string> skipped = planes.Where(p => !usable.Contains(p)).Select(p => p.Name).ToList();
            if (usable.Count < 2)
                return (null, usable, skipped, DimensionSectionLogic.TooFewUsableText(usable.Select(p => p.Name).ToList()));
            Dimension made;
            try
            {
                made = Make(usable);
            }
            catch (Exception ex)
            {
                return (null, usable, skipped, ex.Message);
            }
            return (made, usable, skipped, made != null ? "" : "NewDimension returned nothing");
        }

        // One reference-plane string for one rule, placed off the chamber
        // extent `ext` (min_r, max_r, min_u, max_u). Returns the row text.
        private string DimensionRule(
            View v, DimensionType dimType, FamilyInstance chamber, JObj rule,
            Func<XYZ, double> alongRight, Func<XYZ, double> alongUp, XYZ right, XYZ up,
            Dictionary<string, int> slots, (double minR, double maxR, double minU, double maxU)? ext,
            Func<double, double, XYZ> at)
        {
            rule = ChamberSections.NormaliseRule(rule) ?? rule;
            string axis = (string)rule["axis"];
            string label = DimensionSectionLogic.RuleLabel(axis, rule["spec"]);
            if (chamber == null) return label + ": no chamber in view";
            Dictionary<long, NamedPlane> found = NamedPlanes(chamber, axis);
            if (found.Count == 0) return Py.Fmt("{0}: no {1} planes on '{2}'", label, axis, ElemName(chamber));
            List<long> wanted = ChamberSections.WantedNumbers(ChamberSections.ParsePlaneSpec(rule["spec"]), found.Keys);
            var split = DimensionSectionLogic.SplitWanted(axis, wanted, found.Keys);
            List<string> missing = split.missing;
            bool skip = Py.Truthy(rule["skip"]);
            bool chain = (string)rule["mode"] == ChamberSections.Z_CHAIN;
            if (missing.Count > 0 && !skip)
                return Py.Fmt("{0}: NOT created - {1} not in the family", label, string.Join(", ", missing));
            List<NamedPlane> planes = split.present.Select(n => found[n]).ToList();
            if (planes.Count < 2) return DimensionSectionLogic.UsablePlanesText(label, planes.Count, missing);
            if (ext == null) return label + ": chamber has no bounding box";
            if (at == null) return label + ": chamber has no centre";
            double minR = ext.Value.minR, maxR = ext.Value.maxR, minU = ext.Value.minU, maxU = ext.Value.maxU;
            // 'inside the outline' is judged against what the view shows of the
            // chamber (its box), not the plane extent the string is placed off.
            var box = VisibleExtent(v, chamber, alongRight, alongUp) ?? ext.Value;
            int scale = ViewScale(v);
            double tol = 100.0 / MM_PER_FOOT;
            string last = "";
            foreach (string how in DimensionSectionLogic.StringOrder(axis))
            {
                double off = ChamberSections.StringOffsetMm(scale, slots[how]) / MM_PER_FOOT;
                XYZ p0, p1;
                Func<XYZ, double> along;
                double low, high;
                if (how == "vertical")
                {
                    p0 = at(maxR + off, minU - 1.0);
                    p1 = at(maxR + off, maxU + 1.0);
                    along = alongUp;
                    low = box.minU;
                    high = box.maxU;
                }
                else
                {
                    p0 = at(minR - 1.0, minU - off);
                    p1 = at(maxR + 1.0, minU - off);
                    along = alongRight;
                    low = box.minR;
                    high = box.maxR;
                }
                Line line;
                try
                {
                    line = Line.CreateBound(p0, p1);
                }
                catch (Exception ex)
                {
                    last = ex.Message;
                    continue;
                }
                var made = MakeString(v, dimType, line, planes, rule);
                Dimension d = made.d;
                List<NamedPlane> used = made.used;
                List<string> skipped = made.skipped;
                string err = made.err;
                if (d == null)
                {
                    last = err;
                    continue;
                }
                var dropped = new List<string>();
                if (Py.Truthy(rule["inside"]))
                {
                    // Planes beyond the chamber's visible box: read their positions
                    // off the string and remake it without them. Positions are
                    // matched to planes by rank, numbers rising with position
                    // (z1 lowest, x1 leftmost) unless the first and last plane's
                    // own geometry shows them falling across this view.
                    List<NamedPlane> geo = chain ? used : new List<NamedPlane> { used[0], used[used.Count - 1] };
                    try
                    {
                        Doc.Regenerate();
                    }
                    catch (Exception)
                    {
                    }
                    List<double> pos = RefPositions(d, along);
                    double? firstAt = null, lastAt = null;
                    if (pos.Count == geo.Count)
                    {
                        var g0 = PlaneGeometry(geo[0].Ref);
                        var g1 = PlaneGeometry(geo[geo.Count - 1].Ref);
                        if (g0 != null && g1 != null)
                        {
                            firstAt = along(g0.Value.origin);
                            lastAt = along(g1.Value.origin);
                        }
                    }
                    List<int> outIdx = DimensionSectionLogic.OutsidePlanes(pos, geo.Count, low, high, tol, firstAt, lastAt);
                    if (outIdx.Count > 0)
                    {
                        var dropNames = new HashSet<string>(outIdx.Select(i => geo[i].Name), StringComparer.Ordinal);
                        List<NamedPlane> keep = used.Where(p => !dropNames.Contains(p.Name)).ToList();
                        try
                        {
                            Doc.Delete(d.Id);
                        }
                        catch (Exception)
                        {
                        }
                        d = null;
                        dropped = Py.Sorted(dropNames);
                        // Too few planes left: the other side would measure the
                        // same planes no better, so the row says why here.
                        if (keep.Count < 2)
                            return Py.Fmt("{0}: NOT created - {1}", label, "fewer than two planes left inside the outline");
                        var again = MakeString(v, dimType, line, keep, rule);
                        d = again.d;
                        used = again.used;
                        err = again.err;
                        skipped = skipped.Concat(again.skipped).ToList();
                        if (d == null)
                        {
                            last = !string.IsNullOrEmpty(err) ? err : "fewer than two planes left inside the outline";
                            continue;
                        }
                    }
                }
                slots[how] += 1;
                return DimensionSectionLogic.RuleCreatedText(label, used.Select(p => p.Name).ToList(), chain, how,
                                                             skipped, dropped, missing);
            }
            return Py.Fmt("{0}: NOT created - {1}", label, last);
        }
    }
}
