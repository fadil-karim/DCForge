using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Fencing > Fence Configs (port of
    /// 03_Fencing.panel/00_FenceConfigs.pushbutton/script.py) - the list of
    /// named set-ups used by Place New Fence and Update Fence.
    ///
    /// The main window is the LIST: every configuration with its values, plus
    /// Add new / Edit / Remove (double-click a row to edit). Add new and Edit
    /// open the configuration EDITOR - name, spacing, rotation, endpoints, and
    /// the post + foundation families, each behind a text search (posts from
    /// Generic Models / Columns / Structural Columns, foundations from
    /// Structural Foundations; '(none)' allowed on both).
    ///
    /// Saved in the settings, so they survive updates; Update Fence re-reads
    /// them by name, so an edit here re-spaces / re-rotates / re-posts /
    /// re-founds its fences on the next update.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class FenceConfigsCommand : DcaCommand
    {
        protected override void Run()
        {
            Document doc = Doc;
            List<string> postLabels = FenceRevit.PlaceableSymbols(doc, Fence.POST_CATEGORIES)
                                                .Select(t => t.Label).ToList();
            List<string> foundLabels = FenceRevit.PlaceableSymbols(doc, Fence.FOUNDATION_CATEGORIES)
                                                 .Select(t => t.Label).ToList();
            List<string> styleNames = Py.Sorted(new HashSet<string>(
                VtSerialize.LineStyleSubcategories(doc).Select(s2 => s2.Name)));
            List<string> panelLabels = FenceRevit.PlaceableSymbols(doc, Fence.PANEL_CATEGORIES)
                                                 .Select(t => t.Label).ToList();
            List<string> terrainLabels = Py.Sorted(new HashSet<string>(
                FenceRevit.TerrainElements(doc, links: true)
                          .Select(t => FenceRevit.ElementName(FenceRevit.TerrainEl(t)))));
            List<string> floorLabels = FenceRevit.FloorTypeNames(doc);
            new FenceConfigsWindow(doc, Config.LoadSettings(), postLabels, foundLabels,
                                   styleNames, panelLabels, terrainLabels, floorLabels).ShowDialog();
            // script.exit() - the run ends as cancelled, like the Python
            throw Script.Exit();
        }
    }
}
