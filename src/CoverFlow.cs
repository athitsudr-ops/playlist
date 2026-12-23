using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace EmuLauncher
{
    // The games as a row of covers in space, like the album covers on an iPod: the chosen one faces you,
    // the others lean away on both sides and everything stands on a mirror.
    public class CoverFlow : Grid
    {
        const double Unit = 480;          // pixels of a picture per unit of space
        const double MaxHeight3D = 1.2;   // the widest cover is 1 wide
        const double Mirror = 0.42, Lean = 62, Side = 0.86, Gap = 0.34, Back = 0.55, Distance = 4;

        class Card
        {
            public ModelVisual3D Visual;
            public AxisAngleRotation3D Turn;
            public TranslateTransform3D Place;
            public DiffuseMaterial Skin;
            public ImageBrush Brush;
            public string Key;
        }

        readonly Viewport3D space = new Viewport3D { ClipToBounds = false, IsHitTestVisible = false };
        readonly PerspectiveCamera camera = new PerspectiveCamera { LookDirection = new Vector3D(0, 0, -1), UpDirection = new Vector3D(0, 1, 0) };
        readonly ModelVisual3D light = new ModelVisual3D { Content = new AmbientLight(Colors.White) };
        readonly TextBlock title = new TextBlock { FontSize = 26, FontWeight = FontWeights.Black, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock info = new TextBlock { TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 10) };
        readonly InstallBar bar = new InstallBar { Width = 320, Margin = new Thickness(0, 2, 0, 12), Visibility = Visibility.Collapsed };
        readonly Dictionary<Game, Card> cards = new Dictionary<Game, Card>();
        List<Game> games = new List<Game>();
        double at;                        // where the row is right now, in covers
        int target, reach = 4, front = -1;
        bool moving, making;

        public event Action<int> Picked;  // the user moved to another cover
        public event Action Opened;       // double click on the one in front
        public event Action FrontMoved;   // Front may be another area now

        public int Index { get { return target; } }
        public FrameworkElement Words { get; private set; } // the text under the covers
        public double Position { get { return at; } }

        public CoverFlow()
        {
            Background = Brushes.Transparent;
            Focusable = true;
            FocusVisualStyle = null;
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            space.Camera = camera;
            space.Children.Add(light);
            info.SetResourceReference(TextBlock.ForegroundProperty, "Soft");
            var words = new StackPanel { Margin = new Thickness(24, 0, 24, 0), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center };
            Words = words;
            words.Children.Add(title);
            words.Children.Add(info);
            words.Children.Add(bar);
            SetRow(words, 1);
            Children.Add(space);
            Children.Add(words);
            space.SizeChanged += (s, e) => Aim();
            IsVisibleChanged += (s, e) => { if (IsVisible) Lay(); else Rest(); };
        }

        protected override AutomationPeer OnCreateAutomationPeer() { return new FrameworkElementAutomationPeer(this); }

        // Shows these games with one of them in front. A different list starts in place, a move inside the same list glides.
        public void Show(List<Game> list, int index)
        {
            bool same = list.SequenceEqual(games);
            games = list;
            target = Math.Max(0, Math.Min(games.Count - 1, index));
            if (!same)
            {
                foreach (var g in cards.Keys.Where(g => !games.Contains(g)).ToList()) Forget(g);
                at = target;
                front = -1;
            }
            front = -1; // the theme may have changed as well
            Label();
            Go();
        }

        void Forget(Game g) { g.PropertyChanged -= OnGame; cards.Remove(g); }

        Card Add(Game g) { g.PropertyChanged += OnGame; return cards[g] = new Card(); }

        // a cover was found, changed or enlarged, or the game was renamed
        void OnGame(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { front = -1; Label(); Lay(); }));
        }

        public void Label()
        {
            var g = games.Count == 0 ? null : games[target];
            title.Text = g == null ? "" : g.Title;
            bar.Visibility = g != null && g.Installing ? Visibility.Visible : Visibility.Collapsed;
            if (g != null) bar.Percent = g.InstallPercent;
            info.Text = g == null ? "" : g.System.Name + " · " + (g.Missing ? L.T("File not found") : g.PlayedText + (g.LastPlayed == null ? "" : " · " + L.F("{0} in total", Format.Duration(g.PlaySeconds)))) + " · " + (target + 1) + " / " + games.Count;
            if (FrontMoved != null) FrontMoved();
            AutomationProperties.SetName(this, g == null ? L.T("Games") : g.AccessibleName + ", " + (target + 1) + " / " + games.Count);
        }

        public bool Step(int by)
        {
            int to = Math.Max(0, Math.Min(games.Count - 1, target + by));
            if (to == target || games.Count == 0) return false;
            if (Picked != null) Picked(to);
            return true;
        }

        // ---------- movement ----------

        void Go()
        {
            if (!IsVisible) { at = target; return; }
            if (!Motion.Running) { Rest(); Lay(); return; }
            if (!moving) { moving = true; Motion.Tick += OnTick; }
            Lay();
        }

        void Rest()
        {
            if (moving) Motion.Tick -= OnTick;
            moving = false;
            at = target;
        }

        void OnTick(double dt)
        {
            at += (target - at) * (1 - Math.Exp(-dt * 11));
            if (Math.Abs(target - at) < 0.002) Rest();
            Lay();
        }

        // ---------- the scene ----------

        void Aim()
        {
            if (space.ActualWidth < 50 || space.ActualHeight < 50) return;
            const double half = (MaxHeight3D + Mirror + 0.16) / 2;
            double wide = half * space.ActualWidth / space.ActualHeight;
            camera.Position = new Point3D(0, half - Mirror, Distance);
            camera.FieldOfView = 2 * Math.Atan(wide / Distance) * 180 / Math.PI;
            // only as many as fit completely, so none is cut off at the edge
            reach = Math.Max(1, (int)Math.Floor((wide * (Distance + 0.1) / Distance - Side - 0.24) / Gap) + 1);
            front = -1;
            Lay();
            if (FrontMoved != null) FrontMoved();
        }

        void Lay()
        {
            if (!IsVisible || space.ActualWidth < 50) return;
            int middle = (int)Math.Round(at), from = Math.Max(0, middle - reach), to = Math.Min(games.Count - 1, middle + reach);
            if (middle != front)
            {
                front = middle;
                space.Children.Clear();
                space.Children.Add(light);
                // far to near, so that the see-through mirror images blend in the right order
                foreach (var i in Enumerable.Range(from, Math.Max(0, to - from + 1)).OrderByDescending(i => Math.Abs(i - at)))
                {
                    var c = CardOf(games[i], Math.Abs(i - middle) <= 1 && !moving);
                    if (c.Visual != null) space.Children.Add(c.Visual);
                }
                if (cards.Count > reach * 4 + 20)
                    foreach (var g in cards.Keys.Where(g => { int i = games.IndexOf(g); return i < from - reach || i > to + reach; }).ToList()) Forget(g);
            }
            for (int i = from; i <= to; i++)
            {
                Card c;
                if (!cards.TryGetValue(games[i], out c) || c.Visual == null) continue;
                double d = i - at, turn = Math.Max(-1, Math.Min(1, d)), away = Math.Abs(turn);
                c.Turn.Angle = -turn * Lean;
                c.Place.OffsetX = turn * Side + (d - turn) * Gap;
                c.Place.OffsetZ = -away * Back;
                byte shade = (byte)(255 - (Theme.Light ? 55 : 105) * away);
                c.Skin.AmbientColor = Color.FromRgb(shade, shade, shade);
                c.Brush.Opacity = Math.Max(0, Math.Min(1, reach + 1 - Math.Abs(d)));
            }
        }

        static string KeyOf(Game g) { return g.ShownCover + "|" + g.Title + "|" + Theme.Light; }

        // Pictures are made one at a time between frames; the one in front is made at once.
        Card CardOf(Game g, bool now)
        {
            Card c;
            if (!cards.TryGetValue(g, out c)) c = Add(g);
            if (c.Key == KeyOf(g)) return c;
            if (now) Make(g, c);
            else if (!making)
            {
                making = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(MakeNext));
            }
            return c;
        }

        void MakeNext()
        {
            making = false;
            if (!IsVisible || games.Count == 0) return;
            int middle = Math.Max(0, Math.Min(games.Count - 1, (int)Math.Round(at)));
            for (int k = 0; k <= reach * 2; k++)
            {
                int i = middle + (k % 2 == 1 ? (k + 1) / 2 : -k / 2);
                if (i < 0 || i >= games.Count) continue;
                Card c;
                if (!cards.TryGetValue(games[i], out c)) c = Add(games[i]);
                if (c.Key == KeyOf(games[i])) continue;
                Make(games[i], c);
                front = -1;
                Lay(); // asks for the next one
                return;
            }
        }

        // One picture holds the cover and its mirror image, which fades out downwards.
        void Make(Game g, Card c)
        {
            c.Key = KeyOf(g);
            var cover = g.CoverImage;
            double w = 1, h = 1;
            if (cover != null && cover.Width > 0 && cover.Height > 0)
            {
                double scale = Math.Min(1 / cover.Width, MaxHeight3D / cover.Height);
                w = cover.Width * scale;
                h = cover.Height * scale;
            }
            const double edge = 3; // a clear rim keeps the slanted edges smooth
            double pw = Math.Round(w * Unit), ph = Math.Round(h * Unit), below = Math.Round(Mirror * Unit);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(edge, edge));
                Draw(dc, g, cover, pw, ph);
                var fade = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, ph), EndPoint = new Point(0, ph + below) };
                fade.GradientStops.Add(new GradientStop(Color.FromArgb(0x5C, 0, 0, 0), 0));
                fade.GradientStops.Add(new GradientStop(Color.FromArgb(0x18, 0, 0, 0), 0.55));
                fade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
                dc.PushClip(new RectangleGeometry(new Rect(0, ph + 2, pw, below)));
                dc.PushOpacityMask(fade);
                dc.PushTransform(new MatrixTransform(1, 0, 0, -1, 0, 2 * ph + 2));
                Draw(dc, g, cover, pw, ph);
            }
            var picture = new RenderTargetBitmap((int)(pw + 2 * edge), (int)(ph + below + 2 * edge), 96, 96, PixelFormats.Pbgra32);
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            picture.Render(visual);
            picture.Freeze();

            double left = -(w / 2 + edge / Unit), top = h + edge / Unit, bottom = top - picture.PixelHeight / Unit;
            var mesh = new MeshGeometry3D
            {
                Positions = new Point3DCollection { new Point3D(left, top, 0), new Point3D(left, bottom, 0), new Point3D(-left, bottom, 0), new Point3D(-left, top, 0) },
                TextureCoordinates = new PointCollection { new Point(0, 0), new Point(0, 1), new Point(1, 1), new Point(1, 0) },
                TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 }
            };
            mesh.Freeze();
            c.Brush = new ImageBrush(picture);
            c.Skin = new DiffuseMaterial(c.Brush);
            c.Turn = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
            c.Place = new TranslateTransform3D();
            var move = new Transform3DGroup();
            move.Children.Add(new RotateTransform3D(c.Turn));
            move.Children.Add(c.Place);
            c.Visual = new ModelVisual3D { Content = new GeometryModel3D(mesh, c.Skin), Transform = move };
        }

        void Draw(DrawingContext dc, Game g, ImageSource cover, double w, double h)
        {
            var area = new Rect(0, 0, w, h);
            dc.PushClip(new RectangleGeometry(area, 12, 12));
            dc.DrawRectangle((Brush)FindResource("ArtFill"), null, area);
            if (cover != null) dc.DrawImage(cover, area);
            else
            {
                g.System.Icon.Draw(dc, (Brush)FindResource("ArtShape"), new Rect(w * 0.24, h * 0.34, w * 0.52, w * 0.52), 1.4);
                var text = new FormattedText(g.Title, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(title.FontFamily, FontStyles.Normal, FontWeights.Black, FontStretches.Normal), 34, (Brush)FindResource("Ink"), 1) { MaxTextWidth = w - 56, MaxLineCount = 3, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(text, new Point(28, 24));
            }
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), 2), new Rect(1, 1, w - 2, h - 2), 11, 11);
            dc.Pop();
        }

        // ---------- mouse ----------

        Point pressed;
        int pressedAt;
        bool down, dragged, onFront;

        public Rect Front { get { return games.Count == 0 ? Rect.Empty : FrontRect(games[target]); } }

        // where the cover in front stands, without its mirror image; empty when another game is in front
        public Rect FrontRect(Game g)
        {
            if (games.Count == 0 || games[target] != g || space.ActualHeight < 50) return Rect.Empty;
            var cover = g.CoverImage;
            double w = 1, h = 1, unit = space.ActualHeight / (MaxHeight3D + Mirror + 0.16);
            if (cover != null && cover.Width > 0 && cover.Height > 0)
            {
                double scale = Math.Min(1 / cover.Width, MaxHeight3D / cover.Height);
                w = cover.Width * scale;
                h = cover.Height * scale;
            }
            var at = space.TranslatePoint(new Point(space.ActualWidth / 2 - w * unit / 2, (MaxHeight3D + 0.16 - h) * unit), this);
            return new Rect(at, new Size(w * unit, h * unit));
        }

        // the cover under a point, or -1
        public int IndexAt(Point p)
        {
            var hit = VisualTreeHelper.HitTest(space, TranslatePoint(p, space)) as RayMeshGeometry3DHitTestResult;
            if (hit == null) return -1;
            return games.FindIndex(g => { Card c; return cards.TryGetValue(g, out c) && c.Visual == hit.VisualHit; });
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            e.Handled = true;
            pressed = e.GetPosition(this);
            bool again = e.ClickCount == 2 && onFront;
            onFront = !moving && IndexAt(pressed) == target;
            if (again && onFront) { onFront = false; if (Opened != null) Opened(); return; }
            pressedAt = target;
            dragged = false;
            down = CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = e.GetPosition(this);
            if (!down) { Cursor = IndexAt(p) >= 0 ? Cursors.Hand : null; return; }
            double dx = p.X - pressed.X;
            if (Math.Abs(dx) > 8) dragged = true;
            if (dragged) Step(pressedAt - (int)Math.Round(dx / Math.Max(60, space.ActualHeight * 0.2)) - target);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!down) return;
            down = false;
            ReleaseMouseCapture();
            if (dragged) return;
            int i = IndexAt(e.GetPosition(this));
            if (i >= 0) Step(i - target);
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); down = false; }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            Focus();
            int i = IndexAt(e.GetPosition(this));
            if (i >= 0) Step(i - target);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Home) e.Handled = Step(-games.Count);
            else if (e.Key == Key.End) e.Handled = Step(games.Count);
            else if (e.Key == Key.PageUp) e.Handled = Step(-5);
            else if (e.Key == Key.PageDown) e.Handled = Step(5);
        }
    }
}
