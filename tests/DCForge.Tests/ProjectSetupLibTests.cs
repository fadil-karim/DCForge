using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DCForge.Core;
using DCForge.Lib;
using Xunit;

namespace DCForge.Tests
{
    /// <summary>
    /// The pure half of the Project Setup engine (ProjectSetup.pushbutton/
    /// setup_lib.py has no Python tests). Differential checks: every case
    /// below was run through the original setup_lib functions under
    /// IronPython 2.7 and its result recorded in GOLDEN; the port must give
    /// the same values, the same errors and the same messages.
    /// </summary>
    public class ProjectSetupLibTests : IDisposable
    {
        private readonly string tmp;

        public ProjectSetupLibTests()
        {
            tmp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dcf_ps_" + Path.GetRandomFileName())).FullName;
        }

        public void Dispose()
        {
            try { Directory.Delete(tmp, true); } catch (Exception) { }
        }

        // Generated from the IronPython run (classify_layer, layer_color,
        // read_model_export, config_from_layers, config_from_model_export,
        // load_config); results compared as sorted-key JSON.
        private const string GOLDEN =
            "[{\"in\": \"\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": null, \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary" +
            "\"}}, {\"in\": \"FW - Foul Water\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"SW Storm\", \"k\": \"classify\"" +
            ", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"SVP stack\", \"k\": \"classify\", \"out\": {\"ok\": \"Vent\"}}, {\"in\": \"Vent pipe\"," +
            " \"k\": \"classify\", \"out\": {\"ok\": \"Vent\"}}, {\"in\": \"CHW flow\", \"k\": \"classify\", \"out\": {\"ok\": \"SupplyHydronic\"}}" +
            ", {\"in\": \"CHWR\", \"k\": \"classify\", \"out\": {\"ok\": \"ReturnHydronic\"}}, {\"in\": \"LTHW return\", \"k\": \"classify\", \"ou" +
            "t\": {\"ok\": \"ReturnHydronic\"}}, {\"in\": \"LTHW\", \"k\": \"classify\", \"out\": {\"ok\": \"SupplyHydronic\"}}, {\"in\": \"HTG R" +
            "\", \"k\": \"classify\", \"out\": {\"ok\": \"SupplyHydronic\"}}, {\"in\": \"HTGR\", \"k\": \"classify\", \"out\": {\"ok\": \"ReturnHyd" +
            "ronic\"}}, {\"in\": \"Heating\", \"k\": \"classify\", \"out\": {\"ok\": \"SupplyHydronic\"}}, {\"in\": \"Sprinkler main\", \"k\": \"" +
            "classify\", \"out\": {\"ok\": \"FireProtectWet\"}}, {\"in\": \"FIRE main\", \"k\": \"classify\", \"out\": {\"ok\": \"FireProtectWe" +
            "t\"}}, {\"in\": \"Wet riser\", \"k\": \"classify\", \"out\": {\"ok\": \"FireProtectWet\"}}, {\"in\": \"Dry Riser\", \"k\": \"classif" +
            "y\", \"out\": {\"ok\": \"FireProtectDry\"}}, {\"in\": \"DHW\", \"k\": \"classify\", \"out\": {\"ok\": \"DomesticHotWater\"}}, {\"in\"" +
            ": \"HWS\", \"k\": \"classify\", \"out\": {\"ok\": \"DomesticHotWater\"}}, {\"in\": \"Hot water\", \"k\": \"classify\", \"out\": {\"ok" +
            "\": \"DomesticHotWater\"}}, {\"in\": \"DCW\", \"k\": \"classify\", \"out\": {\"ok\": \"DomesticColdWater\"}}, {\"in\": \"BCW\", \"k\"" +
            ": \"classify\", \"out\": {\"ok\": \"DomesticColdWater\"}}, {\"in\": \"Cold Water\", \"k\": \"classify\", \"out\": {\"ok\": \"Domest" +
            "icColdWater\"}}, {\"in\": \"water main\", \"k\": \"classify\", \"out\": {\"ok\": \"DomesticColdWater\"}}, {\"in\": \"Potable\", \"" +
            "k\": \"classify\", \"out\": {\"ok\": \"DomesticColdWater\"}}, {\"in\": \"Gas\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}" +
            ", {\"in\": \"Electric\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"MTHW\", \"k\": \"classify\", \"out\": {\"ok\"" +
            ": \"SupplyHydronic\"}}, {\"in\": \"hthw r\", \"k\": \"classify\", \"out\": {\"ok\": \"SupplyHydronic\"}}, {\"in\": \"swr\", \"k\": \"" +
            "classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"drainage\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": " +
            "\"CND\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"condensate\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanit" +
            "ary\"}}, {\"in\": \"soil\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"RWD\", \"k\": \"classify\", \"out\": {\"ok" +
            "\": \"Sanitary\"}}, {\"in\": \"rainwater\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"san\", \"k\": \"classify" +
            "\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"Fw\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"\\u00e9t\\u00e9" +
            " SW\", \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": \"Hydronic Return\", \"k\": \"classify\", \"out\": {\"ok\": \"R" +
            "eturnHydronic\"}}, {\"in\": \"Supply hydronic\", \"k\": \"classify\", \"out\": {\"ok\": \"SupplyHydronic\"}}, {\"in\": 5, \"k\": " +
            "\"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": 1.5, \"k\": \"classify\", \"out\": {\"ok\": \"Sanitary\"}}, {\"in\": [\"\", n" +
            "ull], \"k\": \"color\", \"out\": {\"ok\": [218, 98, 98]}}, {\"in\": [\"FW\", null], \"k\": \"color\", \"out\": {\"ok\": [144, 218," +
            " 98]}}, {\"in\": [\"SW - Storm\", null], \"k\": \"color\", \"out\": {\"ok\": [102, 98, 218]}}, {\"in\": [\"A\", null], \"k\": \"c" +
            "olor\", \"out\": {\"ok\": [208, 218, 98]}}, {\"in\": [\"Layer 01\", null], \"k\": \"color\", \"out\": {\"ok\": [98, 218, 210]}}" +
            ", {\"in\": [\"\\u00e9t\\u00e9\", null], \"k\": \"color\", \"out\": {\"ok\": [98, 134, 218]}}, {\"in\": [\"\\ud83d\\ude00x\", null]" +
            ", \"k\": \"color\", \"out\": {\"ok\": [98, 120, 218]}}, {\"in\": [\"C-UTIL-WATR-1234567890-LONG-NAME-HERE\", null], \"k\": \"" +
            "color\", \"out\": {\"ok\": [218, 98, 148]}}, {\"in\": [\"0\", null], \"k\": \"color\", \"out\": {\"ok\": [218, 194, 98]}}, {\"in" +
            "\": [\"zz\", null], \"k\": \"color\", \"out\": {\"ok\": [218, 98, 210]}}, {\"in\": [\"Z\", null], \"k\": \"color\", \"out\": {\"ok\":" +
            " [158, 218, 98]}}, {\"in\": [\"FW\", {\"FW\": [1, 2, 3]}], \"k\": \"color\", \"out\": {\"ok\": [1, 2, 3]}}, {\"in\": [\"FW\", {\"" +
            "FW\": \"123\"}], \"k\": \"color\", \"out\": {\"ok\": [1, 2, 3]}}, {\"in\": [\"FW\", {\"FW\": \"abc\"}], \"k\": \"color\", \"out\": {\"ok" +
            "\": [144, 218, 98]}}, {\"in\": [\"FW\", {\"FW\": [1.9, \" 2 \", true]}], \"k\": \"color\", \"out\": {\"ok\": [1, 2, 1]}}, {\"in\"" +
            ": [\"FW\", {\"FW\": [null, 1, 2]}], \"k\": \"color\", \"out\": {\"ok\": [144, 218, 98]}}, {\"in\": [\"FW\", {\"FW\": [1, 2]}], \"" +
            "k\": \"color\", \"out\": {\"ok\": [144, 218, 98]}}, {\"in\": [\"FW\", {\"FW\": [1, 2, 3, 4]}], \"k\": \"color\", \"out\": {\"ok\": " +
            "[144, 218, 98]}}, {\"in\": [\"FW\", {\"FW\": null}], \"k\": \"color\", \"out\": {\"ok\": [144, 218, 98]}}, {\"in\": [\"FW\", {\"F" +
            "W\": {\"a\": 1, \"b\": 2, \"c\": 3}}], \"k\": \"color\", \"out\": {\"ok\": [144, 218, 98]}}, {\"in\": [\"FW\", {\"FW\": 5}], \"k\": \"" +
            "color\", \"out\": {\"exc\": \"TypeError\", \"msg\": \"object of type 'int' has no len()\"}}, {\"in\": [\"FW\", {}], \"k\": \"col" +
            "or\", \"out\": {\"ok\": [144, 218, 98]}}, {\"in\": [\"FW\", {\"SW\": [9, 9, 9]}], \"k\": \"color\", \"out\": {\"ok\": [144, 218, " +
            "98]}}, {\"in\": [\"FW\", {\"FW\": [300, -4, 2.5]}], \"k\": \"color\", \"out\": {\"ok\": [300, -4, 2]}}, {\"in\": [\"FW\", {\"FW\":" +
            " [\"1.5\", 2, 3]}], \"k\": \"color\", \"out\": {\"ok\": [144, 218, 98]}}, {\"in\": [\"{\\\"kind\\\": \\\"model\\\", \\\"pipes\\\": [{\\\"" +
            "layer\\\": \\\"FW\\\"}, {\\\"layer\\\": \\\" sw \\\"}, {\\\"layer\\\": \\\"fw\\\"}, {\\\"layer\\\": \\\"\\\"}, {\\\"layer\\\": null}, {}, \\\"x\\\"," +
            " 5, {\\\"layer\\\": 12}, {\\\"layer\\\": \\\"Alpha\\\"}, {\\\"layer\\\": \\\"beta\\\"}, {\\\"layer\\\": \\\"Beta\\\"}], \\\"workset_map\\\": {" +
            "\\\"FW\\\": \\\"MEP - Drainage\\\", \\\"SW\\\": \\\"mep - drainage\\\", \\\"X\\\": \\\" Zed \\\", \\\"Y\\\": \\\"\\\", \\\"Z\\\": null, \\\"Q\\\": \\\"a" +
            "lpha\\\"}, \\\"layer_colors\\\": {\\\"FW\\\": [1, 2, 3]}}\", false, null], \"k\": \"export\", \"out\": {\"ok\": [[\"12\", \"Alpha\", " +
            "\"beta\", \"FW\", \"sw\"], [\"alpha\", \"MEP - Drainage\", \"Zed\"], {\"FW\": [1, 2, 3]}]}}, {\"in\": [\"{\\\"pipes\\\": [{\\\"layer\\" +
            "\": \\\"FW\\\"}], \\\"workset_map\\\": {}}\", true, null], \"k\": \"export\", \"out\": {\"ok\": [[\"FW\"], [], {}]}}, {\"in\": [\"{\\\"" +
            "pipes\\\": [{\\\"layer\\\": \\\"FW\\\"}]}\", false, {\"A\": \"From Settings\", \"B\": \"another\"}], \"k\": \"export\", \"out\": {\"ok\":" +
            " [[\"FW\"], [\"another\", \"From Settings\"], {}]}}, {\"in\": [\"{\\\"pipes\\\": [{\\\"layer\\\": \\\"FW\\\"}], \\\"workset_map\\\": {\\" +
            "\"A\\\": \\\"Own\\\"}}\", false, {\"A\": \"From Settings\"}], \"k\": \"export\", \"out\": {\"ok\": [[\"FW\"], [\"Own\"], {}]}}, {\"in\":" +
            " [\"{\\\"pipes\\\": [{\\\"layer\\\": \\\"FW\\\"}], \\\"workset_map\\\": []}\", false, {\"A\": \"S\"}], \"k\": \"export\", \"out\": {\"ok\": " +
            "[[\"FW\"], [\"S\"], {}]}}, {\"in\": [\"{\\\"pipes\\\": [{\\\"layer\\\": \\\"FW\\\"}], \\\"layer_colors\\\": [1, 2]}\", false, {}], \"k\"" +
            ": \"export\", \"out\": {\"ok\": [[\"FW\"], [], {}]}}, {\"in\": [\"{\\\"pipes\\\": []}\", false, null], \"k\": \"export\", \"out\": {" +
            "\"exc\": \"ValueError\", \"msg\": \"The export has no pipe layers to build piping systems from.\"}}, {\"in\": [\"{\\\"pipes" +
            "\\\": [{\\\"layer\\\": \\\"  \\\"}]}\", false, null], \"k\": \"export\", \"out\": {\"exc\": \"ValueError\", \"msg\": \"The export has " +
            "no pipe layers to build piping systems from.\"}}, {\"in\": [\"{\\\"kind\\\": \\\"landxml\\\"}\", false, null], \"k\": \"export" +
            "\", \"out\": {\"exc\": \"ValueError\", \"msg\": \"This is not a dashboard model/pipes export - it has no 'pipes' list (k" +
            "ind='landxml').\"}}, {\"in\": [\"{\\\"kind\\\": null, \\\"pipes\\\": {}}\", false, null], \"k\": \"export\", \"out\": {\"exc\": \"Va" +
            "lueError\", \"msg\": \"This is not a dashboard model/pipes export - it has no 'pipes' list (kind='None').\"}}, {\"in" +
            "\": [\"[1, 2]\", false, null], \"k\": \"export\", \"out\": {\"exc\": \"ValueError\", \"msg\": \"This is not a dashboard model/" +
            "pipes export - it has no 'pipes' list (kind='?').\"}}, {\"in\": [\"\\\"pipes\\\"\", false, null], \"k\": \"export\", \"out\":" +
            " {\"exc\": \"ValueError\", \"msg\": \"This is not a dashboard model/pipes export - it has no 'pipes' list (kind='?')." +
            "\"}}, {\"in\": [\"{\\\"pipes\\\": [{\\\"layer\\\": \\\"\\u00e9t\\u00e9\\\"}, {\\\"layer\\\": \\\"\\u00c9T\\u00c9\\\"}, {\\\"layer\\\": 1.5}, {" +
            "\\\"layer\\\": true}]}\", false, null], \"k\": \"export\", \"out\": {\"ok\": [[\"1.5\", \"True\", \"\\u00e9t\\u00e9\"], [], {}]}}, " +
            "{\"in\": \"{\\\"pipes\\\": [{\\\"layer\\\": \\\"A\\\\xffB\\\"}]}\", \"k\": \"export_raw\", \"out\": {\"ok\": [[\"A\\ufffdB\"], [], {}]}}, {" +
            "\"in\": \"{not json\", \"k\": \"export_prefix\", \"out\": {\"exc\": \"ValueError\", \"msg\": \"Could not read the export:\\n\"}}," +
            " {\"in\": [[[\"FW\", \"Sanitary\"], [\"SW\", \"Sanitary\"], [\"CHW\", \"SupplyHydronic\"]], [\"MEP - Drainage\", \"MEP - Heatin" +
            "g\"], {\"FW\": [10, 20, 30]}], \"k\": \"cfl\", \"out\": {\"ok\": {\"filters\": [{\"categories\": [\"OST_PipeCurves\", \"OST_Pipe" +
            "Fitting\", \"OST_PipeAccessory\", \"OST_FlexPipeCurves\", \"OST_PipeInsulations\", \"OST_PlumbingFixtures\", \"OST_Gener" +
            "icModel\"], \"name\": \"FW\", \"rules\": [{\"parameter\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"equals\", \"value\": \"F" +
            "W\"}]}, {\"categories\": [\"OST_PipeCurves\", \"OST_PipeFitting\", \"OST_PipeAccessory\", \"OST_FlexPipeCurves\", \"OST_Pi" +
            "peInsulations\", \"OST_PlumbingFixtures\", \"OST_GenericModel\"], \"name\": \"SW\", \"rules\": [{\"parameter\": \"RBS_PIPING" +
            "_SYSTEM_TYPE_PARAM\", \"rule\": \"equals\", \"value\": \"SW\"}]}, {\"categories\": [\"OST_PipeCurves\", \"OST_PipeFitting\", " +
            "\"OST_PipeAccessory\", \"OST_FlexPipeCurves\", \"OST_PipeInsulations\", \"OST_PlumbingFixtures\", \"OST_GenericModel\"]," +
            " \"name\": \"CHW\", \"rules\": [{\"parameter\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"equals\", \"value\": \"CHW\"}]}], " +
            "\"piping_systems\": [{\"classification\": \"Sanitary\", \"group\": \"Sanitary\", \"systems\": [{\"name\": \"FW\"}, {\"name\": \"S" +
            "W\"}]}, {\"classification\": \"SupplyHydronic\", \"group\": \"SupplyHydronic\", \"systems\": [{\"name\": \"CHW\"}]}], \"view_t" +
            "emplates\": [{\"base_view_type\": \"FloorPlan\", \"detail_level\": \"Coarse\", \"filters\": [{\"filter\": \"FW\", \"halftone\":" +
            " false, \"projection_line_color\": [10, 20, 30], \"solid_fill_color\": [10, 20, 30], \"visible\": true}, {\"filter\": " +
            "\"SW\", \"halftone\": false, \"projection_line_color\": [98, 218, 138], \"solid_fill_color\": [98, 218, 138], \"visible" +
            "\": true}, {\"filter\": \"CHW\", \"halftone\": false, \"projection_line_color\": [126, 218, 98], \"solid_fill_color\": [1" +
            "26, 218, 98], \"visible\": true}], \"name\": \"MEP - Drainage\", \"solo_workset\": \"MEP - Drainage\"}, {\"base_view_type" +
            "\": \"FloorPlan\", \"detail_level\": \"Coarse\", \"filters\": [{\"filter\": \"FW\", \"halftone\": false, \"projection_line_col" +
            "or\": [10, 20, 30], \"solid_fill_color\": [10, 20, 30], \"visible\": true}, {\"filter\": \"SW\", \"halftone\": false, \"pr" +
            "ojection_line_color\": [98, 218, 138], \"solid_fill_color\": [98, 218, 138], \"visible\": true}, {\"filter\": \"CHW\", " +
            "\"halftone\": false, \"projection_line_color\": [126, 218, 98], \"solid_fill_color\": [126, 218, 98], \"visible\": tru" +
            "e}], \"name\": \"MEP - Heating\", \"solo_workset\": \"MEP - Heating\"}, {\"all_worksets_visible\": true, \"base_view_type" +
            "\": \"FloorPlan\", \"detail_level\": \"Coarse\", \"filters\": [{\"filter\": \"FW\", \"halftone\": false, \"projection_line_col" +
            "or\": [10, 20, 30], \"solid_fill_color\": [10, 20, 30], \"visible\": true}, {\"filter\": \"SW\", \"halftone\": false, \"pr" +
            "ojection_line_color\": [98, 218, 138], \"solid_fill_color\": [98, 218, 138], \"visible\": true}, {\"filter\": \"CHW\", " +
            "\"halftone\": false, \"projection_line_color\": [126, 218, 98], \"solid_fill_color\": [126, 218, 98], \"visible\": tru" +
            "e}], \"name\": \"Civil 3D XML Import\"}], \"worksets\": [\"MEP - Drainage\", \"MEP - Heating\"]}}}, {\"in\": [[[\"A\", \"Vent" +
            "\"]], [], null], \"k\": \"cfl\", \"out\": {\"ok\": {\"filters\": [{\"categories\": [\"OST_PipeCurves\", \"OST_PipeFitting\", \"O" +
            "ST_PipeAccessory\", \"OST_FlexPipeCurves\", \"OST_PipeInsulations\", \"OST_PlumbingFixtures\", \"OST_GenericModel\"], \"" +
            "name\": \"A\", \"rules\": [{\"parameter\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"equals\", \"value\": \"A\"}]}], \"pipin" +
            "g_systems\": [{\"classification\": \"Vent\", \"group\": \"Vent\", \"systems\": [{\"name\": \"A\"}]}], \"view_templates\": [{\"al" +
            "l_worksets_visible\": true, \"base_view_type\": \"FloorPlan\", \"detail_level\": \"Coarse\", \"filters\": [{\"filter\": \"A\"" +
            ", \"halftone\": false, \"projection_line_color\": [208, 218, 98], \"solid_fill_color\": [208, 218, 98], \"visible\": t" +
            "rue}], \"name\": \"Civil 3D XML Import\"}], \"worksets\": []}}}, {\"in\": [[], [\"W\"], {}], \"k\": \"cfl\", \"out\": {\"ok\": {" +
            "\"filters\": [], \"piping_systems\": [], \"view_templates\": [{\"base_view_type\": \"FloorPlan\", \"detail_level\": \"Coars" +
            "e\", \"filters\": [], \"name\": \"W\", \"solo_workset\": \"W\"}, {\"all_worksets_visible\": true, \"base_view_type\": \"FloorP" +
            "lan\", \"detail_level\": \"Coarse\", \"filters\": [], \"name\": \"Civil 3D XML Import\"}], \"worksets\": [\"W\"]}}}, {\"in\": [" +
            "\"{\\\"kind\\\": \\\"model\\\", \\\"pipes\\\": [{\\\"layer\\\": \\\"FW\\\"}, {\\\"layer\\\": \\\" sw \\\"}, {\\\"layer\\\": \\\"fw\\\"}, {\\\"layer\\\"" +
            ": \\\"\\\"}, {\\\"layer\\\": null}, {}, \\\"x\\\", 5, {\\\"layer\\\": 12}, {\\\"layer\\\": \\\"Alpha\\\"}, {\\\"layer\\\": \\\"beta\\\"}, {\\\"l" +
            "ayer\\\": \\\"Beta\\\"}], \\\"workset_map\\\": {\\\"FW\\\": \\\"MEP - Drainage\\\", \\\"SW\\\": \\\"mep - drainage\\\", \\\"X\\\": \\\" Zed \\\"" +
            ", \\\"Y\\\": \\\"\\\", \\\"Z\\\": null, \\\"Q\\\": \\\"alpha\\\"}, \\\"layer_colors\\\": {\\\"FW\\\": [1, 2, 3]}}\", \"Vent\"], \"k\": \"cfme\", " +
            "\"out\": {\"ok\": {\"filters\": [{\"categories\": [\"OST_PipeCurves\", \"OST_PipeFitting\", \"OST_PipeAccessory\", \"OST_Flex" +
            "PipeCurves\", \"OST_PipeInsulations\", \"OST_PlumbingFixtures\", \"OST_GenericModel\"], \"name\": \"12\", \"rules\": [{\"par" +
            "ameter\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"equals\", \"value\": \"12\"}]}, {\"categories\": [\"OST_PipeCurves\"," +
            " \"OST_PipeFitting\", \"OST_PipeAccessory\", \"OST_FlexPipeCurves\", \"OST_PipeInsulations\", \"OST_PlumbingFixtures\", " +
            "\"OST_GenericModel\"], \"name\": \"Alpha\", \"rules\": [{\"parameter\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"equals\"" +
            ", \"value\": \"Alpha\"}]}, {\"categories\": [\"OST_PipeCurves\", \"OST_PipeFitting\", \"OST_PipeAccessory\", \"OST_FlexPipe" +
            "Curves\", \"OST_PipeInsulations\", \"OST_PlumbingFixtures\", \"OST_GenericModel\"], \"name\": \"beta\", \"rules\": [{\"param" +
            "eter\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"equals\", \"value\": \"beta\"}]}, {\"categories\": [\"OST_PipeCurves\"," +
            " \"OST_PipeFitting\", \"OST_PipeAccessory\", \"OST_FlexPipeCurves\", \"OST_PipeInsulations\", \"OST_PlumbingFixtures\", " +
            "\"OST_GenericModel\"], \"name\": \"FW\", \"rules\": [{\"parameter\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"equals\", \"" +
            "value\": \"FW\"}]}, {\"categories\": [\"OST_PipeCurves\", \"OST_PipeFitting\", \"OST_PipeAccessory\", \"OST_FlexPipeCurves" +
            "\", \"OST_PipeInsulations\", \"OST_PlumbingFixtures\", \"OST_GenericModel\"], \"name\": \"sw\", \"rules\": [{\"parameter\": \"" +
            "RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"equals\", \"value\": \"sw\"}]}], \"piping_systems\": [{\"classification\": \"Ven" +
            "t\", \"group\": \"Vent\", \"systems\": [{\"name\": \"12\"}, {\"name\": \"Alpha\"}, {\"name\": \"beta\"}, {\"name\": \"FW\"}, {\"name\":" +
            " \"sw\"}]}], \"view_templates\": [{\"base_view_type\": \"FloorPlan\", \"detail_level\": \"Coarse\", \"filters\": [{\"filter\":" +
            " \"12\", \"halftone\": false, \"projection_line_color\": [98, 218, 116], \"solid_fill_color\": [98, 218, 116], \"visibl" +
            "e\": true}, {\"filter\": \"Alpha\", \"halftone\": false, \"projection_line_color\": [98, 218, 110], \"solid_fill_color\":" +
            " [98, 218, 110], \"visible\": true}, {\"filter\": \"beta\", \"halftone\": false, \"projection_line_color\": [98, 114, 21" +
            "8], \"solid_fill_color\": [98, 114, 218], \"visible\": true}, {\"filter\": \"FW\", \"halftone\": false, \"projection_line" +
            "_color\": [1, 2, 3], \"solid_fill_color\": [1, 2, 3], \"visible\": true}, {\"filter\": \"sw\", \"halftone\": false, \"proj" +
            "ection_line_color\": [170, 218, 98], \"solid_fill_color\": [170, 218, 98], \"visible\": true}], \"name\": \"alpha\", \"s" +
            "olo_workset\": \"alpha\"}, {\"base_view_type\": \"FloorPlan\", \"detail_level\": \"Coarse\", \"filters\": [{\"filter\": \"12\"," +
            " \"halftone\": false, \"projection_line_color\": [98, 218, 116], \"solid_fill_color\": [98, 218, 116], \"visible\": tr" +
            "ue}, {\"filter\": \"Alpha\", \"halftone\": false, \"projection_line_color\": [98, 218, 110], \"solid_fill_color\": [98, " +
            "218, 110], \"visible\": true}, {\"filter\": \"beta\", \"halftone\": false, \"projection_line_color\": [98, 114, 218], \"s" +
            "olid_fill_color\": [98, 114, 218], \"visible\": true}, {\"filter\": \"FW\", \"halftone\": false, \"projection_line_color" +
            "\": [1, 2, 3], \"solid_fill_color\": [1, 2, 3], \"visible\": true}, {\"filter\": \"sw\", \"halftone\": false, \"projection" +
            "_line_color\": [170, 218, 98], \"solid_fill_color\": [170, 218, 98], \"visible\": true}], \"name\": \"MEP - Drainage\"," +
            " \"solo_workset\": \"MEP - Drainage\"}, {\"base_view_type\": \"FloorPlan\", \"detail_level\": \"Coarse\", \"filters\": [{\"fi" +
            "lter\": \"12\", \"halftone\": false, \"projection_line_color\": [98, 218, 116], \"solid_fill_color\": [98, 218, 116], \"" +
            "visible\": true}, {\"filter\": \"Alpha\", \"halftone\": false, \"projection_line_color\": [98, 218, 110], \"solid_fill_c" +
            "olor\": [98, 218, 110], \"visible\": true}, {\"filter\": \"beta\", \"halftone\": false, \"projection_line_color\": [98, 1" +
            "14, 218], \"solid_fill_color\": [98, 114, 218], \"visible\": true}, {\"filter\": \"FW\", \"halftone\": false, \"projectio" +
            "n_line_color\": [1, 2, 3], \"solid_fill_color\": [1, 2, 3], \"visible\": true}, {\"filter\": \"sw\", \"halftone\": false," +
            " \"projection_line_color\": [170, 218, 98], \"solid_fill_color\": [170, 218, 98], \"visible\": true}], \"name\": \"Zed\"" +
            ", \"solo_workset\": \"Zed\"}, {\"all_worksets_visible\": true, \"base_view_type\": \"FloorPlan\", \"detail_level\": \"Coars" +
            "e\", \"filters\": [{\"filter\": \"12\", \"halftone\": false, \"projection_line_color\": [98, 218, 116], \"solid_fill_color" +
            "\": [98, 218, 116], \"visible\": true}, {\"filter\": \"Alpha\", \"halftone\": false, \"projection_line_color\": [98, 218," +
            " 110], \"solid_fill_color\": [98, 218, 110], \"visible\": true}, {\"filter\": \"beta\", \"halftone\": false, \"projection" +
            "_line_color\": [98, 114, 218], \"solid_fill_color\": [98, 114, 218], \"visible\": true}, {\"filter\": \"FW\", \"halftone" +
            "\": false, \"projection_line_color\": [1, 2, 3], \"solid_fill_color\": [1, 2, 3], \"visible\": true}, {\"filter\": \"sw\"" +
            ", \"halftone\": false, \"projection_line_color\": [170, 218, 98], \"solid_fill_color\": [170, 218, 98], \"visible\": t" +
            "rue}], \"name\": \"Civil 3D XML Import\"}], \"worksets\": [\"alpha\", \"MEP - Drainage\", \"Zed\"]}}}, {\"in\": \"{\\\"worksets" +
            "\\\": [], \\\"piping_systems\\\": [], \\\"filters\\\": [], \\\"view_templates\\\": [], \\\"extra\\\": 1}\", \"k\": \"cfg\", \"out\": {\"" +
            "ok\": {\"extra\": 1, \"filters\": [], \"piping_systems\": [], \"view_templates\": [], \"worksets\": []}}}, {\"in\": \"{\\\"wor" +
            "ksets\\\": []}\", \"k\": \"cfg\", \"out\": {\"exc\": \"ValueError\", \"msg\": \"The config is missing the top-level key(s): pi" +
            "ping_systems, filters, view_templates.\"}}, {\"in\": \"{}\", \"k\": \"cfg\", \"out\": {\"exc\": \"ValueError\", \"msg\": \"The c" +
            "onfig is missing the top-level key(s): worksets, piping_systems, filters, view_templates.\"}}, {\"in\": \"[]\", \"k\"" +
            ": \"cfg\", \"out\": {\"exc\": \"ValueError\", \"msg\": \"The config root must be a JSON object.\"}}, {\"in\": \"5\", \"k\": \"cfg" +
            "\", \"out\": {\"exc\": \"ValueError\", \"msg\": \"The config root must be a JSON object.\"}}, {\"in\": \"{\\\"filters\\\": 1, \\\"" +
            "worksets\\\": 2}\", \"k\": \"cfg\", \"out\": {\"exc\": \"ValueError\", \"msg\": \"The config is missing the top-level key(s): " +
            "piping_systems, view_templates.\"}}, {\"in\": \"{\\\"worksets\\\": \", \"k\": \"cfg_prefix\", \"out\": {\"exc\": \"ValueError\", " +
            "\"msg\": \"The config is not valid JSON:\\n\"}}, {\"in\": null, \"k\": \"cfg_missing\", \"out\": {\"exc\": \"ValueError\", \"msg" +
            "\": \"Could not read the config file:\\n\"}}, {\"in\": null, \"k\": \"cfg_default\", \"out\": {\"ok\": {\"filters\": [{\"catego" +
            "ries\": [\"OST_PipeCurves\", \"OST_PipeFitting\", \"OST_PipeAccessory\", \"OST_FlexPipeCurves\", \"OST_PipeInsulations\"]" +
            ", \"name\": \"PIPE - CHW\", \"rules\": [{\"parameter\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"contains\", \"value\": \"" +
            "CHW\"}]}, {\"categories\": [\"OST_PipeCurves\", \"OST_PipeFitting\", \"OST_PipeAccessory\"], \"name\": \"PIPE - Drainage\"," +
            " \"rules\": [{\"parameter\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"contains\", \"value\": \"Drainage\"}]}, {\"categor" +
            "ies\": [\"OST_PipeCurves\", \"OST_PipeFitting\", \"OST_PipeAccessory\"], \"name\": \"PIPE - Fire\", \"rules\": [{\"parameter" +
            "\": \"RBS_PIPING_SYSTEM_TYPE_PARAM\", \"rule\": \"begins_with\", \"value\": \"SPR\"}]}], \"piping_systems\": [{\"classificat" +
            "ion\": \"DomesticColdWater\", \"group\": \"Domestic\", \"systems\": [{\"abbreviation\": \"DCWS\", \"color\": [0, 128, 255], \"" +
            "name\": \"DCWS - Domestic Cold Water Supply\"}, {\"abbreviation\": \"BCWS\", \"color\": [0, 64, 255], \"name\": \"BCWS - B" +
            "oosted Cold Water Supply\"}]}, {\"classification\": \"DomesticHotWater\", \"group\": \"Domestic\", \"systems\": [{\"abbrev" +
            "iation\": \"DHWS\", \"color\": [255, 0, 0], \"name\": \"DHWS - Domestic Hot Water Supply\"}, {\"abbreviation\": \"DHWR\", \"" +
            "color\": [255, 128, 0], \"name\": \"DHWR - Domestic Hot Water Return\"}]}, {\"classification\": \"FireProtectWet\", \"gr" +
            "oup\": \"Fire Protection\", \"systems\": [{\"abbreviation\": \"SPR\", \"color\": [192, 0, 0], \"name\": \"SPR - Sprinkler We" +
            "t\"}]}, {\"classification\": \"FireProtectDry\", \"group\": \"Fire Protection\", \"systems\": [{\"abbreviation\": \"DRY\", \"c" +
            "olor\": [192, 64, 0], \"name\": \"DRY - Dry Riser\"}]}, {\"classification\": \"FireProtectPreaction\", \"group\": \"Fire P" +
            "rotection\", \"systems\": [{\"abbreviation\": \"PAC\", \"color\": [150, 0, 0], \"name\": \"PAC - Pre-Action\"}]}, {\"classif" +
            "ication\": \"Sanitary\", \"group\": \"Drainage\", \"systems\": [{\"abbreviation\": \"FWD\", \"color\": [107, 72, 48], \"name\":" +
            " \"FWD - Foul Water Drainage\"}, {\"abbreviation\": \"RWD\", \"color\": [0, 100, 60], \"name\": \"RWD - Rainwater Drainag" +
            "e\"}, {\"abbreviation\": \"CND\", \"color\": [128, 128, 192], \"name\": \"CND - Condensate Drainage\"}]}, {\"classificatio" +
            "n\": \"Vent\", \"group\": \"Drainage\", \"systems\": [{\"abbreviation\": \"SVP\", \"color\": [128, 96, 64], \"name\": \"SVP - So" +
            "il Vent Pipe\"}]}, {\"classification\": \"SupplyHydronic\", \"group\": \"Hydronic\", \"systems\": [{\"abbreviation\": \"CHWF" +
            "\", \"color\": [0, 200, 255], \"name\": \"CHWF - Chilled Water Flow\"}, {\"abbreviation\": \"LTHWF\", \"color\": [255, 0, 1" +
            "28], \"name\": \"LTHWF - Low Temp Hot Water Flow\"}]}, {\"classification\": \"ReturnHydronic\", \"group\": \"Hydronic\", \"" +
            "systems\": [{\"abbreviation\": \"CHWR\", \"color\": [0, 140, 180], \"name\": \"CHWR - Chilled Water Return\"}, {\"abbrevia" +
            "tion\": \"LTHWR\", \"color\": [180, 0, 90], \"name\": \"LTHWR - Low Temp Hot Water Return\"}]}], \"view_templates\": [{\"b" +
            "ase_view_type\": \"FloorPlan\", \"detail_level\": \"Fine\", \"discipline\": \"Coordination\", \"filters\": [{\"filter\": \"PIP" +
            "E - CHW\", \"halftone\": false, \"projection_line_color\": [0, 200, 255], \"solid_fill_color\": [0, 200, 255], \"visib" +
            "le\": true}, {\"filter\": \"PIPE - Drainage\", \"halftone\": false, \"projection_line_color\": [107, 72, 48], \"visible\"" +
            ": true}, {\"filter\": \"PIPE - Fire\", \"halftone\": false, \"projection_line_color\": [192, 0, 0], \"visible\": true}]," +
            " \"name\": \"MEP - Working Plan\", \"scale\": 50, \"workset_visibility\": {\"REF - Architecture\": \"Visible\", \"REF - Str" +
            "ucture\": \"Hidden\"}}, {\"base_view_type\": \"FloorPlan\", \"detail_level\": \"Medium\", \"discipline\": \"Coordination\", \"" +
            "filters\": [{\"filter\": \"PIPE - Fire\", \"halftone\": true, \"projection_line_color\": [192, 0, 0], \"visible\": true}]" +
            ", \"name\": \"MEP - Coordination Plan\", \"scale\": 100, \"workset_visibility\": {\"REF - Architecture\": \"Visible\", \"RE" +
            "F - Structure\": \"Visible\"}}], \"worksets\": [\"MEP - Mechanical Pipework\", \"MEP - Public Health\", \"MEP - Fire Pro" +
            "tection\", \"MEP - Ventilation\", \"MEP - Electrical Containment\", \"REF - Architecture\", \"REF - Structure\"]}}}]";


