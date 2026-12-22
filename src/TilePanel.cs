using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace EmuLauncher
{
    // A run of tiles under its own heading.
    public class TileSection
    {
        public string Name, Info;
        public Icon Icon;
        public int Count;
        internal int Start;
        internal double Top; // of the heading
    }

    // Wrap panel for fixed-size tiles that only creates the rows on screen, so big libraries stay fast.
    public class TilePanel : VirtualizingPanel, IScrollInfo
    {
        public double ItemWidth { get; set; }
        public double ItemHeight { get; set; }

        const double Heading = 54, Gap = 14;

        // set on the list; null shows one run of tiles without headings
        public static readonly DependencyProperty SectionsProperty = DependencyProperty.RegisterAttached("Sections", typeof(TileSection[]), typeof(TilePanel));

        Size extent, viewport;
        double offset;
        int columns = 1;
        TileSection[] sections = new TileSection[0];
        bool headings;

        public TilePanel() { ItemWidth = 100; ItemHeight = 100; }

        void Arrange(ItemsControl owner, int count)
        {
            var given = owner == null ? null : (TileSection[])owner.GetValue(SectionsProperty);
            int sum = 0;
            if (given != null) foreach (var s in given) sum += s.Count;
            headings = given != null && sum == count && count > 0;
            sections = headings ? given : new[] { new TileSection { Count = count } };
            int start = 0;
            double top = 0;
            foreach (var s in sections)
            {
                s.Start = start;
                s.Top = top;
                start += s.Count;
                top = First(s) + (s.Count + columns - 1) / columns * ItemHeight + (headings ? Gap : 0);
            }
            extent = new Size(viewport.Width, top);
        }

        double First(TileSection s) { return s.Top + (headings ? Heading : 0); } // top of its first row

        TileSection SectionOf(int index)
        {
            foreach (var s in sections) if (index < s.Start + s.Count) return s;
            return sections[sections.Length - 1];
        }

        double TopOf(int index)
        {
            var s = SectionOf(index);
            return First(s) + (index - s.Start) / columns * ItemHeight;
        }

        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? 800 : available.Width;
            double height = double.IsInfinity(available.Height) ? 600 : available.Height;
            var owner = ItemsControl.GetItemsOwner(this);
            int count = owner == null ? 0 : owner.Items.Count;
            columns = Math.Max(1, (int)(width / ItemWidth));
            viewport = new Size(width, height);
            Arrange(owner, count);
            offset = Math.Max(0, Math.Min(offset, extent.Height - viewport.Height));
            if (ScrollOwner != null) ScrollOwner.InvalidateScrollInfo();

            var children = InternalChildren; // must be touched before the generator is used
            var generator = ItemContainerGenerator;
            // a little more than what is visible, so the arrow keys always find a row to move to
            double from = offset - Heading - Gap - 1, to = offset + height + Heading + Gap + 1;
            int first = count, last = -1;
            foreach (var s in sections)
            {
                int rows = (s.Count + columns - 1) / columns;
                int a = Math.Max(0, (int)Math.Floor((from - First(s)) / ItemHeight)), b = Math.Min(rows - 1, (int)Math.Floor((to - First(s)) / ItemHeight));
                if (a > b) continue;
                first = Math.Min(first, s.Start + a * columns);
                last = Math.Max(last, Math.Min(s.Start + s.Count, s.Start + (b + 1) * columns) - 1);
            }

            for (int i = children.Count - 1; i >= 0; i--)
            {
                var pos = new GeneratorPosition(i, 0);
                int index = generator.IndexFromGeneratorPosition(pos);
                if (index >= first && index <= last) continue;
                if (((UIElement)children[i]).IsKeyboardFocusWithin) continue;
                generator.Remove(pos, 1);
                RemoveInternalChildRange(i, 1);
            }

            var cell = new Size(ItemWidth, ItemHeight);
            if (last >= first)
            {
                var start = generator.GeneratorPositionFromIndex(first);
                int at = start.Offset == 0 ? start.Index : start.Index + 1;
                using (generator.StartAt(start, GeneratorDirection.Forward, true))
                    for (int i = first; i <= last; i++, at++)
                    {
                        bool isNew;
                        var child = (UIElement)generator.GenerateNext(out isNew);
                        if (!isNew) continue;
                        if (at >= children.Count) AddInternalChild(child); else InsertInternalChild(at, child);
                        generator.PrepareItemContainer(child);
                    }
            }
            foreach (UIElement c in children) c.Measure(cell);
            InvalidateVisual();
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                int index = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
                InternalChildren[i].Arrange(new Rect((index - SectionOf(index).Start) % columns * ItemWidth, TopOf(index) - offset, ItemWidth, ItemHeight));
            }
            return final;
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (!headings) return;
            Brush ink = TryFindResource("Ink") as Brush, line = TryFindResource("Line") as Brush;
            var font = TextElement.GetFontFamily(this);
            foreach (var s in sections)
            {
                double y = s.Top - offset;
                if (y > viewport.Height || y + Heading < 0) continue;
                double middle = Math.Round(y + 28), x = 5;
                if (s.Icon != null)
                {
                    s.Icon.Draw(dc, ink, new Rect(x, middle - 13, 26, 26), 1.5);
                    x += 38;
                }
                var name = Text(s.Name, font, FontWeights.Black, 24, ink);
                var info = Text(s.Info ?? "", font, FontWeights.Normal, 13, ink);
                dc.DrawText(name, new Point(x, middle - name.Height / 2));
                x += name.WidthIncludingTrailingWhitespace + 12;
                dc.DrawText(info, new Point(x, middle - info.Height / 2 + 1));
                x += info.Width + 16;
                double right = columns * ItemWidth - 12;
                if (right > x) dc.DrawRectangle(line, null, new Rect(x, middle, right - x, 1));
            }
        }

        FormattedText Text(string s, FontFamily font, FontWeight weight, double size, Brush brush)
        {
            return new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, weight, FontStretches.Normal), size, brush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
        {
            base.OnItemsChanged(sender, args);
            InvalidateMeasure();
        }

        protected override void BringIndexIntoView(int index)
        {
            Show(index);
            UpdateLayout();
        }

        void Show(int index)
        {
            var s = SectionOf(index);
            double top = TopOf(index), shown = index - s.Start < columns ? s.Top : top; // the first row brings its heading along
            if (shown < offset) SetVerticalOffset(shown);
            else if (top + ItemHeight > offset + viewport.Height) SetVerticalOffset(top + ItemHeight - viewport.Height);
        }

        public Rect MakeVisible(Visual visual, Rect rectangle)
        {
            foreach (UIElement c in InternalChildren)
                if (c == visual || c.IsAncestorOf(visual))
                {
                    Show(ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(InternalChildren.IndexOf(c), 0)));
                    break;
                }
            return rectangle;
        }

        public void SetVerticalOffset(double value)
        {
            value = Math.Max(0, Math.Min(value, extent.Height - viewport.Height));
            if (value == offset) return;
            offset = value;
            InvalidateMeasure();
        }

        public void SetHorizontalOffset(double value) { }
        public bool CanHorizontallyScroll { get; set; }
        public bool CanVerticallyScroll { get; set; }
        public ScrollViewer ScrollOwner { get; set; }
        public double ExtentWidth { get { return extent.Width; } }
        public double ExtentHeight { get { return extent.Height; } }
        public double ViewportWidth { get { return viewport.Width; } }
        public double ViewportHeight { get { return viewport.Height; } }
        public double HorizontalOffset { get { return 0; } }
        public double VerticalOffset { get { return offset; } }
        public void LineUp() { SetVerticalOffset(offset - 40); }
        public void LineDown() { SetVerticalOffset(offset + 40); }
        public void PageUp() { SetVerticalOffset(offset - viewport.Height); }
        public void PageDown() { SetVerticalOffset(offset + viewport.Height); }
        public void MouseWheelUp() { SetVerticalOffset(offset - 100); }
        public void MouseWheelDown() { SetVerticalOffset(offset + 100); }
        public void LineLeft() { }
        public void LineRight() { }
        public void PageLeft() { }
        public void PageRight() { }
        public void MouseWheelLeft() { }
        public void MouseWheelRight() { }
    }
}
