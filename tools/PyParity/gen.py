# -*- coding: utf-8 -*-
# IronPython parity cases: runs under IronPython 2.7.12 (tools/PyParity/Host) and
# writes C# whose expected texts are what this interpreter computes on the runtime
# it runs on (.NET Framework 4.8 or .NET 8).
#
#   gen.py <out.cs>            the cases for tools/PyParity/Check (tools/pyparity.ps1)
#   gen.py <out.cs> --xunit    tests/DCForge.Tests/PyIronGeneratedTests.cs (run on .NET 8)
#
# Inputs never depend on the runtime: every double reaches C# from its 64 bits, and
# the text that names it (the case label, the xunit literal, JSON sources) is the
# exact value rounded to 17 significant digits, computed here with integers - so
# the same cases come out in the same order on every runtime, and the labels match
# the checked-in file. Only the expected texts are the runtime's.
import sys, math, json, csv, random, struct
from StringIO import StringIO
from collections import OrderedDict

XUNIT = "--xunit" in sys.argv[2:]

def dbits(v):
    return struct.unpack('<q', struct.pack('<d', v))[0]

def exact(v):
    # |v| as num / den, v finite
    b = dbits(v) & 0x7fffffffffffffff
    e = (b >> 52) & 0x7ff
    m = b & 0xfffffffffffff
    if e == 0: e = 1
    else: m |= 0x10000000000000
    e -= 1075
    if e >= 0: return m << e, 1
    return m, 1 << -e

def fixed(num, den, n):
    # num / den with n decimals, rounded half to even (.NET 8's "F<n>")
    q, r = divmod(num * 10L ** n, den)
    if 2 * r > den or (2 * r == den and q % 2 == 1): q += 1
    t = str(q)
    if n == 0: return t
    t = t.rjust(n + 1, "0")
    return t[:-n] + "." + t[-n:]

