# Hallow Printer - roadmap

## 1.0 (this version)
- Printers: Win32_Printer / Win32_TCPIPPrinterPort / Win32_PrintJob through WMI; status in plain words; port kind and address;
  Make default, Test page, the printer's own page
- Duplicates: "(Copy n)" (and other languages, repeated), "(redirected n)" left alone, same driver + same address; keep the one
  that works (then default, fixed address over WSD, plain name); Clean up = remove the extra queues only (dialog first), rename the
  kept copy back to the plain name; lone "(Copy 1)" -> Tidy the name
- Ink and paper: hand-written IPP Get-Printer-Attributes over HTTP 631 (marker-*, printer-state-reasons, media-ready, collections
  skipped); SNMP v2c / v1 GET + GET-NEXT fallback (Printer-MIB supplies + colorants, hrPrinterDetectedErrorState); colour bars,
  tri-colour cartridges, low threshold
- Fix offline: hand-written mDNS / DNS-SD browse (one-shot query on every home network, PTR / SRV / TXT / A, compression), match
  rules, advice; new Standard TCP/IP port (old one kept), "Use printer offline" off, restart the Print Spooler, clear stuck jobs
- Admin: changes tried as the user first; the rest in one elevated copy (`--admin <plan> <result>`, plan checked against an
  allow-list)
- Queue: pause / resume / cancel jobs, pause / resume printer, cancel all
- Scan: eSCL (capabilities, ScanJobs, NextDocument with 503 retry), WIA for USB; multi-page session; hand-written PDF (DCTDecode,
  page = scan size), JPG, PNG; straighten (projection-profile skew) and crop to the content; never overwrites
- Tray: always on; quiet notices (ink, paper; offline optional), never during a game
- Family pipe, status.json (counts only), theme.json light / dark + accent, crash reports, its own updates from GitHub, --snap,
  160 tests with stand-ins (no real printer, spooler, network or admin)

## Not verified yet (needs the real printers)
- Against the real HP DeskJet 4100 series: its IPP answer (marker names / colours), its eSCL scanner (port, resource path, the
  JPEG it sends), RAW 9100 printing after a port change, and the "(Copy 1)" Clean up with the real spooler and admin prompt
- WMI on a real PC: job pause / resume / cancel rights for jobs of other accounts, Win32_TCPIPPrinterPort creation, RenamePrinter
- The real mDNS one-shot query across Wi-Fi / Ethernet adapters and Windows Firewall (inbound UDP replies to an ephemeral port)
- WIA (USB scanners) - no USB scanner was used
- The `Dom428/hallow-printer` repo for its own updates doesn't exist yet - its update check finds nothing until it does
- Tray notifications, the folder picker and the admin prompt by hand

## Next
- Hallow Hub card and Hallow Setup / Updates listing
- "Start with Windows in the tray" (HKCU Run, like Hallow Updates 1.3)
- WS-Discovery as a second way to find printers that don't speak mDNS
- Scanning from the document feeder (eSCL Feeder, several pages per job) and a crop box you can drag
- Ink history (how fast a cartridge goes) and a "buy" reminder without any shop link
- An IPP Everywhere queue ("Add with IPP") as an alternative to the TCP/IP port for driverless printers
