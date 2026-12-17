using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Parameters > Bulk Change (port of
    /// 05_Parameters.panel/BulkChange.pushbutton/script.py) - a spreadsheet
    /// of parameter values for a set of elements, where a block of cells in
    /// one column takes a new value.
    ///
    /// 1. Source: an existing schedule (the main way) - its elements become
    ///    the rows and its parameter fields the columns, in schedule order and
    ///    with the schedule's headings - or a filter by category, then family
    ///    and type. Either can keep to what is selected in Revit.
    /// 2. Tick more parameters to add columns next to the Element Id and
    ///    Family : Type.
    /// 3. Sort by clicking a column header (numbers by value, P2 before P10)
    ///    and narrow the rows with column filters - contains, equals, greater
    ///    than, is blank and so on, or "Filter to selected values".
    /// 4. Select cells in ONE column the Excel way - click, Shift+click, drag,
    ///    Ctrl+click - type the new value and press "Change selected cells"
    ///    (or Enter). The values are written in one transaction, read back
    ///    into the grid, and the dialog stays open for the next change.
    ///
    /// Type parameters ([type]) are written once per type, which changes every
    /// instance of it. Read-only and element-reference parameters can be shown
    /// but not changed. Numbers are read in the parameter's project units.
    ///
    /// The script's module level (rows, schedules, the Revit selection, the
    /// settings and the element caches) is <see cref="Model"/>
    /// (BulkChangeCommand.Model.cs); its BulkWindow class is
    /// <see cref="BulkChangeWindow"/>.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed partial class BulkChangeCommand : DcaCommand
    {
        public const string S_CATEGORY = "bulk_change_category";
        public const string S_FAMILY = "bulk_change_family";
        public const string S_TYPE = "bulk_change_type";
        public const string S_PARAMS = "bulk_change_params";      // {category or "schedule:<name>": [parameter keys]}
        public const string S_SCHEDULE = "bulk_change_schedule";
        public const string ID_COL = "id";
        public const string LABEL_COL = "label";
        public const string LABEL_SORT = "slabel";
        public const string SHOW_COL = "show";

        public static readonly Dictionary<string, string> FIXED = new Dictionary<string, string>
        {
            { ID_COL, BulkChange.ID_KEY }, { LABEL_SORT, BulkChange.LABEL_KEY }, { LABEL_COL, BulkChange.LABEL_KEY },
        };

        protected override void Run()
        {
            Output output = Script.GetOutput();
            var model = new Model(Doc, UiDoc);

            var win = new BulkChangeWindow(model);
            win.ShowDialog();

            if (win.Log.Count > 0)
            {
                output.PrintMd(Py.Fmt("### Bulk Change - {0} value(s) changed", win.Changes));
                output.PrintTable(
                    win.Log.Select(e => new object[]
                    {
                        output.Linkify(RevitUtil.MakeId(e.owner.Value)), e.label,
                        e.old != null ? e.old : "", e.@new != null ? e.@new : "", e.result,
                    }).ToList(),
                    new[] { "Element / type", "Parameter", "Before", "After", "Result" });
            }
        }
    }
}
