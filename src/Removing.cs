using System;
using System.Threading.Tasks;

namespace EmuLauncher
{
    // Uninstalling Steam games from here, shown the same way as installing. The work is done by SteamRemove.
    public partial class App
    {
        Game removing;
        SteamRemove.Progress removal;
        bool finishedGone; // the finished one was removed, not installed

        async void RemoveSteam(Game g)
        {
            if (running != null || g.Installing || g.NotInstalled) return;
            if (removing != null) { SetStatus(L.F("{0} is still being removed. Try again in a moment.", removing.Title)); return; }
            if (entering != null) { SetStatus(L.F("Steam is still getting ready to install {0}. Try again in a moment.", entering.Title)); return; }
            Sounds.Play(Sfx.Click);
            var id = SteamId(g);
            SteamRemove.Plan plan = null;
            bool busy = false;
            try { await Task.Run(() => { plan = SteamRemove.Look(id); busy = SteamInstall.InUse(); }); }
            catch (Exception) { plan = null; } // then Steam's own window does it
            if (plan == null) { AskSteamRemove(g); return; }
            if (busy) { Sounds.Play(Sfx.Warn); SetStatus(L.T(SteamBusy)); return; }
            var text = L.F("This frees {0}. Only the files that Steam installed are deleted.", SizeText(plan.Size))
                + (plan.Others > 0 ? "\n" + L.F("{0} other files, such as saves or mods, stay in {1}", plan.Others.ToString("N0"), plan.Folder) : "")
                + "\n" + L.T("Steam closes for this and opens again afterwards, without its window.");
            if (!AskCarefully(L.F("Uninstall {0}?", g.Title), text, L.T("Uninstall"), L.T("Cancel"))) return;
            if (removing != null || entering != null || running != null) return;

            removing = g;
            removal = new SteamRemove.Progress();
            finished = null;
            g.Removing = true;
            g.InstallText = L.T("Preparing");
            g.InstallPercent = -1;
            Moved(g);
            SetStatus(L.F("{0} is being removed in the background.", g.Title));
            var answer = SteamRemove.Answer.Changed;
            string wrong = null;
            try
            {
                var now = removal;
                var work = Task.Run(() => SteamRemove.Run(id, plan, now));
                while (await Task.WhenAny(work, Task.Delay(400)) != work) ShowRemoval();
                answer = await work;
            }
            catch (Exception ex) { wrong = L.F("The game could not be removed: {0}", ex.Message); }
            removing = null;
            g.Removing = false;
            g.InstallText = null;
            if (wrong == null && answer == SteamRemove.Answer.Done)
            {
                g.NotInstalled = true;
                finished = g;
                finishedGone = true;
                SetStatus(L.F("{0} was uninstalled. {1} is free again.", g.Title, SizeText(plan.Size)));
                Sounds.Play(Sfx.Success);
            }
            else
            {
                Sounds.Play(Sfx.Warn);
                SetStatus(wrong ?? (answer == SteamRemove.Answer.Busy ? L.T(SteamBusy)
                    : answer == SteamRemove.Answer.Partly ? L.F("Some files of {0} could not be deleted, maybe because they are in use. Close the game, then uninstall it again.", g.Title)
                    : L.T("Steam has just changed something about this game, so nothing was deleted. Try again.")));
            }
            Moved(g);
            SyncSteam();
        }

        const string SteamBusy = "Steam has to close to remove a game, but a game is running or being downloaded. Try again later.";

        void ShowRemoval()
        {
            var g = removing;
            if (g == null) return;
            g.InstallPercent = !removal.Deleting ? -1 : removal.All > 0 ? Math.Min(100, removal.Got * 100 / removal.All) : 100;
            var text = removal.Deleting ? L.F("Uninstalling {0}%", (int)g.InstallPercent) : L.T("Preparing");
            if (text == g.InstallText) { ShowInstallBar(); return; }
            g.InstallText = text;
            Moved(g);
        }

        // the way out: Steam's own window, which asks again
        async void AskSteamRemove(Game g)
        {
            if (!Ask(L.F("Uninstall {0} in Steam's window?", g.Title), L.T("It is not certain which files belong to this game, so only Steam itself should remove it."), L.T("Open Steam"), L.T("Cancel"))) return;
            var id = SteamId(g);
            if (!OpenSteam("steam://uninstall/" + id)) return;
            for (int n = 0; n < 200; n++) // ten minutes
            {
                await Task.Delay(3000);
                try { if (await Task.Run(() => SteamInstall.Listed(id)) != null) continue; }
                catch (Exception) { continue; }
                SyncSteam();
                return;
            }
        }
    }
}