        private static IEnumerable<JObj> Cases(string kind)
        {
            return ((JArr)Json.Parse(GOLDEN)).Cast<JObj>().Where(c => (string)c["k"] == kind);
        }

        private static string Dump(object o) { return Json.Dumps(o, sortKeys: true); }

        private static string ExcName(Exception ex)
        {
            if (ex is ValueError) return "ValueError";
            if (ex is ProjectSetupLib.TypeError) return "TypeError";
            if (ex is ProjectSetupLib.AttributeError) return "AttributeError";
            if (ex is KeyError) return "KeyError";
            return ex.GetType().Name;
        }

        /// <summary>Run <paramref name="fn"/> and compare with a case's "out": {"ok": value} or {"exc", "msg"}.</summary>
        private static void Check(JObj c, Func<object> fn, bool msgPrefix = false)
        {
            var expected = (JObj)c["out"];
            string label = Dump(c["in"]);
            object got;
            try
            {
                got = fn();
            }
            catch (Exception ex)
            {
                Assert.True(expected.ContainsKey("exc"), label + " raised " + ex);
                Assert.Equal((string)expected["exc"], ExcName(ex));
                if (msgPrefix)
                    Assert.StartsWith((string)expected["msg"], ex.Message);
                else
                    Assert.Equal((string)expected["msg"], ex.Message);
                return;
            }
            Assert.True(expected.ContainsKey("ok"), label + " returned " + Dump(got));
            Assert.Equal(Dump(expected["ok"]), Dump(got));
        }

