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
                    // settings
                    Make(true, out c, out w); w.Go("settings"); Save(w, dir, "settings-" + tag, wide, h); Save(w, dir, "settings-full-" + tag, wide, 0); Done(w);
                }
            }
        }
        static void Save(MainWindow w, string dir, string name, double wide, double h) { Snap.Save(w, Path.Combine(dir, name + ".png"), wide, h); }
        static void Make(bool dup, out Controller c, out MainWindow w)
        {
            c = Demo.Make(dup);
            c.Apply(c.Read());
            c.LastCheck = Demo.Today;
            w = new MainWindow(c); c.Win = w;
        }
        static void Done(MainWindow w) { w.ClosingForQuit = true; w.Close(); }
    }
}
