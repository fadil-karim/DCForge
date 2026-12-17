using System;
using System.Collections.Generic;
using System.Globalization;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    /// <summary>
    /// What the three Fencing scripts (Place New Fence, Update Fence, Fence
    /// Network) write identically: the record time stamp, the MARK list, the
    /// family promotion and the endpoint-family resolution. Each script's
    /// own texts live in its <c>&lt;Name&gt;Logic</c> class.
    /// </summary>
    public static class FenceTools
    {
        /// <summary>The 3D-view message every Fencing tool stops with.</summary>
        public const string NO_VIEW3D = "No 3D view found in the model - create one and re-run.";

        /// <summary>datetime.datetime.now().strftime("%Y-%m-%dT%H:%M:%S") - the record's "updated".</summary>
        public static string Stamp(DateTime now)
        {
            return now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The MARK values: [prefix + str(i + 1) for i in range(n)] when MARK
        /// numbering is on, else null (None).
        /// </summary>
        public static List<string> Marks(bool markOn, string prefix, int n)
        {
            if (!markOn) return null;
            var marks = new List<string>();
            for (int i = 0; i < n; i++) marks.Add(prefix + Py.Str(i + 1));
            return marks;
        }

        /// <summary>
        /// The PRIMARY carries the record; a foundation-only pair promotes
        /// the foundation to primary: (post, foundation), or (foundation,
        /// None) when there is no post.
        /// </summary>
        public static (T Primary, T Secondary) Promote<T>(T post, T foundation) where T : class
        {
            if (post == null) return (foundation, null);
            return (post, foundation);
        }

        /// <summary>
        /// The endpoint families: the in-between ones when both 'keep the
        /// same' ticks are on, otherwise each slot that is not kept the same
        /// is resolved on its own - the end post first, then the end
        /// foundation (the resolve calls happen in that order, and only for
        /// the slots that need them).
        /// </summary>
        public static (T EndPost, T EndFoundation) EndSymbols<T>(bool samePosts, bool sameFoundations, T post,
                                                                 T foundation, Func<T> resolveEndPost,
                                                                 Func<T> resolveEndFoundation) where T : class
        {
            if (samePosts && sameFoundations) return (post, foundation);
            T endPost = samePosts ? post : resolveEndPost();
            T endFoundation = sameFoundations ? foundation : resolveEndFoundation();
            return (endPost, endFoundation);
        }

        /// <summary>Python's <c>value or dflt</c> for a value shown in a message.</summary>
        internal static object Or(object value, object dflt)
        {
            return Py.Truthy(value) ? value : dflt;
        }

        /// <summary>The list items of a record field (<c>rec.get(key) or []</c>) as dicts.</summary>
        internal static List<IDictionary<string, object>> Dicts(object value)
        {
            var outList = new List<IDictionary<string, object>>();
            if (!Py.Truthy(value)) return outList;
            foreach (object o in (System.Collections.IEnumerable)value)
                outList.Add((IDictionary<string, object>)o);
            return outList;
        }

        /// <summary>len(value or []).</summary>
        internal static int Len(object value)
        {
            if (!Py.Truthy(value)) return 0;
            if (value is System.Collections.ICollection c) return c.Count;
            int n = 0;
            foreach (object _ in (System.Collections.IEnumerable)value) n++;
            return n;
        }
    }
}
