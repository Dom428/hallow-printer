// Hallow Printer 1.6 - the scan page's work: scanning (one page from the glass, everything in the feeder, or one page again in its
// place), pages kept on disk until they're saved (ScanStore16.cs), a removed or replaced page put back, straightening and cropping
// per page with a preview, saving - with searchable text when asked - and asking before unsaved pages go.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace HallowPrinter
{
    // the page removed or replaced last, for "Put it back"
    public class ScanUndo { public ScanPage Page, Instead; public int At; }

    public partial class Controller
    {
        public PageStore Store;            // null in --snap and most tests: pages stay in memory, nothing is written
        public bool SessionEnding;         // Windows is signing out: no question, the pages stay for next time
        public bool ScanBusy { get { return Scan.Scanning || Scan.Saving; } }
        void KeepPages() { if (Store != null) Store.Remember(Scan.Pages); }

        // ================================================================ scanning
        public string StartScan() { return StartScan(-1); }
        // again >= 0: scan that page once more, from the glass; the old scan stays until the new one is there
        public string StartScan(int again)
        {
            var sc = Scan.Current; if (sc == null) return "No scanner found.";
            if (Busy) return "busy";
            if (again >= Scan.Pages.Count) return "That page isn't there any more.";
            var old = again >= 0 ? Scan.Pages[again] : null;
            Scan.Scanning = true; Scan.Message = null; Scan.Saved = null; BusyWhat = "scanning"; Fire();
            int dpi = S.ScanDpi; bool color = S.ScanColor, straighten = S.ScanStraighten, crop = S.ScanCrop, feeder = FeederChosen && old == null;   // 1.1: the feeder
            if (sc.Caps != null && sc.Caps.Resolutions.Count > 0 && !sc.Caps.Resolutions.Contains(dpi)) dpi = sc.Caps.Resolutions.OrderBy(x => Math.Abs(x - dpi)).First();
            Background(() =>
            {
                string err = null; int came = 0; ScanPage last = null;
                // each page is kept the moment it arrives, so a jam at page 9 leaves the first 8
                Action<byte[]> got = jpeg =>
                {
                    var p = new ScanPage { Jpeg = jpeg, Dpi = dpi, Turn = old != null ? old.Turn : 0 }; p.Keep(Store);
                    try { ScanEdit.Auto(p, straighten, crop); } catch { p.Skew = 0; p.Crop = null; }   // a page that can't be tidied is kept as scanned
                    try { p.Thumb = ScanEdit.Preview(p, 420, true); } catch { }
                    came++; last = p;
                    OnUi(() => { TakePage(p, old); Fire(); });
                };
                try
                {
                    if (sc.Wia) { var j = W.Wia.Scan(sc.WiaId, dpi, color, out err); if (j != null) got(j); }
                    else
                    {
                        var req = new ScanRequest { Dpi = dpi, Color = color };
                        if (sc.Caps != null) { req.Width = sc.Caps.MaxWidth; req.Height = sc.Caps.MaxHeight; if (!sc.Caps.Color) req.Color = false; }
                        if (feeder)
                        {
                            req.Source = "Feeder";
                            if (sc.Caps.FeederWidth > 0) req.Width = sc.Caps.FeederWidth; if (sc.Caps.FeederHeight > 0) req.Height = sc.Caps.FeederHeight;
                        }
                        var adf = feeder ? Escl.FeederState(W.Net, sc.EsclBase) : null;
                        if (adf != null && adf.IndexOf("Empty", StringComparison.OrdinalIgnoreCase) >= 0) err = Escl.FeederEmpty;   // asked first: nothing starts
                        else Escl.Scan(W.Net, sc.EsclBase, req, null, got, out err);
                    }
                }
                catch (Exception e) { err = "The scan stopped: " + Crash.NoPaths(e.Message); }
                OnUi(() =>
                {
                    Scan.Scanning = false; BusyWhat = null;
                    var how = last != null ? ScanEdit.Words(last) : null; how = how == null ? "" : " (" + how + ")";
                    if (old != null) { var i = last == null ? Scan.Pages.IndexOf(old) : Scan.Pages.IndexOf(last); Scan.Message = came > 0 ? "Page " + (i + 1) + " was scanned again" + how + "." : (err ?? "Nothing came back.") + " Page " + (i + 1) + " is still the scan you had."; }
                    else if (feeder && came > 0) Scan.Message = (came == 1 ? "1 page" : came + " pages") + " came from the feeder" + (err != null ? ", then it stopped: " + err + " The pages so far are kept - scan the rest from the feeder again." : ".") + " Put them in order, turn or crop them, then save.";
                    else Scan.Message = err ?? (came == 0 ? "Nothing came back." : "Page " + Scan.Pages.Count + " scanned" + how + ". Put the next page on the glass and scan again, or save.");
                    Fire();
                });
            }, "scan");
            return null;
        }
        void TakePage(ScanPage p, ScanPage old)
        {
            int i = old == null ? -1 : Scan.Pages.IndexOf(old);
            if (i < 0) Scan.Pages.Add(p); else { Scan.Pages[i] = p; SetUndo(new ScanUndo { Page = old, At = i, Instead = p }); }
            KeepPages();
        }

        // ================================================================ pages: remove, put back, straighten, start over
        void SetUndo(ScanUndo u) { if (Scan.Undo != null) Scan.Undo.Page.Forget(); Scan.Undo = u; }
        public void RemovePage(int i)
        {
            if (ScanBusy || i < 0 || i >= Scan.Pages.Count) return;
            SetUndo(new ScanUndo { Page = Scan.Pages[i], At = i });
            Scan.Pages.RemoveAt(i); Scan.Message = "Page " + (i + 1) + " is removed.";
            if (EditPage == i) EditPage = -1; else if (EditPage > i) EditPage--;
            KeepPages(); Fire();
        }
        public void PutBack()
        {
            var u = Scan.Undo; if (u == null || ScanBusy) return;
            Scan.Undo = null; int i = u.Instead == null ? -1 : Scan.Pages.IndexOf(u.Instead);
            if (i >= 0) { Scan.Pages[i] = u.Page; u.Instead.Forget(); }
            else { i = Math.Min(u.At, Scan.Pages.Count); Scan.Pages.Insert(i, u.Page); if (EditPage >= i) EditPage++; }
            Scan.Message = "Page " + (i + 1) + " is back."; KeepPages(); Fire();
        }
        public void SetStraighten(int i, bool on)
        {
            if (ScanBusy || i < 0 || i >= Scan.Pages.Count) return;
            var p = Scan.Pages[i]; Scan.Message = null;
            try
            {
                if (!on) p.Skew = 0;
                else { ScanEdit.Auto(p, true, false); if (p.Skew == 0) Scan.Message = "This page is already straight (or has no lines of text to go by)."; }
            }
            catch { Scan.Message = "The page couldn't be read."; }
            Redraw(p); KeepPages(); Fire();
        }
        static void Redraw(ScanPage p) { try { p.Thumb = ScanEdit.Preview(p, 420, true); } catch { } }
        // forgets the pages and their files
        void DropPages()
        {
            foreach (var p in Scan.Pages) p.Forget();
            SetUndo(null); Scan.Pages.Clear(); EditPage = -1; KeepPages();
        }
        string NotSaved { get { return "The " + Fmt.Count(Scan.Pages.Count, "page") + " scanned so far " + (Scan.Pages.Count == 1 ? "isn't" : "aren't") + " saved yet and will be dropped."; } }
        public void ClearPages()
        {
            if (Scan.Pages.Count == 0 || ScanBusy) return;
            if (!Ask.Confirm(Win, "Start over?", NotSaved, "Start over", "Keep them", AskTone.Danger)) return;
            DropPages(); Scan.Message = null; Scan.Saved = null; Fire();
        }

        // ================================================================ leaving and coming back
        // the window's X and the tray's Quit: unsaved pages are asked about first. (Quitting for an update, a sign-out or a crash asks
        // nothing and drops nothing: the pages are back at the next start.)
        public void QuitAsking()
        {
            if (Scan.Pages.Count > 0 && !SessionEnding)
            {
                if (!Ask.Confirm(Win, "Quit without saving the scan?", NotSaved, "Drop them and quit", "Go back", AskTone.Danger)) { if (Win != null && !SnapMode) { Win.Go("scan"); Win.Bring(); } return; }
                DropPages();
            }
            Quit();
        }
        public void RestorePages()
        {
            if (Store == null) return;
            Background(() =>
            {
                var l = Store.Restore(); if (l.Count == 0) return;
                foreach (var p in l) Redraw(p);
                OnUi(() =>
                {
                    Scan.Pages.InsertRange(0, l); if (EditPage >= 0) EditPage += l.Count; KeepPages();
                    Scan.Message = (l.Count == 1 ? "1 page" : l.Count + " pages") + " from last time " + (l.Count == 1 ? "wasn't" : "weren't") + " saved yet - scan more, save, or start over.";
                    Message = "Scan: " + Scan.Message; Fire();
                });
            }, "scan pages");
        }

        // ================================================================ saving
        public string SaveScan()
        {
            if (Busy) return "busy";
            var pages = Scan.Pages.ToList(); string folder = S.ScansDir, format = S.ScanFormat, result = null; var now = Now();
            var ocr = format == "pdf" && S.ScanSearchable ? new PageReader(W.Ocr) : null;
            Scan.Saving = true; BusyWhat = "saving the scan"; EditPage = -1; Scan.Message = "Saving..."; Fire();
            Background(() =>
            {
                string err;
                var files = Scanning.Save(pages, folder, format, now, ocr, i => { if (!SnapMode) OnUi(() => { Scan.Message = (ocr != null ? "Reading and saving page " : "Saving page ") + (i + 1) + " of " + pages.Count + "..."; Fire(); }); }, out err);
                OnUi(() =>
                {
                    Scan.Saving = false; BusyWhat = null; result = err;
                    if (err != null) Scan.Message = err;   // every page is still here
                    else
                    {
                        Scan.Saved = files; Scan.Message = "Saved " + (files.Count == 1 ? Path.GetFileName(files[0]) : Fmt.Count(files.Count, "file")) + " in " + folder + "." + (ocr != null ? " " + ocr.Note : "");
                        DropPages();
                    }
                    Fire();
                });
            }, "save scan");
            return result;   // --snap and tests run it on the spot; the window gets the message when it's done
        }
    }
}