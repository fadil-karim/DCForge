using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using Xunit;

namespace DCAccelerate.Tests
{
    /// <summary>
    /// Drape Floor's slab-shape editing, against a fake editor that behaves
    /// the way Revit's does (port of tests/test_drape_editor.py):
    ///
    ///   * ResetSlabShape wipes the edits AND switches shape editing OFF,
    ///     taking the vertices with it;
    ///   * Enable switches it on; the corner vertices come back on the next
    ///     Regenerate;
    ///   * AddPoint is refused while shape editing is off.
    ///
    /// The v1.264 script enabled first and reset second, which left every
    /// floor with editing off: no corner lifted and every point refused
    /// ('the slab REJECTED every point'). PrepareEditor must end ENABLED
    /// with the vertices readable, whatever state the floor started in, and
    /// PointAdder must cope with the add-a-point conventions seen across
    /// Revit builds.
    /// </summary>
    public class DrapeEditorTests
    {
        // --------------------------------------------------------------- the fake
        private sealed class Vertex : DrapeFloorLogic.ISlabVertex
        {
            public (double X, double Y, double Z)? Position { get; set; }

            public Vertex(double x, double y, double z)
            {
                Position = (x, y, z);
            }
        }

        /// <summary>One floor's shape-edit state, shared by every editor read off it.</summary>
        private sealed class Slab
        {
            public double Top;
            public bool Enabled;
            public bool Relative;               // AddPoint Z measured from the slab
            public bool RefuseOffFace;          // AddPoint only ON the face
            public bool ModifyRefuses;
            public bool ResetRaises;
            public bool Legacy;
            public List<Vertex> Corners;
            public List<Vertex> Added;
            // not in the Python test's fake: one more way a build's editor can
            // misbehave, for the differential check at the end (null = the
            // Python fake, unchanged)
            public string Odd;
            public int EditorReads;

            public Slab(double top = 0.0, bool enabled = false, bool relative = false,
                        bool refuseOffFace = false, bool modifyRefuses = false,
                        bool resetRaises = false, int spikes = 0, bool legacy = false,
                        string odd = null)
            {
                Odd = odd;
                EditorReads = 0;
                Top = top;
                Enabled = enabled;
                Relative = relative;
                RefuseOffFace = refuseOffFace;
                ModifyRefuses = modifyRefuses;
                ResetRaises = resetRaises;
                Legacy = legacy;
                Corners = new List<Vertex>();
                Added = Enumerable.Range(0, spikes).Select(i => new Vertex(1.0, 1.0, top + 5.0)).ToList();
                if (enabled)
                    MakeCorners();
            }

            public void MakeCorners()
            {
                Corners = new[] { (0, 0), (10, 0), (10, 10), (0, 10) }
                    .Select(c => new Vertex(c.Item1, c.Item2, Top)).ToList();
            }
        }

        private class Editor : DrapeFloorLogic.ISlabEditor
        {
            public readonly Slab S;

            public Editor(Slab slab)
            {
                S = slab;
            }

            public bool IsEnabled
            {
                get
                {
                    if (S.Odd == "enabled_raises")
                        throw new RuntimeError("no IsEnabled");
                    return S.Enabled;
                }
            }

            public Action Enable
            {
                get
                {
                    if (S.Odd == "no_enable")
                        return null;
                    return () =>
                    {
                        if (S.Odd == "enable_raises")
                            throw new RuntimeError("cannot enable");
                        if (S.Odd == "sticky_off")
                            return;
                        S.Enabled = true;
                    };
                }
            }

            public Action ResetSlabShape
            {
                get
                {
                    if (S.Odd == "no_reset")
                        return null;
                    return () =>
                    {
                        if (S.ResetRaises)
                            throw new RuntimeError("never edited");
                        S.Enabled = false;
                        S.Corners = new List<Vertex>();
                        S.Added = new List<Vertex>();
                    };
                }
            }

            public IEnumerable<DrapeFloorLogic.ISlabVertex> SlabShapeVertices
            {
                get
                {
                    if (S.Odd == "verts_raise")
                        throw new RuntimeError("no vertices");
                    var all = new List<DrapeFloorLogic.ISlabVertex>();
                    if (S.Enabled)
                    {
                        all.AddRange(S.Corners);
                        all.AddRange(S.Added);
                    }
                    return all;
                }
            }

            /// <summary>The fake's AddPoint(p) - LegacyEditor reaches it as DrawPoint.</summary>
            protected DrapeFloorLogic.ISlabVertex AddPointAt(double x, double y, double z)
            {
                if (!S.Enabled)
                    throw new RuntimeError("Slab shape editing is not enabled.");
                if (S.Odd == "null_off_face" && Math.Abs(z - S.Top) > 1e-6)
                    return null;
                if (S.Odd == "null_on_face" && Math.Abs(z - S.Top) <= 1e-6)
                    return null;
                if (S.RefuseOffFace && Math.Abs(z - S.Top) > 1e-6)
                    throw new ValueError("The point is not on the slab.");
                double zz = z + (S.Relative ? S.Top : 0.0);
                var v = new Vertex(x, y, zz);
                if (S.Odd == "no_position")
                    v.Position = null;
                S.Added.Add(v);
                return v;
            }

            public virtual Func<double, double, double, DrapeFloorLogic.ISlabVertex> AddPoint
            {
                get { return AddPointAt; }
            }

            public virtual Func<double, double, double, DrapeFloorLogic.ISlabVertex> DrawPoint
            {
                get { return null; }
            }

            public Action<DrapeFloorLogic.ISlabVertex, double> ModifySubElement
            {
                get
                {
                    if (S.Odd == "no_modify")
                        return null;
                    return (v, delta) =>
                    {
                        if (S.ModifyRefuses)
                            throw new ValueError("cannot move this vertex");
                        (double X, double Y, double Z) p = v.Position.Value;
                        ((Vertex)v).Position = (p.X, p.Y, p.Z + delta);
                    };
                }
            }

            public Action<DrapeFloorLogic.ISlabVertex> DeletePoint
            {
                get
                {
                    if (S.Odd == "no_delete")
                        return null;
                    return v =>
                    {
                        if (S.Odd == "delete_raises")
                            throw new RuntimeError("cannot delete");
                        if (!S.Added.Remove((Vertex)v))
                            throw new ValueError("list.remove(x): x not in list");
                    };
                }
            }
        }

        /// <summary>Revit 2023 and earlier: DrawPoint, no AddPoint.</summary>
        private sealed class LegacyEditor : Editor
        {
            public LegacyEditor(Slab slab) : base(slab)
            {
            }

            public override Func<double, double, double, DrapeFloorLogic.ISlabVertex> DrawPoint
            {
                get { return AddPointAt; }
            }

            public override Func<double, double, double, DrapeFloorLogic.ISlabVertex> AddPoint
            {
                get { return null; }
            }
        }

        private sealed class Floor : DrapeFloorLogic.ISlabFloor
        {
            public readonly Slab S;

            public Floor(Slab slab)
            {
                S = slab;
            }

            private void Gate()
            {
                if (S.Odd == "editor_once")
                {
                    S.EditorReads += 1;
                    if (S.EditorReads > 1)
                        throw new RuntimeError("no editor any more");
                }
            }

            public DrapeFloorLogic.ISlabEditor GetSlabShapeEditor()
            {
                if (S.Legacy)
                    throw new MissingMemberException("GetSlabShapeEditor");     // raise AttributeError
                Gate();
                if (S.Odd == "no_editor")
                    return null;
                return new Editor(S);
            }

            public DrapeFloorLogic.ISlabEditor SlabShapeEditor
            {
                get
                {
                    Gate();
                    if (S.Odd == "no_editor")
                        return null;
                    return new LegacyEditor(S);
                }
            }
        }

        private sealed class Doc
        {
            public readonly Slab S;

            public Doc(Slab slab)
            {
                S = slab;
            }

            public void Regenerate()
            {
                if (S.Odd == "regen_raises")
                    throw new RuntimeError("regeneration failed");
                if (S.Enabled && S.Corners.Count == 0)
                    S.MakeCorners();
            }
        }

        // the script's global doc, set by Prepared
        private Doc _doc;

        private (DrapeFloorLogic.ISlabEditor editor, (bool reset, bool enabled, int vertices) facts) Prepared(Slab slab)
        {
            _doc = new Doc(slab);
            return DrapeFloorLogic.PrepareEditor(new Floor(slab), _doc.Regenerate);
        }

        // --------------------------------------------------------------- tests: PrepareEditor