        private string WriteFile(string name, string text, bool bom)
        {
            string path = Path.Combine(tmp, name);
            byte[] body = new UTF8Encoding(false).GetBytes(text);
            if (bom) body = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(body).ToArray();
            File.WriteAllBytes(path, body);
            return path;
        }

        private static JArr Triple((List<string> layers, List<string> worksets, JObj colors) r)
        {
            return new JArr { JArr.From(r.layers), JArr.From(r.worksets), r.colors };
        }

        [Fact]
        public void Golden_cases_are_all_there()
        {
            Assert.Equal(96, ((JArr)Json.Parse(GOLDEN)).Count);
        }

        [Fact]
        public void ClassifyLayer_matches_python()
        {
            int n = 0;
            foreach (JObj c in Cases("classify"))
            {
                Check(c, () => ProjectSetupLib.ClassifyLayer(c["in"]));
                n++;
            }
            Assert.Equal(43, n);
        }

        [Fact]
        public void LayerColor_matches_python()
        {
            int n = 0;
            foreach (JObj c in Cases("color"))
            {
                var args = (JArr)c["in"];
                Check(c, () => ProjectSetupLib.LayerColor((string)args[0], args[1] as JObj));
                n++;
            }
            Assert.Equal(25, n);
        }

        [Fact]
        public void ReadModelExport_matches_python()
        {
            int n = 0;
            foreach (JObj c in Cases("export"))
            {
                var args = (JArr)c["in"];
                string path = WriteFile("export" + n + ".json", (string)args[0], (bool)args[1]);
                Check(c, () => Triple(ProjectSetupLib.ReadModelExport(path, args[2] as JObj)));
                n++;
            }
            Assert.Equal(13, n);
        }

