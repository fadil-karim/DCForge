using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// Fence: the TOC / 'Parameter = equation' machinery (eval_toc,
    /// eval_assign, parse_assignments and their shared core _fence_expr).
    ///
    /// The Python hands the equation to eval() with no builtins and a
    /// namespace of z, e, n, abs, min, max, round and a few math functions.
    /// C# has no eval, so <see cref="PyExpr"/> below is a small interpreter
    /// for the Python 2.7 expression grammar with IronPython's arithmetic
    /// (int floor division, ** and round as IronPython does them, Python 2
    /// mixed-type ordering, the same error texts for the common mistakes).
    /// </summary>
    public static partial class Fence
    {
        /// <summary>
        /// A Python error that is NOT a ValueError (TypeError, AttributeError,
        /// SystemError ...) escaping eval_toc / eval_assign where the Python let
        /// it escape - callers that catch only ValueError must not catch it.
        /// </summary>
        public sealed class PyError : Exception
        {
            public readonly string PyType;
            public PyError(string pyType, string message) : base(message) { PyType = pyType; }
        }

        /// <summary>
        /// Evaluate the TOC equation at one foundation.
        ///
        /// The equation may use the foundation's OWN PARAMETERS by name,
        /// spaces and all - 'Height Offset From Level - Embedment' - or in
        /// [brackets]; <paramref name="params"/> maps parameter name -> value
        /// (lengths in millimetres). Longer names substitute first, so
        /// overlapping names resolve to the longest match.
        ///
        /// Extra variables: z = the draped GROUND level at the post
        /// (millimetres, survey basis), e / n = the survey EASTING / NORTHING
        /// (metres) - plus abs, min, max, round and the math functions (sqrt,
        /// floor, ceil, sin, cos, tan, atan, atan2, log, exp, pow, pi). An
        /// empty equation returns z untouched. Returns the value in
        /// MILLIMETRES; raises ValueError with the reason when the equation
        /// cannot be evaluated.
        /// </summary>
        public static double EvalToc(string formula, double zMm, double eM = 0.0, double nM = 0.0,
                                     IDictionary<string, object> @params = null)
        {
            return PyExpr.ToFloat(FenceExpr(formula, zMm, eM, nM, @params, zMm));
        }

        /// <summary>
        /// One 'Parameter = equation' right-hand side: the same machinery as
        /// EvalToc, but TEXT results are allowed - quote them ('SHS 40x40' or
        /// "SHS 40x40"). Numbers are millimetres. Returns a string or a
        /// double (boxed).
        /// </summary>
        public static object EvalAssign(string expr, double zMm, double eM = 0.0, double nM = 0.0,
                                        IDictionary<string, object> @params = null)
        {
            object v = FenceExpr(expr, zMm, eM, nM, @params, PyExpr.EmptyMarker);
            if (ReferenceEquals(v, PyExpr.EmptyMarker)) throw new ValueError("equation is empty");
            // an equation that evaluates to None is 'empty' too, as in the Python
            if (v == null) throw new ValueError("equation is empty");
            if (v is string) return v;
            return PyExpr.ToFloat(v);
        }

        /// <summary>
        /// [(parameter, equation)] from 'Parameter = equation' LINES (blank
        /// lines and #comments skipped). Raises ValueError naming the bad
        /// line.
        /// </summary>
        public static List<(string Param, string Expr)> ParseAssignments(string text)
        {
            var outList = new List<(string Param, string Expr)>();
            foreach (string raw in Py.SplitLines(text ?? ""))
            {
                string ln = Py.Strip(raw);
                if (ln.Length == 0 || Py.StartsWith(ln, "#")) continue;
                if (!Py.In("=", ln))
                    throw new ValueError(Py.Fmt("'{}' - each line is: Parameter = equation", ln));
                var parts = Py.Split(ln, "=", 1);
                string nm = Py.Strip(parts[0]), ex = Py.Strip(parts[1]);
                if (nm.Length == 0 || ex.Length == 0)
                    throw new ValueError(Py.Fmt("'{}' - each line is: Parameter = equation", ln));
                outList.Add((nm, ex));
            }
            return outList;
        }

        /// <summary>
        /// The shared equation core behind EvalToc / EvalAssign - substitutes
        /// [bracketed] and bare parameter names, then evaluates. Returns the
        /// raw result (number, text, bool, None, tuple ...); an empty equation
        /// returns <paramref name="empty"/>.
        /// </summary>
        public static object FenceExpr(string formula, double zMm, double eM, double nM,
                                       IDictionary<string, object> @params, object empty)
        {
            string f = Py.Strip(formula ?? "");
            if (f.Length == 0) return empty;
            var ns = PyExpr.BaseNamespace(zMm, eM, nM);
            // parameter names -> placeholder variables, [brackets] first
            int box = 0;

            string Hold(object val)
            {
                string v = Py.Fmt("_p{}", box);
                box += 1;
                ns[v] = PyExpr.ToFloat(val);
                return v;
            }

            bool hasParams = @params != null && @params.Count > 0;
            string expr = Regex.Replace(f, @"\[([^\]]+)\]", mo =>
            {
                string name = Py.Strip(mo.Groups[1].Value);
                if (!hasParams || !@params.ContainsKey(name))
                    throw new ValueError(Py.Fmt("equation: parameter '{}' is not on the instance", name));
                return Hold(@params[name]);
            });
            if (hasParams)
            {
                // sorted(params, key=len, reverse=True): stable, longest first
                foreach (string name in Py.Sorted(@params.Keys.ToList(), k => k.Length, reverse: true))
                {
                    string pat = @"(?<!\w)" + Regex.Escape(name) + @"(?!\w)";
                    if (Regex.IsMatch(expr, pat))
                    {
                        string ph = Hold(@params[name]);
                        expr = Regex.Replace(expr, pat, ph.Replace("$", "$$"));
                    }
                }
            }
            try
            {
                return PyExpr.Eval(expr, ns);
            }
            catch (Exception ex)
            {
                throw new ValueError(Py.Fmt(
                    "equation failed: {} - words the equation cannot resolve are treated as PARAMETER names; " +
                    "check the spelling against the instance's parameters", ex.Message));
            }
        }

        /// <summary>
        /// A small interpreter for Python 2.7 expressions (eval mode), with
        /// IronPython's number semantics. Supported: int / long / float /
        /// string literals (prefixes, escapes, triple quotes, adjacent
        /// concatenation), backquote repr, tuples, names, None, calls,
        /// attribute access on the few str / number members an equation can
        /// use, unary + - ~, ** * / // % + - &lt;&lt; &gt;&gt; &amp; ^ |,
        /// chained comparisons (in, not in, is, is not, &lt;&gt;), not / and /
        /// or and conditional expressions. Python constructs an equation has
        /// no use for (lambda, dict / set / list displays, comprehensions,
        /// keyword or star arguments, complex numbers) are reported as syntax
        /// errors.
        /// </summary>
        public static class PyExpr
        {
            /// <summary>Sentinel EvalAssign passes as the empty-equation result (the Python's None).</summary>
            public static readonly object EmptyMarker = new object();

            /// <summary>A builtin / bound method value.</summary>
            public sealed class Fn
            {
                public readonly string Name;
                public readonly Func<object[], object> Call;
                public readonly bool Bound;
                public Fn(string name, Func<object[], object> call, bool bound = false) { Name = name; Call = call; Bound = bound; }
            }

            /// <summary>A Python tuple.</summary>
            public sealed class Tuple
            {
                public readonly object[] Items;
                public Tuple(object[] items) { Items = items; }
            }

            private static PyError TypeErr(string msg) { return new PyError("TypeError", msg); }

            private sealed class ZeroDiv : Exception
            {
                public ZeroDiv(string msg = "Attempted to divide by zero.") : base(msg) { }
            }

            private sealed class SyntaxErr : Exception
            {
                public SyntaxErr(string msg) : base(msg) { }
            }

            // =============================================================
            // namespace
            // =============================================================

            public static Dictionary<string, object> BaseNamespace(double z, double e, double n)
            {
                var ns = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["z"] = z, ["e"] = e, ["n"] = n,
                    ["abs"] = new Fn("abs", Abs),
                    ["min"] = new Fn("min", a => MinMax("min", a)),
                    ["max"] = new Fn("max", a => MinMax("max", a)),
                    ["round"] = new Fn("round", RoundFn),
                };
                ns["sqrt"] = Math1("sqrt", Math.Sqrt);
                ns["floor"] = Math1("floor", Math.Floor);
                ns["ceil"] = Math1("ceil", Math.Ceiling);
                ns["sin"] = Math1("sin", Math.Sin);
                ns["cos"] = Math1("cos", Math.Cos);
                ns["tan"] = Math1("tan", Math.Tan);
                ns["atan"] = Math1("atan", Math.Atan);
                ns["atan2"] = new Fn("atan2", a =>
                {
                    Arity("atan2", a, 2);
                    return Math.Atan2(MathArg(a[0]), MathArg(a[1]));
                });
                ns["log"] = new Fn("log", LogFn);
                ns["exp"] = Math1("exp", Math.Exp);
                ns["pow"] = new Fn("pow", a =>
                {
                    Arity("pow", a, 2);
                    // IronPython's math.pow
                    double v = MathArg(a[0]), ex = MathArg(a[1]);
                    if (v == 1.0 || ex == 0.0) return 1.0;
                    if (double.IsNaN(v) || double.IsNaN(ex)) return double.NaN;
                    if (v == 0.0)
                    {
                        if (ex > 0.0) return 0.0;
                        throw new ValueError("math domain error");
                    }
                    if (double.IsPositiveInfinity(ex))
                    {
                        if (v > 1.0 || v < -1.0) return double.PositiveInfinity;
                        return v == -1.0 ? 1.0 : 0.0;
                    }
                    if (double.IsNegativeInfinity(ex))
                    {
                        if (v > 1.0 || v < -1.0) return 0.0;
                        return v == -1.0 ? 1.0 : double.PositiveInfinity;
                    }
                    return CheckMath(v, ex, Math.Pow(v, ex));
                });
                ns["pi"] = Math.PI;
                ns["fabs"] = Math1("fabs", Math.Abs);
                return ns;
            }

            private static void Arity(string name, object[] a, int n)
            {
                if (a.Length != n)
                {
                    throw TypeErr(Py.Fmt("{}() takes exactly {} argument{} ({} given)",
                                         name, n, n == 1 ? "" : "s", a.Length));
                }
            }

            private static Fn Math1(string name, Func<double, double> f)
            {
                return new Fn(name, a =>
                {
                    Arity(name, a, 1);
                    double x = MathArg(a[0]);
                    return CheckMath(x, f(x));
                });
            }

            /// <summary>IronPython's math-result check: inf from finite input = range error, nan from a number = domain error.</summary>
            private static double CheckMath(double x, double r)
            {
                if (double.IsInfinity(r) && !double.IsInfinity(x) && !double.IsNaN(x)) throw new PyError("OverflowError", "math range error");
                if (double.IsNaN(r) && !double.IsNaN(x)) throw new ValueError("math domain error");
                return r;
            }

            private static double CheckMath(double x, double y, double r)
            {
                bool finiteIn = !double.IsInfinity(x) && !double.IsInfinity(y);
                if (double.IsInfinity(r) && finiteIn && !double.IsNaN(x) && !double.IsNaN(y))
                    throw new PyError("OverflowError", "math range error");
                if (double.IsNaN(r) && !double.IsNaN(x) && !double.IsNaN(y)) throw new ValueError("math domain error");
                return r;
            }

            private static double MathArg(object o)
            {
                if (o is double) return (double)o;
                if (o is long) return (long)o;
                if (o is bool) return (bool)o ? 1.0 : 0.0;
                throw TypeErr("expected float, got " + TypeName(o));
            }

            private static object LogFn(object[] a)
            {
                if (a.Length < 1 || a.Length > 2)
                    throw TypeErr(Py.Fmt("log() takes at most 2 arguments ({} given)", a.Length));
                // IronPython's math.log
                double x = MathArg(a[0]);
                if (a.Length == 1)
                {
                    if (x <= 0.0) throw new ValueError("math domain error");
                    return CheckMath(x, Math.Log(x));
                }
                double b = MathArg(a[1]);
                if (x <= 0.0 || b == 0.0) throw new ValueError("math domain error");
                if (b == 1.0) throw new ZeroDiv("float division");
                if (double.IsPositiveInfinity(b)) return 0.0;
                double r = Math.Log(x, b);
                if (double.IsNaN(r)) throw new ValueError("math domain error");
                if (double.IsInfinity(r)) throw new PyError("OverflowError", "math range error");
                return r;
            }

            private static object Abs(object[] a)
            {
                Arity("abs", a, 1);
                object x = a[0];
                if (x is bool) return (bool)x ? 1L : 0L;
                if (x is long) return IntResult(() => Math.Abs((long)x), () => Math.Abs((double)(long)x));
                if (x is double) return Math.Abs((double)x);
                throw TypeErr("bad operand type for abs(): '" + TypeName(x) + "'");
            }

            /// <summary>IronPython's min / max: two arguments return the SECOND on a tie, more (or one iterable) keep the first.</summary>
            private static object MinMax(string name, object[] a)
            {
                if (a.Length == 0) throw TypeErr(name + " expecting 1 arguments, got 0");
                string op = name == "min" ? "<" : ">";
                if (a.Length == 2) return Compare(op, a[0], a[1]) ? a[0] : a[1];
                IList<object> items;
                if (a.Length == 1)
                {
                    object seq = a[0];
                    if (seq is Tuple) items = ((Tuple)seq).Items;
                    else if (seq is string) items = ((string)seq).Select(c => (object)c.ToString()).ToList();
                    else throw TypeErr(TypeName(seq) + " is not iterable");
                    if (items.Count == 0) throw new ValueError(name == "min" ? "empty sequence" : "max() arg is an empty sequence");
                }
                else items = a;
                object best = items[0];
                for (int i = 1; i < items.Count; i++)
                {
                    if (Compare(op, items[i], best)) best = items[i];
                }
                return best;
            }

            private static object RoundFn(object[] a)
            {
                if (a.Length == 0) throw TypeErr("round() takes at least 1 argument (0 given)");
                if (a.Length > 2) throw TypeErr(Py.Fmt("round() takes at most 2 arguments ({} given)", a.Length));
                object xo = a[0];
                double x = MathArg(xo);
                if (a.Length == 1) return Py.Round(x);
                object no = a[1];
                if (no is double) throw TypeErr("'float' object cannot be interpreted as an index");
                if (!(no is long || no is bool)) throw TypeErr("an integer is required");
                long nd = no is bool ? ((bool)no ? 1 : 0) : (long)no;
                if (nd > int.MaxValue) return x;
                if (nd < int.MinValue) return 0.0;
                double r = Py.Round(x, (int)nd);
                return CheckMath(x, r);
            }

            // =============================================================
            // values
            // =============================================================

            public static string TypeName(object o)
            {
                if (o == null) return "NoneType";
                if (o is bool) return "bool";
                if (o is long) return "int";
                if (o is double) return "float";
                if (o is string) return "str";
                if (o is Tuple) return "tuple";
                if (o is Fn) return "builtin_function_or_method";
                return o.GetType().Name;
            }

            private static bool IsNum(object o) { return o is long || o is double || o is bool; }

            private static bool IsInt(object o) { return o is long || o is bool; }

            private static long AsLong(object o) { return o is bool ? ((bool)o ? 1L : 0L) : (long)o; }

            private static double AsDouble(object o)
            {
                if (o is double) return (double)o;
                return AsLong(o);
            }

            /// <summary>An int result, falling back to a float when it overflows (IronPython would go to a long).</summary>
            private static object IntResult(Func<long> exact, Func<double> approx)
            {
                try
                {
                    return checked(exact());
                }
                catch (OverflowException)
                {
                    return approx();
                }
            }

            public static bool Truthy(object o)
            {
                if (o is Tuple) return ((Tuple)o).Items.Length > 0;
                if (o is Fn) return true;
                return Py.Truthy(o);
            }

            /// <summary>Python float(v) on an equation result (IronPython's messages).</summary>
            public static double ToFloat(object v)
            {
                if (v is double) return (double)v;
                if (v is long) return (long)v;
                if (v is int) return (int)v;
                if (v is bool) return (bool)v ? 1.0 : 0.0;
                var s = v as string;
                if (s != null)
                {
                    double d;
                    if (Py.TryFloat(s, out d)) return d;
                    throw new ValueError("invalid literal for float(): " + s);
                }
                double o;
                if (v != null && !(v is Tuple) && !(v is Fn) && Py.TryFloat(v, out o)) return o;
                if (v == null) throw new PyError("SystemError", "Object reference not set to an instance of an object.");
                throw new PyError("AttributeError", "'" + TypeName(v) + "' object has no attribute '__float__'");
            }

            private static string Repr(object o)
            {
                if (o is Tuple)
                {
                    var t = ((Tuple)o).Items;
                    if (t.Length == 1) return "(" + Repr(t[0]) + ",)";
                    return "(" + string.Join(", ", t.Select(Repr)) + ")";
                }
                if (o is Fn) return "<built-in function " + ((Fn)o).Name + ">";
                return Py.Repr(o);
            }

            private static string StrOf(object o)
            {
                if (o is Tuple || o is Fn) return Repr(o);
                return Py.Str(o);
            }

            /// <summary>Python 2 ordering of any two values (numbers by value, None first, then by type name).</summary>
            public static int Cmp(object a, object b)
            {
                if (IsNum(a) && IsNum(b))
                {
                    if (IsInt(a) && IsInt(b)) return AsLong(a).CompareTo(AsLong(b));
                    return AsDouble(a).CompareTo(AsDouble(b));
                }
                if (a is string && b is string) return Math.Sign(string.CompareOrdinal((string)a, (string)b));
                if (a is Tuple && b is Tuple)
                {
                    var x = ((Tuple)a).Items;
                    var y = ((Tuple)b).Items;
                    int n = Math.Min(x.Length, y.Length);
                    for (int i = 0; i < n; i++)
                    {
                        if (!Eq(x[i], y[i])) return Cmp(x[i], y[i]);
                    }
                    return x.Length.CompareTo(y.Length);
                }
                if (a == null && b == null) return 0;
                if (a == null) return -1;
                if (b == null) return 1;
                if (IsNum(a)) return -1;
                if (IsNum(b)) return 1;
                if (ReferenceEquals(a, b)) return 0;
                int c = Math.Sign(string.CompareOrdinal(TypeName(a), TypeName(b)));
                return c != 0 ? c : Math.Sign(string.CompareOrdinal(Repr(a), Repr(b)));
            }

            public static bool Eq(object a, object b)
            {
                if (IsNum(a) && IsNum(b))
                {
                    if (IsInt(a) && IsInt(b)) return AsLong(a) == AsLong(b);
                    return AsDouble(a) == AsDouble(b);
                }
                if (a == null || b == null) return a == null && b == null;
                if (a is string && b is string) return string.Equals((string)a, (string)b, StringComparison.Ordinal);
                if (a is Tuple && b is Tuple)
                {
                    var x = ((Tuple)a).Items;
                    var y = ((Tuple)b).Items;
                    if (x.Length != y.Length) return false;
                    for (int i = 0; i < x.Length; i++) if (!Eq(x[i], y[i])) return false;
                    return true;
                }
                return ReferenceEquals(a, b);
            }

            private static bool Compare(string op, object a, object b)
            {
                switch (op)
                {
                    case "==": return Eq(a, b);
                    case "!=":
                    case "<>": return !Eq(a, b);
                    case "in": return Contains(b, a);
                    case "not in": return !Contains(b, a);
                    case "is": return Is(a, b);
                    case "is not": return !Is(a, b);
                }
                if (IsNum(a) && IsNum(b) && !(IsInt(a) && IsInt(b)))
                {
                    // float comparisons keep IEEE behaviour with nan
                    double x = AsDouble(a), y = AsDouble(b);
                    switch (op)
                    {
                        case "<": return x < y;
                        case ">": return x > y;
                        case "<=": return x <= y;
                        default: return x >= y;
                    }
                }
                int c = Cmp(a, b);
                switch (op)
                {
                    case "<": return c < 0;
                    case ">": return c > 0;
                    case "<=": return c <= 0;
                    default: return c >= 0;
                }
            }

            private static bool Is(object a, object b)
            {
                if (a == null || b == null) return a == null && b == null;
                if (ReferenceEquals(a, b)) return true;
                // small ints / equal immutable values of one type stand for the same object
                if (a.GetType() != b.GetType()) return false;
                if (a is long || a is bool) return Eq(a, b);
                return false;
            }

            private static bool Contains(object container, object item)
            {
                var s = container as string;
                if (s != null)
                {
                    // IronPython: a non-string never occurs in a string (None fails inside .NET)
                    if (item == null) throw TypeErr("Value cannot be null. (Parameter 'value')");
                    var sub = item as string;
                    if (sub == null) return false;
                    return s.IndexOf(sub, StringComparison.Ordinal) >= 0;
                }
                if (container is Tuple) return ((Tuple)container).Items.Any(x => Eq(x, item));
                throw TypeErr("argument of type '" + TypeName(container) + "' is not iterable");
            }

            // =============================================================
            // operators
            // =============================================================

            private static PyError Unsupported(string op, object a, object b)
            {
                return TypeErr(Py.Fmt("unsupported operand type(s) for {}: '{}' and '{}'", op, TypeName(a), TypeName(b)));
            }

            private static object Repeat(object seq, object count)
            {
                long n = AsLong(count);
                if (seq is string)
                {
                    if (n <= 0) return "";
                    var sb = new StringBuilder();
                    for (long i = 0; i < n; i++) sb.Append((string)seq);
                    return sb.ToString();
                }
                var items = ((Tuple)seq).Items;
                var o = new List<object>();
                for (long i = 0; i < n; i++) o.AddRange(items);
                return new Tuple(o.ToArray());
            }

            private static object Binary(string op, object a, object b)
            {
                bool nums = IsNum(a) && IsNum(b);
                bool ints = IsInt(a) && IsInt(b);
                switch (op)
                {
                    case "+":
                        if (ints) { long x = AsLong(a), y = AsLong(b); return IntResult(() => x + y, () => (double)x + y); }
                        if (nums) return AsDouble(a) + AsDouble(b);
                        if (a is string && b is string) return (string)a + (string)b;
                        if (a is Tuple && b is Tuple) return new Tuple(((Tuple)a).Items.Concat(((Tuple)b).Items).ToArray());
                        throw Unsupported(op, a, b);
                    case "-":
                        if (ints) { long x = AsLong(a), y = AsLong(b); return IntResult(() => x - y, () => (double)x - y); }
                        if (nums) return AsDouble(a) - AsDouble(b);
                        throw Unsupported(op, a, b);
                    case "*":
                        if (ints) { long x = AsLong(a), y = AsLong(b); return IntResult(() => x * y, () => (double)x * y); }
                        if (nums) return AsDouble(a) * AsDouble(b);
                        if ((a is string || a is Tuple) && IsInt(b)) return Repeat(a, b);
                        if ((b is string || b is Tuple) && IsInt(a)) return Repeat(b, a);
                        if ((a is string || a is Tuple) && b is double)
                            throw TypeErr("can't multiply sequence by non-int of type 'float'");
                        if ((b is string || b is Tuple) && a is double)
                            throw TypeErr("can't multiply sequence by non-int of type 'float'");
                        throw Unsupported(op, a, b);
                    case "/":
                        // Python 2 classic division: ints floor-divide
                        if (ints)
                        {
                            long x = AsLong(a), y = AsLong(b);
                            if (y == 0) throw new ZeroDiv();
                            return IntResult(() => Py.FloorDiv(x, y), () => Math.Floor((double)x / y));
                        }
                        if (nums)
                        {
                            double y = AsDouble(b);
                            if (y == 0.0) throw new ZeroDiv();
                            return AsDouble(a) / y;
                        }
                        throw Unsupported(op, a, b);
                    case "//":
                        if (ints)
                        {
                            long x = AsLong(a), y = AsLong(b);
                            if (y == 0) throw new ZeroDiv();
                            return IntResult(() => Py.FloorDiv(x, y), () => Math.Floor((double)x / y));
                        }
                        if (nums)
                        {
                            double y = AsDouble(b);
                            if (y == 0.0) throw new ZeroDiv();
                            return Math.Floor(AsDouble(a) / y);
                        }
                        throw Unsupported(op, a, b);
                    case "%":
                        if (a is string) return Percent((string)a, b);
                        if (ints)
                        {
                            long x = AsLong(a), y = AsLong(b);
                            if (y == 0) throw new ZeroDiv();
                            return Py.Mod(x, y);
                        }
                        if (nums) return FloatMod(AsDouble(a), AsDouble(b));
                        throw Unsupported(op, a, b);
                    case "**":
                        if (ints) return IntPow(AsLong(a), AsLong(b));
                        if (nums) return FloatPow(AsDouble(a), AsDouble(b));
                        throw Unsupported(op, a, b);
                    case "<<":
                    case ">>":
                    case "&":
                    case "|":
                    case "^":
                        if (!ints) throw Unsupported(op, a, b);
                        return Bitwise(op, AsLong(a), AsLong(b));
                }
                throw new SyntaxErr("invalid syntax");
            }

            /// <summary>str % args, with Python's argument-count checks (Py.Pct does the formatting).</summary>
            private static string Percent(string fmt, object b)
            {
                object[] args = b is Tuple ? ((Tuple)b).Items.Select(PctArg).ToArray() : new[] { PctArg(b) };
                int need = 0, i = 0;
                bool mapping = false;
                while (i < fmt.Length)
                {
                    if (fmt[i] != '%') { i++; continue; }
                    i++;
                    if (i >= fmt.Length) break;                 // Py.Pct reports the incomplete format
                    if (fmt[i] == '%') { i++; continue; }
                    if (fmt[i] == '(')
                    {
                        mapping = true;
                        int e = fmt.IndexOf(')', i);
                        i = e < 0 ? fmt.Length : e + 1;
                    }
                    else need++;
                    while (i < fmt.Length && "-+ #0".IndexOf(fmt[i]) >= 0) i++;
                    if (i < fmt.Length && fmt[i] == '*') { need++; i++; }
                    while (i < fmt.Length && IsDigit(fmt[i])) i++;
                    if (i < fmt.Length && fmt[i] == '.')
                    {
                        i++;
                        if (i < fmt.Length && fmt[i] == '*') { need++; i++; }
                        while (i < fmt.Length && IsDigit(fmt[i])) i++;
                    }
                    while (i < fmt.Length && "lLh".IndexOf(fmt[i]) >= 0) i++;
                    i++;
                }
                if (mapping) throw TypeErr("format requires a mapping");
                if (args.Length < need) throw TypeErr("not enough arguments for format string");
                if (args.Length > need) throw TypeErr("not all arguments converted during string formatting");
                return Py.Pct(fmt, args);
            }

            private static object PctArg(object o)
            {
                if (o is long) return o;
                if (o is Tuple || o is Fn) return Repr(o);
                return o;
            }

            /// <summary>IronPython float %: IEEE remainder, then the sign of the divisor.</summary>
            private static double FloatMod(double x, double y)
            {
                if (y == 0.0) throw new ZeroDiv();
                double r = Math.IEEERemainder(x, y);
                if (r != 0.0)
                {
                    if (y < 0.0 != r < 0.0) r += y;
                }
                else
                {
                    r = Py.CopySign(0.0, y);
                }
                return r;
            }

            /// <summary>IronPython int ** int.</summary>
            private static object IntPow(long x, long p)
            {
                if (p == 0) return 1L;
                if (p < 0)
                {
                    if (x == 0) throw new ZeroDiv("0.0 cannot be raised to a negative power");
                    return FloatPow(x, p);
                }
                try
                {
                    long num = x, result = 1;
                    long power = p;
                    checked
                    {
                        while (power != 0)
                        {
                            if ((power & 1) != 0) result *= num;
                            if (power == 1) break;
                            num *= num;
                            power >>= 1;
                        }
                    }
                    return result;
                }
                catch (OverflowException)
                {
                    return Math.Pow(x, p);
                }
            }

            /// <summary>IronPython float ** float (DoubleOps.Power).</summary>
            private static double FloatPow(double x, double y)
            {
                if (x == 1.0 || y == 0.0) return 1.0;
                if (double.IsNaN(x) || double.IsNaN(y)) return double.NaN;
                if (x == 0.0)
                {
                    if (y > 0.0) return y % 2.0 == 1.0 ? x : 0.0;
                    if (double.IsNegativeInfinity(y)) return double.PositiveInfinity;
                    throw new ZeroDiv("0.0 cannot be raised to a negative power");
                }
                if (double.IsPositiveInfinity(y))
                {
                    if (x > 1.0 || x < -1.0) return double.PositiveInfinity;
                    if (x == -1.0) return 1.0;
                    return 0.0;
                }
                if (double.IsNegativeInfinity(y))
                {
                    if (x > 1.0 || x < -1.0) return 0.0;
                    if (x == -1.0) return 1.0;
                    return double.PositiveInfinity;
                }
                if (double.IsNegativeInfinity(x))
                {
                    if (Math.Abs(y % 2.0) == 1.0) return y > 0.0 ? double.NegativeInfinity : -0.0;
                    return y > 0.0 ? double.PositiveInfinity : 0.0;
                }
                if (x < 0.0 && Math.Floor(y) != y) throw new ValueError("negative number cannot be raised to fraction");
                return CheckMath(x, y, Math.Pow(x, y));
            }

            private static object Bitwise(string op, long x, long y)
            {
                switch (op)
                {
                    case "&": return x & y;
                    case "|": return x | y;
                    case "^": return x ^ y;
                    case "<<":
                        if (y < 0) throw new ValueError("negative shift count");
                        if (x == 0) return 0L;
                        if (y >= 63 || Math.Abs(x) > (long.MaxValue >> (int)y)) return x * Math.Pow(2.0, y);
                        return x << (int)y;
                    default:
                        if (y < 0) throw new ValueError("negative shift count");
                        if (y >= 63) return x < 0 ? -1L : 0L;
                        return x >> (int)y;
                }
            }

            private static object Unary(string op, object a)
            {
                if (op == "not") return !Truthy(a);
                if (IsNum(a))
                {
                    if (op == "+") return IsInt(a) ? (object)AsLong(a) : AsDouble(a);
                    if (op == "-")
                    {
                        if (IsInt(a)) { long x = AsLong(a); return IntResult(() => -x, () => -(double)x); }
                        return -AsDouble(a);
                    }
                    if (op == "~" && IsInt(a)) return ~AsLong(a);
                }
                throw TypeErr("bad operand type for unary " + op + ": '" + TypeName(a) + "'");
            }

            // =============================================================
            // attributes
            // =============================================================

            private static object GetAttr(object o, string name)
            {
                var s = o as string;
                if (s != null)
                {
                    switch (name)
                    {
                        case "format": return new Fn("format", a => Py.Fmt(s, a.Select(PctArg).ToArray()), true);
                        case "upper": return StrMethod(name, () => s.ToUpperInvariant());
                        case "lower": return StrMethod(name, () => s.ToLowerInvariant());
                        case "strip": return new Fn(name, a => Py.Strip(s, a.Length > 0 ? (string)a[0] : null), true);
                        case "lstrip": return new Fn(name, a => Py.LStrip(s, a.Length > 0 ? (string)a[0] : null), true);
                        case "rstrip": return new Fn(name, a => Py.RStrip(s, a.Length > 0 ? (string)a[0] : null), true);
                        case "title": return StrMethod(name, () => Py.Title(s));
                        case "capitalize": return StrMethod(name, () => Py.Capitalize(s));
                        case "replace":
                            return new Fn(name, a =>
                            {
                                if (a.Length != 2 || !(a[0] is string) || !(a[1] is string))
                                    throw TypeErr("replace() takes exactly 2 string arguments");
                                return ((string)a[0]).Length == 0 ? s : s.Replace((string)a[0], (string)a[1]);
                            }, true);
                        case "zfill":
                            return new Fn(name, a =>
                            {
                                if (a.Length != 1 || !IsInt(a[0])) throw TypeErr("zfill() takes exactly 1 integer argument");
                                return Py.ZFill(s, (int)AsLong(a[0]));
                            }, true);
                    }
                }
                else if (IsNum(o))
                {
                    switch (name)
                    {
                        case "real": return IsInt(o) ? (object)AsLong(o) : AsDouble(o);
                        case "imag": return IsInt(o) ? (object)0L : 0.0;
                        case "conjugate": return new Fn(name, a => IsInt(o) ? (object)AsLong(o) : AsDouble(o), true);
                        case "is_integer":
                            if (o is double)
                            {
                                double d = (double)o;
                                return new Fn(name, a => !double.IsInfinity(d) && !double.IsNaN(d) && Math.Floor(d) == d, true);
                            }
                            break;
                    }
                }
                throw new PyError("AttributeError", "'" + TypeName(o) + "' object has no attribute '" + name + "'");
            }

            private static Fn StrMethod(string name, Func<object> f)
            {
                return new Fn(name, a =>
                {
                    if (a.Length != 0) throw TypeErr(Py.Fmt("{}() takes no arguments ({} given)", name, a.Length));
                    return f();
                }, true);
            }

            // =============================================================
            // tokenizer
            // =============================================================

            private enum Tk { Name, Number, Str, Op, Newline, End }

            private struct Token
            {
                public Tk Kind;
                public string Text;
                public object Value;
            }

            private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
            {
                "and", "as", "assert", "break", "class", "continue", "def", "del", "elif", "else", "except",
                "exec", "finally", "for", "from", "global", "if", "import", "in", "is", "lambda", "not", "or",
                "pass", "print", "raise", "return", "try", "while", "with", "yield",
            };

            private static bool IsIdStart(char c) { return c == '_' || char.IsLetter(c); }

            private static bool IsIdChar(char c) { return c == '_' || char.IsLetterOrDigit(c); }

            private static List<Token> Tokenize(string s)
            {
                var toks = new List<Token>();
                int i = 0, depth = 0;
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == ' ' || c == '\t' || c == '\f') { i++; continue; }
                    if (c == '\\' && i + 1 < s.Length && (s[i + 1] == '\n' || s[i + 1] == '\r'))
                    {
                        i += 2;
                        continue;
                    }
                    if (c == '#')
                    {
                        while (i < s.Length && s[i] != '\n' && s[i] != '\r') i++;
                        continue;
                    }
                    if (c == '\n' || c == '\r')
                    {
                        if (depth == 0) toks.Add(new Token { Kind = Tk.Newline, Text = "\n" });
                        i++;
                        continue;
                    }
                    // string literal (with an optional u / b / r prefix)
                    int pre = 0;
                    while (pre < 2 && i + pre < s.Length && "uUbBrR".IndexOf(s[i + pre]) >= 0) pre++;
                    if (i + pre < s.Length && (s[i + pre] == '\'' || s[i + pre] == '"') &&
                        (pre == 0 || IsStringPrefix(s.Substring(i, pre))))
                    {
                        toks.Add(LexString(s, ref i, pre));
                        continue;
                    }
                    if (IsDigit(c) || (c == '.' && i + 1 < s.Length && IsDigit(s[i + 1])))
                    {
                        toks.Add(LexNumber(s, ref i));
                        continue;
                    }
                    if (IsIdStart(c))
                    {
                        int st = i;
                        while (i < s.Length && IsIdChar(s[i])) i++;
                        toks.Add(new Token { Kind = Tk.Name, Text = s.Substring(st, i - st) });
                        continue;
                    }
                    string two = i + 1 < s.Length ? s.Substring(i, 2) : "";
                    if (two == "**" || two == "//" || two == "<<" || two == ">>" || two == "<=" || two == ">=" ||
                        two == "==" || two == "!=" || two == "<>")
                    {
                        toks.Add(new Token { Kind = Tk.Op, Text = two });
                        i += 2;
                        continue;
                    }
                    if (c == '(' || c == '[' || c == '{') depth++;
                    if ((c == ')' || c == ']' || c == '}') && depth > 0) depth--;
                    toks.Add(new Token { Kind = Tk.Op, Text = c.ToString() });
                    i++;
                }
                toks.Add(new Token { Kind = Tk.End, Text = "" });
                return toks;
            }

            private static bool IsStringPrefix(string p)
            {
                string l = p.ToLowerInvariant();
                return l == "u" || l == "b" || l == "r" || l == "ur" || l == "br";
            }

            private static Token LexString(string s, ref int i, int pre)
            {
                string prefix = s.Substring(i, pre).ToLowerInvariant();
                bool raw = prefix.IndexOf('r') >= 0;
                bool uni = prefix.IndexOf('u') >= 0;
                i += pre;
                char q = s[i];
                bool triple = i + 2 < s.Length && s[i + 1] == q && s[i + 2] == q;
                i += triple ? 3 : 1;
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= s.Length)
                    {
                        throw new SyntaxErr(triple ? "EOF while scanning triple-quoted string literal"
                                                   : "EOL while scanning single-quoted string");
                    }
                    char c = s[i];
                    if (!triple && (c == '\n' || c == '\r')) throw new SyntaxErr("EOL while scanning single-quoted string");
                    if (c == q)
                    {
                        if (!triple) { i++; break; }
                        if (i + 2 < s.Length && s[i + 1] == q && s[i + 2] == q) { i += 3; break; }
                        sb.Append(c);
                        i++;
                        continue;
                    }
                    if (c == '\\' && i + 1 < s.Length)
                    {
                        char d = s[i + 1];
                        if (raw)
                        {
                            sb.Append(c).Append(d);
                            i += 2;
                            continue;
                        }
                        i += 2;
                        switch (d)
                        {
                            case '\n': break;
                            case '\\': sb.Append('\\'); break;
                            case '\'': sb.Append('\''); break;
                            case '"': sb.Append('"'); break;
                            case 'a': sb.Append('\a'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'v': sb.Append('\v'); break;
                            case 'x':
                                if (i + 2 <= s.Length && IsHex(s[i]) && IsHex(s[i + 1]))
                                {
                                    sb.Append((char)Convert.ToInt32(s.Substring(i, 2), 16));
                                    i += 2;
                                }
                                else throw new SyntaxErr("invalid \\x escape");
                                break;
                            case 'u':
                            case 'U':
                                {
                                    int n = d == 'u' ? 4 : 8;
                                    if (!uni) { sb.Append('\\').Append(d); break; }
                                    if (i + n > s.Length || !s.Substring(i, n).All(IsHex))
                                        throw new SyntaxErr("truncated \\" + d + "XXXX escape");
                                    sb.Append(char.ConvertFromUtf32(Convert.ToInt32(s.Substring(i, n), 16)));
                                    i += n;
                                    break;
                                }
                            default:
                                if (d >= '0' && d <= '7')
                                {
                                    int v = d - '0', k = 0;
                                    while (k < 2 && i < s.Length && s[i] >= '0' && s[i] <= '7')
                                    {
                                        v = v * 8 + (s[i] - '0');
                                        i++;
                                        k++;
                                    }
                                    sb.Append((char)v);
                                }
                                else
                                {
                                    sb.Append('\\').Append(d);
                                }
                                break;
                        }
                        continue;
                    }
                    sb.Append(c);
                    i++;
                }
                return new Token { Kind = Tk.Str, Text = sb.ToString(), Value = sb.ToString() };
            }

            private static bool IsDigit(char c) { return c >= '0' && c <= '9'; }

            private static bool IsHex(char c)
            {
                return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            }

            private static Token LexNumber(string s, ref int i)
            {
                int st = i;
                if (s[i] == '0' && i + 1 < s.Length && "xXoObB".IndexOf(s[i + 1]) >= 0)
                {
                    char kind = char.ToLowerInvariant(s[i + 1]);
                    int b = kind == 'x' ? 16 : kind == 'o' ? 8 : 2;
                    i += 2;
                    int ds = i;
                    while (i < s.Length && DigitOk(s[i], b)) i++;
                    if (i == ds || (i < s.Length && IsIdChar(s[i]) && s[i] != 'l' && s[i] != 'L'))
                        throw new SyntaxErr("invalid token");
                    long v = ParseBase(s.Substring(ds, i - ds), b);
                    if (i < s.Length && (s[i] == 'l' || s[i] == 'L')) i++;
                    return new Token { Kind = Tk.Number, Text = s.Substring(st, i - st), Value = v };
                }
                while (i < s.Length && IsDigit(s[i])) i++;
                bool isFloat = false;
                if (i < s.Length && s[i] == '.')
                {
                    isFloat = true;
                    i++;
                    while (i < s.Length && IsDigit(s[i])) i++;
                }
                if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
                {
                    int k = i + 1;
                    if (k < s.Length && (s[k] == '+' || s[k] == '-')) k++;
                    if (k < s.Length && IsDigit(s[k]))
                    {
                        isFloat = true;
                        i = k;
                        while (i < s.Length && IsDigit(s[i])) i++;
                    }
                }
                string text = s.Substring(st, i - st);
                if (i < s.Length && (s[i] == 'j' || s[i] == 'J'))
                    throw new SyntaxErr("complex numbers are not supported in an equation");
                if (isFloat)
                {
                    double d;
                    if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                        d = double.PositiveInfinity;
                    return new Token { Kind = Tk.Number, Text = text, Value = d };
                }
                object val;
                if (text.Length > 1 && text[0] == '0')
                {
                    // Python 2: a leading zero means octal
                    foreach (char c in text)
                    {
                        if (c > '7') throw new SyntaxErr("bad char for the integer value: '" + c + "' (base 8)");
                    }
                    val = ParseBase(text, 8);
                }
                else
                {
                    long v;
                    if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out v)) val = v;
                    else val = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
                }
                if (i < s.Length && (s[i] == 'l' || s[i] == 'L')) i++;
                return new Token { Kind = Tk.Number, Text = text, Value = val };
            }

            private static bool DigitOk(char c, int b)
            {
                if (b == 16) return IsHex(c);
                if (b == 8) return c >= '0' && c <= '7';
                return c == '0' || c == '1';
            }

            private static long ParseBase(string digits, int b)
            {
                long v = 0;
                foreach (char c in digits)
                {
                    int d = Convert.ToInt32(c.ToString(), 16);
                    v = checked(v * b + d);
                }
                return v;
            }

            // =============================================================
            // parser -> closures
            // =============================================================

            private delegate object Node(Dictionary<string, object> ns);

            private sealed class Parser
            {
                private readonly List<Token> _t;
                private int _p;

                public Parser(List<Token> toks) { _t = toks; }

                private Token Cur { get { return _t[_p]; } }

                private bool IsOp(string op) { return Cur.Kind == Tk.Op && Cur.Text == op; }

                private bool IsKw(string kw) { return Cur.Kind == Tk.Name && Cur.Text == kw; }

                private Exception Unexpected()
                {
                    var t = Cur;
                    if (t.Kind == Tk.End) return new SyntaxErr("unexpected EOF while parsing");
                    if (t.Kind == Tk.Number || t.Kind == Tk.Str) return new SyntaxErr("invalid syntax");
                    if (t.Kind == Tk.Newline)
                    {
                        // the token after the line break is the one reported
                        int k = _p;
                        while (_t[k].Kind == Tk.Newline) k++;
                        if (_t[k].Kind == Tk.End) return new SyntaxErr("unexpected EOF while parsing");
                        return new SyntaxErr("unexpected token '" + _t[k].Text + "'");
                    }
                    return new SyntaxErr("unexpected token '" + t.Text + "'");
                }

                public Node ParseInput()
                {
                    Node n = TestList();
                    while (Cur.Kind == Tk.Newline) _p++;
                    if (Cur.Kind != Tk.End) throw Unexpected();
                    return n;
                }

                private bool StartsExpr()
                {
                    var t = Cur;
                    if (t.Kind == Tk.Number || t.Kind == Tk.Str) return true;
                    if (t.Kind == Tk.Name) return !Keywords.Contains(t.Text) || t.Text == "not" || t.Text == "lambda";
                    if (t.Kind == Tk.Op) return t.Text == "(" || t.Text == "-" || t.Text == "+" || t.Text == "~" ||
                                                t.Text == "`" || t.Text == "[" || t.Text == "{";
                    return false;
                }

                private Node TestList()
                {
                    var items = new List<Node> { Test() };
                    bool comma = false;
                    while (IsOp(","))
                    {
                        comma = true;
                        _p++;
                        if (!StartsExpr()) break;
                        items.Add(Test());
                    }
                    if (!comma) return items[0];
                    return ns => new Tuple(items.Select(n => n(ns)).ToArray());
                }

                private Node Test()
                {
                    if (IsKw("lambda")) throw Unexpected();
                    Node body = OrTest();
                    if (IsKw("if"))
                    {
                        _p++;
                        Node cond = OrTest();
                        if (!IsKw("else")) throw Unexpected();
                        _p++;
                        Node other = Test();
                        return ns => Truthy(cond(ns)) ? body(ns) : other(ns);
                    }
                    return body;
                }

                private Node OrTest()
                {
                    Node left = AndTest();
                    while (IsKw("or"))
                    {
                        _p++;
                        Node l = left, r = AndTest();
                        left = ns =>
                        {
                            object v = l(ns);
                            return Truthy(v) ? v : r(ns);
                        };
                    }
                    return left;
                }

                private Node AndTest()
                {
                    Node left = NotTest();
                    while (IsKw("and"))
                    {
                        _p++;
                        Node l = left, r = NotTest();
                        left = ns =>
                        {
                            object v = l(ns);
                            return Truthy(v) ? r(ns) : v;
                        };
                    }
                    return left;
                }

                private Node NotTest()
                {
                    if (IsKw("not"))
                    {
                        _p++;
                        Node inner = NotTest();
                        return ns => !Truthy(inner(ns));
                    }
                    return Comparison();
                }

                private string CompOp()
                {
                    if (Cur.Kind == Tk.Op)
                    {
                        switch (Cur.Text)
                        {
                            case "<": case ">": case "==": case ">=": case "<=": case "<>": case "!=":
                                string o = Cur.Text;
                                _p++;
                                return o;
                        }
                        return null;
                    }
                    if (IsKw("in")) { _p++; return "in"; }
                    if (IsKw("is"))
                    {
                        _p++;
                        if (IsKw("not")) { _p++; return "is not"; }
                        return "is";
                    }
                    if (IsKw("not") && _t[_p + 1].Kind == Tk.Name && _t[_p + 1].Text == "in")
                    {
                        _p += 2;
                        return "not in";
                    }
                    return null;
                }

                private Node Comparison()
                {
                    Node first = Expr();
                    var ops = new List<string>();
                    var rights = new List<Node>();
                    string op;
                    while ((op = CompOp()) != null)
                    {
                        ops.Add(op);
                        rights.Add(Expr());
                    }
                    if (ops.Count == 0) return first;
                    return ns =>
                    {
                        object l = first(ns);
                        for (int k = 0; k < ops.Count; k++)
                        {
                            object r = rights[k](ns);
                            if (!Compare(ops[k], l, r)) return false;
                            l = r;
                        }
                        return true;
                    };
                }

                private Node BinaryLevel(Func<Node> next, params string[] ops)
                {
                    Node left = next();
                    while (Cur.Kind == Tk.Op && ops.Contains(Cur.Text))
                    {
                        string op = Cur.Text;
                        _p++;
                        Node l = left, r = next();
                        left = ns => Binary(op, l(ns), r(ns));
                    }
                    return left;
                }

                private Node Expr() { return BinaryLevel(XorExpr, "|"); }

                private Node XorExpr() { return BinaryLevel(AndExpr, "^"); }

                private Node AndExpr() { return BinaryLevel(ShiftExpr, "&"); }

                private Node ShiftExpr() { return BinaryLevel(ArithExpr, "<<", ">>"); }

                private Node ArithExpr() { return BinaryLevel(Term, "+", "-"); }

                private Node Term() { return BinaryLevel(Factor, "*", "/", "//", "%"); }

                private Node Factor()
                {
                    if (IsOp("+") || IsOp("-") || IsOp("~"))
                    {
                        string op = Cur.Text;
                        _p++;
                        Node inner = Factor();
                        return ns => Unary(op, inner(ns));
                    }
                    return Power();
                }

                private Node Power()
                {
                    Node n = Atom();
                    while (true)
                    {
                        if (IsOp("("))
                        {
                            _p++;
                            var args = new List<Node>();
                            while (!IsOp(")"))
                            {
                                if (IsOp("*") || IsOp("**")) throw Unexpected();
                                args.Add(Test());
                                if (IsOp("=")) throw Unexpected();
                                if (IsOp(",")) { _p++; continue; }
                                if (!IsOp(")")) throw Unexpected();
                            }
                            _p++;
                            Node callee = n;
                            n = ns =>
                            {
                                object f = callee(ns);
                                var argv = args.Select(a => a(ns)).ToArray();
                                var fn = f as Fn;
                                if (fn == null) throw TypeErr(TypeName(f) + " is not callable");
                                return fn.Call(argv);
                            };
                            continue;
                        }
                        if (IsOp("."))
                        {
                            _p++;
                            if (Cur.Kind != Tk.Name || Keywords.Contains(Cur.Text)) throw new SyntaxErr("syntax error");
                            string attr = Cur.Text;
                            _p++;
                            Node target = n;
                            n = ns => GetAttr(target(ns), attr);
                            continue;
                        }
                        break;
                    }
                    if (IsOp("**"))
                    {
                        _p++;
                        Node b = n, ex = Factor();
                        return ns => Binary("**", b(ns), ex(ns));
                    }
                    return n;
                }

                private Node Atom()
                {
                    var t = Cur;
                    switch (t.Kind)
                    {
                        case Tk.Number:
                            {
                                _p++;
                                object v = t.Value;
                                return ns => v;
                            }
                        case Tk.Str:
                            {
                                var sb = new StringBuilder();
                                while (Cur.Kind == Tk.Str)
                                {
                                    sb.Append((string)Cur.Value);
                                    _p++;
                                }
                                string v = sb.ToString();
                                return ns => v;
                            }
                        case Tk.Name:
                            {
                                if (t.Text == "None")
                                {
                                    _p++;
                                    return ns => null;
                                }
                                if (Keywords.Contains(t.Text)) throw Unexpected();
                                _p++;
                                string name = t.Text;
                                return ns =>
                                {
                                    object v;
                                    if (ns.TryGetValue(name, out v)) return v;
                                    throw new PyError("NameError", "name '" + name + "' is not defined");
                                };
                            }
                        case Tk.Op:
                            if (t.Text == "(")
                            {
                                _p++;
                                if (IsOp(")"))
                                {
                                    _p++;
                                    return ns => new Tuple(new object[0]);
                                }
                                Node inner = TestList();
                                if (!IsOp(")")) throw Unexpected();
                                _p++;
                                return inner;
                            }
                            if (t.Text == "`")
                            {
                                _p++;
                                Node inner = TestList();
                                if (!IsOp("`")) throw Unexpected();
                                _p++;
                                return ns => Repr(inner(ns));
                            }
                            throw Unexpected();
                    }
                    throw Unexpected();
                }
            }

            /// <summary>eval(expr) in the given namespace (no builtins).</summary>
            public static object Eval(string expr, Dictionary<string, object> ns)
            {
                Node root = new Parser(Tokenize(expr)).ParseInput();
                return root(ns);
            }
        }
    }
}
