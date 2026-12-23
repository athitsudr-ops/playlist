using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace EmuLauncher
{
    // Changing the order of the systems: hold a line and drag it with the mouse, or press its handle with the keyboard or
    // controller, move it with up and down and press again to put it down.
    public partial class App
    {
        ItemsControl dragList;
        SystemRow pressedRow;       // the mouse is down on this line
        bool dragging, byMouse;
        Point pressedAt;
        int dragFrom, dragTo;
        List<FrameworkElement> lines;
        double[] tops;              // where each line was when the drag began
        readonly DispatcherTimer edge = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        string lifted;              // the system being moved with the keyboard or controller

        void SetUpSystemDrag()
        {
            dragList = Get<ItemsControl>("SystemList");
            dragList.PreviewMouseLeftButtonDown += (s, e) =>
            {
                var d = e.OriginalSource as DependencyObject;
                Button button = null;
                while (d != null && d != dragList && button == null) { button = d as Button; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d); }
                if (button != null && button.Tag as string != "grip") return;
                PutDown();
                pressedRow = ((FrameworkElement)e.OriginalSource).DataContext as SystemRow;
                byMouse = true;
                pressedAt = e.GetPosition(dragList);
            };
            dragList.PreviewMouseMove += (s, e) =>
            {
                if (pressedRow == null) return;
                if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(false); return; }
                if (!dragging && Math.Abs(e.GetPosition(dragList).Y - pressedAt.Y) > 4) BeginDrag();
                if (dragging) { Drag(); e.Handled = true; }
            };
            dragList.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (dragging) e.Handled = true;
                EndDrag(true);
                win.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => byMouse = false)); // after the handle's own click
            };
            dragList.LostMouseCapture += (s, e) => { if (dragging && e.OriginalSource == dragList) EndDrag(false); };
            edge.Tick += (s, e) =>
            {
                // near the top or bottom of the page the list keeps rolling
                var page = Get<ScrollViewer>("SettingsView");
                double y = Mouse.GetPosition(page).Y, over = y < 50 ? y - 50 : y > page.ActualHeight - 50 ? y - page.ActualHeight + 50 : 0;
                if (over == 0) return;
                page.ScrollToVerticalOffset(page.VerticalOffset + Math.Max(-14, Math.Min(14, over * 0.25)));
                page.UpdateLayout();
                Drag();
            };
        }

        void BeginDrag()
        {
            dragFrom = dragTo = rows.IndexOf(pressedRow);
            lines = rows.Select(r => dragList.ItemContainerGenerator.ContainerFromItem(r) as FrameworkElement).ToList();
            if (dragFrom < 0 || lines.Contains(null) || !dragList.CaptureMouse()) { pressedRow = null; return; }
            tops = lines.Select(l => l.TranslatePoint(new Point(), dragList).Y).ToArray();
            dragging = true;
            foreach (var l in lines) l.RenderTransform = new TranslateTransform();
            Panel.SetZIndex(lines[dragFrom], 1);
            pressedRow.Lifted = true;
            pressedRow.Refresh();
            Sounds.Play(Sfx.Hover);
            edge.Start();
        }

        void Drag()
        {
            if (!dragging) return;
            var line = lines[dragFrom];
            double end = tops[lines.Count - 1] + lines[lines.Count - 1].ActualHeight - line.ActualHeight;
            double top = Math.Max(0, Math.Min(end, tops[dragFrom] + Mouse.GetPosition(dragList).Y - pressedAt.Y)), centre = top + line.ActualHeight / 2;
            ((TranslateTransform)line.RenderTransform).Y = top - tops[dragFrom];
            // it takes the place of every line whose middle its own edge has passed
            int to = dragFrom;
            for (int i = 0; i < lines.Count; i++)
            {
                double middle = tops[i] + lines[i].ActualHeight / 2;
                if (i < dragFrom && top < middle) { to = i; break; }
                if (i > dragFrom && top + line.ActualHeight > middle) to = i;
            }
            if (to == dragTo) return;
            dragTo = to;
            for (int i = 0; i < lines.Count; i++)
                if (i != dragFrom) Slide(lines[i], i > dragFrom && i <= to ? -line.ActualHeight : i < dragFrom && i >= to ? line.ActualHeight : 0);
        }

        static void Slide(FrameworkElement line, double y)
        {
            var t = (TranslateTransform)line.RenderTransform;
            if (Motion.Running) t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else { t.BeginAnimation(TranslateTransform.YProperty, null); t.Y = y; }
        }

        void EndDrag(bool keep)
        {
            var row = pressedRow;
            pressedRow = null;
            if (!dragging) return;
            dragging = false; // first, because letting go of the mouse comes back here
            edge.Stop();
            dragList.ReleaseMouseCapture();
            row.Lifted = false;
            row.Refresh();
            foreach (var l in lines) { l.RenderTransform = null; Panel.SetZIndex(l, 0); }
            lines = null;
            if (!keep || dragTo == dragFrom) return;
            Sounds.Play(Sfx.Click);
            PlaceSystem(row.System, dragTo);
        }

        // index counts the shown systems; removed ones in between keep their neighbours
        void PlaceSystem(GameSystem s, int index)
        {
            var others = rows.Select(r => r.System.Id).Where(id => id != s.Id).ToList();
            var entry = data.Systems.First(e => e.Id == s.Id);
            data.Systems.Remove(entry);
            int at = index < others.Count ? data.Systems.FindIndex(e => e.Id == others[index]) : data.Systems.FindIndex(e => e.Id == others[others.Count - 1]) + 1;
            data.Systems.Insert(at, entry);
            SystemsChanged();
        }

        // ---------- keyboard and controller ----------

        void PressGrip(SystemRow row)
        {
            if (byMouse) return; // a plain click; the mouse drags
            if (lifted != null) { PutDown(); return; }
            lifted = row.System.Id;
            row.Lifted = true;
            row.Refresh();
            SetStatus(L.T("Move it with up and down, then press again to put it down."));
            QueueHints();
        }

        bool PutDown()
        {
            if (lifted == null) return false;
            lifted = null;
            foreach (var r in rows.Where(r => r.Lifted)) { r.Lifted = false; r.Refresh(); }
            SetStatus(null);
            QueueHints();
            return true;
        }

        // true when the arrow moved a lifted line instead of the focus
        bool MoveLifted(string arrow)
        {
            if (lifted == null) return false;
            var b = Keyboard.FocusedElement as Button;
            var row = b == null || b.Tag as string != "grip" ? null : b.DataContext as SystemRow;
            if (row == null || row.System.Id != lifted) { PutDown(); return false; }
            int to = rows.IndexOf(row) + (arrow == "up" ? -1 : arrow == "down" ? 1 : 0);
            if (to < 0 || to >= rows.Count || to == rows.IndexOf(row)) return true;
            Sounds.Play(Sfx.Hover);
            PlaceSystem(row.System, to);
            FocusRow(lifted, "grip");
            return true;
        }
    }
}
