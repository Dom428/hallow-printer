# Builds HallowPrinter.exe with the C# compiler that ships with Windows (.NET Framework 4.8, C# 5) - nothing to install.
#   .\build.ps1          the app
#   .\build.ps1 -Tests   also tests\PrinterTests.exe. The tests run everything against stand-ins in their own process: a fake IPP / eSCL
#                        printer (HTTP on 127.0.0.1), a fake SNMP responder (UDP on 127.0.0.1), fake mDNS answers (UDP on 127.0.0.1) and
#                        a fake list of Windows printers and queues. No real printer, no real spooler, no admin prompt, no network.
param([switch]$Tests)
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fw\WPF"
$src = Join-Path $PSScriptRoot 'src'
$out = Join-Path $PSScriptRoot 'HallowPrinter.exe'
$refs = "$wpf\PresentationFramework.dll", "$wpf\PresentationCore.dll", "$wpf\WindowsBase.dll", "$wpf\UIAutomationProvider.dll", "$wpf\UIAutomationTypes.dll", "$fw\System.Xaml.dll", "$fw\System.Xml.dll",
    "$fw\System.Drawing.dll", "$fw\System.Runtime.Serialization.dll", "$fw\System.Core.dll", "$fw\Microsoft.CSharp.dll", "$fw\System.Management.dll",
    "$fw\System.ServiceProcess.dll", "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll", "$fw\System.Web.Extensions.dll", "$fw\System.Windows.Forms.dll",
    # 1.1: printing (Windows' own print path) and Windows' own PDF renderer (Windows.Data.Pdf, part of Windows 10 / 11)
    "$wpf\ReachFramework.dll", "$wpf\System.Printing.dll", "$fw\System.Runtime.dll", "$fw\System.Runtime.WindowsRuntime.dll",
    "$env:WINDIR\System32\WinMetadata\Windows.Data.winmd", "$env:WINDIR\System32\WinMetadata\Windows.Storage.winmd", "$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd",
    # 1.6: Windows' own OCR (Windows.Media.Ocr)
    "$env:WINDIR\System32\WinMetadata\Windows.Media.winmd", "$env:WINDIR\System32\WinMetadata\Windows.Graphics.winmd", "$env:WINDIR\System32\WinMetadata\Windows.Globalization.winmd"
# app.manifest: per-monitor DPI aware v2, runs as the user (asInvoker); the admin changes go through one elevated copy (Admin.cs)
$common = @('/nologo', '/optimize+', '/langversion:5', '/codepage:65001', "/win32icon:$src\hallow.ico", "/win32manifest:$src\app.manifest",
    "/resource:$src\Theme.xaml,HallowPrinter.Theme.xaml", "/resource:$src\hallow.ico,HallowPrinter.hallow.ico") + ($refs | ForEach-Object { "/reference:$_" })
$files = Get-ChildItem $src -Filter *.cs | ForEach-Object FullName
& "$fw\csc.exe" @($common + @('/target:winexe', "/out:$out", '/main:HallowPrinter.Program') + $files)
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
"Built $out ($([math]::Round((Get-Item $out).Length / 1KB)) KB)"
if ($Tests) {
    $t = Join-Path $PSScriptRoot 'tests\PrinterTests.exe'
    $testFiles = @(Get-ChildItem (Join-Path $PSScriptRoot 'tests') -Filter *.cs | ForEach-Object FullName)
    & "$fw\csc.exe" @($common + @('/target:exe', "/out:$t", '/main:HallowPrinter.Tests.Run') + $files + $testFiles)
    if ($LASTEXITCODE -ne 0) { throw "Test build failed" }
    "Built $t"
}