        [Fact]
        public void Fresh_flat_floor_ends_enabled_with_its_corners()
        {
            var slab = new Slab();
            var (editor, facts) = Prepared(slab);
            Assert.True(facts.enabled);
            Assert.Equal(4, facts.vertices);
            Assert.True(facts.reset);
            Assert.Equal(4, editor.SlabShapeVertices.ToList().Count);
        }

        [Fact]
        public void Previously_draped_floor_is_wiped_then_enabled()
        {
            // the case the old enable-then-reset order broke: the reset
            // switched editing off after it had been switched on
            var slab = new Slab(enabled: true, spikes: 3);
            var (editor, facts) = Prepared(slab);
            Assert.True(facts.enabled);
            Assert.Empty(slab.Added);                       // old spikes gone
            Assert.Equal(4, facts.vertices);                // corners readable
            editor.AddPoint(5, 5, 2.0);                     // and points accepted
        }

        [Fact]
        public void Never_edited_floor_whose_reset_raises()
        {
            var slab = new Slab(resetRaises: true);
            var (_, facts) = Prepared(slab);
            Assert.False(facts.reset);
            Assert.True(facts.enabled);
            Assert.Equal(4, facts.vertices);
        }

        [Fact]
        public void Legacy_property_editor()
        {
            var slab = new Slab(legacy: true);
            var (editor, facts) = Prepared(slab);
            Assert.True(facts.enabled);
            Assert.IsType<LegacyEditor>(editor);
            Func<double, double, double, DrapeFloorLogic.ISlabVertex> draw = DrapeFloorLogic.PointDrawer(editor);
            DrapeFloorLogic.ISlabVertex v = draw(2, 2, 1.5);
            AlmostEqual(v.Position.Value.Z, 1.5);
        }

        /// <summary>unittest's assertAlmostEqual: round(abs(first - second), 7) == 0.</summary>
        private static void AlmostEqual(double first, double second)
        {
            Assert.True(Py.Round(Math.Abs(first - second), 7) == 0, Py.Fmt("{!r} != {!r} within 7 places", first, second));
        }

        // --------------------------------------------------------------- tests: PointAdder modes

        private DrapeFloorLogic.PointAdder AdderFor(Slab slab, Action<string> say = null)
        {
            var (editor, _) = Prepared(slab);
            double faceZ = editor.SlabShapeVertices.ToList()[0].Position.Value.Z;
            return new DrapeFloorLogic.PointAdder(new Floor(slab), editor, DrapeFloorLogic.PointDrawer(editor),
                                                  DrapeFloorLogic.VertexModifier(editor), faceZ,
                                                  _doc.Regenerate, say);
        }

        private static List<double> AddedZs(Slab slab)
        {
            return slab.Added.Select(v => Py.Round(v.Position.Value.Z, 6)).ToList();
        }

        [Fact]
        public void Absolute_build()
        {
            var slab = new Slab();
            DrapeFloorLogic.PointAdder a = AdderFor(slab);
            Assert.True(a.Add(3, 3, 17.5));
            Assert.True(a.Add(4, 4, 16.0));
            Assert.Equal("abs", a.Good);
            Assert.Equal(new[] { 17.5, 16.0 }, AddedZs(slab));
        }

        [Fact]
        public void Build_measuring_z_from_the_slab_is_compensated()
        {
            var said = new List<string>();
            var slab = new Slab(top: 1.0, relative: true);
            DrapeFloorLogic.PointAdder a = AdderFor(slab, said.Add);
            Assert.True(a.Add(3, 3, 17.5));     // lands at 18.5, corrected
            Assert.True(a.Add(4, 4, 16.0));     // compensated up front
            Assert.Equal(new[] { 17.5, 16.0 }, AddedZs(slab));
            Assert.Contains(said, m => m.Contains("SLAB"));
        }

        [Fact]
        public void Points_refused_off_the_face_are_added_on_it_and_lifted()
        {
            var said = new List<string>();
            var slab = new Slab(refuseOffFace: true);
            DrapeFloorLogic.PointAdder a = AdderFor(slab, said.Add);
            Assert.True(a.Add(3, 3, 17.5));
            Assert.True(a.Add(4, 4, 15.25));
            Assert.Equal("face", a.Good);
            Assert.Equal(new[] { 17.5, 15.25 }, AddedZs(slab));
            Assert.Contains("not on the slab", a.FirstError);
            Assert.Contains(said, m => m.Contains("lifted"));
        }

        [Fact]
        public void A_point_that_will_not_lift_is_removed_not_left_as_a_spike()
        {
            var slab = new Slab(refuseOffFace: true, modifyRefuses: true);
            DrapeFloorLogic.PointAdder a = AdderFor(slab);
            Assert.False(a.Add(3, 3, 17.5));
            Assert.Empty(slab.Added);           // nothing left at the level
            Assert.Null(a.Good);
            Assert.NotNull(a.FirstError);
        }

        [Fact]
        public void Editing_switched_off_underneath_is_switched_back_on()
        {
            var said = new List<string>();
            var slab = new Slab();
            DrapeFloorLogic.PointAdder a = AdderFor(slab, said.Add);
            slab.Enabled = false;                   // something switched it off
            Assert.True(a.Add(3, 3, 12.0));
            Assert.True(slab.Enabled);
            Assert.Contains(said, m => m.Contains("switched back on"));
            Assert.Contains("not enabled", a.FirstError);
        }

        [Fact]
        public void Known_good_way_is_not_second_guessed()
        {
            var slab = new Slab();
            DrapeFloorLogic.PointAdder a = AdderFor(slab);
            Assert.True(a.Add(3, 3, 12.0));
            Assert.Equal("abs", a.Good);
            slab.RefuseOffFace = true;              // this ONE point refused
            int before = slab.Added.Count;
            Assert.False(a.Add(4, 4, 13.0));
            Assert.Equal(before, slab.Added.Count);     // no face-mode junk
            Assert.Equal("abs", a.Good);
        }

        [Fact]
        public void Without_modify_only_the_absolute_way_is_tried()
        {
            var slab = new Slab(refuseOffFace: true);
            var (editor, _) = Prepared(slab);
            var a = new DrapeFloorLogic.PointAdder(new Floor(slab), editor, DrapeFloorLogic.PointDrawer(editor),
                                                   null, 0.0, _doc.Regenerate);
            Assert.Equal(new[] { "abs" }, a.Modes);
            Assert.False(a.Add(3, 3, 12.0));
        }

        // --------------------------------------------------------------- differential check
        //
        // Not in the Python test: the slab-shape editing logic driven through the
        // fake above over every combination of its switches (plus one extra oddity
        // at a time - see Slab.Odd), each run traced and compared with the trace
        // the Python ORIGINAL gives (fresh_editor ... PointAdder pulled out of
        // script.py by AST, as the pyMEP tests do, and driven through the same fake
        // written in Python). The traces are raw-deflated and base64-encoded below.

        private static readonly string[] PERTURB = { "none", "off1", "off2", "refuse2", "stuck2", "nomodify", "noface" };

        private static readonly string[] ODD =
        {
            "no_delete", "delete_raises", "null_off_face", "null_on_face", "no_position",
            "enabled_raises", "sticky_off", "no_enable", "enable_raises", "no_reset", "no_modify",
            "verts_raise", "regen_raises", "editor_once", "no_editor",
        };

        private static string F6(double? v)
        {
            return v == null ? "-" : Py.Pct("%.6f", v.Value);
        }

        private static string State(DrapeFloorLogic.PointAdder a, Slab slab)
        {
            return Py.Pct("%s:%s:%d:%d:[%s]", a.Good ?? "-", F6(a.Zadj), a.Healed ? 1 : 0, slab.Enabled ? 1 : 0,
                          string.Join(",", slab.Added.Select(v => F6(v.Position == null ? (double?)null : v.Position.Value.Z))));
        }

