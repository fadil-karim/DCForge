using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DCAccelerate.Core;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// What pyRevit's forms.WPFWindow did for every dialog after loading its
    /// XAML: Revit becomes the owner, the window gets the add-in's icon and
    /// Escape closes it. Call <see cref="Setup"/> right after
    /// InitializeComponent():
    ///
    ///   public partial class MergePipesWindow : Window
    ///   {
    ///       public MergePipesWindow() { InitializeComponent(); Wpf.Setup(this); }
    ///   }
    /// </summary>
    public static class Wpf
    {
        private static ImageSource _icon;
        private static readonly List<WeakReference> Tracked = new List<WeakReference>();

        /// <summary>The add-in's window icon.</summary>
        public static ImageSource Icon
        {
            get
            {
                if (_icon != null) return _icon;
                try
                {
                    using (Stream s = typeof(Wpf).Assembly.GetManifestResourceStream("DCAccelerate.Framework.Assets.dcaccelerate.png"))
                    {
                        if (s != null)
                        {
                            var bi = new BitmapImage();
                            bi.BeginInit();
                            bi.CacheOption = BitmapCacheOption.OnLoad;
                            bi.StreamSource = s;
                            bi.EndInit();
                            bi.Freeze();
                            _icon = bi;
                        }
                    }
                }
                catch (Exception) { }
                return _icon;
            }
        }

        /// <summary>
        /// Owner = Revit, icon, Escape closes, product name brought up to
        /// date. A tracked window (the default) is closed for good when the
        /// command that opened it ends - pass <paramref name="track"/> false
        /// for a window meant to outlive its command.
        /// </summary>
        public static void Setup(Window window, bool handleEsc = true, bool setOwner = true, bool track = true)
        {
            if (window == null) return;
            try
            {
                if (setOwner)
                {
                    IntPtr owner = Session.MainWindowHandle;
                    if (owner != IntPtr.Zero) new WindowInteropHelper(window).Owner = owner;
                }
            }
            catch (Exception) { }
            try { if (Icon != null) window.Icon = Icon; } catch (Exception) { }
            if (handleEsc)
            {
                window.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key == Key.Escape) window.Close();
                };
            }
            try { Rebrand(window); } catch (Exception) { }
            if (track) lock (Tracked) Tracked.Add(new WeakReference(window));
        }

        /// <summary>
        /// Close every dialog a command left open - a dialog whose handler
        /// threw would otherwise stay on screen with nothing behind it.
        /// </summary>
        internal static void CloseStrays()
        {
            List<WeakReference> refs;
            lock (Tracked)
            {
                refs = new List<WeakReference>(Tracked);
                Tracked.Clear();
            }
            foreach (WeakReference r in refs)
            {
                try
                {
                    var w = r.Target as Window;
                    if (w != null && w.IsVisible) w.Close();
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// Let the screen catch up in the middle of a long command: pending
        /// layout, painting and input are processed, then the command carries
        /// on. (The output window and the progress bar call this themselves.)
        /// </summary>
        public static void DoEvents()
        {
            try
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                    new DispatcherOperationCallback(f =>
                    {
                        ((DispatcherFrame)f).Continue = false;
                        return null;
                    }), frame);
                Dispatcher.PushFrame(frame);
            }
            catch (Exception) { }
        }

        // -----------------------------------------------------------------
        // product name in static dialog text
        // -----------------------------------------------------------------

        /// <summary>
        /// Bring the product name up to date in a dialog's static text
        /// (caption, labels, buttons, headers, tooltips). The XAML keeps its
        /// original wording; text boxes and anything data-bound are left
        /// alone. Text a dialog sets later from code goes through
        /// Brand.Text() itself.
        /// </summary>
        public static void Rebrand(DependencyObject root)
        {
            if (root == null || Brand.Name == Brand.LegacyName) return;
            var seen = new HashSet<DependencyObject>();
            RebrandNode(root, seen);
        }

        /// <summary>True when the text names the product the old way (so a property is only touched when it changes).</summary>
        private static bool Stale(string text)
        {
            return !string.IsNullOrEmpty(text) && Brand.Text(text) != text;
        }

        private static void RebrandNode(DependencyObject node, HashSet<DependencyObject> seen)
        {
            if (node == null || !seen.Add(node)) return;

            var window = node as Window;
            if (window != null && !BindingOperations.IsDataBound(window, Window.TitleProperty) && Stale(window.Title))
                window.Title = Brand.Text(window.Title);

            var fe = node as FrameworkElement;
            if (fe != null)
            {
                var tip = fe.ToolTip as string;
                if (Stale(tip)) fe.ToolTip = Brand.Text(tip);
            }

            if (node is TextBoxBase || node is PasswordBox) return;

            var tb = node as TextBlock;
            if (tb != null)
            {
                if (!BindingOperations.IsDataBound(tb, TextBlock.TextProperty))
                {
                    if (tb.Inlines.Count == 0) { if (Stale(tb.Text)) tb.Text = Brand.Text(tb.Text); }
                    else RebrandInlines(tb.Inlines);
                }
                return;
            }

            var headered = node as HeaderedContentControl;
            if (headered != null && Stale(headered.Header as string) && !BindingOperations.IsDataBound(headered, HeaderedContentControl.HeaderProperty))
                headered.Header = Brand.Text((string)headered.Header);

            var headeredItems = node as HeaderedItemsControl;
            if (headeredItems != null && Stale(headeredItems.Header as string) && !BindingOperations.IsDataBound(headeredItems, HeaderedItemsControl.HeaderProperty))
                headeredItems.Header = Brand.Text((string)headeredItems.Header);

            var content = node as ContentControl;
            if (content != null && Stale(content.Content as string) && !BindingOperations.IsDataBound(content, ContentControl.ContentProperty))
                content.Content = Brand.Text((string)content.Content);

            var grid = node as DataGrid;
            if (grid != null)
            {
                foreach (DataGridColumn col in grid.Columns)
                    if (Stale(col.Header as string)) col.Header = Brand.Text((string)col.Header);
            }

            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                var d = child as DependencyObject;
                if (d != null) RebrandNode(d, seen);
            }
        }

        private static void RebrandInlines(InlineCollection inlines)
        {
            foreach (Inline inline in inlines)
            {
                var run = inline as Run;
                if (run != null)
                {
                    if (Stale(run.Text) && !BindingOperations.IsDataBound(run, Run.TextProperty)) run.Text = Brand.Text(run.Text);
                    continue;
                }
                var span = inline as Span;
                if (span != null) RebrandInlines(span.Inlines);
            }
        }
    }
}
