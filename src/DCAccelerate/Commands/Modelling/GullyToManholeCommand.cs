using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;

using GL = DCAccelerate.Lib.GullyToManholeLogic;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Modelling > Gully to MH (port of
    /// 02_Modelling.panel/01_GullyToManhole.pushbutton/script.py). Modes are
    /// chosen by what you select:
    ///
    ///   * Gully + Manhole       -> downpipe from the gully, a bend, and a run into
    ///                              the manhole centre (entry at bottom+offset,
    ///                              falling at 1:N).
    ///   * Many Gullies + 1 MH   -> the same connection is made from EACH selected
    ///                              gully into the single selected manhole. Offset and
    ///                              slope are asked once and applied to all of them.
    ///   * Gully only            -> a vertical downpipe of a length you choose
    ///                              (default 300 mm) from the gully outlet.
    ///   * Manhole only          -> a single pipe from the manhole centre to a point
    ///                              you pick, at the level (bottom+offset) and slope
    ///                              you choose.
    ///
    /// Select the element(s) first, then click the button (the full mode also
    /// works if you click first and pick the gully then the manhole). The gully
    /// is recognised by its outlet pipe connector; name keywords are a fallback.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class GullyToManholeCommand : DcaCommand
    {
        private Document _doc;
        private Selection _sel;      // uidoc.Selection
        private Logger _log;

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var log = new Logger(output, "GullyToManhole");
            _log = log;
            _doc = Doc;
            _sel = UiDoc.Selection;
            Document doc = _doc;

            // ---- work out the mode from the selection --------------------------------
            List<Element> sel = SelectedInstances();
            string mode = null;
            Element gully = null, manhole = null;
            var gullies = new List<Element>();   // used by the multi-gully mode

            if (sel.Count >= 2)
            {
                GL.ModeResult<Element> split = GL.SplitSelection(sel, GullyConnect.LooksLikeManhole,
                                                                 GullyConnect.HasPipeConnector,
                                                                 GullyConnect.LooksLikeGully);
                if (split.Manhole != null) manhole = split.Manhole;
                gullies = split.Gullies;
                if (split.Gully != null) gully = split.Gully;
                mode = split.Mode;
            }

            if (mode == null && sel.Count == 2)
            {
                (gully, manhole) = GullyConnect.IdentifyPair(sel[0], sel[1]);
                if (gully != null && manhole != null)
                    mode = GL.MODE_BOTH;
            }
            else if (mode == null && sel.Count == 1)
            {
                Element e = sel[0];
                string single = GL.SingleMode(e, GullyConnect.LooksLikeManhole, GullyConnect.HasPipeConnector,
                                              GullyConnect.LooksLikeGully);
                if (single == GL.MODE_GULLY)
                {
                    gully = e;
                    mode = GL.MODE_GULLY;
                }
                else if (single == GL.MODE_MANHOLE)
                {
                    manhole = e;
                    mode = GL.MODE_MANHOLE;
                }
                else
                {
                    string choice = Forms.CommandSwitch(
                        new[] { "Gully (downpipe only)", "Manhole (run only)" },
                        message: "What did you select?");
                    if (choice == null)
                        throw Script.Exit();
                    if (Py.StartsWith(choice, "Gully"))
                    {
                        gully = e;
                        mode = GL.MODE_GULLY;
                    }
                    else
                    {
                        manhole = e;
                        mode = GL.MODE_MANHOLE;
                    }
                }
            }

            if (mode == null)
            {
                // nothing usable selected -> fall back to the full pick flow
                Forms.Alert("Pick the GULLY, then the MANHOLE.", title: GL.TITLE);
                gully = Pick("Pick the GULLY");
                if (gully == null)
                    throw Script.Exit();
                manhole = Pick("Pick the MANHOLE");
                if (manhole == null)
                    throw Script.Exit();
                mode = GL.MODE_BOTH;
            }

            log.Log("### Gully -> MH");

            if (mode == GL.MODE_GULLY)
            {
                log.Log(Py.Fmt("Mode: **gully only** - {}", RevitUtil.SafeName(gully)));
                double lengthMm = AskNum("gully_downpipe_length_mm", "Downpipe length (mm):", 300);
                try
                {
                    GullyConnect.DrawGullyDownpipe(
                        doc, gully, lengthMm: lengthMm, log: log.Log,
                        pipeTypeName: Config.GetPipeTypeName(),
                        systemTypeName: Config.GetPipeSystemTypeName());
                    Forms.Alert(Py.Fmt("Downpipe drawn - {:.0f} mm from the gully outlet.", lengthMm),
                                title: GL.TITLE);
                }
                catch (Exception ex) when (!(ex is ScriptExit))
                {
                    log.Log(Py.Fmt("**ERROR**: {}", ex.Message));
                    Forms.Alert(Py.Fmt("Couldn't draw the downpipe:\n\n{}", ex.Message), title: GL.TITLE);
                }
            }
            else if (mode == GL.MODE_MANHOLE)
            {
                log.Log(Py.Fmt("Mode: **manhole only** - {}", RevitUtil.SafeName(manhole)));
                double offset = AskNum("gully_invert_offset_mm",
                                       "Pipe entry offset ABOVE the manhole bottom (mm):", 0);
                double slope = AskNum("gully_slope_ratio",
                                      "Slope 1:N  (enter N, e.g. 50; blank = level):", 0, blank: 0);
                Forms.Alert("Now pick the point the pipe should run TO (its far end).", title: GL.TITLE);
                XYZ endPt;
                try
                {
                    endPt = _sel.PickPoint("Pick the pipe's far end");
                }
                catch (Exception)
                {
                    Forms.Alert("Couldn't pick a point - try running this in a plan view.", title: GL.TITLE);
                    log.Close();
                    throw Script.Exit();
                }
                try
                {
                    GullyConnect.DrawManholeRun(
                        doc, manhole, endPt, invertOffsetMm: offset, slopeRatio: slope,
                        log: log.Log, pipeTypeName: Config.GetPipeTypeName(),
                        systemTypeName: Config.GetPipeSystemTypeName());
                    Forms.Alert("Run drawn from the manhole centre.\nSee the output for the " +
                                "levels used.", title: GL.TITLE);
                }
                catch (Exception ex) when (!(ex is ScriptExit))
                {
                    log.Log(Py.Fmt("**ERROR**: {}", ex.Message));
                    Forms.Alert(Py.Fmt("Couldn't draw the run:\n\n{}", ex.Message), title: GL.TITLE);
                }
            }
            else if (mode == GL.MODE_MULTI)
            {
                log.Log(Py.Fmt("Mode: **{} gullies -> one manhole** ({})",
                               gullies.Count, RevitUtil.SafeName(manhole)));
                double offset = AskNum("gully_invert_offset_mm",
                                       "Pipe entry offset ABOVE the manhole bottom (mm):", 0);
                double slope = AskNum("gully_slope_ratio",
                                      "Slope 1:N  (enter N, e.g. 50; blank = level):", 0, blank: 0);
                int done = 0;
                int failed = 0;
                for (int i = 1; i <= gullies.Count; i++)
                {
                    Element g = gullies[i - 1];
                    string gname = RevitUtil.SafeName(g);
                    log.Log(Py.Fmt("--- Gully {}/{}: **{}** -> {}",
                                   i, gullies.Count, gname, RevitUtil.SafeName(manhole)));
                    try
                    {
                        // Each gully gets its own connection (downpipe + bend + run into the
                        // manhole centre), in its own transaction. One failure is logged and
                        // the rest continue.
                        GullyConnect.ConnectGullyToManhole(
                            doc, g, manhole, log: log.Log,
                            pipeTypeName: Config.GetPipeTypeName(),
                            systemTypeName: Config.GetPipeSystemTypeName(),
                            invertOffsetMm: offset, slopeRatio: slope);
                        done += 1;
                    }
                    catch (Exception ex) when (!(ex is ScriptExit))
                    {
                        failed += 1;
                        log.Log(Py.Fmt("**ERROR** on {}: {}", gname, ex.Message));
                    }
                }
                Forms.Alert(GL.MultiSummary(done, gullies.Count, RevitUtil.SafeName(manhole), failed),
                            title: GL.TITLE);
            }
            else  // both
            {
                log.Log(Py.Fmt("Gully: **{}**   |   Manhole: **{}**",
                               RevitUtil.SafeName(gully), RevitUtil.SafeName(manhole)));
                double offset = AskNum("gully_invert_offset_mm",
                                       "Pipe entry offset ABOVE the manhole bottom (mm):", 0);
                double slope = AskNum("gully_slope_ratio",
                                      "Slope 1:N  (enter N, e.g. 50; blank = level):", 0, blank: 0);
                try
                {
                    GullyConnect.ConnectGullyToManhole(
                        doc, gully, manhole, log: log.Log,
                        pipeTypeName: Config.GetPipeTypeName(),
                        systemTypeName: Config.GetPipeSystemTypeName(),
                        invertOffsetMm: offset, slopeRatio: slope);
                    Forms.Alert("Done.\n\nDownpipe + bend + run into the manhole centre.\n" +
                                "See the output window for the levels and sizes used.",
                                title: GL.TITLE);
                }
                catch (Exception ex) when (!(ex is ScriptExit))
                {
                    log.Log(Py.Fmt("**ERROR**: {}", ex.Message));
                    Forms.Alert(Py.Fmt("Couldn't complete the connection:\n\n{}", ex.Message),
                                title: GL.TITLE);
                }
            }
            log.Close();
        }

        /// <summary>_selected_instances: the selected family instances.</summary>
        private List<Element> SelectedInstances()
        {
            var output = new List<Element>();
            try
            {
                foreach (ElementId eid in _sel.GetElementIds())
                {
                    Element el = _doc.GetElement(eid);
                    if (el is FamilyInstance)
                        output.Add(el);
                }
            }
            catch (Exception) { }
            return output;
        }

        /// <summary>_pick: one picked element, or null (Esc / failure).</summary>
        private Element Pick(string msg)
        {
            try
            {
                Reference r = _sel.PickObject(ObjectType.Element, msg);
                return _doc.GetElement(r.ElementId);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// _ask_num: prompt for a number, remembering it between runs. Empty
        /// input -> <paramref name="blank"/> (which defaults to
        /// <paramref name="default"/>).
        /// </summary>
        private double AskNum(string key, string prompt, int @default, int? blank = null)
        {
            int blankValue = blank ?? @default;
            JObj s = Config.LoadSettings();
            string d = GL.AskDefaultText(s, key, @default);
            string ans = Forms.AskForString(@default: d, prompt: prompt, title: GL.TITLE);
            if (ans == null)
            {
                _log.Close();
                throw Script.Exit();
            }
            bool notANumber;
            double v = GL.ParseAnswer(ans, blankValue, out notANumber);
            if (notANumber)
                Forms.Alert(GL.BadNumberMessage(ans, blankValue), title: GL.TITLE);
            s[key] = v;
            try
            {
                Config.SaveSettings(s);
            }
            catch (Exception) { }
            return v;
        }
    }
}
