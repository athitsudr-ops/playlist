using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace EmuLauncher
{
    // How far an install is. Below zero nobody knows, and a short piece runs along instead.
    public class InstallBar : Grid
    {
        public static readonly DependencyProperty PercentProperty = DependencyProperty.Register("Percent", typeof(double), typeof(InstallBar), new PropertyMetadata(-1.0, (d, e) => ((InstallBar)d).Lay()));
        public double Percent { get { return (double)GetValue(PercentProperty); } set { SetValue(PercentProperty, value); } }

        readonly Rectangle fill = new Rectangle { RadiusX = 3, RadiusY = 3, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = new TranslateTransform() };
        bool runs;

        public InstallBar()
        {
            Height = 6;
            ClipToBounds = true;
            IsHitTestVisible = false;
            var groove = new Rectangle { RadiusX = 3, RadiusY = 3 };
            groove.SetResourceReference(Shape.FillProperty, "Line");
            fill.SetResourceReference(Shape.FillProperty, "Ink");
            Children.Add(groove);
            Children.Add(fill);
            SizeChanged += (s, e) => { runs = false; Lay(); };
            IsVisibleChanged += (s, e) => Lay();
        }

        void Lay()
        {
            var place = (TranslateTransform)fill.RenderTransform;
            bool run = Percent < 0 && IsVisible && ActualWidth > 0 && Motion.Enabled;
            if (!run)
            {
                runs = false;
                place.BeginAnimation(TranslateTransform.XProperty, null);
                fill.Width = ActualWidth * (Percent < 0 ? 0.3 : Math.Min(100, Percent) / 100);
                return;
            }
            if (runs) return;
            runs = true;
            fill.Width = ActualWidth * 0.3;
            var a = new DoubleAnimation(-fill.Width, ActualWidth, TimeSpan.FromMilliseconds(1500)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(a, 30);
            place.BeginAnimation(TranslateTransform.XProperty, a);
        }
    }
}