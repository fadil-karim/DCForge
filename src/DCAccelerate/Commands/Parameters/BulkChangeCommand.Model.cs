using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DCAccelerate.Core;
using DCAccelerate.Lib;
using BC = DCAccelerate.Lib.BulkChange;

namespace DCAccelerate.Commands
{
    public sealed partial class BulkChangeCommand
    {
        /// <summary>
        /// The script's module level: the rows (one per element, with
        /// category, family and type), the schedules, the Revit selection,
        /// the active schedule, the settings and the element / GUID caches -
        /// section 1 of the script plus element(), find_param() and probe().
        /// </summary>
        public sealed class Model
        {
            public Document Doc { get; private set; }
            public UIDocument UiDoc { get; private set; }

            /// <summary>rows_by_id</summary>
            public readonly Dictionary<long, BC.Row> RowsById = new Dictionary<long, BC.Row>();
            private readonly Dictionary<long, (string family, string type)> _types =
                new Dictionary<long, (string, string)>();
            private readonly List<BC.Row> _allRows = new List<BC.Row>();
            private readonly Dictionary<long, (List<BC.Row> rows, List<BC.ScheduleField> fields)> _sources =
                new Dictionary<long, (List<BC.Row>, List<BC.ScheduleField>)>();
            private readonly Dictionary<long, Element> _elements = new Dictionary<long, Element>();
            private readonly Dictionary<long, Guid?> _guids = new Dictionary<long, Guid?>();

            /// <summary>schedules</summary>
            public List<ViewSchedule> Schedules { get; private set; }
            /// <summary>
            /// selected_ids - a Python set; kept in selection order here (the
            /// set's own order only decided ties when picking the category
            /// most of the selection is in).
            /// </summary>
            public List<long> SelectedIds { get; private set; }
            public HashSet<long> SelectedSet { get; private set; }
            /// <summary>active_schedule: the id of the schedule open in the active view, or null.</summary>
            public long? ActiveSchedule { get; private set; }
            public JObj Settings { get; private set; }

            public Model(Document doc, UIDocument uidoc)
            {
                Doc = doc;
                UiDoc = uidoc;
                Schedules = CollectSchedules();
                SelectedIds = new List<long>();
                try
                {
                    foreach (ElementId i in uidoc.Selection.GetElementIds())
                    {
                        long v = RevitUtil.IdValue(i);
                        if (!SelectedIds.Contains(v)) SelectedIds.Add(v);
                    }
                }
                catch (Exception)
                {
                    SelectedIds = new List<long>();
                }
                SelectedSet = new HashSet<long>(SelectedIds);
                ActiveSchedule = null;
                try
                {
                    if (doc.ActiveView is ViewSchedule)
                        ActiveSchedule = RevitUtil.IdValue(doc.ActiveView.Id);
                }
                catch (Exception)
                {
                    ActiveSchedule = null;
                }
                Settings = Config.LoadSettings();
            }

            // -----------------------------------------------------------------
            // 1. Rows (one per element, with category, family and type) and schedules
            // -----------------------------------------------------------------

