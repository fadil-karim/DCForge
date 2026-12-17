using System;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Export Manholes - the one piece of the button script that is pure
    /// and not in lib/pymep_manhole_export.py: the folder the save dialog
    /// opens in (port of the os.path.dirname call in
    /// 10_ManholePlan.panel/ExportManholes.pushbutton/script.py).
    /// </summary>
    public static class ExportManholesLogic
    {
        /// <summary>
        /// os.path.dirname(p) the way Python 2.7's ntpath works it out on
        /// Windows: everything before the last slash or backslash, a drive
        /// or \\server\share prefix kept, nothing normalised - so a cloud
        /// model path such as "Autodesk Docs://Project/Model.rvt" comes back
        /// as "Autodesk Docs://Project" (Path.GetDirectoryName would rewrite
        /// or reject it).
        /// </summary>
        public static string DirName(string p)
        {
            return Split(p).Head;
        }

        /// <summary>ntpath.splitdrive(p): ("C:", rest), ("\\server\share", rest) or ("", p).</summary>
        private static (string Drive, string Remainder) SplitDrive(string p)
        {
            if (p.Length > 1)
            {
                string normp = p.Replace('/', '\\');
                if (normp.StartsWith("\\\\", StringComparison.Ordinal) && !(normp.Length > 2 && normp[2] == '\\'))
                {
                    // a UNC path: \\machine\mountpoint\directory\etc\...
                    int index = normp.IndexOf('\\', 2);
                    if (index == -1) return ("", p);
                    int index2 = normp.IndexOf('\\', index + 1);
                    // a UNC path can't have two slashes in a row (after the initial two)
                    if (index2 == index + 1) return ("", p);
                    if (index2 == -1) index2 = p.Length;
                    return (p.Substring(0, index2), p.Substring(index2));
                }
                if (normp[1] == ':') return (p.Substring(0, 2), p.Substring(2));
            }
            return ("", p);
        }

        /// <summary>ntpath.split(p): (head, tail) where tail is everything after the final slash.</summary>
        private static (string Head, string Tail) Split(string p)
        {
            (string Drive, string Remainder) dp = SplitDrive(p);
            string d = dp.Drive;
            p = dp.Remainder;
            // set i to index beyond p's last slash
            int i = p.Length;
            while (i > 0 && p[i - 1] != '/' && p[i - 1] != '\\') i--;
            string head = p.Substring(0, i), tail = p.Substring(i);    // now tail has no slashes
            // remove trailing slashes from head, unless it's all slashes
            string head2 = head;
            while (head2.Length > 0 && (head2[head2.Length - 1] == '/' || head2[head2.Length - 1] == '\\'))
                head2 = head2.Substring(0, head2.Length - 1);
            head = head2.Length > 0 ? head2 : head;
            return (d + head, tail);
        }
    }
}
