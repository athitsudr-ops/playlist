using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace EmuLauncher
{
    // The shared clock and pointer behind all liquid effects. It only runs while the window is active, so the
    // launcher uses no graphics power behind a game.
    public static class Motion
    {
        public static bool Enabled = true;
        public static double Time;
        public static Point Light;         // pointer position in the window, smoothed
        public static double Glow;         // 0 when the pointer is away
        public static Point RippleAt;
        public static double RippleAge = 9;
        public static event Action<double> Tick; // seconds since the last frame
        public static event Action<double> Scene; // the same for the backdrop and the glass, which cost the most: every second frame in performance mode

        // performance mode: a lighter backdrop and glass at 30 fps, without ripples, pointer light and bouncing
        static bool lite, skip;
        static double owed;
        public static event Action LiteChanged;
        public static bool Lite
        {
            get { return lite; }
            set
            {
                if (lite == value) return;
                lite = value;
                if (lite) { Glow = 0; RippleAge = 9; }
                if (LiteChanged != null) LiteChanged();
            }
        }

        public static bool Still; // the page is out of sight: its glass rests

        static Window window;
        static Point pointer;
        static bool pointerInside, running;
        public static bool Running { get { return running; } }
        const double Beat = 1.0 / 60;      // seconds per frame
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static double last;
        static int queued;
        static volatile object beating;    // identifies the running beat thread
        static TimeSpan drawn;             // the frame that was prepared last

        public static void Attach(Window win)
        {
            window = win;
            win.PreviewMouseMove += (s, e) => { pointer = e.GetPosition(win); if (!pointerInside && Glow < 0.02) Light = pointer; pointerInside = true; };
            win.MouseLeave += (s, e) => pointerInside = false;
            win.PreviewMouseDown += (s, e) => { if (Enabled && !lite) { RippleAt = e.GetPosition(win); RippleAge = 0; } };
            win.Activated += (s, e) => Update();
            win.Deactivated += (s, e) => Update();
            win.StateChanged += (s, e) => Update();
            LiteChanged += () => { if (running) { Stop(); Start(); } };
            foreach (var type in new[] { typeof(ButtonBase), typeof(ListBoxItem) })
            {
                EventManager.RegisterClassHandler(type, Mouse.MouseEnterEvent, new MouseEventHandler((s, e) => Lift((FrameworkElement)s, true)));
                EventManager.RegisterClassHandler(type, Mouse.MouseLeaveEvent, new MouseEventHandler((s, e) => Lift((FrameworkElement)s, false)));
                EventManager.RegisterClassHandler(type, UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, e) =>
                    Scale((FrameworkElement)s, IsCard(s) ? 0.975 : 0.93, 110, new QuadraticEase())), true);
                EventManager.RegisterClassHandler(type, UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
                    Scale((FrameworkElement)s, IsCard(s) ? 1.025 : 1, 650, new ElasticEase { Oscillations = 2, Springiness = 5 })), true);
            }
        }

        [DllImport("winmm.dll")]
        static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")]
        static extern uint timeEndPeriod(uint ms);

        public static void Update()
        {
            bool run = Enabled && window.IsActive && window.WindowState != WindowState.Minimized;
            if (run == running) return;
            running = run;
            if (run)
            {
                last = clock.Elapsed.TotalSeconds;
                Start();
            }
            else
            {
                Stop();
                Glow = 0;
                RippleAge = 9;
                owed = 0;
                if (Tick != null) Tick(10); // let everything settle at its resting place
                if (Scene != null) Scene(10);
            }
        }

        // Every frame that the screen can show; performance mode keeps to a steady 60 beats, of which it draws half.
        static void Start()
        {
            if (!lite) { CompositionTarget.Rendering += OnRendering; return; }
            var me = beating = new object();
            var dispatcher = window.Dispatcher;
            new Thread(() => KeepBeat(me, dispatcher)) { IsBackground = true, Name = "60 fps" }.Start();
        }

        static void Stop()
        {
            beating = null;
            CompositionTarget.Rendering -= OnRendering;
        }

        static void OnRendering(object sender, EventArgs e)
        {
            var time = ((RenderingEventArgs)e).RenderingTime;
            if (time == drawn) return; // it may come more than once for the same frame
            drawn = time;
            OnFrame();
        }

        // WPF's own Rendering event comes unevenly once frames are skipped (12 to 40 ms apart on a 174 Hz screen),
        // so a small thread keeps an exact beat and asks the window for one frame each time.
        static void KeepBeat(object me, Dispatcher dispatcher)
        {
            timeBeginPeriod(1);
            double next = clock.Elapsed.TotalSeconds;
            while (beating == me)
            {
                double left = next - clock.Elapsed.TotalSeconds;
                if (left > 0.0015) { Thread.Sleep(1); continue; }
                while (clock.Elapsed.TotalSeconds < next) Thread.SpinWait(50);
                next = Math.Max(next + Beat, clock.Elapsed.TotalSeconds); // after a hold-up, carry on instead of catching up
                if (Interlocked.Exchange(ref queued, 1) == 0) dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(OnFrame));
            }
            timeEndPeriod(1);
        }

        static void OnFrame()
        {
            queued = 0;
            if (!running) return;
            double now = clock.Elapsed.TotalSeconds, dt = now - last;
            last = now;
            dt = Math.Min(Math.Max(dt, 0), 0.05);
            Time += dt;
            RippleAge += dt;
            double follow = 1 - Math.Exp(-dt * 9);
            Light += (pointer - Light) * follow;
            Glow += ((pointerInside && !lite ? 1 : 0) - Glow) * follow;
            if (Tick != null) Tick(dt);
            owed += dt;
            skip = lite && !skip;
            if (skip) return;
            if (Scene != null) Scene(owed);
            owed = 0;
        }

        // ---------- one-shot animations ----------

        static bool IsCard(object o)
        {
            var e = o as FrameworkElement;
            return e != null && e.DataContext is Game && e.ActualHeight > 120;
        }

        static TransformGroup Parts(FrameworkElement e)
        {
            var g = e.RenderTransform as TransformGroup;
            if (g == null || g.IsFrozen || g.Children.Count != 2)
            {
                g = new TransformGroup();
                g.Children.Add(new ScaleTransform());
                g.Children.Add(new TranslateTransform());
                e.RenderTransform = g;
                e.RenderTransformOrigin = new Point(0.5, 0.5);
            }
            return g;
        }

        static void Scale(FrameworkElement e, double to, double ms, IEasingFunction ease)
        {
            if (!Enabled) return;
            if (lite && (to != 1 || !(e.RenderTransform is TransformGroup))) return; // only lets go of what was already pressed or raised
            var a =new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
            var s = Parts(e).Children[0];
            s.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        static void Lift(FrameworkElement e, bool up)
        {
            if (IsCard(e)) Scale(e, up ? 1.025 : 1, 420, new BackEase { Amplitude = up ? 0.9 : 0.3, EasingMode = EasingMode.EaseOut });
            else if (!up && e.RenderTransform is TransformGroup) Scale(e, 1, 260, new QuadraticEase());
        }

        // Fades in while rising into place; pop also swells slightly, like a drop forming.
        public static void Enter(FrameworkElement e, double delayMs = 0, double rise = 22, bool pop = false)
        {
            if (!Enabled || (!running && window.IsLoaded)) return;
            var begin = TimeSpan.FromMilliseconds(delayMs);
            var soft = new QuinticEase { EasingMode = EasingMode.EaseOut };
            var parts = Parts(e);
            e.BeginAnimation(UIElement.OpacityProperty, Track(0, 1, begin, 320, soft));
            parts.Children[1].BeginAnimation(TranslateTransform.YProperty, Track(rise, 0, begin, 620, soft));
            if (!pop || lite) return;
            var spring = new ElasticEase { Oscillations = 1, Springiness = 5 };
            parts.Children[0].BeginAnimation(ScaleTransform.ScaleXProperty, Track(0.82, 1, begin, 760, spring));
            parts.Children[0].BeginAnimation(ScaleTransform.ScaleYProperty, Track(0.7, 1, begin, 620, spring));
        }

        // Holds the start value during the delay, so nothing flashes before its turn.
        static DoubleAnimationUsingKeyFrames Track(double from, double to, TimeSpan begin, double ms, IEasingFunction ease)
        {
            var a = new DoubleAnimationUsingKeyFrames();
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(begin)));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(begin + TimeSpan.FromMilliseconds(ms)), ease));
            return a;
        }
    }

    // The selection highlight. Its edges are separate springs and the leading one is quicker, so it stretches
    // towards the new choice and then pulls itself together like a droplet.
    public class LiquidMarker : FrameworkElement
    {
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(LiquidMarker),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Fill { get { return (Brush)GetValue(FillProperty); } set { SetValue(FillProperty, value); } }
        public double Radius { get; set; }

        readonly double[] at = new double[4], speed = new double[4], goal = new double[4]; // left, top, right, bottom
        bool placed;
        Rect? limit;

        // The visible part of a scrolling list while the choice lies partly or fully outside it; otherwise null
        public Rect? Limit { set { if (limit != value) { limit = value; InvalidateVisual(); } } }

        public LiquidMarker()
        {
            IsHitTestVisible = false;
            Radius = 9;
            Motion.Tick += Step;
        }

        public void MoveTo(Rect r, bool animate)
        {
            goal[0] = r.Left; goal[1] = r.Top; goal[2] = r.Right; goal[3] = r.Bottom;
            if (animate && placed && Motion.Running) return; // the springs take it from here
            placed = true;
            Settle();
        }

        void Settle()
        {
            for (int i = 0; i < 4; i++) { at[i] = goal[i]; speed[i] = 0; }
            InvalidateVisual();
        }

        void Step(double dt)
        {
            if (!placed) return;
            double rest = 0;
            for (int i = 0; i < 4; i++) rest += Math.Abs(goal[i] - at[i]) + Math.Abs(speed[i]) * 0.02;
            if (rest == 0) return;
            if (rest < 0.3 || dt > 1) { Settle(); return; }
            const int parts = 4; // small steps keep the springs stable at low frame rates
            for (int n = 0; n < parts; n++)
                for (int i = 0; i < 4; i++)
                {
                    double gap = goal[i] - at[i];
                    bool leading = i < 2 ? gap < 0 : gap > 0;
                    double k = leading ? 420 : 190, damping = leading ? 29 : 21;
                    speed[i] += (gap * k - speed[i] * damping) * dt / parts;
                    at[i] += speed[i] * dt / parts;
                }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (!placed) return;
            double w = Math.Max(4, at[2] - at[0]), h = Math.Max(4, at[3] - at[1]);
            // a stretched drop gets thinner across its direction of travel
            double thinX = Math.Min(w * 0.12, Math.Max(0, h - (goal[3] - goal[1])) * 0.09), thinY = Math.Min(h * 0.2, Math.Max(0, w - (goal[2] - goal[0])) * 0.06);
            var r = new Rect(at[0] + thinX, at[1] + thinY, w - 2 * thinX, h - 2 * thinY);
            if (limit != null) dc.PushClip(new RectangleGeometry(limit.Value));
            dc.DrawRoundedRectangle(Fill, null, r, Radius + thinX, Radius + thinX);
            if (limit != null) dc.Pop();
        }
    }
}
