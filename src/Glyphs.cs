using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace EmuLauncher
{
    // One key, mouse button or controller button as a line drawing in the colour of the text around it.
    // The shapes are drawn here; no maker's logo or colour is used.
    public class Glyph : FrameworkElement
    {
        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Glyph),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Foreground { get { return (Brush)GetValue(ForegroundProperty); } set { SetValue(ForegroundProperty, value); } }

        const double H = 22, Line = 1.4;
        static readonly string[] Arrows = { "Up", "Down", "Left", "Right" };

        readonly Device device;
        readonly string value, style;
        readonly string[] caps; // the words on the keys

        // style is "sony", "xbox" or "nintendo". Besides the values of Bindings.cs there are a few for inputs that cannot be changed:
        // Arrows (keyboard), Pad, Stick and Touch (controller), Left, Right and Wheel (mouse).
        public Glyph(Device device, string value, string style)
        {
            this.device = device;
            this.value = value;
            this.style = style;
            Height = H;
            IsHitTestVisible = false;
            VerticalAlignment = VerticalAlignment.Center;
            if (device == Device.Key && value != "Arrows") caps = Binds.Show(device, value).Split(new[] { " + " }, StringSplitOptions.None);
            else if (device == Device.Pad && Worded) caps = new[] { Binds.PadName(value, style) };
        }

        bool Round { get { return value == "South" || value == "East" || value == "West" || value == "North"; } }
        bool Middle { get { return value == "Select" || value == "Start"; } }
        bool Worded { get { return !Round && value != "Home" && value != "Touch" && value != "Pad" && value != "Stick" && !Arrows.Contains(value) && !(Middle && style != "sony"); } }

        FormattedText Write(string s, double size)
        {
            return new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size, Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        double CapWidth(string s) { return Math.Max(H, Math.Ceiling(Write(s, 11).Width) + 12); }

        protected override Size MeasureOverride(Size available)
        {
            double w = H;
            if (device == Device.Pad && value == "Touch") w = 30;
            else if (device == Device.Mouse) w = value == "X1" || value == "X2" ? 20 : 17;
            else if (device == Device.Key && value == "Arrows") w = 32;
            else if (caps != null && value != "L3" && value != "R3") w = caps.Sum(c => CapWidth(c)) + (caps.Length - 1) * 4;
            return new Size(w, H);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var pen = new Pen(Foreground, Line) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            if (device == Device.Mouse) DrawMouse(dc, pen);
            else if (device == Device.Key) DrawKeys(dc, pen);
            else DrawPad(dc, pen);
        }

        void Centre(DrawingContext dc, string s, double size, Point at)
        {
            var t = Write(s, size);
            dc.DrawText(t, new Point(at.X - t.Width / 2, at.Y - t.Height / 2));
        }

        void Shape(DrawingContext dc, Pen pen, bool filled, string path) { dc.DrawGeometry(filled ? Foreground : null, pen, Geometry.Parse(path)); }

        // a small solid triangle that points up, down, left or right
        void Tip(DrawingContext dc, string way, Point c, double r)
        {
            var d = way == "Up" ? new Vector(0, -1) : way == "Down" ? new Vector(0, 1) : way == "Left" ? new Vector(-1, 0) : new Vector(1, 0);
            var side = new Vector(-d.Y, d.X);
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(c + d * r, true, true);
                x.LineTo(c - d * r * 0.7 + side * r, true, false);
                x.LineTo(c - d * r * 0.7 - side * r, true, false);
            }
            dc.DrawGeometry(Foreground, null, g);
        }

        void DrawKeys(DrawingContext dc, Pen pen)
        {
            if (value == "Arrows")
            {
                var at = new[] { new Point(16, 5.7), new Point(16, 16.3), new Point(5.7, 16.3), new Point(26.3, 16.3) };
                for (int i = 0; i < 4; i++)
                {
                    dc.DrawRoundedRectangle(null, new Pen(Foreground, 1.1), new Rect(at[i].X - 4.6, at[i].Y - 4.6, 9.2, 9.2), 2, 2);
                    Tip(dc, Arrows[i], at[i], 2.2);
                }
                return;
            }
            double left = 0;
            foreach (var c in caps)
            {
                double w = CapWidth(c);
                dc.DrawRoundedRectangle(null, pen, new Rect(left + 0.7, 0.7, w - 1.4, H - 1.4), 5, 5);
                Centre(dc, c, 11, new Point(left + w / 2, H / 2));
                left += w + 4;
            }
        }

        void DrawMouse(DrawingContext dc, Pen pen)
        {
            double x = value == "X1" || value == "X2" ? 3.7 : 0.7; // room for the buttons on its side
            dc.PushTransform(new TranslateTransform(x, 0));
            if (value == "Left") Shape(dc, pen, true, "M7.8,1 V9 H0 V8.5 A7.8,7.8 0 0 1 7.8,1 Z");
            if (value == "Right") Shape(dc, pen, true, "M7.8,1 V9 H15.6 V8.5 A7.8,7.8 0 0 0 7.8,1 Z");
            Shape(dc, pen, false, "M7.8,1 A7.8,7.8 0 0 1 15.6,8.8 V13.2 A7.8,7.8 0 0 1 0,13.2 V8.8 A7.8,7.8 0 0 1 7.8,1 Z");
            if (value == "Left" || value == "Right") Shape(dc, pen, false, "M0,9 H15.6 M7.8,1 V9");
            else if (value == "Wheel") { Tip(dc, "Up", new Point(7.8, 6.2), 2.6); Tip(dc, "Down", new Point(7.8, 14.6), 2.6); }
            else dc.DrawRoundedRectangle(value == "Middle" ? Foreground : null, new Pen(Foreground, 1.2), new Rect(6, 4.6, 3.6, 6), 1.8, 1.8);
            if (value == "X1" || value == "X2")
            {
                // the button nearer to the hand is the first one
                dc.DrawRoundedRectangle(value == "X2" ? Foreground : null, new Pen(Foreground, 1), new Rect(-3.1, 5.6, 3.1, 4.6), 1, 1);
                dc.DrawRoundedRectangle(value == "X1" ? Foreground : null, new Pen(Foreground, 1), new Rect(-3.1, 11.4, 3.1, 4.6), 1, 1);
            }
            dc.Pop();
        }

        void DrawPad(DrawingContext dc, Pen pen)
        {
            var c = new Point(H / 2, H / 2);
            const double r = H / 2 - Line / 2;
            if (Round)
            {
                dc.DrawEllipse(null, pen, c, r, r);
                if (style != "sony") Centre(dc, Binds.PadName(value, style), 12, c);
                else if (value == "South") Shape(dc, pen, false, "M7.4,7.4 L14.6,14.6 M14.6,7.4 L7.4,14.6");
                else if (value == "East") dc.DrawEllipse(null, pen, c, 4.4, 4.4);
                else if (value == "West") dc.DrawRectangle(null, pen, new Rect(7.2, 7.2, 7.6, 7.6));
                else Shape(dc, pen, false, "M11,6 L15.6,14 H6.4 Z");
            }
            else if (value == "Pad" || Arrows.Contains(value))
            {
                Shape(dc, pen, false, "M8,1.5 H14 V8 H20.5 V14 H14 V20.5 H8 V14 H1.5 V8 H8 Z");
                var at = new[] { new Point(11, 5), new Point(11, 17), new Point(5, 11), new Point(17, 11) };
                for (int i = 0; i < 4; i++) if (value == "Pad" || value == Arrows[i]) Tip(dc, Arrows[i], at[i], value == "Pad" ? 1.7 : 2.6);
            }
            else if (value == "Home")
            {
                dc.DrawEllipse(null, pen, c, r, r);
                Shape(dc, pen, false, "M6.4,11 L11,6.8 L15.6,11 M8,10 V15 H14 V10");
            }
            else if (value == "Touch")
            {
                dc.DrawRoundedRectangle(null, pen, new Rect(0.7, 2.7, 28.6, 16.6), 4, 4);
                dc.DrawEllipse(Foreground, null, new Point(12, 11), 2.4, 2.4);
                Tip(dc, "Right", new Point(20, 11), 2.4);
            }
            else if (value == "Stick")
            {
                dc.DrawEllipse(null, pen, c, r, r);
                dc.DrawEllipse(Foreground, null, c, 4.6, 4.6);
            }
            else if (value == "L3" || value == "R3")
            {
                dc.DrawEllipse(null, pen, c, r, r);
                dc.DrawEllipse(null, new Pen(Foreground, 0.8), c, r - 2.4, r - 2.4);
                Centre(dc, caps[0], 9, c);
            }
            else if (Middle && style != "sony")
            {
                dc.DrawEllipse(null, pen, c, r, r);
                if (style == "nintendo") Shape(dc, pen, false, value == "Select" ? "M7,11 H15" : "M7,11 H15 M11,7 V15");
                else if (value == "Start") Shape(dc, pen, false, "M7,8 H15 M7,11 H15 M7,14 H15");
                else Shape(dc, pen, false, "M6.8,6.8 H12.6 V11.6 H6.8 Z M9.6,14.6 H15.2 V9.8");
            }
            else
            {
                double w = CapWidth(caps[0]);
                if (Middle) dc.DrawRoundedRectangle(null, pen, new Rect(0.7, 0.7, w - 1.4, H - 1.4), r, r);
                else
                {
                    // shoulder buttons are flat, the triggers behind them have a high rounded top
                    double top = value == "L2" || value == "R2" ? 0.7 : 3.2, bend = value == "L2" || value == "R2" ? 9 : 5;
                    var g = new StreamGeometry();
                    using (var x = g.Open())
                    {
                        x.BeginFigure(new Point(0.7, H - 3.7), false, true);
                        x.LineTo(new Point(0.7, top + bend), true, true);
                        x.ArcTo(new Point(0.7 + bend, top), new Size(bend, bend), 0, false, SweepDirection.Clockwise, true, true);
                        x.LineTo(new Point(w - 0.7 - bend, top), true, true);
                        x.ArcTo(new Point(w - 0.7, top + bend), new Size(bend, bend), 0, false, SweepDirection.Clockwise, true, true);
                        x.LineTo(new Point(w - 0.7, H - 3.7), true, true);
                        x.ArcTo(new Point(w - 3.7, H - 0.7), new Size(3, 3), 0, false, SweepDirection.Clockwise, true, true);
                        x.LineTo(new Point(3.7, H - 0.7), true, true);
                        x.ArcTo(new Point(0.7, H - 3.7), new Size(3, 3), 0, false, SweepDirection.Clockwise, true, true);
                    }
                    dc.DrawGeometry(null, pen, g);
                }
                Centre(dc, caps[0], 11, new Point(w / 2, H / 2 + (Middle ? 0 : 0.8)));
            }
        }
    }

    // One line of hints. What does not fit is left out from the end, never cut in half.
    public class HintLine : Panel
    {
        protected override Size MeasureOverride(Size available)
        {
            double w = 0, h = 0;
            foreach (UIElement c in InternalChildren)
            {
                c.Measure(new Size(double.PositiveInfinity, available.Height));
                w += c.DesiredSize.Width;
                h = Math.Max(h, c.DesiredSize.Height);
            }
            return new Size(Math.Min(w, available.Width), h);
        }

        protected override Size ArrangeOverride(Size final)
        {
            double x = 0;
            bool full = false;
            foreach (UIElement c in InternalChildren)
            {
                double w = c.DesiredSize.Width;
                if (x + w > final.Width + 0.5) full = true;
                c.Arrange(full ? new Rect(0, 0, 0, 0) : new Rect(x, 0, w, final.Height));
                c.Opacity = full ? 0 : 1;
                x += w;
            }
            return final;
        }
    }
}
