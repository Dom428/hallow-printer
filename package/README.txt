HALLOW PRINTER 1.7 - your printers, ink, print queue and scanning - no vendor app, no account

WHAT'S NEW IN 1.7
- A NEW LOOK: neutral black or clean white, rounder corners, the pages as icons in a slim bar on the left (hover for the name).

WHAT'S NEW IN 1.6
- SCAN DOCUMENTS: scan page after page, put them in order, and SCAN AGAIN just the page that went wrong. PUT IT BACK brings
  back a page you removed. Pages that aren't saved yet survive a failed scan, a crash or a restart, and Hallow Printer asks
  before it quits without saving them.
- SEARCHABLE PDF: switch it on under Save as PDF, and you can search the PDF and copy text from it. Windows reads the text on
  this PC; nothing is sent anywhere. If Windows can't read a page, it's saved without text and Hallow Printer says so.
- STRAIGHTEN one page at a time, with a preview. Crop to the page now finds the paper on a dark or grey lid too.
- Switches, tabs and option buttons work for screen readers and other accessibility tools.

WHAT'S NEW IN 1.5
- PAGES PRINTED: a chart on each printer's Ink and paper card - pages per day or per week over the last 30 days, 90 days
  or a year, from the printer's own page counter (kept on this PC at each look). New cartridges and the cleanings Hallow
  Printer ran are marked on the same time line; days the PC was off are spread out and drawn lighter.
- PAGES PER CARTRIDGE: under each cartridge, how many pages it has printed since it went in (colour pages for a colour
  cartridge when the printer counts them) and an estimate of the pages left at the rate it has gone - or "not enough
  history yet" until there are a few readings over a few days.

WHAT'S NEW IN 1.4
- HOW DID THE PAGE COME OUT? After a print quality report or a cleaning, the Ink and paper card asks: Black faint or
  missing / Colour faint or missing / Looks fine. A cartridge you saw print faint gets a plain warning - probably empty or
  dried out, whatever its level says (a printer only estimates it) - until a new cartridge is noticed or you click It's fixed.

WHAT'S NEW IN 1.3
- PRINT QUALITY REPORT: one button on the Ink and paper card (HP printers that offer it). The printer prints its own
  page of black text and colour blocks; whatever is missing or faded shows which cartridge is the problem.
- CLEANING HISTORY: "Last cleaned ..." on the card, and after two or three cleanings in a week Hallow Printer says plainly
  that another cleaning won't help - the cartridge is probably empty or dried out, whatever its level says.
- Fixed: closing the window (with Close to tray off) could crash instead of quitting.

WHAT'S NEW IN 1.2
- CLEAN PRINT HEAD: faded pages or gaps in the text? Ink and paper > Clean print head (or Deeper clean when a normal
  one didn't clear them) - for HP printers that offer it over the network, no HP app and no sign-in. It asks first,
  waits while the printer is out of paper, and tells you when the test page is done.
- OUT OF PAPER SOONER: while something waits to print, Hallow Printer asks the printer every 20 seconds, so "out of paper"
  or a jam shows within moments (it used to wait for the 30-minute look).

WHAT'S NEW IN 1.1
- PRINT ANYTHING: drag a PDF or pictures onto the window (or Print...) and see every sheet first. Copies, pages, colour or
  greyscale, fit / fill / actual size, 1, 2 or 4 photos per sheet. TWO-SIDED BY HAND for printers without duplex.
- SCAN: the document feeder (all pages in one go), Scan another page from the glass, move / turn / crop each page with a crop
  box you drag, one multi-page PDF.
- INK HISTORY: how fast each cartridge goes, "runs out around <date>" and a BUY SOON reminder - no shop, no links.
- PRINT HISTORY: what printed, when and how many pages - kept on this PC only.
- TIDY UP PRINTERS: removes every duplicate queue at once, after a dialog that lists what goes and what stays.
- START WITH WINDOWS in the tray (Settings, off by default) with low-ink and printer-offline notices.
- WS-DISCOVERY: finds printers that don't announce themselves over Bonjour.

WHAT'S NEW IN 1.0
- First release: every printer Windows knows in plain words, duplicate queues ("(Copy 1)") cleaned up safely, ink and paper
  straight from the printer, "Printer offline" fixed, the print queue, scanning to PDF / JPG / PNG, quiet low-ink notices.

HOW TO INSTALL
1. Right-click the zip > Properties > tick "Unblock" > OK
2. Right-click the zip > Extract All
3. Double-click INSTALL.bat (no admin needed)

WHAT IT DOES
- PRINTERS: every printer with its state in plain words and how it's connected. Make default, test page, the printer's own page.
  DUPLICATES ("HP ... (Copy 1)", WSD twins, offline ghosts) are found; CLEAN UP keeps the one that works and removes only the
  extra print queues - after a dialog. Drivers, ports and the printer itself are never touched.
- INK AND PAPER: straight from the printer over your home network (IPP, or SNMP) - levels as coloured bars, out of paper, jams.
- FIX OFFLINE: finds the printer on the network again (Bonjour / mDNS), and if its address changed points Windows at the new one
  (a new Standard TCP/IP port; the old one stays). Also: turn off "Use printer offline", restart the Print Spooler, clear stuck
  jobs. Windows asks for admin once when a change needs it.
- PRINT QUEUE: pause, resume and cancel jobs; pause a printer; cancel all.
- SCAN: network scanners (eSCL / AirScan) or USB (Windows' own scanning). Several pages become one PDF. Optional searchable text,
  straighten and crop. Saved in Pictures\Scans (or a folder you pick); never overwrites.
- TRAY: one quiet notice for low ink or no paper - never during a game.

PRIVACY
No account, no cloud. Everything stays on this PC and your home network. Other Hallow apps only see counts - never a printer's
name or address, or a document.

LIMITS
HP+ / Instant Ink printers are only read, never changed. Firmware, Wi-Fi setup, cartridge setup and cleaning stay in the
printer's own page ("Open the printer's own page").

UNINSTALL
Windows Settings > Apps > Hallow Printer > Uninstall. Your printers and saved scans stay.

Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0) - see FontAwesome-LICENSE.txt.
