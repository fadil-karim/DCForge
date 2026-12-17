using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// The pyMEP_Network parameter - every pipe, fitting and node a network
    /// owns carries its network name as a real Revit instance parameter.
    /// (Port of lib/pymep_net_param.py.)
    ///
    /// EnsureNetworkParam binds a shared TEXT parameter (fixed GUID, so every
    /// project shares the same definition) to pipes, pipe fittings /
    /// accessories and the usual node categories, under Identity Data.
    /// StampNetwork writes a network name onto elements; WithConnectedFittings
    /// widens a stamp to the fittings Revit inserted by itself (couplings,
    /// reducers) by walking the pipes' connectors; CollectByNetwork reads the
    /// whole model back as {network: [elements]} - how the dashboard maps
    /// networks and how manually drawn pipework joins or leaves one (just edit
    /// the value in the Properties palette).
    ///
    /// Everything is best-effort: an unbound parameter simply makes stamping a
    /// no-op, it never fails a modelling run.
    ///
    /// This half holds the names (data - they never change) and the temp
    /// file; the Revit half lives in src/DCAccelerate/Lib/NetParam.Revit.cs.
    /// </summary>
    public static partial class NetParam
    {
        public const string PARAM_NAME = "pyMEP_Network";
        // Fixed forever - the shared-parameter GUID every project binds.
        public const string PARAM_GUID = "b7e6f3a1-52c4-4d9e-8a37-2f1c0d9e6b58";

        // BuiltInCategory names the parameter is bound to
        public static readonly List<string> CATS = new List<string>
        {
            "OST_PipeCurves", "OST_PipeFitting", "OST_PipeAccessory",
            "OST_GenericModel", "OST_PlumbingFixtures",
            "OST_MechanicalEquipment",
        };

        private const string TempNameChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_";
        private static readonly Random TempNames = new Random();

        /// <summary>
        /// tempfile.mkstemp(suffix, prefix) followed by os.close(fd): a new,
        /// EMPTY file in the temp folder, named prefix + six random characters
        /// + suffix. Returns its path.
        /// </summary>
        public static string MkSTemp(string suffix, string prefix)
        {
            string dir = Path.GetTempPath();
            for (int attempt = 0; attempt < 10000; attempt++)
            {
                var name = new StringBuilder(prefix);
                lock (TempNames)
                {
                    for (int i = 0; i < 6; i++) name.Append(TempNameChars[TempNames.Next(TempNameChars.Length)]);
                }
                string path = Path.Combine(dir, name.Append(suffix).ToString());
                try
                {
                    using (new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)) { }
                    return path;
                }
                catch (IOException)
                {
                    if (File.Exists(path)) continue;    // that name is taken: try another
                    throw;
                }
            }
            throw new IOException("No usable temporary file name found");
        }
    }
}
