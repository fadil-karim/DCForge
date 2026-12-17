using System;
using System.Collections;
using System.Windows;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using Document = Autodesk.Revit.DB.Document;

namespace DCAccelerate.UI
{
    /// <summary>
    /// Project Files - the file-management window for THIS project's files
    /// (port of the FilesWindow class in ProjectFiles.pushbutton/script.py,
    /// XAML from lib/pymep_project_files.xaml).
    ///
    /// The files a model's workflows depend on live together in one managed
    /// folder (&lt;exports&gt;/&lt;model&gt;/project_files/), copied in and addressed
    /// by role. First resident: the Civil 3D LandXML the Export Dashboard
    /// opens by default. Set/replace, open, or remove each file here; the
    /// other buttons pick them up automatically.
    /// </summary>
    public partial class ProjectFilesWindow : Window
    {
        private readonly string BASE;

        public ProjectFilesWindow(Document doc, string @base)
        {
            InitializeComponent();
            Wpf.Setup(this);
            BASE = @base;
            TxtProject.Text = Py.Fmt("{}  -  {}", doc.Title, BASE);
            Refresh();
        }

        // ---- list plumbing ----------------------------------------------------
        private void Refresh()
        {
            // Hashtable rows, as in the Python: the XAML binds {Binding [label]} / [file] / [status]
            var rows = new ArrayList();
            foreach (var (slot, label, name, exists, stale) in ProjectFiles.ListEntries(BASE))
            {
                var h = new Hashtable();
                h["slot"] = slot;
                h["label"] = label;
                h["file"] = Py.Truthy(name) ? name : "(not set)";
                if (exists && stale)
                    // the original changed since it was copied in - the
                    // dashboard refreshes it on launch, this just says so
                    h["status"] = "Stored (source newer)";
                else if (exists)
                    h["status"] = "Stored";
                else
                    h["status"] = Py.Truthy(name) ? "MISSING" : "-";
                rows.Add(h);
            }
            LstFiles.ItemsSource = rows;
            if (rows.Count > 0)
                LstFiles.SelectedIndex = 0;
        }

        private string SelectedSlot()
        {
            var item = LstFiles.SelectedItem as Hashtable;
            if (item == null)
            {
                StatusText.Text = "Pick a row first.";
                return null;
            }
            return (string)item["slot"];
        }

        // ---- buttons ----------------------------------------------------------
        private void on_set(object sender, RoutedEventArgs args)
        {
            string slot = SelectedSlot();
            if (slot == null)
                return;
            string picked = Forms.PickFile(
                filesFilter: "Dashboard data (*.xml;*.json)|*.xml;*.json|" +
                             "All files (*.*)|*.*",
                title: Py.Fmt("Pick the file to store for: {}", ProjectFiles.SlotLabel(slot)));
            if (string.IsNullOrEmpty(picked))
                return;
            try
            {
                ProjectFiles.StoreFile(BASE, slot, picked);
                StatusText.Text = "";
            }
            catch (Exception ex)
            {
                StatusText.Text = Py.Fmt("Couldn't store the file: {}", ex.Message);
            }
            Refresh();
        }

        private void on_open(object sender, RoutedEventArgs args)
        {
            string slot = SelectedSlot();
            if (slot == null)
                return;
            string path = ProjectFiles.SlotFile(BASE, slot);
            if (string.IsNullOrEmpty(path))
            {
                StatusText.Text = "Nothing stored for that row yet.";
                return;
            }
            try
            {
                StartProcess(path);
            }
            catch (Exception ex)
            {
                StatusText.Text = Py.Fmt("Couldn't open it: {}", ex.Message);
            }
        }

        private void on_folder(object sender, RoutedEventArgs args)
        {
            try
            {
                ProjectFiles.EnsureDir(BASE);
                StartProcess(BASE);
            }
            catch (Exception ex)
            {
                StatusText.Text = Py.Fmt("Couldn't open the folder: {}", ex.Message);
            }
        }

        private void on_remove(object sender, RoutedEventArgs args)
        {
            string slot = SelectedSlot();
            if (slot == null)
                return;
            if (ProjectFiles.RemoveSlot(BASE, slot))
                StatusText.Text = "";
            else
                StatusText.Text = "Nothing stored for that row.";
            Refresh();
        }

        private void on_close(object sender, RoutedEventArgs args)
        {
            Close();
        }

        /// <summary>
        /// Process.Start(path) as the Python called it: Windows opens the file
        /// or folder with its default program, and a failure is an exception
        /// (Shell.Open would swallow the reason the status line shows).
        /// </summary>
        private static void StartProcess(string path)
        {
            // UseShellExecute is off by default on .NET 8+; a document or folder needs it on every runtime
            var psi = new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true };
            System.Diagnostics.Process.Start(psi);
        }
    }
}