def sig(num, den, n):
    # the first n significant digits, rounded half to even, and the decimal
    # exponent of the first one
    k = len(str(num // den)) - 1 if num >= den else -1
    while num * 10L ** max(0, -k) < den * 10L ** max(0, k): k -= 1
    s = n - 1 - k
    if s >= 0: q, r = divmod(num * 10L ** s, den); d = den
    else: d = den * 10L ** -s; q, r = divmod(num, d)
    if 2 * r > d or (2 * r == d and q % 2 == 1): q += 1
    if q == 10L ** n: q //= 10; k += 1
    return str(q), k

def g17(v):
    # repr() of a finite double as IronPython 2.7.12 prints it on .NET 8 - "%.17g"
    # through StringFormatter.AdjustForG - recomputed here from the exact value
    # with integers, so it is the same text whatever runtime runs this script
    neg = dbits(v) < 0
    num, den = exact(v)
    if num == 0: return "-0.0" if neg else "0.0"
    if num * 10000 < den or num >= den * 10L ** 17:
        digits, k = sig(num, den, 17)
        mant = digits.rstrip("0")
        t = mant[0] + ("." + mant[1:] if len(mant) > 1 else "") + "e" + ("-" if k < 0 else "+") + ("%02d" % abs(k))
    else:
        n2 = 17
        if num * 1000 < den: n2 += 3
        elif num * 100 < den: n2 += 2
        elif num * 10 < den: n2 += 1
        t3 = fixed(num, den, n2).rstrip("0")
        frac = t3[t3.index(".") + 1:]
        digits, k = sig(num, den, 17)
        if k >= 0: t4 = digits[:k + 1] + "." + digits[k + 1:]
        else: t4 = "0." + "0" * (-k - 1) + digits
        if len(t4.rstrip("0")) > len(t3): raise Exception("G17 branch of AdjustForG: not reproduced")
        if num < den: p = len(frac)
        else: p = min(17 - len(str(num // den)), len(frac))
        t = fixed(num, den, p)
        if p == 0: t += ".0"
    return ("-" if neg else "") + t

def literal(v):
    if v != v: return "double.NaN"
    if v == float('inf'): return "double.PositiveInfinity"
    if v == float('-inf'): return "double.NegativeInfinity"
    r = g17(v)
    if '.' not in r and 'e' not in r: r += '.0'
    return r

def frepr(v):
    # repr() text of a double as IronPython prints it on .NET 8, for JSON sources
    if v != v: return "NaN"
    if v == float('inf'): return "Infinity"
    if v == float('-inf'): return "-Infinity"
    return literal(v)

# A double inside an expression is written as \x01<bits>\x02<literal>\x03; the
# case label gets the literal, the code gets B(<bits>) (xunit: the literal, which
# the C# compiler reads back exactly).
def label_of(expr):
    out = []; i = 0
    while True:
        j = expr.find('\x01', i)
        if j < 0: out.append(expr[i:]); return ''.join(out)
        k = expr.index('\x02', j); l = expr.index('\x03', k)
        out.append(expr[i:j]); out.append(expr[k + 1:l]); i = l + 1

def code_of(expr):
    if XUNIT: return label_of(expr)
    out = []; i = 0
    while True:
        j = expr.find('\x01', i)
        if j < 0: out.append(expr[i:]); return ''.join(out)
        k = expr.index('\x02', j); l = expr.index('\x03', k)
        out.append(expr[i:j]); out.append("B(%sL)" % expr[j + 1:k]); i = l + 1

def csstr(s):
    out = ['"']
    for ch in s:
        o = ord(ch)
        if ch == '"': out.append('\\"')
        elif ch == '\\': out.append('\\\\')
        elif ch == '\n': out.append('\\n')
        elif ch == '\r': out.append('\\r')
        elif ch == '\t': out.append('\\t')
        elif o < 0x20 or o >= 0x7f: out.append('\\u%04x' % o)
        else: out.append(ch)
    out.append('"')
    return ''.join(out)

def csfloat(v):
    return "\x01%d\x02%s\x03" % (dbits(v), literal(v))

def cs(v):
    if v is None: return "(object)null"
    if v is True: return "true"
    if v is False: return "false"
    if isinstance(v, float): return csfloat(v)
    if isinstance(v, long): return "%dL" % v
    if isinstance(v, int): return "%d" % v
    if isinstance(v, basestring): return csstr(v)
    if isinstance(v, list): return "new List<object> { " + ", ".join(cs(x) for x in v) + " }"
    if isinstance(v, tuple):
        if len(v) == 1: return "Tuple.Create<object>(" + cs(v[0]) + ")"
        return "((object)" + ", (object)".join(cs(x) for x in v) + ")"
    if isinstance(v, dict):
        # a plain dict's order is the string hash order, which changes from run to run
        # on .NET 8: more than one key needs an OrderedDict
        if len(v) > 1 and not isinstance(v, OrderedDict): raise Exception("unordered dict literal %r" % (v,))
        return "new Dictionary<string, object> { " + ", ".join("{ %s, %s }" % (csstr(k), cs(x)) for k, x in v.items()) + " }"
    raise Exception("no literal for %r" % (v,))

def csargs(args):
    parts = []
    for a in args:
        c = cs(a)
        if isinstance(a, (list, dict)): c = "(object)(" + c + ")"
        parts.append(c)
    return ", ".join(parts)

KNOWN = ("ValueError", "TypeError", "KeyError", "IndexError", "OverflowError", "ZeroDivisionError")
cases = {}
def add(cat, expr, fn):
    label, code = label_of(expr), code_of(expr)
    try:
        r = fn()
        line = 'C(f, %s, %s, () => %s);' % (csstr(label), csstr(r), code)
    except Exception as ex:
        name = type(ex).__name__
        if name not in KNOWN: name = "Exception"
        line = 'E<%s>(f, %s, () => %s);' % (name, csstr(label), code)
    cases.setdefault(cat, []).append(line)

random.seed(20261216)
F = []
for d in range(0, 8):
    for m in (5, 15, 25, 35, 45, 125, 675, 995, 9995, 4999, 5001):
        F.append(m / float(10 ** (len(str(m)) + d - 1)) * 10)
F += [0.1, 0.2, 0.3, 0.5, 1.5, 2.5, 3.5, 2.675, 1.005, 0.125, 0.375, 0.045, 1.115, 12.5, 99.995, 4.35, 0.285, 8.325, 2.345, 0.015,
      1e-7, 1e-5, 1.23e-5, 9e-5, 9.1e-5, 1e-4, 0.001, 0.00001234, 0.000123456, 5e-324, 2.2250738585072014e-308, 1.7976931348623157e308,
      123456.789, 1e11, 1e12, 999999999999.9, 1e15, 1e16, 1e17, 1e21, 1e22, 9.999999999999999e22, 1e100, 123456789012.0, 1234567890123.0,
      1e15 + 0.5, 1e15 + 12.345, 1e15 - 250.5, 123456789012345.678, 12345678901234.56, 1e14 + 0.5, 2.5e15, 9.87654321e18,
      1.0, 0.0, -0.0, 100.0, 150.0, 2500.0, 45.0, 3.0, 1000000.0, 123456.0, 1234567.0, 123456.5, 100000.5, 99999.5, 654321.123,
      3.14159265358979, 2 / 3., 7.0 / 3, 0.1 + 0.2, 33.333333333333336, 1.0000000000001, 0.1234567890123456, 12345.678901234567,
      3498251.25, 3498151.6589, 5554088.8918, 304.8, 0.3048, 0.0032808398950131233, 304800000000000.06, 40.36, 9007199254740992.0,
      1234.5, 100.25, 0.75, 250.125, 98765.4321, 123456.7, 12345.678, 1234567.25, -1.5, -2.5, -0.5, -0.04, -0.004999,
      -123.456, -1e-7, -1e16, -99.995, -0.125, -2.675, -4.9365, 325.125, float('inf'), float('-inf'), float('nan')]
for i in range(50):
    F.append(round(random.uniform(-10000, 10000), random.randint(0, 6)))
for i in range(25):
    F.append(random.uniform(-1, 1) * 10 ** random.randint(-12, 18))
for i in range(10):
    F.append(random.randint(-100000, 100000) / 8.0)
seen = set(); FV = []
for v in F:
    k = "nan" if v != v else dbits(v)   # one NaN, -0.0 apart from 0.0
    if k not in seen: seen.add(k); FV.append(v)
F = FV
I = [0, 1, -1, 5, 7, 42, -42, 255, 1000, 65, 999999, 1000000, -1000000, 1234567, -1234, 2147483647, -2147483648,
     2147483648L, 3000000000L, -3000000000L, 1099511627776L, 12345678901234L]
S = ["", "x", "ab", "abc", "abcdef", "it's", 'say "hi"', "both ' and \"", u"caf\xe9", u"\u96e8\u6c34", "tab\there", "line\nbreak", "back\\slash", " lead", "trail "]

# str / repr
for v in F + I:
    add("StrRepr", "Py.Str(%s)" % cs(v), lambda: str(v))
    add("StrRepr", "Py.Repr(%s)" % cs(v), lambda: repr(v))
for v in [True, False, None] + S + [[0.1, 1.0, "a", None, True, 3, (1.5, 2)], (0.1, 2.5), {"k": 0.1}, [1.0 / 3, u"x"], (1,), [], {},
          [2 ** 31, 5], [[1, [2.5]], (3,)], {"k": [1, None]}, ("a", u"caf\xe9")]:
    add("StrRepr", "Py.Str(%s)" % csargs([v]), lambda: str(v))
    add("StrRepr", "Py.Repr(%s)" % csargs([v]), lambda: repr(v))

# str.format
FS = ["", ".0f", ".1f", ".2f", ".3f", ".4f", ".6f", ".9f", "f", "F", "g", ".3g", ".6g", ".10g", ".12g", ".1g", ".2g", ".0g", "e", ".2e", ".0e", "E",
      "%", ".1%", ".0%", ",.2f", ",", ",.0f", "10.2f", "<10.2f", "^10.2f", "=10.2f", "*>12.3f", "+.3f", "+.0f", "+g", " .2f", "010.2f",
      "08.3f", ".3", ".1", ".5", "10", "<8", "+", "n", ".3n", "#g", "G", ".2G", "#.0f", "+08.2f", "-.2f", "^9g", ">5.0f", ",g", "d", "s", "x", "032.9f"]
for v in F:
    for spec in FS:
        fmt = "{:" + spec + "}"
        add("FmtFloat", "Py.Fmt(%s, %s)" % (csstr(fmt), cs(v)), lambda: fmt.format(v))
IS = ["", "d", "5d", "<5d", "^7d", "05d", "+d", " d", ",", "08,", "x", "X", "#x", "#010x", "o", "b", "c", "04x", "03d", "02d", "<4d",
      "f", ",f", "e", "g", "G", "%", "n", "10", ">10", "=+8", "+", "#o", "#b", ",d", "010,", "s", ",x", "=10", "^", "*^9", ".2d", ".3x"]
PREC = [".2f", ".0f", ".3f", "10.2f", "+.1f", ".1%", ".3", ".2e", ".3g", ",.2f", "08.3f", ".9f"]
for v in I + [True, False]:
    for spec in IS:
        fmt = "{:" + spec + "}"
        add("FmtInt", "Py.Fmt(%s, %s)" % (csstr(fmt), cs(v)), lambda: fmt.format(v))
    for spec in PREC:
        fmt = "{:" + spec + "}"
        if isinstance(v, bool):
            add("FmtInt", "Py.Fmt(%s, %s)" % (csstr(fmt), cs(v)), lambda: fmt.format(v))
        else:
            # deliberate difference (docs/PORTING.md section 7): IronPython raises
            # "Precision not allowed in integer format specifier"; DCForge formats float(n)
            try:
                fmt.format(v); raise Exception("expected IronPython to refuse " + fmt)
            except ValueError as ex:
                assert str(ex) == "Precision not allowed in integer format specifier", str(ex)
            add("FmtIntPrecision", "Py.Fmt(%s, %s)" % (csstr(fmt), cs(v)), lambda: fmt.format(float(v)))
SS = ["", "s", ">10", "<10", "^9", "*^9", ".2", "10.3", "d", "+", "=5", ",", "#", "5", ".0"]
for v in S + [None, [1.5, 2], (0.1,)]:
    for spec in SS:
        fmt = "{:" + spec + "}"
        add("FmtStr", "Py.Fmt(%s, %s)" % (csstr(fmt), csargs([v])), lambda: fmt.format(v))
MISC = [("{} of {:.2f}", (3, 2.675)), ("{0} {1} {0}", ("a", 2)), ("{{}} {}", (1,)), ("{:.{}f}", (3.14159, 3)), ("{:{}}|", ("ab", 5)),
        ("{:>{}}|", ("ab", 6)), ("{0:.1f} mm / {1:d} pcs", (12.34, 7)), ("{!r}", ("abc",)), ("{!r}", (0.1,)), ("{!s}", (0.1,)), ("{!r:>12}", (1.5,)),
        ("{0[1]}", ([10, 20, 30],)), ("{0[key]}", ({"key": "v"},)), ("{}", ()), ("{1}", (1,)), ("{0}{}", (1, 2)),
        ("{}{0}", (1, 2)), ("{", (1,)), ("}", (1,)), ("{:", (1,)), ("{!x}", (1,)), ("{0[5]}", ([1],)), ("{0[x]}", ({"k": 1},)), ("a}}b{{c", ()),
        ("{:>}", (5,)), ("{:<}", ("a",)), ("{:5.2f}|{:<6}|{:^5}", (1.234, "ab", 7)), ("{:,.2f}", (1234567.891,)),
        ("{} items, {:.1%}", (12, 0.256)), ("{:+.3f}", (-0.0004,)), ("{:.0f}", (-0.4,)), ("{:g}", (-0.0,))]
for n in (0, 0.5, 12.345, -250.5, -1, 1e14, 1250, -9.99e14, 0.000001, 3.25):
    MISC.append((u"1{0:032.9f}", (n + 1e15,)))
for fmt, args in MISC:
    add("FmtMisc", "Py.Fmt(%s%s)" % (csstr(fmt), (", " + csargs(args)) if args else ""), lambda: fmt.format(*args))

# % operator
PF = ["%s", "%r", "%d", "%i", "%f", "%.0f", "%.1f", "%.2f", "%.3f", "%.4f", "%.9f", "%e", "%.2e", "%E", "%g", "%.3g", "%.10g", "%.12g", "%.17g",
      "%G", "%5.1f", "%-8.2f|", "%08.2f", "%+.1f", "% .2f", "%+08.2f", "%#.0f", "%#g", "%10.3e", "%-10.3e|", "%x", "%o", "%c", "x=%.1f",
      "%5d|", "%-+6d|", "%12.4g|", "%-12g|", "%010.3f", "%.0e", "%#.3e", "% 08.1f", "%+.0f", "%.50f", "%3.0f%%", "%.1f mm", "%u", "%032.9f"]
for v in F:
    for p in PF:
        add("PctFloat", "Py.Pct(%s, %s)" % (csstr(p), cs(v)), lambda: p % (v,))
PI = ["%d", "%5d|", "%-5d|", "%05d", "%+d", "% d", "%x", "%X", "%#x", "%#o", "%o", "%.3d", "%+.3d", "%f", "%.2f", "%g", "%e", "%s", "%r",
      "%08.3f", "%-+6d|", "%#08x", "%-#8x|", "% 5d|", "%+05d", "%.0f", "%10s|", "%i", "%u", "%3d%%", "%c"]
for v in I + [True, False]:
    for p in PI:
        add("PctInt", "Py.Pct(%s, %s)" % (csstr(p), cs(v)), lambda: p % (v,))
for v in S + [None, [1.5, None], (0.1, 2)]:
    for p in ["%s", "%r", "%5s|", "%-5s|", "%.2s", "%d", "%f", "%c", "%10.3s|"]:
        add("PctStr", "Py.Pct(%s, %s)" % (csstr(p), csargs([v])), lambda: p % (v,))
PMISC = [("%s %s", ("a", "b")), ("%d of %d (%.0f%%)", (3, 4, 75.0)), ("%*d|", (5, 42)), ("%.*f", (2, 3.14159)), ("%-*s|", (6, "ab")),
         ("100%%", ()), ("%s", ()), ("%s %s", ("a",)), ("%s", ("a", "b")), ("%", (1,)), ("%y", (1,)), ("%5", (1,)), ("%c", ("ab",)),
         ("%c", (65L,)), ("%c", (0L,)), ("%c", (65535L,)), ("%c", (65536L,)), ("%c", (-1L,)), ("%3c|", (97L,)),
         ("x=%.1f y=%.1f", (-0.04, -0.04)), ("%.1f", (-0.04,)), ("%5.1f", (-0.04,)), ("%-5.1f|", (-0.04,)), ("%05.1f", (-0.04,)),
         ("%e", (-0.0,)), ("%.0f", (-0.4,)), ("%s|%r", (0.1, 0.1))]
for fmt, args in PMISC:
    add("PctMisc", "Py.Pct(%s%s)" % (csstr(fmt), (", " + csargs(args)) if args else ""), lambda: fmt % args)
for fmt, d in [("%(a)s-%(b).2f", OrderedDict([("b", 2.675), ("a", "x")])), ("%(z)s", {"a": 1}), ("%(a)05d|%(a)r", {"a": 7})]:
    add("PctMisc", "Py.Pct(%s, %s)" % (csstr(fmt), csargs([d])), lambda: fmt % d)

# round / int / arithmetic
INF = float('inf')
for v in F:
    add("Round", "Py.Repr(Py.Round(%s))" % cs(v), lambda: repr(round(v)))
    for n in (0, 1, 2, 3, 4, 6, -1, -2):
        add("Round", "Py.Repr(Py.Round(%s, %d))" % (cs(v), n), lambda: repr(round(v, n)))
    if v != v or v in (INF, -INF) or -2147483648 <= int(v) <= 2147483647:
        add("Round", "Py.Repr(Py.Int(%s))" % cs(v), lambda: repr(int(v)))
    if v != v or v in (INF, -INF) or -2147483648 <= round(v) <= 2147483647:
        add("Round", "Py.Repr(Py.RoundInt(%s))" % cs(v), lambda: repr(int(round(v))))
for v in F[:120]:
    add("Math", "Py.Repr(Py.Degrees(%s))" % cs(v), lambda: repr(math.degrees(v)))
    add("Math", "Py.Repr(Py.Radians(%s))" % cs(v), lambda: repr(math.radians(v)))
    for w in (3.0, -4.4, 0.7, 360.0, -360.0, 0.0, 1e-9):
        add("Math", "Py.Repr(Py.Hypot(%s, %s))" % (cs(v), cs(w)), lambda: repr(math.hypot(v, w)))
        add("Math", "Py.Repr(Py.Mod(%s, %s))" % (cs(v), cs(w)), lambda: repr(v % w))
        add("Math", "Py.Repr(Py.FloorDiv(%s, %s))" % (cs(v), cs(w)), lambda: repr(v // w))
        add("Math", "Py.Repr(Py.CopySign(%s, %s))" % (cs(v), cs(w)), lambda: repr(math.copysign(v, w)))
for a in (7, -7, 0, 13, -13):
    for b in (2, -2, 3, -3, 0):
        add("Math", "Py.Repr(Py.FloorDiv(%d, %d))" % (a, b), lambda: repr(a // b))
        add("Math", "Py.Repr(Py.Mod(%d, %d))" % (a, b), lambda: repr(a % b))
FT = ["12", " 12 ", "+5", "-0", "1.5", "", " ", "1e3", "1E-3", "12L", "0x10", "1_0", "\t7\n", "inf", " inf", "inf ", "Infinity", "-infinity ",
      "nan", "-nan", "NaN", "1,5", ".5", "5.", ".", "1e400", "-1e400", "1e-400", "-0.0", " -0.0 ", "0x1p3", "1.5\n", "+.5e+2", "--1", "1e",
      "3498151.6589", "0.1", "1 2", u"\u0661\u0662.5", "infinityx", "+inf", "-inf", "+nan"]
for t in FT:
    add("Parse", "Py.Repr(Py.Float(%s))" % csstr(t), lambda: repr(float(t)))
for t in ["12", " 12 ", "+5", "-0", "-17", "007", "2147483647", "\t7\n", "1.5", "", "1e3", "0x10", "12a", "-", "+"]:
    add("Parse", "Py.Repr(Py.Int(%s))" % csstr(t), lambda: repr(int(t)))

# strings
WS = [u"\t", u"\n", u"\x0b", u"\x0c", u"\r", u" ", u"\x1c", u"\x1d", u"\x1e", u"\x1f", u"\x85", u"\xa0", u"\u1680", u"\u2000", u"\u200b",
      u"\u2028", u"\u2029", u"\u202f", u"\u205f", u"\u3000", u"\ufeff", u"\x00"]
def jl(xs): return u"|".join(xs)
for w in WS:
    s = w + u"a" + w + u"b" + w
    add("Strings", "Py.Strip(%s)" % csstr(s), lambda: s.strip())
    add("Strings", "Py.LStrip(%s)" % csstr(s), lambda: s.lstrip())
    add("Strings", "Py.RStrip(%s)" % csstr(s), lambda: s.rstrip())
    add("Strings", "string.Join(\"|\", Py.Split(%s))" % csstr(s), lambda: jl(s.split()))
    add("Strings", "string.Join(\"|\", Py.SplitLines(%s))" % csstr(s), lambda: jl(s.splitlines()))
    add("Strings", "Py.IsSpace(%s) ? \"True\" : \"False\"" % csstr(w), lambda: str(w.isspace()))
for s in [u"a\r\nb\n\rc\r", u"a\n", u"", u"\n", u"a\n\nb", u"x\r\ry"]:
    add("Strings", "string.Join(\"|\", Py.SplitLines(%s))" % csstr(s), lambda: jl(s.splitlines()))

# json
DOCS = [{"a": [1, 2.5, "x", None, True, False, {"k": 0.1}]}, [1, [2, [3, []]], {}], {"a": 1}, [0.1, 1e16, 1e-5, 100.0, 12, -0.0, 2 ** 40],
        {"b": 1, "a": 2, "c": [1.5]}, u"caf\xe9 \u2603 \"q\" \\ / \n\t\x01\x7f", [], {}, [[]], [{}], {"x": {}}, {"x": []}, [3498151.6589, 304.8, 2.675],
        {"z": {"y": {"x": [0.30000000000000004, 1e22, 5e-324]}}, "a": None}, [True, False, None, "", 0, -1, 1.5e300], [1, 2], {"k": [0.5]},
        [float('inf'), float('-inf')], {"n": 12345678901234}, [1e15 + 0.5, 1e-7, 123456789012345.678]]
for d in DOCS:
    # the source text is the same on every runtime: floats written with 17 digits
    saved = json.encoder.FLOAT_REPR
    json.encoder.FLOAT_REPR = frepr
    try: src = json.dumps(d, sort_keys=True, ensure_ascii=False)
    finally: json.encoder.FLOAT_REPR = saved
    multi = isinstance(d, dict) and (len(d) > 1 or any(isinstance(x, dict) and len(x) > 1 for x in d.values()))
    for indent in (None, 0, 1, 2, 4):
        for sk in (False, True):
            if multi and not sk: continue   # dict hash order is not reproduced (docs/PORTING.md section 7)
            ind = "null" if indent is None else str(indent)
            add("Json", "Json.Dumps(Json.Parse(%s), %s, %s, false)" % (csstr(src), ind, "true" if sk else "false"),
                lambda: json.dumps(d, indent=indent, sort_keys=sk, ensure_ascii=False))
    add("Json", "Json.Dumps(Json.Parse(%s), 2, true, false, \",\", \": \")" % csstr(src),
        lambda: json.dumps(d, indent=2, sort_keys=True, separators=(",", ": "), ensure_ascii=False))
    add("Json", "Json.Dumps(Json.Parse(%s), null, true, false, \",\", \":\")" % csstr(src),
        lambda: json.dumps(d, sort_keys=True, separators=(",", ":"), ensure_ascii=False))

# csv
ROWS = [[0.1, 1.0, 1 / 3.0, 100, "a,b", None, True, "q\"q", u"caf\xe9", 1e16, -0.0, 2.5, "line\nbreak", "", " lead"],
        [1e-5, 123456.789, 1e21, 0.30000000000000004, 12], [""], [None], ["a"], ["cr\rhere", "tab\there", "semi;colon", "'single'"],
        [3498151.6589, 2 ** 40, False, -7], [], ["", ""], [1e15 + 0.5, 1e-7, float('inf'), float('nan')]]
for r in ROWS:
    for lt in ("\r\n", "\n"):
        def run():
            sio = StringIO(); w = csv.writer(sio, lineterminator=lt); w.writerow(r); return sio.getvalue()
        add("Csv", "PyCsv.FormatRows(new List<IEnumerable<object>> { %s }, ',', %s)" % (cs(r), csstr(lt)), run)

# emit C#
CATS = [("StrRepr", "str() and repr() of floats, ints, longs, bools, None, strings and nested lists, tuples and dicts"),
        ("FmtFloat", "str.format of floats with every presentation type, width, fill, align, sign, comma and precision pyMEP uses, plus error cases"),
        ("FmtInt", "str.format of ints, longs and bools (bools with a precision included), plus error cases"),
        ("FmtIntPrecision", "ints and longs with a float presentation and a precision: IronPython refuses them, DCForge formats float(n) (deliberate difference)"),
        ("FmtStr", "str.format of strings, None and containers"),
        ("FmtMisc", "field numbering, nested specs, conversions, accessors, braces and the Bulk Change sort key"),
        ("PctFloat", "the % operator on floats with flags, widths and precisions"),
        ("PctInt", "the % operator on ints, longs and bools"),
        ("PctStr", "the % operator on strings, None and containers"),
        ("PctMisc", "% with several arguments, '*' widths, mappings and error cases"),
        ("Round", "round(x), round(x, n), int(x), int(round(x))"),
        ("Math", "math.degrees, math.radians, math.hypot, math.copysign, % and // on floats and ints"),
        ("Parse", "float(text) and int(text)"),
        ("Strings", "strip, lstrip, rstrip, split, splitlines and isspace over Unicode whitespace"),
        ("Json", "json.dumps with indent, sort_keys, separators, empty containers, nesting and float repr (ensure_ascii=False)"),
        ("Csv", "csv.writer rows with each lineterminator")]
CHUNK = 400
import System
ver = System.Environment.Version
runtime = (".NET %d" % ver.Major) if ver.Major >= 5 else ".NET Framework 4.x (CLR %s)" % ver
total = sum(len(cases.get(cat, [])) for cat, desc in CATS)
o = []
if XUNIT:
    o.append("// <auto-generated>")
    o.append("// Expected values computed by IronPython 2.7.12 (running on %s) from the" % runtime)
    o.append("// same calls in Python, by tools/PyParity/gen.py --xunit.")
    o.append("// Kinds of cases:")
    for cat, desc in CATS:
        o.append("//   %s (%d): %s" % (cat, len(cases.get(cat, [])), desc))
    o.append("// %d cases in all. Do not edit by hand: regenerate." % total)
    o.append("// </auto-generated>")
    o.append("using System;")
    o.append("using System.Collections.Generic;")
    o.append("using DCForge.Core;")
    o.append("using Xunit;")
    o.append("")
    o.append("namespace DCForge.Tests")
    o.append("{")
    o.append("    public class PyIronGeneratedTests")
    o.append("    {")
    o.append("        private static void C(List<string> f, string x, string expected, Func<string> actual)")
    o.append("        {")
    o.append("            string got;")
    o.append("            try { got = actual(); }")
    o.append("            catch (Exception ex) { f.Add(x + \": expected \" + Show(expected) + \", threw \" + ex.GetType().Name + \": \" + ex.Message); return; }")
    o.append("            if (got != expected) f.Add(x + \": expected \" + Show(expected) + \", got \" + Show(got));")
    o.append("        }")
    o.append("")
    o.append("        private static void E<T>(List<string> f, string x, Func<string> actual) where T : Exception")
    o.append("        {")
    o.append("            try { var got = actual(); f.Add(x + \": expected \" + typeof(T).Name + \", got \" + Show(got)); }")
    o.append("            catch (T) { }")
    o.append("            catch (Exception ex) { f.Add(x + \": expected \" + typeof(T).Name + \", threw \" + ex.GetType().Name + \": \" + ex.Message); }")
    o.append("        }")
    o.append("")
    o.append("        private static string Show(string s) { return s == null ? \"null\" : \"[\" + s.Replace(\"\\r\", \"\\\\r\").Replace(\"\\n\", \"\\\\n\") + \"]\"; }")
    o.append("")
    o.append("        private static void Done(List<string> f) { Assert.True(f.Count == 0, f.Count + \" failures:\\n\" + string.Join(\"\\n\", f.GetRange(0, Math.Min(f.Count, 60)))); }")
    for cat, desc in CATS:
        lines = cases.get(cat, [])
        for k in range(0, len(lines), CHUNK):
            o.append("")
            o.append("        [Fact]")
            o.append("        public void %s_%d()" % (cat, k // CHUNK + 1))
            o.append("        {")
            o.append("            var f = new List<string>();")
            for l in lines[k:k + CHUNK]:
                o.append("            " + l)
            o.append("            Done(f);")
            o.append("        }")
    o.append("    }")
    o.append("}")
else:
    # the check's cases: methods of a partial class whose other half
    # (tools/PyParity/Check/Program.cs) holds C, E, B and the runner
    o.append("// <auto-generated>")
    o.append("// IronPython parity cases, expected texts computed by IronPython 2.7.12 running")
    o.append("// on %s, by tools/PyParity/gen.py. Build output: never check this in." % runtime)
    o.append("// %d cases in all." % total)
    o.append("// </auto-generated>")
    o.append("using System;")
    o.append("using System.Collections.Generic;")
    o.append("using DCForge.Core;")
    o.append("")
    o.append("namespace DCForge.PyParity")
    o.append("{")
    o.append("    internal static partial class Cases")
    o.append("    {")
    o.append("        public const int Count = %d;" % total)
    o.append("        public const string Runtime = %s;" % csstr(runtime))
    names = []
    for cat, desc in CATS:
        lines = cases.get(cat, [])
        for k in range(0, len(lines), CHUNK):
            name = "%s_%d" % (cat, k // CHUNK + 1)
            names.append(name)
            o.append("")
            o.append("        private static void %s(List<string> f)" % name)
            o.append("        {")
            for l in lines[k:k + CHUNK]:
                o.append("            " + l)
            o.append("        }")
    o.append("")
    o.append("        public static readonly Action<List<string>>[] All =")
    o.append("        {")
    for name in names:
        o.append("            %s," % name)
    o.append("        };")
    o.append("    }")
    o.append("}")
out = open(sys.argv[1], "w")
out.write("\n".join(o).encode("ascii") + "\n")
out.close()
print "%d cases, written to %s" % (total, sys.argv[1])
