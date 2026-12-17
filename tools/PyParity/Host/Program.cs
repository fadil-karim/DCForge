using System;
using System.Collections.Generic;
using System.IO;
using IronPython.Hosting;
using Microsoft.Scripting.Hosting;

namespace DCAccelerate.PyParity
{
    /// <summary>
    /// Runs a script under IronPython 2.7.12 on the runtime this program was
    /// built for: Host &lt;script.py&gt; [arguments...]. sys.argv is the script
    /// and its arguments, as with ipy.exe; the standard library (the Lib
    /// folder beside this program) is on sys.path.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.Error.WriteLine("usage: PyParityHost <script.py> [arguments...]");
                return 2;
            }
            string script = Path.GetFullPath(args[0]);
            var argv = new List<string>();
            argv.Add(script);
            for (int i = 1; i < args.Length; i++) argv.Add(args[i]);

            var options = new Dictionary<string, object>();
            options["Arguments"] = argv.ToArray();
            var engine = Python.CreateEngine(options);
            var paths = engine.GetSearchPaths();
            paths.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Lib"));
            paths.Add(Path.GetDirectoryName(script));
            engine.SetSearchPaths(paths);
            try
            {
                engine.CreateScriptSourceFromFile(script).Execute(engine.CreateScope());
                return 0;
            }
            catch (IronPython.Runtime.Exceptions.SystemExitException ex)
            {
                object other;
                return ex.GetExitCode(out other);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(engine.GetService<ExceptionOperations>().FormatException(ex));
                return 1;
            }
        }
    }
}