        private string Trace(double top, bool enabled, bool relative, bool refuse, bool stuck, bool resetRaises,
                             int spikes, bool legacy, string perturb, string odd)
        {
            var slab = new Slab(top: top, enabled: enabled, relative: relative, refuseOffFace: refuse,
                                modifyRefuses: stuck, resetRaises: resetRaises, spikes: spikes, legacy: legacy, odd: odd);
            var (editor, facts) = Prepared(slab);
            var parts = new List<string>
            {
                Py.Pct("r%de%dv%d%s s%dc%da%d", facts.reset ? 1 : 0, facts.enabled ? 1 : 0, facts.vertices,
                       editor == null ? "N" : editor is LegacyEditor ? "L" : "E",
                       slab.Enabled ? 1 : 0, slab.Corners.Count, slab.Added.Count),
            };
            List<DrapeFloorLogic.ISlabVertex> verts;
            try
            {
                verts = editor.SlabShapeVertices.ToList();
            }
            catch (Exception)
            {
                verts = new List<DrapeFloorLogic.ISlabVertex>();
            }
            double? faceZ = verts.Count > 0 ? verts[0].Position.Value.Z : (double?)null;
            var said = new List<string>();
            Func<double, double, double, DrapeFloorLogic.ISlabVertex> draw;
            try
            {
                draw = DrapeFloorLogic.PointDrawer(editor);
            }
            catch (Exception ex)
            {
                parts.Add("X:" + ex.Message);
                return string.Join("|", parts);
            }
            Action<DrapeFloorLogic.ISlabVertex, double> modify = DrapeFloorLogic.VertexModifier(editor);
            if (perturb == "nomodify")
                modify = null;
            if (perturb == "noface")
                faceZ = null;
            var a = new DrapeFloorLogic.PointAdder(new Floor(slab), editor, draw, modify, faceZ,
                                                   _doc.Regenerate, said.Add);
            parts.Add(string.Join(",", a.Modes));
            if (perturb == "off1")
                slab.Enabled = false;
            bool r = a.Add(3, 3, 17.5);
            parts.Add(Py.Pct("%d %s", r ? 1 : 0, State(a, slab)));
            if (perturb == "off2")
                slab.Enabled = false;
            if (perturb == "refuse2")
                slab.RefuseOffFace = true;
            if (perturb == "stuck2")
                slab.ModifyRefuses = true;
            r = a.Add(4, 4, 16.0);
            parts.Add(Py.Pct("%d %s", r ? 1 : 0, State(a, slab)));
            r = a.Add(5, 5, 15.25);
            parts.Add(Py.Pct("%d %s", r ? 1 : 0, State(a, slab)));
            parts.Add(string.IsNullOrEmpty(a.FirstError) ? "-" : a.FirstError);
            parts.Add(said.Count > 0 ? string.Join("~", said) : "-");
            return string.Join("|", parts);
        }

        /// <summary>itertools.product((False, True), repeat=5), in its order.</summary>
        private static IEnumerable<bool[]> Flags5()
        {
            for (int k = 0; k < 32; k++)
                yield return Enumerable.Range(0, 5).Select(i => ((k >> (4 - i)) & 1) == 1).ToArray();
        }

        private IEnumerable<string> Traces()
        {
            // 1) the pyMEP test's fake, every combination of its switches
            foreach (double top in new[] { 0.0, 1.0 })
                foreach (bool[] f in Flags5())
                    foreach (int spikes in new[] { 0, 3 })
                        foreach (bool legacy in new[] { false, true })
                            foreach (string perturb in PERTURB)
                                yield return Trace(top, f[0], f[1], f[2], f[3], f[4], spikes, legacy, perturb, null);
            // 2) one more oddity at a time
            foreach (string odd in ODD)
                foreach (bool[] f in Flags5())
                    foreach (bool legacy in new[] { false, true })
                        foreach (string perturb in new[] { "none", "off1", "off2", "stuck2" })
                            yield return Trace(1.0, f[0], f[1], f[2], f[3], f[4], f[0] ? 3 : 0, legacy, perturb, odd);
        }

        [Fact]
        public void Editing_logic_matches_the_python_original()
        {
            byte[] packed = Convert.FromBase64String(PYTHON_TRACES);
            string text;
            using (var input = new MemoryStream(packed))
            using (var inflate = new DeflateStream(input, CompressionMode.Decompress))
            using (var reader = new StreamReader(inflate, Encoding.ASCII))
                text = reader.ReadToEnd();
            string[] want = text.Split('\n');
            List<string> got = Traces().ToList();
            Assert.Equal(5632, want.Length);
            Assert.Equal(want.Length, got.Count);
            for (int i = 0; i < want.Length; i++)
                Assert.True(want[i] == got[i], Py.Fmt("scenario {}:\n python: {}\n c#:     {}", i, want[i], got[i]));
        }

