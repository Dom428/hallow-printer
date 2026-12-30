# Hallow Printer

The useful parts of a printer maker's app (HP Smart, Brother iPrint&Scan, Canon PRINT ...) - **without** the maker's app and
**without** an account. Your printers, their ink and paper, the print queue, "Printer offline" fixed, and scanning to PDF, all
from your own PC over your own home network.

It's part of the Hallow family: a window with a tray icon, light and dark looks with the Hallow accent, the family pipe,
`status.json` (counts and states only), crash reports that stay on this PC, and its own updates from GitHub that ask first.

## What's new in 1.7

- **A new look**: neutral black or clean white, rounder corners, the pages as icons in a slim bar on the left (hover for the name). Small numbers on the icons say what needs a look, as in the old tabs. Everything works as before; ink colours and what gets printed haven't changed.

## What's new in 1.6

- **Scan documents**: scan page after page and put them in order. New for each page: **Scan again** (the old scan stays until the new one has arrived) and **Put it back** after removing or replacing one. Pages wait as files in Hallow Printer's own folder until you save: when a page, the feeder or saving fails, the others are kept; after a crash or a restart they're back; quitting with unsaved pages asks first. Saving, **Start over** or **Drop them and quit** deletes those files.
- **Searchable PDF** (Scan > Save as PDF, off by default): Windows' own OCR reads the pages on this PC and invisible text goes behind the picture, so you can search the PDF and copy from it - on turned, straightened and cropped pages too, in every script Windows reads. Without an OCR language in Windows, or when a page can't be read, the PDF is saved without that text and Hallow Printer says so.
- **Straighten for each page** in the page's editor, with a preview (off by default, like Crop to the page). It now works on pages scanned sideways, and Crop to the page finds the paper on a dark or grey lid. The scan itself stays as it came until you save.
- Switches, tabs and option buttons work for screen readers and other accessibility tools.

## What's new in 1.5

- **Pages printed** on each printer's Ink and paper card: a bar per day or per week over the last 30 days, 90 days or a year, from the printer's own page counter - IPP `printer-impressions-completed` (or `printer-media-sheets-completed`, and the `monochrome` / `full-color` split of `printer-impressions-completed-col`), SNMP `prtMarkerLifeCount`, or for HP printers that report neither their own usage page (`/DevMgmt/ProductUsageDyn.xml`, one read-only GET). Each look keeps the counter in `page-history.json` (this PC only; a reading when it changed or every 6 hours, at most 2000 / 400 days per printer). New cartridges (the ink level jumping up) and the cleanings Hallow Printer ran are marked on the same time line. A counter that goes down or jumps impossibly far starts again from there (it never counts as pages, and the chart marks it); pages between readings days apart (the PC was off) are spread evenly over those days and drawn lighter.
- **Pages per cartridge** under each cartridge: pages printed since it went in (black: every page; colour: the colour pages when the printer counts them separately, else every page) and **about N pages left at this rate (estimate)** - pages per point of ink so far x the points left, with how many weeks that is at your recent pace. "Not enough history yet" until there are 3 readings over 3 days on that cartridge and its level has dropped 5 points. Before a cartridge change has been seen it says "at least N pages (counted since ...)".
- `status.json` adds `pagesLast30` (a count over all printers). Forget the ink history (Settings) forgets the page counts too; the ink history switch covers both.

## What's new in 1.4

- **"How did the page come out?"** on the Ink and paper card for 2 hours after a print quality report or a cleaning finishes: Black faint or missing / Colour faint or missing / Looks fine. The answer marks those cartridges (settings.json: the printer's ink-history key, the cartridge's name, when - this PC only; status.json only gets `suppliesSuspect`, a count). A marked cartridge shows "Printed faint or nothing ... probably empty or dried out, whatever its level says" with **It's fixed**; a new cartridge clears it by itself (ink history sees the level jump after the mark). Black is told apart by whole words in the name ("black ink", "Black Cartridge" - not the "tri" inside "cartridge") or a single #000000 colour.

## What's new in 1.3

