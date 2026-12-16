using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DCForge.Core;
using DCForge.Lib;
using Xunit;

namespace DCForge.Tests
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
    }
}
