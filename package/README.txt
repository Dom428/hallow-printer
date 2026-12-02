HALLOW PRINTER 1.0 - your printers, ink, print queue and scanning - no vendor app, no account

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
- SCAN: network scanners (eSCL / AirScan) or USB (Windows' own scanning). Several pages become one PDF. Optional straighten and
  crop. Saved in Pictures\Scans (or a folder you pick); never overwrites.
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
