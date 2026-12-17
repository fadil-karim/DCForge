using System.IO;
using Autodesk.Revit.Attributes;
using DCAutomate.Core;
using DCAutomate.Framework;
using DCAutomate.UI;

namespace DCAutomate.Commands
{
    /// <summary>
    /// Setup > Project Files (port of 00_Setup.panel/ProjectFiles.pushbutton/script.py):
    /// the file-management window for THIS project's files. The window
    /// itself is ProjectFilesWindow; the store behind it is Lib.ProjectFiles.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class ProjectFilesCommand : DcaCommand
    {
        protected override void Run()
        {
            string BASE = Path.Combine(Config.GetExportFolder(Doc.Title), "project_files");

            new ProjectFilesWindow(Doc, BASE).ShowDialog();
        }
    }
}
