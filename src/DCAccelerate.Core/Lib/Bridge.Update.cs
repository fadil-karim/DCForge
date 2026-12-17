using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // 3. Updating a built bridge
    public static partial class Bridge
    {
        /// <summary>
        /// What an update does with the tracked members: Update (key, member)
        /// for keys that still exist, Create the members with new keys, Delete
        /// the keys that vanished. The lists follow the order the members and
        /// the old keys come in (Python leaves the order to its dict and set).
        /// </summary>
        public static MemberDiff DiffMembers(IEnumerable<string> oldKeys, IEnumerable<Member> newMembers)
        {
            // dict((m["key"], m) for m in new_members): a key seen twice keeps its place, the later member wins
            var order = new List<string>();
            var newByKey = new Dictionary<string, Member>(StringComparer.Ordinal);
            foreach (Member m in newMembers)
            {
                if (!newByKey.ContainsKey(m.Key)) order.Add(m.Key);
                newByKey[m.Key] = m;
            }
            // set(old_keys or [])
            var old = new HashSet<string>(StringComparer.Ordinal);
            var oldOrder = new List<string>();
            if (oldKeys != null)
            {
                foreach (string k in oldKeys)
                    if (old.Add(k)) oldOrder.Add(k);
            }
            var diff = new MemberDiff();
            diff.Update = new List<(string key, Member member)>();
            diff.Create = new List<Member>();
            diff.Delete = new List<string>();
            foreach (string k in order)
                if (old.Contains(k)) diff.Update.Add((k, newByKey[k]));
            foreach (string k in order)
                if (!old.Contains(k)) diff.Create.Add(newByKey[k]);
            foreach (string k in oldOrder)
                if (!newByKey.ContainsKey(k)) diff.Delete.Add(k);
            return diff;
        }

        /// <summary>
        /// When the bridge keeps its shape - span, width, post size and
        /// height, and the level difference - within tol metres, the whole
        /// thing just moves: (dx, dy, dz, dangle) from the old frame to the
        /// new, else None (the deck must be rebuilt).
        /// </summary>
        public static (double dx, double dy, double dz, double da)? RigidMotion(Frame oldFrame, Frame newFrame,
                                                                               double tol = 0.001)
        {
            foreach (string k in SHAPE_KEYS)
            {
                if (Math.Abs(oldFrame[k] - newFrame[k]) > tol)
                    return null;
            }
            if (Math.Abs((oldFrame.Z1 - oldFrame.Z0) - (newFrame.Z1 - newFrame.Z0)) > tol)
                return null;
            double dx = newFrame.Origin.x - oldFrame.Origin.x;
            double dy = newFrame.Origin.y - oldFrame.Origin.y;
            double dz = newFrame.Z0 - oldFrame.Z0;
            double da = newFrame.Angle - oldFrame.Angle;
            // as the Python: an angle difference of infinity never leaves these loops
            while (da > Math.PI)
                da -= 2 * Math.PI;
            while (da < -Math.PI)
                da += 2 * Math.PI;
            return (dx, dy, dz, da);
        }

        /// <summary>False when the posts have not moved (within tol metres).</summary>
        public static bool FrameChanged(Frame oldFrame, Frame newFrame, double tol = 0.0005)
        {
            var a = oldFrame.Origin;
            var b = newFrame.Origin;
            if (Math.Abs(a.x - b.x) > tol || Math.Abs(a.y - b.y) > tol)
                return true;
            foreach (string k in SHAPE_KEYS)
            {
                if (Math.Abs(oldFrame[k] - newFrame[k]) > tol)
                    return true;
            }
            foreach (string k in new[] { "z0", "z1", "post_height" })     // a post height change re-curves the trusses
            {
                if (Math.Abs(oldFrame[k] - newFrame[k]) > tol)
                    return true;
            }
            return Math.Abs(oldFrame.Angle - newFrame.Angle) > 1e-7;
        }
    }
}