        private const string PYTHON_TRACES =
            "7d1NbxxHtibg/fyK2s2iJSJSbo0K3qkxdxcYNNpeDPpCC1osjYhLkQZJ6cJAw799KNpuFc36yMyKzIyP52760pV5FHHixBtvZLxxzm236b789T" +
            "9Wd937v56Hf53/dPfiw/n7zb+61cP/+304C4//9334vvv+P7s3Z68f/3x3+OcX3f/6/YfeD77oXp+9ev3bKy//9fJ/3PZrVne4WV3fZnU9mvXD" +
            "1flPq7uP5z9vVpuLy/vL6/+3urxbXd/crzbX5z9dbS7O/vXyT79/PL9Y3f335f37j5uL1c2HD6uX3/786fz9f61urs/6djW029VweNCP/Pzjx8" +
            "3q55vL6/s/+nBzvbp/+G93D5086x9qy88ALdrdopjn0MV2wCu2A14xR/AqYAZo0UiKg3lhXpgXnoN5YV6YF+aFeZ3eopDnuhPaYV6hHeYVcmRe" +
            "pcwALdrdopjn0MV2wCu2A14xR/AqYAZo0c4WvfkdTr87PHSv/7Dx/P850uI+bx7rzDAbI/vZje5nl6Cf3Wn9nBRzpowRvhvguzA6Yse/2WsBaB" +
            "JFdLHULsZGojVa80bjdrTmZeG7fNe8FlFEFwvsIm0DbQNtA20DbQNtA20DbQNtA1Up5oV5YV6YF+aFeWFemBdVKVUpVSlVKVUpVSlVKVUpVSlV" +
            "KVUpVSlVKVUpVSnJpS5SlVKVUpVSlVKVklzq4oGT3a//8/3LHd+Bdv7wtJVHHtluxJHptPrH5svl/ep28+Hz3QOWPD55t3r74+Mz95vb2/PL69" +
            "XV5svm6sXq7ma1OX//8Zu584uLr3D0zeDq/PpidXX54f7xP9/fbFs5W94XEwHvr3l7MXz7IfT7QczUMX/C4B+y7u1Ds1/+0eZ3B/4YrrZJazmK" +
            "1oNaBWg/oRcrQHvz59SRLxXt4yyYPN06gptAe9wet8ftcXvcBNrj9rg9bl8ktw+4yb/HL+D2C3ixbLQ3f5KMfIFoHyZj4BNbxk0uDyrdof2EXq" +
            "wA7c2fU0e+VLSPs2ByUss7VdPb/u6rOhr6zv4YH680yi0gqnJuPetRomF5uiJN946oBhknxOak72Ttvu3lcH933iV+bPiym3M7o7k+XbBG9CBH" +
            "ehDRA1FdtXObpQexwGU303buUepMLCrsaX7utJk7WxKe/VG2U5cWHc0pZ8rD/NwJFJOGca5OXVopPacGGxpDY2gMjaFxDqq5PMzPndg0VRhn7d" +
            "SlRTtzyoHyMD93isukYZyrUxdWI8yqcyjkdGjBxs6dlXBg60OSx4SPk9C6T2w1dlmgiyUBnfBp+Eyn8LMnlfJUylMpT106lfJUylMpT6U8lfLU" +
            "KMa8MC/MS4swL8wL88K81ChWo1iNYjWK1ShWo1iNYjWK1ShWo1iNYjWK1ShWo1iNYgV8dVGNYmueGsVqFKtRrICvGsW0DbQNtA2UBLQNtA20Db" +
            "QNtA1UpZgX5oV5aRHmhXlhXpgXVSlVKVUpVSlVKVUpVSlVKVUpVSlVKVUpVSlVKVUpyaUuUpVa86hKqUqpSkkuqUqfl23cW/iyR3XLgkpYLu2L" +
            "OorUDvXi06qyfX4QM3XMnzD4h6x7W24Bs3ajNUL7eb1YAdqbP6eOfKloX0fVVdwE2uP2uD1uj9vjJtAet8ftcfs6ang3Ga0Bt1/Ai2WjvfmTZO" +
            "QLRPuKSt23G624/cxerADtzZ9TR75UtI+zYHJSyztV09v+7qs6GvrO/hgfrzTKLSCqcm4961GiYXm6Ik33jqgGGSfE5qTvZO2+7eVwf3feJX5s" +
            "+LKbczujuT5dsEb0IEd6ENEDUV21c5ulB7HAZTfTdu5R6kwsKuxpfu60mTtbEp79UbZTlxYdzSlnysP83AkUk4Zxrk5dWik9pwYbGkNjaAyNoX" +
            "EOqrk8zM+d2DRVGGft1KVFO3PKgfIwP3eKy6RhnKtTF1YjzKpzKOR0aMHGzp2VcGDrQ5LHhI+T0LpPbDV2WaCLJQGd8Gn4TKfwsyeV8lTKUylP" +
            "XTqV8lTKUylPpTyV8tQoxrwwL8xLizAvzAvzwrzUKFajWI1iNYrVKFajWI1iNYrVKFajWI1iNYrVKFajWI1iBXx1UY1ia54axWoUq1GsgK8axb" +
            "QNtA20DZQEtA20DbQNtA20DVSlmBfmhXlpEeaFeWFemBdVKVUpVSlVKVUpVSlVKVUpVSlVKVUpVSlVKVUpVSnJpS5SlVrzqEqpSqlKSS6pSp+X" +
            "bdxb+LJHdcuCSlgu7Ys6itQO9eLTqrJ9fhAzdcyfMPiHrHtbbgGzdqM1Qvt5vVgB2ps/p458qWhfR9VV3ATa4/a4PW6P2+Mm0B63x+1x+zpqeD" +
            "cZrQG3X8CLZaO9+ZNk5AtE+4pK3bcbrbj9zF6sAO3Nn1NHvlS0j7NgclLLO1XT2/7uqzoa+s7+GB+vNMotIKpybj3rUaJheboiTfeOqAYZJ8Tm" +
            "pO9k7b7t5XB/d94lfmz4sptzO6O5Pl2wRvQgR3oQ0QNRXbVzm6UHscBlN9N27lHqTCwq7Gl+7rSZO1sSnv1RtlOXFh3NKWfKw/zcCRSThnGuTl" +
            "1aKT2nBhsaQ2NoDI2hcQ6quTzMz53YNFUYZ+3UpUU7c8qB8jA/d4rLpGGcq1MXViPMqnMo5HRowcbOnZVwYOtDkseEj5PQuk9sNXZZoIslAZ3w" +
            "afhMp/CzJ5XyVMpTKU9dOpXyVMpTKU+lPJXy1CjGvDAvzEuLMC/MC/PCvNQoVqNYjWI1itUoVqNYjWI1itUoVqNYjWI1itUoVqNYjWIFfHVRjW" +
            "JrnhrFahSrUayArxrFtA20DbQNlAS0DbQNtA20DbQNVKWYF+aFeWkR5oV5YV6YF1UpVSlVKVUpVSlVKVUpVSlVKVUpVSlVKVUpVSlVKcmlLlKV" +
            "WvOoSqlKqUpJLqlKn5dt3Fv4skd1y4JKWC7tizqK1A714tOqsn1+EDN1zJ8w+Iese1tuAbN2ozVC+3m9WAHamz+njnypaF9H1VXcBNrj9rg9bo" +
            "/b4ybQHrfH7XH7Omp4NxmtAbdfwItlo735k2TkC0T7ikrdtxutuP3MXqwA7c2fU0e+VLSPs2ByUss7VdPb/u6rOhr6zv4YH680yi0gqnJuPetR" +
            "omF5uiJN946oBhknxOak72Ttvu3lcH933iV+bPiym3M7o7k+XbBG9CBHehDRA1FdtXObpQexwGU303buUepMLCrsaX7utJk7WxKe/VG2U5cWHc" +
            "0pZ8rD/NwJFJOGca5OXVopPacGGxpDY2gMjaFxDqq5PMzPndg0VRhn7dSlRTtzyoHyMD93isukYZyrUxdWI8yqcyjkdGjBxs6dlXBg60OSx4SP" +
            "k9C6T2w1dlmgiyUBnfBp+Eyn8LMnlfJUylMpT106lfJUylMpT6U8lfLUKMa8MC/MS4swL8wL88K81ChWo1iNYjWK1ShWo1iNYjWK1ShWozhdje" +
            "J/23j+/xxpcZ83j3VmmI1TahSP6meXoJ/daf3Moc4u303tuzA6Yse/mbJGcV0ooouldjE2Eq3RmjdxnV2+m9p3+a55LaKILhbYRdoG2gbaBtoG" +
            "2gbaBtoG2gbaBqpSzAvzwrwwL8wL88K8MC+qUqpSqlKqUqpSqlKqUqpSqlKqUqpSqlKqUqpSqlKSS12kKqUqpSqlKqUqJbnUxQMnu9vlFPcWvu" +
            "xR3bKgEpZL+6KOIrVDvfi0qmyfH8RMHfMnDP4h696WW8Cs3WiN0H5eL1aA9ubPqSNfKtrXUXUVN4H2uD1uj9vj9rgJtMftcXvcvo4a3k1Ga8Dt" +
            "F/Bi2Whv/iQZ+QLRvqJS9+1GK24/sxcrQHvz59SRLxXt4yyYnNTyTtX0tr/7qo6GvrM/xscrjXILiKqcW896lGhYnq5I070jqkHGCbE56TtZu2" +
            "97OdzfnXeJHxu+7ObczmiuTxesET3IkR5E9EBUV+3cZulBLHDZzbSde5Q6E4sKe5qfO23mzpaEZ3+U7dSlRUdzypnyMD93AsWkYZyrU5dWSs+p" +
            "wYbG0BgaQ2NonINqLg/zcyc2TRXGWTt1adHOnHKgPMzPneIyaRjn6tSF1Qiz6hwKOR1asLFzZyUc2PqQ5DHh4yS07hNbjV0W6GJJQCd8Gj7TKf" +
            "zs6be8dd3hZOZd32Tm3cBk5qu3Fxd/f2z1x83tZvVpc373+XZzt/rn6sPtzafHDvwQ3/7txWOPHv6Bm6vP95urXx6A4/3Np58313fnj8Dy0y+r" +
            "v4Sz78Lr1aezvj3tDve069vTZe8lLOe/kJv/0rvi1wnKBHaH6z10h+s9dCPrPeQbJ2Uiyu7GrQ93ct23k+ucO1nBSMZmYjZaBReNlNZXwdjIKt" +
            "gmolS7CsYWVkF7QaugvaC9IESxF7QXtBe0CtoL2gtCFHvBpvaCoRnmFuwFl4+UhlfB0MhesGFEqXEVDC3sBUMzzC3YCy4fKa2vgrGRVbBNRKl2" +
            "FWxhL7gzm97zFg6prNwlqKzcpausvKDrutGu6xK4Ltt0ZSXGcikDktXCn3RAwui5Nf7NpZgEVE7jusHtXo/22jqB19aFeq3ZWIum6WSuQ57mJU" +
            "8RecqLPEXkCSoviMrI0yxeazHWhuhHK5NWHjh/WR8+P1j3PT9YN6pIz8h/RSrS14cPWHr/nLsivQmxtk6WJzisO2ajVXDRSGl9FYyNrIJtIopO" +
            "Vr1Dshe0CtoL2gtCFHtBe0F7QXtBq6C9IESxF6z68lm1MRvsBZePlIZXwdDIXrBhRNHJWi6f1R2z9oLLRkrrq2BsZBVsE1F0suBOJrgH50bX6A" +
            "s269H3OdYJ7nOs3U6ubkBqu528Hn1NJsWbBd9Ohsou2PBa9reTuQ55quV2MvKU2e3kRskTVHY7mddy9tpe/ejX//mjOvOTe9s7f3ja8SOPbPfr" +
            "GDT9Y/Pl8n51u/nw+e4Blx+fvFu9/fHxmfvN7e355fXqavNlc/VidXez2py///jN3PnFxVdo/2ZwdX59sbq6/HD/+J/vb7atZOCL6ahKzl4M33" +
            "4I/X4QM3XMnzD4h6x7u13P/t2BP4bXs09rOYrWg9pYaD+hFytAe/Pn1JEvFe3jLJg83TqCm0B73B63x+1xe9wE2uP2uD1uXyS3D7jJv8cv4PYL" +
            "eLFstDd/kox8gWgfJmPgE1vGTS4P3mOC9hN6sQK0N39OHflS0T7OgslJLe+8d7Dt775lFoa+sz/Gx5dWyC0gqnJuPetRomF5uiJN946oBhknxO" +
            "ak72Ttvu3lcH933iV+bPiym3M7o7k+XbBG9CBHehDRA1FdtXObpQexwGU303buUepMLCrsaX6i1WhYs8KzP8p26tKioznlTHmYnzaM47RhnKtT" +
            "l1ZKz6nBhsbQGBpDY2icg2ouD/OThXGYFo2zdurSop055UB5mJ82jOO0YZyrUxdWI8yqcyjkdGjBxk46xU7vZEjymPBxElr3ia3GLgt0sSSgEz" +
            "4Nn+kUfvb0Wyq88LTSwps/Zdvb8/PzlHpHH/xT3ry+zeoON6vr26wFLxEkGoGauxoOD/qRn6uZAVq0u0Uxz6GL7YBXbAe8Yo7gVcAM0KKRFAfz" +
            "wrwwLzwH88K8MC/MC/M6vUUhz3UntMO8QjvMK+TIvEqZAVq0u0Uxz6GL7YBXbAe8Yo7gVcAM0KKdLdpbnzf0Lrx1uMXDb7ieamNkP7vR/ewS9D" +
            "PPW+rTxwjfhSFXlcdG7Pg3x2fbqh1FdLHULsZGojVa85LXLLbmzeu7fNe8FlFEFwvsIm0DbQNtA20DbQNtA20DbQNtA1Up5oV5YV6YF+aFeWFe" +
            "mBdVKVUpVSlVKVUpVSlVKVUpVSlVKVUpVSlVKVUpVSnJpS5SlVKVUpVSlVKVklzq4oGT3e1yinsLX/aobllQCculfVFHkdqhXnxaVbbPD2Kmjv" +
            "kTBv+QdW/LLWDWbrRGaD+vFytAe/Pn1JEvFe3rqLqKm0B73B63x+1xe9wE2uP2uD1uX0cN7yajNeD2C3ixbLQ3f5KMfIFoX1Gp+3ajFbef2YsV" +
            "oL35c+rIl4r2cRZMTmp5p2p62999VUdD39kf4+OVRrkFRFXOrWc9SjQsT1ek6d4R1SDjhNic9J2s3be9HO7vzrvEjw1fdnNuZzTXpwvWiB7kSA" +
            "8ieiCqq3Zus/QgFrjsZtrOPUqdiUWFPc3PnTZzZ0vCsz/KdurSoqM55Ux5mJ87gWLSMM7VqUsrpefUYENjaAyNoTE0zkE1l4f5uRObpgrjrJ26" +
            "tGhnTjlQHubnTnGZNIxzderCaoRZdQ6FnA4t2Ni5sxIObH1I8pjwcRJa94mtxi4LdLEkoBM+DZ/pFH729Fveuu5wMvOubzLzbmAy89Xbi4u/P7" +
            "b64+Z2s/q0Ob/7fLu5W/1z9eH25tNjB36Ib//24rFHD//AzdXn+83VLw/A8f7m08+b67vzR2D56ZfVX8LZd+H16tNZ3552h3va9e3psvcSlvNf" +
            "yM1/6V3x6wRlArvD9R66w/UeupH1HvKNkzIRZXfj1oc7ue7byXXOnaxgJGMzMRutgotGSuurYGxkFWwTUapdBWMLq6C9oFXQXtBeEKLYC9oL2g" +
            "taBe0F7QUhir1gU3vB0AxzC/aCy0dKw6tgaGQv2DCi1LgKhhb2gqEZ5hbsBZePlNZXwdjIKtgmolS7CrawF9yZTe95C4dUVu4SVFbu0lVWXtB1" +
            "3WjXdQlcl226shJjuZQByWrhTzogYfTcGv/mUkwCKqdx3eB2r0d7bZ3Aa+tCvdZsrEXTdDLXIU/zkqeIPOVFniLyBJUXRGXkaRavtRhrQ/SjlU" +
            "krD5y/rA+fH6z7nh+sG1WkZ+S/IhXp68MHLL1/zl2R3oRYWyfLExzWHbPRKrhopLS+CsZGVsE2EUUnq94h2QtaBe0F7QUhir2gvaC9oL2gVdBe" +
            "EKLYC1Z9+azamA32gstHSsOrYGhkL9gwouhkLZfP6o5Ze8FlI6X1VTA2sgq2iSg6WXAnE9yDc6Nr9AWb9ej7HOsE9znWbidXNyC13U5ej74mk+" +
            "LNgm8nQ2UXbHgt+9vJXIc81XI7GXnK7HZyo+QJKrudzGs5e22vfvTr//xRnfnJve2dPzzt+JFHtvt1DJr+sflyeb+63Xz4fPeAy49P3q3e/vj4" +
            "zP3m9vb88np1tfmyuXqxurtZbc7ff/xm7vzi4iu0fzO4Or++WF1dfrh//M/3N9tWMvDFdFQlZy+Gbz+Efj+ImTrmTxj8Q9a93a5n/+7AH8Pr2a" +
            "e1HEXrQW0stJ/QixWgvflz6siXivZxFkyebh3BTaA9bo/b4/a4PW4C7XF73B63L5LbB9zk3+MXcPsFvFg22ps/SUa+QLQPkzHwiS3jJpcH7zFB" +
            "+wm9WAHamz+njnypaB9nweSklnfeO9j2d98yC0Pf2R/j40sr5BYQVTm3nvUo0bA8XZGme0dUg4wTYnPSd7J23/ZyuL877xI/NnzZzbmd0VyfLl" +
            "gjepAjPYjogaiu2rnN0oNY4LKbaTv3KHUmFhX2ND/RajSsWeHZH2U7dWnR0ZxypjzMTxvGcdowztWpSyul59RgQ2NoDI2hMTTOQTWXh/nJwjhM" +
            "i8ZZO3Vp0c6ccqA8zE8bxnHaMM7VqQurEWbVORRyOrRgYyedYqd3MiR5TPg4Ca37xFZjlwW6WBLQCZ+Gz3QKP3v6LRVeeFpp4c2fsu3t+fl5Sr" +
            "2jD/4pb17fZnWHm9X1bdaClwgSjUBDXZ0o2GKhzapnDsR25kB+wRbynJqhnXUgtLMO5BxssdBm1TMHYjtzIBZKvO0H7AfsB+wH7AfsB+wH7Afs" +
            "B+wH7Aea2g/IqCuPkYzUc2VhftFtnfwdfmLrUclaJTuW7LjNZMfVAok8oPLoyqO7eO7YSoAEI5GiVYrWJdOSVrK1OXjfrdul29zRq0O/9u/8Ai" +
            "1a8F56t0u9feQ/5ufABHeDq2/RgrfGpwuyrIY0ZBf2oRokC8sgWaZDGptu0YI3rqcLslgAA/rtGKw7fJzW9T1O6wYep63eXlz8/bHVHze3m9Wn" +
            "zfnd59vN3eqfqw+3N58eO/BDfPu3F489evgHbq4+32+ufnkY6vc3n37eXN+dP4bCT7+s/hLOvguvV5/O+va0O9zTrm9Pl93MLee/kJv/0rvi1w" +
            "lEfPXNtKinMGWWSGkdU5qYaaEZ9Ax4yvKR0jCmNDbTop7ClFkipXVMib4yPG3h+nBP1317us7+e8r68JxY950T60a/p2TkvyK/p1Qw06KewpRZ" +
            "IqV1TGlipoVm0DPgKctHSsOY0thMi3oKU2aJlNYxJTb9lcG9apcP3Kue7V71q6OXD/54YutRd4ndq3av2r3qqoDEvWr3qt2rXv5edR1AgpG4V+" +
            "1e9aL3quvY2hy8uvZq172hHb069Gv/zi/QogXvVb/adSfsyH/Mz4EJLuFW36IF71VPF2RZDWnILuxDNUgWlkGyTIc0Nt2iBe9VTxdksQAGpD6I" +
            "+iDqg6gPoj5IQ/VBdlRH32Vuf33aF0da3OfNY50ZZmNkP7vR/ewS9LM7rZ/TluyeMEb4rpL5FfUTjhyZCxGO5Oi7XOaXfal9qX2pfal9qX2pfS" +
            "k+aV9qX2pfal9qX2pfmuW+1D0/Ylj3/NRPdc/PPT/3/NRPnfV6wc4d3HZv+nKuoe/sn3LjeRbnTujcei4QJRqWp2A33TuVRnUYEZd7EHfQyzmD" +
            "cQTGnNsYGEdgnJX7gLE6vur4quOrjm8tdXx3EPYt84fweldzejx/+ottdXHuM/qxrgkTPS+K95I5XWxnosZKJmrdUayetJpq6kmrJ62etHrS6k" +
            "mrJ51zRdS9+uxutK6yS6Cr7NLpKhd0XTfadV0C12V7gFRiLJcyIFmVZwEu42M5ct1kroPL8+JyhMt54TJwUddcXXN1zdU1D+qaB3XN1TVX17ye" +
            "mZZo670eTfHWCSjeuuTveuvR25V1gu3K2ne96gaktu96zYJL5LrlvuvB5VJiGS4v812vRXCRd0feHXl3ls+7U0cRSnl35N2Rd2fRvDtVlMWWd4" +
            "dz5d2R6qGIvDuvTkn1UAIYy7vDufLuAOMS8u7UDMZddqW0u2qqo3fLVEfPdEhj0y1aMO/OdEGWXcH70RlLXg3MZ/Aq2YttdTHPvDuvBqbnGP+8" +
            "KD4xY4ku1jBRYyUTte4oVtdVXdeyuqquq7qurXd1mrquGU7N0M46ENpZB3IOtlhos+qZA7GdORALJd72A/YD9gP2A/YD9gP2A/YD9gP2A/YDTe" +
            "0H3PNzPcc9v9nu+RVfFts9P/f83PNb/p5f8UASMJJsfFHPxY12GEnASLYcgZFk4YuKgCQ2BSQYibrm6pqra66ueS11zfMK+1ANkoVlkCzTIY1N" +
            "t2juU6RZgiwWwIDUkz5UukA9abVf1ZNWT1o9afWk1ZOeLUl/G+gZ8JTlI6VhTGlspkU9hSmzRErrmBJ9ZVDHV81NdXzV8VXHVx1fdXzV8V22jm" +
            "8b6BnwlOUjpWFMaWymRT2FKbNESuuYEpv+yuBetcsH7lWrn+petXvV7lWrn+petXvV7lU3dK+6DiDBSNyrdq960XvVdWxt1K1Ut1LdSnUri69b" +
            "mVfYh2qQLCyDZJkOaWy6RQveq54uyGIBDEh9EPVB1AdRH0R9kIbqg+yoYb3L3IHStUda3OfNY50ZZmNkP7vR/ewS9LM7rZ9z12tPFiN8V8n8iv" +
            "oJRwaXk4cjGfgul/llX2pfal9qX2pfal9qX4pP2pfal9qX2pfal9qXZrkvdc+PGNY9P/VT3fNzz889P/VTZ71esHMHt92bvpxr6Dv7p9x4nsW5" +
            "Ezq3ngtEiYblKdhN906lUR1GxOUexB30cs5gHIEx5zYGxhEYZ+U+YKyOrzq+6viq41tLHd8dhH3L/CG83tWcHs+f/mJbXZz7jH6sa8JEz4vivW" +
            "ROF9uZqLGSiVp3FKsnraaaetLqSasnrZ60etLqSedcEXWvPrsbravsEugqu3S6ygVd1412XZfAddkeIJUYy6UMSFblWYDL+FiOXDeZ6+DyvLgc" +
            "4XJeuAxc1DVX11xdc3XNg7rmQV1zdc3VNa9npiXaeq9HU7x1Aoq3Lvm73nr0dmWdYLuy9l2vugGp7btes+ASuW6573pwuZRYhsvLfNdrEVzk3Z" +
            "F3R96d5fPu1FGEUt4deXfk3Vk0704VZbHl3eFceXekeigi786rU1I9lADG8u5wrrw7wLiEvDs1g3GXXSntrprq6N0y1dEzHdLYdIsWzLszXZBl" +
            "V/B+dMaSVwPzGbxK9mJbXcwz786rgek5xj8vik/MWKKLNUzUWMlErTuKB5TafDfovw4tz/pu0H/NofRoBS3uOYJxWevZxUcsLj4mG8EwafSF4v" +
            "AjFIcfM4xgXNZ6dvERi4uPuCxDwD/wD/wD/8A/8A/8A//AP/AP/AP/wD/wD/wD/8A/8A/8A//AP/AP/AP/wD/wD/wD/8A/8A/8A//AP/AP/AP/" +
            "wD/wD/wD/8A/8A/8A//AP/AP/AP/wD/wD/wD/8A/8A/8A//AP/AP/AP/wD/wD/zj2Aqwt7Rd6FnE6N3kzw9oazfw307+/Nz58070fev9nzBWY0" +
            "1trXxexcbnVSGxiu/iu/guvovv4rv4Lr6L7+K7+C6+i+/iu/guvovv6T++i+/iu/guvovv4rv4Lr6L7+K7+C6+i+/iu/guvovv4rv4Lr6L7+K7" +
            "+J7+47v4Lr6L7+K7+C6+i+/iu/guvovv4rv4Lr6L7+K7+C6+i+/iu/guvovv4rv4Lr6L7+K7+C6+i+/iuz1Ww+7N2esD/9S/f37RHW7TjgdfdK" +
            "/PXr0e3KzucLO6vs3qejQrB76qq9MFWyy0WfXMgdjOHMgv2EKeUzO0sw6EdtaBnIMtFtqseuZAbGcOxEKJt/2A/YD9gP2A/YD9gP2A/YD9gP2A" +
            "/UBD+4Gwevn9yz+O6vf/8ePHzernm8vr+z+cdHO9un/4b3cPXjw73fzcxHRnS8KzPybudT/zMVPzcxOppGM2nVPDtCER8pxnYdp5NodTY6bm51" +
            "6oko5ZzHTBsZ5Zz6xn1jPrmfUs6/Xst+1ed3jb2PXdNnYDt42rtxcXf39s9cfN7Wb1aXN+9/l2c7f65+rD7c2nxw78EN/+7cVjjx7+gZurz/eb" +
            "q18exuf9zaefN9d354/j99Mvq7+Es+/C69Wns7497Q73tOvb0wW/Bfy6pP9Cbv5L74pfJzisqm+mRT2FKbNESuuY0sRMC82gZ8BTlo+UhjGlsZ" +
            "kW9RSmzBIprWNK9JXhaQvXh3u67tvTdfbfU9aH58S675xYN/o9JSP/Ffk9pYKZFvUUpswSKa1jShMzLTSDngFPWT5SGsaUxmZa1FOYMkuktI4p" +
            "seGvDPSW9Jb0lvSW9Jb0lu4PWM+sZ9Yz65n1zHqW0/0B+Z7ke5LvSb4n+Z6ayPd0ci2AF0da3OfNY50ZZmNkP7vR/ewS9LM7rZ9514vgu/rnV9" +
            "RPODJxfQy+q3p+2Zfal9qX2pfal9qX2pfik/al9qX2pfal9qX2pRnuS+l/6H/ofxKLPXbwki0jh0rbpn2sqMbOzRQHtj4keazC8Ikam1msx5Ji" +
            "vZTwwZ/wJ/wJf8Kf8Cf8CX/Cn5LwJ/n+5byU71++f/n+5fuX71++/ywyVu/VFXSjzwO7BOeBXbrzwAVd1412XZfAdXkeQ/9aZiyXMiBZpc8CLu" +
            "NjOXLdZK6Dy/PicoTLeeEycFF3Qt0JdSfUnVB3Qt0JdSfUnagtc3qCrfd6NMVbJ6B465K/661Hb1fWCbYra9/1qhuQ2r7rNQsukeuW+64Hl0uJ" +
            "Zbi8zHe9FsHFfQf3Hdx3cN/BfQf3Hdx3cN/BfQf3RfEn/Al/wp/wJ5QEf8KfFrsv+jQz2svdCdNevtj/w9efhubFfrk7p92uf6bb+mdySP5cVd" +
            "MHDm7M5J/JN4ZiuTE0/eCGeUI1lItDoVwcmnNwYyb/TL4xFMuNoZgJUcGH8CF8CB/Ch/AhfAgfao4POV9zvuZ8LfH52oQhEfKcZ2HaeTaHU2Om" +
            "5udeeJKOWcx0wbGeWc+sZ9Yz65n1LOv1zPdq36t9r/a92vdq36t9r/a92vk9PoQP4UP4ED6ED+FD+JDze+cdzjucdzjvcN7hvMP5vfXMemY9s5" +
            "5Zz6xnzu99r/a92vfqxr5X702tHvom0d3zDx16Y9w7A9vdDW53N6LdXb92z50R6uQx5IuZ4znW2u6G5mE0D6f0xdTxjJfj5Xg5Xo6X4+V4OV6O" +
            "l+OifJEtL3f+6/zX+a98//L9y/cv3798//L908/hT/gT/oQ/4U/4E/6EP6mX5FzYubBzYefCzoWdCzsXdi7sXNi5ML0mXo6X4+V4OV6Ol+PleD" +
            "lejpfj5fSa9Ab0BvQG9Ab0Bo7w6Q3oDeg18Sf8CX/Cn/An/Al/wp8K4U/hYWKG9+G3ZePAGvTkjz5jzfxx85H5JcyHaYeW+WPmI/NLmAfI8B7e" +
            "Mw/v4T3z8B7eMw8x4T3zABneMw+Q4T3zABneMw+Q4T3zABneMw+Q4T28Zx7ew3vm4T28Zx5iwnvmATK8Z37MtDo9b1L35uz17zddxr75ovt2W+" +
            "Z0Gy+612evXv9m7WWPi29hzptLC41M+HOmoDD9m4LwWRDGZvuZ+2SL7Uy2BoIQ5cLoMDqMDqPD6DA6jA6jw+gwOpSrIkb39X+OZ595OrOHvvN0" +
            "To9/e3s2H8mGs/rH5svl/ep28+Hz3ebityfvVm9/fHzmfnN7e355vbrafNlcvVjd3aw25+8/fjN3fnHxNYPRN4Or8+uL1dXlh/vH/3x/s23lrC" +
            "oaOTwcwrd3wpTvFDDgJ7pv0neyc18ERnM6t0SaDYxmnk0tghHKbkdgR1B2FuByGLaUvlL6FsnG5OeVnxfTYD71aXI3+myhS3C20KU7W1i9vbj4" +
            "++P0/7i53aw+bc7vPt9u7lb/XH24vfn0iAQ/xLd/e/Honod/++bq8/3m6pfVy9X7m08/b67vzh/999Mvq7+Es+/C69Wns+oOqLvRZ2bd6DOzbq" +
            "IzsznH21Tp6brIdelcV+rJPJQxVaaaKkg2Do/Dj4aM9WjIWCeAjDUOv8xgD10jU7xZOodvdqpErsPhoYypgsPj8MzTANMA0wDTANMAAyMaYGBE" +
            "A0wDbEfAPA0wDTANMA0wDXBZGuAw7WLK/GHzkfklzIdph5b5Y+Yj80uYB8jwHt4zD+/hPfPwHt4zDzHhPfMAGd4zD5DhPfMAGd4zD5DhPfMAGd" +
            "4zD5DhPbxnHt7De+bhPbxnHmLCe+YBMrxnXkVnFZ1VdFbRWUVnFZ1br+iMcmF0GB1Gh9FhdBgdRofRYXQYHcpVDaOTElN+Xikx5eeVn1d+Xvl5" +
            "5edtMD8vym5HYEcgP6/8vPLzys8rP6/8vJgG89nV922xJHiz9X3fjK6fmeLN0uv7NjtVItep7wtlTJXp6vsi2Tg8Dq8kOA7ff7CHrpEp3iydwz" +
            "c7VSLX4fBQxlTB4XF45mmAaYBpgGmAaYCBEQ0wMKIBpgG2I2CeBpgGmAaYBpgGmAYY00AF5IRmXtJmOaGZB8jwHt4zD+/hPfPwHt4zDzHhPfMQ" +
            "E94zD5DhPfMAGd4zD5DhPfMAGd4zD5DhPbxnHt7De+bhPbxnHmLCe+YhporOKjqr6Kyis4rOKjqr6KyiM/MoF0aH0WF0GB1Gh9FhdBgdRse8/L" +
            "zy88rPKz+v/LzASH5eYCQ/r/y8dgTMy88rP6/8vPLzys8rPy/zqECl9X1bLAnebH3fN6PrZ6Z4s/T6vs1Olch16vtCGVNFfV8cnvnsOHyLJcGb" +
            "5fDr0WtkijdL5/DNTpXIdTg8lDFVcHgcnnkaYBpgGmAaYBpgYEQDDIxogGmA7QiYpwGmAaYBpgGmAaYBxjRQATmhmZe0WU5o5gEyvIf3zMN7eM" +
            "88vIf3zENMeM88xIT3zANkeM88QIb3zANkeM88QIb3zANkeA/vmYf38J55eA/vmYeY8J55iKmis4rOKjqr6Kyis4rOKjqr6Mw8yoXRYXQYHUaH" +
            "0WF0GB1Gh9ExLz+v/Lzy88rPKz8vMJKfFxjJzys/rx0B8/Lzys8rP6/8vPLzys/LPCpQaX3fFkuCN1vf983o+pkp3iy9vm+zUyVynfq+UMZUUd" +
            "8Xh2c+Ow7fYknwZjn8evQameLN0jl8s1Mlch0OD2VMFRweh2eeBpgGmAaYBpgGGBjRAAMjGmAaYDsC5mmAaYBpgGmAaYBLi4W//j7LwuE8C0eS" +
            "KfTOmNA3N8fxZnWHm9X1bVbXo1m9Pqw//f3j+cXq7r8v799//MryPnxYvfz250/n7//rYTDOEo1AQ12dKNhioc2qZw7EduZALBRwrQPWAeuAdc" +
            "A6YB2wDlgHrAPWAeuAdcA6YB2wDlgHrAPNrAPbAou92qceAqfCVExL+mKi2Ps1by8+lUL1+aHkmAmDf8iutxFa5OCLitAiNoUWsSm0wC1wC9wC" +
            "t8AtcAvcAreYFhu3ZJPvDvwxVjbZ0/zcH1J3tuS5Rn/iXvczHzM1P/eHv6RjFjOdCOaZeWae/eepOv3u8PFA1/d4oBt4PDBZIpnjPe0O97Tr29" +
            "Nl2e5y/gu5+S+9K36d4DC6vpkW9RSmzBIprWNKtHrjKTAFT8FT8BQ8BU/BU8rgKYdz0vZOPLtgIua+PGV9eE6s+86JdaM8JSP/FclTKphpUU9h" +
            "yiyR0jqmRKs3ngJT8BQ8BU/BU/AUPCXD1dtdDupsdznc5XCXw10Odznc5XBPFLfALXAL3AK3wC1wC/dE3V9zf809UfPMPDPPkjh1ZxXg5+kf+x" +
            "azHffmseST4wvbvuzfz250P7sE/TyxgO+kET5ljPBdJfMr6iccOTIXIhzJ0XdlrdP4iDUVjuAj+Ag+go/gI/gIPoKP8B0+go9YU/kOH8FHrKlw" +
            "BB/BR/ARfAQfmX2d3tZy9u3h0Hf264zH9yo3sWlVzq1H351oWJ4qvKd7p9KoDjO9k537IsTl3MYQN0LcrNzXFuLiuJyL40JcHBcNw3EhLo6L49" +
            "bPcbcuE+7v07vEj429tLhIY+c+iRzY+pDksaJGpF9jo8ZmFuuxpFiPoBKuw3VQCdfhej5QuSvD9xB9SZdAX9Kl05dMlnr8uOu60a7rErgu2y8i" +
            "yw1IqH5AsipDAFzGx3LkuslcB5fnxeUIl/PCZeCSI8fAl+EyvowvAxd8GV/Gl+EyvowvHylS2efNU1y3Lpkvr0fDwDoBDKzx5eoGpDa+3Cy4RK" +
            "5bji/D5VJiGS4vw5eRPq7Dl/FluIwv48v4MlzGl/Fl4NKLY7jhLaeGnBpueMupIe2DnBoQV04NOTXkjYO4OC6Oi+NCXByXcyEujovjyhsnv5D8" +
            "QvILyS8kv5C8cXAdrsN1uA7XDza2e2jsX3+fmOFrY3cWBTxSd7B3ccE+FQSPtqg73KKub4u6Hi2aLKJP9XsbvZwoumJRLaon3mMT8Z5VdIXsZm" +
            "BoAt9DE/ieaXTFolpUT7zHJuI9FsWW8Xf8HX/H3/F3/B1/x9/xd/wdf8+YLW992X934I8RX/Z7Wp6RTe5sRHj2x3R97Wc5ZmV5RvaTdHwm8WKY" +
            "bORDdvMnTDZ/JvZizMryjKtL0vGJWa0S1h/rj/XH+mP9sf4kXSV25as5khKnd96bhZLbHO1kd7iTXd9Odj06WVaOq1PjY37XZZONqp2pFVvvJP" +
            "yYKj5ax4/ap1ZoASQD/rFUfDSMH+1Mrdh6J+HHVPHROn7E1j8N+P5h/4J/+P7h+wf88P3D9w/fP3z/8P3D9w/fP3z/8P3D94/qPg3QH9If0h/S" +
            "H9If0h/Sv1t/rD/WH+uP9act/bv8PfL3yN8jf4/8PeXn73mS+Hynpb5Vksa9eawf4ysm9etiN7qLXYIu5lkUatLI4LbyJ1Rsu4swo1cdBJixsN" +
            "tymVD2kfaR9pH2kfaR9pH2kTZEOKF9pH0kzLCPtI88bR9JD0MPQw8zRBXxlFYUUiK59urIpRRGLqXMsHbmUQm5lCLIxdQ/xnfwHXwH38F38B3t" +
            "xHdq5zvyjbmvL9+YfGPyjck3Jt+YfGPTp9LZdeze9T7EOtz/Pm8ec80wG1l4rRvttS6B17rTvFZeRqOJIriUscgqRRI0GRXBkdcSew0Gz4vBEQ" +
            "Zng8HQRN5/3+F8h/Mdznc43+F8h/Mdznc43+HsAX2H8x0OmvgO5zuc73Aw2He4Ar7D0f/T/9P/0//T/9P/ayf9v/uO+A6+g+/gO/gOvqOd+E5p" +
            "fCdkl7k2NJEXOTSRFznD6IpFtaieeG8iL3LILi9yXjMwNIHvoQl8zzS6YlEtqifeYxPxHotiy/g7/o6/4+/4O/6Ov+Pv+Dv+jr9nzJZTnmeH7P" +
            "QGYTK9wYRejFlZnpH9JB2fyfQG04x8yG7+hMnmz8RejFlZnnF1STo+MatVwvpj/bH+WH+sP9afpKvEziQQbw4nk3jTN5nEm8Uu0YXjeZ7eHE42" +
            "8qZvspE3leVpOSU+5nddVnla2phasfVOwo+p4qN1/Kh9aoUWQDLgH0vFR8P40c7Uiq13En5MFR+t40ds/dNALXlqgzzXS8RH43lq25hasfVOwo" +
            "+p4qN1/Gghz3X1IBnwj6Xio2H8aGdqxdY7CT+mio/W8SM292mA/pD+kP6Q/pD+kP6Q/t36Y/2x/lh/rD9t6d/l75G/R/4e+Xvk76knf893e1t0" +
            "qO7X4cb2efNYP4bZGN7FbnQXuwRd7E7r4ixsMnFkcFv5Eyq23UWYcWyHAzNycFsuE8o+0j7SPtI+0j7SPtI+0oYIJ7SPtI+EGfaR9pGn7SPpYe" +
            "hh6GHGqFZyrxMbKq9/HAqpf1xMvETtzCKuC6l/HIqsf4zv4Dv4Dr6D7+A72onv1M535FuXr1C+dfnW5VuXb12+dfnW50vF9d3eTg45QusSHKF1" +
            "6Y7QlvFaN9prXQKv5Xle+2txEVzKWGSZYg2ajMnJxWvJvAaDF8kqB4PzSVMHTeT9l/df3n95/+X9l/df3n95/0tIiT+Ota1Hs7Z1Ata2LvQ73H" +
            "r0vmOdYN+x9h2uprGo6Dtcs2gSeW3u73AwuIAIhsGzf4drEU3o/+n/6f/p/+n/6f/p/+n/3XfEd/AdfAffwXfwHe3Ed2rhOyG7vMihibzIoYm8" +
            "yCG7LMTFtKiyvMihibzIIbu8yMW0qIp4D03ge6bRFYtqUT3xHpuI91gUW8bf8Xf8HX/H3/F3/B1/x9/xd/w9Y7acXm8QstMbhMn0BmEyVUA2lm" +
            "dkP+n1BmEyvUE2lmdcrVONz8RejFlZnnF1STo+MatVwvpj/bH+WH+sP9afpKtE1fnWg3zJiV0nX/LQw5tKU5G33En4MVV8yLde99QKLYBkwD+W" +
            "io+G8aOdqRVb7yT8mCo+WseP2PqngbryXAd5aueND3muG5hasfVOwo+p4kOe67qnVmgBJAP+sVR8NIwf7Uyt2Hon4cdU8dE6fsTmPg3QH9If0h" +
            "/SH9If0h/Sv1t/rD/WH+uP9act/bv8PfL3yN8jf4/8PeXn73mznd/8xYfz95ud5g4V/zrc4j5vHuvMMBsj+9mN7meXoJ/daf2clLdMGSN8V8n8" +
            "ivoJR47MhQhHcvRdLvPLftN+037TftN+037TftOeCU+037TfhCP2m/ab8+w36Wvoa+hrhqgsdvKNr/9zvALoU4QY+s5TbBj/9jYqHOnx6h+bL5" +
            "f3q9vNh893D4P3+OTd6u2Pj8/cb25vzy+vV1ebL5urF6u7m9Xm/P3Hb+bOLy6+jv83g6vz64vV1eWH+8f/fH+zbeWsQudOdzek0GEJ394JU75T" +
            "aVSHmd7Jzn0R4nJuY4gbIW5W7msGce0R7RHtEZPvEbeM7MeEd4kfK6qxc58SDGx9SPJYheETNTazWI8lxXop4aM2htyyamOojaE2htoYamOojb" +
            "FE2rO9WqdutEahS6BR6NJpFBZ0XTfadV0C12X75bvEWC5lQLLKbgdcxsdy5LrJXAeX58XlCJfzwmXgopaLWi5quajlopaLWi5quajlUkqZggRb" +
            "6vVo6rZOQN3WJX+vW4/ehqwTbEPWvtdVNyC1fa9rFlwi1y33vQ4ulxLLcHmZ73Utgot7B+4duHfgbrq76W5Kupvubrq76RDX3XR3091Nh7jupt" +
            "sj2iO6m+5uurvp7qa7m+5u+vMV46+/T8xwOH/t3MUVdjZrm4Xu3aj12I2l2HLNzV+Hj1M4qSLFMHfkHUuxnGY1HeKxgBDPL5ZCnjMvQPHnH3Fy" +
            "R/GcYymW06ymQzwWEOKxHNKbZbOefD/aOUBHan2NDWdkuBkyvHSMYaP1s9EFYwwdbIQOLh1j+FiJHyFzOz+3lT/BIU/1J31+KHn4w+AfsuttNP" +
            "Fz8EU5n6nrnfixlYkfrPjZ+KKcj/dVTvzQ1IofrPjZ+KKcI416J35siuof+Sh4ovh4vPmTThpSaoqn9lDM1PxJn+GTDsB0HgrTjm+YYQaEaWfA" +
            "HB6KmZo/6QNu0gGIc4N0pUVW7On6ymq7w6cjYyvTLJ6hprmIj0331Ifa9uZ2ExEfmkEx32KHCKnrnduNRXxsuqc+t7Y3t2PTu9AqiyT0k5w+i8" +
            "wjJThDmZvJ9eH52rvkQbHdLjaKY8M9rXC+xjbnaxNRHJpBptDC+hraXF8bi+LYcE8rnK+xzfkaG97VuRfk65V7Qe4FuRfkuNm9IPeC3AtyL8i9" +
            "IPeC3AtyL8i9IPeC3AtyL8i9IPeC3Auq4V6Q3Phy40sHKje+3PgFZCPdWar0ubm+RSHHvXmsM+MLRL6ssopzlvv9pJG0a36OisEBnh6Tm7OZ6R" +
            "Mb7ieYmLpSa/Uw0cD0UaNBjQabMjUa7IqK3hX1LJ85dP08/c0MCLpdiV1JJv2sbZraFTS2K3AjwLd7NwLcCHAjwKGdGwGVCYOrOm3jXEeZozz8" +
            "FJyme6fSAA0zvZOd+yLw5Ny6DniB53LuawY83UxxM8XNlPFnemkfK6qxJ52tDWxKSPJYhbEQNXbKwI0lBW4psaBCktMrFZJUSFIhSYUkFZLKqi" +
            "2yVybXjdbfdAn0N106/c28rvMZdY7rdN1oRVw3WhHXTa6IM8kznOSR61K6Dj7OcY8QPprkKnWp1KVSlyhWqUulLpW6Sq2Hk2Drth5NTdYJqElW" +
            "rht0Y3AIoT31zZo+FaxHbynWo7cU6wo/uTQ7byPXpXMdyJs13lqGPPNWvTi3w90Odzvc7XC3w90Odzvc7XDOdTvcBUe3w11gdjsceLod7na42+" +
            "Fuh7sd7na42+Fuh7sd7nZ4C7EQ/s/qLrwPD4D+f7+///jw4CPp+Z93q6+D88PXsfmPh6G5uV19PH8wsrl8MHD77bDt+uGH/317/t+PfzHIIIMM" +
            "MsgggwwyyCCDDDLIIIMMMsgggwwyyCCDDDLIIIMMMsgggwwyyCCDDDLIIIMNGfxNLMkggwwyyCCDDDLIIIMMMsgggwwyyCCDDDLIIIMMMsgggw" +
            "wyyCCDDDLIIIMMMsgggwwyeMzg/wc=";
    }
}
