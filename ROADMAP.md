# Hallow Printer - roadmap

## 1.1
- Start with Windows in the tray (HKCU Run `HallowPrinter` = `"<exe>" --tray`, like Hallow Updates 1.3; off by default), with the
  low-ink / buy-soon / offline tray notices
- Ink history: levels kept per printer + supply (a sample when it changes or every 6 h, at most 400 / a year), a jump of 15+ points
  = a new cartridge; least-squares pace since the last change, "runs out around <date>", Buy soon (low, or within 3-60 days,
  14 by default) as a chip and one tray notice - no shop links
- Scanning: eSCL Feeder (Adf caps, all pages in one job, 409 / AdfEmpty = "the feeder is empty"); move pages earlier / later, turn
  in quarter turns, crop box you drag or move with the keys, Crop to the page per page; turned / cropped pages re-encoded on save,
  untouched pages saved as scanned
- Print: drop a PDF or pictures (or Print...), preview of every sheet; copies, pages, colour / greyscale, fit / fill / actual,
  Letter / A4, 1 / 2 / 4 per sheet; Windows.Data.Pdf for PDFs, EXIF orientation for photos; System.Printing + XPS to the chosen
  queue; manual two-sided (fronts, then backs reversed or not, blanks to line up, every copy on a fresh sheet); asks first above 40
  sheets
- Tidy up printers: every duplicate group in one dialog (Remove / Keep listed per printer), one admin prompt, never removes a kept
  queue
- Print history: jobs seen leaving Windows' queue (printed / cancelled / didn't finish, pages) and Hallow Printer's own; at most
  1000 / a year; status.json counts only
- WS-Discovery: Probe for wprt:PrintDeviceType on 239.255.255.250:3702 per home interface, ProbeMatches (DTD refused, RelatesTo
  checked), WS-Transfer Get for model / name / page, merged with mDNS by address or UUID
- 332 tests with stand-ins (fake eSCL / IPP / WSD on 127.0.0.1, fake spooler, fake print output, the Run key as a file)

## 1.0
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
- 1.1: real printing through System.Printing / XPS on the HP DeskJet 4100 (paper size, margins, greyscale), the manual two-sided
  orientation on the real printer, the real WS-Discovery multicast and the DeskJet's WSD metadata, the eSCL feeder on a real
  scanner with a feeder, the Run key in the real registry, drag-drop and the Print... file picker by hand, Windows' PDF reader on
  other PCs
- Against the real HP DeskJet 4100 series: its IPP answer (marker names / colours), its eSCL scanner (port, resource path, the
  JPEG it sends), RAW 9100 printing after a port change, and the "(Copy 1)" Clean up with the real spooler and admin prompt
- WMI on a real PC: job pause / resume / cancel rights for jobs of other accounts, Win32_TCPIPPrinterPort creation, RenamePrinter
- The real mDNS one-shot query across Wi-Fi / Ethernet adapters and Windows Firewall (inbound UDP replies to an ephemeral port)
- WIA (USB scanners) - no USB scanner was used
- The `Dom428/hallow-printer` repo for its own updates doesn't exist yet - its update check finds nothing until it does
- Tray notifications, the folder picker and the admin prompt by hand

## 1.2 - done
- Clean print head / Deeper clean (HP LEDM `InternalPrintDyn`, asked once per printer, followed to Completed), not while out of paper
- The quick paper check: printers with waiting jobs asked every 20 s (IPP / SNMP only)
- Not tried on a real printer by the tests (DemoNet answers in memory); checked by hand on a DeskJet 4100: `InternalPrintCap.xml` lists both cleanings

## 1.3 - done
- Print quality report (`pqDiagnosticsPage`), cleaning history and the "it's the cartridge" hint, the quit crash
- Checked by hand on a DeskJet 4100 (12-20): `pqDiagnosticsPage` prints; the black cartridge printed nothing on it while reporting 20%

## 1.4 - done
- "How did the page come out?" and cartridges that print faint whatever their level says (from the DeskJet's black on 12-20)

## Next
- Two-sided feeder scanning (AdfDuplex) and the printer's own duplex unit when it has one
- ~~Print history per printer as a small chart; pages per cartridge~~ - done in 1.5
- ~~Hallow Hub card and Hallow Setup / Updates listing~~ - done (Hub 2.42 card, Setup lists it)
- An IPP Everywhere queue ("Add with IPP") as an alternative to the TCP/IP port for driverless printers

## 1.5 - done
- Pages printed per printer as a chart (per day / week, 30 / 90 / 365 days) from the printer's page counter: IPP
  `printer-impressions-completed` / `-col` / `printer-media-sheets-completed`, SNMP `prtMarkerLifeCount`, HP LEDM
  `ProductUsageDyn.xml`; readings kept in `page-history.json`; counter resets and impossible jumps never count as pages, gaps
  spread evenly; new cartridges and cleanings on the same time line
- Pages per cartridge since it went in (colour pages for the colour cartridge when counted separately) and pages left at this
  rate (an estimate; "not enough history yet" below 3 readings / 3 days / a 5-point drop); `pagesLast30` in status.json
- Not verified yet (needs the real printers): which counter the DeskJet 4100 actually answers (IPP impressions or
  `ProductUsageDyn.xml`, and whether its PrinterSubunit has Monochrome / ColorImpressions), the Brother's SNMP counter unit,
  and how well "pages left" matches a real cartridge (levels in 10% steps make early estimates rough)

## 1.6 - done
- Scan documents: pages kept as files in `scan-pages` until saved or dropped (back after a crash, with order and edits), Scan again
  for one page, Put it back, asks before quitting with unsaved pages; a feeder that stops midway or a failed save loses nothing
- Searchable PDF: Windows.Media.Ocr on this PC, invisible text (Type0 / Identity-H, an empty embedded font, ToUnicode) in line with
  the picture on turned, straightened, cropped and crooked pages; saved without text, and said so, when Windows can't read it
- Straighten per page with a preview, also on pages scanned sideways; Crop to the page finds the paper on a dark or grey lid; one
  page in memory at a time (600 dpi A4 colour)
- Switches, tabs and option buttons work for screen readers and other accessibility tools
- Not verified yet: all of this with a real scanner (the lid's real grey, a real feeder jam, 600 dpi pages from the DeskJet), OCR in
  other languages than English, and searching / copying by hand in Adobe Reader and browsers

## 1.7 - done
- A new look (Graphite): neutral black or clean white, rounder corners, the pages as icons in a slim bar on the left (`Rail.cs`)
