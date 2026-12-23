using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EmuLauncher
{
    // The frame around what the controller or keyboard is on: a gap, a thick line and a glow, so that it also stands out around a filled button.
    class FocusRing : Adorner
    {
        const double Thick = 3, Glow = 7;

        static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush), typeof(FocusRing), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly DependencyProperty GroundProperty = DependencyProperty.Register("Ground", typeof(Brush), typeof(FocusRing), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        readonly double gap, corner; // a corner of -1 is half the height
        readonly ScrollViewer page;  // the scrolling page it is in, if any

        public FocusRing(FrameworkElement on, double gap, double corner) : base(on)
        {
            this.gap = gap;
            this.corner = corner;
            IsHitTestVisible = false;
            SetResourceReference(InkProperty, "Ink");
            SetResourceReference(GroundProperty, "Bg");
            for (DependencyObject d = VisualTreeHelper.GetParent(on); d != null && page == null; d = VisualTreeHelper.GetParent(d)) page = d as ScrollViewer;
        }

        // It lies above the whole window, so that no edge cuts it off. Only what has scrolled out of sight stays hidden.
        public override GeneralTransform GetDesiredTransform(GeneralTransform transform)
        {
            Rect? seen = null;
            if (page != null && page.IsAncestorOf(AdornedElement))
            {
                var r = page.TransformToDescendant(AdornedElement).TransformBounds(new Rect(page.RenderSize));
                r.Inflate(gap + Thick + Glow, gap + Thick + Glow);
                seen = r;
            }
            var now = Clip as RectangleGeometry;
            if (seen == null) { if (now != null) Clip = null; }
            else if (now == null || now.Rect != seen.Value) Clip = new RectangleGeometry(seen.Value);
            return base.GetDesiredTransform(transform);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var ink = (Brush)GetValue(InkProperty);
            var ground = (Brush)GetValue(GroundProperty);
            var flow = AdornedElement as CoverFlow;
            var area = flow != null ? flow.Front : new Rect(AdornedElement.RenderSize);
            if (ink == null || area.IsEmpty || area.Width < 1 || area.Height < 1) return;
            double round = corner < 0 ? area.Height / 2 : Math.Min(corner, area.Height / 2);
            Action<Brush, double, double> line = (brush, from, thick) =>
            {
                double at = from + thick / 2;
                var r = area;
                r.Inflate(at, at);
                dc.DrawRoundedRectangle(null, new Pen(brush, thick), r, round + at, round + at);
            };
            if (gap > 0 && ground != null) line(ground, 0, gap);
            line(ink, gap, Thick);
            for (int i = 0; i < Glow; i++)
            {
                double left = 1 - i / Glow;
                dc.PushOpacity(0.4 * left * left);
                line(ink, gap + Thick + i, 1);
                dc.Pop();
            }
        }
    }

    // A glowing dot as the pointer for the touchpad of a controller, easy to find from further away.
    static class GlowPointer
    {
        // side: the size in pixels
        public static Cursor Make(int side)
        {
            double k = side / 64.0;
            var middle = new Point(side / 2.0, side / 2.0);
            var glow = new RadialGradientBrush();
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(190, 255, 255, 255), 0.36));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(60, 255, 255, 255), 0.62));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawEllipse(glow, null, middle, 28 * k, 28 * k);
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), null, middle, 11.5 * k, 11.5 * k); // a dark rim for bright pages
                dc.DrawEllipse(Brushes.White, null, middle, 10 * k, 10 * k);
            }
            var picture = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
            picture.Render(visual);
            var plain = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
            var dots = new byte[side * side * 4];
            plain.CopyPixels(dots, side * 4, 0);

            int mask = (side + 31) / 32 * 4 * side; // one bit for each dot, all zero: the dots say themselves how clear they are
            var file = new MemoryStream();
            var w = new BinaryWriter(file);
            w.Write((short)0); w.Write((short)2); w.Write((short)1);
            w.Write((byte)(side & 255)); w.Write((byte)(side & 255)); w.Write((short)0);
            w.Write((short)(side / 2)); w.Write((short)(side / 2)); // it points with its middle
            w.Write(40 + dots.Length + mask); w.Write(22);
            w.Write(40); w.Write(side); w.Write(side * 2); w.Write((short)1); w.Write((short)32);
            w.Write(0); w.Write(dots.Length + mask); w.Write(0L); w.Write(0L);
            for (int y = side - 1; y >= 0; y--) w.Write(dots, y * side * 4, side * 4);
            w.Write(new byte[mask]);
            file.Position = 0;
            return new Cursor(file);
        }
    }

    public partial class App
    {
        // ---------- the frame ----------

        FocusRing ring;
        FrameworkElement ringOn;
        bool ringQueued;

        void SetUpRing()
        {
            EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => QueueRing()), true);
            EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => QueueRing()), true);
            flow.FrontMoved += () => { if (ring != null && ringOn == flow) ring.InvalidateVisual(); };
        }

        void QueueRing()
        {
            if (ringQueued) return;
            ringQueued = true;
            win.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => { ringQueued = false; ShowRing(); }));
        }

        void ShowRing()
        {
            var on = device == Device.Mouse ? null : Keyboard.FocusedElement as FrameworkElement;
            if (on != null && !(on.IsVisible && (on == flow || on is TextBox || on is PasswordBox || on is MenuItem || on.FocusVisualStyle == win.FindResource("Focus")))) on = null;
            if (on == ringOn && (on == null || ring.Parent != null || VisualTreeHelper.GetParent(ring) != null)) return;
            if (ring != null)
            {
                var old = VisualTreeHelper.GetParent(ring) as AdornerLayer;
                if (old != null) old.Remove(ring);
            }
            ring = null;
            ringOn = null;
            if (on == null) return;
            AdornerLayer layer = null; // the outermost one
            for (DependencyObject d = on; d != null; d = VisualTreeHelper.GetParent(d))
            {
                var holder = d as AdornerDecorator;
                if (holder != null) layer = holder.AdornerLayer;
            }
            if (layer == null) return;
            double corner = on is MenuItem ? 10 : on is TextBox || on is PasswordBox || on.Style == win.FindResource("Chip") ? 12
                : on == flow ? 10 : on is ListBoxItem ? 20 : on.ActualHeight > 64 ? 14 : -1;
            ring = new FocusRing(on, on is MenuItem ? 0 : 3, corner);
            ringOn = on;
            layer.Add(ring);
            // a dialog or page that is still gliding in takes it along; layout alone does not tell about that
            until = Environment.TickCount + 900;
            CompositionTarget.Rendering -= KeepRing;
            CompositionTarget.Rendering += KeepRing;
        }

        int until;

        void KeepRing(object sender, EventArgs e)
        {
            var layer = ring == null ? null : VisualTreeHelper.GetParent(ring) as AdornerLayer;
            if (layer != null && layer.IsAncestorOf(ring)) layer.Update(ringOn);
            if (layer == null || Environment.TickCount - until > 0) CompositionTarget.Rendering -= KeepRing;
        }

        // ---------- the pointer ----------

        Cursor dotPointer;
        bool big;                      // the touchpad moved it last
        System.Drawing.Point pointerAt;

        void PointerMoved(System.Drawing.Point at)
        {
            if (at == pointerAt) return; // WPF also reports a move when something else moved under the pointer
            pointerAt = at;
            bool pad = Touchpad.Steering;
            if (pad) UseDevice(Device.Mouse);
            if (pad == big) return;
            big = pad;
            ShowPointer();
        }

        // Hidden while the buttons of the controller are used, a glowing dot for its touchpad, the one of Windows otherwise.
        void ShowPointer()
        {
            if (Dreaming) { Mouse.OverrideCursor = null; return; } // the screensaver hides it itself
            if (big && device == Device.Mouse)
            {
                if (dotPointer == null)
                {
                    var from = PresentationSource.FromVisual(win);
                    double scale = from == null || from.CompositionTarget == null ? 1 : from.CompositionTarget.TransformToDevice.M11;
                    try { dotPointer = GlowPointer.Make(Math.Min(128, (int)(64 * scale))); }
                    catch (Exception) { dotPointer = Cursors.Arrow; } // no room for the temporary file it is read from
                }
                Mouse.OverrideCursor = dotPointer;
            }
            else Mouse.OverrideCursor = device == Device.Pad ? Cursors.None : null;
        }
    }
}
