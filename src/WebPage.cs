using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace EmuLauncher
{
    // The parts of Microsoft's WebView2 travel inside the program, so it stays a single file.
    static class WebParts
    {
        public static readonly string Folder = Path.Combine(Store.DataDir, "web"); // cookies, sign-ins and cache of the browser in the app

        // Must run before anything that mentions a WebView2 type.
        public static void Register()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var name = new AssemblyName(e.Name).Name;
                return name == "Microsoft.Web.WebView2.Core" || name == "Microsoft.Web.WebView2.Wpf" ? Assembly.Load(Read(name + ".dll")) : null;
            };
        }

        static byte[] Read(string name)
        {
            using (var s = typeof(WebParts).Assembly.GetManifestResourceStream(name))
            using (var m = new MemoryStream())
            {
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        // The one native part has to be a file. An older or damaged copy is replaced.
        public static string Loader()
        {
            var bytes = Read("WebView2Loader.dll");
            var dir = Path.Combine(Folder, "loader");
            var file = Path.Combine(dir, "WebView2Loader.dll");
            Directory.CreateDirectory(dir);
            if (!File.Exists(file) || !File.ReadAllBytes(file).SequenceEqual(bytes)) File.WriteAllBytes(file, bytes);
            return dir;
        }
    }

    // One web page inside the window. All WebView2 types stay in this class.
    sealed class InAppWeb : IDisposable
    {
        static bool prepared;
        readonly WebView2 view = new WebView2();
        CoreWebView2 core;

        public event Action Changed, Died;
        public event Action<bool> Fullscreen, Audible;

        [DllImport("user32.dll")]
        static extern IntPtr GetFocus();
        [DllImport("user32.dll")]
        static extern bool IsChild(IntPtr parent, IntPtr h);

        public FrameworkElement Element { get { return view; } }
        // WPF does not see the focus inside the page, which belongs to a window of another process
        public bool HasFocus { get { var h = GetFocus(); return view.Handle != IntPtr.Zero && h != IntPtr.Zero && (h == view.Handle || IsChild(view.Handle, h)); } }
        public string Url { get { return core == null ? "" : core.Source; } }
        public string Title { get { return core == null ? "" : core.DocumentTitle; } }
        public bool Loading { get; private set; }
        public bool CanGoBack { get { return core != null && core.CanGoBack; } }
        public bool CanGoForward { get { return core != null && core.CanGoForward; } }

        // Throws when the WebView2 runtime is missing. The view must already be in the window.
        public async Task Start(bool thai, bool light)
        {
            if (!prepared) CoreWebView2Environment.SetLoaderDllFolderPath(WebParts.Loader());
            prepared = true;
            view.DefaultBackgroundColor = light ? System.Drawing.Color.White : System.Drawing.Color.FromArgb(18, 18, 18);
            var env = await CoreWebView2Environment.CreateAsync(null, WebParts.Folder, new CoreWebView2EnvironmentOptions { Language = thai ? "th-TH" : "en-US" });
            await view.EnsureCoreWebView2Async(env);
            core = view.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            Light(light);
            core.SourceChanged += (s, e) => Tell();
            core.HistoryChanged += (s, e) => Tell();
            core.DocumentTitleChanged += (s, e) => Tell();
            core.NavigationStarting += (s, e) => { Loading = true; Tell(); };
            core.NavigationCompleted += (s, e) => { Loading = false; Tell(); };
            core.ContainsFullScreenElementChanged += (s, e) => Fullscreen(core.ContainsFullScreenElement);
            core.IsDocumentPlayingAudioChanged += (s, e) => Audible(core.IsDocumentPlayingAudio);
            core.NewWindowRequested += (s, e) =>
            {
                // small windows with a set size are mostly sign-ins, which must stay connected to their page
                if (e.WindowFeatures.HasSize || !e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
                e.Handled = true;
                core.Navigate(e.Uri);
            };
            core.ProcessFailed += (s, e) => { if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) Died(); };
        }

        void Tell() { if (Changed != null) Changed(); }

        public void Light(bool light)
        {
            if (core != null) core.Profile.PreferredColorScheme = light ? CoreWebView2PreferredColorScheme.Light : CoreWebView2PreferredColorScheme.Dark;
        }

        public void Navigate(string url) { core.Navigate(url); }
        public void Back() { if (CanGoBack) core.GoBack(); }
        public void Forward() { if (CanGoForward) core.GoForward(); }
        public void ReloadOrStop() { if (Loading) core.Stop(); else core.Reload(); }
        public void LeaveFullscreen() { Run("document.exitFullscreen()"); }
        public void Pause() { Run("document.querySelectorAll('video,audio').forEach(function(m){m.pause()})"); }
        public void Scroll(int step) { Run("window.scrollBy({top:" + step + "*innerHeight*0.3,behavior:'smooth'})"); }
        public void Press() { Run("var a=document.activeElement;if(a&&a!==document.body)a.click()"); }

        // Moves to the next or previous thing that can be clicked; false when there is none.
        public async Task<bool> Step(int step)
        {
            if (core == null) return false;
            return await core.ExecuteScriptAsync("(function(){var l=[].slice.call(document.querySelectorAll('a[href],button,input:not([type=hidden]),select,textarea,video,[tabindex]:not([tabindex=\"-1\"])')).filter(function(e){var r=e.getBoundingClientRect();return !e.disabled&&r.width>0&&r.height>0&&getComputedStyle(e).visibility!='hidden'});"
                + "var i=l.indexOf(document.activeElement),n;if(i<0){n=l.findIndex(function(e){return e.getBoundingClientRect().top>=0});if(" + step + "<0)n=-1}else n=i+(" + step + ");"
                + "if(n<0||n>=l.length)return false;if(l[n].tagName=='VIDEO')l[n].tabIndex=0;l[n].focus({focusVisible:true});l[n].scrollIntoView({block:'nearest'});return true})()") == "true";
        }

        async void Run(string script)
        {
            if (core == null) return;
            try { await core.ExecuteScriptAsync(script); }
            catch (Exception) { } // the page is just being left
        }

        public Task Forget() { return core.Profile.ClearBrowsingDataAsync(); }

        public void Dispose() { core = null; view.Dispose(); }
    }

    partial class App
    {
        InAppWeb web;
        bool browsing, starting; // a page is open (it stays open while another section is shown); the view is being made
        bool webFull, wasFull; // a video or page asked for the whole screen
        string wanted;

        bool WebShown { get { return view == "web" && browsing; } }
        bool WebHasFocus { get { return WebShown && web != null && web.HasFocus; } }

        void SetUpWebPage()
        {
            var box = Get<TextBox>("WebAddress");
            box.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                var url = Browsers.Address(box.Text);
                if (url == null) Sounds.Play(Sfx.Warn); else OpenInApp(url);
            };
            box.GotKeyboardFocus += (s, e) => win.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(box.SelectAll));
            box.LostKeyboardFocus += (s, e) => ShowWebState();
            Click("WebBack", () => web.Back());
            Click("WebForward", () => web.Forward());
            Click("WebReload", () => web.ReloadOrStop());
            Click("WebHome", CloseWeb);
            Click("WebOutside", () => { web.Pause(); OpenPage(web.Url); });
            Click("WebStar", () =>
            {
                var url = web.Url;
                if (data.Links.RemoveAll(l => l.Url == url) == 0)
                {
                    var link = new WebLink { Url = url };
                    var title = web.Title.Trim();
                    link.Name = title.Length == 0 ? link.Host : title.Length > 40 ? title.Substring(0, 40).Trim() + "…" : title;
                    data.Links.Add(link);
                }
                Save();
                ShowWebState();
            });
            Click("ClearWeb", ClearWeb);
            Get<Grid>("Root").LayoutUpdated += (s, e) => PlaceWeb();
            win.Closed += (s, e) => DropWeb();
        }

        // Shows an address inside the window. Without the WebView2 runtime it goes to the Windows default browser instead.
        async void OpenInApp(string url)
        {
            wanted = url;
            browsing = true;
            if (view == "web") ShowView();
            if (starting) return; // opens the latest one when ready
            if (web == null)
            {
                starting = true;
                string problem = null;
                var made = new InAppWeb();
                try
                {
                    Get<Border>("WebHost").Child = made.Element;
                    await made.Start(L.Thai, Theme.Light);
                }
                catch (Exception ex) { problem = ex.Message; }
                starting = false;
                if (problem != null)
                {
                    Get<Border>("WebHost").Child = null;
                    made.Dispose();
                    CloseWeb();
                    if (OpenPage(wanted)) SetStatus(L.F("The browser inside the app could not start, so the page was opened outside. {0}", problem));
                    return;
                }
                web = made;
                web.Changed += ShowWebState;
                web.Fullscreen += on => win.Dispatcher.BeginInvoke(new Action(() => WebFullscreen(on)));
                web.Audible += on => Sounds.Hush = on;
                web.Died += () => win.Dispatcher.BeginInvoke(new Action(() => { DropWeb(); CloseWeb(); SetStatus(L.T("The page stopped working and was closed. Open it again to continue.")); }));
            }
            try { web.Navigate(wanted); }
            catch (Exception ex) { SetStatus(L.F("{0} could not be opened: {1}", wanted, ex.Message)); return; }
            ShowWebState();
            if (WebShown) web.Element.Focus();
        }

        // Back to the shortcuts. The page is emptied, so nothing goes on playing unseen.
        void CloseWeb()
        {
            browsing = false;
            if (web != null) web.Navigate("about:blank");
            if (view != "web") return;
            ShowView();
            FocusSoon();
        }

        void DropWeb()
        {
            if (web == null) return;
            var old = web;
            web = null;
            Sounds.Hush = false;
            if (webFull) WebFullscreen(false);
            Get<Border>("WebHost").Child = null;
            old.Dispose();
        }

        void ShowWebState()
        {
            if (web == null) return;
            var box = Get<TextBox>("WebAddress");
            var url = web.Url == "about:blank" ? "" : web.Url;
            if (!box.IsKeyboardFocused) box.Text = url.Length == 0 ? wanted : url;
            Get<Button>("WebBack").IsEnabled = web.CanGoBack;
            Get<Button>("WebForward").IsEnabled = web.CanGoForward;
            var reload = Get<Button>("WebReload");
            Name(reload, L.T(web.Loading ? "Stop" : "Reload"));
            reload.Content = new LineIcon { Kind = web.Loading ? "close" : "reload", Width = 16, Height = 16 };
            bool kept = data.Links.Any(l => l.Url == url);
            var star = Get<Button>("WebStar");
            Name(star, L.T(kept ? "Remove from the shortcuts" : "Add to the shortcuts"));
            star.IsEnabled = url.Length > 0;
            star.Content = new LineIcon { Kind = kept ? "starred" : "star", Width = 17, Height = 17 };
        }

        static void Name(Button b, string name)
        {
            b.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(b, name);
        }

        void WebFullscreen(bool on)
        {
            if (on == webFull) return;
            webFull = on;
            if (on) { wasFull = full; if (!full) EnterFull(); }
            else if (!wasFull && full) LeaveFull(true);
            PlaceWeb();
        }

        // A web page is a window of its own that always lies on top, so it sits beside the glass panels, never under them:
        // over its place on the page, or over everything for a fullscreen video. A message at the bottom gets room.
        void PlaceWeb()
        {
            var host = Get<Border>("WebHost");
            if (host.Visibility != Visibility.Visible) return;
            var m = new Thickness();
            if (!webFull)
            {
                var root = Get<Grid>("Root");
                var spot = Get<FrameworkElement>("WebSpot");
                var toast = Get<FrameworkElement>("Toast");
                if (!spot.IsVisible || spot.ActualWidth == 0) return;
                var p = spot.TranslatePoint(new Point(), root);
                m = new Thickness(Math.Round(p.X), Math.Round(p.Y), Math.Round(root.ActualWidth - p.X - spot.ActualWidth), Math.Round(root.ActualHeight - p.Y - spot.ActualHeight));
                if (toast.IsVisible) m.Bottom = Math.Max(m.Bottom, Math.Ceiling(toast.ActualHeight) + 34);
            }
            if (host.Margin != m) host.Margin = m;
        }

        // The page has the keyboard. Only the fullscreen key and Ctrl+L stay with the app; everything else belongs to the page.
        void WebKey(KeyEventArgs e, Key key)
        {
            var held = Keyboard.Modifiers;
            if (key == Key.L && held == ModifierKeys.Control) { e.Handled = true; Get<TextBox>("WebAddress").Focus(); return; }
            var slot = binds.Find(Device.Key, Binds.Gesture(key, held));
            if (slot == null || slot.Row.Id != "fullscreen") return;
            e.Handled = true;
            if (e.IsRepeat) return;
            if (webFull) web.LeaveFullscreen(); else Do("fullscreen", Device.Key);
        }

        // A controller on a web page: up and down scroll, left and right go from link to link. False: the app handles it as usual.
        bool WebPad(string id)
        {
            switch (id)
            {
                case "up": web.Scroll(-1); return true;
                case "down": web.Scroll(1); return true;
                case "left": StepLink(-1); return true;
                case "right": StepLink(1); return true;
                case "confirm": web.Press(); return true;
                case "back":
                    Sounds.Play(Sfx.Back);
                    if (webFull) web.LeaveFullscreen(); else if (web.CanGoBack) web.Back(); else CloseWeb();
                    return true;
                case "fullscreen": if (!webFull) return false; web.LeaveFullscreen(); return true;
            }
            return false;
        }

        async void StepLink(int step)
        {
            bool moved = false;
            try { moved = await web.Step(step); }
            catch (Exception) { } // the page is just being left
            if (!moved && step < 0 && WebHasFocus && !webFull) FocusSection();
        }

        async void ClearWeb()
        {
            if (!Ask(L.T("Clear browsing data?"), L.T("Cookies, sign-ins, history and saved files of the browser inside this app are deleted. Your other browsers and the shortcuts stay as they are."), L.T("Clear"), L.T("Cancel"))) return;
            try
            {
                if (web != null) await web.Forget();
                else if (Directory.Exists(WebParts.Folder)) await Task.Run(() => Directory.Delete(WebParts.Folder, true));
                SetStatus(L.T("The browsing data was cleared."));
            }
            catch (Exception ex) { SetStatus(L.F("The browsing data could not be cleared: {0}", ex.Message)); }
        }
    }
}
