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
    /// COBie Check - the state of the COBie data in this model, read only
    /// (port of 11_COBie.panel/02_Check.pushbutton/script.py).
    ///
    /// Every model element whose category carries the COBie parameter is
    /// listed with its flag (yes / no / unset), Mark, Uniclass Pr and Ss
    /// codes. The report gives the counts per category and the issues:
    /// flagged elements without a Mark, without a Pr code, without an Ss
    /// code, and Marks shared by several flagged elements. A CSV of the
    /// elements and one of the issues go to the model's export folder.
    ///
    /// Needs a bound COBie parameter - run COBie / Uniclass with 'create and
    /// bind' first when there is none.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class CheckCommand : DcaCommand
    {
        private const string PR = "Classification.Uniclass.Pr.Number";
        private const string SS = "Classification.Uniclass.Ss.Number";
        private const int ISSUE_CAP = 500;

        protected override void Run()
        {
            Output output = Script.GetOutput();

            HashSet<string> bound = CobieRevit.BoundParameterNames(Doc);
            if (!bound.Contains("COBie"))
            {
                Forms.Alert("No 'COBie' parameter is bound in this project, so there is nothing to check.\n\n"
                            + "Run COBie / Uniclass with 'create and bind the parameters that are missing' ticked first.",
                            exitscript: true);
                throw Script.Exit();
            }

            var rows = new List<JObj>();
            var perCat = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
            foreach (Element el in CobieRevit.ElementsInScope(Doc, UiDoc, Cobie.SCOPE_MODEL, null))
            {
                Parameter p = CobieRevit.ReadParam(Doc, el, "COBie");
                if (p == null) continue;
                JObj facts = CobieRevit.ElementFacts(Doc, el);
                string flagText = CobieRevit.CurrentText(p);
                bool? flag = null;
                if (flagText == "1") flag = true;
                else if (flagText == "0") flag = false;
                Parameter prP = CobieRevit.ReadParam(Doc, el, PR);
                Parameter ssP = CobieRevit.ReadParam(Doc, el, SS);
                var row = new JObj
                {
                    { "id", facts["id"] },
                    { "category", facts["category"] },
                    { "family", facts["family"] },
                    { "type", facts["type"] },
                    { "mark", facts["mark"] },
                    { "cobie", flag },
                    { "pr", prP != null ? CobieRevit.CurrentText(prP) : "" },
                    { "ss", ssP != null ? CobieRevit.CurrentText(ssP) : "" },
                };
                rows.Add(row);
                var c = Py.SetDefault(perCat, (string)facts["category"],
                                      new Dictionary<string, int> { { "yes", 0 }, { "no", 0 }, { "unset", 0 } });
                c[flag == true ? "yes" : flag == false ? "no" : "unset"] += 1;
            }

            var (issues, summary) = Cobie.CheckRows(rows);

            output.PrintMd("### COBie Check");
            output.PrintMd(Py.Fmt("**Elements with a COBie parameter:** {0}  |  **flagged:** {1}  |  "
                                  + "**not flagged:** {2}  |  **unset:** {3}  |  **issues:** {4}  |  "
                                  + "**Pr parameter bound:** {5}  |  **Ss parameter bound:** {6}",
                                  summary["elements"], summary["cobie_yes"], summary["cobie_no"],
                                  summary["cobie_unset"], summary["issues"],
                                  bound.Contains(PR) ? "yes" : "NO",
                                  bound.Contains(SS) ? "yes" : "NO"));
            output.PrintTable(
                Py.Sorted(perCat.Keys).Select(cat => new object[] { cat, perCat[cat]["yes"], perCat[cat]["no"], perCat[cat]["unset"] }).ToList(),
                new[] { "Category", "COBie yes", "COBie no", "unset" });

            // dict((r["id"], r) for r in rows): a later row with the same id wins
            var byId = new Dictionary<object, JObj>();
            foreach (JObj r in rows) byId[r["id"]] = r;
            if (issues.Count > 0)
            {
                output.PrintMd("**Issues**");
                var table = new List<object[]>();
                foreach (var (eid, text) in issues.Take(ISSUE_CAP))
                {
                    JObj r;
                    if (eid == null || !byId.TryGetValue(eid, out r)) r = new JObj();
                    string link;
                    try
                    {
                        link = output.Linkify(RevitUtil.MakeId(Convert.ToInt64(eid, Py.Inv)));
                    }
                    catch (Exception)
                    {
                        link = Py.Fmt("{0}", eid);
                    }
                    table.Add(new object[]
                    {
                        link, r.Get("category", ""), r.Get("family", ""), r.Get("type", ""), r.Get("mark", ""), text,
                    });
                }
                output.PrintTable(table, new[] { "Id", "Category", "Family", "Type", "Mark", "Issue" });
                if (issues.Count > ISSUE_CAP)
                    output.PrintMd(Py.Fmt("- {0} more issue(s) in the CSV.", issues.Count - ISSUE_CAP));
            }
            else
            {
                output.PrintMd("No issues found.");
            }

            string folder = Config.GetExportFolder(Doc.Title);
            string p1 = CobieRevit.WriteReport(folder, "cobie_check_elements",
                new object[] { "Id", "Category", "Family", "Type", "Mark", "COBie", "Pr", "Ss" },
                rows.Select(r => new object[]
                {
                    r["id"], r["category"], r["family"], r["type"], r["mark"],
                    Equals(r["cobie"], true) ? "yes" : Equals(r["cobie"], false) ? "no" : "",
                    r["pr"], r["ss"],
                }).ToList());
            string p2 = CobieRevit.WriteReport(folder, "cobie_check_issues", new object[] { "Id", "Issue" },
                issues.Select(i => new object[] { i.Id, i.Text }).ToList());
            foreach (string p in new[] { p1, p2 })
            {
                if (!string.IsNullOrEmpty(p))
                    output.PrintMd(Py.Fmt("Report: `{0}`", p));
            }

            Forms.Alert(Py.Fmt("COBie Check\n\n{0} element(s) carry the COBie parameter: {1} flagged, {2} not, {3} unset.\n"
                               + "{4} issue(s) - see the output window and the CSV reports.",
                               summary["elements"], summary["cobie_yes"], summary["cobie_no"],
                               summary["cobie_unset"], summary["issues"]),
                        title: "COBie Check");
        }
    }
}
