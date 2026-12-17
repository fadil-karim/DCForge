using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;
using DCAccelerate.Lib;

namespace DCAccelerate.Commands
{
    // Drape Floor: Revit's Floor / SlabShapeEditor / SlabShapeVertex behind the
    // small interfaces DrapeFloorLogic works against.
    //
    // The Python found out at run time what this Revit's shape editor offers
    // (try / except AttributeError, getattr(editor, name, None)); here each
    // Revit year is compiled with exactly what its API has:
    //
    //   year        editor read from              add a point           delete a point
    //   2022, 2023  floor.SlabShapeEditor         DrawPoint             -
    //   2024        floor.GetSlabShapeEditor()    DrawPoint             DeletePoint (2024.1+)
    //   2025        floor.GetSlabShapeEditor()    AddPoint (DrawPoint   DeletePoint
    //                                             is still there)
    //   2026, 2027  floor.GetSlabShapeEditor()    AddPoint              DeletePoint
    //
    // A member this Revit lacks is a null delegate (the getattr default) or a
    // MissingMemberException (the AttributeError) - DrapeFloorLogic then takes
    // the same path the Python took.
    public sealed partial class DrapeFloorCommand
    {
        private sealed class RevitSlabFloor : DrapeFloorLogic.ISlabFloor
        {
            private readonly Floor _floor;

            public RevitSlabFloor(Floor floor)
            {
                _floor = floor;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public DrapeFloorLogic.ISlabEditor GetSlabShapeEditor()
            {
#if REVIT2024_OR_GREATER
                return RevitSlabEditor.Of(_floor.GetSlabShapeEditor());
#else
                // Revit 2023 and earlier: no such method - on to the property
                throw new MissingMemberException("'Floor' object has no attribute 'GetSlabShapeEditor'");
#endif
            }

            DrapeFloorLogic.ISlabEditor DrapeFloorLogic.ISlabFloor.SlabShapeEditor
            {
                get
                {
#if REVIT2026_OR_GREATER
                    // the property left the API with Revit 2026
                    throw new MissingMemberException("'Floor' object has no attribute 'SlabShapeEditor'");
#else
#pragma warning disable CS0618      // deprecated from Revit 2024, where GetSlabShapeEditor() answers first
                    return RevitSlabEditor.Of(_floor.SlabShapeEditor);
#pragma warning restore CS0618
#endif
                }
            }
        }

        private sealed class RevitSlabEditor : DrapeFloorLogic.ISlabEditor
        {
            private readonly SlabShapeEditor _editor;

            private RevitSlabEditor(SlabShapeEditor editor)
            {
                _editor = editor;
            }

            /// <summary>No editor (Revit gives none for a floor that is not flat) stays null.</summary>
            public static RevitSlabEditor Of(SlabShapeEditor editor)
            {
                return editor == null ? null : new RevitSlabEditor(editor);
            }

            public bool IsEnabled
            {
                get { return _editor.IsEnabled; }
            }

            public IEnumerable<DrapeFloorLogic.ISlabVertex> SlabShapeVertices
            {
                get
                {
                    SlabShapeVertexArray vertices = _editor.SlabShapeVertices;
                    return vertices == null ? null : Each(vertices);
                }
            }

            private static IEnumerable<DrapeFloorLogic.ISlabVertex> Each(SlabShapeVertexArray vertices)
            {
                foreach (SlabShapeVertex vertex in vertices)
                    yield return RevitSlabVertex.Of(vertex);
            }

            public Action Enable
            {
                get { return _editor.Enable; }
            }

            public Action ResetSlabShape
            {
                get { return _editor.ResetSlabShape; }
            }

            public Func<double, double, double, DrapeFloorLogic.ISlabVertex> AddPoint
            {
                get
                {
#if REVIT2025_OR_GREATER
                    return AddPointAt;
#else
                    return null;        // Revit 2024 and earlier: no AddPoint
#endif
                }
            }

#if REVIT2025_OR_GREATER
            private DrapeFloorLogic.ISlabVertex AddPointAt(double x, double y, double z)
            {
                return RevitSlabVertex.Of(_editor.AddPoint(new XYZ(x, y, z)));
            }
#endif

            public Func<double, double, double, DrapeFloorLogic.ISlabVertex> DrawPoint
            {
                get
                {
#if REVIT2026_OR_GREATER
                    return null;        // DrawPoint left the API with Revit 2026
#else
                    return DrawPointAt;
#endif
                }
            }

#if !REVIT2026_OR_GREATER
            private DrapeFloorLogic.ISlabVertex DrawPointAt(double x, double y, double z)
            {
#pragma warning disable CS0618      // deprecated in Revit 2025, where AddPoint is asked first
                return RevitSlabVertex.Of(_editor.DrawPoint(new XYZ(x, y, z)));
#pragma warning restore CS0618
            }
#endif

            public Action<DrapeFloorLogic.ISlabVertex, double> ModifySubElement
            {
                get { return ModifyVertex; }
            }

            private void ModifyVertex(DrapeFloorLogic.ISlabVertex v, double offset)
            {
                _editor.ModifySubElement(RevitSlabVertex.Raw(v), offset);
            }

            public Action<DrapeFloorLogic.ISlabVertex> DeletePoint
            {
                get
                {
#if REVIT2024_OR_GREATER
                    return DeleteVertex;
#else
                    return null;        // Revit 2023 and earlier: no DeletePoint
#endif
                }
            }

#if REVIT2024_OR_GREATER
            // SlabShapeEditor.DeletePoint arrived with Revit 2024.1. The call sits in a
            // method of its own that is never inlined, so on a Revit 2024.0 the missing
            // method fails at this call - inside DrapeFloorLogic.DeletePoint's try - and
            // the point counts as 'not deleted', which is what the Python's
            // getattr(editor, "DeletePoint", None) came to there.
            [MethodImpl(MethodImplOptions.NoInlining)]
            private void DeleteVertex(DrapeFloorLogic.ISlabVertex v)
            {
                _editor.DeletePoint(RevitSlabVertex.Raw(v));
            }
#endif
        }

        private sealed class RevitSlabVertex : DrapeFloorLogic.ISlabVertex
        {
            private readonly SlabShapeVertex _vertex;

            private RevitSlabVertex(SlabShapeVertex vertex)
            {
                _vertex = vertex;
            }

            public static RevitSlabVertex Of(SlabShapeVertex vertex)
            {
                return vertex == null ? null : new RevitSlabVertex(vertex);
            }

            /// <summary>The Revit vertex behind one handed out by <see cref="Of"/>.</summary>
            public static SlabShapeVertex Raw(DrapeFloorLogic.ISlabVertex v)
            {
                return v == null ? null : ((RevitSlabVertex)v)._vertex;
            }

            public (double X, double Y, double Z)? Position
            {
                get
                {
                    XYZ p = _vertex.Position;
                    if (p == null)
                        return null;
                    return (p.X, p.Y, p.Z);
                }
            }
        }
    }
}