- **Print quality report** on the Ink and paper card: `pqDiagnosticsPage`, the third internal job HP printers list at `/DevMgmt/InternalPrintCap.xml`, sent and followed exactly like a cleaning (asks first, not while out of paper). When it's out, Hallow Printer says how to read it: black missing = the black cartridge, a colour block missing = the tri-colour one, all solid = the printer is fine.
- **Cleaning history**: each cleaning is kept in settings.json (printer, time, normal / deeper - at most 50, this PC only). The card shows "Last cleaned ...", and from two cleanings in seven days a notice says the cartridge is probably empty or dried out (its level is only the printer's estimate) and points to the quality report; the third cleaning's question and result say so too.
- **Fixed: a crash on quit** (Close to tray off): Quit ran while WPF was still closing the window.

## What's new in 1.2

- **Clean print head** and **Deeper clean** on the Ink and paper card, for HP printers that offer them over the network: the printer lists the internal jobs it takes at `/DevMgmt/InternalPrintCap.xml` (HP's LEDM - what the printer's own page uses; no sign-in, no HP account), and only `cleaningPage` / `cleaningPageLevel2` are ever sent, as a POST to the job address it lists. Hallow Printer asks first, waits while the printer is out of paper or jammed (a cleaning ends with a test page), follows the job (`j:JobState`: Processing -> Completed, or Canceled / ProcessingError) and says when it's done. The list is asked once per printer, and only of HP printers.
- **Out of paper sooner**: while a job waits in Windows' queue (the 20-second queue read, which now runs even with print history off), the printers with jobs are asked again over IPP / SNMP - no network search - so "out of paper", a jam or an open door shows within moments instead of at the next 30-minute look.

## What's new in 1.1

- **Print anything** - drag a PDF or pictures onto the window (or **Print...** in the menu and the tray) and see every sheet before
  it prints. Copies, pages ("1-3, 5"), colour or greyscale, fit / fill / actual size, Letter or A4, and photo layouts with 1, 2 or
  4 pictures per sheet. PDFs are drawn by Windows' own PDF reader; phone photos are turned the right way up. Printing goes through
  Windows' own print path to the printer you choose (the default first; a duplicate queue isn't offered).
- **Two-sided by hand** - for printers without duplex: the fronts print first, then **Print the backs** after you turn the stack
  over (last page first, or first page first - Settings). Blank backs are added where needed, so the pages line up; every copy starts
  on a fresh sheet.
- **Scanning from the document feeder** (eSCL Feeder): one press scans every page in the feeder; an empty feeder is said plainly.
  **Scan another page** adds more from the glass. Every page can be moved earlier / later, turned and cropped with a **crop box you
  drag** (or move with the arrow keys; Shift = bigger steps). Saving still makes one multi-page PDF.
- **Ink history** - each look at the printer keeps the levels (on this PC). The Ink page shows how fast each cartridge goes
  ("about 7% a week"), roughly when it runs out ("runs out around 18 Dec"), and **Buy soon** when that's within your reminder time
  (14 days by default) - one quiet tray notice, **no shop and no link**. A new cartridge is noticed by its level jumping up.
- **Print history** - what printed, when, on which printer and how many pages (jobs from any app, seen in Windows' queue, and
  Hallow Printer's own). Kept on this PC only, at most a year; **Clear history** in Settings.
- **Tidy up printers** - one button removes every duplicate queue ("(Copy 1)", WSD twins) at once. The dialog lists every queue
  that goes and the one that stays for each printer; nothing happens without your OK, and the working queue is never removed.
- **Start with Windows in the tray** (Settings, off by default) - starts quietly in the tray at sign-in, with the low-ink, buy-soon
  and (if you switch it on) printer-offline notices. One value in your own startup list, removed again by the switch or uninstall.
- **WS-Discovery** - a second way to find printers on the network, for printers that don't announce themselves over mDNS (most
  Windows "WSD" printers). Settings > Network can switch it off.

## What's new in 1.0

- First release: Printers (every printer Windows knows, its state in plain words, the default printer, duplicate queues with a
  safe Clean up), Ink and paper (straight from the printer over IPP or SNMP), Fix offline (find the printer on the network again,
  point Windows at its address, restart the Print Spooler, clear stuck jobs), the print queue, scanning over the network (eSCL) or
  USB (WIA) to one PDF or JPG / PNG, quiet low-ink notices in the tray, the family pipe and `status.json`.

## What it does

- **Printers** - every printer Windows has, with what it's doing in plain words ("Ready", "Out of paper", "Offline - Windows
  can't reach it", "Set to *Use printer offline* in Windows") and how it's connected (Standard TCP/IP with its address, WSD, IPP,
  USB). For each: **Make default**, **Test page** (Windows' own), **Open the printer's own page**, **Fix**, its queue.
  - **Duplicates** - the classic cause of "offline": Windows added the same printer twice ("HP DeskJet 4100 series (Copy 1)"), or
    keeps a WSD twin of a TCP/IP queue, or an offline ghost. Hallow Printer groups them (same name without "(Copy n)" and the same
    driver, or the same address), picks the one that **works** to keep (then the default, then a fixed address over WSD), and
    **Clean up** removes only the extra print queues - after a dialog that lists exactly what goes and what stays. The driver, the
    port and the printer itself are never touched; nothing on your PC is deleted. When the copy is kept and the original removed,
    the copy gets its plain name back. A "(Copy 1)" whose original is already gone only gets an offer to tidy its name.
  - **On the network, not in Windows** - printers that answer on the network but aren't set up in Windows yet (with a link to
    Windows' own Add device, which sets them up without vendor software).
- **Ink and paper** - asked straight from each printer: **IPP** Get-Printer-Attributes (port 631: `marker-names`, `marker-levels`,
  `marker-colors`, `printer-state-reasons`, `media-ready`), and when a printer doesn't answer IPP, **SNMP** (the Printer-MIB supplies
  table: level / max capacity, colorant names, and the error bits). Levels show as bars in the ink's own colours (a tri-colour
  cartridge as cyan / magenta / yellow), with "low" from your threshold (15% by default) or the printer's own. Out of paper, a jam
  or an open door is shown in plain words.
