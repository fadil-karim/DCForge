using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Markup;

namespace DCAccelerate.UiSmoke
{
    /// <summary>
    /// Brings up the layout of every dialog in a built add-in, without Revit.
    ///
    /// The add-in is loaded from its file exactly as DCAccelerate.Loader loads it.
    /// For every class with a compiled layout the window object is created
    /// with the base class set up but none of the dialog's own constructor
    /// run (that needs Revit objects), then InitializeComponent() is called -
    /// the very call each dialog's constructor starts with - and the content
    /// is measured and arranged, which applies styles and control templates.
    /// A layout the runtime cannot find, a resource that is missing, a
    /// property or value WPF does not accept: all of that fails here instead
    /// of in front of someone in Revit.
    ///
    /// What it cannot judge is reported as such, never as a pass: a handler
    /// that fires while the layout loads and trips over fields the skipped
    /// constructor would have set, or code that needs the Revit API.
    ///
    ///   DCAccelerate.UiSmoke.exe path\to\DCAccelerate.1.0.dll      exit code 0 = nothing failed
    /// </summary>
    internal static class Program
    {
        private enum Result { Ok, NotJudged, Failed }

        private static Assembly _addin;
        private static bool _onBuildServer;

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length != 1)
            {
                Console.Error.WriteLine("usage: DCAccelerate.UiSmoke <path to DCAccelerate.<version>.dll>");
                return 2;
            }
            string path = Path.GetFullPath(args[0]);
            if (!File.Exists(path))
            {
                Console.Error.WriteLine("not found: " + path);
                return 2;
            }
            _onBuildServer = string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase);

            _addin = Assembly.LoadFrom(path);          // what DCAccelerate.Loader does
            string asmName = _addin.GetName().Name;
            Console.WriteLine(Path.GetFileName(path) + "  (" + Folder(path) + ", " + RuntimeInformation.FrameworkDescription + ")");

            Type[] types;
            try { types = _addin.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }

            // every compiled layout in the assembly, by its resource name
            var layouts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            using (Stream s = _addin.GetManifestResourceStream(asmName + ".g.resources"))
            {
                if (s != null)
                    using (var reader = new ResourceReader(s))
                        foreach (DictionaryEntry e in reader)
                        {
                            string key = (string)e.Key;
                            if (key.EndsWith(".baml", StringComparison.OrdinalIgnoreCase)) layouts.Add(key);
                        }
            }
            if (layouts.Count == 0)
            {
                Report(Result.Failed, asmName, "the assembly carries no compiled layouts at all");
                return 1;
            }

            int ok = 0, notJudged = 0, failed = 0;
            var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Type t in types.Where(IsLayoutClass).OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                MethodInfo init = t.GetMethod("InitializeComponent",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                    null, Type.EmptyTypes, null);
                string uri = LayoutUri(init);
                if (uri != null)
                {
                    int at = uri.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
                    if (at >= 0) covered.Add(Path.ChangeExtension(uri.Substring(at + ";component/".Length), ".baml"));
                }
                Result r = Judge(t.FullName, () => Load(t, init));
                if (r == Result.Ok) ok++; else if (r == Result.NotJudged) notJudged++; else failed++;
            }

            // layouts no class claims: shared style dictionaries, or a dialog
            // whose class could not even be read without Revit
            foreach (string key in layouts)
            {
                if (covered.Contains(key)) continue;
                string part = Path.ChangeExtension(key, ".xaml");
                Result r = Judge(part, () =>
                {
                    object o = Application.LoadComponent(new Uri("/" + asmName + ";component/" + part, UriKind.Relative));
                    Layout(o);
                });
                if (r == Result.Ok) ok++; else if (r == Result.NotJudged) notJudged++; else failed++;
            }

            Console.WriteLine("  " + ok + " loaded, " + notJudged + " not judged, " + failed + " failed  (" + layouts.Count + " layouts in the assembly)");
            return failed == 0 ? 0 : 1;
        }

        private static string Folder(string path)
        {
            // ...\bin\R2024\Release\DCAccelerate.1.0.dll  ->  R2024
            string dir = Path.GetDirectoryName(path);
            for (int i = 0; i < 3 && dir != null; i++)
            {
                string name = Path.GetFileName(dir);
                if (name.Length == 5 && name[0] == 'R' && name.Skip(1).All(char.IsDigit)) return "Revit " + name.Substring(1);
                dir = Path.GetDirectoryName(dir);
            }
            return "unknown Revit year";
        }

        private static bool IsLayoutClass(Type t)
        {
            return t.IsClass && !t.IsAbstract && typeof(IComponentConnector).IsAssignableFrom(t);
        }

        /// <summary>The layout address InitializeComponent() loads (its one string constant).</summary>
        private static string LayoutUri(MethodInfo init)
        {
            if (init == null) return null;
            try
            {
                byte[] il = init.GetMethodBody().GetILAsByteArray();
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] != 0x72) continue;                       // ldstr
                    int token = BitConverter.ToInt32(il, i + 1);
                    string s;
                    try { s = init.Module.ResolveString(token); } catch (Exception) { continue; }
                    if (s != null && s.IndexOf(";component/", StringComparison.OrdinalIgnoreCase) >= 0) return s;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static void Load(Type t, MethodInfo init)
        {
            if (init == null) throw new InvalidOperationException("the class has no InitializeComponent()");

            // the object with its base class constructed and nothing of its own run
            object o =
#if NETFRAMEWORK
                System.Runtime.Serialization.FormatterServices.GetUninitializedObject(t);
#else
                System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
#endif
            Type b = t.BaseType;
            while (b != null && b.Assembly == _addin) b = b.BaseType;
            ConstructorInfo ctor = b == null ? null : b.GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (ctor == null) throw new InvalidOperationException("no base class with a plain constructor under " + t.FullName);
            ctor.Invoke(o, null);

            init.Invoke(o, null);
            Layout(o);
        }

        private static void Layout(object o)
        {
            var window = o as Window;
            UIElement root = window != null ? window.Content as UIElement : o as UIElement;
            if (window != null && root == null) throw new InvalidOperationException("the window came up empty");
            if (root == null) return;                                   // a resource dictionary
            var size = new Size(1600, 1200);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }

        private static Result Judge(string name, Action action)
        {
            try
            {
                action();
                Report(Result.Ok, name, null);
                return Result.Ok;
            }
            catch (Exception ex)
            {
                var chain = new List<Exception>();
                for (Exception e = ex; e != null; e = e.InnerException) chain.Add(e);
                Exception last = chain[chain.Count - 1];

                string why = null;
                if (chain.Any(NeedsRevit)) why = "needs the Revit API";
                else if (ThrownByTheAddin(last)) why = "the dialog's own code ran while the layout was loading and failed without its constructor";

                var text = new StringBuilder();
                foreach (Exception e in chain)
                {
                    if (e is TargetInvocationException && e.InnerException != null) continue;
                    if (text.Length > 0) text.Append(" <- ");
                    text.Append(e.GetType().Name).Append(": ").Append(OneLine(e.Message));
                }
                string where = FirstFrames(last, 4);
                if (why != null)
                {
                    Report(Result.NotJudged, name, why + " - " + text + where);
                    return Result.NotJudged;
                }
                Report(Result.Failed, name, text + where);
                return Result.Failed;
            }
        }

        private static bool NeedsRevit(Exception e)
        {
            if (!(e is FileNotFoundException || e is FileLoadException || e is TypeLoadException || e is BadImageFormatException)) return false;
            string m = e.Message ?? "";
            var fnf = e as FileNotFoundException;
            if (fnf != null && fnf.FileName != null) m += " " + fnf.FileName;
            return m.IndexOf("RevitAPI", StringComparison.OrdinalIgnoreCase) >= 0
                || m.IndexOf("AdWindows", StringComparison.OrdinalIgnoreCase) >= 0
                || m.IndexOf("UIFramework", StringComparison.OrdinalIgnoreCase) >= 0
                || m.IndexOf("Autodesk.", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool ThrownByTheAddin(Exception e)
        {
            try
            {
                StackFrame frame = new StackTrace(e, false).GetFrame(0);
                MethodBase m = frame == null ? null : frame.GetMethod();
                return m != null && m.DeclaringType != null && m.DeclaringType.Assembly == _addin;
            }
            catch (Exception) { return false; }
        }

        private static string FirstFrames(Exception e, int count)
        {
            if (string.IsNullOrEmpty(e.StackTrace)) return "";
            string[] lines = e.StackTrace.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return " | " + string.Join(" | ", lines.Take(count).Select(l => l.Trim()));
        }

        private static string OneLine(string s)
        {
            return (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private static void Report(Result r, string name, string detail)
        {
            string tag = r == Result.Ok ? "ok        " : r == Result.NotJudged ? "not judged" : "FAILED    ";
            Console.WriteLine("  " + tag + "  " + name + (detail == null ? "" : "  -  " + detail));
            if (r == Result.Failed && _onBuildServer)
            {
                string d = detail ?? "";
                if (d.Length > 900) d = d.Substring(0, 900) + " ...";
                Console.WriteLine("::error title=Dialog does not load: " + name + "::" + d);
            }
        }
    }
}