        [Fact]
        public void ReadModelExport_replaces_bad_utf8_and_reports_bad_json()
        {
            string path = Path.Combine(tmp, "bad_utf8.json");
            byte[] raw = Encoding.ASCII.GetBytes("{\"pipes\": [{\"layer\": \"A?B\"}]}");
            raw[Array.IndexOf(raw, (byte)'?')] = 0xFF;
            File.WriteAllBytes(path, raw);
            Check(Cases("export_raw").Single(), () => Triple(ProjectSetupLib.ReadModelExport(path)));

            JObj bad = Cases("export_prefix").Single();
            path = WriteFile("bad.json", (string)bad["in"], false);
            Check(bad, () => ProjectSetupLib.ReadModelExport(path), msgPrefix: true);

            var ex = Assert.Throws<ValueError>(() => ProjectSetupLib.ReadModelExport(Path.Combine(tmp, "nope.json")));
            Assert.StartsWith("Could not read the export:\n", ex.Message);
        }

        [Fact]
        public void ConfigFromLayers_matches_python()
        {
            int n = 0;
            foreach (JObj c in Cases("cfl"))
            {
                var args = (JArr)c["in"];
                var pairs = ((JArr)args[0]).Cast<JArr>().Select(p => ((string)p[0], (string)p[1])).ToList();
                var ws = ((JArr)args[1]).Cast<string>().ToList();
                Check(c, () => ProjectSetupLib.ConfigFromLayers(pairs, ws, layerColors: args[2] as JObj));
                n++;
            }
            Assert.Equal(3, n);
        }

