using System;
using System.Windows;

namespace DCAccelerate.Lib
{
    /// <summary>The window half of ProjectDataUi (port of lib/pymep_project_data_ui.py).</summary>
    public static partial class ProjectDataUi
    {
        /// <summary>
        /// _force_on_top: keep the dialog in FRONT of Revit. The load-bearing
        /// part is the OWNER (Revit's main window), which Wpf.Setup already
        /// set; Topmost + Activate are the belt on top.
        /// </summary>
        public static void ForceOnTop(Window win)
        {
            try
            {
                win.Topmost = true;
                win.Loaded += (sender, args) =>
                {
                    try
                    {
                        win.Activate();
                        win.Topmost = false;
                        win.Topmost = true;     // re-assert above the output
                    }
                    catch (Exception) { }
                };
            }
            catch (Exception) { }
        }
    }
}
