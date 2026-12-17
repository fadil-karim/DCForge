using System;
using System.Collections.Generic;
using DCAccelerate.Core;

namespace DCAccelerate.Lib
{
    // The slab-shape editing logic of Drape Floor (fresh_editor ... PointAdder
    // of 02_DrapeFloor.pushbutton/script.py), written against the small
    // interfaces below so the tests can drive it through a fake editor.
    // DrapeFloorCommand supplies the adapters over Revit's Floor /
    // SlabShapeEditor / SlabShapeVertex.
    public static partial class DrapeFloorLogic
    {
        /// <summary>One slab-shape vertex (Revit: SlabShapeVertex).</summary>
        public interface ISlabVertex
        {
            /// <summary>The vertex's position, read live; null where Revit hands none back.</summary>
            (double X, double Y, double Z)? Position { get; }
        }

        /// <summary>
        /// A floor's slab shape editor (Revit: SlabShapeEditor) - exactly the
        /// members the logic uses. The delegate-valued members stand for the
        /// Python's getattr(editor, name, None): null where this Revit's
        /// editor has no such method.
        /// </summary>
        public interface ISlabEditor
        {
            bool IsEnabled { get; }
            IEnumerable<ISlabVertex> SlabShapeVertices { get; }
            Action Enable { get; }
            Action ResetSlabShape { get; }
            /// <summary>(x, y, z) -> the new vertex. Revit 2025+.</summary>
            Func<double, double, double, ISlabVertex> AddPoint { get; }
            /// <summary>(x, y, z) -> the new vertex. Revit 2025 and earlier.</summary>
            Func<double, double, double, ISlabVertex> DrawPoint { get; }
            /// <summary>(vertex, offset).</summary>
            Action<ISlabVertex, double> ModifySubElement { get; }
            Action<ISlabVertex> DeletePoint { get; }
        }

        /// <summary>The floor, as far as its shape editor goes.</summary>
        public interface ISlabFloor
        {
            /// <summary>
            /// Revit 2024+. Throws MissingMemberException (the Python's
            /// AttributeError) where this Revit has no such method.
            /// </summary>
            ISlabEditor GetSlabShapeEditor();
            /// <summary>The Revit 2023-and-earlier property (may be null: only a flat floor has an editor).</summary>
            ISlabEditor SlabShapeEditor { get; }
        }

        /// <summary>
        /// The floor's slab shape editor, read anew (Revit 2024+ method, or
        /// the 2023-and-earlier property).
        /// </summary>
        public static ISlabEditor FreshEditor(ISlabFloor floor)
        {
            try
            {
                return floor.GetSlabShapeEditor();
            }
            catch (MissingMemberException)      // except AttributeError
            {
                return floor.SlabShapeEditor;
            }
        }