        [Fact]
        public void ConfigFromModelExport_matches_python()
        {
            JObj c = Cases("cfme").Single();
            var args = (JArr)c["in"];
            string path = WriteFile("cfme.json", (string)args[0], false);
            Check(c, () => ProjectSetupLib.ConfigFromModelExport(path, (string)args[1]));
        }

        [Fact]
        public void ConfigFromLayers_shares_the_template_filters_and_keeps_key_order()
        {
            JObj cfg = ProjectSetupLib.ConfigFromLayers(
                new List<(string, string)> { ("FW", "Sanitary"), ("CHW", "SupplyHydronic"), ("SW", "Sanitary") },
                new List<string> { "W1" });
            Assert.Equal(new[] { "worksets", "piping_systems", "filters", "view_templates" }, cfg.Keys.ToArray());
            var groups = (JArr)cfg["piping_systems"];
            Assert.Equal("[{\"group\": \"Sanitary\", \"classification\": \"Sanitary\", \"systems\": [{\"name\": \"FW\"}, {\"name\": \"SW\"}]}, " +
                         "{\"group\": \"SupplyHydronic\", \"classification\": \"SupplyHydronic\", \"systems\": [{\"name\": \"CHW\"}]}]",
                         Json.Dumps(groups));
            var templates = ((JArr)cfg["view_templates"]).Cast<JObj>().ToList();
            Assert.Equal(new[] { "W1", "Civil 3D XML Import" }, templates.Select(t => (string)t["name"]).ToArray());
            Assert.Same(templates[0]["filters"], templates[1]["filters"]);
        }

