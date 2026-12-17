using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Autodesk.Revit.UI;
using DCAccelerate.Core;
using DCAccelerate.Framework.Dialogs;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// pyRevit's <c>forms</c> module: message boxes, file and folder pickers,
    /// the list picker, the text prompt, the option switcher and the
    /// progress bar - same arguments, same defaults, same answers.
    ///
    /// Every text passes through Brand.Text() on its way to the screen, so
    /// the tools keep their original wording.
    /// </summary>
    public static class Forms
    {
        // -----------------------------------------------------------------
        // forms.alert
        // -----------------------------------------------------------------

        /// <summary>
        /// forms.alert(msg, ...) without options: true for Ok / Yes / Retry,
        /// false for Cancel / No / a closed dialog.
        ///
        /// The title defaults to the running command's name. With
        /// <paramref name="exitscript"/> the command ends after a plain Ok
        /// box, and whenever the answer is negative - follow such a call
        /// with <c>throw Script.Exit();</c> when the compiler needs to see
        /// that the code stops there.
        /// </summary>
        public static bool Alert(string msg, string title = null, string subMsg = null, string expanded = null,
                                 string footer = "", bool ok = true, bool cancel = false, bool yes = false,
                                 bool no = false, bool retry = false, bool warnIcon = true, bool exitscript = false)
        {
            bool justOk = ok && !(cancel || yes || no || retry);
            TaskDialog dlg = Build(msg, title, subMsg, expanded, footer, warnIcon);
            TaskDialogCommonButtons buttons = TaskDialogCommonButtons.None;
            if (yes) buttons |= TaskDialogCommonButtons.Yes;
            else if (ok) buttons |= TaskDialogCommonButtons.Ok;
            if (cancel) buttons |= TaskDialogCommonButtons.Cancel;
            if (no) buttons |= TaskDialogCommonButtons.No;
            if (retry) buttons |= TaskDialogCommonButtons.Retry;
            dlg.CommonButtons = buttons;

            TaskDialogResult res = dlg.Show();
            if (res == TaskDialogResult.Ok || res == TaskDialogResult.Yes || res == TaskDialogResult.Retry)
            {
                if (justOk && exitscript) throw new ScriptExit();
                return true;
            }
            if (exitscript) throw new ScriptExit();
            return false;
        }

        /// <summary>
        /// forms.alert(msg, options=[...]): the dialog offers the options as
        /// big command links and the chosen one comes back exactly as it was
        /// passed in; null when the dialog was closed instead (with
        /// <paramref name="exitscript"/> the command ends there).
        /// Revit shows at most four options.
        /// </summary>
        public static string Alert(string msg, IList<string> options, string title = null, string subMsg = null,
                                   string expanded = null, string footer = "", bool warnIcon = true,
                                   bool exitscript = false)
        {
            TaskDialog dlg = Build(msg, title, subMsg, expanded, footer, warnIcon);
            var links = new[]
            {
                TaskDialogCommandLinkId.CommandLink1, TaskDialogCommandLinkId.CommandLink2,
                TaskDialogCommandLinkId.CommandLink3, TaskDialogCommandLinkId.CommandLink4,
            };
            int n = Math.Min(options != null ? options.Count : 0, links.Length);
            for (int i = 0; i < n; i++) dlg.AddCommandLink(links[i], Brand.Text(options[i]));

            TaskDialogResult res = dlg.Show();
            int picked = res == TaskDialogResult.CommandLink1 ? 0
                       : res == TaskDialogResult.CommandLink2 ? 1
                       : res == TaskDialogResult.CommandLink3 ? 2
                       : res == TaskDialogResult.CommandLink4 ? 3 : -1;
            if (picked >= 0 && picked < n) return options[picked];
            if (exitscript) throw new ScriptExit();
            return null;
        }

        private static TaskDialog Build(string msg, string title, string subMsg, string expanded, string footer, bool warnIcon)
        {
            if (string.IsNullOrEmpty(title)) title = !string.IsNullOrEmpty(Session.CommandName) ? Session.CommandName : Brand.Name;
            var dlg = new TaskDialog(Brand.Text(title));
            dlg.MainInstruction = Brand.Text(msg ?? "");
            if (subMsg != null) dlg.MainContent = Brand.Text(subMsg);
            if (expanded != null) dlg.ExpandedContent = Brand.Text(expanded);
            string foot = !string.IsNullOrEmpty(footer) ? Brand.Text(footer.Trim()) + "\n" : "";
            dlg.FooterText = foot + Brand.Name + " " + Session.VersionTag;
            dlg.TitleAutoPrefix = false;
            dlg.MainIcon = warnIcon ? TaskDialogIcon.TaskDialogIconWarning : TaskDialogIcon.TaskDialogIconNone;
            return dlg;
        }

        // -----------------------------------------------------------------
        // files and folders
        // -----------------------------------------------------------------

        private static System.Windows.Forms.IWin32Window Owner
        {
            get { return new Win32Owner(Session.MainWindowHandle); }
        }

        private sealed class Win32Owner : System.Windows.Forms.IWin32Window
        {
            public Win32Owner(IntPtr handle) { Handle = handle; }
            public IntPtr Handle { get; private set; }
        }

        /// <summary>forms.pick_file(...): the chosen file, or null when cancelled.</summary>
        public static string PickFile(string fileExt = "*", string filesFilter = "", string initDir = "",
                                      bool restoreDir = true, string title = null)
        {
            List<string> picked = PickFiles(fileExt, filesFilter, initDir, restoreDir, false, title);
            return picked != null && picked.Count > 0 ? picked[0] : null;
        }

        /// <summary>forms.pick_file(..., multi_file=True): the chosen files, or null when cancelled.</summary>
        public static List<string> PickFiles(string fileExt = "*", string filesFilter = "", string initDir = "",
                                             bool restoreDir = true, bool multiFile = true, string title = null)
        {
            using (var dlg = new System.Windows.Forms.OpenFileDialog())
            {
                dlg.Filter = !string.IsNullOrEmpty(filesFilter) ? filesFilter : "|*." + fileExt;
                dlg.RestoreDirectory = restoreDir;
                dlg.Multiselect = multiFile;
                if (!string.IsNullOrEmpty(initDir)) dlg.InitialDirectory = initDir;
                if (!string.IsNullOrEmpty(title)) dlg.Title = Brand.Text(title);
                if (dlg.ShowDialog(Owner) != System.Windows.Forms.DialogResult.OK) return null;
                return dlg.FileNames.ToList();
            }
        }

        /// <summary>forms.save_file(...): the chosen path, or null when cancelled.</summary>
        public static string SaveFile(string fileExt = "", string filesFilter = "", string initDir = "",
                                      string defaultName = "", bool restoreDir = true, string title = null)
        {
            using (var dlg = new System.Windows.Forms.SaveFileDialog())
            {
                dlg.Filter = !string.IsNullOrEmpty(filesFilter) ? filesFilter : "|*." + fileExt;
                dlg.RestoreDirectory = restoreDir;
                if (!string.IsNullOrEmpty(initDir)) dlg.InitialDirectory = initDir;
                if (!string.IsNullOrEmpty(title)) dlg.Title = Brand.Text(title);
                dlg.FileName = defaultName ?? "";
                if (dlg.ShowDialog(Owner) != System.Windows.Forms.DialogResult.OK) return null;
                return dlg.FileName;
            }
        }

        /// <summary>forms.pick_folder(title): the chosen folder, or null when cancelled.</summary>
        public static string PickFolder(string title = null)
        {
            try
            {
                return FolderPicker.Show(Session.MainWindowHandle, title != null ? Brand.Text(title) : null);
            }
            catch (Exception)
            {
                using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                {
                    if (!string.IsNullOrEmpty(title)) dlg.Description = Brand.Text(title);
                    return dlg.ShowDialog(Owner) == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
                }
            }
        }

        // -----------------------------------------------------------------
        // stock dialogs
        // -----------------------------------------------------------------

        /// <summary>forms.ask_for_string(default, prompt, title): the text, or null when the dialog was closed.</summary>
        public static string AskForString(string @default = null, string prompt = null, string title = null)
        {
            var w = new GetValueWindow(@default, prompt, title);
            w.ShowDialog();
            return w.Response;
        }

        /// <summary>
        /// forms.SelectFromList.show(context, ...) for ONE choice: the chosen
        /// item, or null (default) when nothing was chosen.
        /// <paramref name="name"/> gives the text shown for an item (pyRevit's
        /// name_attr); without it the item's own text is shown.
        /// </summary>
        public static T SelectFromList<T>(IEnumerable<T> context, string title = "User Input", string buttonName = "Select",
                                          Func<T, string> name = null, int width = 500, int height = 600)
        {
            List<ListRow> rows = Rows(context, name, null);
            var w = new SelectFromListWindow(rows, title, buttonName, false, width, height);
            w.ShowDialog();
            if (w.Response == null || w.Response.Count == 0) return default(T);
            return (T)w.Response[0].Item;
        }

        /// <summary>
        /// forms.SelectFromList.show(context, multiselect=True, ...): the
        /// ticked and the highlighted items in list order; null when the
        /// dialog was closed without Select. <paramref name="isChecked"/>
        /// pre-ticks items (pyRevit's TemplateListItem(item, checked=True)).
        /// </summary>
        public static List<T> SelectManyFromList<T>(IEnumerable<T> context, string title = "User Input",
                                                    string buttonName = "Select", Func<T, string> name = null,
                                                    Func<T, bool> isChecked = null, int width = 500, int height = 600)
        {
            List<ListRow> rows = Rows(context, name, isChecked);
            var w = new SelectFromListWindow(rows, title, buttonName, true, width, height);
            w.ShowDialog();
            if (w.Response == null) return null;
            return w.Response.Select(r => (T)r.Item).ToList();
        }

        private static List<ListRow> Rows<T>(IEnumerable<T> context, Func<T, string> name, Func<T, bool> isChecked)
        {
            var rows = new List<ListRow>();
            foreach (T item in context ?? Enumerable.Empty<T>())
            {
                string text = name != null ? name(item) : Py.Str(item);
                rows.Add(new ListRow(item, text, isChecked != null && isChecked(item)));
            }
            return rows;
        }

        /// <summary>forms.CommandSwitchWindow.show(options, message=...): the chosen option, or null.</summary>
        public static string CommandSwitch(IEnumerable<string> options, string message = null)
        {
            var w = new CommandSwitchWindow(options, message);
            w.ShowDialog();
            return w.Response;
        }

        // -----------------------------------------------------------------
        // forms.ProgressBar
        // -----------------------------------------------------------------

        /// <summary>
        /// forms.ProgressBar: a slim bar along the top of the Revit window.
        ///
        ///   using (var pb = new Forms.ProgressBar("Sheets - {value} of {max_value}", cancellable: true))
        ///   {
        ///       foreach (...) { if (pb.Cancelled) break; pb.UpdateProgress(i, total); }
        ///   }
        ///
        /// The bar appears when it is constructed (Python's with / __enter__)
        /// and goes away on Dispose.
        /// </summary>
        public sealed class ProgressBar : IDisposable
        {
            private ProgressBarWindow _window;
            private readonly bool _indeterminate;
            private readonly int _step;

            /// <summary>The caption; {value} and {max_value} are filled in.</summary>
            public string Title { get; set; }
            public int Value { get; private set; }
            public int MaxValue { get; private set; }

            public ProgressBar(string title = "{value}/{max_value}", bool indeterminate = false, bool cancellable = false, int step = 0)
            {
                Title = title ?? "{value}/{max_value}";
                _indeterminate = indeterminate;
                _step = step;
                MaxValue = 1;
                try
                {
                    _window = new ProgressBarWindow(cancellable);
                    _window.Show();
                    Refresh();
                }
                catch (Exception) { _window = null; }
            }

            /// <summary>The user pressed Cancel.</summary>
            public bool Cancelled
            {
                get { return _window != null && _window.Cancelled; }
            }

            /// <summary>pbar.update_progress(new_value, max_value)</summary>
            public void UpdateProgress(int newValue, int maxValue = 1)
            {
                MaxValue = maxValue;
                Value = newValue;
                if (_step > 0 && newValue % _step != 0) return;
                Refresh();
            }

            private void Refresh()
            {
                if (_window == null) return;
                try
                {
                    string text = Brand.Text(Title).Replace("{value}", Value.ToString(Py.Inv)).Replace("{max_value}", MaxValue.ToString(Py.Inv));
                    double fraction = MaxValue > 0 ? (double)Value / MaxValue : 0.0;
                    _window.SetProgress(text, fraction, _indeterminate);
                    Wpf.DoEvents();
                }
                catch (Exception) { }
            }

            public void Dispose()
            {
                try { if (_window != null) _window.Close(); }
                catch (Exception) { }
                _window = null;
            }
        }
    }

    /// <summary>The Windows folder picker (the Explorer-style one, on every .NET runtime).</summary>
    internal static class FolderPicker
    {
        private const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40;
        private const uint SIGDN_FILESYSPATH = 0x80058000;
        private const int ERROR_CANCELLED = unchecked((int)0x800704C7);

        public static string Show(IntPtr owner, string title)
        {
            var dialog = (IFileDialog)new FileOpenDialogCom();
            try
            {
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM);
                if (!string.IsNullOrEmpty(title)) dialog.SetTitle(title);
                int hr = dialog.Show(owner);
                if (hr == ERROR_CANCELLED) return null;
                if (hr != 0) Marshal.ThrowExceptionForHR(hr);
                IShellItem item;
                dialog.GetResult(out item);
                string path;
                item.GetDisplayName(SIGDN_FILESYSPATH, out path);
                Marshal.ReleaseComObject(item);
                return path;
            }
            finally
            {
                Marshal.ReleaseComObject(dialog);
            }
        }

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        private class FileOpenDialogCom { }

        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }
    }
}
