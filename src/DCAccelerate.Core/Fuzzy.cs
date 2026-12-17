using System;
using System.Collections.Generic;
using System.Linq;

namespace DCAccelerate.Core
{
    /// <summary>
    /// The match score behind the search box of the list picker
    /// (Forms.SelectFromList): 100 for an identical name down to 81 for
    /// "every word of the filter occurs somewhere, ignoring case"; 0 for no
    /// match. The list shows every item scoring 80 or more, best first. A
    /// filter word starting with '!' excludes items containing the rest of
    /// that word.
    /// </summary>
    public static class Fuzzy
    {
        public const int Threshold = 80;

        public static int SearchRatio(string target, string filter)
        {
            string t = target ?? "";
            string f = filter ?? "";
            if (f == t) return 100;

            string lt = t.ToLowerInvariant();
            string lf = f.ToLowerInvariant();
            if (lf == lt) return 97;

            if (t.IndexOf(f, StringComparison.Ordinal) >= 0) return 94;
            if (lt.IndexOf(lf, StringComparison.Ordinal) >= 0) return 93;

            List<string> tParts = Py.Split(t);
            List<string> fParts = Py.Split(f);
            if (fParts.All(x => tParts.Contains(x))) return 90;

            List<string> ltParts = tParts.Select(x => x.ToLowerInvariant()).ToList();
            List<string> lfParts = fParts.Select(x => x.ToLowerInvariant()).ToList();

            if (fParts.Any(x => x[0] == '!'))
            {
                List<string> excludes = lfParts.Where(x => x[0] == '!').ToList();
                lfParts = lfParts.Where(x => x[0] != '!').ToList();
                foreach (string e in excludes)
                {
                    if (e.Length == 1) continue;
                    string word = e.Substring(1);
                    if (ltParts.Any(part => part.IndexOf(word, StringComparison.Ordinal) >= 0)) return 0;
                }
            }
            if (lfParts.All(x => ltParts.Contains(x))) return 87;

            if (fParts.All(x => t.IndexOf(x, StringComparison.Ordinal) >= 0)) return 84;
            if (lfParts.All(x => lt.IndexOf(x, StringComparison.Ordinal) >= 0)) return 81;
            return 0;
        }

        /// <summary>The items whose name scores 80+ against the filter, best first (ties keep their order).</summary>
        public static List<T> Filter<T>(IEnumerable<T> items, Func<T, string> name, string filter)
        {
            return items
                .Select(x => new KeyValuePair<T, int>(x, SearchRatio(name(x), filter)))
                .OrderByDescending(p => p.Value)
                .Where(p => p.Value >= Threshold)
                .Select(p => p.Key)
                .ToList();
        }
    }
}
