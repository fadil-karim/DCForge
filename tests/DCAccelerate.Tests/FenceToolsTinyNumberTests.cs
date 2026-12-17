using System.Collections.Generic;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// The Fencing tools' {:g} / {:+g} texts of very small and very large
    /// numbers (spacing, rotation), left out of the golden cases while the
    /// number helpers still differed from IronPython. Expected texts: the
    /// scripts' own format statements run under IronPython 2.7.12.
    /// </summary>
    public class FenceToolsTinyNumberTests
    {
        private static readonly double[] Vals =
            { 1e-07, -2.5e-06, 5e-05, 1e-05, 0.0001, 1.5e-05, -1e-10, 123456789.0, 1e16, 0.0 };

        // on_config_pick, for (spacing, rotation) over Vals x Vals
        private static readonly string[] Summary =
        {
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n-0.000003 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n0.00005 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n0.00001 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n0.0001 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n0.000015 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n-0 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n1.23457e+08 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n1e+16 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation -0.000003\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0.00005\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0.00001\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0.0001\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0.000015\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation -0\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +1.23457e+08\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +1e+16\u00b0",
            "post: P : 1  |  foundation: none\n0 mm spacing, endpoints ON, rotation +0\u00b0",
        };

        // the "Config ..." report line, for (spacing, rotation) over Vals x Vals
        private static readonly string[] ConfigLine =
        {
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0.000003 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00005 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.00001 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.0001 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0.000015 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **-0 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1.23457e+08 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **1e+16 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **-0.000003 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0.00005 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0.00001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0.0001 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0.000015 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **-0 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+1.23457e+08 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+1e+16 deg**.",
            "Config **C**: post **P : 1**, foundation **none**, spacing **0 mm**, justification **start**, endpoints **off**, rotation **+0 deg**.",
        };

        // _config_notes, for (recorded, current) spacing and rotation over Vals x Vals
        private static readonly string[][] Notes =
        {
            new string[0],
            new[] { "spacing 0 -> -0.000003 mm", "rotation +0 -> -0.000003 deg" },
            new[] { "spacing 0 -> 0.00005 mm", "rotation +0 -> +0.00005 deg" },
            new[] { "spacing 0 -> 0.00001 mm", "rotation +0 -> +0.00001 deg" },
            new[] { "spacing 0 -> 0.0001 mm", "rotation +0 -> +0.0001 deg" },
            new[] { "spacing 0 -> 0.000015 mm", "rotation +0 -> +0.000015 deg" },
            new string[0],
            new[] { "spacing 0 -> 1.23457e+08 mm", "rotation +0 -> +1.23457e+08 deg" },
            new[] { "spacing 0 -> 1e+16 mm", "rotation +0 -> +1e+16 deg" },
            new string[0],
            new[] { "spacing -0.000003 -> 0 mm", "rotation -0.000003 -> +0 deg" },
            new string[0],
            new[] { "spacing -0.000003 -> 0.00005 mm", "rotation -0.000003 -> +0.00005 deg" },
            new[] { "spacing -0.000003 -> 0.00001 mm", "rotation -0.000003 -> +0.00001 deg" },
            new[] { "spacing -0.000003 -> 0.0001 mm", "rotation -0.000003 -> +0.0001 deg" },
            new[] { "spacing -0.000003 -> 0.000015 mm", "rotation -0.000003 -> +0.000015 deg" },
            new[] { "spacing -0.000003 -> -0 mm", "rotation -0.000003 -> -0 deg" },
            new[] { "spacing -0.000003 -> 1.23457e+08 mm", "rotation -0.000003 -> +1.23457e+08 deg" },
            new[] { "spacing -0.000003 -> 1e+16 mm", "rotation -0.000003 -> +1e+16 deg" },
            new[] { "spacing -0.000003 -> 0 mm", "rotation -0.000003 -> +0 deg" },
            new[] { "spacing 0.00005 -> 0 mm", "rotation +0.00005 -> +0 deg" },
            new[] { "spacing 0.00005 -> -0.000003 mm", "rotation +0.00005 -> -0.000003 deg" },
            new string[0],
            new[] { "spacing 0.00005 -> 0.00001 mm", "rotation +0.00005 -> +0.00001 deg" },
            new[] { "spacing 0.00005 -> 0.0001 mm", "rotation +0.00005 -> +0.0001 deg" },
            new[] { "spacing 0.00005 -> 0.000015 mm", "rotation +0.00005 -> +0.000015 deg" },
            new[] { "spacing 0.00005 -> -0 mm", "rotation +0.00005 -> -0 deg" },
            new[] { "spacing 0.00005 -> 1.23457e+08 mm", "rotation +0.00005 -> +1.23457e+08 deg" },
            new[] { "spacing 0.00005 -> 1e+16 mm", "rotation +0.00005 -> +1e+16 deg" },
            new[] { "spacing 0.00005 -> 0 mm", "rotation +0.00005 -> +0 deg" },
            new[] { "spacing 0.00001 -> 0 mm", "rotation +0.00001 -> +0 deg" },
            new[] { "spacing 0.00001 -> -0.000003 mm", "rotation +0.00001 -> -0.000003 deg" },
            new[] { "spacing 0.00001 -> 0.00005 mm", "rotation +0.00001 -> +0.00005 deg" },
            new string[0],
            new[] { "spacing 0.00001 -> 0.0001 mm", "rotation +0.00001 -> +0.0001 deg" },
            new[] { "spacing 0.00001 -> 0.000015 mm", "rotation +0.00001 -> +0.000015 deg" },
            new[] { "spacing 0.00001 -> -0 mm", "rotation +0.00001 -> -0 deg" },
            new[] { "spacing 0.00001 -> 1.23457e+08 mm", "rotation +0.00001 -> +1.23457e+08 deg" },
            new[] { "spacing 0.00001 -> 1e+16 mm", "rotation +0.00001 -> +1e+16 deg" },
            new[] { "spacing 0.00001 -> 0 mm", "rotation +0.00001 -> +0 deg" },
            new[] { "spacing 0.0001 -> 0 mm", "rotation +0.0001 -> +0 deg" },
            new[] { "spacing 0.0001 -> -0.000003 mm", "rotation +0.0001 -> -0.000003 deg" },
            new[] { "spacing 0.0001 -> 0.00005 mm", "rotation +0.0001 -> +0.00005 deg" },
            new[] { "spacing 0.0001 -> 0.00001 mm", "rotation +0.0001 -> +0.00001 deg" },
            new string[0],
            new[] { "spacing 0.0001 -> 0.000015 mm", "rotation +0.0001 -> +0.000015 deg" },
            new[] { "spacing 0.0001 -> -0 mm", "rotation +0.0001 -> -0 deg" },
            new[] { "spacing 0.0001 -> 1.23457e+08 mm", "rotation +0.0001 -> +1.23457e+08 deg" },
            new[] { "spacing 0.0001 -> 1e+16 mm", "rotation +0.0001 -> +1e+16 deg" },
            new[] { "spacing 0.0001 -> 0 mm", "rotation +0.0001 -> +0 deg" },
            new[] { "spacing 0.000015 -> 0 mm", "rotation +0.000015 -> +0 deg" },
            new[] { "spacing 0.000015 -> -0.000003 mm", "rotation +0.000015 -> -0.000003 deg" },
            new[] { "spacing 0.000015 -> 0.00005 mm", "rotation +0.000015 -> +0.00005 deg" },
            new[] { "spacing 0.000015 -> 0.00001 mm", "rotation +0.000015 -> +0.00001 deg" },
            new[] { "spacing 0.000015 -> 0.0001 mm", "rotation +0.000015 -> +0.0001 deg" },
            new string[0],
            new[] { "spacing 0.000015 -> -0 mm", "rotation +0.000015 -> -0 deg" },
            new[] { "spacing 0.000015 -> 1.23457e+08 mm", "rotation +0.000015 -> +1.23457e+08 deg" },
            new[] { "spacing 0.000015 -> 1e+16 mm", "rotation +0.000015 -> +1e+16 deg" },
            new[] { "spacing 0.000015 -> 0 mm", "rotation +0.000015 -> +0 deg" },
            new string[0],
            new[] { "spacing -0 -> -0.000003 mm", "rotation -0 -> -0.000003 deg" },
            new[] { "spacing -0 -> 0.00005 mm", "rotation -0 -> +0.00005 deg" },
            new[] { "spacing -0 -> 0.00001 mm", "rotation -0 -> +0.00001 deg" },
            new[] { "spacing -0 -> 0.0001 mm", "rotation -0 -> +0.0001 deg" },
            new[] { "spacing -0 -> 0.000015 mm", "rotation -0 -> +0.000015 deg" },
            new string[0],
            new[] { "spacing -0 -> 1.23457e+08 mm", "rotation -0 -> +1.23457e+08 deg" },
            new[] { "spacing -0 -> 1e+16 mm", "rotation -0 -> +1e+16 deg" },
            new string[0],
            new[] { "spacing 1.23457e+08 -> 0 mm", "rotation +1.23457e+08 -> +0 deg" },
            new[] { "spacing 1.23457e+08 -> -0.000003 mm", "rotation +1.23457e+08 -> -0.000003 deg" },
            new[] { "spacing 1.23457e+08 -> 0.00005 mm", "rotation +1.23457e+08 -> +0.00005 deg" },
            new[] { "spacing 1.23457e+08 -> 0.00001 mm", "rotation +1.23457e+08 -> +0.00001 deg" },
            new[] { "spacing 1.23457e+08 -> 0.0001 mm", "rotation +1.23457e+08 -> +0.0001 deg" },
            new[] { "spacing 1.23457e+08 -> 0.000015 mm", "rotation +1.23457e+08 -> +0.000015 deg" },
            new[] { "spacing 1.23457e+08 -> -0 mm", "rotation +1.23457e+08 -> -0 deg" },
            new string[0],
            new[] { "spacing 1.23457e+08 -> 1e+16 mm", "rotation +1.23457e+08 -> +1e+16 deg" },
            new[] { "spacing 1.23457e+08 -> 0 mm", "rotation +1.23457e+08 -> +0 deg" },
            new[] { "spacing 1e+16 -> 0 mm", "rotation +1e+16 -> +0 deg" },
            new[] { "spacing 1e+16 -> -0.000003 mm", "rotation +1e+16 -> -0.000003 deg" },
            new[] { "spacing 1e+16 -> 0.00005 mm", "rotation +1e+16 -> +0.00005 deg" },
            new[] { "spacing 1e+16 -> 0.00001 mm", "rotation +1e+16 -> +0.00001 deg" },
            new[] { "spacing 1e+16 -> 0.0001 mm", "rotation +1e+16 -> +0.0001 deg" },
            new[] { "spacing 1e+16 -> 0.000015 mm", "rotation +1e+16 -> +0.000015 deg" },
            new[] { "spacing 1e+16 -> -0 mm", "rotation +1e+16 -> -0 deg" },
            new[] { "spacing 1e+16 -> 1.23457e+08 mm", "rotation +1e+16 -> +1.23457e+08 deg" },
            new string[0],
            new[] { "spacing 1e+16 -> 0 mm", "rotation +1e+16 -> +0 deg" },
            new string[0],
            new[] { "spacing 0 -> -0.000003 mm", "rotation +0 -> -0.000003 deg" },
            new[] { "spacing 0 -> 0.00005 mm", "rotation +0 -> +0.00005 deg" },
            new[] { "spacing 0 -> 0.00001 mm", "rotation +0 -> +0.00001 deg" },
            new[] { "spacing 0 -> 0.0001 mm", "rotation +0 -> +0.0001 deg" },
            new[] { "spacing 0 -> 0.000015 mm", "rotation +0 -> +0.000015 deg" },
            new string[0],
            new[] { "spacing 0 -> 1.23457e+08 mm", "rotation +0 -> +1.23457e+08 deg" },
            new[] { "spacing 0 -> 1e+16 mm", "rotation +0 -> +1e+16 deg" },
            new string[0],
        };

        // Fence Network's mapping preview line, for spacing over Vals
        private static readonly string[] Preview =
        {
            "'Fence A' x2 -> C (0 mm spacing, prio 1, end fnd: F)",
            "'Fence A' x2 -> C (-0.000003 mm spacing, prio 1, end fnd: F)",
            "'Fence A' x2 -> C (0.00005 mm spacing, prio 1, end fnd: F)",
            "'Fence A' x2 -> C (0.00001 mm spacing, prio 1, end fnd: F)",
            "'Fence A' x2 -> C (0.0001 mm spacing, prio 1, end fnd: F)",
            "'Fence A' x2 -> C (0.000015 mm spacing, prio 1, end fnd: F)",
            "'Fence A' x2 -> C (-0 mm spacing, prio 1, end fnd: F)",
            "'Fence A' x2 -> C (1.23457e+08 mm spacing, prio 1, end fnd: F)",
            "'Fence A' x2 -> C (1e+16 mm spacing, prio 1, end fnd: F)",
            "'Fence A' x2 -> C (0 mm spacing, prio 1, end fnd: F)",
        };

        private static JObj Cfg(double spacing, double rotation)
        {
            var cfg = new JObj(Fence.DEFAULT_CONFIG);
            cfg["post"] = "P : 1";
            cfg["foundation"] = "";
            cfg["spacing_mm"] = spacing;
            cfg["endpoints"] = true;
            cfg["rotation_deg"] = rotation;
            cfg["panel"] = "";
            cfg["same_end_posts"] = true;
            cfg["same_end_foundations"] = true;
            cfg["end_post"] = "";
            cfg["end_foundation"] = "";
            return cfg;
        }

        [Fact]
        public void PlaceNewFenceSummaryAndConfigLine()
        {
            int k = 0;
            foreach (double sp in Vals)
            {
                foreach (double rot in Vals)
                {
                    Assert.Equal(Summary[k], PlaceNewFenceLogic.ConfigSummary(Cfg(sp, rot)));
                    var opt = new JObj
                    {
                        ["config"] = "C", ["post"] = "P : 1", ["foundation"] = "", ["spacing_mm"] = sp,
                        ["justify"] = "start", ["endpoints"] = false, ["rotation_deg"] = rot,
                        ["same_end_posts"] = true, ["same_end_foundations"] = true, ["end_post"] = "",
                        ["end_foundation"] = "",
                    };
                    Assert.Equal(ConfigLine[k], PlaceNewFenceLogic.ConfigLine(opt));
                    k++;
                }
            }
        }

        [Fact]
        public void UpdateFenceConfigNotes()
        {
            int k = 0;
            foreach (double a in Vals)
            {
                foreach (double b in Vals)
                {
                    var rec = new JObj
                    {
                        ["spacing_mm"] = a, ["rotation_deg"] = a, ["endpoints"] = true, ["post"] = "P",
                        ["foundation"] = "", ["panel"] = "", ["mark"] = false, ["mark_prefix"] = "",
                    };
                    var eff = new JObj
                    {
                        ["spacing_mm"] = b, ["rotation_deg"] = b, ["endpoints"] = true, ["post"] = "P",
                        ["foundation"] = "", ["panel"] = "", ["same_ends"] = true, ["same_end_posts"] = true,
                        ["same_end_foundations"] = true, ["end_post"] = "", ["end_foundation"] = "",
                    };
                    Assert.Equal(Notes[k], UpdateFenceLogic.ConfigNotes(rec, eff, false, ""));
                    k++;
                }
            }
        }

        [Fact]
        public void FenceNetworkPreview()
        {
            for (int k = 0; k < Vals.Length; k++)
            {
                var cfgs = new JObj
                {
                    ["C"] = new JObj
                    {
                        ["spacing_mm"] = Vals[k], ["priority"] = 1L, ["post"] = "", ["foundation"] = "F",
                        ["same_ends"] = true, ["same_end_posts"] = true, ["same_end_foundations"] = true,
                        ["end_post"] = "", ["end_foundation"] = "", ["line_style"] = "Fence A",
                    },
                };
                var styles = new Dictionary<string, int> { { "Fence A", 2 } };
                var bound = new Dictionary<string, string> { { "Fence A", "C" } };
                Assert.Equal(new[] { Preview[k] }, FenceNetworkLogic.PreviewLines(styles, bound, cfgs));
            }
        }
    }
}
