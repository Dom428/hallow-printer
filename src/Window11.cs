// Hallow Printer 1.1 - the window's new parts: the Print page (drop a PDF or pictures, see each sheet, print - with the two-sided
// helper), the scan page cards (earlier / later, turn, crop) and the crop editor, the ink forecast lines, the print history on the
// Queue page, "Tidy up printers", and the new settings. Same look as the rest: Theme.xaml colours, light and dark, every control
// named for screen readers.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HallowPrinter
{
    public partial class MainWindow
    {
        // ================================================================ drop a file anywhere on the window
        void HookDrop()
        {
            AllowDrop = true;
            DragOver += (s, e) => { e.Effects = Droppable(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Drop += (s, e) =>
            {
                var files = Droppable(e.Data); if (files == null) return;
                e.Handled = true; C.OpenForPrint(files);
            };
        }
        static List<string> Droppable(IDataObject d)
        {
            if (d == null || !d.GetDataPresent(DataFormats.FileDrop)) return null;
            var f = d.GetData(DataFormats.FileDrop) as string[];
            return f != null && f.Length > 0 && f.All(PrintDocs.Printable) ? f.ToList() : null;
        }
        void PickToPrint()
        {
            if (C.SnapMode || Paths.TestMode) return;
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Print a PDF or pictures", Multiselect = true, Filter = "PDF and pictures|*.pdf;*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff|PDF|*.pdf|Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff" };
            if (d.ShowDialog(this) == true) C.OpenForPrint(d.FileNames);
        }

        // ================================================================ Print
        UIElement PrintPage()
        {
            var P = C.Print; var o = P.O; var dock = new DockPanel { Margin = new Thickness(24, 20, 24, 24) };
            var pick = Ui.Ghost("Print...", "Choose a PDF or pictures to print", PickToPrint); AName(pick, "Choose a file to print");
            var head = Header("Print", "Drop a PDF or pictures anywhere on this window, or choose them - each sheet shows here before it prints.", pick);
            DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head);
            if (P.Doc == null)
            {
                var drop = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 50, 0, 50) };
                var di = Ic(P.Loading ? "spinner" : "file", 40, Ui.Res("Muted")); di.HorizontalAlignment = HorizontalAlignment.Center; drop.Children.Add(di);
                var dt = Wrap(P.Loading ? "Opening..." : "Drop a PDF or pictures here", "Text"); dt.FontSize = 15; dt.TextAlignment = TextAlignment.Center; dt.Margin = new Thickness(0, 14, 0, 4); drop.Children.Add(dt);
                var ds = WrapMuted("PDF, JPG, PNG, BMP, GIF or TIFF. Several pictures together become one job - one, two or four on a sheet."); ds.TextAlignment = TextAlignment.Center; ds.MaxWidth = 360; drop.Children.Add(ds);
                if (P.Error != null) { var er = Wrap(P.Error, "Text"); er.Foreground = Amber; er.TextAlignment = TextAlignment.Center; er.MaxWidth = 420; er.Margin = new Thickness(0, 12, 0, 0); drop.Children.Add(er); }
                var pb = Primary("Choose a file...", null, PickToPrint); pb.HorizontalAlignment = HorizontalAlignment.Center; pb.Margin = new Thickness(0, 16, 0, 0); drop.Children.Add(pb);
                var card = Card(drop); card.BorderBrush = Ui.Res("Line"); card.BorderThickness = new Thickness(1.5);
                dock.Children.Add(card);
                return Scroller(dock);
            }
            // the options
            var set = new StackPanel();
            set.Children.Add(Ui.Label("Printing"));
            var name = T(P.Doc.Name, 13.5, "Text", FontWeights.SemiBold); name.ToolTip = P.Doc.Name; set.Children.Add(name);
            set.Children.Add(Muted(Fmt.Count(P.Doc.Count, P.Doc.Photos ? "picture" : "page") + (P.Doc.Photos ? "" : "  ·  PDF")));
            var targets = C.PrintTargets();
            var pl = Ui.Label("Printer"); pl.Margin = new Thickness(0, 14, 0, 6); set.Children.Add(pl);
            var pc = new ComboBox { Style = Ui.St("Combo"), Margin = new Thickness(0, 0, 0, 10) }; AName(pc, "Printer");
            foreach (var t in targets) { var pi = C.R.Printer(t); pc.Items.Add(new ComboBoxItem { Content = Alerts.Short(t) + (pi != null && pi.IsDefault ? " (default)" : "") + (pi != null && pi.Offline ? " - offline" : ""), Tag = t, ToolTip = t }); }
            pc.SelectedIndex = Math.Max(0, targets.IndexOf(P.Printer));
            pc.SelectionChanged += (s, e) => { var it = pc.SelectedItem as ComboBoxItem; if (it != null) C.PrintTo((string)it.Tag); };
            set.Children.Add(pc);
            set.Children.Add(Combo("Copies", Enumerable.Range(1, 10).Select(n => new[] { n.ToString(CultureInfo.InvariantCulture), n == 1 ? "1 copy" : n + " copies" }).ToArray(), o.Copies.ToString(CultureInfo.InvariantCulture), v => C.PrintOption(x => x.Copies = int.Parse(v, CultureInfo.InvariantCulture))));
            // pages: a field ("1-3, 5"), checked when it loses focus or Enter is pressed
            var pg = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var pgl = T("Pages", 12.5, "Text", FontWeights.Normal); pgl.Width = 82; DockPanel.SetDock(pgl, Dock.Left); pg.Children.Add(pgl);
            var pt = new TextBox { Text = o.Pages, Style = Ui.St("Field"), ToolTip = "Empty = all. For example: 1-3, 5" }; AName(pt, "Pages to print (empty for all)");
            Action apply = () => { if (pt.Text != o.Pages) C.PrintOption(x => x.Pages = pt.Text.Trim()); };
            pt.LostFocus += (s, e) => apply(); pt.KeyDown += (s, e) => { if (e.Key == Key.Enter) apply(); };
            pg.Children.Add(pt); set.Children.Add(pg);
            set.Children.Add(Combo("Colour", new[] { new[] { "color", "Colour" }, new[] { "gray", "Greyscale" } }, o.Grey ? "gray" : "color", v => C.PrintOption(x => x.Grey = v == "gray")));
            set.Children.Add(Combo("Fit", new[] { new[] { "fit", "Fit the page" }, new[] { "fill", "Fill the page (edges cut)" }, new[] { "actual", "Actual size" } }, o.Fit, v => C.PrintOption(x => x.Fit = v)));
            set.Children.Add(Combo("Per sheet", new[] { new[] { "1", "1 per sheet" }, new[] { "2", "2 per sheet" }, new[] { "4", "4 per sheet" } }, o.PerSheet.ToString(CultureInfo.InvariantCulture), v => C.PrintOption(x => x.PerSheet = int.Parse(v, CultureInfo.InvariantCulture))));
            set.Children.Add(Combo("Paper", new[] { new[] { "letter", "Letter (8.5 × 11 in)" }, new[] { "a4", "A4 (210 × 297 mm)" } }, o.Paper, v => { C.S.PrintPaper = v; C.S.Save(); C.PrintOption(x => x.Paper = v); }));
            set.Children.Add(Combo("Sides", new[] { new[] { "one", "One side" }, new[] { "two", "Both sides, by hand" } }, o.TwoSided ? "two" : "one", v => C.PrintOption(x => x.TwoSided = v == "two")));
            if (o.TwoSided)
            {
                set.Children.Add(Combo("Backs", new[] { new[] { "rev", "Last first (most printers)" }, new[] { "same", "First first" } }, o.BackReversed ? "rev" : "same", v => { C.S.BackReversed = v == "rev"; C.S.Save(); C.PrintOption(x => x.BackReversed = v == "rev"); }));
                var tip = WrapMuted("For printers that can't print both sides: the fronts print first, then you turn the stack over and the backs print. Not sure which way your printer wants it? Try a two-page job first."); tip.Margin = new Thickness(0, 0, 0, 8); set.Children.Add(tip);
            }
            var go = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            bool waitingBacks = P.Backs != null;
            var sides = C.PrintSides;
            var pr = new Button { Content = C.Busy && C.BusyWhat == "printing" ? "Printing..." : o.TwoSided && sides > 1 ? "Print the fronts" : sides > 1 ? "Print " + sides + " sheets" : "Print", Style = Ui.St(waitingBacks ? "Btn" : "Accent"), Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 8, 6), IsEnabled = !C.Busy && P.Error == null && P.SheetCount > 0 && targets.Count > 0 };
            pr.Click += (s, e) => C.PrintNow(); AName(pr, "Print"); go.Children.Add(pr);
            go.Children.Add(Quiet("Close", "Put this document away", () => { C.Print.Doc = null; C.Print.Backs = null; C.Print.Message = null; C.Print.Error = null; Rebuild(); }));
            set.Children.Add(go);
            var left = Card(set); left.Width = 316; left.VerticalAlignment = VerticalAlignment.Top; left.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(left, Dock.Left); dock.Children.Add(left);
            // the preview
            var pv = new StackPanel();
            if (waitingBacks)
            {
                var st = new StackPanel();
                st.Children.Add(T("Now the backs", 13.5, "Text", FontWeights.SemiBold));
                var how = WrapMuted("When every front has come out: take the stack, turn it over without turning it round (the top edge stays at the top), and put it back in the paper tray. Then print the backs" + (P.Backs.Contains(-1) && o.BackReversed ? " - the first one comes out blank, for the last sheet, so they line up." : "."));
                how.Margin = new Thickness(0, 4, 0, 8); st.Children.Add(how);
                var acts = new WrapPanel();
                var bb = Primary("Print the backs", "The " + Fmt.Count(P.Backs.Count, "sheet") + " of the other side", () => C.PrintBacks()); bb.Margin = new Thickness(0, 0, 8, 4); bb.IsEnabled = !C.Busy; acts.Children.Add(bb);
                acts.Children.Add(Quiet("Skip the backs", null, C.ForgetBacks));
                st.Children.Add(acts);
                pv.Children.Add(Notice("rotate-left", Accent.Brush, st));
            }
            var lab = Ui.Label(P.SheetCount == 0 ? "Preview" : Fmt.Count(P.SheetCount, "sheet") + (o.Copies > 1 ? " × " + o.Copies + " copies" : "") + "  ·  " + PrintPlan.PaperWord(o.Paper) + (o.Grey ? "  ·  greyscale" : ""));
            pv.Children.Add(lab);
            if (P.Message != null) { var m = Wrap(P.Message, "Text"); m.Margin = new Thickness(0, 0, 0, 10); pv.Children.Add(m); }
            if (P.Error != null) { var m = Wrap(P.Error, "Text"); m.Foreground = Amber; m.Margin = new Thickness(0, 0, 0, 10); pv.Children.Add(m); }
            var wp = new WrapPanel();
            for (int i = 0; i < P.Previews.Count; i++)
            {
                var card = new StackPanel { Margin = new Thickness(0, 0, 14, 14) };
                var img = new Image { Source = P.Previews[i], Width = 170, Stretch = Stretch.Uniform };
                var frame = new Border { Child = img, BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), Background = Brushes.White, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 1, Opacity = Look.IsLight ? 0.12 : 0.35, Color = Colors.Black } };
                AName(frame, "Sheet " + (i + 1) + " of " + P.SheetCount);
                card.Children.Add(frame);
                var cap = Muted("Sheet " + (i + 1)); cap.Margin = new Thickness(2, 6, 0, 0); card.Children.Add(cap);
                wp.Children.Add(card);
            }
            pv.Children.Add(wp);
            if (P.SheetCount > P.Previews.Count) pv.Children.Add(Muted("... and " + Fmt.Count(P.SheetCount - P.Previews.Count, "more sheet") + "."));
            var right = Card(pv); right.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(right);
            return Scroller(dock);
        }

        // ================================================================ Scan: one page card (earlier / later, turn, crop, remove)
        UIElement ScanCard(int i)
        {
            var sc = C.Scan; var pg = sc.Pages[i]; var idx = i;
            var card = new StackPanel { Margin = new Thickness(0, 0, 12, 14), Width = 206 };
            var g = new Grid { Height = 212 };
            var img = new Image { Source = pg.Thumb, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
            g.Children.Add(img);
            var thumbBtn = new Button { Content = g, Style = Ui.St("Ghost"), Padding = new Thickness(6), Cursor = Cursors.Hand, ToolTip = "Crop or straighten this page", IsEnabled = !sc.Saving };
            thumbBtn.Click += (s, e) => C.OpenEditor(idx); AName(thumbBtn, "Page " + (i + 1) + " - open to crop");
            var bd = new Border { Child = thumbBtn, Background = Ui.Res("PanelHi"), CornerRadius = new CornerRadius(9) };
            card.Children.Add(bd);
            var cap = new DockPanel { Margin = new Thickness(2, 6, 0, 0) };
            var ct = new StackPanel(); ct.Children.Add(T("Page " + (i + 1), 12, "Text", FontWeights.SemiBold));
            var bits = new List<string> { pg.Dpi + " dpi" }; var how = ScanEdit.Words(pg); if (how != null) bits.Add(how);
            var cm = WrapMuted(string.Join("  ·  ", bits)); cm.Margin = new Thickness(0, 1, 0, 0); ct.Children.Add(cm);
            cap.Children.Add(ct); card.Children.Add(cap);
            var tools = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            // icon buttons: the label picks the icon (Icons.cs) and is the name a screen reader says
            Func<string, string, Action, bool, Button> tb = (label, tip, a, on) => { var b = Ui.IconBtn(label, tip, a); b.IsEnabled = on && !C.ScanBusy; AName(b, label + " (page " + (idx + 1) + ")"); b.Margin = new Thickness(0, 0, 2, 0); return b; };
            tools.Children.Add(tb("Move earlier", "Move this page one place earlier", () => C.MovePage(idx, -1), i > 0));
            tools.Children.Add(tb("Move later", "Move this page one place later", () => C.MovePage(idx, 1), i < sc.Pages.Count - 1));
            tools.Children.Add(tb("Turn right", "Turn a quarter to the right", () => C.TurnPage(idx, 1), true));
            tools.Children.Add(tb("Crop", "Crop this page", () => C.OpenEditor(idx), true));
            tools.Children.Add(tb("Scan again", "Scan this page again from the glass - the new scan takes its place", () => { var err = C.StartScan(idx); if (err != null && err != "busy") C.Say(err); }, !C.Busy && sc.Current != null));   // 1.6
            tools.Children.Add(tb("x", "Remove this page", () => C.RemovePage(idx), true));
            card.Children.Add(tools);
            return card;
        }
        // the crop editor (one page, big)
        UIElement ScanEditor()
        {
            var sc = C.Scan; int i = C.EditPage; var pg = sc.Pages[i]; var idx = i;
            var st = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var done = Primary("Done", "Back to all the pages", () => C.OpenEditor(-1)); done.VerticalAlignment = VerticalAlignment.Top; done.Margin = new Thickness(12, 0, 0, 0); DockPanel.SetDock(done, Dock.Right); head.Children.Add(done);
            var hs = new StackPanel(); hs.Children.Add(T("Page " + (i + 1) + " of " + sc.Pages.Count, 14, "Text", FontWeights.SemiBold));
            hs.Children.Add(WrapMuted("Drag the corners to crop, or the box to move it. Keyboard: Tab to a corner or the box, then the arrow keys (Shift for bigger steps)."));
            head.Children.Add(hs); st.Children.Add(head);
            System.Windows.Media.Imaging.BitmapSource big; try { big = ScanEdit.Preview(pg, 1100, false); } catch { big = null; }
            if (big != null)
            {
                var cv = new CropView(big, pg.Crop, 520, 600) { Margin = new Thickness(0, 4, 0, 10) };
                cv.Changed += b => C.SetCrop(idx, b);
                st.Children.Add(new Border { Child = new Viewbox { Child = cv, StretchDirection = StretchDirection.DownOnly }, Background = Ui.Res("PanelHi"), CornerRadius = new CornerRadius(12), Padding = new Thickness(14) });   // 1.7: all of it (and every corner) shows in a narrow window too
            }
            // 1.6: straighten - the picture above shows it straight away
            var str = Ui.Switch("Straighten" + (pg.Skew != 0 ? " (" + Math.Abs(pg.Skew).ToString("0.#", CultureInfo.InvariantCulture) + "°)" : ""), pg.Skew != 0, on => C.SetStraighten(idx, on)); AName(str, "Straighten this page"); str.Margin = new Thickness(0, 10, 0, 0); st.Children.Add(str);
            var acts = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var tl = Quiet("Turn left", "A quarter turn to the left", () => C.TurnPage(idx, -1)); acts.Children.Add(tl);
            acts.Children.Add(Quiet("Turn right", "A quarter turn to the right", () => C.TurnPage(idx, 1)));
            acts.Children.Add(Quiet("Crop to the page", "The box around the paper, or around what's on it when the scanner's lid is as white as the paper", () => C.AutoCrop(idx)));
            acts.Children.Add(Quiet("No crop", "Keep the whole scan", () => { C.SetCrop(idx, null); Rebuild(); }));
            if (i > 0) acts.Children.Add(Quiet("Previous page", null, () => C.OpenEditor(idx - 1)));
            if (i < sc.Pages.Count - 1) acts.Children.Add(Quiet("Next page", null, () => C.OpenEditor(idx + 1)));
            st.Children.Add(acts);
            if (sc.Message != null) { var m = WrapMuted(sc.Message); m.Margin = new Thickness(0, 6, 0, 0); st.Children.Add(m); }
            return st;
        }

        // ================================================================ Ink: the forecast under a cartridge
        UIElement InkForecastRow(string printer, DeviceReport rep, Supply s)
        {
            var f = C.InkFor(printer, rep, s); if (f == null) return null;
            var bits = new List<string>();
            if (f.Pace != null) bits.Add(f.Pace);
            if (f.RunsOut.HasValue && !s.Empty) bits.Add("runs out " + InkHistory.Around(f.RunsOut.Value, C.Now()));
            if (f.Changed.HasValue) bits.Add("new cartridge " + f.Changed.Value.ToString("d MMM", CultureInfo.InvariantCulture));
            if (bits.Count == 0) bits.Add(f.Days < 2 ? "Hallow Printer is learning how fast this one goes" : "hasn't gone down lately");
            var dp = new DockPanel { Margin = new Thickness(50, -2, 0, 4) };
            if (f.BuySoon && !s.Empty)
            {
                var chip = WarnChip("Buy soon"); chip.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(chip, Dock.Right); dp.Children.Add(chip);
                AName(chip, "Buy a new " + s.Name + " soon");
            }
            var t = Muted(string.Join("  ·  ", bits)); t.FontSize = 11; dp.Children.Add(t);
            return dp;
        }

        // ================================================================ Queue: printed lately
        UIElement HistoryCard()
        {
            var h = C.PrintHist; var st = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (h != null && h.Items.Count > 0) { var cl = Quiet("Clear", "Forget what printed (asks first)", C.ClearPrintHistory); cl.Margin = new Thickness(0); DockPanel.SetDock(cl, Dock.Right); head.Children.Add(cl); }
            var hs = new StackPanel(); hs.Children.Add(Ui.Label("Printed lately"));
            var week = PrintHistory.PagesSince(h, C.Now().Date.AddDays(-6));
            if (!C.S.KeepPrintHistory) hs.Children.Add(WrapMuted("The print history is off (Settings > History)."));
            else if (h == null || h.Items.Count == 0) hs.Children.Add(WrapMuted("Nothing yet. What prints from now on shows here - what, when and how many pages - kept on this PC only."));
            else hs.Children.Add(WrapMuted(Fmt.Count(week, "page") + " in the last 7 days  ·  kept on this PC only"));
            head.Children.Add(hs); st.Children.Add(head);
            if (h != null && C.S.KeepPrintHistory)
                foreach (var r in h.Items.AsEnumerable().Reverse().Take(25))
                {
                    var when = InkHistory.Parse(r.When);
                    var bits = new List<string> { Alerts.Short(r.Printer) };
                    if (r.Pages > 0) bits.Add(Fmt.Count(r.Pages, r.Source == "Hallow Printer" ? "sheet" : "page"));
                    if (r.Copies > 1) bits.Add(r.Copies + " copies");
                    if (when.HasValue) bits.Add(when.Value.Date == C.Now().Date ? "today " + Fmt.Time(when.Value) : Fmt.When(when.Value));
                    if (r.Source == "Hallow Printer") bits.Add("from Hallow Printer");
                    var bad = r.Outcome == "Cancelled" || r.Outcome == "Didn't finish";
                    UIElement chip = bad ? (UIElement)QuietChip(r.Outcome) : null;
                    st.Children.Add(Row(Ic(bad ? "circle-xmark" : "circle-check", 14, bad ? Ui.Res("Muted") : Green), r.Document, string.Join("  ·  ", bits), chip));
                }
            if (C.S.KeepPrintHistory) { var n = WrapMuted("Jobs from other apps are noticed while they wait in the queue; one that prints in a few seconds can slip by."); n.FontSize = 11; n.Margin = new Thickness(0, 6, 0, 0); st.Children.Add(n); }
            return Card(st);
        }

        // ================================================================ Settings: the 1.1 parts
        UIElement HistorySettings()
        {
            var S = C.S; var hl = new StackPanel(); hl.Children.Add(Ui.Label("History"));
            hl.Children.Add(WrapMuted("Kept in Hallow Printer's own folder on this PC - never sent anywhere. Other Hallow apps only see counts."));
            hl.Children.Add(Ui.Switch("Keep an ink history (how fast each cartridge goes, when it runs out, pages printed and pages per cartridge)", S.KeepInkHistory, on => { S.KeepInkHistory = on; S.Save(); }));
            hl.Children.Add(Ui.Switch("Keep a print history (what printed, when and how many pages)", S.KeepPrintHistory, on => { S.KeepPrintHistory = on; S.Save(); Rebuild(); }));
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            row.Children.Add(Quiet("Forget the ink history...", "Asks first", C.ClearInkHistory));
            if (C.PrintHist != null && C.PrintHist.Items.Count > 0) row.Children.Add(Quiet("Clear the print history...", "Asks first", C.ClearPrintHistory));
            hl.Children.Add(row);
            return Card(hl);
        }
        UIElement StartupSwitch()
        {
            var sp = new StackPanel();
            var sww = Ui.Switch("Start Hallow Printer in the tray with Windows (no window at sign-in - just the quiet notices for low ink and printers that go offline)", C.StartsWithWindows, on => { C.SetStartWithWindows(on); Rebuild(); });
            sww.IsEnabled = C.W.RunKey != null; AName(sww, "Start Hallow Printer in the tray with Windows");
            sp.Children.Add(sww);
            if (C.StartsWithWindows && StartWithWindows.OtherCopy(C.W.RunKey, C.StartupExe))
            {
                var oc = WrapMuted("Windows starts a copy of Hallow Printer from another folder. Turn this off and on again to start this copy instead."); oc.Margin = new Thickness(0, 0, 0, 6); sp.Children.Add(oc);
            }
            return sp;
        }
    }
}
