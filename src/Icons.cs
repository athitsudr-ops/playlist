using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace EmuLauncher
{
    // One icon on a 24 x 24 grid: thin lines plus a few solid parts such as buttons and dots.
    public class Icon
    {
        public Geometry Lines, Solid;

        // dots: "x,y,radius" separated by spaces
        static Icon Make(string lines, string dots = null, string solid = null)
        {
            var icon = new Icon { Lines = lines == null ? null : Geometry.Parse(lines) };
            if (solid != null) icon.Solid = Geometry.Parse("F1 " + solid);
            if (dots != null)
            {
                var g = new GeometryGroup { FillRule = FillRule.Nonzero };
                foreach (var d in dots.Split(' '))
                {
                    var n = d.Split(',');
                    double r = double.Parse(n[2], CultureInfo.InvariantCulture);
                    g.Children.Add(new EllipseGeometry(new Point(double.Parse(n[0], CultureInfo.InvariantCulture), double.Parse(n[1], CultureInfo.InvariantCulture)), r, r));
                }
                icon.Solid = g;
            }
            if (icon.Lines != null) icon.Lines.Freeze();
            if (icon.Solid != null) icon.Solid.Freeze();
            return icon;
        }

        const string Star = "M12,3.2 L14.7,8.9 L20.9,9.7 L16.3,14 L17.5,20.2 L12,17.2 L6.5,20.2 L7.7,14 L3.1,9.7 L9.3,8.9 Z";

        static readonly Dictionary<string, Icon> all = new Dictionary<string, Icon>
        {
            // systems
            { "gb", Make("M7,2 H17 A1.5,1.5 0 0 1 18.5,3.5 V18 A4,4 0 0 1 14.5,22 H7 A1.5,1.5 0 0 1 5.5,20.5 V3.5 A1.5,1.5 0 0 1 7,2 Z M8.5,5 H15.5 V11 H8.5 Z M9.5,14.4 V17.8 M7.8,16.1 H11.2", "15.8,14.9,0.9 13.6,17,0.9") },
            { "gbc", Make("M8.5,2 H15.5 A3,3 0 0 1 18.5,5 V19 A3,3 0 0 1 15.5,22 H8.5 A3,3 0 0 1 5.5,19 V5 A3,3 0 0 1 8.5,2 Z M8.5,5 H15.5 V10.3 H8.5 Z M9.5,12.8 V16.2 M7.8,14.5 H11.2 M10.4,19.2 H13.6", "15.8,13.4,0.9 13.6,15.4,0.9") },
            { "gba", Make("M5.5,6.5 H18.5 A3.5,3.5 0 0 1 22,10 V14 A3.5,3.5 0 0 1 18.5,17.5 H5.5 A3.5,3.5 0 0 1 2,14 V10 A3.5,3.5 0 0 1 5.5,6.5 Z M8.7,9.2 H15.3 V14.8 H8.7 Z M5.3,10.5 V13.5 M3.8,12 H6.8", "19.7,11,0.8 18,13,0.8") },
            { "nds", Make("M5.5,2 H18.5 A1.5,1.5 0 0 1 20,3.5 V12 H4 V3.5 A1.5,1.5 0 0 1 5.5,2 Z M4,12 H20 V20.5 A1.5,1.5 0 0 1 18.5,22 H5.5 A1.5,1.5 0 0 1 4,20.5 Z M8,4.8 H16 V9.2 H8 Z M8.6,14.8 H15.4 V19.2 H8.6 Z", "6.3,17,0.9 17.7,17,0.9") },
            { "3ds", Make("M4,2.5 H20 A1.5,1.5 0 0 1 21.5,4 V12 H2.5 V4 A1.5,1.5 0 0 1 4,2.5 Z M2.5,12 H21.5 V20 A1.5,1.5 0 0 1 20,21.5 H4 A1.5,1.5 0 0 1 2.5,20 Z M5.5,5.2 H18.5 V9.3 H5.5 Z M8.6,14.7 H15.4 V18.9 H8.6 Z M4.4,15.4 A1.2,1.2 0 1 1 6.8,15.4 A1.2,1.2 0 1 1 4.4,15.4 Z", "5.6,18.8,0.7 18.4,15.4,0.9 18.4,18.4,0.9") },
            { "nes", Make("M3.5,7 H20.5 A1.5,1.5 0 0 1 22,8.5 V15.5 A1.5,1.5 0 0 1 20.5,17 H3.5 A1.5,1.5 0 0 1 2,15.5 V8.5 A1.5,1.5 0 0 1 3.5,7 Z M6.3,10.1 V13.9 M4.4,12 H8.2 M10.6,13 H13.8", "16.6,12.6,1.1 19.4,12.6,1.1") },
            { "n64", Make("M4.5,6.5 C8,4.6 16,4.6 19.5,6.5 C22,8.5 22.3,13 21.3,17 C20.8,19 18.7,19 18.2,17 L17.2,13.5 H14.3 L13.5,19.3 C13.2,21 10.8,21 10.5,19.3 L9.7,13.5 H6.8 L5.8,17 C5.3,19 3.2,19 2.7,17 C1.7,13 2,8.5 4.5,6.5 Z M6.4,8.1 V11.1 M4.9,9.6 H7.9 M10.7,9.8 A1.3,1.3 0 1 1 13.3,9.8 A1.3,1.3 0 1 1 10.7,9.8 Z", "16.4,10.6,0.8 18.4,8.6,0.8") },
            { "ps1", Make("M6.5,6.5 H9.3 L10.3,8 H13.7 L14.7,6.5 H17.5 C20.3,6.5 21.4,10 21.9,14 C22.4,18.3 19.8,19.3 18.3,16.7 L16.8,14 H7.2 L5.7,16.7 C4.2,19.3 1.6,18.3 2.1,14 C2.6,10 3.7,6.5 6.5,6.5 Z M6.7,8.8 V11.8 M5.2,10.3 H8.2", "17.3,8.9,0.65 17.3,11.7,0.65 15.9,10.3,0.65 18.7,10.3,0.65") },
            { "ps2", Make("M8,2 H16 V19 H8 Z M12,19 V22 M6.5,22 H17.5 M10.4,5 H13.6 M10.4,7.6 H13.6 M10.4,10.2 H13.6", "12,16,0.9") },
            { "psp", Make("M7.5,6.5 H16.5 A5.5,5.5 0 0 1 16.5,17.5 H7.5 A5.5,5.5 0 0 1 7.5,6.5 Z M8,9 H16 V15 H8 Z M5.2,10.6 V13.4 M3.8,12 H6.6", "18.8,10.7,0.8 18.8,13.3,0.8") },
            // the official mark, unchanged and in one colour (vector from the Simple Icons collection)
            { "steam", Make(null, null, "M11.979 0C5.678 0 .511 4.86.022 11.037l6.432 2.658c.545-.371 1.203-.59 1.912-.59.063 0 .125.004.188.006l2.861-4.142V8.91c0-2.495 2.028-4.524 4.524-4.524 2.494 0 4.524 2.031 4.524 4.527s-2.03 4.525-4.524 4.525h-.105l-4.076 2.911c0 .052.004.105.004.159 0 1.875-1.515 3.396-3.39 3.396-1.635 0-3.016-1.173-3.331-2.727L.436 15.27C1.862 20.307 6.486 24 11.979 24c6.627 0 11.999-5.373 11.999-12S18.605 0 11.979 0zM7.54 18.21l-1.473-.61c.262.543.714.999 1.314 1.25 1.297.539 2.793-.076 3.332-1.375.263-.63.264-1.319.005-1.949s-.75-1.121-1.377-1.383c-.624-.26-1.29-.249-1.878-.03l1.523.63c.956.4 1.409 1.5 1.009 2.455-.397.957-1.497 1.41-2.454 1.012H7.54zm11.415-9.303c0-1.662-1.353-3.015-3.015-3.015-1.665 0-3.015 1.353-3.015 3.015 0 1.665 1.35 3.015 3.015 3.015 1.663 0 3.015-1.35 3.015-3.015zm-5.273-.005c0-1.252 1.013-2.266 2.265-2.266 1.249 0 2.266 1.014 2.266 2.266 0 1.251-1.017 2.265-2.266 2.265-1.253 0-2.265-1.014-2.265-2.265z") },

            { "pc", Make("M4,4 H20 A1.5,1.5 0 0 1 21.5,5.5 V15 A1.5,1.5 0 0 1 20,16.5 H4 A1.5,1.5 0 0 1 2.5,15 V5.5 A1.5,1.5 0 0 1 4,4 Z M12,16.5 V20.5 M8,20.5 H16", null, "M10.2,7.4 L14.6,10.25 L10.2,13.1 Z") },
            { "own", Make("M6.5,3 H17.5 A1.5,1.5 0 0 1 19,4.5 V21 H5 V4.5 A1.5,1.5 0 0 1 6.5,3 Z M8,6 H16 V13 H8 Z M9,17 V21 M12,17 V21 M15,17 V21") }, // any system the user added

            // interface
            { "grip", Make(null, "9,5.5,1.5 15,5.5,1.5 9,12,1.5 15,12,1.5 9,18.5,1.5 15,18.5,1.5") },
            { "edit", Make("M4,20 L5,15.5 L16,4.5 L19.5,8 L8.5,19 Z M13.5,7 L17,10.5") },
            { "home", Make("M3.5,11 L12,3.5 L20.5,11 M5.5,9.3 V20 H10 V14.5 H14 V20 H18.5 V9.3") },
            { "all", Make("M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z") },
            { "web", Make("M3.5,12 A8.5,8.5 0 1 1 20.5,12 A8.5,8.5 0 1 1 3.5,12 Z M3.5,12 H20.5 M12,3.5 C7.5,8 7.5,16 12,20.5 C16.5,16 16.5,8 12,3.5 Z") },
            { "back", Make("M20,12 H4 M11,5 L4,12 L11,19") },
            { "forward", Make("M4,12 H20 M13,5 L20,12 L13,19") },
            { "reload", Make("M19.5,12 A7.5,7.5 0 1 1 16.8,6.2 M17.3,2.5 V6.8 H13") },
            { "outside", Make("M13.5,4 H20 V10.5 M20,4 L11,13 M17.5,13.5 V20 H4 V6.5 H10.5") },
            { "settings", Make("M3.5,7.5 H12.5 M17.5,7.5 H20.5 M3.5,16.5 H6.5 M11.5,16.5 H20.5 M12.5,7.5 A2.5,2.5 0 1 1 17.5,7.5 A2.5,2.5 0 1 1 12.5,7.5 Z M6.5,16.5 A2.5,2.5 0 1 1 11.5,16.5 A2.5,2.5 0 1 1 6.5,16.5 Z") },
            { "search", Make("M4,10.5 A6.5,6.5 0 1 1 17,10.5 A6.5,6.5 0 1 1 4,10.5 Z M15.3,15.3 L20.5,20.5") },
            { "star", Make(Star) },
            { "starred", Make(Star, null, Star) },
            { "more", Make(null, "5,12,1.4 12,12,1.4 19,12,1.4") },
            { "power", Make("M12,3.5 V11.5 M7.5,6.2 A8,8 0 1 0 16.5,6.2") },
            { "wifi", Make("M2.8,9.6 A13,13 0 0 1 21.2,9.6 M6,13 A8.5,8.5 0 0 1 18,13 M9.1,16.2 A4.2,4.2 0 0 1 14.9,16.2", "12,19.2,1.3") },
            { "wifi-off", Make("M2.8,9.6 A13,13 0 0 1 21.2,9.6 M6,13 A8.5,8.5 0 0 1 18,13 M9.1,16.2 A4.2,4.2 0 0 1 14.9,16.2 M4.5,3.5 L19.5,20.5", "12,19.2,1.3") },
            { "bluetooth", Make("M7,7.5 L17,16.5 L12,21 V3 L17,7.5 L7,16.5") },
            { "bluetooth-off", Make("M7,7.5 L17,16.5 L12,21 V3 L17,7.5 L7,16.5 M3.5,4 L20.5,20") },
            { "loud", Make("M3.5,9.5 H7 L12,5 V19 L7,14.5 H3.5 Z M15,9.2 A4,4 0 0 1 15,14.8 M17.6,6.6 A7.6,7.6 0 0 1 17.6,17.4") },
            { "quiet", Make("M3.5,9.5 H7 L12,5 V19 L7,14.5 H3.5 Z M15,9.2 A4,4 0 0 1 15,14.8") },
            { "muted", Make("M3.5,9.5 H7 L12,5 V19 L7,14.5 H3.5 Z M15.5,9.5 L20.5,14.5 M20.5,9.5 L15.5,14.5") },
            { "pad", Make("M6.5,6.5 H17.5 C20.3,6.5 21.4,10 21.9,14 C22.4,18.3 19.8,19.3 18.3,16.7 L16.8,14 H7.2 L5.7,16.7 C4.2,19.3 1.6,18.3 2.1,14 C2.6,10 3.7,6.5 6.5,6.5 Z M7.2,8.8 V11.8 M5.7,10.3 H8.7", "17.8,9.4,0.8 15.8,11.2,0.8") },
            { "folder", Make("M3,6.5 A1.5,1.5 0 0 1 4.5,5 H9 L11.5,7.5 H19.5 A1.5,1.5 0 0 1 21,9 V17.5 A1.5,1.5 0 0 1 19.5,19 H4.5 A1.5,1.5 0 0 1 3,17.5 Z") },
            { "file", Make("M6.5,3 H13.5 L18.5,8 V19.5 A1.5,1.5 0 0 1 17,21 H6.5 A1.5,1.5 0 0 1 5,19.5 V4.5 A1.5,1.5 0 0 1 6.5,3 Z M13.5,3 V8 H18.5") },
            { "drive", Make("M4.5,7 H19.5 A1.5,1.5 0 0 1 21,8.5 V15.5 A1.5,1.5 0 0 1 19.5,17 H4.5 A1.5,1.5 0 0 1 3,15.5 V8.5 A1.5,1.5 0 0 1 4.5,7 Z M6,13.5 H12", "17.5,13.5,1") },
            { "close", Make("M5,5 L19,19 M19,5 L5,19") },
            { "warn", Make("M12,4 L21,19.5 H3 Z M12,10 V14", "12,16.8,0.9") },
            { "arrow", Make("M9,5 L16,12 L9,19") },
            { "check", Make("M4.5,12.5 L9.8,18 L19.5,6.5") },
            { "undo", Make("M8.5,5 L4,9.5 L8.5,14 M4,9.5 H14.5 A5,5 0 0 1 14.5,19.5 H8") },
        };

        public static Icon Get(string name) { return all[name]; }
        internal static IEnumerable<string> Names { get { return all.Keys; } }

        // The line keeps the same width at every icon size.
        public void Draw(DrawingContext dc, Brush brush, Rect area, double line)
        {
            double scale = Math.Min(area.Width, area.Height) / 24;
            if (scale <= 0) return;
            var pen = new Pen(brush, line / scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, area.X + (area.Width - 24 * scale) / 2, area.Y + (area.Height - 24 * scale) / 2));
            if (Lines != null) dc.DrawGeometry(null, pen, Lines);
            if (Solid != null) dc.DrawGeometry(brush, null, Solid);
            dc.Pop();
        }
    }

    // Shows an icon in the colour of the text around it.
    public class LineIcon : FrameworkElement
    {
        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(LineIcon),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Foreground { get { return (Brush)GetValue(ForegroundProperty); } set { SetValue(ForegroundProperty, value); } }

        public static readonly DependencyProperty IconProperty = DependencyProperty.Register("Icon", typeof(Icon), typeof(LineIcon),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public Icon Icon { get { return (Icon)GetValue(IconProperty); } set { SetValue(IconProperty, value); } }

        public string Kind { set { Icon = Icon.Get(value); } get { return null; } }
        public double Line { get; set; }

        public LineIcon()
        {
            Line = 1.4;
            IsHitTestVisible = false;
        }

        protected override Size MeasureOverride(Size available)
        {
            double side = Math.Min(available.Width, available.Height);
            if (double.IsInfinity(side)) side = 18;
            return new Size(side, side);
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (Icon != null) Icon.Draw(dc, Foreground, new Rect(RenderSize), Line);
        }
    }

    // A soft band of light that sweeps over a cover while it is being enlarged.
    public class Shimmer : FrameworkElement
    {
        public double Radius { get; set; }
        double at = -0.4;

        public Shimmer()
        {
            IsHitTestVisible = false;
            IsVisibleChanged += (s, e) =>
            {
                Motion.Tick -= Step;
                if (IsVisible) { at = -0.4; Motion.Tick += Step; }
            };
        }

        void Step(double dt)
        {
            if (dt > 1) return;
            at += dt / 1.25;
            if (at > 1.4) at = -0.4;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var area = new Rect(RenderSize);
            var fill = TryFindResource("ArtFill") as SolidColorBrush;
            if (fill == null || area.Width <= 0) return;
            var veil = new SolidColorBrush(fill.Color) { Opacity = 0.72 };
            dc.DrawRoundedRectangle(veil, null, area, Radius, Radius);
            byte peak = (byte)(Theme.Light ? 0x90 : 0x3C);
            var band = new LinearGradientBrush { StartPoint = new Point(at - 0.35, 0.3), EndPoint = new Point(at + 0.35, 0.7) };
            band.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
            band.GradientStops.Add(new GradientStop(Color.FromArgb(peak, 255, 255, 255), 0.5));
            band.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            dc.DrawRoundedRectangle(band, null, area, Radius, Radius);
        }
    }
}
