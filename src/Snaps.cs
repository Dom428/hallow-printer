// Hallow Printer - "--snap <folder>": every screen drawn to PNGs in dark and light, at 1100 and 760 px wide (760 = the narrowest
// window), from the made-up printers in Demo.cs (in-process stand-ins: nothing is asked, nothing is sent, nothing is saved, no pipe,
// no tray icon, no admin prompt).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace HallowPrinter
{
    public static class Snaps
    {
        public static void All(Application app, string dir)
        {
            Directory.CreateDirectory(dir);
            AskSpec asked = null;
            Ask.Answer = s => { asked = s; return false; };   // dialogs are captured and drawn on purpose below, never shown
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Accent.Hex = Accent.Own; Program.LoadTheme(app);
                var look = light ? "light" : "dark";
                foreach (var wide in new[] { 1100, 760 })
                {
                    double h = wide == 1100 ? 760 : 680; var tag = look + "-" + wide;
                    Controller c; MainWindow w;
                    // the printers: the "(Copy 1)" duplicate, the Brother whose address changed
                    Make(true, out c, out w); w.Go("printers");
                    Save(w, dir, "printers-" + tag, wide, h); Save(w, dir, "printers-full-" + tag, wide, 0);
                    asked = null; c.CleanUp(Demo.HpCopy);
                    if (asked != null) { Ask.SnapOver(w, asked); Save(w, dir, "dialog-cleanup-" + tag, wide, h); }
                    Done(w);
                    // after the clean-up (what the list looks like with one HP left)
                    Make(false, out c, out w); w.Go("printers"); Save(w, dir, "printers-clean-" + tag, wide, h); Done(w);
                    // ink and paper
                    Make(true, out c, out w); w.Go("ink"); Save(w, dir, "ink-" + tag, wide, h); Save(w, dir, "ink-full-" + tag, wide, 0); Done(w);
                    // 1.5: the pages chart over 90 days by week, and a year by day
                    Make(true, out c, out w); w.PageDays = 90; w.PageWeekly = true; w.Go("ink"); Save(w, dir, "ink-pages-90-week-full-" + tag, wide, 0);
                    w.PageDays = 365; w.PageWeekly = false; w.Rebuild(); Save(w, dir, "ink-pages-year-full-" + tag, wide, 0); Done(w);
                    // the queue, and its cancel dialog
                    Make(true, out c, out w); w.Go("queue"); Save(w, dir, "queue-" + tag, wide, h); Save(w, dir, "queue-full-" + tag, wide, 0);
                    asked = null; c.CancelJob(c.R.Jobs.First());
                    if (asked != null) { Ask.SnapOver(w, asked); Save(w, dir, "dialog-cancel-job-" + tag, wide, h); }
                    Done(w);
                    // Fix offline: the Brother (its address changed), the dialog, then done
                    Make(true, out c, out w); c.StartFix(Demo.Brother); w.Go("fix");
                    Save(w, dir, "fix-" + tag, wide, h); Save(w, dir, "fix-full-" + tag, wide, 0);
                    asked = null; c.FixDo("repoint");
                    if (asked != null) { Ask.SnapOver(w, asked); Save(w, dir, "dialog-repoint-" + tag, wide, h); }
                    Done(w);
                    Make(true, out c, out w); c.StartFix(Demo.Brother);
                    Ask.Answer = s => true; c.FixDo("repoint"); Ask.Answer = s => { asked = s; return false; };
                    w.Go("fix"); Save(w, dir, "fix-done-" + tag, wide, h);
                    asked = null; c.FixDo("clear");
                    if (asked != null) { Ask.SnapOver(w, asked); Save(w, dir, "dialog-clear-jobs-" + tag, wide, h); }
                    Done(w);
                    // the WSD ghost of the HP
                    Make(true, out c, out w); c.StartFix(Demo.Hp); w.Go("fix"); Save(w, dir, "fix-wsd-" + tag, wide, h); Done(w);
                    // scan: empty, then two pages
                    Make(true, out c, out w); w.Go("scan"); Save(w, dir, "scan-" + tag, wide, h);
                    c.S.ScanStraighten = true; c.S.ScanCrop = true;
                    c.StartScan(); c.StartScan(); w.Go("scan"); Save(w, dir, "scan-preview-" + tag, wide, h); Save(w, dir, "scan-preview-full-" + tag, wide, 0);
                    asked = null; c.ClearPages();
                    if (asked != null) { Ask.SnapOver(w, asked); Save(w, dir, "dialog-start-over-" + tag, wide, h); }
                    Done(w);
                    // 1.6: the searchable PDF switch and a page just removed, the editor with a page straightened, no OCR language, quitting with unsaved pages
                    Make(true, out c, out w); c.S.ScanSearchable = true; w.Go("scan"); c.StartScan(); c.StartScan(); c.StartScan(); c.SetStraighten(1, true); c.RemovePage(2); w.Go("scan");
                    Save(w, dir, "scan-searchable-" + tag, wide, h); Save(w, dir, "scan-searchable-full-" + tag, wide, 0);
                    c.OpenEditor(1); w.Go("scan"); Save(w, dir, "scan-straighten-full-" + tag, wide, 0); c.OpenEditor(-1);
                    c.Scan.OcrLanguage = null; w.Go("scan"); Save(w, dir, "scan-no-ocr-full-" + tag, wide, 0);
                    asked = null; c.QuitAsking();
                    if (asked != null) { Ask.SnapOver(w, asked); Save(w, dir, "dialog-quit-scan-" + tag, wide, h); }
                    Done(w);
                    // 1.1: Tidy up printers (every duplicate, one dialog)
                    Make(true, out c, out w); w.Go("printers");
                    asked = null; c.TidyUp();
                    if (asked != null) { Ask.SnapOver(w, asked); Save(w, dir, "dialog-tidy-" + tag, wide, h); }
                    Done(w);
                    // 1.1: the feeder - three pages in one go, one turned, one cropped; then the crop editor
                    Make(true, out c, out w); ((DemoNet)c.W.Net).FeederCaps = true; c.S.ScanSource = "feeder"; w.Go("scan");
                    Save(w, dir, "scan-feeder-empty-" + tag, wide, h);
                    c.StartScan(); c.TurnPage(2, 1); c.SetCrop(1, new Rect(0.08, 0.06, 0.84, 0.6)); w.Go("scan");
                    Save(w, dir, "scan-feeder-" + tag, wide, h); Save(w, dir, "scan-feeder-full-" + tag, wide, 0);
                    c.OpenEditor(1); w.Go("scan"); Save(w, dir, "scan-crop-" + tag, wide, h); Save(w, dir, "scan-crop-full-" + tag, wide, 0);
                    Done(w);
                    // 1.1: print - nothing yet, a PDF, photos 4 to a sheet, two-sided by hand waiting for the backs
                    Make(true, out c, out w); w.Go("print"); Save(w, dir, "print-empty-" + tag, wide, h); Done(w);
                    Make(true, out c, out w); c.UseDoc(Demo.Letter()); w.Go("print"); Save(w, dir, "print-pdf-" + tag, wide, h); Done(w);
                    Make(true, out c, out w); c.UseDoc(Demo.Photos()); c.PrintOption(o => { o.PerSheet = 4; o.Fit = "fill"; }); w.Go("print"); Save(w, dir, "print-photos-" + tag, wide, h);
                    c.PrintOption(o => { o.PerSheet = 2; o.Fit = "fit"; o.Grey = true; }); w.Go("print"); Save(w, dir, "print-photos-2-grey-" + tag, wide, h); Done(w);
                    Make(true, out c, out w); c.UseDoc(Demo.Letter()); c.PrintOption(o => { o.TwoSided = true; o.Copies = 2; }); c.PrintNow(); w.Go("print"); Save(w, dir, "print-backs-" + tag, wide, h); Save(w, dir, "print-backs-full-" + tag, wide, 0); Done(w);
                    // settings
                    Make(true, out c, out w); w.Go("settings"); Save(w, dir, "settings-" + tag, wide, h); Save(w, dir, "settings-full-" + tag, wide, 0); Done(w);
                }
            }
        }
        static void Save(MainWindow w, string dir, string name, double wide, double h) { Snap.Save(w, Path.Combine(dir, name + ".png"), wide, h); }
        static void Make(bool dup, out Controller c, out MainWindow w)
        {
            c = Demo.Make(dup);
            Demo.SeedInk(c.InkHist, Demo.Today); Demo.SeedHistory(c.PrintHist, Demo.Today);   // 1.1: a month of ink levels, a few printed jobs
            Demo.SeedPages(c.PageHist, Demo.Today);   // 1.5: four months of page counts
            c.S.Cleanings.Add(new CleanMark { Printer = Demo.HpCopy, At = Demo.Today.AddDays(-9).ToString("s") }); c.S.Cleanings.Add(new CleanMark { Printer = Demo.HpCopy, At = Demo.Today.AddDays(-9).AddMinutes(25).ToString("s"), Deep = true });
            c.Apply(c.Read());
            c.LastCheck = Demo.Today;
            w = new MainWindow(c); c.Win = w;
        }
        static void Done(MainWindow w) { w.ClosingForQuit = true; w.Close(); }
    }
}
