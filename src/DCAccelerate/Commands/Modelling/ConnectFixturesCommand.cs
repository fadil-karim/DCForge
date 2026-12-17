using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

using P3 = (double x, double y, double z);

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Modelling > Connect Fixtures (port of
    /// 02_Modelling.panel/03_ConnectFixtures.pushbutton/script.py).
    ///
    /// Select ONE main pipe and any number of plumbing fixtures, and each
    /// fixture gets: a vertical downpipe from its outlet connector, an elbow,
    /// a sloped branch falling at 1:n toward the main, and a takeoff fitting
    /// where it meets it.
    ///
    /// One proper dialog drives it: branch diameter (mm, default = the
    /// fixture outlet size, snapped to the main type's routing sizes), the
    /// slope ratio 1:n, and the upstream invert - by default it stays where
    /// the model currently puts it (the branch meets the main as it lies and
    /// the elbow level derives back up the slope); type an absolute level to
    /// fix it instead. Branches take the main's pipe type, system type and
    /// level. Diameter and slope are remembered between runs.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ConnectFixturesCommand : DcaCommand
    {
        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "ConnectFixtures");
            Document doc = Doc;

            log.Log("### Connect Fixtures to Main");

            // ---------------------------------------------------------------
            // 1. Partition the selection: exactly one pipe + 1+ fixtures
            // ---------------------------------------------------------------
            var mains = new List<Element>();
            var fixtures = new List<Element>();
            foreach (ElementId eid in UiDoc.Selection.GetElementIds())
            {
                Element el = doc.GetElement(eid);
                if (el is Pipe)
                    mains.Add(el);
                else if (el is FamilyInstance)
                {
                    (P3? o, _) = ConnectFixtures.FixtureOutletInfo(el);
                    if (o != null) fixtures.Add(el);
                }
            }

            if (mains.Count != 1 || fixtures.Count == 0)
            {
                Forms.Alert(
                    Py.Fmt("Select ONE pipe (the main run) plus the plumbing fixtures to " +
                           "connect into it, then run this again.\n\n" +
                           "Selected now: {} pipe(s), {} fixture(s) with an outlet " +
                           "connector.", mains.Count, fixtures.Count),
                    exitscript: true);
                throw Script.Exit();
            }

            Element main = mains[0];
            P3 a, b;
            double mainDiaFt;
            try
            {
                var info = ConnectFixtures.MainPipeInfo(main);
                a = info.a;
                b = info.b;
                mainDiaFt = info.diaFt;
            }
            catch (Exception ex) when (!(ex is ScriptExit))
            {
                log.Log(Py.Fmt("{}", ex.Message));
                log.Close();
                Forms.Alert(ex.Message, exitscript: true);
                throw Script.Exit();
            }

            log.Log(ConnectFixturesLogic.MainLine(RevitUtil.SafeName(main), mainDiaFt, fixtures.Count));

            // ---------------------------------------------------------------
            // 2. Dialog defaults: outlet size, remembered slope, current invert
            // ---------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            (P3? firstOutlet, double? firstDiaMm) = ConnectFixtures.FixtureOutletInfo(fixtures[0]);
            object defDia = ConnectFixturesLogic.DefaultDia(settings, firstDiaMm);
            object defSlope = ConnectFixturesLogic.DefaultSlope(settings);

            Element pipeType = doc.GetElement(main.GetTypeId());
            double diaFt0 = GullyConnect.SnapDiaFt(doc, pipeType, RevitUtil.Mm2Ft(Py.Float(defDia)));
            // fixtures[0] has an outlet: the partition above only kept such fixtures
            ConnectFixtures.BranchGeometry auto = ConnectFixtures.BranchPoints(
                firstOutlet.Value, a, b, Py.Float(defSlope), diaFt0);
            double defInvert = auto.UpstreamInvertM;

            double? curGrad = ConnectFixtures.MainGradient(a, b);

            var win = new ConnectFixturesWindow(fixtures.Count, RevitUtil.SafeName(main), mainDiaFt,
                                                Py.Float(defDia), Py.Float(defSlope), defInvert, curGrad);
            win.ShowDialog();
            if (win.Result == null)
            {
                log.Log("Cancelled.");
                log.Close();
                throw Script.Exit();
            }
            ConnectFixturesLogic.Inputs res = win.Result;

            settings[ConnectFixturesLogic.KEY_DIA] = res.DiaMm;
            settings[ConnectFixturesLogic.KEY_SLOPE] = res.Slope;
            try
            {
                Config.SaveSettings(settings);
            }
            catch (Exception) { }

            log.Log(ConnectFixturesLogic.SettingsLine(res));

            // ---------------------------------------------------------------
            // 3. Re-grade the main first, if asked - branches then meet the NEW fall
            // ---------------------------------------------------------------
            if (res.MainSlope != null)
            {
                try
                {
                    ConnectFixtures.RegradeMain(doc, main, res.MainSlope, log: log.Log);
                }
                catch (Exception ex) when (!(ex is ScriptExit))
                {
                    log.Log(Py.Fmt("! Couldn't re-grade the main ({}) - branches will meet it " +
                                   "as it lies.", ex.Message));
                }
            }

            // ---------------------------------------------------------------
            // 4. Build each branch (each in its own transaction). Every tee SPLITS
            //    the main, so track the growing list of segments and tie each
            //    fixture into the piece that spans its position.
            // ---------------------------------------------------------------
            var mainSegs = new List<Element> { main };
            int done = 0;
            int failed = 0;
            int fittingNotes = 0;

            foreach (Element fx in fixtures)
            {
                log.Log(Py.Fmt("**{}**:", RevitUtil.SafeName(fx)));
                try
                {
                    (P3? oXyz, _) = ConnectFixtures.FixtureOutletInfo(fx);
                    Element seg = NearestSeg(mainSegs, oXyz);
                    ConnectFixtures.BranchSummary r = ConnectFixtures.ConnectFixtureToMain(
                        doc, fx, seg, res.Slope, res.DiaMm, invertM: res.InvertM, log: log.Log);
                    done += 1;
                    fittingNotes += r.FittingMisses;
                    if (r.NewMainSegment != null)
                        mainSegs.Add(r.NewMainSegment);
                }
                catch (Exception ex) when (!(ex is ScriptExit))
                {
                    failed += 1;
                    log.Log(Py.FormatExc(ex));
                    log.Log(Py.Fmt("  ! not connected: {}", ex.Message));
                }
            }

            log.Log("#### Summary");
            foreach (string line in ConnectFixturesLogic.SummaryLines(done, mainSegs.Count, fittingNotes, failed))
                log.Log(line);
            log.Close();
        }

        /// <summary>_nearest_seg: the main segment nearest the outlet in plan.</summary>
        private static Element NearestSeg(List<Element> mainSegs, P3? outletXyz)
        {
            var distances = new List<double?>();
            foreach (Element seg in mainSegs)
            {
                P3 sa, sb;
                try
                {
                    var info = ConnectFixtures.MainPipeInfo(seg);
                    sa = info.a;
                    sb = info.b;
                }
                catch (Exception)
                {
                    distances.Add(null);
                    continue;
                }
                // the Python passed a None outlet straight on and failed here, outside
                // the try - .Value throws the same way (the fixture is then "not connected")
                distances.Add(ConnectFixtures.PlanDistToSegment(outletXyz.Value, sa, sb));
            }
            return mainSegs[ConnectFixturesLogic.NearestIndex(distances)];
        }
    }
}
