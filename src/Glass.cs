using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Microsoft.Win32;

namespace EmuLauncher
{
    // A glass panel. On a normal graphics card a pixel shader bends and blurs the live backdrop behind it. Without one,
    // the backdrop is rendered once to a small blurred bitmap and each panel paints the part that lies underneath.
    public class Glass : Decorator
    {
        static FrameworkElement backdrop;
        static ImageSource blurred;
        static Brush live;
        static event Action Changed;

        public double Radius { get; set; }
        public Thickness Padding { get; set; }
        public double Tint { get; set; }

        Point drawnAt;
        readonly Pane pane = new Pane();

        public static bool Live { get { return live != null; } }

        public Glass()
        {
            Radius = 24;
            Tint = 1;
            AddVisualChild(pane);
            Changed += Redraw;
            Motion.Scene += dt => { if (live != null && !Motion.Still && IsVisible) pane.Update(this, Position()); };
            Motion.LiteChanged += pane.Pick;
            LayoutUpdated += (s, e) =>
            {
                if (!IsVisible) return;
                if (live != null) pane.Update(this, Position());
                else if (blurred != null && Position() != drawnAt) InvalidateVisual();
            };
        }

        void Redraw()
        {
            if (live != null) { pane.Use(live); pane.Update(this, Position()); }
            InvalidateVisual();
        }

        public static void Snapshot(FrameworkElement source)
        {
            backdrop = source;
            double w = source.ActualWidth, h = source.ActualHeight;
            if (w < 8 || h < 8 || live != null) return; // the shader reads the backdrop by itself
            if ((RenderCapability.Tier >> 16) >= 2 && RenderCapability.IsPixelShaderVersionSupported(3, 0))
            {
                // not a BitmapCacheBrush: once a game has changed the mode of the screen, WPF compiles that one anew in every frame
                live = new VisualBrush(source) { Stretch = Stretch.Fill };
                if (Changed != null) Changed();
                return;
            }
            const double scale = 8;
            int pw = (int)Math.Ceiling(w / scale), ph = (int)Math.Ceiling(h / scale);
            var sharp = new RenderTargetBitmap(pw, ph, 96 / scale, 96 / scale, PixelFormats.Pbgra32);
            sharp.Render(source);

            var full = new Rect(0, 0, w, h);
            var under = new DrawingVisual();
            using (var dc = under.RenderOpen()) dc.DrawImage(sharp, full);
            var soft = new DrawingVisual { Effect = new BlurEffect { Radius = 44, KernelType = KernelType.Gaussian } };
            using (var dc = soft.RenderOpen()) dc.DrawImage(sharp, full);
            var result = new RenderTargetBitmap(pw, ph, 96 / scale, 96 / scale, PixelFormats.Pbgra32);
            result.Render(under); // keeps the edges opaque where the blur fades out
            result.Render(soft);
            result.Freeze();
            blurred = result;
            if (Changed != null) Changed();
        }

        Point Position()
        {
            var root = backdrop == null ? null : backdrop.Parent as Visual;
            return root != null && root.IsAncestorOf(this) ? TransformToAncestor(root).Transform(new Point()) : new Point();
        }

        // the pane sits behind the content, so text on the glass stays sharp
        protected override int VisualChildrenCount { get { return Child == null ? 1 : 2; } }
        protected override Visual GetVisualChild(int index) { return index == 0 ? (Visual)pane : Child; }

        protected override Size MeasureOverride(Size available)
        {
            pane.Measure(available);
            double x = Padding.Left + Padding.Right, y = Padding.Top + Padding.Bottom;
            if (Child == null) return new Size(x, y);
            Child.Measure(new Size(Math.Max(0, available.Width - x), Math.Max(0, available.Height - y)));
            return new Size(Child.DesiredSize.Width + x, Child.DesiredSize.Height + y);
        }

        protected override Size ArrangeOverride(Size final)
        {
            pane.Arrange(new Rect(final));
            if (Child != null)
                Child.Arrange(new Rect(Padding.Left, Padding.Top,
                    Math.Max(0, final.Width - Padding.Left - Padding.Right), Math.Max(0, final.Height - Padding.Top - Padding.Bottom)));
            return final;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var area = new Rect(RenderSize);
            if (live != null || area.Width < 2 || area.Height < 2) return;
            if (blurred != null)
            {
                drawnAt = Position();
                dc.DrawRoundedRectangle(new ImageBrush(blurred)
                {
                    ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(drawnAt, RenderSize), Stretch = Stretch.Fill
                }, null, area, Radius, Radius);
            }
            var shade = new SolidColorBrush(Theme.Light ? Color.FromArgb(184, 222, 222, 222) : Color.FromArgb(184, 24, 24, 24));
            dc.DrawRoundedRectangle(shade, null, area, Radius, Radius);
            var line = new Rect(0.5, 0.5, area.Width - 1, area.Height - 1);
            dc.DrawRoundedRectangle(null, new Pen((Brush)FindResource("Line"), 1), line, Radius, Radius);
        }