            /// <summary>The row for an element, made once and kept by element id.</summary>
            public BC.Row MakeRow(Element el)
            {
                long eid;
                try
                {
                    eid = RevitUtil.IdValue(el.Id);
                }
                catch (Exception)
                {
                    return null;
                }
                BC.Row existing;
                if (RowsById.TryGetValue(eid, out existing))
                    return existing;
                string cname;
                try
                {
                    Category cat = el.Category;
                    cname = cat != null ? Py.Fmt("{0}", cat.Name) : "(no category)";
                }
                catch (Exception)
                {
                    cname = "(no category)";
                }
                long? tid = null;
                string fam = BC.NO_TYPE;
                string tname = BC.NO_TYPE;
                try
                {
                    ElementId tId = el.GetTypeId();
                    if (tId != null && RevitUtil.IdValue(tId) > 0)
                    {
                        tid = RevitUtil.IdValue(tId);
                        if (!_types.ContainsKey(tid.Value))
                        {
                            Element typ = Doc.GetElement(tId);
                            if (typ != null)
                            {
                                // getattr(typ, "FamilyName", u"") or NO_TYPE
                                string fn = typ is ElementType ? ((ElementType)typ).FamilyName : "";
                                string tn = ParamRw.ElementName(typ);
                                _types[tid.Value] = (Py.Fmt("{0}", !string.IsNullOrEmpty(fn) ? fn : BC.NO_TYPE),
                                                     !string.IsNullOrEmpty(tn) ? tn : BC.NO_TYPE);
                            }
                            else
                            {
                                _types[tid.Value] = (BC.NO_TYPE, BC.NO_TYPE);
                            }
                        }
                        (fam, tname) = _types[tid.Value];
                    }
                }
                catch (Exception)
                {
                    tid = null;
                }
                var row = new BC.Row(eid, cname, fam, tname, tid);
                RowsById[eid] = row;
                return row;
            }

            /// <summary>
            /// Every element that can carry parameters - collected the first time
            /// the filter is used; a schedule only needs its own elements.
            /// </summary>
            public List<BC.Row> AllRows()
            {
                // "if not _all_rows": a model with none is collected again on every call
                if (_allRows.Count == 0)
                {
                    foreach (Element el in new FilteredElementCollector(Doc).WhereElementIsNotElementType())
                    {
                        try
                        {
                            Category cat = el.Category;
                            if (cat == null)
                                continue;
                            if (cat.CategoryType != CategoryType.Model
                                && cat.CategoryType != CategoryType.Annotation)
                                continue;
                            if (!cat.AllowsBoundParameters)
                                continue;
                        }
                        catch (Exception)
                        {
                            continue;
                        }
                        BC.Row r = MakeRow(el);
                        if (r != null)
                            _allRows.Add(r);
                    }
                }
                return _allRows;
            }

