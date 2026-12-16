using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;

namespace DCForge.Loader
{
    /// <summary>
    /// The class Revit's manifest (DCForge.addin) names. At Revit's start it
    /// finds the installed DCForge version for this Revit, loads that
    /// assembly and hands over to its application class; from then on it only
    /// passes Revit's shutdown call along.
    ///
    /// When the chosen version cannot start (its application class throws or
    /// reports failure) the other installed versions are tried, newest first,
    /// and the user is told which one is running - a bad release must never
    /// leave Revit without the ribbon it takes to install a better one.
    ///
    /// Nothing else belongs here - see DCForge.Loader.csproj for why this
    /// assembly has to stay the same from release to release.
    /// </summary>
    public sealed class Startup : IExternalApplication
    {
        private IExternalApplication _app;

        public Result OnStartup(UIControlledApplication application)
        {
            var problems = new List<string>();
            try
            {
                string year = application.ControlledApplication.VersionNumber;
                string root = Locator.DefaultRoot();
                List<string> candidates = Locator.Candidates(root, year);
                if (candidates.Count == 0)
                {
                    Tell("No DCForge build for Revit " + year + " was found in\n" +
                         Path.Combine(root, "versions") + "\n\nRun the DCForge setup again.");
                    return Result.Succeeded;
                }

                foreach (string dll in candidates)
                {
                    string folder = Locator.FolderOf(dll);
                    try
                    {
                        Assembly assembly = Assembly.LoadFrom(dll);
                        Type type = assembly.GetType(Locator.AppClass, true);
                        var app = (IExternalApplication)Activator.CreateInstance(type);
                        if (app.OnStartup(application) == Result.Succeeded)
                        {
                            _app = app;
                            if (problems.Count > 0)
                                Tell(string.Join("\n\n", problems) + "\n\nDCForge " + folder + " is running instead. " +
                                     "Use DCForge > Install Update once a newer version is out.");
                            return Result.Succeeded;
                        }
                        problems.Add("DCForge " + folder + " could not start in this Revit.");
                    }
                    catch (Exception ex)
                    {
                        problems.Add("DCForge " + folder + " could not start in this Revit:\n" + Reason(ex));
                    }
                }
            }
            catch (Exception ex)
            {
                problems.Add("DCForge could not start:\n" + Reason(ex));
            }

            Tell(string.Join("\n\n", problems) + "\n\nRunning the DCForge setup again usually puts this right.");
            // never hurt Revit's own startup
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            try
            {
                if (_app != null) return _app.OnShutdown(application);
            }
            catch (Exception)
            {
            }
            return Result.Succeeded;
        }

        private static string Reason(Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            return ex.Message;
        }

        private static void Tell(string message)
        {
            try { TaskDialog.Show("DCForge", message); }
            catch (Exception) { }
        }
    }
}
