#!/usr/bin/env python3
"""Regenerates tests/DCForge.Tests/PileSequenceDifferentialTests.cs.

Every expected value is computed here by the Python original (pyMEP's
lib/pymep_pile_sequence.py) and the same input is spelled out as C# for
the port to recompute:

    python3 tools/gen_pile_sequence_tests.py <pyMEP>/pyMEP.extension/lib

A result is compared as JSON text (lists only), a long one by its
SHA-256; whole preview pages are compared character for character.
The random scenarios are seeded.
"""
import hashlib
import json
import os
import random
import sys

sys.path.insert(0, sys.argv[1])
import pymep_pile_sequence as PS  # noqa: E402

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "tests", "DCForge.Tests",
                   "PileSequenceDifferentialTests.cs")
LITERAL_MAX = 420       # a longer expected text is compared by its digest
WIDTH = 118


# ----------------------------------------------------------------------------
# C# spelling
# ----------------------------------------------------------------------------
def cs_str(s):
    if s is None:
        return "null"
    out = []
    for ch in s:
        o = ord(ch)
        if ch == "\\":
            out.append("\\\\")
        elif ch == '"':
            out.append('\\"')
        elif ch == "\n":
            out.append("\\n")
        elif ch == "\r":
            out.append("\\r")
        elif ch == "\t":
            out.append("\\t")
        elif o < 32 or o > 126:
            assert o <= 0xFFFF, ch
            out.append("\\u%04x" % o)
        else:
            out.append(ch)
    return '"' + "".join(out) + '"'


