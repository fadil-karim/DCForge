using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using Autodesk.Revit.UI;

namespace DCAccelerate.Framework
{
    /// <summary>
    /// Press ENTER to lock in a multi-pick (port of lib/pymep_pickui.py).
    ///
    /// Revit's Selection.PickObjects only ends from the options-bar 'Finish'
    /// button - there is no keyboard route. This adds one: while the pick
    /// runs, a background thread watches the keyboard and, the moment ENTER
    /// goes down with Revit in the foreground, finds the 'Finish' button
    /// through UI Automation and presses it - so the pick returns with
    /// everything selected, exactly like a mouse click on Finish.
    ///
    /// Everything is FAIL-SOFT: if the keyboard poll, the UI Automation
    /// lookup or the button press is unavailable, nothing breaks - the pick
    /// simply keeps its normal mouse-driven Finish. The watcher arms only
    /// after it has seen ENTER released once, so the keypress that closed a
    /// previous dialog can never finish an empty pick.
    ///
    ///   using (new EnterFinishesPick(uiapp))
    ///       refs = uidoc.Selection.PickObjects(...);
    /// </summary>
    public sealed class EnterFinishesPick : IDisposable
    {
        private const int VK_RETURN = 0x0D;
        private const int PollMs = 50;

        /// <summary>Options-bar caption of the button that ends a multi-pick.</summary>
        public static readonly string[] FINISH_CAPTIONS =
        {
            "Finish", "Fertig stellen", "Terminer", "Finalizar", "Fine", "Zakoncz", "完了", "完成",
        };

        private readonly UIApplication _uiapp;
        private volatile bool _stop;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        public EnterFinishesPick(UIApplication uiapp)
        {
            _uiapp = uiapp;
            try
            {
                IntPtr hwnd = MainHwnd();
                var t = new Thread(() => Watch(hwnd)) { IsBackground = true, Name = "DCAccelerate pick watcher" };
                t.Start();
            }
            catch (Exception) { _stop = true; }
        }

        public void Dispose()
        {
            _stop = true;
        }

        private IntPtr MainHwnd()
        {
            try { return _uiapp.MainWindowHandle; }
            catch (Exception) { }
            try { return System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; }
            catch (Exception) { return IntPtr.Zero; }
        }

        /// <summary>HWND equality across the signed/unsigned zoo: compare the low 32 bits.</summary>
        private static bool SameHwnd(IntPtr a, IntPtr b)
        {
            try { return (a.ToInt64() & 0xFFFFFFFFL) == (b.ToInt64() & 0xFFFFFFFFL); }
            catch (Exception) { return true; }      // cannot tell - do not block
        }

        private void Watch(IntPtr hwnd)
        {
            bool armed = false;                     // need one ENTER-up before firing
            while (!_stop)
            {
                Thread.Sleep(PollMs);
                bool down;
                try { down = (GetAsyncKeyState(VK_RETURN) & 0x8000) != 0; }
                catch (Exception) { return; }
                if (!down) { armed = true; continue; }
                if (!armed) continue;
                if (hwnd != IntPtr.Zero)
                {
                    try { if (!SameHwnd(GetForegroundWindow(), hwnd)) continue; }
                    catch (Exception) { }
                }
                if (_stop) return;
                if (PressFinish(hwnd)) return;      // pick is over - thread done
                armed = false;                      // button not there (yet) - re-arm
            }
        }

        /// <summary>
        /// Find the options-bar 'Finish' button under the Revit main window
        /// and invoke it (UI Automation, from THIS background thread - UIA
        /// client calls must stay off the UI thread).
        /// </summary>
        private static bool PressFinish(IntPtr hwnd)
        {
            try
            {
                AutomationElement root = null;
                if (hwnd != IntPtr.Zero)
                {
                    try { root = AutomationElement.FromHandle(hwnd); }
                    catch (Exception) { root = null; }
                }
                if (root == null) root = AutomationElement.RootElement;
                foreach (string caption in FINISH_CAPTIONS)
                {
                    Condition nameCond;
                    try { nameCond = new PropertyCondition(AutomationElement.NameProperty, caption, PropertyConditionFlags.IgnoreCase); }
                    catch (Exception) { nameCond = new PropertyCondition(AutomationElement.NameProperty, caption); }
                    var cond = new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), nameCond);
                    AutomationElement btn = root.FindFirst(TreeScope.Descendants, cond);
                    if (btn == null) continue;
                    ((InvokePattern)btn.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                    return true;
                }
            }
            catch (Exception) { }
            return false;
        }
    }
}
