using System;
using System.Collections;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // The design: defaults, numbers, refusals (normalize_design and its helpers).
    public static partial class Bridge
    {
        private static readonly string[] BlankableKeys =
        {
            "height_m", "chord_extension_m", "level_start_m", "level_end_m", "deck_end_m",
            "railing_width_m", "bottom_chord_offset_m",
        };

        private static readonly string[] NumberKeys =
        {
            "panel_length_m", "crossbeam_depth_m", "top_chord_split_m",
            "bottom_chord_split_m", "deck_top_offset_m", "deck_clearance_m",
            "floor_thickness_m", "stiffener_gap_m", "stiffener_spacing_m", "railing_inset_m",
            "brace_end_offset_m", "bottom_chord_depth_m", "bottom_chord_cutback_m",
            "top_chord_cutback_m",
        };

        private static readonly string[] WholeKeys = { "panels", "stiffeners_across", "stringers_across", "brace_bays" };

        private static bool IsKey(object v, (string key, string label)[] options)
        {
            var s = v as string;
            if (s == null) return false;
            foreach (var o in options)
                if (o.key == s) return true;
            return false;
        }

        /// <summary>
        /// A full design dict from a partial one: defaults filled, numbers as
        /// floats, counts as ints. ValueError when a value cannot work.
        /// </summary>
        public static JObj NormalizeDesign(JObj d)
        {
            var o = new JObj();
            if (d == null) d = new JObj();
            foreach (var kv in DEFAULTS)
            {
                object given;
                o[kv.Key] = (d.TryGetValue(kv.Key, out given) && given != null) ? given : kv.Value;
            }
            // an explicit blank on an optional value means "blank", not "the default"
            foreach (string k in BlankableKeys)
            {
                object given;
                if (d.TryGetValue(k, out given) && given == null) o[k] = null;
            }
            if (!IsKey(o["truss"], TRUSSES))
                throw new ValueError(Py.Fmt("unknown truss type '{0}'", o["truss"]));
            if (!IsKey(o["bracing"], BRACINGS))
                throw new ValueError(Py.Fmt("unknown bracing '{0}'", o["bracing"]));
            foreach (string k in new[] { "top_chord_end", "bottom_chord_end" })
            {
                if (!IsKey(o[k], CHORD_ENDS))
                {
                    var names = new List<string>();
                    foreach (var c in CHORD_ENDS) names.Add(c.key);
                    throw new ValueError(Py.Fmt("'{0}' must be one of {1}", k, string.Join(", ", names)));
                }
            }
            o["truss_plane"] = "centre";      // the side frames are always on the post centres
            if (!Eq(o["stiffener_mode"], "spacing") && !Eq(o["stiffener_mode"], "count"))
                throw new ValueError("stiffener_mode must be 'spacing' or 'count'");
            foreach (string k in NumberKeys)
            {
                double f;
                if (!Py.TryFloat(o[k], out f)) throw new ValueError(Py.Fmt("'{0}' must be a number", k));
                o[k] = f;
            }
            foreach (string k in BlankableKeys)
            {
                if (o[k] != null)
                {
                    double f;
                    if (!Py.TryFloat(o[k], out f)) throw new ValueError(Py.Fmt("'{0}' must be a number or blank", k));
                    o[k] = f;
                }
            }
            foreach (string k in WholeKeys)
            {
                double f;
                // int(round(nan)) is a ValueError, so it lands here; int(round(inf)) is an
                // OverflowError the Python does not catch either
                if (!Py.TryFloat(o[k], out f) || double.IsNaN(f))
                    throw new ValueError(Py.Fmt("'{0}' must be a whole number", k));
                o[k] = IntFromFloat(Py.Round(f));
            }
            if (o["plan_bays"] != null)
            {
                double f;
                if (!Py.TryFloat(o["plan_bays"], out f) || double.IsNaN(f))
                    throw new ValueError("'plan_bays' must be a whole number or blank");
                o["plan_bays"] = Math.Max(1L, IntFromFloat(Py.Round(f)));
            }
            if (!Eq(o["panel_mode"], "length") && !Eq(o["panel_mode"], "count") && !Eq(o["panel_mode"], "angle"))
                throw new ValueError("panel_mode must be 'length', 'count' or 'angle'");
            {
                double f;
                if (!Py.TryFloat(o["brace_angle_deg"], out f)) throw new ValueError("'brace_angle_deg' must be a number");
                o["brace_angle_deg"] = f;
            }
            double angle = (double)o["brace_angle_deg"];
            if (!(5.0 <= angle && angle <= 85.0))
                throw new ValueError("the diagonal angle must be between 5 and 85 degrees");
            if ((double)o["panel_length_m"] <= 0 || (long)o["panels"] < 1)
                throw new ValueError("panel length must be positive and panels at least 1");
            if (o["height_m"] != null && (double)o["height_m"] <= 0)
                throw new ValueError("the truss height must be positive");
            if ((double)o["floor_thickness_m"] < 0 || (double)o["deck_clearance_m"] < 0)
                throw new ValueError("floor thickness and deck clearance cannot be negative");
            if ((double)o["top_chord_split_m"] < 0 || (double)o["bottom_chord_split_m"] < 0)
                throw new ValueError("a chord split length cannot be negative");
            if ((double)o["stiffener_spacing_m"] < 0)
                throw new ValueError("the stiffener spacing cannot be negative");
            if ((double)o["brace_end_offset_m"] < 0)
                throw new ValueError("the end diagonal clearance cannot be negative");
            if ((double)o["bottom_chord_cutback_m"] < 0 || (double)o["top_chord_cutback_m"] < 0)
                throw new ValueError("a chord cutback cannot be negative");
            if (o["railing_width_m"] != null && (double)o["railing_width_m"] <= 0)
                throw new ValueError("the railing width must be positive (or blank for the deck less the inset)");
            foreach (string k in new[] { "top_chord_pieces", "bottom_chord_pieces" })
                o[k] = NormPieces(k, o[k]);
            o["stiffeners_across"] = Math.Max(0L, (long)o["stiffeners_across"]);
            o["stringers_across"] = Math.Max(0L, (long)o["stringers_across"]);
            o["brace_bays"] = Math.Max(1L, (long)o["brace_bays"]);
            o["end_posts"] = Py.Truthy(o["end_posts"]);
            o["split_x"] = Py.Truthy(o["split_x"]);
            o["brace_mirror_span"] = Py.Truthy(o["brace_mirror_span"]);
            o["brace_mirror_across"] = Py.Truthy(o["brace_mirror_across"]);
            o["types"] = DictOf(o["types"]);
            return o;
        }

        /// <summary>
        /// _norm_pieces: a chord's piece list - lengths in metres from the start
        /// of the chord, with None for the one variable piece that takes
        /// whatever is left (the last piece when none is marked). [] is one
        /// piece. The result holds doubles and nulls.
        /// </summary>
        public static JArr NormPieces(string name, object value)
        {
            var text = value as string;
            if (value == null || (text != null && text.Length == 0)) return new JArr();
            // list(value): a list as it is, a text letter by letter, a dict by its keys
            List<object> items;
            try
            {
                items = ItemsOf(value);
            }
            catch (InvalidCastException)
            {
                throw new ValueError(Py.Fmt("'{0}' must be a list of lengths", name));
            }
            var result = new JArr();
            int blanks = 0;
            foreach (object v in items)
            {
                var s = v as string;
                if (v == null || (s != null && s.Length == 0))
                {
                    result.Add(null);
                    blanks++;
                    continue;
                }
                double f;
                if (!Py.TryFloat(v, out f)) throw new ValueError(Py.Fmt("'{0}' must be a list of lengths", name));
                if (f <= 0) throw new ValueError(Py.Fmt("'{0}': every typed piece must be longer than 0", name));
                result.Add(f);
            }
            if (blanks > 1) throw new ValueError(Py.Fmt("'{0}': only one piece can be the variable one", name));
            if (blanks == 0) result.Add(null);
            return result.Count > 1 ? result : new JArr();
        }

        /// <summary>The text JSON gives a dict key that is not a str.</summary>
        private static string KeyText(object key, int index)
        {
            var s = key as string;
            if (s != null) return s;
            if (key == null) return "null";
            if (key is bool) return (bool)key ? "true" : "false";
            if (key is double) return Py.ReprFloat((double)key);
            if (key is long || key is int) return Py.Str(key);
            throw new InvalidCastException("unhashable type: '" + TypeName(key) + "' (dictionary update sequence element #"
                                           + index.ToString(Py.Inv) + ")");
        }

        /// <summary>
        /// dict(x or {}): a copy of a mapping; a sequence of (key, value) pairs
        /// builds one too - ValueError / TypeError (InvalidCastException) for
        /// anything else, as Python has it.
        /// </summary>
        private static JObj DictOf(object value)
        {
            if (!Py.Truthy(value)) return new JObj();
            var map = value as IEnumerable<KeyValuePair<string, object>>;
            if (map != null) return new JObj(map);
            var res = new JObj();
            int i = 0;
            // a text is walked letter by letter, and one letter is no (key, value) pair
            foreach (object item in ItemsOf(value))
            {
                List<object> pair = ItemsOf(item);
                if (pair.Count != 2)
                    throw new ValueError(
                        Py.Fmt("dictionary update sequence element #{0} has bad length; 2 is required", i));
                res[KeyText(pair[0], i)] = pair[1];
                i++;
            }
            return res;
        }
    }
}
