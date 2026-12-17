using Autodesk.Revit.UI;
using DCAutomate.Handover;

// DCAccelerate's namespace and class name, on purpose: they are what the loader
// and the Install Update of a copy installed as DCAccelerate ask for (see the
// project file).
namespace DCAccelerate.Framework
{
    /// <summary>
    /// The application class DCAccelerate's loader creates. It starts the
    /// DCAutomate build that lies beside this assembly (Relay.cs).
    /// </summary>
    public sealed class App : IExternalApplication
    {
        /// <summary>The former name this class answers to: the folder this file is in.</summary>
        private const string Former = "DCAccelerate";

        private readonly Relay _relay = new Relay(typeof(App), Former);

        public Result OnStartup(UIControlledApplication application)
        {
            return _relay.OnStartup(application);
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return _relay.OnShutdown(application);
        }

        /// <summary>
        /// DCAccelerate's Install Update calls this (by reflection) to hand the
        /// running session over to the version it has just installed. That
        /// is declined: the session shows a ribbon tab called DCAccelerate, and
        /// Revit gives a tab its name once, when it starts. The reason
        /// returned is shown to the user together with "Restart Revit to
        /// start using it". Keep the name and the signature.
        /// </summary>
        public static string SwitchIn(UIApplication uiapp)
        {
            return Beside.NotWhileRevitRuns(Former);
        }
    }
}
