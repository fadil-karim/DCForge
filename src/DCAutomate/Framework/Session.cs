using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCAutomate.Core;

namespace DCAutomate.Framework
{
    /// <summary>script.exit(): ends the running command quietly (Revit reports it as cancelled).</summary>
    public sealed class ScriptExit : Exception
    {
        public ScriptExit() : base("script exit") { }
    }

    /// <summary>
    /// What the add-in knows about itself and about the command that is
    /// running right now: the Revit application, the install folders, the
    /// version and the ribbon manifest.
    /// </summary>
    public static class Session
    {
#if REVIT2027
        public const int RevitYear = 2027;
#elif REVIT2026
        public const int RevitYear = 2026;
#elif REVIT2025
        public const int RevitYear = 2025;
#elif REVIT2024
        public const int RevitYear = 2024;
#elif REVIT2023
        public const int RevitYear = 2023;
#else
        public const int RevitYear = 2022;
#endif

        private static bool _initialized;
        private static readonly object Gate = new object();

        /// <summary>Full path of the add-in DLL.</summary>
        public static string AssemblyPath { get; private set; }

        /// <summary>The installed version's root folder: holds version.txt, content\ and bin\.</summary>
        public static string InstallRoot { get; private set; }

        /// <summary>&lt;InstallRoot&gt;\content - ribbon.json, icons, dashboards.</summary>
        public static string ContentRoot { get { return Path.Combine(InstallRoot ?? "", "content"); } }

        /// <summary>The running version as a tag ("v1.2.0").</summary>
        public static string VersionTag { get; private set; }

        /// <summary>The ribbon as data (content\ribbon.json).</summary>
        public static RibbonManifest Manifest { get; private set; }

        /// <summary>The Revit application (pyRevit's __revit__). Set by the first command or idle event.</summary>
        public static UIApplication UiApp { get; internal set; }

        /// <summary>revit.uidoc - the active UI document, or null when none is open.</summary>
        public static UIDocument UiDoc
        {
            get { try { return UiApp != null ? UiApp.ActiveUIDocument : null; } catch (Exception) { return null; } }
        }

        /// <summary>revit.doc - the active document, or null when none is open.</summary>
        public static Document Doc
        {
            get { UIDocument u = UiDoc; return u != null ? u.Document : null; }
        }

        /// <summary>
        /// The running command's short name ("02_MergePipes"): the default
        /// title of its dialogs and of its output window. "DCAutomate" outside a
        /// command.
        /// </summary>
        public static string CommandName { get; internal set; }

        /// <summary>The running command's ribbon caption on one line ("Merge Pipes").</summary>
        public static string CommandTitle { get; internal set; }

        /// <summary>The running command's output window (created on first use), or null outside a command.</summary>
        internal static Output CurrentOutput;

        /// <summary>Revit's main window handle (owner of every dialog).</summary>
        public static IntPtr MainWindowHandle
        {
            get
            {
                try { if (UiApp != null) return UiApp.MainWindowHandle; } catch (Exception) { }
                try { return Autodesk.Windows.ComponentManager.ApplicationWindow; } catch (Exception) { }
                try { return System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; } catch (Exception) { }
                return IntPtr.Zero;
            }
        }

        /// <summary>
        /// Work out where this build lives and load its manifest. Safe to
        /// call any number of times; the first call does the work. Runs from
        /// the application's startup AND from every command, so a build that
        /// Revit loaded later in the session (an in-session update) sets
        /// itself up the same way.
        /// </summary>
        public static void EnsureInitialized()
        {
            if (_initialized) return;
            lock (Gate)
            {
                if (_initialized) return;
                Assembly asm = typeof(Session).Assembly;
                AssemblyPath = asm.Location;
                InstallRoot = FindInstallRoot(Path.GetDirectoryName(AssemblyPath));

                string tag = null;
                try
                {
                    var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                    if (info != null && !string.IsNullOrEmpty(info.InformationalVersion))
                        tag = info.InformationalVersion.Split('+')[0].Trim();
                }
                catch (Exception) { }
                if (string.IsNullOrEmpty(tag))
                {
                    try { tag = File.ReadAllText(Path.Combine(InstallRoot, "version.txt")).Trim(); }
                    catch (Exception) { tag = ""; }
                }
                VersionTag = tag ?? "";

                Config.ExtRoot = InstallRoot;
                Config.SetLocalVersion(VersionTag);
                // a copy installed under one of the product's former names
                // keeps updating itself where that install's loader looks
                Lib.Updater.RunningFrom(InstallRoot);
                Config.KnownDownloadsFolder = KnownFolders.Downloads;

                try
                {
                    Manifest = RibbonManifest.Load(Path.Combine(ContentRoot, "ribbon.json"), Brand.Name, VersionTag);
                }
                catch (Exception)
                {
                    Manifest = new RibbonManifest { Tab = Brand.Name };
                }
                if (CommandName == null) CommandName = Brand.Name;
                _initialized = true;
            }
        }

