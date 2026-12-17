using System.Collections.Generic;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// sys._pymep_pipeline: where Sheets Full Pipeline leaves the options of
    /// the step it is about to run, and where that step writes its summary
    /// back.
    ///
    /// pyMEP keeps the dictionary on the sys module because it has to outlive
    /// the module purge every button does; here a static field does the same
    /// job. The keys are pyMEP's: "plans", "sections", "sheet" and "dims" hold
    /// a step's options (only the running step's key is present), and
    /// "out_plans", "out_sections", "out_sheet" and "out_dims" hold what the
    /// step reports back. A step that finds its key runs headless: no dialog,
    /// options from the dictionary.
    /// </summary>
    public static class PipelineHandoff
    {
        /// <summary>
        /// The hand-off dictionary, null until the pipeline first runs
        /// (getattr(sys, "_pymep_pipeline", None)).
        /// </summary>
        public static Dictionary<string, object> Pipe;

        /// <summary>getattr(sys, "_pymep_pipeline", None) or {} - never null, never stored.</summary>
        public static Dictionary<string, object> PipeOrEmpty
        {
            get { return Pipe ?? new Dictionary<string, object>(); }
        }
    }
}