        [Fact]
        public void LoadConfig_matches_python()
        {
            int n = 0;
            foreach (JObj c in Cases("cfg"))
            {
                string path = WriteFile("cfg" + n + ".json", (string)c["in"], n == 0);
                Check(c, () => ProjectSetupLib.LoadConfig(path));
                n++;
            }
            Assert.Equal(6, n);

            JObj bad = Cases("cfg_prefix").Single();
            string badPath = WriteFile("cfg_bad.json", (string)bad["in"], false);
            Check(bad, () => ProjectSetupLib.LoadConfig(badPath), msgPrefix: true);

            Check(Cases("cfg_missing").Single(), () => ProjectSetupLib.LoadConfig(Path.Combine(tmp, "nope.json")), msgPrefix: true);
        }

        [Fact]
        public void The_bundled_default_config_loads_like_python()
        {
            string dir = AppContext.BaseDirectory;
            string path = null;
            while (dir != null)
            {
                string probe = Path.Combine(dir, "content", "ProjectSetup", "configs", "default.json");
                if (File.Exists(probe)) { path = probe; break; }
                dir = Path.GetDirectoryName(dir);
            }
            Assert.NotNull(path);
            Check(Cases("cfg_default").Single(), () => ProjectSetupLib.LoadConfig(path));
        }

