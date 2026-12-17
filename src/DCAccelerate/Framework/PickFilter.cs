using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// A selection filter from one or two lambdas, for picks whose Python
    /// filter class only held an AllowElement test:
    ///
    ///   uidoc.Selection.PickObjects(ObjectType.Element, new PickFilter(e => e is Pipe), "Pick pipes");
    ///
    /// A filter class with state or longer logic is better ported as a
    /// class of its own, nested in its command.
    /// </summary>
    public sealed class PickFilter : ISelectionFilter
    {
        private readonly Func<Element, bool> _element;
        private readonly Func<Reference, XYZ, bool> _reference;

        /// <param name="allowElement">AllowElement(elem); an error inside it counts as "no".</param>
        /// <param name="allowReference">AllowReference(ref, point); the default allows nothing, as the scripts' filters did.</param>
        public PickFilter(Func<Element, bool> allowElement, Func<Reference, XYZ, bool> allowReference = null)
        {
            _element = allowElement;
            _reference = allowReference;
        }

        public bool AllowElement(Element elem)
        {
            try { return _element == null || _element(elem); }
            catch (Exception) { return false; }
        }

        public bool AllowReference(Reference reference, XYZ position)
        {
            try { return _reference != null && _reference(reference, position); }
            catch (Exception) { return false; }
        }
    }
}
