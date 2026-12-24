// Hallow Printer 1.5 - the window's new parts: "Pages printed" on each Ink and paper card (a bar per day or week over the last 30 /
// 90 / 365 days, with the cartridge changes and the cleanings on the same time line), and "pages on this cartridge" under each
// cartridge. Same look as the rest: Theme.xaml colours, light and dark, every part named for screen readers.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace HallowPrinter
{
    public partial class MainWindow
    {
        public int PageDays = 30; public bool PageWeekly;   // the chart's range and bars (the same for every printer's card)
        static readonly CultureInfo Inv15 = CultureInfo.InvariantCulture;

        // under a cartridge: pages printed on it since it went in, and the pages left (an estimate)
        UIElement CartridgePagesRow(string printer, DeviceReport rep, Supply s)
        {
            if (!C.S.KeepInkHistory || !s.Known) return null;
            var cc = C.CartridgeFor(printer, rep, s); if (cc == null) return null;
            string text;
            if (!cc.Enough) text = "Pages on this cartridge: not enough history yet";
            else
            {
                var what = cc.ColourPages ? (cc.Pages == 1 ? "colour page" : "colour pages") : (cc.Pages == 1 ? "page" : "pages");
                text = cc.SinceChange ? PageHistory.Count(cc.Pages) + " " + what + " since it went in on " + cc.Since.ToString("d MMM", Inv15)
                                      : "At least " + PageHistory.Count(cc.Pages) + " " + what + " on it (counted since " + cc.Since.ToString("d MMM", Inv15) + ")";
                if (cc.LeftKnown)
                {
                    text += "  ·  about " + PageHistory.Count(cc.PagesLeft) + " " + (cc.ColourPages ? "colour pages" : "pages") + " left at this rate (estimate)";
                    if (cc.WeeksLeft > 0) text += ", " + (cc.WeeksLeft == 1 ? "about a week" : "about " + cc.WeeksLeft + " weeks") + " at " + Math.Round(cc.PerWeek).ToString(Inv15) + " a week";
                }
                else text += "  ·  pages left: not enough history yet";
            }
            var t = WrapMuted(text); t.FontSize = 11; t.Margin = new Thickness(50, -2, 0, 4);
            AName(t, s.Name + ": " + text);
            return t;
        }

        // the "Pages printed" part of a printer's card
        UIElement PagesSection(string printer, DeviceReport rep)
        {
            if (rep == null || !rep.Ok) return null;
            var st = new StackPanel { Margin = new Thickness(26, 14, 0, 0) };
            var lbl = Ui.Label("Pages printed"); lbl.Margin = new Thickness(0, 0, 0, 4); st.Children.Add(lbl);
            if (!C.S.KeepInkHistory) { st.Children.Add(WrapMuted("Off with the ink history (Settings > History).")); return st; }
            var c = C.PageChartFor(printer, rep, PageDays, PageWeekly);
            if (c == null && rep.PagesTotal < 0) { st.Children.Add(WrapMuted("This printer doesn't report its page count over the network, so there's no chart for it.")); return st; }
            if (c == null || !c.Enough)
            {
                st.Children.Add(WrapMuted("Not enough history yet - Hallow Printer keeps the printer's own page count at each look (on this PC), and the chart starts after the second one."));
                return st;
            }
            var range = PageDays >= 365 ? "the last year" : "the last " + PageDays + " days";
            var sum = PageHistory.Count(c.Total) + (c.Total == 1 ? " page" : " pages") + " in " + range + (c.Total > 0 ? "  ·  about " + Math.Round(c.PerWeek).ToString(Inv15) + " a week" : "")
                + (c.Partial ? "  ·  counted since " + c.First.Value.ToString("d MMM", Inv15) : "");
            var sumT = Wrap(sum, "Text"); sumT.VerticalAlignment = VerticalAlignment.Center; sumT.Margin = new Thickness(0, 0, 12, 4);
            var pick = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var d in new[] { 30, 90, 365 }) { var dd = d; pick.Children.Add(Pick(d == 365 ? "Year" : d + " days", "Pages printed over " + (d == 365 ? "the last year" : "the last " + d + " days"), PageDays == d, () => { PageDays = dd; Rebuild(); })); }
            var gap = new Border { Width = 10 }; pick.Children.Add(gap);
            pick.Children.Add(Pick("By day", "A bar per day", !PageWeekly, () => { PageWeekly = false; Rebuild(); }));
            pick.Children.Add(Pick("By week", "A bar per week", PageWeekly, () => { PageWeekly = true; Rebuild(); }));
            st.Children.Add(sumT); st.Children.Add(pick);
            st.Children.Add(ChartView(c));
            return st;
        }
        static ToggleButton Pick(string label, string tip, bool on, Action click)
        {
            var b = new SwitchToggle { Content = label, Style = Ui.St("Pill"), ToolTip = tip, IsChecked = on, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 4), FontSize = 11.5 };
            b.Click += (s, e) => click(); AName(b, label);
            return b;
        }
        static double NiceMax(double v)
        {
            if (v <= 5) return 5;
            var p = Math.Pow(10, Math.Floor(Math.Log10(v)));
            foreach (var m in new[] { 1.0, 2.0, 2.5, 5.0, 10.0 }) if (m * p >= v) return m * p;
            return 10 * p;
        }
        static Brush CartridgeBrush { get { return Green; } }
        static Brush CleaningBrush { get { return Amber; } }

        UIElement ChartView(PageChart c)
        {
            const double H = 96;
            int n = c.Pages.Length; var max = NiceMax(c.Pages.Length == 0 ? 0 : c.Pages.Max());
            var outer = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            var plot = new Grid();
            plot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            plot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // the y axis: the top value and 0
            var ax = new Grid { Height = H };
            var top = Muted(PageHistory.Count((int)max)); top.FontSize = 10; top.VerticalAlignment = VerticalAlignment.Top; top.HorizontalAlignment = HorizontalAlignment.Right; top.Margin = new Thickness(0, -6, 6, 0); ax.Children.Add(top);
            var zero = Muted("0"); zero.FontSize = 10; zero.VerticalAlignment = VerticalAlignment.Bottom; zero.HorizontalAlignment = HorizontalAlignment.Right; zero.Margin = new Thickness(0, 0, 6, -6); ax.Children.Add(zero);
            plot.Children.Add(ax);
            var bars = new Grid { Height = H, Background = Brushes.Transparent };
            for (int i = 0; i < n; i++) bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // guide lines at the top and the middle, the base line at the bottom
            foreach (var y in new[] { 0.0, 0.5 }) { var gl = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, H * y, 0, 0), Background = Ui.Res("Line"), Opacity = 0.5 }; Grid.SetColumnSpan(gl, Math.Max(1, n)); bars.Children.Add(gl); }
            var bl = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Background = Ui.Res("Line") }; Grid.SetColumnSpan(bl, Math.Max(1, n)); bars.Children.Add(bl);
            double gapW = n <= 31 ? 2 : n <= 60 ? 1 : 0;
            for (int i = 0; i < n; i++)
            {
                var v = c.Pages[i]; var h = v <= 0 ? 0 : Math.Max(2, H * v / max);
                var day = c.Starts[i]; var label = c.Weekly ? "Week of " + day.ToString("d MMM", Inv15) : day.ToString("ddd d MMM", Inv15);
                var b = new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = h, Margin = new Thickness(gapW / 2, 0, gapW / 2, 0), Background = Accent.Brush, Opacity = c.Spread[i] ? 0.45 : 1, CornerRadius = new CornerRadius(n <= 60 ? 2 : 0, n <= 60 ? 2 : 0, 0, 0) };
                // a full-height cell carries the tooltip, so even an empty day can be pointed at
                var cell = new Grid { Background = Brushes.Transparent, ToolTip = label + ": " + PageHistory.Count((int)Math.Round(v)) + (Math.Round(v) == 1 ? " page" : " pages") + (c.Spread[i] ? " (spread over days without readings)" : "") };
                cell.Children.Add(b); Grid.SetColumn(cell, i); bars.Children.Add(cell);
            }
            // the cartridge changes, cleanings and counter resets, on the same time line
            foreach (var e in c.Events)
            {
                int i = PageHistory.Bar(c, e.At); if (i < 0) continue;
                var br = e.Kind == "cartridge" ? CartridgeBrush : e.Kind == "cleaning" ? CleaningBrush : Ui.Res("Muted");
                var m = new Grid { Width = 9, HorizontalAlignment = HorizontalAlignment.Center, Background = Brushes.Transparent, ToolTip = e.Text + " - " + e.At.ToString("d MMM HH:mm", Inv15), IsHitTestVisible = true };
                m.Children.Add(new Border { Width = 2, Background = br, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.9 });
                m.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(e.Kind == "cleaning" ? 1 : 4), Background = br, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -4, 0, 0) });
                Grid.SetColumn(m, i); Panel.SetZIndex(m, 5); AName(m, e.Text + " " + e.At.ToString("d MMM", Inv15)); bars.Children.Add(m);
            }
            Grid.SetColumn(bars, 1); plot.Children.Add(bars);
            AName(plot, "Pages printed chart: " + PageHistory.Count(c.Total) + " pages, " + n + (c.Weekly ? " weeks" : " days") + ", " + c.Events.Count(e => e.Kind == "cartridge") + " new cartridges, " + c.Events.Count(e => e.Kind == "cleaning") + " cleanings");
            outer.Children.Add(plot);
            // dates under the bars
            var dates = new Grid { Margin = new Thickness(36, 4, 0, 0) };
            var first = Muted(c.Start.ToString("d MMM", Inv15)); first.FontSize = 10; first.HorizontalAlignment = HorizontalAlignment.Left; dates.Children.Add(first);
            var mid = Muted(c.Start.AddDays((c.End - c.Start).TotalDays / 2).ToString("d MMM", Inv15)); mid.FontSize = 10; mid.HorizontalAlignment = HorizontalAlignment.Center; dates.Children.Add(mid);
            var last = Muted(c.Weekly ? "this week" : "today"); last.FontSize = 10; last.HorizontalAlignment = HorizontalAlignment.Right; dates.Children.Add(last);
            outer.Children.Add(dates);
            // the key
            var key = new WrapPanel { Margin = new Thickness(36, 8, 0, 0) };
            key.Children.Add(KeyItem(Accent.Brush, false, "pages"));
            if (c.Spread.Any(x => x)) key.Children.Add(KeyItem(Accent.Brush, false, "spread over days without readings", 0.45));
            if (c.Events.Any(e => e.Kind == "cartridge")) key.Children.Add(KeyItem(CartridgeBrush, true, "new cartridge"));
            if (c.Events.Any(e => e.Kind == "cleaning")) key.Children.Add(KeyItem(CleaningBrush, true, "cleaning", 1, 1));
            if (c.Events.Any(e => e.Kind == "reset")) key.Children.Add(KeyItem(Ui.Res("Muted"), true, "the printer's counter started again"));
            outer.Children.Add(key);
            return outer;
        }
        static UIElement KeyItem(Brush b, bool line, string text, double opacity = 1, double radius = 4)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 2) };
            sp.Children.Add(line ? new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(radius), Background = b, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) }
                                 : new Border { Width = 10, Height = 8, CornerRadius = new CornerRadius(1), Background = b, Opacity = opacity, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            var t = Muted(text); t.FontSize = 10.5; sp.Children.Add(t);
            return sp;
        }
    }
}