            /// <summary>
            /// The schedules that list elements - not templates, key schedules,
            /// title-block revision or keynote legends.
            /// </summary>
            private List<ViewSchedule> CollectSchedules()
            {
                var @out = new List<ViewSchedule>();
                foreach (ViewSchedule sch in new FilteredElementCollector(Doc).OfClass(typeof(ViewSchedule)))
                {
                    try
                    {
                        if (sch.IsTemplate)
                            continue;
                        if (sch.IsTitleblockRevisionSchedule)
                            continue;
                        if (sch.IsInternalKeynoteSchedule)
                            continue;
                        if (sch.Definition.IsKeySchedule)
                            continue;
                        @out.Add(sch);
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                Py.Sort(@out, v => Py.Fmt("{0}", v.Name).ToLowerInvariant());
                return @out;
            }

            /// <summary>
            /// (rows, fields) of a schedule: the elements it lists and its fields
            /// in schedule order.
            /// </summary>
            public (List<BC.Row> rows, List<BC.ScheduleField> fields) ScheduleSource(ViewSchedule sch)
            {
                long sid = RevitUtil.IdValue(sch.Id);
                (List<BC.Row>, List<BC.ScheduleField>) cached;
                if (_sources.TryGetValue(sid, out cached))
                    return cached;
                var srows = new List<BC.Row>();
                foreach (Element el in new FilteredElementCollector(Doc, sch.Id).WhereElementIsNotElementType())
                {
                    BC.Row r = MakeRow(el);
                    if (r != null)
                        srows.Add(r);
                }
                var fields = new List<BC.ScheduleField>();
                ScheduleDefinition d = sch.Definition;
                foreach (ScheduleFieldId fid in d.GetFieldOrder())
                {
                    try
                    {
                        ScheduleField f = d.GetField(fid);
                        string heading = f.ColumnHeading;
                        fields.Add(new BC.ScheduleField(Py.Fmt("{0}", f.GetName()),
                                                        Py.Fmt("{0}", !string.IsNullOrEmpty(heading) ? heading : ""),
                                                        f.FieldType.ToString(),
                                                        f.IsHidden,
                                                        RevitUtil.IdValue(f.ParameterId)));
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                }
                _sources[sid] = (srows, fields);
                return _sources[sid];
            }

            /// <summary>element(eid) (renamed: a member called Element would hide the Revit type): the element with that id, cached (null for a null id).</summary>
            public Element GetElement(long? eid)
            {
                if (eid == null)
                    return null;                    // the Python cached None under None
                Element el;
                if (!_elements.TryGetValue(eid.Value, out el))
                {
                    el = Doc.GetElement(RevitUtil.MakeId(eid.Value));
                    _elements[eid.Value] = el;
                }
                return el;
            }

            /// <summary>
            /// The Parameter p names on el: by its built-in id or shared GUID when
            /// the schedule gave one (so a renamed heading or a duplicate name is no
            /// problem), else by name.
            /// </summary>
            public Parameter FindParam(Element el, BC.Param p)
            {
                if (el == null)
                    return null;
                long? pid = p.Pid;
                try
                {
                    if (pid != null && pid.Value < -1)
                    {
                        Parameter prm = el.get_Parameter((BuiltInParameter)(int)pid.Value);
                        if (prm != null)
                            return prm;
                    }
                    else if (pid != null && pid.Value > 0)
                    {
                        if (!_guids.ContainsKey(pid.Value))
                        {
                            // getattr(doc.GetElement(make_id(pid)), "GuidValue", None)
                            var spe = Doc.GetElement(RevitUtil.MakeId(pid.Value)) as SharedParameterElement;
                            _guids[pid.Value] = spe != null ? spe.GuidValue : (Guid?)null;
                        }
                        if (_guids[pid.Value] != null)
                        {
                            Parameter prm = el.get_Parameter(_guids[pid.Value].Value);
                            if (prm != null)
                                return prm;
                        }
                    }
                }
                catch (Exception) { }
                try
                {
                    return el.LookupParameter(p.Name);
                }
                catch (Exception)
                {
                    return null;
                }
            }

            /// <summary>
            /// {key: {storage, readonly, yesno}} for schedule fields, read from the
            /// schedule's own elements (or their types) - writable on any counts.
            /// </summary>
            public Dictionary<string, ParamRw.ParamInfo> Probe(List<BC.UsableField> usable, List<BC.Row> sample)
            {
                var info = new Dictionary<string, ParamRw.ParamInfo>();
                var typeIds = new List<long>();
                foreach (BC.Row r in sample)
                {
                    if (r.TypeId != null && !typeIds.Contains(r.TypeId.Value))
                        typeIds.Add(r.TypeId.Value);
                }
                List<Element> inst = Py.Slice(sample, null, 80).Select(r => GetElement(r.Id)).ToList();
                List<Element> types = Py.Slice(typeIds, null, 80).Select(t => GetElement(t)).ToList();
                foreach (BC.UsableField f in usable)
                {
                    ParamRw.ParamInfo found = null;
                    // find_param reads only the pid and the name of the field
                    var p = new BC.Param { Key = f.Key, Scope = f.Scope, Name = f.Name, Pid = f.Pid };
                    foreach (Element el in (f.Scope == BC.TYPE ? types : inst))
                    {
                        Parameter prm = FindParam(el, p);
                        if (prm == null)
                            continue;
                        string st;
                        try
                        {
                            st = ParamRw.StorageName(prm.StorageType.ToString());
                        }
                        catch (Exception)
                        {
                            continue;
                        }
                        if (st == "None")
                            continue;
                        if (found == null)
                            found = new ParamRw.ParamInfo(st, true, st == "Integer" && ParamRw.IsYesno(prm));
                        if (!prm.IsReadOnly)
                        {
                            found.Readonly = false;
                            break;
                        }
                    }
                    if (found != null)
                        info[f.Key] = found;
                }
                return info;
            }
        }
    }
}