        class Pane : FrameworkElement
        {
            LiquidEffect effect;

            public Pane() { IsHitTestVisible = false; }

            public void Use(Brush back)
            {
                if (effect == null) Effect = effect = new LiquidEffect { Back = back };
                InvalidateVisual();
            }

            public void Pick() { if (effect != null) effect.Pick(); }

            public void Update(Glass g, Point at)
            {
                if (effect == null || backdrop == null) return;
                effect.Panel = new Point4D(at.X, at.Y, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight));
                effect.Scene = new Point4D(Math.Max(1, backdrop.ActualWidth), Math.Max(1, backdrop.ActualHeight), g.Radius, Motion.Time);
                effect.Tone = Theme.Light ? new Point4D(0.87, 0.74, 0, 1) : new Point4D(0.055, 0.74, 0.03, 0);
                effect.Light = new Point4D(Motion.Light.X - at.X, Motion.Light.Y - at.Y, Motion.Glow, g.Tint);
                double fade = Math.Max(0, 1 - Motion.RippleAge / 1.1);
                effect.Ripple = new Point4D(Motion.RippleAt.X - at.X, Motion.RippleAt.Y - at.Y, Motion.RippleAge * 620, fade * fade);
            }

            protected override void OnRender(DrawingContext dc)
            {
                if (effect != null) dc.DrawRectangle(Brushes.Black, null, new Rect(RenderSize));
            }
        }
    }

    class LiquidEffect : ShaderEffect
    {
        static readonly PixelShader Shader = Load("LiquidGlass.ps"), Light8 = Load("LiquidGlassLite.ps");

        internal static PixelShader Load(string name)
        {
            var shader = new PixelShader();
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) shader.SetStreamSource(s);
            return shader;
        }

        public static readonly DependencyProperty BackProperty = RegisterPixelShaderSamplerProperty("Back", typeof(LiquidEffect), 1, SamplingMode.Bilinear);
        public static readonly DependencyProperty PanelProperty = Constant("Panel", 0);
        public static readonly DependencyProperty SceneProperty = Constant("Scene", 1);
        public static readonly DependencyProperty LightProperty = Constant("Light", 2);
        public static readonly DependencyProperty RippleProperty = Constant("Ripple", 3);
        public static readonly DependencyProperty ToneProperty = Constant("Tone", 4);

        static DependencyProperty Constant(string name, int register)
        {
            return DependencyProperty.Register(name, typeof(Point4D), typeof(LiquidEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(register)));
        }

        public Brush Back { get { return (Brush)GetValue(BackProperty); } set { SetValue(BackProperty, value); } }
        public Point4D Panel { get { return (Point4D)GetValue(PanelProperty); } set { SetValue(PanelProperty, value); } }
        public Point4D Scene { get { return (Point4D)GetValue(SceneProperty); } set { SetValue(SceneProperty, value); } }
        public Point4D Light { get { return (Point4D)GetValue(LightProperty); } set { SetValue(LightProperty, value); } }
        public Point4D Ripple { get { return (Point4D)GetValue(RippleProperty); } set { SetValue(RippleProperty, value); } }

        public Point4D Tone { get { return (Point4D)GetValue(ToneProperty); } set { SetValue(ToneProperty, value); } }

        public void Pick() { PixelShader = Motion.Lite ? Light8 : Shader; }

        public LiquidEffect()
        {
            Pick();
            foreach (var p in new[] { BackProperty, PanelProperty, SceneProperty, LightProperty, RippleProperty, ToneProperty }) UpdateShaderValue(p);
        }
    }

    // The silver folds behind everything. Without a capable graphics card it stays a plain ground.
    public class LiquidBackdrop : FrameworkElement
    {
        const int Columns = 8, Rows = 4;

        readonly BackdropEffect effect = new BackdropEffect();
        // the surface as a loose net of springs: the pointer drags the nearest points, they pull their neighbours and swing back
        readonly Vector[] at = new Vector[Columns * Rows], speed = new Vector[Columns * Rows], pull = new Vector[Columns * Rows];
        readonly FrameworkElement[] text = new FrameworkElement[2];
        readonly Point4D[] quiet = { new Point4D(-9000, 0, 1, 1), new Point4D(-9000, 0, 1, 1) };
        Point before;
        double phase, stir;
        bool changed; // the mode of the screen, since the start
        static event Action Spoiled;

        // a game has been in front: it may have changed the screen in ways that Windows does not report
        public static void PlayedOver() { if (Spoiled != null) Spoiled(); }

        // The highlights fade behind these elements so that their text stays easy to read.
        public double HeroHalf = 230; // half the width the big title takes up

        public void KeepCalmBehind(FrameworkElement first, FrameworkElement second) { text[0] = first; text[1] = second; }

        public LiquidBackdrop()
        {
            Effect = effect;
            Motion.LiteChanged += () =>
            {
                effect.Pick();
                Array.Clear(at, 0, at.Length);
                Array.Clear(speed, 0, speed.Length);
                stir = 0;
                Halve();
                Update();
            };
            Motion.Scene += dt =>
            {
                if (dt < 1 && Motion.Lite) phase += dt * 0.55;
                else if (dt < 1) Sway(dt); // the long step sent when the window loses focus just freezes the surface
                for (int i = 0; i < 2; i++) FollowText(i, dt);
                Update();
            };
            SizeChanged += (s, e) => Update();
            Action spoil = () => { changed = true; Halve(); };
            Spoiled += spoil;
            EventHandler mode = (s, e) => Dispatcher.BeginInvoke(spoil);
            SystemEvents.DisplaySettingsChanged += mode;
            Dispatcher.ShutdownStarted += (s, e) => SystemEvents.DisplaySettingsChanged -= mode;
        }

        // In performance mode it is drawn at half the size and enlarged. The cache has to sit around the effect, or it would only
        // hold what goes into it. After a game has changed the mode of the screen a cache costs far more than it saves (see Glass).
        void Halve()
        {
            var around = Parent as UIElement;
            if (around != null) around.CacheMode = Motion.Lite && !changed ? new BitmapCache(0.5) : null;
        }
        public void Update()
        {
            effect.Scene = new Point4D(Math.Max(1, ActualWidth), Math.Max(1, ActualHeight), phase, Theme.Light ? 1 : 0);
            effect.Light = new Point4D(Motion.Light.X, Motion.Light.Y, Motion.Glow, 0);
            effect.Quiet = quiet[0];
            effect.Quiet2 = quiet[1];
            for (int i = 0; i < at.Length; i += 2) effect.SetFlow(i / 2, new Point4D(at[i].X, at[i].Y, at[i + 1].X, at[i + 1].Y));
        }

        // lengths are in window heights
        void Sway(double dt)
        {
            double h = Math.Max(1, ActualHeight), w = ActualWidth / h;
            var pointer = new Point(Motion.Light.X / h, Motion.Light.Y / h);
            var move = (pointer - before) * Motion.Glow;
            before = pointer;
            if (move.Length > 0.08) move *= 0.08 / move.Length;
            stir += (Math.Min(1, move.Length / Math.Max(dt, 0.001) * 0.8) - stir) * (1 - Math.Exp(-dt * 2.5));
            phase += dt * (0.55 + 2.2 * stir); // the folds also travel faster while the pointer moves

            for (int i = 0; i < at.Length; i++)
            {
                int x = i % Columns, y = i / Columns, n = 0;
                var near = new Vector();
                if (x > 0) { near += at[i - 1]; n++; }
                if (x < Columns - 1) { near += at[i + 1]; n++; }
                if (y > 0) { near += at[i - Columns]; n++; }
                if (y < Rows - 1) { near += at[i + Columns]; n++; }
                pull[i] = (near / n - at[i]) * 9 - at[i] * 5 - speed[i] * 1.5;
            }
            for (int i = 0; i < at.Length; i++)
            {
                var gap = new Point(w * (i % Columns) / (Columns - 1), (double)(i / Columns) / (Rows - 1)) - pointer;
                speed[i] += pull[i] * dt + move * (3.4 * Math.Exp(-gap.LengthSquared * 9));
                at[i] += speed[i] * dt;
                if (at[i].Length > 0.32) at[i] *= 0.32 / at[i].Length;
            }
        }

        void FollowText(int i, double dt)
        {
            var root = Window.GetWindow(this);
            var e = text[i];
            var goal = new Point4D(quiet[i].X, quiet[i].Y, -400, -400); // shrinks away when there is nothing to protect
            if (e != null && root != null && e.IsVisible && root.IsAncestorOf(e))
            {
                double w = e.ActualWidth / 2, h = e.ActualHeight / 2;
                var c = e.TransformToAncestor(root).Transform(new Point(w, h));
                if (i == 0 && w > HeroHalf && e.Name == "HeroText") { c.X -= w - HeroHalf; w = HeroHalf; } // its text sits at the left of a wide box
                goal = new Point4D(c.X, c.Y, w, h);
                if (quiet[i].X < -5000 || quiet[i].Z < -300) quiet[i] = new Point4D(c.X, c.Y, -300, -300);
            }
            double k = 1 - Math.Exp(-dt * 5);
            var q = quiet[i];
            quiet[i] = new Point4D(q.X + (goal.X - q.X) * k, q.Y + (goal.Y - q.Y) * k, q.Z + (goal.Z - q.Z) * k, q.W + (goal.W - q.W) * k);
        }

        protected override void OnRender(DrawingContext dc) { dc.DrawRectangle((Brush)FindResource("Bg"), null, new Rect(RenderSize)); }
    }

    class BackdropEffect : ShaderEffect
    {
        static readonly PixelShader Shader = LiquidEffect.Load("LiquidBackdrop.ps"), Simple = LiquidEffect.Load("LiquidBackdropLite.ps");
        public static readonly DependencyProperty SceneProperty = Constant("Scene", 0), LightProperty = Constant("Light", 1),
            QuietProperty = Constant("Quiet", 2), Quiet2Property = Constant("Quiet2", 3);
        static readonly DependencyProperty[] Flow = MakeFlow();

        static DependencyProperty[] MakeFlow()
        {
            var list = new DependencyProperty[16];
            for (int i = 0; i < list.Length; i++) list[i] = Constant("Flow" + i, 4 + i);
            return list;
        }

        static DependencyProperty Constant(string name, int register)
        {
            return DependencyProperty.Register(name, typeof(Point4D), typeof(BackdropEffect), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(register)));
        }

        public Point4D Scene { get { return (Point4D)GetValue(SceneProperty); } set { SetValue(SceneProperty, value); } }
        public Point4D Light { get { return (Point4D)GetValue(LightProperty); } set { SetValue(LightProperty, value); } }
        public Point4D Quiet { get { return (Point4D)GetValue(QuietProperty); } set { SetValue(QuietProperty, value); } }
        public Point4D Quiet2 { get { return (Point4D)GetValue(Quiet2Property); } set { SetValue(Quiet2Property, value); } }
        public void SetFlow(int i, Point4D value) { SetValue(Flow[i], value); }

        public void Pick() { PixelShader = Motion.Lite ? Simple : Shader; }

        public BackdropEffect()
        {
            Pick();
            foreach (var p in new[] { SceneProperty, LightProperty, QuietProperty, Quiet2Property }) UpdateShaderValue(p);
            foreach (var p in Flow) UpdateShaderValue(p);
        }
    }
    // A border whose ends are always half circles.
    public class Capsule : Border
    {
        protected override Size ArrangeOverride(Size final)
        {
            CornerRadius = new CornerRadius(Math.Min(final.Width, final.Height) / 2);
            return base.ArrangeOverride(final);
        }
    }

    // Fills its space, trimming up to a third off the top and bottom. The sides are never cut: box art has its title there.
    public class FitImage : FrameworkElement
    {
        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register("Source", typeof(ImageSource), typeof(FitImage),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public ImageSource Source { get { return (ImageSource)GetValue(SourceProperty); } set { SetValue(SourceProperty, value); } }

        public FitImage()
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            ClipToBounds = true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (Source == null || Source.Width <= 0 || Source.Height <= 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
            double x = ActualWidth / Source.Width, y = ActualHeight / Source.Height, scale = Math.Min(x, y);
            if (Math.Max(x, y) / scale < (y > x ? 1.03 : 1.55)) scale = Math.Max(x, y);
            double w = Source.Width * scale, h = Source.Height * scale;
            dc.DrawImage(Source, new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h));
        }
    }

    // Clips its child to a rounded rectangle, which ClipToBounds and CornerRadius do not do.
    public class RoundClip : Decorator
    {
        public double Radius { get; set; }

        protected override Size ArrangeOverride(Size final)
        {
            Clip = new RectangleGeometry(new Rect(final), Radius, Radius);
            return base.ArrangeOverride(final);
        }
    }
}
