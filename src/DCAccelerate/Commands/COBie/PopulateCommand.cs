using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// COBie / Uniclass - populate the COBie and Uniclass parameters from a
    /// rule set, in one undo step, with a dry run first (port of
    /// 11_COBie.panel/01_Populate.pushbutton/script.py).
    ///
    /// THE RULES (tab 1) say which elements get what: categories, a family /
    /// type / system pattern (contains, or a regular expression), the
    /// Uniclass Pr / Ss / EF codes, and a table of parameter -> value. Values
    /// may carry tokens - {family} {type} {category} {mark} {system} {level}
    /// {id} {pr} {pr_title} {ss} {ss_title} {ef} {ef_title} {uniclass} - and
    /// a new rule starts from the conventional set. Rules apply top to
    /// bottom; a later rule overrides an earlier one for the same parameter.
    ///
    /// PARAMETERS (tab 2): instance or type, text or yes/no, following the
    /// Autodesk COBie Extension and NBS conventions (overridable). Missing
    /// ones can be created as shared parameters (group 'pyMEP COBie', GUIDs
    /// derived from the names, bound to the rules' categories under
    /// Identity Data); one that already exists is used as it is.
    ///
    /// UNICLASS TABLES (tab 3): CSV exports of the official tables, searched
    /// from the rule editor by code or title words. Nothing is bundled.
    ///
    /// SCOPE (tab 4): whole model, active view or selection.
    ///
    /// DRY RUN prints and saves what would change (per element and
    /// parameter: old, new, action) without touching the model. APPLY binds
    /// the missing parameters, writes the values - instance parameters per
    /// element, type parameters once per type with conflicts reported - and
    /// saves a CSV of what happened. Everything runs in one
    /// TransactionGroup, so one undo.
    ///
    /// The rule set is kept per project (project_files/cobie_rules.json in
    /// the model's export folder) and can be exported and imported as JSON.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class PopulateCommand : DcaCommand
    {
        private const int ROW_CAP = 400;          // table rows shown in the output window

        private static readonly string[] HEADER =
        {
            "Id", "Category", "Family", "Type", "Parameter", "On", "Old", "New", "Action", "Rule"
        };

        private Output _output;
        private List<Element> _elements;
        private List<JObj> _rules;
        private CobieWindow.CobieResult _res;

        /// <summary>The counters of a plan, in the order pyMEP kept them.</summary>
        private sealed class Counts
        {
            public int Matched, Set, Unchanged, Missing, Readonly, Conflict;
        }

        // -----------------------------------------------------------------
        // the project's rule set
        // -----------------------------------------------------------------

        private string RulesPath()
        {
            return Path.Combine(Config.GetExportFolder(Doc.Title), "project_files", Cobie.RULES_FILENAME);
        }

        /// <summary>io.open(path, "r", encoding="utf-8").read(): strict UTF-8, universal newlines.</summary>
        private static string ReadUtf8(string path)
        {
            return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path))
                .Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private (List<JObj> Rules, JObj Params) LoadRules()
        {
            string path = RulesPath();
            if (!File.Exists(path)) return (new List<JObj>(), new JObj());
            try
            {
                return Cobie.RulesFromJson(ReadUtf8(path));
            }
            catch (Exception ex)
            {
                _output.PrintMd(Py.Fmt("- Could not read the saved rules ({0}); starting empty.", ex.Message));
                return (new List<JObj>(), new JObj());
            }
        }

        private void SaveRules(List<JObj> rules, JObj prms)
        {
            string path = RulesPath();
            try
            {
                string folder = Path.GetDirectoryName(path);
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                PyFile.Write(path, Py.Fmt("{0}", Cobie.RulesToJson(rules, prms)), "\n");
            }
            catch (Exception ex)
            {
                _output.PrintMd(Py.Fmt("- Could not save the rules: {0}", ex.Message));
            }
        }

        protected override void Run()
        {
            _output = Script.GetOutput();

            // -------------------------------------------------------------
            // dialog
            // -------------------------------------------------------------
            JObj settings = Config.LoadSettings();
            Dictionary<string, Category> categories = CobieRevit.ModelCategories(Doc);
            var (savedRules, savedParams) = LoadRules();
            var state = new JObj
            {
                { "scope", settings.Get(Cobie.SETTINGS_SCOPE) },
                { "bind", settings.Get(Cobie.SETTINGS_BIND, true) },
                { "write_blanks", settings.Get(Cobie.SETTINGS_WRITE_BLANKS, false) },
                { "folder", settings.Get(Cobie.SETTINGS_TABLES_FOLDER) },
            };

            var win = new CobieWindow(Py.Sorted(categories.Keys), savedRules, savedParams,
                                      CobieRevit.BoundParameterNames(Doc), state, CobieRevit.LoadTables);
            win.ShowDialog();
            if (win.Result == null) throw Script.Exit();
            _res = win.Result;
            _rules = _res.Rules.Where(r => Py.Truthy(r.Get("enabled", true))).ToList();
            JObj prms = _res.Params;

            SaveRules(_res.Rules, prms);
            try
            {
                settings[Cobie.SETTINGS_SCOPE] = _res.Scope;
                settings[Cobie.SETTINGS_BIND] = _res.Bind;
                settings[Cobie.SETTINGS_WRITE_BLANKS] = _res.WriteBlanks;
                if (!string.IsNullOrEmpty(_res.Folder))
                    settings[Cobie.SETTINGS_TABLES_FOLDER] = _res.Folder;
                Config.SaveSettings(settings);
            }
            catch (Exception)
            {
            }

            // -------------------------------------------------------------
            // scope
            // -------------------------------------------------------------
            var ruleCats = new List<string>();          // a Python set: insertion order here
            bool anyAll = false;
            foreach (JObj r in _rules)
            {
                var cats = (JArr)r["categories"];
                if (cats.Count > 0)
                {
                    foreach (string c in cats)
                        if (!ruleCats.Contains(c)) ruleCats.Add(c);
                }
                else
                {
                    anyAll = true;
                }
            }
            List<string> wanted = anyAll ? null : ruleCats;
            _elements = CobieRevit.ElementsInScope(Doc, UiDoc, _res.Scope, wanted);
            if (_elements.Count == 0)
            {
                Forms.Alert("No model elements in the chosen scope match the rules' categories.", exitscript: true);
                throw Script.Exit();
            }
            List<Category> bindCats = anyAll
                ? categories.Values.ToList()
                : ruleCats.Where(n => categories.ContainsKey(n)).Select(n => categories[n]).ToList();

            // -------------------------------------------------------------
            // dry run
            // -------------------------------------------------------------
            if (_res.Action == "dry")
            {
                var (dRows, _, dCounts) = BuildPlan(_res.Bind);
                string dPath = Report("dry run", dRows, dCounts, new List<(string, string, string)>());
                Forms.Alert(Py.Fmt("Dry run - nothing changed.\n\n{0} element(s) in scope, {1} matched a rule.\n"
                                   + "{2} value(s) would be set, {3} already right, {4} on a missing parameter, "
                                   + "{5} read-only, {6} type conflict(s).\n\n{7}",
                                   _elements.Count, dCounts.Matched, dCounts.Set, dCounts.Unchanged, dCounts.Missing,
                                   dCounts.Readonly, dCounts.Conflict, dPath ?? "(report not written)"),
                            title: "COBie / Uniclass");
                throw Script.Exit();
            }

            // -------------------------------------------------------------
            // apply - one undo step
            // -------------------------------------------------------------
            var bindRows = new List<(string Name, string Status, string Detail)>();
            List<List<object>> rows = null;
            Counts counts = null;
            int written = 0;
            int failed = 0;
            using (var tg = new TransactionGroup(Doc, Brand.Text("pyMEP: COBie / Uniclass")))
            {
                tg.Start();
                try
                {
                    if (_res.Bind)
                    {
                        var specs = Cobie.ParametersIn(_rules)
                            .Select(n => new CobieRevit.ParamSpec(n, Cobie.ParamKind(n, prms), Cobie.ParamType(n, prms)))
                            .ToList();
                        using (var t = new Transaction(Doc, Brand.Text("pyMEP: COBie parameters")))
                        {
                            RevitUtil.Quiet(t);
                            t.Start();
                            try
                            {
                                bindRows = CobieRevit.EnsureParameters(Doc, specs, bindCats);
                                t.Commit();
                            }
                            catch (Exception ex)
                            {
                                t.RollBack();
                                bindRows.Add(("(all)", "FAILED", Py.Fmt("{0}", ex.Message)));
                            }
                        }
                        try
                        {
                            Doc.Regenerate();
                        }
                        catch (Exception)
                        {
                        }
                    }

                    List<(Parameter Param, string Value, int Index)> writes;
                    (rows, writes, counts) = BuildPlan(false);
                    using (var t = new Transaction(Doc, Brand.Text("pyMEP: COBie / Uniclass values")))
                    {
                        RevitUtil.Quiet(t);
                        t.Start();
                        try
                        {
                            foreach (var w in writes)
                            {
                                bool ok;
                                string why;
                                try
                                {
                                    (ok, why) = CobieRevit.WriteText(w.Param, w.Value);
                                }
                                catch (Exception ex)
                                {
                                    ok = false;
                                    why = Py.Fmt("{0}", ex.Message);
                                }
                                if (ok)
                                {
                                    written += 1;
                                }
                                else
                                {
                                    failed += 1;
                                    rows[w.Index][8] = Py.Fmt("FAILED: {0}", !string.IsNullOrEmpty(why) ? why : "Set refused");
                                }
                            }
                            t.Commit();
                        }
                        catch (Exception)
                        {
                            t.RollBack();
                            throw;
                        }
                    }
                    tg.Assimilate();
                }
                catch (Exception ex) when (!(ex is ScriptExit))
                {
                    try
                    {
                        tg.RollBack();
                    }
                    catch (Exception)
                    {
                    }
                    Forms.Alert(Py.Fmt("Failed, nothing changed:\n\n{0}", ex.Message), exitscript: true);
                    throw Script.Exit();
                }
            }

            string path = Report("applied", rows, counts, bindRows, written, failed);
            var made = bindRows.Where(r => r.Status == "created" || r.Status == "extended").ToList();
            Forms.Alert(Py.Fmt("COBie / Uniclass applied.\n\n{0} value(s) written on {1} element(s){2}.\n"
                               + "{3} already right, {4} missing parameter(s), {5} read-only, {6} type conflict(s), "
                               + "{7} failed.\n\n{8}",
                               written, counts.Matched,
                               made.Count > 0 ? Py.Fmt(", {0} parameter(s) created or extended", made.Count) : "",
                               counts.Unchanged, counts.Missing, counts.Readonly, counts.Conflict, failed,
                               path ?? "(report not written)"),
                        title: "COBie / Uniclass");
        }

        // -----------------------------------------------------------------
        // the plan: one row per element and parameter
        // -----------------------------------------------------------------

        private (List<List<object>> Rows, List<(Parameter Param, string Value, int Index)> Writes, Counts Counts)
            BuildPlan(bool willBind)
        {
            var rows = new List<List<object>>();
            var writes = new List<(Parameter Param, string Value, int Index)>();
            var typeSeen = new Dictionary<(long, string), string>();      // (type id, parameter) -> planned value
            var counts = new Counts();
            foreach (Element el in _elements)
            {
                JObj facts = CobieRevit.ElementFacts(Doc, el);
                var wants = Cobie.PlanElement(facts, _rules, _res.WriteBlanks);
                if (wants.Count == 0) continue;
                counts.Matched += 1;
                var @base = new List<object> { facts["id"], facts["category"], facts["family"], facts["type"] };
                foreach (string name in Py.Sorted(wants.Keys))
                {
                    var (value, ruleName) = wants[name];
                    var (where, p, holder) = CobieRevit.FindParam(Doc, el, name);
                    if (where == null)
                    {
                        counts.Missing += 1;
                        rows.Add(Row(@base, name, "-", "", value,
                                     "missing parameter" + (willBind ? " (created by Apply)" : ""), ruleName));
                        continue;
                    }
                    if (where == "readonly")
                    {
                        counts.Readonly += 1;
                        rows.Add(Row(@base, name, "-", CobieRevit.CurrentText(p), value, "read-only", ruleName));
                        continue;
                    }
                    string target = CobieRevit.WantedText(p, value);
                    string old = CobieRevit.CurrentText(p);
                    if (where == "type")
                    {
                        var key = (RevitUtil.IdValue(holder.Id), name);
                        string seen;
                        if (typeSeen.TryGetValue(key, out seen))
                        {
                            if (seen != target)
                            {
                                counts.Conflict += 1;
                                rows.Add(Row(@base, name, "type", old, value,
                                             Py.Fmt("conflict: type already gets '{0}'", seen), ruleName));
                            }
                            continue;
                        }
                        typeSeen[key] = target;
                    }
                    if (old == target)
                    {
                        counts.Unchanged += 1;
                        rows.Add(Row(@base, name, where, old, value, "unchanged", ruleName));
                        continue;
                    }
                    counts.Set += 1;
                    rows.Add(Row(@base, name, where, old, value, "set", ruleName));
                    writes.Add((p, value, rows.Count - 1));
                }
            }
            return (rows, writes, counts);
        }

        private static List<object> Row(List<object> @base, params object[] rest)
        {
            var row = new List<object>(@base);
            row.AddRange(rest);
            return row;
        }

        private string Report(string title, List<List<object>> rows, Counts counts,
                              List<(string Name, string Status, string Detail)> bindRows,
                              int? written = null, int? failed = null)
        {
            _output.PrintMd(Py.Fmt("### COBie / Uniclass - {0}", title));
            var bits = new List<string>
            {
                Py.Fmt("**Elements in scope:** {0}", _elements.Count),
                Py.Fmt("**matched a rule:** {0}", counts.Matched),
                Py.Fmt("**set:** {0}", counts.Set),
                Py.Fmt("**unchanged:** {0}", counts.Unchanged),
                Py.Fmt("**missing parameter:** {0}", counts.Missing),
                Py.Fmt("**read-only:** {0}", counts.Readonly),
                Py.Fmt("**type conflicts:** {0}", counts.Conflict),
            };
            if (written != null)
            {
                bits.Add(Py.Fmt("**written:** {0}", written.Value));
                bits.Add(Py.Fmt("**failed:** {0}", failed.Value));
            }
            _output.PrintMd(string.Join("  |  ", bits));
            if (bindRows.Count > 0)
            {
                _output.PrintMd("**Parameters**");
                _output.PrintTable(bindRows.Select(r => new object[] { r.Name, r.Status, r.Detail }).ToList(),
                                   new[] { "Parameter", "Status", "Detail" });
            }
            if (rows.Count > 0)
            {
                var shown = rows.Take(ROW_CAP);
                _output.PrintTable(shown.Select(r => r.Select(c => (object)Py.Fmt("{0}", c)).ToList()).ToList(), HEADER);
                if (rows.Count > ROW_CAP)
                    _output.PrintMd(Py.Fmt("- {0} more row(s) in the CSV.", rows.Count - ROW_CAP));
            }
            string path = CobieRevit.WriteReport(Config.GetExportFolder(Doc.Title),
                                                 "cobie_" + Py.Split(title)[0].ToLowerInvariant(), HEADER, rows);
            if (path != null)
                _output.PrintMd(Py.Fmt("Report: `{0}`", path));
            return path;
        }
    }
}