- **Fix offline** (one printer) - shows what Windows says, then looks for the printer on the network (mDNS / Bonjour: `_ipp._tcp`,
  `_ipps._tcp`, `_uscan._tcp`, `_pdl-datastream._tcp`, `_printer._tcp`), matches it (the port's address or host name, then the network
  name in the queue's name - e.g. `hp4a2b9c (...)` <-> `HP4A2B9C.local` - then the model when only one device has it), asks the
  printer how it is, and says what to do:
  - **The printer's address changed** (the router gave it a new one): **Point Windows at <new address>** - a new Standard TCP/IP
    port at that address (RAW 9100, or LPR 515 for printers that only offer that). The old port stays, so you can switch back in
    the printer's properties (Ports tab).
  - **A WSD queue** (Windows found it "automatically" and loses it when the printer sleeps or moves): the same offer - a steady
    Standard TCP/IP port at the address it has now.
  - **Use printer offline** turned on in Windows: turn it off.
  - **Restart the Print Spooler** (waiting jobs stay), and **Clear stuck jobs** (stops the spooler, deletes the waiting jobs' spool
    files `*.SPL` / `*.SHD` in Windows' own spool folder - the dialog says they're deleted for good - and starts it again).
  - Not found on the network: it says so and changes nothing.
- **Print queue** - the jobs of every printer: document, pages, size, when it was sent, its state in plain words. **Pause** /
  **Resume** / **Cancel job** (asks first), **Pause printer** / **Resume printer**, **Cancel all** (asks first).
- **Scan** - network scanners over **eSCL** ("AirScan" / Mopria scan - most all-in-ones since ~2014: HP, Brother, Canon, Epson ...):
  `ScannerCapabilities`, `POST ScanJobs`, `NextDocument`. USB scanners through **WIA**, Windows' own scanning. Resolution, colour or
  greyscale, then **Scan** - scan as many pages as you like, they show in the preview, and **Save** makes one PDF of all of them (or
  one JPG / PNG per page) in `Pictures\Scans` (or a folder you pick). Optional **Searchable PDF** (Windows' OCR, on this PC),
  **Straighten the page** (finds the tilt of the text lines, -6..6 degrees, and turns the page back) and **Crop to the page** (cuts
  the lid around the paper, or around what's on the page). Saving never overwrites: a taken name gets " (2)".
- **Tray** - always there while it runs: Open / Ink and paper / Print queue / Scan / Check now / Quit. It looks at the printers
  every 30 minutes (read only) and says each new thing once - ink low or empty, out of paper or a jam (and, if you switch it on,
  a printer going offline) - as one quiet notification, **never while a game runs** (it waits until the game ends). Closing the
  window keeps it in the tray (Settings).

## Safe by design

- **Asks first.** Every change - Clean up, a new port, "Use printer offline" off, restarting the spooler, clearing jobs, cancelling
  a job, a test page - shows Hallow Printer's own dialog first, with what exactly happens. Things that remove something are red,
  and the safe choice has the focus.
- **One admin prompt, only when Windows needs it.** Changes are tried as you first; the ones Windows only allows an administrator
  (removing a queue, a new port, the spooler) go together through **one** Windows admin prompt: Hallow Printer starts one copy of
  itself as `HallowPrinter.exe --admin <plan> <result>`. The plan (the list of steps) is on that command line itself, so nothing
  can change it on the way, and the admin copy checks every step against a short list (known kinds of change only, sane printer
  names, home-network addresses only) before doing it. It shows no window and exits.
- **Cleaning** is the one thing Hallow Printer starts on a printer itself (HP, when you click it and say yes): it uses a little ink and prints a test page; nothing on the printer is changed.
- **Never**: removing a driver, a port or a printer you didn't confirm; deleting anything of yours; SNMP SET (it only reads);
  talking to anything outside your home network except its own update check (GitHub).
- **Network fence.** HTTP and SNMP go only to private addresses (192.168.x.x, 10.x.x.x, 172.16-31.x.x, 169.254.x.x) and home
  names (`.local`, single words) - never through a proxy. A printer's own self-made https certificate is accepted for those
  addresses only.

## Privacy

No account, no cloud, no telemetry. Everything stays on this PC and your home network. Other Hallow apps (Hallow Hub ...) only
see counts and states through the family pipe and `status.json` - how many printers, how many offline, low on ink, jobs waiting -
never a printer's name, model or address, a document name or an account.

## Limits

- **HP+ and Instant Ink printers**: Hallow Printer only reads them, like any other printer. It never changes a printer's
  settings, cartridges or subscription, and it can't (and doesn't try to) get around anything HP+ requires.
- **Vendor-only things stay in the printer's own page** (Open the printer's own page): firmware updates, Wi-Fi setup, cartridge
  setup and alignment, cleaning, Web Services / ePrint, eco settings.
- A printer has to speak IPP or SNMP for its ink levels (almost all network printers do; some ship with SNMP off, or only answer
  IPP over https). USB printers don't tell Windows their ink levels.
- A Standard TCP/IP port uses RAW 9100 (or LPR); nearly every network printer takes that. If one doesn't, switch back to the old
  port in the printer's properties (Ports tab) - it's kept for exactly that.
- Scanning: the document feeder is one-sided (a two-sided feeder scans the fronts only). The feeder works over eSCL; WIA (USB)
  scans from the glass and depends on the scanner's own Windows driver.
- Searchable PDFs are as good as Windows' OCR: it reads the languages installed in Windows (Settings > Time & language > Language &
  region), and handwriting or faint print may be missed. The picture of the page is always complete.
