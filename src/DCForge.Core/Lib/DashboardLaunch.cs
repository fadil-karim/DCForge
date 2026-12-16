using System.IO;
using System.Text;
using DCForge.Core;

namespace DCForge.Lib
{
    /// <summary>
    /// Launch the Civil 3D LandXML Dashboard - plain, or preloaded with the
    /// project's stored data file (port of lib/pymep_dashboard_launch.py).
    ///
    /// Preloading works by writing a LAUNCH COPY of the viewer HTML with a
    /// one-line script injected into &lt;head&gt;:
    ///
    ///     window.__OL_PRELOAD__ = {"name": ..., "text": ...}
    ///
    /// The viewer's landing page checks for that global and feeds it through
    /// the exact same buildData path as a browsed/dropped file, so the
    /// dashboard opens straight into the 3D view. The copy lives in the
    /// project's export folder (dashboard_project.html) and is rewritten on
    /// every launch, so it always carries the CURRENT stored file.
    /// </summary>
    public static class DashboardLaunch
    {
        private static string ReadText(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            int skip = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            // decode("utf-8-sig", "replace")
            return new UTF8Encoding(false, false).GetString(raw, skip, raw.Length - skip);
        }

        /// <summary>Write the launch copy and return its path.</summary>
        public static string WritePreloadHtml(string viewerPath, string dataPath, string outDir,
                                              string outName = "dashboard_project.html")
        {
            string html = ReadText(viewerPath);
            string text = ReadText(dataPath);
            string tag = "<script>window.__OL_PRELOAD__ = {\"name\": " + Json.Dumps(Path.GetFileName(dataPath))
                       + ", \"text\": " + Json.Dumps(text) + "};</script>";
            int at = html.IndexOf("</head>", System.StringComparison.Ordinal);
            if (at >= 0)
                html = html.Substring(0, at) + tag + html.Substring(at);
            else
                html = tag + html;
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
            string outPath = Path.Combine(outDir, outName);
            File.WriteAllBytes(outPath, new UTF8Encoding(false).GetBytes(html));
            return outPath;
        }

        /// <summary>Open <paramref name="path"/> in the default browser.</summary>
        public static void LaunchHtml(string path)
        {
            if (!Shell.Open(path))
                Shell.Open("file:///" + path.Replace(Path.DirectorySeparatorChar, '/'));
        }
    }
}
