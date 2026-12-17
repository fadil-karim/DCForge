using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using DCAccelerate.Core;
using DCAccelerate.Lib;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// The add-in's entry point. Revit's manifest (DCAccelerate.addin) names the
    /// small loader next to it; the loader finds the installed version and
    /// creates this class from it (a developer's manifest may name it
    /// directly). KEEP ITS FULL NAME, DCAccelerate.Framework.App - every loader
    /// already installed looks for exactly that. It builds the ribbon tab
    /// from content\ribbon.json, dresses
    /// the icon-only buttons, applies the hidden-panels choice and keeps the
    /// icons in step with Revit's light / dark theme.
    ///
    /// It is also the door a NEWER build comes in through when Install
    /// Update switches a running session over (see <see cref="SwitchTo"/>
    /// and <see cref="SwitchIn"/>).
    /// </summary>
    public sealed class App : IExternalApplication
    {
        /// <summary>Give the ribbon this many idle events to finish building, then stop trying.</summary>
        private const int MaxIdleTries = 50;

        private static RibbonBuilder.Host _host;
        private static Action _unhookIdle;
        private static Action _unhookTheme;
        private static int _idleTries;
        private static bool _dark;

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                Session.EnsureInitialized();
                _host = RibbonBuilder.Host.From(application);
                _dark = IsDarkTheme();
                int buttons = RibbonBuilder.Build(_host, Session.Manifest, Session.AssemblyPath, Session.ContentRoot, _dark);
                if (buttons == 0) throw new InvalidOperationException("its ribbon came out empty (content\\ribbon.json missing or unreadable?)");
            }
            catch (Exception ex)
            {
                // A build that cannot put its ribbon up has NOT started, and
                // says so by throwing: the loader that brought it in then
                // starts the version before it and tells the user (see
                // src/DCAccelerate.Loader). Started straight from a manifest,
                // Revit reports the failure itself.
                Retire();
                throw new InvalidOperationException("the ribbon tab could not be built - " + ex.Message, ex);
            }
            // from here on nothing may hurt Revit's startup
            try { Dress(); } catch (Exception) { }
            try { Hook(application); } catch (Exception) { }
            try { ElementSelector.Prepare(); } catch (Exception) { }
            // only a version that came up clears away the ones before it
            try { Updater.CleanOldVersions(Session.InstallRoot); } catch (Exception) { }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            Retire();
            return Result.Succeeded;
        }

        // -----------------------------------------------------------------
        // ribbon dressing and events
        // -----------------------------------------------------------------

        /// <summary>The parts the official ribbon API cannot do. True when the tab was found.</summary>
        private static bool Dress()
        {
            bool found = RibbonBuilder.DressIconOnly(Session.Manifest);
            RibbonBuilder.ApplySavedPanelVisibility();
            return found;
        }

        private static bool IsDarkTheme()
        {
#if REVIT2024_OR_GREATER
            try { return UIThemeManager.CurrentTheme == UITheme.Dark; }
            catch (Exception) { return false; }
#else
            return false;
#endif
        }

        private static void Hook(UIControlledApplication app)
        {
            Retire();
            _idleTries = 0;
            EventHandler<IdlingEventArgs> idle = OnIdling;
            app.Idling += idle;
            _unhookIdle = () => { try { app.Idling -= idle; } catch (Exception) { } };
#if REVIT2024_OR_GREATER
            EventHandler<ThemeChangedEventArgs> theme = OnThemeChanged;
            app.ThemeChanged += theme;
            _unhookTheme = () => { try { app.ThemeChanged -= theme; } catch (Exception) { } };
#endif
        }

        private static void Hook(UIApplication app)
        {
            Retire();
            _idleTries = 0;
            EventHandler<IdlingEventArgs> idle = OnIdling;
            app.Idling += idle;
            _unhookIdle = () => { try { app.Idling -= idle; } catch (Exception) { } };
#if REVIT2024_OR_GREATER
            EventHandler<ThemeChangedEventArgs> theme = OnThemeChanged;
            app.ThemeChanged += theme;
            _unhookTheme = () => { try { app.ThemeChanged -= theme; } catch (Exception) { } };
#endif
        }

        /// <summary>Let go of Revit's events (shutdown, or a newer build has taken over).</summary>
        private static void Retire()
        {
            Action idle = _unhookIdle, theme = _unhookTheme;
            _unhookIdle = null;
            _unhookTheme = null;
            if (idle != null) idle();
            if (theme != null) theme();
        }

        /// <summary>
        /// The ribbon is fully there once Revit goes idle for the first
        /// time: dress it again (Revit may have laid the tab out afresh),
        /// then stop listening so the handler never lingers.
        /// </summary>
        private static void OnIdling(object sender, IdlingEventArgs e)
        {
            _idleTries++;
            bool done = false;
            try
            {
                var uiapp = sender as UIApplication;
                if (uiapp != null && Session.UiApp == null) Session.UiApp = uiapp;
                done = Dress();
            }
            catch (Exception) { done = false; }
            if (done || _idleTries >= MaxIdleTries)
            {
                Action idle = _unhookIdle;
                _unhookIdle = null;
                if (idle != null) idle();
            }
        }

