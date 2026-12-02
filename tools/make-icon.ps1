# Draws src\hallow.ico (the app icon): a small printer with a sheet coming out and three ink dots, in cyan on the Hallow dark tile.
# Run once; the .ico is committed.
Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
function RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, 2 * $r, 2 * $r, 180, 90); $p.AddArc($x + $w - 2 * $r, $y, 2 * $r, 2 * $r, 270, 90)
    $p.AddArc($x + $w - 2 * $r, $y + $h - 2 * $r, 2 * $r, 2 * $r, 0, 90); $p.AddArc($x, $y + $h - 2 * $r, 2 * $r, 2 * $r, 90, 90); $p.CloseFigure(); $p
}
$pngs = foreach ($s in $sizes) {
    $b = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.Clear([Drawing.Color]::Transparent)
    $w = [single]($s - 1)
    $dark = [Drawing.Color]::FromArgb(0x21, 0x1B, 0x2A)
    $g.FillPath((New-Object Drawing.SolidBrush $dark), (RoundRect 0 0 $w $w ([single]($s * 0.22))))
    $cyan = [Drawing.Color]::FromArgb(0x36, 0xC5, 0xF0); $paper = [Drawing.Color]::FromArgb(0xEC, 0xE8, 0xF4)
    $mag = [Drawing.Color]::FromArgb(0xF0, 0x5A, 0xB4); $yel = [Drawing.Color]::FromArgb(0xF2, 0xC1, 0x4E)
    # the sheet going in at the top
    $g.FillPath((New-Object Drawing.SolidBrush $paper), (RoundRect ([single]($s * 0.32)) ([single]($s * 0.14)) ([single]($s * 0.36)) ([single]($s * 0.30)) ([single][Math]::Max(0.5, $s * 0.03))))
    # the printer body
    $g.FillPath((New-Object Drawing.SolidBrush $cyan), (RoundRect ([single]($s * 0.16)) ([single]($s * 0.38)) ([single]($s * 0.68)) ([single]($s * 0.30)) ([single]($s * 0.08))))
    # the printed sheet coming out
    $g.FillPath((New-Object Drawing.SolidBrush $paper), (RoundRect ([single]($s * 0.30)) ([single]($s * 0.58)) ([single]($s * 0.40)) ([single]($s * 0.26)) ([single][Math]::Max(0.5, $s * 0.03))))
    if ($s -ge 24) {
        $d = [single][Math]::Max(2, $s * 0.07); $y = [single]($s * 0.69)
        $g.FillEllipse((New-Object Drawing.SolidBrush $cyan), [single]($s * 0.36), $y, $d, $d)
        $g.FillEllipse((New-Object Drawing.SolidBrush $mag), [single]($s * 0.465), $y, $d, $d)
        $g.FillEllipse((New-Object Drawing.SolidBrush $yel), [single]($s * 0.57), $y, $d, $d)
    }
    $g.Dispose(); $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , $ms.ToArray()
}
$out = New-Object IO.MemoryStream; $bw = New-Object IO.BinaryWriter $out
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$off = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $bw.Write([byte]($s % 256)); $bw.Write([byte]($s % 256)); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$off); $off += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$dest = Join-Path $PSScriptRoot '..\src\hallow.ico'
[IO.File]::WriteAllBytes($dest, $out.ToArray())
"Wrote $dest"
