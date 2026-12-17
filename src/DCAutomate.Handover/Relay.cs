using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;

namespace DCAutomate.Handover
{
    /// <summary>
    /// What every hand-over's App does: start the DCAutomate build that lies
    /// beside the assembly and pass Revit's calls on to it. The ribbon, the
    /// tools and everything else are DCAutomate's.
    /// </summary>
    internal sealed class Relay
    {
        private readonly Type _handover;
        private readonly string _former;
        private IExternalApplication _app;

        /// <param name="handover">The hand-over's own App class - its assembly says where the build lies.</param>
        /// <param name="former">The former name that App answers to.</param>
        public Relay(Type handover, string former)
        {
            _handover = handover;
            _former = former;
        }

        public Result OnStartup(UIControlledApplication application)
        {
            // Whatever goes wrong here is thrown on: the loader that asked
            // then starts the version before this one and tells the user why.
            string path = Beside.BuildPath(_handover.Assembly.Location, _former);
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
    }
}