        /// <summary>The nearest folder at or above <paramref name="start"/> that holds content\ribbon.json.</summary>
        private static string FindInstallRoot(string start)
        {
            string dir = start;
            for (int i = 0; i < 7 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "content", "ribbon.json"))) return dir;
                dir = Path.GetDirectoryName(dir);
            }
            return start;
        }

        // -----------------------------------------------------------------
        // the running command
        // -----------------------------------------------------------------

        private static readonly Dictionary<string, RibbonItemDef> ByClass = new Dictionary<string, RibbonItemDef>();

        internal static RibbonItemDef ButtonFor(Type commandType)
        {
            string name = commandType.FullName ?? commandType.Name;
            RibbonItemDef def;
            lock (ByClass)
            {
                if (!ByClass.TryGetValue(name, out def))
                {
                    def = Manifest != null ? Manifest.FindByClass(name) : null;
                    ByClass[name] = def;
                }
            }
            return def;
        }

        internal static void Begin(Type commandType, UIApplication uiapp)
        {
            UiApp = uiapp;
            try { ElementSelector.Prepare(); } catch (Exception) { }   // output-window links need an API context to be set up in
            RibbonItemDef def = ButtonFor(commandType);
            string fallback = commandType.Name.EndsWith("Command", StringComparison.Ordinal)
                ? commandType.Name.Substring(0, commandType.Name.Length - "Command".Length)
                : commandType.Name;
            CommandName = def != null && !string.IsNullOrEmpty(def.Bundle) ? def.Bundle : fallback;
            CommandTitle = def != null && !string.IsNullOrEmpty(def.Title) ? def.FlatTitle : fallback;
            CurrentOutput = null;
        }

        internal static void End()
        {
            CurrentOutput = null;
            CommandName = Brand.Name;
            CommandTitle = Brand.Name;
        }
    }

    /// <summary>pyRevit's <c>script</c> module: the running command's output window and a way out.</summary>
    public static class Script
    {
        /// <summary>
        /// script.get_output(): the running command's output window. Getting
        /// it does not show it - the window appears with the first print.
        /// </summary>
        public static Output GetOutput()
        {
            if (Session.CurrentOutput == null) Session.CurrentOutput = new Output(Session.CommandName);
            return Session.CurrentOutput;
        }

        /// <summary>
        /// script.exit(): write <c>throw Script.Exit();</c> - the command ends
        /// there, quietly, and Revit reports it as cancelled.
        /// </summary>
        public static ScriptExit Exit()
        {
            return new ScriptExit();
        }

        /// <summary>A file bundled with the add-in: a path below the content folder.</summary>
        public static string ContentFile(params string[] parts)
        {
            string path = Session.ContentRoot;
            foreach (string part in parts) path = Path.Combine(path, part);
            return path;
        }
    }

    /// <summary>Windows known folders the .NET Environment class does not expose.</summary>
    internal static class KnownFolders
    {
        /// <summary>The shell's Downloads folder (handles relocated / OneDrive Downloads); null when unknown.</summary>
        public static string Downloads()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\User Shell Folders"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("{374DE290-123F-4565-9164-39C4925E467B}", null,
                                                  Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames);
                        if (val != null && val.ToString().Length > 0) return val.ToString();
                    }
                }
            }
            catch (Exception) { }
            return null;
        }
    }
}