        /// <summary>
        /// Switch shape editing on. True when the editor reports it is on
        /// (or this build has no IsEnabled to ask).
        /// </summary>
        public static bool EnableEditor(ISlabEditor editor)
        {
            try
            {
                if (editor.IsEnabled)
                    return true;
            }
            catch (Exception)       // a null editor ends here too, as getattr on None did
            {
                return true;
            }
            Action fn = editor.Enable;
            if (fn != null)
            {
                try
                {
                    fn();
                }
                catch (Exception)
                {
                }
            }
            try
            {
                return editor.IsEnabled;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>
        /// The floor's shape editor CLEAN, ENABLED and with its own
        /// vertices readable: (editor, facts) where facts is (reset,
        /// enabled, vertices).
        ///
        /// ORDER MATTERS. ResetSlabShape wipes the previous edits AND switches
        /// shape editing OFF (the vertices go with it), so it has to run
        /// BEFORE Enable. Enable-then-reset leaves the editor off: no vertex
        /// to lift and every AddPoint refused - the 'slab REJECTED every
        /// point' failure. Some builds only surface the vertices after a
        /// second enable + regenerate round, so two rounds are allowed.
        /// </summary>
        /// <param name="floor">The floor.</param>
        /// <param name="regenerate">The script's doc.Regenerate.</param>
        public static (ISlabEditor editor, (bool reset, bool enabled, int vertices) facts) PrepareEditor(
            ISlabFloor floor, Action regenerate)
        {
            ISlabEditor editor = FreshEditor(floor);
            bool reset = false;
            Action fn = editor != null ? editor.ResetSlabShape : null;
            if (fn != null)
            {
                try
                {
                    fn();
                    reset = true;
                }
                catch (Exception)
                {
                    // never shape-edited - nothing to reset
                }
            }
            bool enabled = false;
            var verts = new List<ISlabVertex>();
            for (int round = 0; round < 2; round++)
            {
                enabled = EnableEditor(editor);
                try
                {
                    regenerate();
                }
                catch (Exception)
                {
                }
                try
                {
                    editor = FreshEditor(floor);
                }
                catch (Exception)
                {
                }
                try
                {
                    verts = new List<ISlabVertex>(editor.SlabShapeVertices);
                }
                catch (Exception)
                {
                    verts = new List<ISlabVertex>();
                }
                if (enabled && verts.Count > 0)
                    break;
            }
            return (editor, (reset, enabled, verts.Count));
        }

        /// <summary>
        /// The editor's add-a-point method, whatever this Revit calls it:
        /// AddPoint (Revit 2024+) or DrawPoint (2023 and earlier). A build
        /// that has dropped DrawPoint makes every point 'rejected by the
        /// slab' if the old name is called blind.
        /// </summary>
        public static Func<double, double, double, ISlabVertex> PointDrawer(ISlabEditor editor)
        {
            Func<double, double, double, ISlabVertex> fn = editor != null ? editor.AddPoint : null;
            if (fn == null)
                fn = editor != null ? editor.DrawPoint : null;
            if (fn == null)
                throw new MissingMemberException(         // raise AttributeError
                    "this Revit's SlabShapeEditor has neither AddPoint nor " +
                    "DrawPoint");
            return fn;
        }

        /// <summary>
        /// The editor's move-an-existing-vertex method, or null. Moving
        /// the slab's OWN sketch vertices onto the terrain is what stops the
        /// surface tearing down to the level at every corner.
        /// </summary>
        public static Action<ISlabVertex, double> VertexModifier(ISlabEditor editor)
        {
            return editor != null ? editor.ModifySubElement : null;
        }

        public const double VERTEX_Z_TOL = 0.003;       // ft (~1 mm) - close enough counts as ON
        public const double VERTEX_XY_TOL = 0.033;      // ft (~10 mm) - a sample THIS near an
                                                        // existing vertex IS that vertex

        /// <summary>
        /// Drive one existing slab-shape vertex to <paramref name="wantZ"/>
        /// (absolute model Z). The move is applied as a delta from the vertex's
        /// CURRENT elevation - on a freshly reset slab the delta and
        /// offset-from-base conventions coincide, and the read-back pass
        /// corrects the result either way.
        /// </summary>
        public static bool SetVertexZ(Action<ISlabVertex, double> modify, ISlabVertex v, double wantZ)
        {
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    double cur = v.Position.Value.Z;
                    if (Math.Abs(cur - wantZ) <= VERTEX_Z_TOL)
                        return true;
                    modify(v, wantZ - cur);
                }
                return Math.Abs(v.Position.Value.Z - wantZ) <= VERTEX_Z_TOL;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Remove a vertex this run added, where the build allows it.</summary>
        public static bool DeletePoint(ISlabEditor editor, ISlabVertex v)
        {
            Action<ISlabVertex> fn = editor != null ? editor.DeletePoint : null;
            if (fn == null || v == null)
                return false;
            try
            {
                fn(v);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Adds draped points to ONE slab, learning on the first point
        /// which way this Revit's add-a-point call accepts them:
        ///
        ///   'abs'  - at the terrain Z itself. The first vertex is read back:
        ///            a build that measures that Z from the slab instead is
        ///            compensated for every later point.
        ///   'face' - on the flat slab top (face_z), then moved onto the
        ///            terrain with ModifySubElement. Tried only when 'abs' is
        ///            refused; a point that would not move is deleted again so
        ///            no spike to the level is left behind.
        ///
        /// A refusal while shape editing reports OFF switches it back on and
        /// retries once. FirstError keeps Revit's own words for the report.
        /// Once a way has worked, a later refusal is that point's own problem
        /// (off the slab, say) and the other way is not tried.
        /// </summary>
        public sealed class PointAdder
        {
            public ISlabFloor Floor;
            public ISlabEditor Editor;
            public Func<double, double, double, ISlabVertex> Draw;
            public Action<ISlabVertex, double> Modify;
            public double? FaceZ;
            public Action Regen;
            public Action<string> Say;
            public List<string> Modes;
            public string Good;
            public double? Zadj;
            public string FirstError;
            public bool Healed;

            public PointAdder(ISlabFloor floor, ISlabEditor editor, Func<double, double, double, ISlabVertex> draw,
                              Action<ISlabVertex, double> modify, double? faceZ, Action regen,
                              Action<string> say = null)
            {
                Floor = floor;
                Editor = editor;
                Draw = draw;
                Modify = modify;
                FaceZ = faceZ;
                Regen = regen;
                Say = say ?? (m => { });
                Modes = new List<string> { "abs" };
                if (modify != null && faceZ != null)
                    Modes.Add("face");
                Good = null;
                Zadj = null;
                FirstError = null;
                Healed = false;
            }

            private ISlabVertex Abs(double x, double y, double z)
            {
                ISlabVertex v = Draw(x, y, z - (Zadj ?? 0.0));
                if (Zadj == null)
                {
                    Zadj = 0.0;
                    try
                    {
                        if (v != null)
                        {
                            double off = v.Position.Value.Z - z;
                            if (Math.Abs(off) > VERTEX_Z_TOL)
                            {
                                Zadj = off;
                                Say(Py.Fmt("- AddPoint here measures Z from the " +
                                           "SLAB, not absolutely - compensating " +
                                           "by {:+.3f} m.", off * 0.3048));
                                if (Modify != null)
                                    SetVertexZ(Modify, v, z);
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
                return v;
            }

            private ISlabVertex Face(double x, double y, double z)
            {
                ISlabVertex v = Draw(x, y, FaceZ.Value);
                if (v == null)
                    throw new ValueError("AddPoint gave no vertex back");
                if (!SetVertexZ(Modify, v, z))
                {
                    DeletePoint(Editor, v);
                    throw new ValueError("the point went onto the slab but would " +
                                         "not move onto the terrain");
                }
                return v;
            }

            private bool Once(string mode, double x, double y, double z)
            {
                try
                {
                    if (mode == "abs")
                        Abs(x, y, z);
                    else
                        Face(x, y, z);
                    return true;
                }
                catch (Exception ex)
                {
                    if (FirstError == null)
                        FirstError = Py.Fmt("{}", ex.Message);
                    return false;
                }
            }

            private bool Heal()
            {
                // shape editing found OFF after a refusal: on again, once
                if (Healed)
                    return false;
                Healed = true;
                try
                {
                    if (Editor.IsEnabled)
                        return false;
                }
                catch (Exception)
                {
                    return false;
                }
                if (!EnableEditor(Editor))
                    return false;
                try
                {
                    Regen();
                }
                catch (Exception)
                {
                }
                try
                {
                    Editor = FreshEditor(Floor);
                    Draw = PointDrawer(Editor);
                    Modify = VertexModifier(Editor);
                }
                catch (Exception)
                {
                    return false;
                }
                Say("- shape editing had switched off - switched back on.");
                return true;
            }

            public bool Add(double x, double y, double z)
            {
                List<string> modes = !string.IsNullOrEmpty(Good) ? new List<string> { Good } : new List<string>(Modes);
                foreach (string mode in modes)
                {
                    bool ok = Once(mode, x, y, z);
                    if (!ok && Heal())
                        ok = Once(mode, x, y, z);
                    if (ok)
                    {
                        if (Good == null)
                        {
                            Good = mode;
                            if (mode == "face")
                                Say("- Revit refused points AT the terrain " +
                                    "level, so each point is added on the " +
                                    "slab and lifted onto the terrain.");
                        }
                        return true;
                    }
                }
                return false;
            }
        }
    }
}
