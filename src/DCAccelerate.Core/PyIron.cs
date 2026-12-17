// Derived from IronPython 2.7.12 (https://github.com/IronLanguages/ironpython2),
// Copyright (c) .NET Foundation and Contributors, licensed under the Apache
// License, Version 2.0. Modified for DCAccelerate: the pieces of IronPython's
// runtime that turn numbers into text (DoubleOps, Int32Ops, BigIntegerOps,
// BoolOps and ObjectOps __format__ / __str__ / __repr__, StringFormatSpec,
// StringFormatter - the % operator -, NewStringFormatter - str.format -,
// FormattingHelper, LiteralParser.ParseFloat, MathUtils.Round / Hypot and
// PythonOps.CheckMath) taken out of the interpreter and made to work on plain
// .NET values. They make the SAME .NET calls IronPython makes (the same
// double.ToString format strings, the same Math.Round modes), so DCAccelerate
// prints what pyMEP printed on every runtime IronPython itself ran on.
// Culture-dependent calls are pinned to the invariant culture.
// The licence text is in THIRD-PARTY-NOTICES.txt, which ships with every version.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace DCAccelerate.Core
{
    /// <summary>
    /// IronPython 2.7.12's number-to-text machinery, used by <see cref="Py"/>,
    /// <see cref="Json"/> and <see cref="PyCsv"/>. Values reach it normalised
    /// (see <see cref="Norm"/>): None = null, bool, int (Python int),
    /// BigInteger (Python long), double (Python float), string (str).
    /// </summary>
    internal static class PyIron
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // =================================================================
        // value model
        // =================================================================

        /// <summary>
        /// The Python value a .NET value stands for: whole numbers that fit in
        /// 32 bits are ints (IronPython's int is System.Int32), bigger ones are
        /// longs (BigInteger); float32 / decimal become floats; a char is a
        /// one-character str. Anything else is returned unchanged.
        /// </summary>
        internal static object Norm(object o)
        {
            if (o == null || o is string || o is bool || o is double || o is int) return o;
            if (o is long)
            {
                long l = (long)o;
                if (l >= int.MinValue && l <= int.MaxValue) return (int)l;
                return new BigInteger(l);
            }
            if (o is short || o is sbyte || o is byte || o is ushort) return Convert.ToInt32(o, Inv);
            if (o is uint)
            {
                uint u = (uint)o;
                if (u <= int.MaxValue) return (int)u;
                return new BigInteger(u);
            }
            if (o is ulong)
            {
                ulong u = (ulong)o;
                if (u <= int.MaxValue) return (int)u;
                return new BigInteger(u);
            }
            if (o is BigInteger)
            {
                var b = (BigInteger)o;
                if (b >= int.MinValue && b <= int.MaxValue) return (int)b;
                return b;
            }
            if (o is float) return Py.FloatToDoubleShort((float)o);
            if (o is decimal) return (double)(decimal)o;
            if (o is char) return ((char)o).ToString();
            return o;
        }

        // =================================================================
        // DoubleOps
        // =================================================================

        internal static int Sign(double value)
        {
            if (value == 0.0) return double.IsPositiveInfinity(1.0 / value) ? 1 : -1;
            return value > 0.0 ? 1 : -1;
        }

        internal static double CopySign(double value, double sign)
        {
            return Sign(sign) * Math.Abs(value);
        }

        /// <summary>float.__str__: "%.12g" with ".0" after a whole number.</summary>
        internal static string DoubleStr(double x)
        {
            var f = new PercentFormatter("%.12g", x, false);
            f.TrailingZeroAfterWholeFloat = true;
            return f.Format();
        }

        /// <summary>float.__repr__: "%.17g" (".0" after a whole number) when it reads back, else ToString("R").</summary>
        internal static string DoubleRepr(double self)
        {
            if (double.IsNaN(self)) return "nan";
            var f = new PercentFormatter("%.17g", self, false);
            f.TrailingZeroAfterWholeFloat = true;
            string text = f.Format();
            if (LiteralParseFloat(text) == self) return text;
            return self.ToString("R", Inv);
        }

        /// <summary>LiteralParser.ParseFloat: the parser behind float literals and float(text).</summary>
        internal static double LiteralParseFloat(string text)
        {
            if (text != null && text.Length > 0 && text[text.Length - 1] == '\0')
                throw new ValueError("null byte in float literal");
            try
            {
                string text2 = ReplaceUnicodeDigits(text);
                switch (Py.LStrip(text2.ToLowerInvariant()))
                {
                    case "nan": case "+nan": case "-nan": return double.NaN;
                    case "inf": case "+inf": return double.PositiveInfinity;
                    case "-inf": return double.NegativeInfinity;
                    default:
                        double num = double.Parse(text2, NumberStyles.Float, Inv);
                        if (num != 0.0 || !Py.LStrip(text).StartsWith("-", StringComparison.Ordinal)) return num;
                        return -0.0;
                }
            }
            catch (OverflowException)
            {
                return Py.LStrip(text).StartsWith("-", StringComparison.Ordinal) ? double.NegativeInfinity : double.PositiveInfinity;
            }
        }

        private static string ReplaceUnicodeDigits(string text)
        {
            StringBuilder sb = null;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] >= (char)0x0660 && text[i] <= (char)0x0669)
                {
                    if (sb == null) sb = new StringBuilder(text);
                    sb[i] = (char)(text[i] - 1632 + 48);
                }
            }
            return sb != null ? sb.ToString() : text;
        }

        /// <summary>float(text) (DoubleOps.ParseFloat): ValueError "invalid literal for float(): text".</summary>
        internal static double FloatFromString(string x)
        {
            try
            {
                double? special = TryParseSpecialFloat(x);
                if (special.HasValue) return special.Value;
                return LiteralParseFloat(x);
            }
            catch (FormatException)
            {
                throw new ValueError("invalid literal for float(): " + x);
            }
        }

        private static double? TryParseSpecialFloat(string self)
        {
            switch (self.ToLowerInvariant())
            {
                case "inf": case "+inf": case "infinity": case "+infinity": return double.PositiveInfinity;
                case "-inf": case "-infinity": return double.NegativeInfinity;
                case "nan": case "+nan": case "-nan": return double.NaN;
                default: return null;
            }
        }

        /// <summary>float.__format__(spec).</summary>
        internal static string DoubleFormat(double self, string formatSpec)
        {
            if (formatSpec.Length == 0) return DoubleStr(self);
            var spec = FormatSpec.FromString(formatSpec);
            string text;
            if (double.IsPositiveInfinity(self) || double.IsNegativeInfinity(self))
                text = (!spec.Type.HasValue || !char.IsUpper(spec.Type.Value)) ? "inf" : "INF";
            else if (double.IsNaN(self))
                text = (!spec.Type.HasValue || !char.IsUpper(spec.Type.Value)) ? "nan" : "NAN";
            else
                text = DoubleToFormatString(self, spec);
            return spec.AlignNumericText(text, false, double.IsNaN(self) || Sign(self) > 0);
        }

        /// <summary>The digits for the format spec, no sign included.</summary>
        private static string DoubleToFormatString(double self, FormatSpec spec)
        {
            self = Math.Abs(self);
            int num = spec.Precision ?? 6;
            switch (spec.Type)
            {
                case '%':
                    {
                        string fmt = "0." + new string('0', num) + "%";
                        if (spec.ThousandsComma) fmt = "#," + fmt;
                        return self.ToString(fmt, Inv);
                    }
                case 'F':
                case 'f':
                    {
                        string fmt = "0." + new string('0', num);
                        if (spec.ThousandsComma) fmt = "#," + fmt;
                        return self.ToString(fmt, Inv);
                    }
                case 'E':
                case 'e':
                    {
                        string fmt = "0." + new string('0', num) + spec.Type + "+00";
                        if (spec.ThousandsComma) fmt = "#," + fmt;
                        return self.ToString(fmt, Inv);
                    }
                case null:
                case '\0':
                    if (spec.Precision.HasValue)
                    {
                        int digits = 1;
                        double v = self;
                        while (v >= 10.0) { v /= 10.0; digits++; }
                        if (digits > spec.Precision.Value && digits != 1)
                        {
                            self = Round(self, 0, MidpointRounding.AwayFromZero);
                            double p = Math.Pow(10.0, digits - Math.Max(spec.Precision.Value, 1));
                            self -= self % p;
                            string pat = "0.0" + new string('#', spec.Precision.Value);
                            return self.ToString(pat + "e+00", Inv);
                        }
                        int dec = Math.Max(spec.Precision.Value - digits, 0);
                        self = Round(self, dec, MidpointRounding.AwayFromZero);
                        // IronPython uses the current culture here; DCAccelerate stays invariant
                        return self.ToString("0.0" + new string('#', dec), Inv);
                    }
                    if (IncludeExponent(self)) return self.ToString("0.#e+00", Inv);
                    if (spec.ThousandsComma) return self.ToString("#,0.0###", Inv);
                    return self.ToString("0.0###", Inv);
                case 'G':
                case 'g':
                case 'n':
                    {
                        int digits = 1;
                        double v = self;
                        while (v >= 10.0) { v /= 10.0; digits++; }
                        if (digits > num && digits != 1)
                        {
                            self = Round(self, 0, MidpointRounding.AwayFromZero);
                            double p = Math.Pow(10.0, digits - Math.Max(num, 1));
                            double q = self / p;
                            self -= self % p;
                            if (q % 1.0 >= 0.5) self += p;
                            // 'n' with a non-C numeric culture would print "0"; DCAccelerate's culture is C
                            string pat = (!(spec.Precision > 1) && digits <= 6) ? "0" : ("0.#" + new string('#', num));
                            if (spec.ThousandsComma) pat = "#," + pat;
                            return self.ToString(pat + (spec.Type == 'G' ? "E+00" : "e+00"), Inv);
                        }
                        if (self < 1.0) digits--;
                        int dec = Math.Max(num - digits, 0);
                        self = Round(self, dec, MidpointRounding.AwayFromZero);
                        // IronPython uses the current culture here; DCAccelerate stays invariant
                        if (digits != num && self % 1.0 != 0.0) return self.ToString("0.0" + new string('#', dec), Inv);
                        return self.ToString("0", Inv);
                    }
                default:
                    throw new ValueError("Unknown format code '" + spec.Type.Value + "' for object of type 'float'");
            }
        }

        private static bool IncludeExponent(double self)
        {
            if (!(self >= 1000000000000.0))
            {
                if (self != 0.0) return self <= 9E-05;
                return false;
            }
            return true;
        }

        // =================================================================
        // MathUtils / builtin round / PythonOps.CheckMath
        // =================================================================

        private static readonly double[] RoundPowersOfTens =
        {
            1.0, 10.0, 100.0, 1000.0, 10000.0, 100000.0, 1000000.0, 10000000.0, 100000000.0, 1000000000.0,
            10000000000.0, 100000000000.0, 1000000000000.0, 10000000000000.0, 100000000000000.0, 1000000000000000.0
        };

        private static double GetPowerOf10(int precision)
        {
            if (precision >= 16) return Math.Pow(10.0, precision);
            return RoundPowersOfTens[precision];
        }

        /// <summary>MathUtils.Round(value, precision, mode).</summary>
        internal static double Round(double value, int precision, MidpointRounding mode)
        {
            if (double.IsInfinity(value) || double.IsNaN(value)) return value;
            if (precision >= 0)
            {
                if (precision > 308) return value;
                double p = GetPowerOf10(precision);
                return Math.Round(value * p, mode) / p;
            }
            if (precision >= -308)
            {
                double p = GetPowerOf10(-precision);
                return Math.Round(value / p, mode) * p;
            }
            if (!(value < 0.0) && !(1.0 / value < 0.0)) return 0.0;
            return -0.0;
        }

        /// <summary>PythonOps.CheckMath(v).</summary>
        internal static double CheckMath(double v)
        {
            if (double.IsInfinity(v)) throw new OverflowError("math range error");
            if (double.IsNaN(v)) throw new ValueError("math domain error");
            return v;
        }

        /// <summary>PythonOps.CheckMath(input, output).</summary>
        internal static double CheckMath(double input, double output)
        {
            if ((double.IsInfinity(input) && double.IsInfinity(output)) || (double.IsNaN(input) && double.IsNaN(output)))
                return output;
            return CheckMath(output);
        }

        /// <summary>PythonOps.CheckMath(in0, in1, output).</summary>
        internal static double CheckMath(double in0, double in1, double output)
        {
            if (((double.IsInfinity(in0) || double.IsInfinity(in1)) && double.IsInfinity(output)) ||
                ((double.IsNaN(in0) || double.IsNaN(in1)) && double.IsNaN(output)))
                return output;
            return CheckMath(output);
        }

        /// <summary>MathUtils.Hypot.</summary>
        internal static double Hypot(double x, double y)
        {
            if (double.IsInfinity(x) || double.IsInfinity(y)) return double.PositiveInfinity;
            if (x < 0.0) x = 0.0 - x;
            if (y < 0.0) y = 0.0 - y;
            if (x == 0.0) return y;
            if (y == 0.0) return x;
            if (x < y) { double t = y; y = x; x = t; }
            y /= x;
            return x * Math.Sqrt(1.0 + y * y);
        }

        // =================================================================
        // int / long / bool / object __format__
        // =================================================================

        /// <summary>
        /// DCAccelerate difference (docs/PORTING.md section 7): IronPython raises
        /// ValueError("Precision not allowed in integer format specifier") for an
        /// int or long with a precision ("{:.3f}".format(5)). DCAccelerate formats the
        /// number as IronPython formats float(n) with the same spec instead, when
        /// the presentation type is one a float accepts (none, e, E, f, F, g, G, n, %).
        /// A C# argument typed int may have been a float in pyMEP. Other types
        /// ('d', 'x', ...) with a precision still raise IronPython's error.
        /// </summary>
        private static bool IsFloatPresentation(char? type)
        {
            switch (type)
            {
                case null: case 'e': case 'E': case 'f': case 'F':
                case 'g': case 'G': case 'n': case '%':
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Int32Ops.__format__ (the numeric culture is C, so 'n' is 'd').</summary>
        internal static string IntFormat(int self, string formatSpec)
        {
            var spec = FormatSpec.FromString(formatSpec);
            if (spec.Precision.HasValue)
            {
                if (IsFloatPresentation(spec.Type)) return DoubleFormat(self, formatSpec);   // DCAccelerate: see IsFloatPresentation
                throw new ValueError("Precision not allowed in integer format specifier");
            }
            string text;
            switch (spec.Type)
            {
                case 'n':
                case null:
                case 'd':
                    text = IntD(self, spec);
                    break;
                case '%':
                    text = !spec.ThousandsComma ? self.ToString("0.000000%", Inv) : self.ToString("#,0.000000%", Inv);
                    break;
                case 'e':
                    text = !spec.ThousandsComma ? self.ToString("0.000000e+00", Inv) : self.ToString("#,0.000000e+00", Inv);
                    break;
                case 'E':
                    text = !spec.ThousandsComma ? self.ToString("0.000000E+00", Inv) : self.ToString("#,0.000000E+00", Inv);
                    break;
                case 'F':
                case 'f':
                    text = !spec.ThousandsComma ? self.ToString("#########0.000000", Inv) : self.ToString("#,########0.000000", Inv);
                    break;
                case 'g':
                    if (self >= 1000000 || self <= -1000000) { text = self.ToString("0.#####e+00", Inv); break; }
                    if (!spec.ThousandsComma) { text = self.ToString(Inv); break; }
                    text = IntD(self, spec);
                    break;
                case 'G':
                    if (self >= 1000000 || self <= -1000000) { text = self.ToString("0.#####E+00", Inv); break; }
                    if (!spec.ThousandsComma) { text = self.ToString(Inv); break; }
                    text = IntD(self, spec);
                    break;
                case 'X':
                    text = IntToHex(self, false);
                    break;
                case 'x':
                    text = IntToHex(self, true);
                    break;
                case 'o':
                    text = IntToOctal(self);
                    break;
                case 'b':
                    text = IntToBinary(self);
                    break;
                case 'c':
                    if (spec.Sign.HasValue) throw new ValueError("Sign not allowed with integer format specifier 'c'");
                    if (self < 0 || self > 255) throw new OverflowError("%c arg not in range(0x10000)");
                    text = ((char)self).ToString();
                    break;
                default:
                    throw new ValueError("Unknown format code '" + spec.Type.Value + "'");
            }
            if (self < 0 && text[0] == '-') text = text.Substring(1);
            return spec.AlignNumericText(text, self == 0, self > 0);
        }

        private static string IntD(int self, FormatSpec spec)
        {
            if (spec.ThousandsComma)
            {
                int width = spec.Width ?? 0;
                return (!spec.Fill.HasValue || spec.Fill.Value != '0' || width <= 1)
                    ? self.ToString("#,0", Inv)
                    : ToCultureString(self.ToString(Inv), InvariantCommaNumberInfo, spec);
            }
            return self.ToString("D", Inv);
        }

        private static string IntToHex(int self, bool lowercase)
        {
            if (self == int.MinValue) return "80000000";
            int n = self < 0 ? -self : self;
            return n.ToString(lowercase ? "x" : "X", Inv);
        }

        private static string IntToOctal(int self)
        {
            if (self == 0) return "0";
            if (self == int.MinValue) return "20000000000";
            int n = self < 0 ? -self : self;
            var sb = new StringBuilder();
            for (int shift = 30; shift >= 0; shift -= 3)
            {
                char c = (char)(48 + ((n >> shift) & 7));
                if (c != '0' || sb.Length > 0) sb.Append(c);
            }
            return sb.ToString();
        }

        private static string IntToBinary(int self)
        {
            if (self == 0) return "0";
            if (self == int.MinValue) return "10000000000000000000000000000000";
            var sb = new StringBuilder();
            int n = self < 0 ? -self : self;
            for (int bit = 31; bit >= 0; bit--)
            {
                if ((n & (1 << bit)) != 0) sb.Append('1');
                else if (sb.Length != 0) sb.Append('0');
            }
            return sb.ToString();
        }

        /// <summary>BigIntegerOps.__format__ (a Python long).</summary>
        internal static string BigFormat(BigInteger self, string formatSpec)
        {
            var spec = FormatSpec.FromString(formatSpec);
            if (spec.Precision.HasValue)
            {
                if (IsFloatPresentation(spec.Type)) return DoubleFormat((double)self, formatSpec);   // DCAccelerate: see IsFloatPresentation
                throw new ValueError("Precision not allowed in integer format specifier");
            }
            BigInteger mag = self;
            if (self < 0) mag = -self;
            string text;
            switch (spec.Type)
            {
                case 'n':
                case null:
                case 'd':
                    text = BigD(self, mag, spec);
                    break;
                case '%':
                    text = !spec.ThousandsComma ? mag.ToString("0.000000%", Inv) : mag.ToString("#,0.000000%", Inv);
                    break;
                case 'e':
                    text = !spec.ThousandsComma ? mag.ToString("0.000000e+00", Inv) : mag.ToString("#,0.000000e+00", Inv);
                    break;
                case 'E':
                    text = !spec.ThousandsComma ? mag.ToString("0.000000E+00", Inv) : mag.ToString("#,0.000000E+00", Inv);
                    break;
                case 'F':
                case 'f':
                    text = !spec.ThousandsComma ? mag.ToString("#########0.000000", Inv) : mag.ToString("#,########0.000000", Inv);
                    break;
                case 'g':
                    if (mag >= 1000000L) { text = mag.ToString("0.#####e+00", Inv); break; }
                    if (!spec.ThousandsComma) { text = mag.ToString(Inv); break; }
                    text = BigD(self, mag, spec);
                    break;
                case 'G':
                    if (mag >= 1000000L) { text = mag.ToString("0.#####E+00", Inv); break; }
                    if (!spec.ThousandsComma) { text = mag.ToString(Inv); break; }
                    text = BigD(self, mag, spec);
                    break;
                case 'X':
                    text = BigToDigits(mag, 16, false);
                    break;
                case 'x':
                    text = BigToDigits(mag, 16, true);
                    break;
                case 'o':
                    text = BigToDigits(mag, 8, true);
                    break;
                case 'b':
                    text = BigToDigits(mag, 2, true);
                    break;
                case 'c':
                    {
                        if (spec.Sign.HasValue) throw new ValueError("Sign not allowed with integer format specifier 'c'");
                        if (self < int.MinValue || self > int.MaxValue) throw new OverflowError("long int too large to convert to int");
                        int n = (int)self;
                        if (n < 0 || n > 255) throw new OverflowError("%c arg not in range(0x10000)");
                        text = ((char)n).ToString();
                        break;
                    }
                default:
                    throw new ValueError("Unknown format code '" + spec.Type.Value + "'");
            }
            return spec.AlignNumericText(text, self.IsZero, self.Sign > 0);
        }

        private static string BigD(BigInteger self, BigInteger mag, FormatSpec spec)
        {
            if (spec.ThousandsComma)
            {
                int width = spec.Width ?? 0;
                // IronPython hands the grouped text to BigInteger.ToString as a FORMAT string
                return (!spec.Fill.HasValue || spec.Fill.Value != '0' || width <= 1)
                    ? mag.ToString("#,0", Inv)
                    : mag.ToString(ToCultureString(self.ToString(Inv), InvariantCommaNumberInfo, spec), Inv);
            }
            return mag.ToString("D", Inv);
        }

        private static string BigToDigits(BigInteger val, int radix, bool lower)
        {
            if (val.IsZero) return "0";
            var sb = new StringBuilder();
            while (val != 0)
            {
                int d = (int)(val % radix);
                if (d < 10) sb.Append((char)(d + 48));
                else if (lower) sb.Append((char)(d - 10 + 97));
                else sb.Append((char)(d - 10 + 65));
                val /= radix;
            }
            var res = new StringBuilder(sb.Length);
            for (int i = sb.Length - 1; i >= 0; i--) res.Append(sb[i]);
            return res.ToString();
        }

        /// <summary>BoolOps.__format__: empty spec = repr, anything else formats 1 / 0 as a number.</summary>
        internal static string BoolFormat(bool self, string formatSpec)
        {
            var spec = FormatSpec.FromString(formatSpec);
            if (spec.IsEmpty) return self ? "True" : "False";
            return spec.AlignNumericText(self ? "1" : "0", !self, true);
        }

        /// <summary>ObjectOps.__format__ (str and every other object): format str(o).</summary>
        internal static string ObjectFormat(string text, string formatSpec)
        {
            var spec = FormatSpec.FromString(formatSpec);
            if (spec.Type.HasValue && spec.Type != 's')
                throw new ValueError("Unknown format code '" + spec.Type.Value + "' for object of type 'str'");
            if (spec.Sign.HasValue) throw new ValueError("Sign not allowed in string format specifier");
            if (spec.Alignment == '=') throw new ValueError("'=' alignment not allowed in string format specifier");
            if (spec.ThousandsComma) throw new ValueError("Cannot specify ',' with 's'.");
            if (spec.IncludeType) throw new ValueError("Alternate form (#) not allowed in string format specifier");
            if (spec.Precision.HasValue)
            {
                int p = spec.Precision.Value;
                if (text.Length > p) text = text.Substring(0, p);
            }
            return spec.AlignText(text);
        }

        /// <summary>format(value, spec) - Builtin.format dispatching to the value's __format__.</summary>
        internal static string FormatValue(object value, string spec)
        {
            object v = Norm(value);
            if (v is double) return DoubleFormat((double)v, spec);
            if (v is bool) return BoolFormat((bool)v, spec);
            if (v is int) return IntFormat((int)v, spec);
            if (v is BigInteger) return BigFormat((BigInteger)v, spec);
            return ObjectFormat(Py.Str(v), spec);
        }

        // =================================================================
        // FormattingHelper
        // =================================================================

        private static readonly NumberFormatInfo InvariantCommaNumberInfo = new NumberFormatInfo
        {
            NumberGroupSeparator = ",",
            NumberDecimalSeparator = ".",
            NumberGroupSizes = new[] { 3 }
        };

        /// <summary>FormattingHelper.ToCultureString: digits grouped, zero-padded to the width.</summary>
        private static string ToCultureString(string text, NumberFormatInfo nfi, FormatSpec spec)
        {
            string sep = nfi.NumberGroupSeparator;
            int[] sizes = nfi.NumberGroupSizes;
            int width = spec.Width ?? 0;
            int pad = Math.Max(width - text.Length, 0);
            bool zeroFill = spec.Fill == '0' && width > text.Length;
            int num2 = pad;
            if (zeroFill) text = text.Insert(0, new string('0', pad));
            if (sizes.Length != 0)
            {
                var sb = new StringBuilder(text);
                int gi = 0;
                int pos = text.Length - 1;
                while (pos > 0)
                {
                    int size = sizes[gi];
                    if (size == 0) break;
                    pos -= size;
                    if (pos >= 0)
                    {
                        sb.Insert(pos + 1, sep);
                        if (zeroFill && pos < pad)
                        {
                            num2++;
                            if (Math.Max(width - (sb.Length - num2), 0) == 0) break;
                        }
                    }
                    if (gi + 1 < sizes.Length)
                    {
                        if (sizes[gi + 1] == 0) break;
                        gi++;
                    }
                }
                if (zeroFill && sb.Length > width)
                {
                    int num3 = Math.Max(width - (sb.Length - num2), 0);
                    if (num3 > 0)
                    {
                        int num7 = num2 - num3;
                        if (sep.IndexOf(sb[num7]) != -1)
                        {
                            for (int k = num7 - 1; k >= 0; k--)
                            {
                                if (sep.IndexOf(sb[k]) == -1)
                                {
                                    sb.Remove(0, k);
                                    break;
                                }
                            }
                        }
                        else sb.Remove(0, num7);
                    }
                    else sb.Remove(0, num2);
                }
                text = sb.ToString();
            }
            return text;
        }

        // =================================================================
        // StringFormatSpec
        // =================================================================

        /// <summary>
        /// [[fill]align][sign][#][0][width][,][.precision][type] - IronPython's
        /// parser, quirks included (an alignment character is only recognised
        /// when the spec has at least two characters; text after the type is ignored).
        /// </summary>
        internal sealed class FormatSpec
        {
            internal readonly char? Fill, Alignment, Sign, Type;
            internal readonly int? Width, Precision;
            internal readonly bool IncludeType, ThousandsComma, IsEmpty;

            private FormatSpec(char? fill, char? alignment, char? sign, int? width, bool thousandsComma,
                               int? precision, char? type, bool includeType, bool isEmpty)
            {
                Fill = fill; Alignment = alignment; Sign = sign; Width = width; ThousandsComma = thousandsComma;
                Precision = precision; Type = type; IncludeType = includeType; IsEmpty = isEmpty;
            }

            internal static FormatSpec FromString(string formatSpec)
            {
                char? fill = null, sign = null, alignment = null, type = null;
                int? width = null, precision = null;
                bool includeType = false, comma = false;
                bool isEmpty = formatSpec.Length == 0;
                int i = 0;
                if (formatSpec.Length >= 2)
                {
                    switch (formatSpec[1])
                    {
                        case '<': case '=': case '>': case '^':
                            fill = formatSpec[0];
                            if (fill == '\0') fill = ' ';
                            alignment = formatSpec[1];
                            i = 2;
                            break;
                        default:
                            switch (formatSpec[0])
                            {
                                case '<': case '=': case '>': case '^':
                                    alignment = formatSpec[0];
                                    i = 1;
                                    break;
                            }
                            break;
                    }
                }
                if (i != formatSpec.Length && (formatSpec[i] == '+' || formatSpec[i] == '-' || formatSpec[i] == ' '))
                    sign = formatSpec[i++];
                if (i != formatSpec.Length && formatSpec[i] == '#') { includeType = true; i++; }
                if (i != formatSpec.Length && formatSpec[i] == '0')
                {
                    if (!alignment.HasValue) alignment = '=';
                    if (!fill.HasValue) fill = '0';
                    i++;
                }
                if (i != formatSpec.Length && char.IsDigit(formatSpec[i])) width = ParseInt(formatSpec, ref i);
                if (i != formatSpec.Length && formatSpec[i] == ',') { i++; comma = true; }
                if (i != formatSpec.Length && formatSpec[i] == '.')
                {
                    i++;
                    if (i == formatSpec.Length || !char.IsDigit(formatSpec[i]))
                        throw new ValueError("Format specifier missing precision");
                    precision = ParseInt(formatSpec, ref i);
                }
                if (i != formatSpec.Length)
                {
                    type = formatSpec[i++];
                    if (comma)
                    {
                        switch (type)
                        {
                            case 'X': case 'b': case 'c': case 'n': case 'o': case 'x':
                                throw new ValueError("Cannot specify ',' with '" + type.Value + "'");
                        }
                    }
                }
                return new FormatSpec(fill, alignment, sign, width, comma, precision, type, includeType, isEmpty);
            }

            private static int? ParseInt(string formatSpec, ref int i)
            {
                int start = i;
                do { i++; } while (i < formatSpec.Length && char.IsDigit(formatSpec[i]));
                if (start != i) return int.Parse(formatSpec.Substring(start, i - start), Inv);
                return null;
            }

            internal string AlignText(string text)
            {
                if (Width.HasValue)
                {
                    int w = Width.Value;
                    if (text.Length < w)
                    {
                        char c = Fill ?? ' ';
                        int left = 0, right = 0, pad = w - text.Length;
                        switch (Alignment)
                        {
                            case null: case '<': right = pad; break;
                            case '=': case '>': left = pad; break;
                            case '^':
                                left = right = pad / 2;
                                if ((pad & 1) != 0) right++;
                                break;
                        }
                        if (left != 0) text = new string(c, left) + text;
                        if (right != 0) text += new string(c, right);
                    }
                }
                return text;
            }

            internal string AlignNumericText(string text, bool isZero, bool isPos)
            {
                char? sign = GetSign(isZero, isPos);
                string typeStr = GetTypeString();
                if (Width.HasValue)
                {
                    int w = Width.Value;
                    if (text.Length < w)
                    {
                        char c = Fill ?? ' ';
                        int left = 0, right = 0, pad = w - text.Length;
                        if (sign.HasValue) pad--;
                        if (typeStr != null) pad -= typeStr.Length;
                        if (Alignment != '=' && sign.HasValue)
                        {
                            text = sign.Value + typeStr + text;
                            sign = null;
                            typeStr = null;
                        }
                        switch (Alignment)
                        {
                            case '<': right = pad; break;
                            case '=': left = pad; break;
                            case null: case '>': left = pad; break;
                            case '^':
                                left = right = pad / 2;
                                if ((pad & 1) != 0) right++;
                                break;
                        }
                        if (left != 0)
                            text = (sign.HasValue ? sign.Value.ToString() : "") + typeStr + new string(c, left) + text;
                        else
                        {
                            if (sign.HasValue) text = sign.Value + text;
                            if (typeStr != null) text = typeStr + text;
                        }
                        if (right != 0) text += new string(c, right);
                    }
                    else text = FinishText(text, sign, typeStr);
                }
                else text = FinishText(text, sign, typeStr);
                return text;
            }

            private static string FinishText(string text, char? sign, string type)
            {
                if (sign.HasValue) text = sign.Value + type + text;
                else if (type != null) text = type + text;
                return text;
            }

            private string GetTypeString()
            {
                if (!IncludeType) return null;
                switch (Type)
                {
                    case 'X': return "0X";
                    case 'x': return "0x";
                    case 'o': return "0o";
                    case 'b': return "0b";
                    default: return null;
                }
            }

            private char? GetSign(bool isZero, bool isPos)
            {
                switch (Sign)
                {
                    case ' ': return (isPos | isZero) ? ' ' : '-';
                    case '+': return (isPos | isZero) ? '+' : '-';
                    default: return (!isPos && !isZero) ? (char?)'-' : null;
                }
            }
        }

        // =================================================================
        // StringFormatter - the % operator
        // =================================================================

        /// <summary>Python's "fmt" % data, IronPython's StringFormatter.</summary>
        internal sealed class PercentFormatter
        {
            [Flags]
            private enum Opt { ZeroPad = 1, LeftAdj = 2, AltForm = 4, Space = 8, SignChar = 16 }

            private struct Settings
            {
                public Opt Options;
                public int FieldWidth;
                public int Precision;
                public object Value;

                public bool ZeroPad { get { return (Options & Opt.ZeroPad) != 0; } set { if (value) Options |= Opt.ZeroPad; else Options &= ~Opt.ZeroPad; } }
                public bool LeftAdj { get { return (Options & Opt.LeftAdj) != 0; } set { if (value) Options |= Opt.LeftAdj; else Options &= ~Opt.LeftAdj; } }
                public bool AltForm { get { return (Options & Opt.AltForm) != 0; } set { if (value) Options |= Opt.AltForm; else Options &= ~Opt.AltForm; } }
                public bool Space { get { return (Options & Opt.Space) != 0; } set { if (value) Options |= Opt.Space; else Options &= ~Opt.Space; } }
                public bool SignChar { get { return (Options & Opt.SignChar) != 0; } set { if (value) Options |= Opt.SignChar; else Options &= ~Opt.SignChar; } }
            }

            [ThreadStatic] private static NumberFormatInfo _nfiLower;
            [ThreadStatic] private static NumberFormatInfo _nfiUpper;

            private static NumberFormatInfo MakeNfi(string inf, string nan)
            {
                var n = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
                n.PositiveInfinitySymbol = inf;
                n.NegativeInfinitySymbol = "-" + inf;
                n.NaNSymbol = nan;
                return n;
            }

            private static NumberFormatInfo NfiLower { get { return _nfiLower ?? (_nfiLower = MakeNfi("inf", "nan")); } }
            private static NumberFormatInfo NfiUpper { get { return _nfiUpper ?? (_nfiUpper = MakeNfi("INF", "NAN")); } }

            private static readonly char[] Zero = { '0' };
            private static readonly long NegativeZeroBits = BitConverter.DoubleToInt64Bits(-0.0);

            private readonly string _str;
            private readonly object _data;           // object[] (a tuple), a mapping, or one value
            private readonly bool _isTuple;
            private int _dataIndex;
            private int _index;
            private char _curCh;
            private Settings _opts;
            internal bool TrailingZeroAfterWholeFloat;
            private StringBuilder _buf;
            private NumberFormatInfo _nfi;

            /// <param name="data">the right-hand side: an object[] when <paramref name="isTuple"/>, else one value or a mapping</param>
            internal PercentFormatter(string str, object data, bool isTuple)
            {
                _str = str;
                _data = data;
                _isTuple = isTuple;
                _nfi = NfiLower;
            }

            private bool IsMapping { get { return !_isTuple && (_data is IDictionary || _data is IDictionary<string, object>); } }

            internal string Format()
            {
                // IronPython turns a .NET ArgumentException escaping the formatter into
                // ValueError, message and all: repr(99999999999999984.0) raises
                // "Valid values are between 0 and 99, inclusive." because AdjustForG
                // sets NumberDecimalDigits to -1 when "%.17g" rounds up a digit.
                try { return FormatCore(); }
                catch (ArgumentException ex) { throw new ValueError(ex.Message); }
            }

            private string FormatCore()
            {
                _index = 0;
                _buf = new StringBuilder(_str.Length * 2);
                int pos;
                while ((pos = _str.IndexOf('%', _index)) != -1)
                {
                    _buf.Append(_str, _index, pos - _index);
                    _index = pos + 1;
                    DoFormatCode();
                }
                _buf.Append(_str, _index, _str.Length - _index);
                CheckDataUsed();
                return _buf.ToString();
            }

            /// <summary>_str[_index++] - IronPython lets .NET throw at the end of the string (an IndexError there).</summary>
            private char Next()
            {
                if (_index >= _str.Length) throw new IndexError("string index out of range");
                return _str[_index++];
            }

            private void DoFormatCode()
            {
                if (_index == _str.Length)
                    throw new ValueError("incomplete format, expected format character at index " + _index.ToString(Inv));
                _curCh = _str[_index++];
                if (_curCh == '%')
                {
                    _buf.Append('%');
                    return;
                }
                string key = ReadMappingKey();
                _opts = default(Settings);
                ReadConversionFlags();
                ReadMinimumFieldWidth();
                ReadPrecision();
                ReadLengthModifier();
                object value = key != null ? GetKey(key) : GetData(_dataIndex++);
                _opts.Value = Norm(value);
                WriteConversion();
            }

            private string ReadMappingKey()
            {
                if (_curCh != '(') return null;
                int depth = 1;
                int start = _index;
                for (int i = start; i < _str.Length; i++)
                {
                    if (_str[i] == '(') depth++;
                    else if (_str[i] == ')') depth--;
                    if (depth == 0)
                    {
                        string result = _str.Substring(_index, i - start);
                        _index = i + 1;
                        if (_index == _str.Length) throw new ValueError("incomplete format");
                        _curCh = _str[_index++];
                        return result;
                    }
                }
                throw new ValueError("incomplete format key");
            }

            private void ReadConversionFlags()
            {
                bool more;
                do
                {
                    more = true;
                    switch (_curCh)
                    {
                        case '#': _opts.AltForm = true; break;
                        case '-': _opts.LeftAdj = true; _opts.ZeroPad = false; break;
                        case '0': if (!_opts.LeftAdj) _opts.ZeroPad = true; break;
                        case '+': _opts.SignChar = true; _opts.Space = false; break;
                        case ' ': if (!_opts.SignChar) _opts.Space = true; break;
                        default: more = false; break;
                    }
                    if (more) _curCh = Next();
                } while (more);
            }

            private int ReadNumberOrStar()
            {
                int num = 0;
                if (_curCh == '*')
                {
                    if (!_isTuple) throw new TypeError("* requires a tuple for values");
                    _curCh = Next();
                    num = StarToInt32(GetData(_dataIndex++));
                }
                else if (char.IsDigit(_curCh))
                {
                    num = 0;
                    while (char.IsDigit(_curCh) && _index < _str.Length)
                    {
                        num = num * 10 + (_curCh - 48);
                        _curCh = _str[_index++];
                    }
                }
                return num;
            }

            private static int StarToInt32(object o)
            {
                o = Norm(o);
                if (o is int) return (int)o;
                if (o is bool) return (bool)o ? 1 : 0;
                throw new TypeError("an integer is required");
            }

            private void ReadMinimumFieldWidth()
            {
                int num = ReadNumberOrStar();
                if (num < 0)
                {
                    _opts.FieldWidth = num * -1;
                    _opts.LeftAdj = true;
                }
                else _opts.FieldWidth = num;
                if (_opts.FieldWidth == int.MaxValue) throw new OutOfMemoryException("not enough memory for field width");
            }

            private void ReadPrecision()
            {
                if (_curCh == '.')
                {
                    _curCh = Next();
                    _opts.Precision = ReadNumberOrStar();
                    if (_opts.Precision > 116) throw new OverflowError("formatted integer is too long (precision too large?)");
                }
                else _opts.Precision = -1;
            }

            private void ReadLengthModifier()
            {
                if (_curCh == 'L' || _curCh == 'h' || _curCh == 'l') _curCh = Next();
            }

            private void WriteConversion()
            {
                switch (_curCh)
                {
                    case 'd': case 'i': case 'u': AppendInt(); return;
                    case 'o': AppendBase('o', 8); return;
                    case 'x': case 'X': AppendBase(_curCh, 16); return;
                    case 'e': case 'f': case 'g': AppendFloat(_curCh); return;
                    case 'E': case 'F': case 'G':
                        _nfi = NfiUpper;
                        AppendFloat(_curCh);
                        _nfi = NfiLower;
                        return;
                    case 'c': AppendChar(); return;
                    case 'r': AppendString(Py.Repr(_opts.Value)); return;
                    case 's': AppendString(Py.Str(_opts.Value)); return;
                }
                char shown = _curCh > (char)0xff ? '?' : _curCh;
                throw new ValueError("unsupported format character '" + shown + "' (0x" + ((int)_curCh).ToString("X", Inv)
                                     + ") at index " + (_index - 1).ToString(Inv));
            }

            private object GetData(int index)
            {
                if (_isTuple)
                {
                    var tuple = (object[])_data;
                    if (index < tuple.Length) return tuple[index];
                }
                else if (index == 0) return _data;
                throw new TypeError("not enough arguments for format string");
            }

            private object GetKey(string key)
            {
                if (!_isTuple)
                {
                    var sd = _data as IDictionary<string, object>;
                    object v;
                    if (sd != null)
                    {
                        if (sd.TryGetValue(key, out v)) return v;
                        throw new KeyError(key);
                    }
                    var d = _data as IDictionary;
                    if (d != null)
                    {
                        if (d.Contains(key)) return d[key];
                        throw new KeyError(key);
                    }
                }
                throw new TypeError("format requires a mapping");
            }

            private void CheckDataUsed()
            {
                if (!IsMapping && ((!_isTuple && _dataIndex != 1) || (_isTuple && _dataIndex != ((object[])_data).Length)))
                    throw new TypeError("not all arguments converted during string formatting");
            }

            /// <summary>The value as an int (when it fits) or a BigInteger; fPos = not negative.</summary>
            private object GetIntegerValue(out bool fPos)
            {
                object v = _opts.Value;
                if (v is int) { fPos = (int)v >= 0; return v; }
                if (v is bool) { fPos = true; return (bool)v ? 1 : 0; }
                if (v is double)
                {
                    double d = (double)v;
                    if (d > -2147483649.0 && d < 2147483648.0) { int r = (int)d; fPos = r >= 0; return r; }
                    if (double.IsNaN(d) || double.IsInfinity(d)) throw new TypeError("int argument required");
                    var b = new BigInteger(d);
                    fPos = b >= BigInteger.Zero;
                    return b;
                }
                if (v is BigInteger) { var b = (BigInteger)v; fPos = b >= BigInteger.Zero; return b; }
                throw new TypeError("int argument required");
            }

            private void AppendChar()
            {
                char value = ToChar(_opts.Value);
                if (_opts.FieldWidth > 1)
                {
                    if (!_opts.LeftAdj) _buf.Append(' ', _opts.FieldWidth - 1);
                    _buf.Append(value);
                    if (_opts.LeftAdj) _buf.Append(' ', _opts.FieldWidth - 1);
                }
                else _buf.Append(value);
            }

            private static readonly bool BigIntegerConvertsToChar = HasExplicitOperator(typeof(BigInteger), typeof(char));

            private static bool HasExplicitOperator(Type from, Type to)
            {
                foreach (var m in from.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                {
                    if (m.Name != "op_Explicit" || m.ReturnType != to) continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType == from) return true;
                }
                return false;
            }

            private static char ToChar(object v)
            {
                var s = v as string;
                if (s != null)
                {
                    if (s.Length == 1) return s[0];
                    throw new TypeError("expected string of length 1 when converting to char, got " + Py.Repr(s));
                }
                if (v is bool) throw new TypeError("expected Char, got bool");
                if (v is BigInteger)
                {
                    // IronPython converts through the runtime's own BigInteger -> char operator:
                    // .NET 7 and later have one, .NET Framework has none and a long is refused.
                    if (!BigIntegerConvertsToChar) throw new TypeError("expected Char, got long");
                    var b = (BigInteger)v;
                    if (b < int.MinValue || b > int.MaxValue) throw new OverflowError("Value was either too large or too small for an Int32.");
                    v = (int)b;
                }
                if (v is int)
                {
                    int i = (int)v;
                    if (i < char.MinValue || i > char.MaxValue) throw new OverflowError("Arithmetic operation resulted in an overflow.");
                    return (char)i;
                }
                throw new TypeError("expected Char, got " + PyTypeName(v));
            }

            private static string PyTypeName(object v)
            {
                if (v == null) return "NoneType";
                if (v is double) return "float";
                if (v is string) return "str";
                if (v is IDictionary || v is IDictionary<string, object>) return "dict";
                if (v is IList) return "list";
                string n = v.GetType().FullName ?? "";
                if (n.StartsWith("System.ValueTuple`", StringComparison.Ordinal) || n.StartsWith("System.Tuple`", StringComparison.Ordinal)) return "tuple";
                return v.GetType().Name;
            }

            private void AppendInt()
            {
                bool fPos;
                object iv = GetIntegerValue(out fPos);
                if (_opts.LeftAdj) AppendLeftAdj(iv, fPos, 'D');
                else if (_opts.Precision > 0)
                {
                    _opts.FieldWidth = (_opts.Space || _opts.SignChar) ? _opts.Precision + 1 : _opts.Precision;
                    AppendZeroPad(iv, fPos, 'D');
                }
                else if (_opts.ZeroPad) AppendZeroPad(iv, fPos, 'D');
                else AppendNumeric(iv, fPos, 'D');
            }

            private char AdjustForG(char type, double v)
            {
                if (type != 'G' && type != 'g') return type;
                if (double.IsNaN(v) || double.IsInfinity(v)) return type;
                double num = Math.Abs(v);
                if (_opts.Precision == 0) _opts.Precision = 1;
                if ((v != 0.0 && num < 0.0001) || num >= Math.Pow(10.0, _opts.Precision))
                {
                    type = type == 'G' ? 'E' : 'e';
                    string text = num.ToString("E" + (_opts.Precision - 1).ToString(Inv), Inv);
                    string mant = text.Substring(0, text.IndexOf('E')).TrimEnd(Zero);
                    if (mant.Length == 1) _opts.Precision = 0;
                    else _opts.Precision = mant.Length - 2;
                }
                else
                {
                    int num2 = _opts.Precision;
                    if (num < 0.001) num2 += 3;
                    else if (num < 0.01) num2 += 2;
                    else if (num < 0.1) num2++;
                    string text3 = num.ToString("F" + num2.ToString(Inv), Inv).TrimEnd(Zero);
                    bool flag = true;
                    if (num2 > 15)
                    {
                        string text4 = num.ToString("G" + num2.ToString(Inv), Inv).TrimEnd(Zero);
                        if (text4.Length > text3.Length)
                        {
                            text3 = text4;
                            flag = false;
                        }
                    }
                    if (flag)
                    {
                        type = type == 'G' ? 'F' : 'f';
                        string frac = text3.Substring(text3.IndexOf('.') + 1);
                        if (num < 1.0) _opts.Precision = frac.Length;
                        else
                        {
                            int intDigits = 1 + (int)Math.Log10(num);
                            _opts.Precision = Math.Min(_opts.Precision - intDigits, frac.Length);
                        }
                    }
                }
                return type;
            }

            private static bool TryToDouble(object v, out double d)
            {
                if (v is double) { d = (double)v; return true; }
                if (v is int) { d = (int)v; return true; }
                if (v is bool) { d = (bool)v ? 1.0 : 0.0; return true; }
                if (v is BigInteger) { d = (double)(BigInteger)v; return true; }
                d = 0.0;
                return false;
            }

            private void AppendFloat(char type)
            {
                double result;
                if (!TryToDouble(_opts.Value, out result)) throw new TypeError("float argument required");
                bool altDot = false;
                if (_opts.Precision != -1)
                {
                    if (_opts.Precision == 0 && _opts.AltForm) altDot = true;
                    if (_opts.Precision > 50) _opts.Precision = 50;
                }
                else if (_opts.AltForm)
                {
                    _opts.Precision = 0;
                    altDot = true;
                }
                else _opts.Precision = 6;
                type = AdjustForG(type, result);
                _nfi.NumberDecimalDigits = _opts.Precision;
                if (_opts.LeftAdj) AppendLeftAdj(result, Sign(result) >= 0, type);
                else if (_opts.ZeroPad) AppendZeroPadFloat(result, type);
                else AppendNumeric(result, Sign(result) >= 0, type);
                // IronPython inspects the WHOLE output so far here, text before the field included
                if (Sign(result) < 0 && result > -1.0 && _buf[0] != '-') FixupFloatMinus();
                if (altDot) FixupAltFormDot(result);
            }

            private void FixupAltFormDot(double v)
            {
                if (!double.IsInfinity(v) && !double.IsNaN(v)) _buf.Append('.');
                if (_opts.FieldWidth == 0) return;
                for (int i = 0; i < _buf.Length; i++)
                {
                    if (_buf[i] == ' ' || _buf[i] == '0')
                    {
                        _buf.Remove(i, 1);
                        break;
                    }
                    if (_buf[i] != '-' && _buf[i] != '+') break;
                }
            }

            private void FixupFloatMinus()
            {
                for (int i = 0; i < _buf.Length; i++)
                    if (_buf[i] != '.' && _buf[i] != '0' && _buf[i] != ' ') return;
                if (_opts.FieldWidth != 0)
                {
                    if (_buf[_buf.Length - 1] == ' ')
                    {
                        _buf.Insert(0, "-");
                        _buf.Remove(_buf.Length - 1, 1);
                        return;
                    }
                    int j = 0;
                    while (_buf[j] == ' ') j++;
                    if (j > 0) j--;
                    _buf[j] = '-';
                }
                else _buf.Insert(0, "-");
            }

            private string Fmt(string pattern, object val)
            {
                return string.Format(_nfi, pattern, val);
            }

            private void AppendZeroPad(object val, bool fPos, char format)
            {
                if (fPos && (_opts.SignChar || _opts.Space))
                {
                    string text = Fmt("{0:" + format + _opts.FieldWidth.ToString(Inv) + "}", val);
                    char c = _opts.SignChar ? '+' : ' ';
                    text = (text[0] != '0' || text.Length <= 1) ? (c + text) : (c + text.Substring(1));
                    _buf.Append(text);
                    return;
                }
                string text2 = Fmt("{0:" + format + _opts.FieldWidth.ToString(Inv) + "}", val);
                if (text2[0] == '-')
                {
                    _buf.Append("-");
                    if (text2[1] != '0') _buf.Append(text2.Substring(1));
                    else _buf.Append(text2.Substring(2));
                }
                else _buf.Append(text2);
            }

            private void AppendZeroPadFloat(double val, char format)
            {
                if (val >= 0.0)
                {
                    var sb = new StringBuilder(val.ToString(format.ToString(), _nfi));
                    if (sb.Length < _opts.FieldWidth) sb.Insert(0, new string('0', _opts.FieldWidth - sb.Length));
                    if (_opts.SignChar || _opts.Space)
                    {
                        char c = _opts.SignChar ? '+' : ' ';
                        if (sb[0] == '0' && sb[1] != '.') sb[0] = c;
                        else sb.Insert(0, c.ToString());
                    }
                    _buf.Append(sb);
                }
                else
                {
                    var sb = new StringBuilder(val.ToString(format.ToString(), _nfi));
                    if (sb.Length < _opts.FieldWidth) sb.Insert(1, new string('0', _opts.FieldWidth - sb.Length));
                    _buf.Append(sb);
                }
            }

            private void AppendNumeric(object val, bool fPos, char format)
            {
                if (format == 'e' || format == 'E') AppendNumericExp(val, fPos, format);
                else AppendNumericDecimal(val, fPos, format);
            }

            private void AppendNumericExp(object val, bool fPos, char format)
            {
                bool negZero = false;
                if (BitConverter.DoubleToInt64Bits((double)val) == NegativeZeroBits)
                {
                    negZero = true;
                    val = 0.0;
                }
                if (fPos && (_opts.SignChar || _opts.Space))
                {
                    string s = (_opts.SignChar ? "+" : " ") + Fmt("{0:" + format + _opts.Precision.ToString(Inv) + "}", val);
                    s = AdjustExponent(s);
                    if (s.Length < _opts.FieldWidth) _buf.Append(' ', _opts.FieldWidth - s.Length);
                    if (negZero) _buf.Append('-');
                    _buf.Append(s);
                }
                else if (_opts.Precision < 100)
                {
                    string s = Fmt("{0," + _opts.FieldWidth.ToString(Inv) + ":" + format + _opts.Precision.ToString(Inv) + "}", val);
                    s = AdjustExponent(s);
                    if (s.Length < _opts.FieldWidth) _buf.Append(' ', _opts.FieldWidth - s.Length);
                    if (negZero) _buf.Append('-');
                    _buf.Append(s);
                }
                else AppendNumericCommon(val, format);
            }

            private void AppendNumericDecimal(object val, bool fPos, char format)
            {
                if (fPos && (_opts.SignChar || _opts.Space))
                {
                    string s = (_opts.SignChar ? "+" : " ") + Fmt("{0:" + format + "}", val);
                    if (s.Length < _opts.FieldWidth) _buf.Append(' ', _opts.FieldWidth - s.Length);
                    _buf.Append(s);
                }
                else if (_opts.Precision == -1)
                {
                    _buf.AppendFormat(_nfi, "{0," + _opts.FieldWidth.ToString(Inv) + ":" + format + "}", val);
                }
                else if (_opts.Precision < 100)
                {
                    _buf.Append(Fmt("{0," + _opts.FieldWidth.ToString(Inv) + ":" + format + _opts.Precision.ToString(Inv) + "}", val));
                }
                else AppendNumericCommon(val, format);
                if (TrailingZeroAfterWholeFloat && (format == 'f' || format == 'F') && _opts.Precision == 0)
                    _buf.Append(".0");
            }

            private void AppendNumericCommon(object val, char format)
            {
                var sb = new StringBuilder();
                sb.AppendFormat(Inv, "{0:" + format + "}", val);
                if (sb.Length < _opts.Precision) sb.Insert(0, new string('0', _opts.Precision - sb.Length));
                if (sb.Length < _opts.FieldWidth) sb.Insert(0, new string(' ', _opts.FieldWidth - sb.Length));
                _buf.Append(sb.ToString());
            }

            private static string AdjustExponent(string val)
            {
                if (val[val.Length - 3] == '0') return val.Substring(0, val.Length - 3) + val.Substring(val.Length - 2, 2);
                return val;
            }

            private void AppendLeftAdj(object val, bool fPos, char type)
            {
                string text = (type == 'e' || type == 'E')
                    ? AdjustExponent(Fmt("{0:" + type + _opts.Precision.ToString(Inv) + "}", val))
                    : Fmt("{0:" + type + "}", val);
                if (fPos)
                {
                    if (_opts.SignChar) text = "+" + text;
                    else if (_opts.Space) text = " " + text;
                }
                _buf.Append(text);
                if (text.Length < _opts.FieldWidth) _buf.Append(' ', _opts.FieldWidth - text.Length);
            }

            private static bool NeedsAltForm(char format, char last)
            {
                if (format == 'X' || format == 'x') return true;
                return last != '0';
            }

            private static string AltFormPrefix(char format, int radix)
            {
                switch (radix)
                {
                    case 8: return "0";
                    case 16: return format + "0";
                    default: return "";
                }
            }

            private void AppendBase(char format, int radix)
            {
                bool unused;
                object iv = GetIntegerValue(out unused);
                if (iv is BigInteger)
                {
                    AppendBaseBigInt((BigInteger)iv, format, radix);
                    return;
                }
                int num = (int)iv;
                int mag = num;
                if (mag < 0)
                {
                    mag *= -1;
                    _opts.Space = false;
                }
                var sb = new StringBuilder();
                if (mag == 0) sb.Append('0');
                while (mag != 0)
                {
                    int d = mag % radix;   // int.MinValue stays negative after *= -1: IronPython prints "-(0000000" for "%x"
                    if (d < 10) sb.Append((char)(d + 48));
                    else if (char.IsLower(format)) sb.Append((char)(d - 10 + 97));
                    else sb.Append((char)(d - 10 + 65));
                    mag /= radix;
                }
                AppendBaseTail(sb, format, radix, num < 0, true);
            }

            private void AppendBaseBigInt(BigInteger origVal, char format, int radix)
            {
                BigInteger big = origVal;
                if (big < 0) big *= -1;
                var sb = new StringBuilder();
                switch (radix)
                {
                    case 16:
                        AppendNumberReversed(sb, char.IsLower(format) ? big.ToString("x", Inv) : big.ToString("X", Inv));
                        break;
                    case 10:
                        AppendNumberReversed(sb, big.ToString(Inv));
                        break;
                    default:
                        if (big == 0) sb.Append('0');
                        for (; big != 0; big /= radix)
                        {
                            int d = (int)(big % radix);
                            if (d < 10) sb.Append((char)(d + 48));
                            else if (char.IsLower(format)) sb.Append((char)(d - 10 + 97));
                            else sb.Append((char)(d - 10 + 65));
                        }
                        break;
                }
                AppendBaseTail(sb, format, radix, origVal < 0, false);
            }

            /// <summary>The shared tail of AppendBase / AppendBaseBigInt (sb holds the digits reversed).</summary>
            private void AppendBaseTail(StringBuilder sb, char format, int radix, bool negative, bool countSpace)
            {
                if (sb.Length < _opts.Precision) sb.Append('0', _opts.Precision - sb.Length);
                if (_opts.FieldWidth != 0)
                {
                    int signLen = (negative || _opts.SignChar) ? 1 : 0;
                    int spaceLen = (countSpace && _opts.Space) ? 1 : 0;
                    int pad = _opts.FieldWidth - (sb.Length + signLen + spaceLen);
                    if (pad > 0)
                    {
                        if (_opts.AltForm && NeedsAltForm(format, (!_opts.LeftAdj && _opts.ZeroPad) ? '0' : sb[sb.Length - 1]))
                            pad -= AltFormPrefix(format, radix).Length;
                        if (pad > 0)
                        {
                            if (_opts.LeftAdj) sb.Insert(0, " ", pad);
                            else if (_opts.ZeroPad) sb.Append('0', pad);
                            else _buf.Append(' ', pad);
                        }
                    }
                }
                if (_opts.AltForm && NeedsAltForm(format, sb[sb.Length - 1])) sb.Append(AltFormPrefix(format, radix));
                if (negative) _buf.Append('-');
                else if (_opts.SignChar) _buf.Append('+');
                else if (_opts.Space) _buf.Append(' ');
                for (int i = sb.Length - 1; i >= 0; i--) _buf.Append(sb[i]);
            }

            private static void AppendNumberReversed(StringBuilder str, string res)
            {
                int i = 0;
                while (i < res.Length - 1 && res[i] == '0') i++;
                for (int k = res.Length - 1; k >= i; k--) str.Append(res[k]);
            }

            private void AppendString(string s)
            {
                if (s == null) s = "None";
                if (_opts.Precision != -1 && s.Length > _opts.Precision) s = s.Substring(0, _opts.Precision);
                if (!_opts.LeftAdj && _opts.FieldWidth > s.Length) _buf.Append(' ', _opts.FieldWidth - s.Length);
                _buf.Append(s);
                if (_opts.LeftAdj && _opts.FieldWidth > s.Length) _buf.Append(' ', _opts.FieldWidth - s.Length);
            }
        }

        // =================================================================
        // NewStringFormatter - str.format
        // =================================================================

        private static readonly char[] Brackets = { '{', '}' };
        private static readonly char[] FieldNameEnd = { '{', '}', '!', ':' };

        private struct Piece
        {
            public string Text, FieldName, FormatSpec;
            public char? Conversion;
        }

        /// <summary>StringFormatParser: literal text, field name, spec and conversion of each piece.</summary>
        private static List<Piece> ParseFormat(string str)
        {
            var res = new List<Piece>();
            int index = 0;
            while (index != str.Length)
            {
                int start = index;
                index = str.IndexOfAny(Brackets, index);
                if (index == -1)
                {
                    res.Add(new Piece { Text = str.Substring(start, str.Length - start) });
                    break;
                }
                res.Add(ParseField(str, start, ref index));
            }
            return res;
        }

        private static Piece ParseField(string str, int lastTextStart, ref int index)
        {
            if (str[index] == '}')
            {
                index++;
                if (index == str.Length || str[index] != '}') throw new ValueError("Single '}' encountered in format string");
                string t = str.Substring(lastTextStart, index - lastTextStart);
                index++;
                return new Piece { Text = t };
            }
            if (index == str.Length - 1) throw new ValueError("Single '{' encountered in format string");
            if (str[index + 1] == '{')
            {
                string t = str.Substring(lastTextStart, ++index - lastTextStart);
                index++;
                return new Piece { Text = t };
            }
            string text = str.Substring(lastTextStart, index++ - lastTextStart);

            int depth = 1;
            char? conv = null;
            string spec = string.Empty;
            string name = ParseFieldOrSpec(str, ref index, FieldNameEnd, ref depth);
            bool end = CheckEnd(str, ref index);
            if (!end && str[index] == '!')
            {
                index++;
                if (CheckEnd(str, ref index)) throw new ValueError("end of format while looking for conversion specifier");
                conv = str[index++];
            }
            bool done;
            if (!end)
            {
                done = CheckEnd(str, ref index);
                if (!done && str[index] == ':')
                {
                    index++;
                    spec = ParseFieldOrSpec(str, ref index, Brackets, ref depth);
                }
            }
            else done = true;
            if (!done && !CheckEnd(str, ref index)) throw new ValueError("expected ':' after format specifier");
            return new Piece { Text = text, FieldName = name, FormatSpec = spec, Conversion = conv };
        }

        private static bool CheckEnd(string str, ref int index)
        {
            if (index == str.Length) throw new ValueError("unmatched '{' in format");
            if (str[index] == '}')
            {
                index++;
                return true;
            }
            return false;
        }

        private static string ParseFieldOrSpec(string str, ref int index, char[] ends, ref int depth)
        {
            int num = index - 1;
            bool stop = false;
            do
            {
                num = str.IndexOfAny(ends, num + 1);
                if (num == -1) throw new ValueError("unmatched '{' in format");
                switch (str[num])
                {
                    case '{': depth++; break;
                    case '}': depth--; break;
                    default: stop = true; break;
                }
            } while (!stop && depth != 0);
            string result = str.Substring(index, num - index);
            index = num;
            return result;
        }

        /// <summary>"...".format(*args, **kwargs), IronPython's Formatter.</summary>
        internal sealed class NewFormatter
        {
            private readonly object[] _args;
            private readonly IDictionary<string, object> _kwargs;
            private int _depth;
            private int _auto;

            internal NewFormatter(object[] args, IDictionary<string, object> kwargs)
            {
                _args = args;
                _kwargs = kwargs;
            }

            internal string ReplaceText(string format)
            {
                if (_depth == 2) throw new ValueError("Max string recursion exceeded");
                var sb = new StringBuilder();
                foreach (var p in ParseFormat(format))
                {
                    sb.Append(p.Text);
                    if (p.FieldName != null)
                    {
                        object value = GetArgumentValue(p.FieldName);
                        if (p.Conversion.HasValue)
                        {
                            switch (p.Conversion.Value)
                            {
                                case 'r': value = Py.Repr(value); break;
                                case 's': value = Py.Str(value); break;
                                default: throw new ValueError("Unknown conversion specifier " + p.Conversion.Value);
                            }
                        }
                        string spec = p.FormatSpec;
                        if (spec.IndexOf('{') != -1)
                        {
                            _depth++;
                            spec = ReplaceText(spec);
                            _depth--;
                        }
                        sb.Append(FormatValue(value, spec));
                    }
                }
                return sb.ToString();
            }

            private object GetArgumentValue(string field)
            {
                // the argument name runs to the first '.' or '['
                int i = 0;
                while (i < field.Length && field[i] != '.' && field[i] != '[') i++;
                string argName = field.Substring(0, i);
                object value;
                int n;
                if (argName.Length == 0)
                {
                    if (_auto == -1) throw new ValueError("cannot switch from manual field specification to automatic field numbering");
                    int k = _auto++;
                    if (k >= _args.Length) throw new IndexError("tuple index out of range");
                    value = _args[k];
                }
                else if (int.TryParse(argName, NumberStyles.Integer, Inv, out n))
                {
                    if (_auto > 0) throw new ValueError("cannot switch from automatic field numbering to manual field specification");
                    _auto = -1;
                    if (n < 0) n += _args.Length;
                    if (n < 0 || n >= _args.Length) throw new IndexError("tuple index out of range");
                    value = _args[n];
                }
                else
                {
                    if (_kwargs == null || !_kwargs.TryGetValue(argName, out value)) throw new KeyError(argName);
                }
                while (i != field.Length && field[i] != '}')
                {
                    char c = field[i];
                    if (c == '.' || c == '[')
                    {
                        i++;
                        bool isIndex = c == '[';
                        int start = i;
                        while (i < field.Length && field[i] != '.' && (isIndex || field[i] != '[') && (!isIndex || field[i] != ']')) i++;
                        string name = field.Substring(start, i - start);
                        if (isIndex)
                        {
                            if (i == field.Length || field[i] != ']') throw new ValueError("Missing ']' in format string");
                            i++;
                        }
                        if (name.Length == 0) throw new ValueError("Empty attribute in format string");
                        value = isIndex ? Py.GetItemForFormat(value, name) : Py.GetAttrForFormat(value, name);
                        continue;
                    }
                    throw new ValueError("Only '.' and '[' are valid in format field specifier, got " + c);
                }
                return value;
            }
        }
    }
}