def chunks(s, width=100):
    """s cut into pieces of at most width characters: after a line break
    where there is one, else after a tag, a comma or a space."""
    out = []
    i = 0
    while i < len(s):
        j = min(len(s), i + width)
        nl = s.find("\n", i, j)
        if nl >= 0 and nl + 1 < len(s):
            j = nl + 1
        elif j < len(s):
            for sep in (">", ", ", " "):
                k = s.rfind(sep, i + width // 2, j)
                if k >= 0:
                    j = k + len(sep)
                    break
        out.append(s[i:j])
        i = j
    return out


def cs_text(s, indent, width=100):
    """A long string as concatenated literals, one per line."""
    if s is None:
        return "null"
    if not s:
        return '""'
    return (" +\n" + indent).join(cs_str(c) for c in chunks(s, width))


def split_commas(code):
    """code cut after every ', ' that is not inside a string literal."""
    parts = []
    cur = []
    in_str = False
    i = 0
    while i < len(code):
        ch = code[i]
        cur.append(ch)
        if in_str:
            if ch == "\\":
                i += 1
                cur.append(code[i])
            elif ch == '"':
                in_str = False
        elif ch == '"':
            in_str = True
        elif ch == "," and code[i + 1:i + 2] == " ":
            parts.append("".join(cur))
            cur = []
            i += 1
        i += 1
    parts.append("".join(cur))
    return parts


def wrap(code, indent, first=0):
    """code broken after commas into lines of at most WIDTH characters;
    first = the columns already taken on the first line."""
    lines = []
    cur = ""
    room = WIDTH - first
    for part in split_commas(code):
        if not cur:
            cur = part
        elif len(cur) + 1 + len(part) <= room:
            cur += " " + part
        else:
            lines.append(cur)
            cur = part
            room = WIDTH - len(indent)
    lines.append(cur)
    return ("\n" + indent).join(lines)


def cs_bool(b):
    return "true" if b else "false"


def cs_longs(xs):
    if xs is None:
        return "null"
    return "N(" + ", ".join("%d" % x for x in xs) + ")"


def cs_ints(xs):
    return "new int[] { " + ", ".join("%d" % x for x in xs) + " }" if xs else "new int[0]"


def cs_strs(xs):
    return "new string[] { " + ", ".join(cs_str(x) for x in xs) + " }" if xs else "new string[0]"


def cs_bounds(b):
    if b is None:
        return "null"
    return "(%dL, %dL)" % (b[0], b[1])


def cs_float(x):
    r = repr(float(x))
    assert "inf" not in r and "nan" not in r
    return r


# inputs used by several cases become static fields of the test class
FIELDS = []         # (name, C# type, C# initialiser)
FIELD_OF = {}       # id(python object) -> field name


def field(name, obj, cs_type, cs_init):
    FIELDS.append((name, cs_type, cs_init))
    FIELD_OF[id(obj)] = name
    return obj


def lit_marks(items):
    return "M(" + ", ".join("(%d, %s)" % (i, cs_str(m)) for i, m in items) + ")"


def cs_marks(items):
    return FIELD_OF.get(id(items)) or lit_marks(items)


def marks(name, items):
    return field(name, items, "List<(long id, string mark)>", lit_marks(items))


def lit_points(pts):
    return "Pt(" + ", ".join("(%d, %s, %s)" % (i, cs_float(x), cs_float(y)) for i, (x, y) in pts.items()) + ")"


def cs_points(pts):
    if pts is None:
        return "null"
    return FIELD_OF.get(id(pts)) or lit_points(pts)


def points(name, pts):
    return field(name, pts, "Dictionary<long, (double x, double y)>", lit_points(pts))


def lit_ignored(ignored):
    return "Ig(" + ", ".join("(%d, %s, %s)" % (g["id"], cs_str(g["mark"]), cs_str(g["reason"]))
                             for g in ignored) + ")"


def cs_ignored(ignored):
    if ignored is None:
        return "null"
    return FIELD_OF.get(id(ignored)) or lit_ignored(ignored)


def ignored_marks(name, ignored):
    return field(name, ignored, "List<PS.IgnoredMark>", lit_ignored(ignored))


def lit_rows(rows):
    def one(r):
        return "(%s, %s, %s, %s, %dL, %s, %s)" % (
            "null" if r["id"] is None else "%dL" % r["id"], cs_str(r["old"]), cs_str(r["new"]),
            "null" if r["number_old"] is None else "%dL" % r["number_old"], r["number_new"], cs_str(r["kind"]),
            cs_bool(r["duplicate"]))
    return "R(" + ", ".join(one(r) for r in rows) + ")"


def cs_rows(rows):
    return FIELD_OF.get(id(rows)) or lit_rows(rows)


def lit_meta(meta):
    return "Meta(" + ", ".join("(%s, %s)" % (cs_str(k), cs_str(v)) for k, v in meta) + ")"


def cs_meta(meta):
    if meta is None:
        return "null"
    return FIELD_OF.get(id(meta)) or lit_meta(meta)


def cs_taken(taken):
    if taken is None:
        return "null"
    return "Tk(" + ", ".join("(%d, %s)" % (k, cs_longs(sorted(taken[k]))) for k in sorted(taken)) + ")"


def cs_dups(d):
    return "Dp(" + ", ".join("(%dL, %d)" % (k, d[k]) for k in sorted(d)) + ")"


def cs_entries(key, items):
    """The entries of one prefix group of group_marks(items); key None = no entries."""
    if key is None:
        return "NoEntries()"
    return "E(%s, %s)" % (cs_str(key), cs_marks(items))


def py_entries(key, items):
    if key is None:
        return []
    return PS.group_marks(items)[0][key]


def cs_marks_ignored(items):
    """The ignored marks of group_marks(items); None = none passed."""
    if items is None:
        return "null"
    return "I(%s)" % cs_marks(items)


def py_ignored(items):
    return PS.group_marks(items)[1] if items is not None else None


# ----------------------------------------------------------------------------
# results as JSON lists (mirrored by the helpers of the test class below)
# ----------------------------------------------------------------------------
def c_parsed(p):
    return None if p is None else [p["prefix"], p["number"], p["width"], p["suffix"]]


def c_entry(e):
    return [e["id"], e["mark"], e["prefix"], e["number"], e["width"], e["suffix"]]


def c_groups(res):
    groups, ignored = res
    return [[[k, [c_entry(e) for e in groups[k]]] for k in sorted(groups)],
            [[g["id"], g["mark"], g["reason"]] for g in ignored]]


def c_pairs(d):
    return [[k, d[k]] for k in sorted(d)]


def c_nums(xs):
    xs = list(xs)
    if len(xs) > 40:
        return ["n", len(xs), xs[0], xs[-1], sum(xs)]
    return xs


def c_summary(s):
    return [s["count"], s["low"], s["high"], c_nums(s["gaps"]), c_pairs(s["duplicates"])]


def c_rows(rows):
    return [[r["id"], r["old"], r["new"], r["number_old"], r["number_new"], r["changed"],
             r["kind"], r["duplicate"]] for r in rows]


def c_plan(p):
    return [c_rows(p["rows"]), p["filled"], p["freed"], p["renamed"], p["suffixed"],
            c_pairs(p["duplicates_before"]), c_pairs(p["duplicates_after"]), p["gaps_after"]]


def c_numplan(p):
    return [c_rows(p["rows"]), p["assigned"], p["top_before"], p["below_top"], p["above_top"],
            p["numbered"], p["renamed"], p["suffixed"], p["filled"], p["freed"],
            c_pairs(p["duplicates_before"]), c_pairs(p["duplicates_after"]), p["gaps_after"]]


def expect(fn):
    """The text of fn()'s result, or of the ValueError it raises."""
    try:
        return json.dumps(fn())
    except ValueError as ex:
        return u"ValueError: {0}".format(ex)


def sha(text):
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


# ----------------------------------------------------------------------------
# the cases
# ----------------------------------------------------------------------------
FACTS = []       # (method name, [C# statements])
IND = u"            "


def fact(name):
    lines = []
    FACTS.append((name, lines))

    def add(expected, cs_expr, keep=False):
        """One case; keep = spell a long expected text out instead of its digest."""
        if len(expected) > LITERAL_MAX and not keep:
            head = "c.Sha(%s, %d," % (cs_str(sha(expected)[:16]), len(expected))
        elif len(expected) > 96:
            head = "c.Eq(" + cs_text(expected, IND + "     ") + ","
        else:
            head = "c.Eq(%s," % cs_str(expected)
        one = "%s () => %s);" % (head, cs_expr)
        if "\n" not in head and len(IND) + len(one) <= WIDTH:
            lines.append(one)
            return
        pad = IND + "     " if head.startswith("c.Eq") else IND + "      "
        lines.append("%s\n%s() => %s);" % (head, pad, wrap(cs_expr, pad + "      ", len(pad) + 6)))
    return add


rnd = random.Random(20261216)

# -- parse_mark ---------------------------------------------------------------
add = fact("Parse_mark_matches_python")
for m in ["P1604", "P1604-1", "p0012", "1604", "TP-07", " P 1604 ", "P1604 A", "ABC", "", None,
          "P-12-3", "P_7", "P.7", "P 7", "AB CD 12", "P12Q34", "12-34", "007", "P1604\n", "\tP9 ",
          "P1.5", "P--1", "P 1 2", "x1x", "P1604-01", "P1604 - 1", "P001604", "1", "0", "P0", "-5",
          "_9", ". 3", "P123456789012345678", "P1604 ", "  42  ", "Pile", "P1604\tB ", "P1604/2",
          "p1604a", "P1604-A", "TP1607-2", "P1607 - 12", "P1607--3", "P1607-3-4", "Q-0001", "ZZ.99x",
          "P1604\n\n", "P\n1604", "P16 04", "abc123def456", "P+1", "1604P", "P1604.", "P1604-",
          u"P 1604", u"P١٢", u"P1604 ", u"é1604", "P1604\r\n", "PILE-12",
          "p-1_2", "P1 P2", "000", "P0000", "9" * 18, "P" + "0" * 17 + "7"]:
    add(expect(lambda: c_parsed(PS.parse_mark(m))), "Parsed(PS.ParseMark(%s))" % cs_str(m))

# -- format_mark ----------------------------------------------------------------
add = fact("Format_mark_matches_python")
for prefix, number, width in [("P", 1605, 4), ("P", 13, 4), ("P", 13, 2), ("P", 13, 1), ("P", 13, 0), ("P", 0, 0),
                              ("P", 0, 3), ("p", 7, 6), ("TP-", 9, 2), ("TP-", 100, 2), ("", 5, 4), (None, 5, 4),
                              (None, 0, 1), ("P ", 12, 3), ("x_", 10000, 4), ("P", -5, 1), ("P", -5, 4), ("", -5, 2),
                              ("P", 999999999999999999, 4), ("P", 999999999999999999, 18), ("P", 1, 19),
                              ("P", 1605, -3)]:
    add(expect(lambda: PS.format_mark(prefix, number, width)),
        "PS.FormatMark(%s, %dL, %d)" % (cs_str(prefix), number, width))

# -- parse_numbers ----------------------------------------------------------------
add = fact("Parse_numbers_matches_python")
for t in ["1605, 1606", "P1606 p1605 1605", "1605-1608", "P1608-P1606;1", "", None, "  ", "1605, next",
          "1-99999", "5-5", "10-7", "1;2;;3", ",,1", "1,", "a", "P", "12-", "-12", "1--2", "1 - 2",
          "100-5100", "0-5001", "0-5000", "1e5", "P1605,P1607-P1609", "1.5", " 7 ", "7\n8\t9", "1,2;3 4",
          "P12-Q14", "12-14-16", "a1b2c3", "1605,,;; 1606", "3-1, 2-4", "0", "00012", "0007-0009",
          "x-y", "1-", "p", "5 next 6", "1605 - 1608", "9,9,9", "2-2,2", "65536-65540", "1_2", "(3)",
          u"1605, 1606", u"١٢", "123456789012345678", "999999999999999990-999999999999999999"]:
    add(expect(lambda: c_nums(PS.parse_numbers(t))), "Nums(PS.ParseNumbers(%s))" % cs_str(t))

# -- group_marks ------------------------------------------------------------------
add = fact("Group_marks_matches_python")
for items in [
    [(1, "P1604"), (2, "p1606"), (3, "TP01"), (4, "P1604-1"), (5, "Pile"), (6, ""), (7, None)],
    [],
    [(10, "1"), (11, "2"), (12, " 3 "), (13, "P-4"), (14, "p_5"), (15, "P.6"), (16, "P 7")],
    [(5000000000, "P1001"), (2, "TP-1001"), (3, "tp-1002"), (4, "Tp 1003"), (1, "P1001")],
    [(1, "P1604 A"), (2, "P1604-1"), (3, "P1604 - 1"), (4, "<b>&\"x\""), (5, "P1&2"), (6, "A1"), (7, "a 2")],
    [(3, "P0012"), (2, "P13"), (1, "p014"), (9, "P0012"), (8, "P12")],
    [(1, "X9"), (2, "x10"), (3, "X 11"), (4, "X-12"), (5, "x_13"), (6, "X.14"), (7, "X--15")],
]:
    add(expect(lambda: c_groups(PS.group_marks(items))), "Groups(PS.GroupMarks(%s))" % cs_marks(items), keep=True)

# -- taken_suffixes ------------------------------------------------------------------
add = fact("Taken_suffixes_matches_python")
SUFFIXED = ignored_marks("Suffixed", [
    {"id": 1, "mark": "P1607-1", "reason": "suffix '-1'"}, {"id": 2, "mark": "p1607-3", "reason": "suffix '-3'"},
    {"id": 3, "mark": "TP1607-2", "reason": "suffix '-2'"}, {"id": 4, "mark": "P1607-A", "reason": "suffix '-A'"}])
SUFFIXED_ODDLY = ignored_marks("SuffixedOddly", [
    {"id": 1, "mark": "1607-1", "reason": "x"}, {"id": 2, "mark": "1607-01", "reason": "x"},
    {"id": 3, "mark": "1608-12", "reason": "x"}, {"id": 4, "mark": "Pile", "reason": "no number"},
    {"id": 5, "mark": "", "reason": "no number"}, {"id": 6, "mark": "P-1607-2", "reason": "x"},
    {"id": 7, "mark": "P 1607 -2", "reason": "x"}, {"id": 8, "mark": "P1607- 2", "reason": "x"},
    {"id": 9, "mark": "P1607-2-3", "reason": "x"}, {"id": 10, "mark": "P1607-2 ", "reason": "x"},
    {"id": 11, "mark": None, "reason": "x"}])
for ig in [SUFFIXED, SUFFIXED_ODDLY, [], None]:
    for key in ["P", "p", "", None, "TP", "P-"]:
        add(expect(lambda: [[k, sorted(v)] for k, v in sorted(PS.taken_suffixes(ig, key).items())]),
            "Taken(PS.TakenSuffixes(%s, %s))" % (cs_ignored(ig), cs_str(key)))

# -- _dominant ------------------------------------------------------------------------
add = fact("Dominant_matches_python")
for vals in [[], ["P"], ["p", "P"], ["P", "p"], ["p", "P", "p"], ["b", "a", "c", "a", "b"], ["", "P", ""],
             ["TP-", "TP", "TP-", "TP"], ["P ", "P", "P "], ["z", "y", "x"], ["A", "a", "B", "b", "B", "a"]]:
    add(expect(lambda: PS._dominant(vals)), "PS.Dominant(%s)" % cs_strs(vals))
for vals in [[], [4], [4, 10], [10, 4], [4, 4, 10], [4, 10, 10], [1, 2, 3, 2, 1], [9, 10, 11], [100, 20, 3],
             [5, 5, 4, 4, 3, 3], [2, 1, 2, 1, 10, 10]]:
    add(expect(lambda: PS._dominant(vals)), "PS.Dominant(%s)" % cs_ints(vals))

# -- sequence_summary / split_sets / labels ----------------------------------------------
add = fact("Summaries_sets_and_labels_match_python")
for key, items in [
    ("P", [(1, "P1"), (2, "P2"), (3, "P2"), (4, "P5")]),
    (None, []),
    ("P", [(1, "P1001"), (2, "P1002"), (3, "P2001"), (4, "P2003"), (5, "P6001")]),
    ("P", [(1, "P7")]),
    ("P", [(1, "P7"), (2, "p7"), (3, "P 7"), (4, "P07"), (5, "P007")]),
    ("", [(1, "5"), (2, "15"), (3, "25"), (4, "125"), (5, "0125"), (6, "9")]),
    ("TP-", [(1, "TP-09"), (2, "TP-10"), (3, "TP-99"), (4, "TP-100"), (5, "tp-0100"), (6, "TP-100")]),
    ("P", [(1, "P1998"), (2, "P1999"), (3, "P2000"), (4, "P1001"), (5, "P0999"), (6, "P999")]),
    ("X", [(i, "X%d" % n) for i, n in enumerate([3, 9, 10, 11, 30, 31, 99, 100, 101, 250, 999, 1000], 1)]),
    ("P", [(i, "P%04d" % n) for i, n in enumerate([1601, 1602, 1602, 1605, 1605, 1605, 1610, 1620, 1621], 1)]),
]:
    if key is not None:
        items = marks("Seq%d" % (len([f for f in FIELDS if f[0].startswith("Seq")]) + 1), items)
    add(expect(lambda: c_summary(PS.sequence_summary(py_entries(key, items)))),
        "Sum(PS.SequenceSummary(%s))" % cs_entries(key, items))
    add(expect(lambda: [[list(b), [e["id"] for e in ents]] for b, ents in PS.split_sets(py_entries(key, items))]),
        "Sets(PS.SplitSets(%s))" % cs_entries(key, items))
    add(expect(lambda: [PS.set_label(b, ents) for b, ents in PS.split_sets(py_entries(key, items))]),
        "SetLabels(%s)" % cs_entries(key, items), keep=True)
    for label_key in ([key, ""] if key else [key, "Q"]):
        add(expect(lambda: PS.group_label(label_key, py_entries(key, items))),
            "PS.GroupLabel(%s, %s)" % (cs_str(label_key), cs_entries(key, items)))
THREE = marks("Three", [(1, "P3001"), (2, "P3003"), (3, "P3003")])
for b in [(3000, 3999), (0, 9), (0, 99), (-10, -1), (10, 19)]:
    add(expect(lambda: PS.set_label(b, [])), "PS.SetLabel(%s, NoEntries())" % cs_bounds(b))
    add(expect(lambda: PS.set_label(b, py_entries("P", THREE))),
        "PS.SetLabel(%s, %s)" % (cs_bounds(b), cs_entries("P", THREE)))

# -- set_bounds / numbers_set ------------------------------------------------------------
add = fact("Set_bounds_matches_python")
for number, width in [(1604, 4), (2, 1), (2, 0), (0, 0), (0, 4), (7, 4), (9, 1), (10, 1), (10, 2), (12, 3), (99, 2),
                      (100, 2), (999, 3), (1000, 3), (1000, 4), (1999, 4), (2000, 4), (2001, 5), (6350, 4), (9999, 4),
                      (10000, 4), (123456, 4), (123456, 7), (5, 18), (999999999999999999, 4), (999999999999999999, 18),
                      (-1, 1), (-1, 2), (-5, 3), (-10, 2), (-10, 3), (-99, 4), (-100, 3), (-100, 5), (-1604, 4),
                      (-1604, 5), (-1604, 6)]:
    add(expect(lambda: list(PS.set_bounds(number, width))), "B(PS.SetBounds(%dL, %d))" % (number, width))
for nums, width in [([1605, 1606], 4), ([1605, 2001], 4), ([], 4), (None, 4), ([5], 1), ([5, 9], 1), ([5, 10], 1),
                    ([5, 10], 2), ([99, 100], 2), ([99, 100], 3), ([1999, 2000], 4), ([1, 9999], 5),
                    ([1000, 1000, 1001], 0), ([7], 0)]:
    add(expect(lambda: (lambda r: None if r is None else list(r))(PS.numbers_set(nums, width))),
        "Bn(PS.NumbersSet(%s, %d))" % (cs_longs(nums), width))

# -- numbers_to_fill --------------------------------------------------------------------
add = fact("Numbers_to_fill_matches_python")
for typed, gaps, all_gaps in [([], [2, 5], True), (None, [2, 5], True), ([], [2, 5], False), ([5, 2, 2], [2, 5, 7], False),
                              ([2], [2, 5, 7], True), ([9], [], True), ([9], None, True), ([9, 1], [5, 3, 7], True),
                              ([9, 1], [5, 3, 7], False), ([3, 3, 3], [3], True), (None, None, False), ([4], [4], False)]:
    add(expect(lambda: PS.numbers_to_fill(typed, gaps, all_gaps)),
        "L(PS.NumbersToFill(%s, %s, %s))" % (cs_longs(typed), cs_longs(gaps), cs_bool(all_gaps)))


# -- plan_fill / apply_order --------------------------------------------------------------
def fill_case(add, key, items, numbers, bounds=None, suffix=False, taken=None, keep=False):
    def run():
        plan = PS.plan_fill(py_entries(key, items), numbers, bounds=bounds, suffix_duplicates=suffix, taken=taken)
        return [c_plan(plan), [[r["id"], r["new"]] for r in PS.apply_order(plan["rows"])]]
    add(expect(run), "Fill(%s, %s, %s, %s, %s)" % (cs_entries(key, items), cs_longs(numbers), cs_bounds(bounds),
                                                    cs_bool(suffix), cs_taken(taken)), keep=keep)


add = fact("Plan_fill_matches_python")
BRIEF = marks("Brief", [(1, "P1604"), (2, "P1607"), (3, "P1608"), (4, "P1608"), (5, "P1609"), (6, "P1610")])
PADDED = marks("Padded", [(1, "P0012"), (2, "P13"), (3, "p014"), (4, "P0012"), (5, "P12")])
BARE = marks("Bare", [(1, "5"), (2, "07"), (3, "9"), (4, "9")])
fill_case(add, "P", BRIEF, [1605, 1606], keep=True)
fill_case(add, "P", BRIEF, [1605, 1606], suffix=True, keep=True)
fill_case(add, "P", BRIEF, [1606, 1605, 1605], bounds=(1000, 1999))
fill_case(add, "P", BRIEF, [1605], bounds=(1000, 1999), suffix=True, taken={1607: {1, 2}, 1608: {1}}, keep=True)
fill_case(add, "P", BRIEF, [], suffix=True, taken={1608: {1, 3}})
fill_case(add, "P", BRIEF, None)
fill_case(add, "P", BRIEF, [1607])
fill_case(add, "P", BRIEF, [1620])
fill_case(add, "P", BRIEF, [1611])
fill_case(add, "P", BRIEF, [2001], bounds=(1000, 1999))
fill_case(add, "P", BRIEF, [999, 1605], bounds=(1000, 1999))
fill_case(add, "P", BRIEF, [1605, 1607, 2001], bounds=(1000, 1999))
fill_case(add, "P", BRIEF, [1600, 1601, 1602, 1603])
fill_case(add, "P", BRIEF, [1])
fill_case(add, None, [], [])
fill_case(add, None, [], [5])
fill_case(add, None, [], [5], bounds=(0, 9))
fill_case(add, None, [], [50], bounds=(0, 9))
fill_case(add, None, [], [], suffix=True)
fill_case(add, "P", [(1, "P1"), (2, "P1")], [])
fill_case(add, "P", [(1, "P1"), (2, "P1")], [], suffix=True)
fill_case(add, "P", [(2, "P1"), (1, "P1")], [], suffix=True)
fill_case(add, "P", [(7, "P3"), (7, "P3"), (5, "P3")], [1, 2], suffix=True, keep=True)
fill_case(add, "P", [(1, "p0009"), (2, "P0011")], [10])
fill_case(add, "P", PADDED, [])
fill_case(add, "P", PADDED, [1], suffix=True)
fill_case(add, "P", PADDED, [11, 10], keep=True)
fill_case(add, "TP-", [(1, "TP-09"), (2, "tp-11"), (3, "Tp-11"), (4, "TP-012")], [10], suffix=True, taken={10: {1}},
          keep=True)
fill_case(add, "", BARE, [6, 8], keep=True)
fill_case(add, "", BARE, [6, 8], suffix=True, taken={7: {1, 2, 3}})
fill_case(add, "P", [(5000000000, "P1001"), (4999999999, "P1001"), (3, "P1003")], [1002], suffix=True, keep=True)
fill_case(add, "P", [(1, "P1"), (2, "P3"), (3, "P4"), (4, "P7")], [2])
fill_case(add, "P", [(1, "P1"), (2, "P3"), (3, "P5"), (4, "P7")], [2, 4, 6])
fill_case(add, "P", [(1, "P10"), (2, "P10"), (3, "P11"), (4, "P12"), (5, "P12"), (6, "P12")], [9], suffix=True,
          taken={9: {2}, 11: {1, 2, 4}, 10: set()})
fill_case(add, "P", [(1, "P2"), (2, "P4")], [3], taken={3: {1}})


def random_fill(add):
    width = rnd.choice([1, 2, 3, 4, 4, 4, 5])
    lead = rnd.randint(1, 9)
    block = 10 ** (width - 1)
    low = lead * block if width > 1 else 0
    high = low + block - 1 if width > 1 else 9
    span = min(block, 40) if width > 1 else 10
    start = rnd.randint(low, max(low, high - span + 1))
    pool = list(range(start, min(high, start + span - 1) + 1))
    count = rnd.randint(1, max(1, min(len(pool), 12)))
    numbers = sorted(rnd.sample(pool, count))
    prefix = rnd.choice(["P", "P", "P", "TP", "", "X-"])
    items = []
    ids = rnd.sample(range(1, 900000), 40)
    for n in numbers:
        for _dup in range(rnd.choice([1, 1, 1, 1, 2, 3])):
            p = prefix
            if p and rnd.random() < 0.2:
                p = p.lower()
            w = width if rnd.random() < 0.9 else width + 1
            items.append((ids.pop(), u"{0}{1}".format(p, str(n).zfill(w))))
    rnd.shuffle(items)
    used = set(numbers)
    gaps = [n for n in range(numbers[0], numbers[-1] + 1) if n not in used]
    kind = rnd.random()
    below = [n for n in range(max(low, numbers[0] - 3), numbers[0])]
    if kind < 0.6:
        cand = gaps + below
        typed = rnd.sample(cand, rnd.randint(0, min(len(cand), 5))) if cand else []
    elif kind < 0.75:
        typed = [rnd.choice(numbers)] + (rnd.sample(gaps, 1) if gaps else [])
    elif kind < 0.9:
        typed = [numbers[-1] + rnd.randint(1, 3)] + (rnd.sample(gaps, 1) if gaps else [])
    else:
        typed = [high + rnd.randint(1, 50)] + (rnd.sample(gaps, 1) if gaps else [])
    rnd.shuffle(typed)
    bounds = (low, high) if rnd.random() < 0.6 else None
    suffix = rnd.random() < 0.5
    taken = None
    if rnd.random() < 0.4:
        taken = {}
        for n in rnd.sample(list(range(numbers[0] - 2, numbers[-1] + 1)), min(3, len(numbers))):
            taken[n] = set(rnd.sample([1, 2, 3, 4, 5], rnd.randint(0, 3)))
    fill_case(add, prefix.strip().upper(), items, typed, bounds=bounds, suffix=suffix, taken=taken)


add = fact("Plan_fill_matches_python_on_random_sets")
for _ in range(40):
    random_fill(add)

# -- order_unmarked -----------------------------------------------------------------------
add = fact("Order_unmarked_matches_python")
FOUR = points("FourPoints", {1: (10.0, 0.0), 2: (0.0, 5.0), 3: (0.0, 9.0), 4: (5.0, 2.0)})
CLOSE = points("ClosePoints", {11: (10.0004, 5.0), 12: (10.0001, 9.0), 13: (-3.25, 9.0), 14: (-3.25, 9.0),
                               15: (7.5, -2.125), 16: (10.0, 5.0), 17: (9.9996, 7.0), 18: (0.0, 0.0), 19: (-0.0, 0.0),
                               20: (123456.789, -98765.4321)})
for ids, pts in [([4, 3, 2, 1, 7], FOUR), ([1, 4], {1: (0.0, 0.0), 4: (0.0, 8.0)}), ([], FOUR), (None, FOUR),
                 ([3, 1, 2], None), ([3, 1, 2], {}), ([20, 19, 18, 17, 16, 15, 14, 13, 12, 11, 99, 5], CLOSE),
                 ([14, 13, 12, 11], CLOSE), ([5000000000, 7, 4999999999], {7: (1.0, 1.0)}), ([2, 2, 1, 1], FOUR),
                 ([19, 18], CLOSE), ([16, 11, 17, 12], CLOSE)]:
    for order in ["placement", "west_east", "north_south"]:
        add(expect(lambda: PS.order_unmarked(ids, pts, order)),
            "L(PS.OrderUnmarked(%s, %s, %s))" % (cs_longs(ids), cs_points(pts), cs_str(order)))
add(expect(lambda: PS.order_unmarked([4, 3, 2, 1, 7], FOUR, "nonsense")),
    "L(PS.OrderUnmarked(N(4, 3, 2, 1, 7), FourPoints, \"nonsense\"))")
add(expect(lambda: PS.order_unmarked([4, 3, 2, 1, 7], FOUR, None)),
    "L(PS.OrderUnmarked(N(4, 3, 2, 1, 7), FourPoints, null))")
add(expect(lambda: PS.order_unmarked([3, 1, 2])), "L(PS.OrderUnmarked(N(3, 1, 2)))")

# -- numbers_in_use ------------------------------------------------------------------------
add = fact("Numbers_in_use_matches_python")
MIXED = marks("Mixed", [(1, "P1601"), (2, "P1603-1"), (3, "P1605"), (4, "TP1604-1"), (5, "p1607-2"), (6, "P2001-1"),
                        (7, "1609-1"), (8, "Pile"), (9, "P1611 x"), (10, "P 1613 -1")])
for key in ["P", "p", "TP", "", None]:
    for bounds in [(1000, 1999), None, (2000, 2999), (1605, 1609)]:
        add(expect(lambda: sorted(PS.numbers_in_use(py_entries("P", MIXED), py_ignored(MIXED), key, bounds))),
            "Sorted(PS.NumbersInUse(%s, %s, %s, %s))" % (cs_entries("P", MIXED), cs_marks_ignored(MIXED), cs_str(key),
                                                         cs_bounds(bounds)))
add(expect(lambda: sorted(PS.numbers_in_use(None))), "Sorted(PS.NumbersInUse(null))")
add(expect(lambda: sorted(PS.numbers_in_use(py_entries("P", MIXED)))),
    "Sorted(PS.NumbersInUse(%s))" % cs_entries("P", MIXED))
add(expect(lambda: sorted(PS.numbers_in_use(None, py_ignored(MIXED)))),
    "Sorted(PS.NumbersInUse(null, %s))" % cs_marks_ignored(MIXED))
add(expect(lambda: sorted(PS.numbers_in_use([], SUFFIXED_ODDLY, "P", (1000, 1999)))),
    "Sorted(PS.NumbersInUse(NoEntries(), SuffixedOddly, \"P\", (1000L, 1999L)))")

# -- numbers_free ----------------------------------------------------------------------------
add = fact("Numbers_free_matches_python")
for k, (used, bounds, count) in enumerate([
        ([1601, 1602, 1605, 1610], (1000, 1999), 3), ([], (3000, 3999), 2), ([7, 9], (0, 9), 0),
        ([1601, 1602, 1605, 1610], (1000, 1999), 8), ([1001, 1002], (1000, 1999), 2), ([], (2000, 2999), 1),
        ([1998], (1000, 1999), 2), ([1997, 1999], (1000, 1999), 1), ([1997, 1999], (1000, 1999), 2),
        ([1601, 2005], (1000, 1999), 1), (None, (0, 9), 3), ([], (0, 9), 9), ([], (0, 9), 10), ([], (5, 5), 1),
        ([], (5, 5), 2), ([5], (5, 5), 1), ([0, 9], (0, 9), 8), ([0, 9], (0, 9), 9), ([3, 7], (0, 9), 4),
        ([3, 7], (0, 9), -1), ([1, 5, 9], (0, 9), -2), ([1999], (1000, 1999), 1), ([1000], (1000, 1999), 2),
        ([1500, 1502, 1504, 1506], (1000, 1999), 2), ([999, 2000], (1000, 1999), 1),
        ([1500, 1502, 1504, 1506], (1000, 1999), 0), ([8, 9], (0, 9), 1), ([8], (0, 9), 2)]):
    for mode in (["above", "gaps", "other"] if k % 5 == 0 else ["above", "gaps"]):
        add(expect(lambda: PS.numbers_free(used, bounds, count, mode)),
            "L(PS.NumbersFree(%s, %s, %d, %s))" % (cs_longs(used), cs_bounds(bounds), count, cs_str(mode)))
add(expect(lambda: PS.numbers_free([4], (0, 9), 2)), "L(PS.NumbersFree(N(4), (0L, 9L), 2))")


# -- plan_numbering / numbering_text ---------------------------------------------------------------
def numbering_case(add, key, items, ids, bounds, mode="above", prefix=u"P", width=4, used=None, keep=False):
    def run():
        plan = PS.plan_numbering(py_entries(key, items), ids, bounds, mode, prefix, width, used)
        return [c_numplan(plan), PS.numbering_text(plan, prefix, width)]
    add(expect(run), "Numbering(%s, %s, %s, %s, %s, %d, %s)" % (
        cs_entries(key, items), cs_longs(ids), cs_bounds(bounds), cs_str(mode), cs_str(prefix), width,
        cs_longs(sorted(used) if used is not None else None)), keep=keep)


add = fact("Plan_numbering_matches_python")
SOME = marks("Some", [(1, "P1601"), (2, "P1602"), (3, "P1605")])
TWICE = marks("Twice", [(1, "P1601"), (2, "P1601"), (3, "P1604"), (4, "p1604"), (5, "P1610")])
ODDS = marks("Odds", [(1, "P1"), (2, "P3"), (3, "P5"), (4, "P7"), (5, "P9")])
numbering_case(add, "P", SOME, [21, 22, 23], (1000, 1999), "gaps", keep=True)
numbering_case(add, "P", SOME, [21, 22, 23], (1000, 1999), "above", keep=True)
numbering_case(add, "P", SOME, [], (1000, 1999), "gaps")
numbering_case(add, "P", SOME, None, (1000, 1999))
numbering_case(add, "P", [(1, "P0012")], [5], (0, 99), "above", u"P", 4)
numbering_case(add, None, [], [9, 8, 7], (3000, 3999), "gaps", u"P", 4)
numbering_case(add, None, [], [9, 8, 7], (3000, 3999), "above", None, 4)
numbering_case(add, None, [], [9], (0, 9), "above", u"", 1)
numbering_case(add, "P", SOME, [21, 22, 23], (1000, 1999), "gaps", u"p", 5, used={1601, 1602, 1603, 1605})
numbering_case(add, "P", SOME, [21, 22, 23], (1000, 1999), "above", u"TP-", 2, used={1601, 1602, 1605, 1998})
numbering_case(add, "P", SOME, [21, 22], (1000, 1999), "above", u"P", 4, used={1601, 1602, 1605, 1998})
numbering_case(add, "P", SOME, [21, 22], (1000, 1999), "gaps", u"P", 4, used={1601, 1602, 1605, 1998})
numbering_case(add, "P", SOME, [21, 22], (1000, 1999), "gaps", u"P", 4, used=set())
numbering_case(add, "P", SOME, [21, 22], (1000, 1999), "above", u"P", 4, used={2500, 999})
numbering_case(add, "P", SOME, [21], (2000, 2999), "gaps", u"P", 4)
numbering_case(add, "P", TWICE, [50, 40, 30, 20, 10, 60, 70], (1000, 1999), "gaps", u"P", 4, keep=True)
numbering_case(add, "P", TWICE, [50, 40, 30, 20, 10, 60, 70], (1000, 1999), "above", u"P", 4)
numbering_case(add, "P", ODDS, [11, 12, 13, 14], (0, 9), "gaps", u"P", 1)
numbering_case(add, "P", ODDS, [11, 12, 13, 14, 15], (0, 9), "gaps", u"P", 1)
numbering_case(add, "P", ODDS, [11], (0, 9), "above", u"P", 1)
numbering_case(add, "P", [(1, "P1"), (2, "P3"), (3, "P5"), (4, "P7"), (5, "P8")], [11, 12], (0, 9), "above", u"P", 1)
numbering_case(add, "P", [(1, "P3"), (2, "P10"), (3, "P11")], [5000000000, 12, 13, 14, 15, 16, 17, 18, 19],
               (0, 99), "gaps", u"P", 2)
add = fact("Plan_numbering_matches_python_on_random_sets")
for _ in range(25):
    width = rnd.choice([2, 3, 4, 4])
    lead = rnd.randint(1, 9)
    block = 10 ** (width - 1)
    low, high = lead * block, lead * block + block - 1
    start = rnd.randint(low, max(low, high - 30))
    pool = list(range(start, min(high, start + 29) + 1))
    numbers = sorted(rnd.sample(pool, rnd.randint(0, min(len(pool), 10))))
    items = []
    ids = rnd.sample(range(1, 900000), 30)
    for n in numbers:
        for _dup in range(rnd.choice([1, 1, 1, 2])):
            items.append((ids.pop(), u"P{0}".format(str(n).zfill(width))))
    rnd.shuffle(items)
    new_ids = [ids.pop() for _i in range(rnd.randint(0, 9))]
    used = None
    if rnd.random() < 0.5:
        used = set(numbers) | set(rnd.sample(pool, rnd.randint(0, min(4, len(pool)))))
        if rnd.random() < 0.3:
            used.add(high)
    numbering_case(add, "P" if items else None, items, new_ids, (low, high), rnd.choice(["above", "gaps"]),
                   rnd.choice([u"P", u"p", u"P-"]), rnd.choice([width, width, width + 1, 1]), used)

# -- _esc -------------------------------------------------------------------------------------------
add = fact("Esc_matches_python")
for text in ["", None, "plain", "<b>", "a & b", 'say "hi"', "it's", "&amp;", "<<>>&&\"\"", "P1604-1",
             u"café <é>", "a\nb", "&lt;"]:
    add(expect(lambda: PS._esc(text)), "PS.Esc(%s)" % cs_str(text))
for n in [0, 7, -3, 5000000000]:
    add(expect(lambda: PS._esc(n)), "PS.Esc(%dL)" % n)


# -- plan_markup -----------------------------------------------------------------------------------
def markup_case(add, key, items, numbers, suffix, pts, keep=False):
    def run():
        plan = PS.plan_fill(py_entries(key, items), numbers, suffix_duplicates=suffix)
        return PS.plan_markup(plan["rows"], pts)
    add(expect(run), "Markup(%s, %s, %s, %s)" % (cs_entries(key, items), cs_longs(numbers), cs_bool(suffix),
                                                 cs_points(pts)), keep=keep)


def row(rid, old, new, number_old, number_new, kind, duplicate=False):
    return {"id": rid, "old": old, "new": new, "number_old": number_old, "number_new": number_new,
            "changed": kind != "kept", "kind": kind, "duplicate": duplicate}


add = fact("Plan_markup_matches_python")
TAB = marks("Tab", [(1, "P1"), (2, "P3"), (3, "P3"), (4, "P6")])
TAB_PTS = points("TabPoints", {1: (100.0, 200.0), 2: (110.0, 200.0), 3: (110.0, 205.0), 4: (120.0, 260.0)})
markup_case(add, "P", TAB, [2], False, TAB_PTS, keep=True)
markup_case(add, "P", TAB, [2], True, TAB_PTS)
markup_case(add, "P", TAB, [2], False, {1: (0.0, 0.0)}, keep=True)
markup_case(add, "P", TAB, [2], False, {})
markup_case(add, "P", TAB, [2], False, None)
markup_case(add, "P", TAB, [2], False, {9: (1.0, 1.0)})
markup_case(add, "P", TAB, [], False, {1: (-12.3456, 7.891), 2: (-12.3456, 7.891), 3: (0.004, -0.004), 4: (1e-05, 2.5)})
markup_case(add, "P", TAB, [4, 5], True, {4: (311.84712, 5540.129), 3: (318.0, 5544.5), 2: (300.25, 5541.0)})
markup_case(add, "P", [(1, "P1"), (2, "P1"), (3, "P1")], [], True, {1: (1.0, 2.0), 2: (3.0, 4.0), 3: (5.0, 6.0)})
markup_case(add, "TP-", [(1, "TP-09"), (2, "tp-11"), (3, "Tp-11"), (4, "TP-012")], [10], True,
            {1: (0.5, 0.25), 2: (0.75, 0.125), 3: (0.75, 0.125), 4: (-0.5, 0.0)})
# rows no plan would hold: marks that need escaping, a suffixed mark without a '-', an unknown kind
ODD_ROWS = field("OddRows", [
    row(1, u"P<1>", u"P<1>", 1, 1, "kept"),
    row(2, u"P\"2\"&", u"P'3'&", 2, 3, "renamed", True),
    row(3, u"P4", u"P4", 4, 4, "suffixed", True),
    row(4, u"P5", u"", 5, 5, "suffixed", True),
    row(5, u"", u"P-6-x", None, 6, "numbered"),
    row(6, u"P7", u"P7", 7, 7, "other", True),
    row(None, u"", u"P8", None, 8, "freed"),
    row(7, u"P9-1", u"P9-1-2", 9, 12, "suffixed", True),
    row(8, u"P30", u"P10", 30, 10, "renamed"),
    row(9, u"café 1", u"café 2", 1, 2, "kept", True),
], "List<PS.Row>", None)
FIELDS[-1] = ("OddRows", "List<PS.Row>", lit_rows(ODD_ROWS))
ODD_PTS = points("OddPoints", {1: (0.0, 0.0), 2: (1.5, -2.5), 3: (3.0, 3.0), 4: (4.25, 1.0), 5: (-1.0, 0.5),
                               6: (2.0, 2.0), 7: (0.125, 0.875), 8: (9.0, -9.0), 9: (-3.5, 4.5)})
for rows, pts in [(ODD_ROWS, ODD_PTS), (ODD_ROWS[:1], ODD_PTS), (ODD_ROWS[6:7], ODD_PTS), ([], ODD_PTS),
                  (ODD_ROWS, {3: (1.0, 1.0), 4: (1.0, 1.0)}), (list(reversed(ODD_ROWS)), ODD_PTS),
                  (ODD_ROWS[2:5], {3: (100.0, 0.0), 4: (100.2, 0.3), 5: (100.4, 0.1)})]:
    add(expect(lambda: PS.plan_markup(rows, pts)), "PS.PlanMarkup(%s, %s)" % (cs_rows(rows), cs_points(pts)),
        keep=(rows is not ODD_ROWS and len(rows) <= 3))

add = fact("Apply_order_matches_python")
for rows in [ODD_ROWS, list(reversed(ODD_ROWS)), [], ODD_ROWS[:1],
             [row(1, u"a", u"P5-2", 5, 5, "suffixed", True), row(2, u"b", u"P5-10", 5, 5, "suffixed", True),
              row(3, u"c", u"P5-1", 5, 5, "suffixed", True), row(4, u"d", u"P4", 6, 4, "renamed"),
              row(5, u"e", u"p5", 7, 5, "renamed"), row(6, u"f", u"P5", 8, 5, "renamed")]]:
    add(expect(lambda: [[r["id"], r["new"]] for r in PS.apply_order(rows)]),
        "new JArr(PS.ApplyOrder(%s).Select(r => (object)A(r.Id, r.New)))" % cs_rows(rows))


# -- preview_html ----------------------------------------------------------------------------------
PAGES = []      # (method name, C# expression, the page, spelled out?)


def fill_page(name, title, meta, key, items, numbers, bounds, suffix, taken, ignored_items, show, pts, keep=False):
    plan = PS.plan_fill(py_entries(key, items), numbers, bounds=bounds, suffix_duplicates=suffix, taken=taken)
    html = PS.preview_html(title, meta, plan, ignored=py_ignored(ignored_items), show_unchanged=show, points=pts)
    PAGES.append((name, "PS.PreviewHtml(%s, %s, PS.PlanFill(%s, %s, %s, %s, %s), %s, %s, %s)" % (
        cs_str(title), cs_meta(meta), cs_entries(key, items), cs_longs(numbers), cs_bounds(bounds), cs_bool(suffix),
        cs_taken(taken), cs_marks_ignored(ignored_items), cs_bool(show), cs_points(pts)), html, keep))


def numbering_page(name, title, meta, key, items, ids, bounds, mode, prefix, width, used, ignored_items, show, pts,
                   keep=False):
    plan = PS.plan_numbering(py_entries(key, items), ids, bounds, mode, prefix, width, used)
    html = PS.preview_html(title, meta, plan, ignored=py_ignored(ignored_items), show_unchanged=show, points=pts)
    PAGES.append((name, "PS.PreviewHtml(%s, %s, PS.PlanNumbering(%s, %s, %s, %s, %s, %d, %s), %s, %s, %s)" % (
        cs_str(title), cs_meta(meta), cs_entries(key, items), cs_longs(ids), cs_bounds(bounds), cs_str(mode),
        cs_str(prefix), width, cs_longs(sorted(used) if used is not None else None), cs_marks_ignored(ignored_items),
        cs_bool(show), cs_points(pts)), html, keep))


def raw_page(name, title, meta, rows, filled, freed, renamed, suffixed, dups_after, gaps_after, ignored, show, pts,
             keep=False):
    """A page from a plan written out by hand - the branches no plan_fill / plan_numbering result reaches.
    filled / freed / suffixed None = the plan has no such key."""
    plan = {"rows": rows, "renamed": renamed, "duplicates_after": dups_after, "gaps_after": gaps_after}
    if filled is not None:
        plan["filled"] = filled
    if freed is not None:
        plan["freed"] = freed
    if suffixed is not None:
        plan["suffixed"] = suffixed
    html = PS.preview_html(title, meta, plan, ignored=ignored, show_unchanged=show, points=pts)
    PAGES.append((name, "PS.PreviewHtml(%s, %s, Raw(%s, %s, %s, %d, %s, %s, %s), %s, %s, %s)" % (
        cs_str(title), cs_meta(meta), cs_rows(rows), cs_longs(filled), cs_longs(freed), renamed,
        "null" if suffixed is None else "%d" % suffixed, cs_dups(dups_after), cs_longs(gaps_after),
        cs_ignored(ignored), cs_bool(show), cs_points(pts)), html, keep))


SITE = marks("Site", [(31, "P1604"), (32, "P1607"), (40, "P1608"), (33, "P1608"), (34, "P1609"), (35, "p1610"),
                      (36, "P1613"), (37, "P1614"), (38, "P1614"), (39, "P1620"), (41, "P1601-1"),
                      (42, "Pile <A> & \"B\""), (43, "TP07"), (44, "P1609-2")])
SITE_PTS = points("SitePoints", {31: (311.84712, 5540.129), 32: (318.0, 5544.5), 40: (300.25, 5541.0),
                                 33: (300.25, 5541.0), 34: (-12.5, 5561.0004), 35: (325.125, 5519.75),
                                 36: (298.0, 5533.3333), 37: (305.5, 5550.5), 39: (330.0, 5560.0), 777: (1.0, 1.0)})
SITE_META = field("SiteMeta", [(u"Category", u"Structural Foundations"), (u"Prefix", u"P"), (u"Set", u"1000-1999"),
                               (u"Written", u"2026-12-16 09:41")], "List<(string key, string value)>", None)
FIELDS[-1] = ("SiteMeta", "List<(string key, string value)>", lit_meta(SITE_META))
# the complete page, as the Add to Pile Sequence button writes it
fill_page("Complete_report_of_a_fill_matches_python", u"Pile sequence - Tower <A> & \"B\".rvt", SITE_META, "P", SITE,
          [1605, 1606, 1611], (1000, 1999), False, None, SITE, True, SITE_PTS, keep=True)
fill_page("Report_with_suffixed_duplicates_and_hidden_unchanged_matches_python", u"Pile sequence - Site",
          SITE_META, "P", SITE, [1605, 1606, 1611], (1000, 1999), True, {1606: {1}, 1611: {2, 3}}, SITE, False, None)
fill_page("Report_with_suffixed_duplicates_on_the_plan_matches_python", u"t", [], "P", SITE, [], None, True, None,
          None, True, SITE_PTS)
fill_page("Report_of_an_empty_plan_matches_python", u"<&\"'>", None, None, [], [], None, False, None, None, True, None,
          keep=True)
fill_page("Report_whose_points_fit_no_pile_matches_python", u"t", [(u"k<", u"v>"), (u"", u"")], "P", SITE, [1605],
          None, False, None, [], True, {5: (1.0, 2.0)})
fill_page("Report_with_one_point_matches_python", u"t", [], "P", SITE, [1605, 1606], None, False, None,
          [(1, "x"), (2, "P1-1"), (3, "")], False, {32: (10.0, 20.0)})
numbering_page("Report_of_a_numbering_matches_python", u"Number unmarked piles - Tower.rvt", SITE_META, "P", SITE,
               [901, 902, 903, 904, 905, 906], (1000, 1999), "gaps", u"P", 4,
               {1604, 1607, 1608, 1609, 1610, 1613, 1614, 1620, 1601}, SITE, True,
               dict(list(SITE_PTS.items()) + [(901, (301.0, 5520.0)), (902, (302.5, 5521.25)), (903, (-4.0, -5.0)),
                                             (905, (340.0, 5570.0))]))
numbering_page("Report_of_a_numbering_above_an_empty_set_matches_python", u"n", [], None, [], [5, 6, 7], (3000, 3999),
               "above", u"P", 4, None, None, True, {5: (0.0, 0.0), 6: (0.0, 0.0), 7: (25.0, 0.0)}, keep=True)
# used does not cover the numbered piles: their numbers read as gaps (as written, the gap row wins)
numbering_page("Report_of_a_numbering_with_other_numbers_in_use_matches_python", u"n", [], "P", SITE, [5, 6],
               (1000, 1999), "gaps", u"P", 4, {1602, 1612}, SITE, True, None)
# a larger random site
big_numbers = sorted(rnd.sample(range(2400, 2480), 45))
big_items = []
big_ids = rnd.sample(range(100000, 999999), 80)
for n in big_numbers:
    for _dup in range(rnd.choice([1, 1, 1, 1, 2])):
        big_items.append((big_ids.pop(), u"P{0}".format(n)))
rnd.shuffle(big_items)
marks("BigSite", big_items)
big_gaps = [n for n in range(big_numbers[0], big_numbers[-1] + 1) if n not in set(big_numbers)]
big_points = points("BigSitePoints", dict(
    (i, (round(rnd.uniform(-250.0, 900.0), rnd.choice([1, 3, 6])), round(rnd.uniform(4000.0, 4400.0), rnd.choice([1, 3, 6]))))
    for i, _m in big_items if rnd.random() < 0.85))
fill_page("Report_of_a_larger_site_matches_python", u"Pile sequence - Big site", SITE_META, "P", big_items,
          rnd.sample(big_gaps, 6), (2000, 2999), False, None, [(1, "P2400-1"), (2, "note")], True, big_points)
fill_page("Report_of_a_larger_site_with_suffixes_matches_python", u"Pile sequence - Big site", SITE_META, "P",
          big_items, rnd.sample(big_gaps, 4), (2000, 2999), True, {2410: {1, 2}}, None, False, big_points)
ODD_IGNORED = [{"id": 5, "mark": u"b <i>", "reason": u"suffix '<i>'"}, {"id": 4, "mark": None, "reason": u"no number"},
               {"id": 3, "mark": u"B", "reason": u"x & y"}, {"id": 2, "mark": u"", "reason": u"no number"},
               {"id": 1, "mark": u"a", "reason": u"\"q\""}, {"id": 6, "mark": u"Zed", "reason": u"-"},
               {"id": 7, "mark": u"é", "reason": u"é"}]
# filled without freed, a duplicate the plan does not count (x2), a gap that hides a row, the odd rows above
raw_page("Report_of_a_hand_made_plan_matches_python", u"odd", [(u"a", None), (None, u"b")], ODD_ROWS, [3, 4], [], 2, 4,
         {3: 5}, [8, 11], ODD_IGNORED, True, ODD_PTS)
raw_page("Report_of_a_hand_made_plan_without_the_optional_keys_matches_python", u"odd", [], ODD_ROWS, None, None, 0,
         None, {}, [], ODD_IGNORED[:1], False, None, keep=True)
raw_page("Report_of_a_hand_made_plan_with_freed_numbers_only_matches_python", u"odd", None, ODD_ROWS[6:7], [], [8, 9], 0,
         0, {}, [], [], True, {1: (0.0, 0.0)})


# ----------------------------------------------------------------------------
# the file
# ----------------------------------------------------------------------------
HEADER = u'''// <auto-generated> by tools/gen_pile_sequence_tests.py - expected values computed by CPython running pyMEP's lib/pymep_pile_sequence.py </auto-generated>
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DCForge.Core;
using Xunit;
using PS = DCForge.Lib.PileSequence;

namespace DCForge.Tests
{
    /// <summary>
    /// Pile sequencing against the Python original: every expected value
    /// below was produced by pymep_pile_sequence for the same input - a
    /// result spelled as a JSON list (a long one as its SHA-256), a preview
    /// page character for character.
    /// </summary>
    public class PileSequenceDifferentialTests
    {
        // -----------------------------------------------------------------
        // inputs
        // -----------------------------------------------------------------

        private static long[] N(params long[] numbers) { return numbers; }

        private static List<(long id, string mark)> M(params (long id, string mark)[] items)
        {
            return items.ToList();
        }

        /// <summary>The entries of one prefix group of group_marks(items).</summary>
        private static List<PS.Entry> E(string key, List<(long id, string mark)> items)
        {
            return PS.GroupMarks(items).groups[key];
        }

        private static List<PS.Entry> NoEntries() { return new List<PS.Entry>(); }

        /// <summary>The ignored marks of group_marks(items).</summary>
        private static List<PS.IgnoredMark> I(List<(long id, string mark)> items)
        {
            return PS.GroupMarks(items).ignored;
        }

        private static List<PS.IgnoredMark> Ig(params (long id, string mark, string reason)[] items)
        {
            return items.Select(g => new PS.IgnoredMark { Id = g.id, Mark = g.mark, Reason = g.reason }).ToList();
        }

        private static Dictionary<long, HashSet<long>> Tk(params (long number, long[] suffixes)[] items)
        {
            var res = new Dictionary<long, HashSet<long>>();
            foreach ((long number, long[] suffixes) t in items) res[t.number] = new HashSet<long>(t.suffixes);
            return res;
        }

        private static Dictionary<long, (double x, double y)> Pt(params (long id, double x, double y)[] items)
        {
            var res = new Dictionary<long, (double x, double y)>();
            foreach ((long id, double x, double y) p in items) res[p.id] = (p.x, p.y);
            return res;
        }

        private static List<(string key, string value)> Meta(params (string key, string value)[] items)
        {
            return items.ToList();
        }

        /// <summary>Rows written out by hand (no plan would hold some of them).</summary>
        private static List<PS.Row> R(
            params (long? id, string old, string nw, long? numberOld, long numberNew, string kind, bool duplicate)[] rows)
        {
            return rows.Select(r => new PS.Row
            {
                Id = r.id, Old = r.old, New = r.nw, NumberOld = r.numberOld, NumberNew = r.numberNew,
                Changed = r.kind != "kept", Kind = r.kind, Duplicate = r.duplicate
            }).ToList();
        }

        private static Dictionary<long, int> Dp(params (long number, int count)[] items)
        {
            var res = new Dictionary<long, int>();
            foreach ((long number, int count) d in items) res[d.number] = d.count;
            return res;
        }

        /// <summary>A plan written out by hand; null filled / freed / suffixed = the Python plan has no such key.</summary>
        private static PS.Plan Raw(List<PS.Row> rows, long[] filled, long[] freed, int renamed, int? suffixed,
                                   Dictionary<long, int> duplicatesAfter, long[] gapsAfter)
        {
            var plan = new PS.Plan { Rows = rows, Renamed = renamed, DuplicatesAfter = duplicatesAfter,
                                     GapsAfter = gapsAfter.ToList() };
            plan.Filled = filled == null ? null : filled.ToList();
            plan.Freed = freed == null ? null : freed.ToList();
            if (suffixed != null) plan.Suffixed = suffixed.Value;
            return plan;
        }

@@FIELDS@@
        // -----------------------------------------------------------------
        // results as JSON lists (the generator spells the Python results the same way)
        // -----------------------------------------------------------------

        private static JArr A(params object[] items) { return new JArr(items); }

        private static JArr L(IEnumerable<long> numbers)
        {
            var res = new JArr();
            foreach (long n in numbers) res.Add(n);
            return res;
        }

        private static JArr Sorted(IEnumerable<long> numbers) { return L(Py.Sorted(numbers)); }

        /// <summary>A long list as its length, ends and sum.</summary>
        private static JArr Nums(List<long> numbers)
        {
            if (numbers.Count > 40)
                return A("n", (long)numbers.Count, numbers[0], numbers[numbers.Count - 1], numbers.Sum());
            return L(numbers);
        }

        private static object Parsed(PS.ParsedMark p)
        {
            return p == null ? null : A(p.Prefix, p.Number, (long)p.Width, p.Suffix);
        }

        private static JArr EntryRow(PS.Entry e)
        {
            return A(e.Id, e.Mark, e.Prefix, e.Number, (long)e.Width, e.Suffix);
        }

        private static JArr Groups((Dictionary<string, List<PS.Entry>> groups, List<PS.IgnoredMark> ignored) res)
        {
            var groups = new JArr();
            foreach (string k in Py.Sorted(res.groups.Keys))
                groups.Add(A(k, new JArr(res.groups[k].Select(e => (object)EntryRow(e)))));
            var ignored = new JArr(res.ignored.Select(g => (object)A(g.Id, g.Mark, g.Reason)));
            return A(groups, ignored);
        }

        private static JArr Taken(Dictionary<long, HashSet<long>> taken)
        {
            var res = new JArr();
            foreach (long k in Py.Sorted(taken.Keys)) res.Add(A(k, Sorted(taken[k])));
            return res;
        }

        private static JArr Pairs(Dictionary<long, int> d)
        {
            var res = new JArr();
            foreach (long k in Py.Sorted(d.Keys)) res.Add(A(k, (long)d[k]));
            return res;
        }

        private static JArr Sum(PS.Summary s)
        {
            return A((long)s.Count, s.Low, s.High, Nums(s.Gaps), Pairs(s.Duplicates));
        }

        private static JArr B((long low, long high) bounds) { return A(bounds.low, bounds.high); }

        private static object Bn((long low, long high)? bounds) { return bounds == null ? null : B(bounds.Value); }

        private static JArr Sets(List<((long low, long high) bounds, List<PS.Entry> entries)> sets)
        {
            return new JArr(sets.Select(s => (object)A(B(s.bounds), L(s.entries.Select(e => e.Id)))));
        }

        private static JArr SetLabels(List<PS.Entry> entries)
        {
            return new JArr(PS.SplitSets(entries).Select(s => (object)PS.SetLabel(s.bounds, s.entries)));
        }

        private static JArr Rows(IEnumerable<PS.Row> rows)
        {
            return new JArr(rows.Select(r => (object)A(r.Id, r.Old, r.New, r.NumberOld, r.NumberNew, r.Changed,
                                                       r.Kind, r.Duplicate)));
        }

        /// <summary>plan_fill's plan, then the renames in the order they are written.</summary>
        private static JArr Fill(List<PS.Entry> entries, long[] numbers, (long low, long high)? bounds, bool suffix,
                                 Dictionary<long, HashSet<long>> taken)
        {
            PS.Plan p = PS.PlanFill(entries, numbers, bounds, suffix, taken);
            var plan = A(Rows(p.Rows), L(p.Filled), L(p.Freed), (long)p.Renamed, (long)p.Suffixed,
                         Pairs(p.DuplicatesBefore), Pairs(p.DuplicatesAfter), L(p.GapsAfter));
            return A(plan, new JArr(PS.ApplyOrder(p.Rows).Select(r => (object)A(r.Id, r.New))));
        }

        /// <summary>plan_numbering's plan, then its one-line description.</summary>
        private static JArr Numbering(List<PS.Entry> entries, long[] ids, (long low, long high) bounds, string mode,
                                      string prefix, int width, long[] used)
        {
            PS.Plan p = PS.PlanNumbering(entries, ids, bounds, mode, prefix, width, used);
            var plan = A(Rows(p.Rows), L(p.Assigned), p.TopBefore, L(p.BelowTop), L(p.AboveTop), (long)p.Numbered,
                         (long)p.Renamed, (long)p.Suffixed, L(p.Filled), L(p.Freed), Pairs(p.DuplicatesBefore),
                         Pairs(p.DuplicatesAfter), L(p.GapsAfter));
            return A(plan, PS.NumberingText(p, prefix, width));
        }

        private static string Markup(List<PS.Entry> entries, long[] numbers, bool suffix,
                                     Dictionary<long, (double x, double y)> points)
        {
            return PS.PlanMarkup(PS.PlanFill(entries, numbers, suffixDuplicates: suffix).Rows, points);
        }

        private static string Sha(string text)
        {
            using (SHA256 sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Select(b => b.ToString("x2")));
        }

        /// <summary>Collects every mismatch of a test, so one wrong case does not hide the rest.</summary>
        private sealed class Checker
        {
            private readonly List<string> _wrong = new List<string>();
            private int _count;

            /// <summary>The result as JSON text, or the error it raises.</summary>
            private static string Text(Func<object> actual)
            {
                try { return Json.Dumps(actual()); }
                catch (ValueError ex) { return "ValueError: " + ex.Message; }
                catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
            }

            public void Eq(string expected, Func<object> actual)
            {
                _count++;
                string got = Text(actual);
                if (got != expected)
                    _wrong.Add("case " + _count + "\\n  python: " + expected + "\\n  port:   " + got);
            }

            /// <summary>A long result: the first 16 digits of its SHA-256 and its length.</summary>
            public void Sha(string expected, int length, Func<object> actual)
            {
                _count++;
                string got = Text(actual);
                if (got.Length != length || PileSequenceDifferentialTests.Sha(got).Substring(0, 16) != expected)
                    _wrong.Add("case " + _count + "\\n  python: " + length + " characters, sha256 " + expected +
                               "...\\n  port:   " + got);
            }

            public void Done()
            {
                Assert.True(_count > 0);
                Assert.True(_wrong.Count == 0, _wrong.Count + " of " + _count + " differ:\\n" + string.Join("\\n", _wrong));
            }
        }
'''

FOOTER = u'''    }
}
'''

RULE = u"        // -----------------------------------------------------------------\n"


def main():
    fields = []
    for name, cs_type, cs_init in FIELDS:
        head = u"        private static readonly %s %s = " % (cs_type, name)
        ind = u"            "
        if len(head) + len(cs_init) + 1 <= WIDTH:
            fields.append(head + cs_init + u";\n")
        else:
            fields.append(head.rstrip() + u"\n" + ind + wrap(cs_init, ind + u"    ", len(ind)) + u";\n")
    out = [HEADER.replace(u"@@FIELDS@@\n", RULE + u"        // inputs several cases share\n" + RULE + u"\n" +
                          u"\n".join(fields) + u"\n")]
    ind = u"            "
    out.append(u"\n" + RULE + u"        // the constants\n" + RULE + u"\n")
    out.append(u"        private const string PyCss =\n" + ind + cs_text(PS._CSS, ind) + u";\n\n")
    out.append(u"        private const string PyJs =\n" + ind + cs_text(PS._PLAN_JS, ind) + u";\n\n")
    out.append(u"        [Fact]\n        public void Constants_match_python()\n        {\n"
               u"            Assert.Equal(PyCss, PS.CSS);\n            Assert.Equal(PyJs, PS.PLAN_JS);\n"
               u"            Assert.Equal(%s, PS.MARK_RE.ToString());\n"
               u"            Assert.Equal(%s, PS.SUFFIX_RE.ToString());\n"
               u"            Assert.Equal(%d, PS.MAX_RANGE);\n"
               u"            Assert.Equal(%s, Json.Dumps(new JArr(PS.ORDERS.Select(o => (object)A(o.key, o.label)))));\n"
               u"            Assert.Equal(%s, Json.Dumps(new JArr(PS.MODES.Select(o => (object)A(o.key, o.label)))));\n"
               u"        }\n" % (cs_str(PS.MARK_RE.pattern), cs_str(PS.SUFFIX_RE.pattern), PS.MAX_RANGE,
                                 cs_str(json.dumps([list(o) for o in PS.ORDERS])),
                                 cs_str(json.dumps([list(o) for o in PS.MODES]))))
    out.append(u"\n" + RULE + u"        // function by function\n" + RULE)
    total = 0
    digests = 0
    for name, lines in FACTS:
        total += len(lines)
        digests += len([ln for ln in lines if ln.startswith("c.Sha(")])
        out.append(u"\n        [Fact]\n        public void %s()\n        {\n            var c = new Checker();\n" % name)
        for line in lines:
            out.append(IND + line + u"\n")
        out.append(u"            c.Done();\n        }\n")
    out.append(u"\n" + RULE + u"        // whole preview pages\n" + RULE)
    for name, cs_expr, html, keep in PAGES:
        head, rest = html.split(PS._CSS)
        mid, tail = rest.split(PS._PLAN_JS)
        out.append(u"\n        [Fact]\n        public void %s()\n        {\n" % name)
        out.append(u"            string html = %s;\n" % wrap(cs_expr, ind + u"    ", len(ind) + 14))
        if keep:
            ind2 = ind + u"    "
            out.append(u"            string expected =\n" + ind2 + cs_text(head, ind2) + u" +\n" + ind2 + u"PyCss +\n" +
                       ind2 + cs_text(mid, ind2) + u" +\n" + ind2 + u"PyJs +\n" + ind2 + cs_text(tail, ind2) + u";\n")
            out.append(u"            Assert.Equal(expected, html);\n")
        else:
            out.append(u"            Assert.Equal(%d, html.Length);\n" % len(html))
            out.append(u"            Assert.Equal(%s, Sha(html));\n" % cs_str(sha(html)))
        out.append(u"        }\n")
    out.append(FOOTER)
    text = u"".join(out)
    for ch in text:
        assert ch == u"\n" or 32 <= ord(ch) <= 126, repr(ch)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    sys.stderr.write("%d cases (%d by digest) in %d facts, %d pages (%d spelled out), %d bytes, longest line %d\n" % (
        total, digests, len(FACTS), len(PAGES), len([p for p in PAGES if p[3]]), len(text),
        max(len(ln) for ln in text.split(u"\n"))))


main()
