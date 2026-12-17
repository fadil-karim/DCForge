using System.Collections.Generic;

namespace DCAccelerate.Tests
{
    public partial class CobieTests
    {
        /// <summary>
        /// What pyMEP's own code answered: the output of lib/pymep_cobie.py and of
        /// the pure tail of lib/pymep_cobie_revit.py (load_tables, write_report)
        /// run under IronPython 2.7.12, the interpreter pyMEP ran on - one line per
        /// case, "label => result" or "label !! Error: message", grouped in
        /// sections. The Gold_* tests replay the same cases in the same order and
        /// compare line by line. Kept verbatim: do not edit a line to make a test
        /// pass. (Dictionaries are printed with sorted keys; "<TMP>" stands for
        /// the temporary folder of the run.)
        /// </summary>
        internal static readonly Dictionary<string, string[]> GOLD = new Dictionary<string, string[]>
        {
            // A to_yesno
            {
                "A", new[]
                {
                    "\"Yes\" => 1",
                    "\"no\" => 0",
                    "\"1\" => 1",
                    "\"TRUE\" => 1",
                    "\"maybe\" => null",
                    "\"\" => null",
                    "\" y \" => 1",
                    "\"N\" => 0",
                    "\"0\" => 0",
                    "\"false\" => 0",
                    "\"OFF\" => 0",
                    "\"on\" => 1",
                    "\"x\" => 1",
                    "\"X\" => 1",
                    "\"  \" => null",
                    "null => null",
                    "true => 1",
                    "false => 0",
                    "1 => 1",
                    "0 => 0",
                    "1.0 => null",
                    "\"2\" => null",
                    "\"yes please\" => null",
                }
            },
            // B kinds
            {
                "B", new[]
                {
                    "\"COBie\" => [\"instance\", \"yesno\", \"instance\", \"yesno\"]",
                    "\"cobie\" => [\"instance\", \"yesno\", \"instance\", \"yesno\"]",
                    "\"COBie.\" => [\"instance\", \"yesno\", \"instance\", \"yesno\"]",
                    "\"COBie.Type\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"COBie.Type.\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"cobie.type.x\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"COBie.Component\" => [\"instance\", \"text\", \"instance\", \"text\"]",
                    "\"COBie.Component.Name\" => [\"instance\", \"text\", \"instance\", \"text\"]",
                    "\"COBieX\" => [\"instance\", \"yesno\", \"instance\", \"yesno\"]",
                    "\"Classification\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"Classification.\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"Classification.Uniclass\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"Classification.Uniclass.\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"Classification.Uniclass.Ss\" => [\"instance\", \"text\", \"instance\", \"text\"]",
                    "\"Classification.Uniclass.Ss.\" => [\"instance\", \"text\", \"instance\", \"text\"]",
                    "\"Classification.Uniclass.Ss.Number\" => [\"instance\", \"text\", \"instance\", \"text\"]",
                    "\"Classification.Uniclass.Pr.Number\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"Classification.Uniclass.EF.Number\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"Classification.Other.X\" => [\"type\", \"text\", \"type\", \"text\"]",
                    "\"Anything Else\" => [\"instance\", \"text\", \"instance\", \"text\"]",
                    "\"\" => [\"instance\", \"text\", \"instance\", \"text\"]",
                    "\" COBie \" => [\"instance\", \"yesno\", \"instance\", \"yesno\"]",
                    "null => [\"instance\", \"text\", \"instance\", \"text\"]",
                    "5 => [\"instance\", \"text\", \"instance\", \"text\"]",
                    "ov \"COBie\" => [\"type\", \"text\"]",
                    "ov \" COBie \" => [\"type\", \"text\"]",
                    "ov \"A\" => [\"instance\", \"yesno\"]",
                    "ov \"B\" => [\"instance\", \"text\"]",
                    "ov \"C\" => [\"instance\", \"text\"]",
                    "ov \"D\" => [\"instance\", \"text\"]",
                    "ov \"E\" => [\"instance\", \"text\"]",
                    "ov junk !! AttributeError: \"'str' object has no attribute 'get'\"",
                    "normalise_params => {\"5\": {\"kind\": \"instance\"}, \"B\": {\"type\": \"yesno\"}, \"COBie\": {\"kind\": \"type\"}}",
                    "normalise_params none => {}",
                    "normalise_params list => {}",
                }
            },
            // C guid
            {
                "C", new[]
                {
                    "\"COBie\" => \"873fa1cd-3df4-5108-8b41-6a789344e3a3\"",
                    "\"COBie.Type.Category\" => \"ee6e1e73-6d7d-546a-9b80-2929ae1e37d7\"",
                    "\"COBie.Type.Name\" => \"dd382cc7-a878-57e6-9a64-2a5c9c422da5\"",
                    "\"COBie.Type.AssetType\" => \"bfcdf787-63b6-5440-9079-48393b294095\"",
                    "\"COBie.Component.Name\" => \"32e0b123-6aae-58e1-8b8c-0dd6060740ea\"",
                    "\"COBie.Component.Description\" => \"c1b20e24-f6d3-591e-b1b0-81bd8771b06f\"",
                    "\"Classification.Uniclass.Pr.Number\" => \"64e5b8b5-26af-59e4-ac0b-6cb9289363bc\"",
                    "\"Classification.Uniclass.Pr.Description\" => \"dbc22706-b7f6-5c9e-8223-8f6602090d4c\"",
                    "\"Classification.Uniclass.Ss.Number\" => \"51dbad3e-4eac-50c5-8014-f7b896d91939\"",
                    "\"Classification.Uniclass.Ss.Description\" => \"6044c049-e759-58d9-ab82-8d1b26ece7e6\"",
                    "\"Classification.Uniclass.EF.Number\" => \"a6e072a9-b305-5500-96a0-c2d9302c89e4\"",
                    "\"Classification.Uniclass.EF.Description\" => \"23a1c0c1-4b22-5533-b402-f1751663886d\"",
                    "\"\" => \"e172f84a-2f22-5322-bad7-dd49d60553ca\"",
                    "\"x\" => \"939d7a56-f718-5fdb-9175-d38dbdcf513c\"",
                    "\" COBie.Type.Name \" => \"dd382cc7-a878-57e6-9a64-2a5c9c422da5\"",
                    "\"\\u00c5BC caf\\u00e9\" => \"8a7fc0f8-9420-55d9-91a6-3342e533e6a5\"",
                    "\"\\u017c\\u00f3\\u0142w\" !! UnicodeEncodeError: \"'ascii' codec can't encode character '\\\\u17C' in position 16: ordinal not in range(128)\"",
                    "null => \"e172f84a-2f22-5322-bad7-dd49d60553ca\"",
                    "5 => \"e2729430-1e5c-5489-b7ab-a7f6009c70f0\"",
                }
            },
            // D normalise_rule
            {
                "D", new[]
                {
                    "0 {} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "1 {\"categories\": \"ab\", \"enabled\": 0, \"family\": null, \"name\": 5, \"regex\": 1, \"uniclass\": \"Pr_1\", \"values\": {\" b \": null}} => {\"categories\": [\"a\", \"b\"], \"enabled\": false, \"family\": \"\", \"name\": \"5\", \"regex\": true, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {\"b\": \"\"}}",
                    "2 {\"categories\": {\"k1\": 1}} => {\"categories\": [\"k1\"], \"enabled\": true, \"family\": \"\", \"name\": \"(unnamed)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "3 {\"uniclass\": {\"EF\": [\"x\"], \"Pr\": 5, \"Ss\": {\"code\": \" Ss_1 \", \"title\": null}}} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"['x']\", \"title\": \"\"}, \"Pr\": {\"code\": \"5\", \"title\": \"\"}, \"Ss\": {\"code\": \"Ss_1\", \"title\": \"\"}}, \"values\": {}}",
                    "4 {\"values\": [[\"a\", \"b\"], [\"c\", 1.5], [\"d\", true], [\"e\", null], [\" a \", \"again\"], [\"\", \"blank\"]]} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {\"a\": \"again\", \"c\": \"1.5\", \"d\": \"True\", \"e\": \"\"}}",
                    "5 {\"values\": \"ab\"} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "6 {\"values\": 5} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "7 {\"values\": [[\"a\"]]} !! ValueError: \"need more than 1 values to unpack\"",
                    "8 {\"values\": [[\"a\", \"b\", \"c\"]]} !! ValueError: \"too many values to unpack\"",
                    "9 {\"values\": [\"ab\", \"cd\"]} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {\"a\": \"b\", \"c\": \"d\"}}",
                    "10 {\"values\": [5]} !! TypeError: \"'int' object is not iterable\"",
                    "11 {\"categories\": 5} !! TypeError: \"iteration over non-sequence of type int\"",
                    "12 {\"categories\": [\"Pipes\", \" pipes \", \"Pipes\", null, 7, \"\"]} => {\"categories\": [\"Pipes\", \"pipes\", \"7\"], \"enabled\": true, \"family\": \"\", \"name\": \"(unnamed)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "13 {\"family\": \"(\", \"regex\": true} => null",
                    "14 {\"family\": \"(\", \"regex\": false} => {\"categories\": [], \"enabled\": true, \"family\": \"(\", \"name\": \"(unnamed)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "15 {\"regex\": \"yes\", \"type\": \"[a-\"} => null",
                    "16 {\"regex\": true, \"system\": \"a{2,1}\"} => null",
                    "17 {\"family\": \"x\", \"name\": \"\"} => {\"categories\": [], \"enabled\": true, \"family\": \"x\", \"name\": \"(unnamed)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "18 {\"name\": \"  \"} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "19 {\"categories\": [\"\", \" \"]} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "20 {\"enabled\": null} => {\"categories\": [], \"enabled\": false, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "21 {\"enabled\": \"no\"} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "22 {\"regex\": \"false\"} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": true, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "23 {\"uniclass\": [\"Pr_1\"]} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "24 {\"uniclass\": {\"Pr\": null, \"pr\": \"Pr_1\"}} => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}",
                    "25 null => null",
                    "26 \"nope\" => null",
                    "27 5 => null",
                    "28 [] => null",
                    "starter => {\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"(all elements)\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {\"COBie\": \"Yes\", \"COBie.Component.Description\": \"{type}\", \"COBie.Component.Name\": \"{mark}\", \"COBie.Type.AssetType\": \"Fixed\", \"COBie.Type.Category\": \"{uniclass}\", \"COBie.Type.Name\": \"{family} : {type}\", \"Classification.Uniclass.EF.Description\": \"{ef_title}\", \"Classification.Uniclass.EF.Number\": \"{ef}\", \"Classification.Uniclass.Pr.Description\": \"{pr_title}\", \"Classification.Uniclass.Pr.Number\": \"{pr}\", \"Classification.Uniclass.Ss.Description\": \"{ss_title}\", \"Classification.Uniclass.Ss.Number\": \"{ss}\"}}",
                    "starter2 => {\"categories\": [\"Plumbing Fixtures\", \"Pipes\"], \"enabled\": true, \"family\": \"\", \"name\": \"Chambers\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {\"COBie\": \"Yes\", \"COBie.Component.Description\": \"{type}\", \"COBie.Component.Name\": \"{mark}\", \"COBie.Type.AssetType\": \"Fixed\", \"COBie.Type.Category\": \"{uniclass}\", \"COBie.Type.Name\": \"{family} : {type}\", \"Classification.Uniclass.EF.Description\": \"{ef_title}\", \"Classification.Uniclass.EF.Number\": \"{ef}\", \"Classification.Uniclass.Pr.Description\": \"{pr_title}\", \"Classification.Uniclass.Pr.Number\": \"{pr}\", \"Classification.Uniclass.Ss.Description\": \"{ss_title}\", \"Classification.Uniclass.Ss.Number\": \"{ss}\"}}",
                }
            },
            // E rule_label
            {
                "E", new[]
                {
                    "0 => \"(all elements)  0 value(s)\"",
                    "1 => \"A  [c1, c2, c3]  0 value(s)\"",
                    "2 => \"A  [c1, c2, c3 +2; family~fam; type~ty; system~sy]  0 value(s)\"",
                    "3 => \"B  Pr_1 EF_2  1 value(s)  (off)\"",
                    "4 => \"(invalid rule)\"",
                    "5 => \"(unnamed)  [type~t]  0 value(s)\"",
                    "6 => \"(invalid rule)\"",
                    "starter => \"Chambers  [Plumbing Fixtures]  12 value(s)\"",
                }
            },
            // F matches
            {
                "F", new[]
                {
                    "[\"\", \"anything\", false] => true",
                    "[\"\", null, true] => true",
                    "[\"pipe\", \"Pipe Types\", false] => true",
                    "[\"PIPE\", \"pipe types\", false] => true",
                    "[\"x\", null, false] => false",
                    "[\"12\", 4712, false] => true",
                    "[\"^PE\\\\s+SDR\\\\d+$\", \"PE SDR11\", true] => true",
                    "[\"^pe\", \"PE SDR11\", true] => true",
                    "[\"^PVC\", \"PE SDR11\", true] => false",
                    "[\"(\", \"a(b\", true] => false",
                    "[\"(\", \"a(b\", false] => true",
                    "[\"a.c\", \"ABC\", true] => true",
                    "[\"a.c\", \"a.c\", false] => true",
                    "[\"a.c\", \"abc\", false] => false",
                    "[\"SDR(11|17)$\", \" PE SDR17 \", true] => true",
                    "[\"\\\\bMH\\\\b\", \"MH_1200\", true] => false",
                    "[\"MH.1200\", \"mh_1200\", true] => true",
                    "[\"[0-9]{4}\", \"MH_1200\", true] => true",
                    "rm 0 => true",
                    "rm 1 => false",
                    "rm 2 => true",
                    "rm 3 => true",
                    "rm 4 => true",
                    "rm 5 => false",
                    "rm 6 => false",
                    "rm 7 => true",
                    "rm 8 => false",
                    "rm 9 => false",
                    "rm 10 => false",
                    "rm 11 => false",
                    "rm 12 => true",
                }
            },
            // G expand
            {
                "G", new[]
                {
                    "0 \"{family} : {type}\" => \"Pipe Types : PE SDR11\"",
                    "1 \"{uniclass}\" => \"Pr_65_52 : Pipes\"",
                    "2 \"{pr}/{ss}/{mark}/{id}\" => \"Pr_65_52/Ss_50/P12/4711\"",
                    "3 \"{unknown}\" => \"{unknown}\"",
                    "4 \"{uniclass}\" => \"Pr_1\"",
                    "5 \"  Fixed \" => \"Fixed\"",
                    "6 \"{ss_title}|{ef}|{ef_title}|{pr_title}\" => \"|EF_1|Ef title|Pipes\"",
                    "7 \"{category}-{system}-{level}\" => \"Pipes-Storm Drainage-LVL 0.00\"",
                    "8 \"{family}\" => \"T\"",
                    "9 \"{type}\" => \"{family}\"",
                    "10 \"{id}\" => \"1.5\"",
                    "11 \"{id}\" => \"\"",
                    "12 \"{mark}\" => \"\"",
                    "13 null => \"\"",
                    "14 5 => \"5\"",
                    "15 \"{uniclass}\" => \"\"",
                    "16 \"{uniclass}\" => \"\"",
                    "17 \" {mark} \" => \"\"",
                    "18 \"{Family}{FAMILY}\" => \"{Family}{FAMILY}\"",
                    "19 \"{{family}}\" => \"{Pipe Types}\"",
                    "20 \"{pr} : {pr_title}\" => \": T\"",
                }
            },
            // H plan
            {
                "H", new[]
                {
                    "1 => {\"COBie\": [\"Yes\", \"all pipes\"], \"COBie.Type.Name\": [\"Pipe Types : PE SDR11\", \"PE pipes\"], \"Classification.Uniclass.Pr.Number\": [\"Pr_65_52_63\", \"PE pipes\"], \"Classification.Uniclass.Ss.Number\": [\"Ss_50\", \"all pipes\"]}",
                    "2 => {}",
                    "3 => {\"COBie\": [\"Yes\", \"all pipes\"], \"Classification.Uniclass.Ss.Number\": [\"Ss_50\", \"all pipes\"]}",
                    "4 => {\"COBie\": [\"Yes\", \"all pipes\"], \"Classification.Uniclass.Pr.Number\": [\"\", \"all pipes\"], \"Classification.Uniclass.Ss.Number\": [\"Ss_50\", \"all pipes\"]}",
                    "5 => {\"COBie\": [\"Yes\", \"all pipes\"], \"Classification.Uniclass.Ss.Number\": [\"Ss_50\", \"all pipes\"]}",
                    "6 => {}",
                    "7 => {\"B\": [\"b\", \"(all elements)\"]}",
                    "8 => {\"COBie\": [\"Yes\", \"all pipes\"], \"COBie.Type.Name\": [\"Pipe Types : PE SDR11\", \"PE pipes\"], \"Classification.Uniclass.Pr.Number\": [\"Pr_65_52_63\", \"PE pipes\"], \"Classification.Uniclass.Ss.Number\": [\"Ss_50\", \"all pipes\"]}",
                    "parameters_in => [\"Classification.Uniclass.Ss.Number\", \"COBie\", \"Classification.Uniclass.Pr.Number\", \"COBie.Type.Name\"]",
                    "parameters_in none => []",
                    "parameters_in novalues => []",
                    "clean_rules => [\"all pipes\", \"PE pipes\", \"(all elements)\"]",
                    "clean_rules none => []",
                }
            },
            // I json
            {
                "I", new[]
                {
                    "TEXT \"{\\n  \\\"kind\\\": \\\"pymep-cobie-rules\\\", \\n  \\\"params\\\": {\\n    \\\"COBie\\\": {\\n      \\\"kind\\\": \\\"type\\\"\\n    }, \\n    \\\"X\\\": {\\n      \\\"kind\\\": \\\"instance\\\", \\n      \\\"type\\\": \\\"yesno\\\"\\n    }\\n  }, \\n  \\\"rules\\\": [\\n    {\\n      \\\"categories\\\": [\\n        \\\"Pipes\\\"\\n      ], \\n      \\\"enabled\\\": true, \\n      \\\"family\\\": \\\"\\\", \\n      \\\"name\\\": \\\"Pipes\\\", \\n      \\\"regex\\\": false, \\n      \\\"system\\\": \\\"\\\", \\n      \\\"type\\\": \\\"\\\", \\n      \\\"uniclass\\\": {\\n        \\\"EF\\\": {\\n          \\\"code\\\": \\\"\\\", \\n          \\\"title\\\": \\\"\\\"\\n        }, \\n        \\\"Pr\\\": {\\n          \\\"code\\\": \\\"Pr_65\\\", \\n          \\\"title\\\": \\\"Pipes \\\\\\\"x\\\\\\\"\\\"\\n        }, \\n        \\\"Ss\\\": {\\n          \\\"code\\\": \\\"\\\", \\n          \\\"title\\\": \\\"\\\"\\n        }\\n      }, \\n      \\\"values\\\": {\\n        \\\"COBie\\\": \\\"Yes\\\"\\n      }\\n    }, \\n    {\\n      \\\"categories\\\": [], \\n      \\\"enabled\\\": false, \\n      \\\"family\\\": \\\"a\\\\\\\\b\\\", \\n      \\\"name\\\": \\\"(unnamed)\\\", \\n      \\\"regex\\\": true, \\n      \\\"system\\\": \\\"\\\", \\n      \\\"type\\\": \\\"\\\", \\n      \\\"uniclass\\\": {\\n        \\\"EF\\\": {\\n          \\\"code\\\": \\\"\\\", \\n          \\\"title\\\": \\\"\\\"\\n        }, \\n        \\\"Pr\\\": {\\n          \\\"code\\\": \\\"\\\", \\n          \\\"title\\\": \\\"\\\"\\n        }, \\n        \\\"Ss\\\": {\\n          \\\"code\\\": \\\"\\\", \\n          \\\"title\\\": \\\"\\\"\\n        }\\n      }, \\n      \\\"values\\\": {}\\n    }\\n  ], \\n  \\\"version\\\": 1\\n}\"",
                    "BACK [[{\"categories\": [\"Pipes\"], \"enabled\": true, \"family\": \"\", \"name\": \"Pipes\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"Pr_65\", \"title\": \"Pipes \\\"x\\\"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {\"COBie\": \"Yes\"}}, {\"categories\": [], \"enabled\": false, \"family\": \"a\\\\b\", \"name\": \"(unnamed)\", \"regex\": true, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {}}], {\"COBie\": {\"kind\": \"type\"}, \"X\": {\"kind\": \"instance\", \"type\": \"yesno\"}}]",
                    "empty => \"{\\n  \\\"kind\\\": \\\"pymep-cobie-rules\\\", \\n  \\\"params\\\": {}, \\n  \\\"rules\\\": [], \\n  \\\"version\\\": 1\\n}\"",
                    "none => \"{\\n  \\\"kind\\\": \\\"pymep-cobie-rules\\\", \\n  \\\"params\\\": {}, \\n  \\\"rules\\\": [], \\n  \\\"version\\\": 1\\n}\"",
                    "from \"{not json\" !! ValueError: \"not JSON: Expecting property name enclosed in double quotes: line 1 column 2 (char 1)\"",
                    "from \"{\\\"kind\\\": \\\"pymep-drainage-edits\\\"}\" !! ValueError: \"not a pyMEP COBie rule set (kind must be 'pymep-cobie-rules')\"",
                    "from \"[]\" !! ValueError: \"not a pyMEP COBie rule set (kind must be 'pymep-cobie-rules')\"",
                    "from \"5\" !! ValueError: \"not a pyMEP COBie rule set (kind must be 'pymep-cobie-rules')\"",
                    "from \"\" !! ValueError: \"not JSON: No JSON object could be decoded\"",
                    "from \"{\\\"kind\\\": \\\"pymep-cobie-rules\\\"}\" => [[], {}]",
                    "from \"{\\\"kind\\\": \\\"pymep-cobie-rules\\\", \\\"rules\\\": {\\\"a\\\": 1}, \\\"params\\\": [1]}\" => [[], {}]",
                    "from \"{\\\"kind\\\": \\\"pymep-cobie-rules\\\", \\\"rules\\\": 5}\" !! TypeError: \"iteration over non-sequence of type int\"",
                    "from \"{\\\"kind\\\": \\\"pymep-cobie-rules\\\", \\\"rules\\\": [{\\\"name\\\": \\\"n\\\", \\\"values\\\": {\\\"a\\\": 1, \\\"b\\\": 2.5, \\\"c\\\": true, \\\"d\\\": null}}], \\\"params\\\": {\\\"a\\\": {\\\"kind\\\": \\\"type\\\"}}}\" => [[{\"categories\": [], \"enabled\": true, \"family\": \"\", \"name\": \"n\", \"regex\": false, \"system\": \"\", \"type\": \"\", \"uniclass\": {\"EF\": {\"code\": \"\", \"title\": \"\"}, \"Pr\": {\"code\": \"\", \"title\": \"\"}, \"Ss\": {\"code\": \"\", \"title\": \"\"}}, \"values\": {\"a\": \"1\", \"b\": \"2.5\", \"c\": \"True\", \"d\": \"\"}}], {\"a\": {\"kind\": \"type\"}}]",
                }
            },
            // J csv
            {
                "J", new[]
                {
                    "0 => [[\"Pr_65\", \"Pipes, ducts and cables\"], [\"Pr_65_52\", \"Pipework\"], [\"Pr_65_52_63\", \"Polyethylene pipes\"]]",
                    "1 => []",
                    "2 => [[\"Ss_50\", \"Drainage systems\"]]",
                    "3 => [[\"Pr_1\", \"One\"], [\"Pr_2\", \"Two \\\"quoted\\\"\"], [\"Pr_4\", \"Four\"]]",
                    "4 => [[\"Pr_65\", \"Pipes\"]]",
                    "5 => [[\"Pr_65\", \"Pipes\"], [\"Ss_1\", \"\"]]",
                    "6 => [[\"Pr_1\", \"One\"]]",
                    "7 => [[\"pr_1\", \"b\"], [\"EF_3_\", \"g\"], [\"ss_50\", \"h\"], [\"Zz_1\", \"i\"]]",
                    "8 => [[\"Pr_1\", \"multi\\nline\"], [\"Pr_2\", \"Two\"]]",
                    "9 => []",
                    "10 => []",
                    "11 => []",
                    "12 => []",
                    "13 => [[\"Pr_1\", \"One\"]]",
                    "14 => [[\"Pr_9\", \"a,b\"], [\"Pr_10\", \"spaced\"]]",
                }
            },
            // K tables
            {
                "K", new[]
                {
                    "table => {\"EF_50_30\": \"Drainage functions\", \"Pr_20\": \"Structural PIPE products\", \"Pr_65\": \"Pipes, ducts and cables\", \"Pr_65_52\": \"Pipework\", \"Pr_65_52_63\": \"Polyethylene pipes\", \"Ss_50\": \"Drainage systems\", \"ef_1\": \"lower ef\", \"ss_2\": \"lower ss\"}",
                    "axis Pr => [[\"Pr_20\", \"Structural PIPE products\"], [\"Pr_65\", \"Pipes, ducts and cables\"], [\"Pr_65_52\", \"Pipework\"], [\"Pr_65_52_63\", \"Polyethylene pipes\"]]",
                    "axis Ss => [[\"Ss_50\", \"Drainage systems\"], [\"ss_2\", \"lower ss\"]]",
                    "axis EF => [[\"EF_50_30\", \"Drainage functions\"]]",
                    "axis Ef => [[\"ef_1\", \"lower ef\"]]",
                    "axis pr => []",
                    "axis  => []",
                    "axis none => []",
                    "search \"\" 60 => [[\"Pr_20\", \"Structural PIPE products\"], [\"Pr_65\", \"Pipes, ducts and cables\"], [\"Pr_65_52\", \"Pipework\"], [\"Pr_65_52_63\", \"Polyethylene pipes\"]]",
                    "search \"pr_65_52\" 60 => [[\"Pr_65_52\", \"Pipework\"], [\"Pr_65_52_63\", \"Polyethylene pipes\"]]",
                    "search \"polyethylene pipes\" 60 => [[\"Pr_65_52_63\", \"Polyethylene pipes\"]]",
                    "search \"  PIPE  duct \" 60 => [[\"Pr_20\", \"Structural PIPE products\"], [\"Pr_65\", \"Pipes, ducts and cables\"]]",
                    "search \"65 52\" 60 => [[\"Pr_65_52\", \"Pipework\"], [\"Pr_65_52_63\", \"Polyethylene pipes\"]]",
                    "search \"zzz\" 60 => []",
                    "search \"\" 2 => [[\"Pr_20\", \"Structural PIPE products\"], [\"Pr_65\", \"Pipes, ducts and cables\"]]",
                    "search \"\" 1 => [[\"Pr_20\", \"Structural PIPE products\"]]",
                    "search \"\" 0 => [[\"Pr_20\", \"Structural PIPE products\"]]",
                    "search \"pipe\" 1 => [[\"Pr_20\", \"Structural PIPE products\"]]",
                    "search null 60 => [[\"Pr_20\", \"Structural PIPE products\"], [\"Pr_65\", \"Pipes, ducts and cables\"], [\"Pr_65_52\", \"Pipework\"], [\"Pr_65_52_63\", \"Polyethylene pipes\"]]",
                    "search \"Pr_65 pipe\" 60 => [[\"Pr_65\", \"Pipes, ducts and cables\"], [\"Pr_65_52\", \"Pipework\"], [\"Pr_65_52_63\", \"Polyethylene pipes\"]]",
                    "search \"pr_20 x\" 60 => []",
                    "search \"PR_\" 60 => [[\"Pr_20\", \"Structural PIPE products\"], [\"Pr_65\", \"Pipes, ducts and cables\"], [\"Pr_65_52\", \"Pipework\"], [\"Pr_65_52_63\", \"Polyethylene pipes\"]]",
                    "search none => []",
                    "search unsorted => [[\"Pr_1\", \"A\"], [\"Pr_1\", \"a\"], [\"Pr_2\", \"b\"]]",
                    "title \"Pr_65_52\" => \"Pipework\"",
                    "title \" Pr_65_52 \" => \"Pipework\"",
                    "title \"nope\" => \"\"",
                    "title null => \"\"",
                    "title \"\" => \"\"",
                    "title none => \"\"",
                    "table_of \"Pr_65_52_63\" => \"Pr\"",
                    "table_of \"ss_50\" => \"Ss\"",
                    "table_of \"EF_50_30\" => \"EF\"",
                    "table_of \"junk\" => \"\"",
                    "table_of \"ef_1\" => \"Ef\"",
                    "table_of \"eF_1\" => \"EF\"",
                    "table_of \" Pr_1 \" => \"Pr\"",
                    "table_of \"Pr\" => \"\"",
                    "table_of \"Pr_\" => \"\"",
                    "table_of \"P_1\" => \"\"",
                    "table_of \"Pr_1\\n\" => \"Pr\"",
                    "table_of null => \"\"",
                    "table_of 5 => \"\"",
                    "table_of \"PR_1\" => \"PR\"",
                }
            },
            // L check
            {
                "L", new[]
                {
                    "rows => [[[3, \"COBie element without a Mark\"], [3, \"COBie element without a Uniclass Pr code\"], [6, \"COBie element without a Uniclass Pr code\"], [6, \"COBie element without a Uniclass Ss code\"], [9, \"COBie element without a Uniclass Pr code\"], [9, \"COBie element without a Uniclass Ss code\"], [1, \"Mark 'A' shared by 3 COBie elements\"], [2, \"Mark 'A' shared by 3 COBie elements\"], [6, \"Mark 'A' shared by 3 COBie elements\"], [9, \"Mark 'B' shared by 2 COBie elements\"], [10, \"Mark 'B' shared by 2 COBie elements\"]], {\"cobie_no\": 1, \"cobie_unset\": 1, \"cobie_yes\": 7, \"elements\": 10, \"issues\": 11}]",
                    "empty => [[], {\"cobie_no\": 0, \"cobie_unset\": 0, \"cobie_yes\": 0, \"elements\": 0, \"issues\": 0}]",
                    "none => [[], {\"cobie_no\": 0, \"cobie_unset\": 0, \"cobie_yes\": 0, \"elements\": 0, \"issues\": 0}]",
                }
            },
            // M load_tables / write_report
            {
                "M", new[]
                {
                    "load => [{\"EF_3\": \"Three\", \"Pr_1\": \"ignored later title\", \"Pr_2\": \"Two\", \"Pr_5\": \"Caf\\u00c3\\u00a9 \\u00e2\\u0080\\u0093 x\", \"Pr_6\": \"Six\", \"Pr_7\": \"Caf\\u00e9 st\\u00e5l \\u0096 x\", \"Ss_1\": \"First ss\", \"Ss_9\": \"Nine\", \"Zz_1\": \"Other\"}, \"5 file(s), 9 code(s) - EF 1, Pr 5, Ss 2, Zz 1 - skipped: d_nohead.csv (no Code / Title columns); e_empty.csv (no Code / Title columns); g_bom.csv (no Code / Title columns)\"]",
                    "load blank => [{}, \"Folder not found: (blank)\"]",
                    "load none => [{}, \"Folder not found: (blank)\"]",
                    "load missing => [{}, \"Folder not found: <TMP>/nope\"]",
                    "load emptydir => [{}, \"0 file(s), 0 code(s)\"]",
                    "load onlybad => [{}, \"0 file(s), 0 code(s) - skipped: z.csv (no Code / Title columns)\"]",
                    "report name ok true",
                    "report bytes \"Id,\\\"A,b\\\",\\\"q\\\"\\\"t\\\"\\r\\n1,x,\\r\\n2.5,\\\"a,b\\\",\\\"say \\\"\\\"hi\\\"\\\"\\\"\\r\\nTrue,\\\"line\\nbreak\\\",\\\"cr\\rx\\\"\\r\\ncaf\\u00c3\\u00a9,, sp \\r\\n\"",
                    "report bad folder => null",
                }
            },
        };
    }
}