- Finding printers uses mDNS (Bonjour) and WS-Discovery. Printers that answer neither can be added by address in Settings > Network.
- Printing: PDFs and pictures (JPG, PNG, BMP, GIF, TIFF). Password-protected PDFs aren't opened. Two-sided printing is by hand;
  a printer's own duplex unit isn't used. Ink history and "runs out around" are estimates from the levels the printer reports
  (which are often in steps of 10%).

## Install

1. Right-click the zip > Properties > tick "Unblock" > OK.
2. Right-click the zip > Extract All.
3. Double-click `INSTALL.bat` (no admin needed). It installs to `%LOCALAPPDATA%\Programs\Hallow Printer` with Start menu and
   Desktop shortcuts and an entry in Windows Settings > Apps.

Uninstall: Windows Settings > Apps > Hallow Printer > Uninstall. Your printers and your saved scans stay.

## Command line and the family

```
HallowPrinter.exe                    the window (and the tray icon; a second start brings the first one up)
HallowPrinter.exe --tray             just the tray icon at start
HallowPrinter.exe --cmd <line>       a family-pipe command: ping / status / open [printers|ink|queue|scan|print|settings] / check / menu / invoke <id> / quit
HallowPrinter.exe --snap <folder>    PNGs of every screen in dark and light from made-up printers (developers)
```

- Pipe: `HallowFamily.Printer.<user>` (this Windows user only, never over the network).
- `%APPDATA%\HallowPrinter\status.json`: `printers`, `offline`, `problems`, `defaultSet`, `duplicates`, `suppliesLow`,
  `suppliesEmpty`, `paperOut`, `jobs`, `stuckJobs`, `networkDevices`, `scanners`, `scanPages`, `checking`, `lastCheck`, `alerts`,
  `busy`, `gameRunning`, `trayMode`, `look`, `lastCrash`; 1.1 adds `startWithWindows`, `buySoon`, `wsdDevices`, `printHistory`,
  `pagesThisWeek` (counts only - never a document or cartridge name); 1.4 adds `suppliesSuspect`; 1.5 adds `pagesLast30`.
- Start with Windows: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `HallowPrinter` = `"<exe>" --tray`.
- Kept on this PC: `%APPDATA%\HallowPrinter\ink-history.json`, `print-history.json` and (1.5) `page-history.json`; (1.6) `scan-pages\` holds
  scanned pages only until they're saved or dropped.
- Look: `%APPDATA%\Hallow\theme.json` (light / dark / system and the Hallow accent), or Settings > Window and look. The app's own
  accent is cyan.

## Building

C# 5 / .NET Framework 4.8 WPF with the compiler that ships with Windows - nothing to install:

```
.\build.ps1           HallowPrinter.exe
.\build.ps1 -Tests    also tests\PrinterTests.exe
```

The tests never touch a real printer, the real Print Spooler or the real network, and never ask for admin. They run against
stand-ins in their own process: a fake IPP / eSCL printer (HTTP on 127.0.0.1), a fake SNMP agent and fake mDNS printers (UDP on
127.0.0.1), and a fake list of Windows printers and queues. In test mode (`HALLOW_PRINTER_TESTDIR`) the real parts list no
printers, refuse every change and only talk to 127.0.0.1.

The IPP, SNMP (BER), mDNS / DNS-SD, eSCL and PDF code is written by hand in `src\` - no libraries.

Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0) - see `FontAwesome-LICENSE.txt`.
