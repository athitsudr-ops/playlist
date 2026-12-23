using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace EmuLauncher
{
    // Steam's own setting "Guide button focuses Steam": while it is on, the middle button of a controller brings Steam up over everything.
    // It is only read here, from the settings file of the account. Changing it stays with the user, in Steam.
    static class SteamGuide
    {
        // Steam leaves the setting out of the file until somebody touches it, and it is on by then
        public static bool On()
        {
            var file = Steam.Found ? Steam.AccountFile() : null;
            return file != null && IsOn(Steam.ReadText(file)); // no file: nobody has signed in
        }

        internal static bool IsOn(string text)
        {
            int depth = 0;
            string key = null;
            foreach (Match m in Regex.Matches(text, "\"((?:[^\"\\\\]|\\\\.)*)\"|[{}]"))
            {
                if (m.Value == "{") { depth++; key = null; }
                else if (m.Value == "}") { depth--; key = null; }
                else if (key == null) key = m.Groups[1].Value;
                else
                {
                    if (depth == 1 && key.Equals("Controller_CheckGuideButton", StringComparison.OrdinalIgnoreCase)) return m.Groups[1].Value != "0";
                    key = null;
                }
            }
            return true;
        }
    }

    public partial class App
    {
        bool guideAsked, guideOpened, guidePressed;

        // The middle button was pressed: Steam is about to come up as well, so this is the moment to say why, every time.
        void GuidePressed()
        {
            guideAsked = guideOpened = false;
            guidePressed = true;
            win.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(OfferGuide));
        }

        // Recommends to switch the setting off for as long as it is on: when the app opens with a controller, and when its middle button is pressed.
        async void OfferGuide()
        {
            if (Pad.Kind == null || !GuideTime() || (guideAsked && !guideOpened)) return;
            bool back = guideOpened; // from the settings of Steam
            guideAsked = true;
            guideOpened = false;
            bool on;
            try { on = await Task.Run(() => SteamGuide.On()); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            if (back)
            {
                if (on) guideOpened = true; // not yet; look again the next time
                else SetStatus(L.T("Done. The PS or Guide button no longer opens Steam."));
                return;
            }
            if (!on) return;
            if (!GuideTime()) { guideAsked = false; return; } // asks when the window comes back
            var text = L.T("When you press the PS or Guide button, Steam comes up over Playlist. We recommend switching off \"Guide button focuses Steam\".") + "\n\n"
                + L.T("In Steam: Settings > Controller > Show advanced settings.");
            // after the button it is the answer to it; out of the blue a quick press must not open Steam
            bool pressed = guidePressed;
            guidePressed = false;
            string none = null;
            if (!Ask(L.T("Recommended: switch off Steam's guide button"), text, L.T("Switch it off in Steam"), L.T("Later"), ref none, !pressed)) return;
            try
            {
                Process.Start(new ProcessStartInfo(Steam.Exe, "steam://settings/controller") { UseShellExecute = false }).Dispose();
                guideOpened = true;
            }
            catch (Exception ex) { SetStatus(L.F("{0} could not be opened: {1}", "Steam", ex.Message)); }
        }

        // not over a game, a menu or another dialog
        bool GuideTime()
        {
            var focus = Keyboard.FocusedElement;
            return win.IsActive && running == null && capture == null && !(focus is MenuItem || focus is ContextMenu);
        }

        void SetUpGuideOffer()
        {
            Action soon = () => win.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(OfferGuide));
            var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) }; // lets the first page appear in peace
            settle.Tick += (s, e) =>
            {
                settle.Stop();
                Pad.KindChanged += soon;
                win.Activated += (o, a) => soon();
                soon();
            };
            win.Loaded += (s, e) => settle.Start();
        }
    }
}
