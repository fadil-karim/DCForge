using Autodesk.Revit.Attributes;
using DCAccelerate.Core;
using DCAccelerate.Framework;
using DCAccelerate.Lib;
using DCAccelerate.UI;

namespace DCAccelerate.Commands
{
    /// <summary>
    /// Networks > Network Settings (port of
    /// 02_NetworkTools.stack/02_NetworkSettings.pushbutton/script.py) -
    /// configure the Networks dashboard.
    ///
    /// One dialog for everything the Networks buttons need: the filter word
    /// that makes a placed family an INPUT NODE (families whose FAMILY name
    /// contains it; the instance's type name names its network), the folder
    /// Apply Edits reads the dashboard's saved edits file from (blank =
    /// Downloads), and whether Apply Edits asks before changing the model.
    /// Saved per user in the pyMEP settings.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class NetworkSettingsCommand : DcaCommand
    {
        protected override void Run()
        {
            JObj settings = Config.LoadSettings();
            (string filt, string folder, bool confirm) = DrainageNetworks.NetworksSettings(settings);

            var win = new NetworksSettingsWindow(filt, folder, confirm);
            win.ShowDialog();
            if (win.Result == null)
                throw Script.Exit();

            settings.Update(win.Result);
            Config.SaveSettings(settings);
        }
    }
}