#if REVIT2024_OR_GREATER
        /// <summary>Revit switched between its light and dark theme: swap the icon set.</summary>
        private static void OnThemeChanged(object sender, ThemeChangedEventArgs e)
        {
            try
            {
                bool dark = IsDarkTheme();
                if (dark == _dark) return;
                _dark = dark;
                var uiapp = sender as UIApplication;
                RibbonBuilder.Host host = uiapp != null ? RibbonBuilder.Host.From(uiapp) : _host;
                if (host == null) return;
                RibbonBuilder.Build(host, Session.Manifest, Session.AssemblyPath, Session.ContentRoot, dark);
                Dress();
            }
            catch (Exception) { }
        }
#endif

        // -----------------------------------------------------------------
        // switching a running session to another build (Install Update)
        // -----------------------------------------------------------------

        /// <summary>
        /// Hand the running session over to the build at
        /// <paramref name="assemblyPath"/>: load it next to this one and let
        /// it re-point every ribbon button at itself. Returns null when the
        /// session now runs the other build, else the reason it could not be
        /// done (the update then takes effect at the next Revit start).
        /// </summary>
        public static string SwitchTo(string assemblyPath, UIApplication uiapp)
        {
            try
            {
                if (string.IsNullOrEmpty(assemblyPath) || !File.Exists(assemblyPath))
                    return "the new build has no assembly for Revit " + Session.RevitYear;
                string mine = typeof(App).Assembly.GetName().Name;
                string theirs = AssemblyName.GetAssemblyName(assemblyPath).Name;
                if (string.Equals(mine, theirs, StringComparison.OrdinalIgnoreCase))
                    return "this version is loaded already";     // one identity loads once per session

                Assembly asm = Assembly.LoadFrom(assemblyPath);
                Type app = asm.GetType(typeof(App).FullName, false);
                MethodInfo entry = app == null ? null : app.GetMethod("SwitchIn", BindingFlags.Public | BindingFlags.Static);
                if (entry == null) return "the new build cannot take over a running session";
                string problem = entry.Invoke(null, new object[] { uiapp }) as string;
                if (!string.IsNullOrEmpty(problem)) return problem;

                Retire();           // the new build listens from here on
                return null;
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                return inner.Message;
            }
        }

        /// <summary>
        /// Called (by reflection) by the build that was running when Install
        /// Update put this one on disk: take the ribbon over. Returns null on
        /// success, else what went wrong. Keep the name and the signature -
        /// older builds look for exactly this.
        /// </summary>
        public static string SwitchIn(UIApplication uiapp)
        {
            try
            {
                Session.EnsureInitialized();
                Session.UiApp = uiapp;
                _host = RibbonBuilder.Host.From(uiapp);
                _dark = IsDarkTheme();
                int buttons = RibbonBuilder.Build(_host, Session.Manifest, Session.AssemblyPath, Session.ContentRoot, _dark);
                if (buttons == 0) return "the new build's ribbon is empty";
                RibbonBuilder.ReorderPanels(Session.Manifest);
                Dress();
                Hook(uiapp);
                try { ElementSelector.Prepare(); } catch (Exception) { }
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }
}