        [Fact]
        public void Key_is_str_strip_lower()
        {
            Assert.Equal("", ProjectSetupLib.Key(null));
            Assert.Equal("", ProjectSetupLib.Key(""));
            Assert.Equal("", ProjectSetupLib.Key(0L));
            Assert.Equal("abc def", ProjectSetupLib.Key("  ABC Def \t"));
            Assert.Equal("5", ProjectSetupLib.Key(5L));
            Assert.Equal("1.5", ProjectSetupLib.Key(1.5));
            Assert.Equal("true", ProjectSetupLib.Key(true));
        }

        [Fact]
        public void HlsToRgb_matches_colorsys()
        {
            // colorsys.hls_to_rgb under IronPython 2.7, repr'd
            Assert.Equal((0.5, 0.5, 0.5), ProjectSetupLib.HlsToRgb(0.3, 0.5, 0.0));
            var (r, g, b) = ProjectSetupLib.HlsToRgb(0.5, 0.62, 0.62);
            Assert.Equal(0.38440000000000007, r);
            Assert.Equal(0.85559999999999981, g);
            Assert.Equal(0.85559999999999992, b);
        }

        [Fact]
        public void Constants_match_python()
        {
            Assert.Equal(new[] { "worksets", "piping_systems", "filters", "view_templates" }, ProjectSetupLib.EXPECTED_KEYS);
            Assert.Equal(11, ProjectSetupLib.PIPE_CLASSIFICATIONS.Length);
            Assert.Equal("Sanitary", ProjectSetupLib.DEFAULT_CLASSIFICATION);
            Assert.Equal(7, ProjectSetupLib.LAYER_FILTER_CATEGORIES.Length);
            Assert.Equal(7, ProjectSetupLib.AUTO_CLASS_KEYWORDS.Length);
            Assert.Equal("Skipped (exists)", ProjectSetupLib.SKIPPED);
        }
    }
}
