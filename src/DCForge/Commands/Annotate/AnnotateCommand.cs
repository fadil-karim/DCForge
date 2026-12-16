using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCForge.Core;
using DCForge.Framework;
using DCForge.Lib;
using DCForge.UI;
using A = DCForge.Lib.Annotate;

namespace DCForge.Commands
{
    /// <summary>
    /// Annotate - label the selected PIPES, CONDUITS or DUCTS in the
    /// active plan view, one label per BANK of runs travelling together
    /// (port of 06_Annotate.panel/00_Annotate.pushbutton/script.py).
    ///
    /// Workflow:
    ///   1. Pre-select the runs in a plan view - pipes, conduits OR ducts,
    ///      one kind at a time; fittings and anything else are ignored.
    ///   2. Click the button and fill in the dialog: the PREFIX, the TEXT
    ///      TYPE, and the order of the label's parts, each with its own
    ///      SUFFIX and an optional line break after it.
    ///   3. One label per bank is placed at the bank's mid-run point, offset
    ///      perpendicular by Settings > Annotate > pipe annotation offset
    ///      (default 500 mm), with a leader back to the bank.
    ///
    /// The label is built from up to four parts, in the dialog's order:
    ///
    ///     PREFIX        free text, e.g. 'HV'
    ///     COMBINATION   the bank's arrangement ACROSS x UP, e.g. '2x2'
    ///     SIZE          '150' - every size listed when a bank is mixed;
    ///                   a rectangular duct reads its 'WIDTHxHEIGHT'
    ///     SLOPE         '1:150' - pipes only, off by default
    ///
    /// Each part's SUFFIX is written straight after it: the diameter's starts
    /// as the diameter symbol, so a bank reads '150' followed by the symbol.
    ///
    /// A BANK is worked out from the geometry: runs that are parallel, sit
    /// within the dialog's BANK GAP of each other (the clear distance between
    /// their surfaces, default 600 mm) and overlap along their length.
    /// Segments of the same run count once, so a bank split into three
    /// lengths is still '2x2'. Raise the gap to pull a wider spread into one
    /// label; lower it to keep neighbouring trenches apart.
    ///
    /// Selection rules - the kinds are never annotated together: a selection
    /// mixing pipes, conduits and/or ducts stops with a message rather than
    /// a half-right label. Anything else caught in the selection (conduit
    /// fittings above all) is simply ignored and reported at the end.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class AnnotateCommand : DcfCommand
    {
        private static readonly ViewType[] PLAN_VIEW_TYPES =
        {
            ViewType.FloorPlan,
            ViewType.CeilingPlan,
            ViewType.EngineeringPlan,
            ViewType.AreaPlan,
        };

        // SANITY CAP (the bank grouping compares every pair)
        private const int MAX_RUNS = 1500;

        protected override void Run()
        {
            Document doc = Doc;
            UIDocument uidoc = UiDoc;
            View view = doc.ActiveView;

            Output output = Script.GetOutput();
            var log = new Logger(output, "Annotate");
            log.Log("### Annotate");

            // The WHOLE run sits in one try so NOTHING can die silently - any
            // failure lands in the output window AND an alert, instead of the
            // blank-window-and-nothing the first conduit runs produced.
            try
            {
                Body(doc, uidoc, view, log);
            }
            catch (ScriptExit)
            {
                try
                {
                    log.Close();
                }
                catch (Exception)
                {
                }
                throw;
            }
            catch (Exception ex)
            {
                string tb = Py.FormatExc(ex);
                log.Log("Error:");
                log.Log("    " + tb.Replace("\n", "\n    "));
                try
                {
                    log.Close();
                }
                catch (Exception)
                {
                }
                Forms.Alert(Py.Fmt("Annotate Pipes FAILED - the full trace is in the " +
                                   "output window.\n\n{}",
                                   Py.At(Py.Split(Py.Strip(tb), "\n"), -1)));
            }
        }

        /// <summary>Element category id as int, on every Revit (.Value from 2024, .IntegerValue before).</summary>
        private static long? CatInt(Element elem)
        {
            if (elem == null || elem.Category == null)
                return null;
            return RevitUtil.IdValue(elem.Category.Id);
        }

        /// <summary>
        /// (XYZ, XYZ) endpoints of the centreline (Revit ft), or (null,
        /// null) when neither Location.Curve nor connectors are usable.
        /// </summary>
        private static (XYZ p0, XYZ p1) Endpoints(Element el)
        {
            var loc = el.Location as LocationCurve;
            Curve c = null;
            if (loc != null)
            {
                // hasattr(loc, "Curve") is False when reading the curve fails
                try
                {
                    c = loc.Curve;
                }
                catch (Exception)
                {
                    c = null;
                }
            }
            if (c != null)
                return (c.GetEndPoint(0), c.GetEndPoint(1));
            List<Connector> conns = RevitUtil.GetConnectors(el);
            if (conns.Count >= 2)
                return (conns[0].Origin, conns[1].Origin);
            return (null, null);
        }

        private static double BipMm(Element el, BuiltInParameter bip)
        {
            try
            {
                Parameter p = el.get_Parameter(bip);
                if (p != null && p.HasValue)
                {
                    double v = RevitUtil.Ft2Mm(p.AsDouble());
                    if (v > 0)
                        return v;
                }
            }
            catch (Exception)
            {
            }
            return 0.0;
        }

        /// <summary>
        /// (size text, effective mm) - what the label prints and the extent
        /// the bank maths measures with. Pipes: outside diameter. Conduits:
        /// trade size. Ducts: diameter when round, else WIDTHxHEIGHT with the
        /// larger side as the extent.
        /// </summary>
        private static (string size, double dia) SizeOf(Element el, string kind)
        {
            double d;
            if (kind == "duct")
            {
                d = BipMm(el, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                if (d != 0.0)
                    return (Py.Fmt("{}", Py.RoundInt(d)), d);
                double w = BipMm(el, BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                double h = BipMm(el, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
                if (w != 0.0 && h != 0.0)
                    return (Py.Fmt("{}x{}", Py.RoundInt(w), Py.RoundInt(h)),
                            w > h ? w : h);                    // max(w, h)
                return ("", 0.0);
            }
            if (kind == "conduit")
            {
                d = BipMm(el, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM);
                if (d != 0.0)
                    return (Py.Fmt("{}", Py.RoundInt(d)), d);
            }
            d = RevitUtil.GetOd(el, RevitUtil.GetConnectors(el)) ?? 0.0;
            if (d <= 0)
                return ("", 0.0);
            return (Py.Fmt("{}", Py.RoundInt(d)), d);
        }

        private static XYZ ToXyz((double x, double y, double z) p)
        {
            return new XYZ(p.x, p.y, p.z);
        }

        private void Body(Document doc, UIDocument uidoc, View view, Logger log)
        {
            // ---------------------------------------------------------------------------
            // 0. PRE-FLIGHT: plan view, and a selection of pipes OR conduits ONLY
            // ---------------------------------------------------------------------------
            if (view == null || Array.IndexOf(PLAN_VIEW_TYPES, view.ViewType) < 0)
            {
                Forms.Alert("Open a plan view (Floor / Ceiling / Structural / Area) and " +
                            "try again.",
                            exitscript: true);
                throw Script.Exit();
            }

            long PIPE_CAT = RevitUtil.CatValue(BuiltInCategory.OST_PipeCurves);
            long CONDUIT_CAT = RevitUtil.CatValue(BuiltInCategory.OST_Conduit);
            long DUCT_CAT = RevitUtil.CatValue(BuiltInCategory.OST_DuctCurves);

            var selIds = new List<ElementId>(uidoc.Selection.GetElementIds());
            var pipes = new List<Element>();
            var conduits = new List<Element>();
            var ducts = new List<Element>();
            var others = new Dictionary<string, int>();
            foreach (ElementId eid in selIds)
            {
                Element e = doc.GetElement(eid);
                long? cat = CatInt(e);
                if (cat == PIPE_CAT)
                    pipes.Add(e);
                else if (cat == CONDUIT_CAT)
                    conduits.Add(e);
                else if (cat == DUCT_CAT)
                    ducts.Add(e);
                else
                {
                    string nm;
                    try
                    {
                        nm = (e != null && e.Category != null) ? e.Category.Name : "?";
                    }
                    catch (Exception)
                    {
                        nm = "?";
                    }
                    others[nm] = Py.Get(others, nm, 0) + 1;
                }
            }

            var present = new List<(string n, List<Element> g)>();
            if (pipes.Count > 0) present.Add(("pipe", pipes));
            if (conduits.Count > 0) present.Add(("conduit", conduits));
            if (ducts.Count > 0) present.Add(("duct", ducts));
            if (present.Count > 1)
            {
                Forms.Alert(AnnotateLogic.MixedKindsMessage(present.Select(p => (p.n, p.g.Count))),
                            exitscript: true);
                throw Script.Exit();
            }

            // Anything else in the selection is simply IGNORED - a real conduit
            // selection nearly always drags in fittings, and refusing to run over
            // them stopped the button working at all.
            int ignored = others.Values.Sum();

            List<Element> runs = pipes.Count > 0 ? pipes : (conduits.Count > 0 ? conduits : ducts);
            bool isPipe = pipes.Count > 0;
            string kind = present.Count > 0 ? present[0].n : "run";
            log.Log(Py.Fmt("Selection: {} pipe(s), {} conduit(s), {} duct(s), {} other " +
                           "element(s) ignored.", pipes.Count, conduits.Count,
                           ducts.Count, ignored));
            if (runs.Count == 0)
            {
                Forms.Alert(AnnotateLogic.NoRunsMessage(ignored, others.Keys), exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------------------
            // 1. READ THE RUNS: direction, midpoint, ends, diameter, slope (all mm)
            // ---------------------------------------------------------------------------
            var items = new List<A.RunItem>();
            int skipped = 0;
            foreach (Element el in runs)
            {
                (XYZ p0, XYZ p1) = Endpoints(el);
                if (p0 == null || p1 == null)
                {
                    skipped += 1;
                    continue;
                }
                (double x, double y)? d = A.NormaliseDir(p1.X - p0.X, p1.Y - p0.Y);
                if (d == null)               // purely vertical or degenerate in plan
                {
                    skipped += 1;
                    continue;
                }
                (string size, double dia) = SizeOf(el, kind);
                if (dia <= 0)
                {
                    skipped += 1;
                    continue;
                }
                items.Add(new A.RunItem
                {
                    Size = size,
                    Dir = d.Value,
                    Mid = (RevitUtil.Ft2Mm((p0.X + p1.X) * 0.5), RevitUtil.Ft2Mm((p0.Y + p1.Y) * 0.5),
                           RevitUtil.Ft2Mm((p0.Z + p1.Z) * 0.5)),
                    Ends = ((RevitUtil.Ft2Mm(p0.X), RevitUtil.Ft2Mm(p0.Y), RevitUtil.Ft2Mm(p0.Z)),
                            (RevitUtil.Ft2Mm(p1.X), RevitUtil.Ft2Mm(p1.Y), RevitUtil.Ft2Mm(p1.Z))),
                    Dia = dia,
                    Slope = isPipe ? Math.Abs(RevitUtil.GetSlope(el)) : 0.0,
                });
            }

            log.Log(Py.Fmt("Usable runs: {} ({} skipped - no size or vertical).",
                           items.Count, skipped));
            if (items.Count == 0)
            {
                Forms.Alert(Py.Fmt("None of the selected {}s could be annotated\n" +
                                   "(no diameter, or no run direction in plan).",
                                   kind), exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------------------
            // 2. SANITY CAP (the bank grouping compares every pair)
            // ---------------------------------------------------------------------------
            if (items.Count > MAX_RUNS)
            {
                Forms.Alert(Py.Fmt("{} {}s selected - that is more than this tool groups " +
                                   "into banks at once ({}).\n\nSelect a smaller stretch " +
                                   "and run again.", items.Count, kind, MAX_RUNS),
                            exitscript: true);
                throw Script.Exit();
            }

            // ---------------------------------------------------------------------------
            // 3. DIALOG: prefix, text type, order + line breaks
            // ---------------------------------------------------------------------------
            var textTypes = new List<(string name, ElementId id)>();
            foreach (Element tt in new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)))
                textTypes.Add((RevitUtil.SafeName(tt), tt.Id));
            Py.Sort(textTypes, p => p.name);
            if (textTypes.Count == 0)
            {
                Forms.Alert("This document has no TextNoteType loaded - cannot place " +
                            "a text note.", exitscript: true);
                throw Script.Exit();
            }

            ElementId defaultTt = doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);

            JObj settings = Config.LoadSettings();
            string info = AnnotateLogic.InfoText(items.Count, kind, skipped);
            log.Log("Opening the dialog ...");
            var win = new AnnotateWindow(settings, info, textTypes, defaultTt, log.Log);
            log.Log("- showing the dialog.");
            win.ShowDialog();
            if (win.Result == null)
            {
                log.Log("Dialog cancelled - nothing placed.");
                log.Close();
                throw Script.Exit();
            }
            A.Options opt = win.Result;
            log.Log(Py.Fmt("Dialog OK: prefix '{}', text type '{}', bank gap {:g} mm.",
                           opt.Prefix, opt.TextType, opt.Gap));

            var suffixes = new JObj();
            foreach (KeyValuePair<string, string> kv in opt.Suffixes)
                suffixes[kv.Key] = kv.Value;
            settings[A.SETTINGS_PREFIX] = opt.Prefix;
            settings[A.SETTINGS_TEXT_TYPE] = opt.TextType;
            settings[A.SETTINGS_ORDER] = JArr.From(opt.Order);
            settings[A.SETTINGS_BREAKS] = JArr.From(opt.Breaks);
            settings[A.SETTINGS_BANK_GAP] = opt.Gap;
            settings[A.SETTINGS_SUFFIXES] = suffixes;
            settings[A.SETTINGS_COMBO_SWAP] = opt.Swap;
            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            ElementId textTypeId = null;
            foreach ((string name, ElementId id) tt in textTypes)
            {
                if (tt.name == opt.TextType)
                {
                    textTypeId = tt.id;
                    break;
                }
            }
            if (ReferenceEquals(textTypeId, null))
                textTypeId = textTypes[0].id;

            Func<int, int, bool> isSame = (i, j) => A.SameBank(items[i], items[j], gapMm: opt.Gap);

            // ---------------------------------------------------------------------------
            // 4. GROUP INTO BANKS (the dialog's bank gap decides them)
            // ---------------------------------------------------------------------------
            List<List<int>> banks = A.Cluster(items.Count, isSame);
            log.Log(Py.Fmt("Grouped into {} bank(s): {}.",
                           banks.Count, string.Join(", ", banks.Select(b => Py.Str(b.Count)))));

            double offsetFt = RevitUtil.Mm2Ft(Config.GetAnnotatePipeOffsetMm());
            var records = new List<(AnnotateLogic.BankRecord rec, XYZ point)>();
            foreach (List<int> members in banks)
            {
                AnnotateLogic.BankRecord rec = AnnotateLogic.Bank(items, members, opt.Swap, isPipe);
                records.Add((rec, ToXyz(rec.Point)));
            }

            // ---------------------------------------------------------------------------
            // 5. PLACE ONE LABEL PER BANK, IN ONE TRANSACTION
            // ---------------------------------------------------------------------------
            var labels = new List<(string text, XYZ anchor, XYZ leaderEnd, int leaderSide)>();
            foreach ((AnnotateLogic.BankRecord rec, XYZ pt) in records)
            {
                AnnotateLogic.Label label = AnnotateLogic.MakeLabel(rec, opt, offsetFt);
                if (label == null)
                    continue;
                labels.Add((label.Text, ToXyz(label.Anchor), pt, label.LeaderSide));
            }

            if (labels.Count == 0)
            {
                Forms.Alert("Every label came out empty - check the order in the " +
                            "dialog.", exitscript: true);
                throw Script.Exit();
            }

            int placed = 0;
            var notPlaced = new List<(string text, string why)>();
            using (var t = new Transaction(doc, Brand.Text(Py.Fmt("pyMEP: Annotate {}s ({})", kind, labels.Count))))
            {
                RevitUtil.Quiet(t);
                t.Start();
                try
                {
                    foreach ((string text, XYZ anchor, XYZ leaderEnd, int leaderSide) rec in labels)
                    {
                        // One bad label must not take the batch with it: a failed
                        // Create is recorded and the loop carries on.
                        TextNote note;
                        try
                        {
                            note = TextNote.Create(
                                doc, view.Id, rec.anchor, rec.text, textTypeId);
                        }
                        catch (Exception ex)
                        {
                            notPlaced.Add((rec.text.Replace("\n", " / "),
                                           Py.Fmt("{}: {}", Py.ExcName(ex), ex.Message)));
                            continue;
                        }
                        if (note == null)
                        {
                            notPlaced.Add((rec.text.Replace("\n", " / "),
                                           "TextNote.Create returned nothing"));
                            continue;
                        }

                        // Anchor any leader at the vertical MIDDLE of the text: the Python
                        // tried note.LeftAttachment / RightAttachment = LeaderAtachement.Midline
                        // here, but the enum has no member "Midline" (it is Midpoint) and the
                        // properties are LeaderLeftAttachment / LeaderRightAttachment, so the
                        // attempt always failed inside its try/except - the attachments stay
                        // as the text type gives them, exactly as they did.

                        // Leader from text mid-line back to the bank. Per-leader
                        // failure is swallowed so one bad bank doesn't roll back the lot.
                        try
                        {
                            // "TextNoteLeaderType" cannot be imported on any supported Revit (the
                            // enum is TextNoteLeaderTypes), so the Python passed the integers
                            // 0 / 1. IronPython turns only the int 0 into an enum: AddLeader(0)
                            // drew TNLT_STRAIGHT_L, AddLeader(1) raised TypeError ("Cannot convert
                            // numeric value 1 to TextNoteLeaderTypes") into the except below, so a
                            // label offset to the right of its bank got no leader. Kept as pyMEP did.
                            if (AnnotateLogic.LeaderAccepted(rec.leaderSide))
                            {
                                Leader leader = note.AddLeader((TextNoteLeaderTypes)rec.leaderSide);
                                leader.End = rec.leaderEnd;
                            }
                        }
                        catch (Exception)
                        {
                        }

                        placed += 1;
                    }

                    t.Commit();
                }
                catch (Exception ex)
                {
                    t.RollBack();
                    Forms.Alert(Py.Fmt("Failed during batch placement (placed {} of {} before " +
                                       "the error):\n\n{}: {}",
                                       placed, labels.Count, Py.ExcName(ex), ex.Message),
                                exitscript: true);
                    throw Script.Exit();
                }
            }

            log.Log(Py.Fmt("Placed {} label(s).", placed));
            foreach ((string text, string why) np in notPlaced)
                log.Log(Py.Fmt("  NOT placed: {}  -  {}", np.text, np.why));
            Forms.Alert(AnnotateLogic.DoneMessage(placed, kind, items.Count, skipped, ignored, notPlaced.Count));

            log.Close();
        }
    }
}
