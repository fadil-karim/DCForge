using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;

// DCForge's namespace and class name, on purpose: they are what the loader of
// a copy installed as DCForge asks for (see the project file).
namespace DCForge.Framework
{
    /// <summary>
    /// The application class DCForge's loader creates. It starts the DCAccelerate
    /// build that lies beside this assembly and passes Revit's calls on to
    /// it; the ribbon, the tools and everything else are DCAccelerate's.
    /// </summary>
    public sealed class App : IExternalApplication
    {
        private IExternalApplication _app;

        public Result OnStartup(UIControlledApplication application)
        {
            // Whatever goes wrong here is thrown on: DCForge's loader then
            // starts the version before this one and tells the user why.
            string path = Beside.BuildPath(typeof(App).Assembly.Location);
            if (!File.Exists(path))
                throw new FileNotFoundException(Path.GetFileName(path) + " is missing from " + Path.GetDirectoryName(path));
            Assembly build = Assembly.LoadFrom(path);
            Type type = build.GetType(Beside.BuildAppClass, true);
            var app = (IExternalApplication)Activator.CreateInstance(type);
            Result result = app.OnStartup(application);
            if (result == Result.Succeeded) _app = app;
            return result;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return _app != null ? _app.OnShutdown(application) : Result.Succeeded;
        }

        /// <summary>
        /// DCForge's Install Update calls this (by reflection) to hand the
        /// running session over to the version it has just installed. That
        /// is declined: the session shows a ribbon tab called DCForge, and
        /// Revit gives a tab its name once, when it starts. The reason
        /// returned is shown to the user together with "Restart Revit to
        /// start using it". Keep the name and the signature.
        /// </summary>
        public static string SwitchIn(UIApplication uiapp)
        {
            return Beside.NotWhileRevitRuns;
        }
    }
}
