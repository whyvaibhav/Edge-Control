<#
.SYNOPSIS
  Builds Edge Control for Windows with the in-box .NET Framework 4.x C# compiler (no SDK needed).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build.ps1            # icon (if missing) + exe + tests
  powershell -ExecutionPolicy Bypass -File build.ps1 -Clean     # regenerate icon, rebuild everything
  powershell -ExecutionPolicy Bypass -File build.ps1 -NoTest    # skip unit tests
  powershell -ExecutionPolicy Bypass -File build.ps1 -Test      # only build + run unit tests
  powershell -ExecutionPolicy Bypass -File build.ps1 -IconOnly  # only (re)generate build\EdgeControl.ico
  powershell -ExecutionPolicy Bypass -File build.ps1 -Version 1.4.0   # stamp a version (default: windows\VERSION)

  Outputs: dist\EdgeControl.exe and a copy dist\Edge-Control-Windows-v<Version>.exe (the release asset the
  in-app updater looks for).
#>
[CmdletBinding()]
param(
    [switch]$Clean,
    [switch]$Test,
    [switch]$NoTest,
    [switch]$IconOnly,
    # Optional: write a PNG contact sheet of every icon size on light + dark backgrounds.
    [string]$IconPreview,
    # Version stamped into the exe (X.Y.Z). Default: contents of windows\VERSION, else 0.0.0.
    [string]$Version,
    # Hidden/testing: directory holding the app sources (default: src). Lets the build logic be tested on a scratch copy.
    [string]$SourceDir = 'src'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

$root     = Split-Path -Parent $MyInvocation.MyCommand.Path
$buildDir = Join-Path $root 'build'
$distDir  = Join-Path $root 'dist'
$iconPath = Join-Path $buildDir 'EdgeControl.ico'
$exePath  = Join-Path $distDir 'EdgeControl.exe'
$srcDir   = if ([System.IO.Path]::IsPathRooted($SourceDir)) { $SourceDir } else { Join-Path $root $SourceDir }

function Fail([string]$msg) {
    Write-Host "BUILD FAILED: $msg" -ForegroundColor Red
    exit 1
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $verFile = Join-Path $root 'VERSION'
    $Version = '0.0.0'
    if (Test-Path $verFile) {
        $t = (Get-Content -Raw $verFile)
        if ($t -and $t.Trim()) { $Version = $t.Trim() }
    }
}
$Version = $Version.Trim()
if ($Version -notmatch '^\d+\.\d+\.\d+$') { Fail "Invalid version '$Version' (expected X.Y.Z)" }

# ------------------------------------------------------------------------------------------ icon

function New-TrackpadBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode     = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode   = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        $f = [double]$s
        # Landscape trackpad body, centred. Small sizes snap to whole pixels for crisp edges.
        $margin = [Math]::Max(0.5, $f * 0.04)
        $h = $f * 0.80
        $x0 = $margin; $x1 = $f - $margin
        $y0 = ($f - $h) / 2.0; $y1 = $y0 + $h
        if ($s -le 24) { $x0 = 0.5; $x1 = $f - 0.5; $y0 = [Math]::Floor($y0) + 0.5; $y1 = $f - $y0 }
        $r = [Math]::Max(2.0, $f * 0.17)

        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $d = $r * 2
        $path.AddArc([single]$x0, [single]$y0, [single]$d, [single]$d, 180, 90)
        $path.AddArc([single]($x1 - $d), [single]$y0, [single]$d, [single]$d, 270, 90)
        $path.AddArc([single]($x1 - $d), [single]($y1 - $d), [single]$d, [single]$d, 0, 90)
        $path.AddArc([single]$x0, [single]($y1 - $d), [single]$d, [single]$d, 90, 90)
        $path.CloseFigure()

        $blue    = [System.Drawing.Color]::FromArgb(255, 0x00, 0x78, 0xD4)
        $outline = [System.Drawing.Color]::FromArgb(255, 0x00, 0x4E, 0x8C)
        $bar     = [System.Drawing.Color]::FromArgb(255, 0xD6, 0xEC, 0xFF)
        $dot     = [System.Drawing.Color]::FromArgb(235, 0xFF, 0xFF, 0xFF)

        $fill = New-Object System.Drawing.SolidBrush($blue)
        $g.FillPath($fill, $path)
        $penW = [Math]::Max(1.0, $f / 32.0)
        $pen = New-Object System.Drawing.Pen($outline, [single]$penW)
        $g.DrawPath($pen, $path)

        # Edge bars (left / right / bottom) - the active zones.
        $inset = [Math]::Max(1.5, $f * 0.10)
        $bw    = [Math]::Max(2.0, $f * 0.10)
        if ($s -le 16) { $inset = 2; $bw = 2 }
        elseif ($s -le 24) { $inset = 2.5; $bw = 2.5 }
        $barBrush = New-Object System.Drawing.SolidBrush($bar)

        function Add-Bar($gr, $brush, [double]$x, [double]$y, [double]$w, [double]$hh) {
            $rad = [Math]::Min($w, $hh) / 2.0
            $p = New-Object System.Drawing.Drawing2D.GraphicsPath
            if ($rad -lt 1.2) {
                $p.AddRectangle((New-Object System.Drawing.RectangleF([single]$x, [single]$y, [single]$w, [single]$hh)))
            } else {
                $dd = $rad * 2
                $p.AddArc([single]$x, [single]$y, [single]$dd, [single]$dd, 180, 90)
                $p.AddArc([single]($x + $w - $dd), [single]$y, [single]$dd, [single]$dd, 270, 90)
                $p.AddArc([single]($x + $w - $dd), [single]($y + $hh - $dd), [single]$dd, [single]$dd, 0, 90)
                $p.AddArc([single]$x, [single]($y + $hh - $dd), [single]$dd, [single]$dd, 90, 90)
                $p.CloseFigure()
            }
            $gr.FillPath($brush, $p)
            $p.Dispose()
        }

        $ix0 = $x0 + $inset; $ix1 = $x1 - $inset
        $iy0 = $y0 + $inset; $iy1 = $y1 - $inset
        # Corner dots have the bar's thickness; bars stop a small gap short of them.
        # At 16 px there are no dots: bars run to the corners (reads as a "U" of active edges).
        $dots = $s -gt 16
        $gap  = if ($s -le 16) { 1 } else { [Math]::Max(1.0, [Math]::Round($f * 0.06)) }
        $cornerLen = if ($dots) { $bw + $gap } else { 0 }
        $sideTop = $iy0 + $cornerLen
        $sideBot = $iy1 - $bw - $gap
        if ($dots) { $sideBot = $iy1 - $cornerLen }
        Add-Bar $g $barBrush $ix0 $sideTop $bw ($sideBot - $sideTop)                                       # left
        Add-Bar $g $barBrush ($ix1 - $bw) $sideTop $bw ($sideBot - $sideTop)                               # right
        $botL = $ix0 + $bw + $gap; $botR = $ix1 - $bw - $gap
        Add-Bar $g $barBrush $botL ($iy1 - $bw) ($botR - $botL) $bw                                        # bottom

        # Corner dots (double-tap corners). Skipped at 16 px where they would turn into mush.
        if ($dots) {
            $dr = $bw / 2.0
            $dotBrush = New-Object System.Drawing.SolidBrush($dot)
            $cx = @(($ix0 + $dr), ($ix1 - $dr))
            $cy = @(($iy0 + $dr), ($iy1 - $dr))
            foreach ($px in $cx) { foreach ($py in $cy) {
                $g.FillEllipse($dotBrush, [single]($px - $dr), [single]($py - $dr), [single]($dr * 2), [single]($dr * 2))
            } }
            $dotBrush.Dispose()
        }

        $barBrush.Dispose(); $pen.Dispose(); $fill.Dispose(); $path.Dispose()
    } finally {
        $g.Dispose()
    }
    return $bmp
}

function New-EdgeControlIcon([string]$path) {
    Add-Type -AssemblyName System.Drawing
    $sizes = @(16, 20, 24, 32, 40, 48, 64, 256)
    $pngs = @()
    foreach ($s in $sizes) {
        $bmp = New-TrackpadBitmap $s
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        $pngs += ,($ms.ToArray())
        $ms.Dispose()
    }

    $out = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter($out)
    # ICONDIR
    $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]
        $dim = if ($s -ge 256) { 0 } else { $s }
        # ICONDIRENTRY
        $w.Write([byte]$dim); $w.Write([byte]$dim)
        $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([UInt16]1); $w.Write([UInt16]32)
        $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $w.Write([byte[]]$p) }
    $w.Flush()
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null
    [System.IO.File]::WriteAllBytes($path, $out.ToArray())
    $w.Dispose()
    Write-Host ("Generated icon: {0} ({1} sizes)" -f $path, $sizes.Count)
}

function Save-IconPreview([string]$path) {
    Add-Type -AssemblyName System.Drawing
    $sizes = @(16, 20, 24, 32, 40, 48, 64, 256)
    $zoom = 4
    $sheet = New-Object System.Drawing.Bitmap(2200, 1200)
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $bgs = @([System.Drawing.Color]::FromArgb(243, 243, 243), [System.Drawing.Color]::FromArgb(32, 32, 32))
    for ($row = 0; $row -lt 2; $row++) {
        $b = New-Object System.Drawing.SolidBrush($bgs[$row])
        $g.FillRectangle($b, 0, $row * 600, 2200, 600)
        $b.Dispose()
        $x = 10
        foreach ($s in $sizes) {
            $bmp = New-TrackpadBitmap $s
            # 1:1 rendering on top, magnified (nearest neighbour, max 256 px) below.
            $g.DrawImage($bmp, $x, $row * 600 + 10, $s, $s)
            $z = if ($s -ge 64) { [Math]::Min(256, $s * 2) } else { $s * $zoom }
            if ($s -eq 256) { $z = 256 }
            $g.DrawImage($bmp, $x, $row * 600 + 280, $z, $z)
            $bmp.Dispose()
            $x += [Math]::Max($s, $z) + 20
        }
    }
    $g.Dispose()
    $sheet.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $sheet.Dispose()
    Write-Host "Icon preview: $path"
}

if ($Clean -or -not (Test-Path $iconPath)) { New-EdgeControlIcon $iconPath }
if ($IconPreview) { Save-IconPreview $IconPreview }
if ($IconOnly) { exit 0 }

# ------------------------------------------------------------------------------------------ compiler

$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $fw 'csc.exe'))) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { Fail "csc.exe not found under $env:WINDIR\Microsoft.NET\Framework(64)\v4.0.30319. Install/enable .NET Framework 4.8." }

$winmd = Join-Path $env:WINDIR 'System32\WinMetadata'
$refs = @(
    (Join-Path $fw 'System.dll'),
    (Join-Path $fw 'System.Core.dll'),
    (Join-Path $fw 'System.Xaml.dll'),
    (Join-Path $fw 'System.Management.dll'),
    (Join-Path $fw 'System.Web.Extensions.dll'),
    (Join-Path $fw 'WPF\WindowsBase.dll'),
    (Join-Path $fw 'WPF\PresentationCore.dll'),
    (Join-Path $fw 'WPF\PresentationFramework.dll'),
    (Join-Path $fw 'System.Runtime.dll'),
    (Join-Path $winmd 'Windows.Foundation.winmd'),
    (Join-Path $winmd 'Windows.Media.winmd'),
    (Join-Path $winmd 'Windows.Storage.winmd')
)
foreach ($r in $refs) { if (-not (Test-Path $r)) { Fail "Missing reference assembly: $r" } }

function Invoke-Csc([string[]]$cscArgs) {
    $output = & $csc @cscArgs 2>&1
    $code = $LASTEXITCODE
    foreach ($line in $output) {
        $text = "$line"
        if ($text -match ': error ') { Write-Host $text -ForegroundColor Red }
        elseif ($text -match ': warning ') { Write-Host $text -ForegroundColor Yellow }
        elseif ($text.Trim().Length -gt 0) { Write-Host $text }
    }
    return $code
}

New-Item -ItemType Directory -Force -Path $buildDir | Out-Null
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

# ------------------------------------------------------------------------------------------ app

if (-not $Test) {
    $sources = @(Get-ChildItem -Path $srcDir -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
    if ($sources.Count -eq 0) { Fail "No sources in $srcDir" }
    $xaml = Join-Path $root 'ui\SettingsWindow.xaml'
    if (-not (Test-Path $xaml)) { Fail "Missing $xaml" }
    $hudXaml = Join-Path $root 'ui\Hud.xaml'

    # Generated version attributes (App.cs declares none).
    $verInfo = Join-Path $buildDir 'VersionInfo.cs'
    $verText = "using System.Reflection;`r`n[assembly: AssemblyVersion(`"$Version.0`")]`r`n[assembly: AssemblyFileVersion(`"$Version.0`")]`r`n[assembly: AssemblyInformationalVersion(`"$Version`")]`r`n"
    [System.IO.File]::WriteAllText($verInfo, $verText, (New-Object System.Text.UTF8Encoding($false)))
    $sources += $verInfo
    Write-Host "Building Edge Control version $Version"
    $manifest = Join-Path $root 'app.manifest'
    if (-not (Test-Path $manifest)) { Fail "Missing $manifest" }

    $cscArgs = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', '/utf8output', '/codepage:65001',
        "/out:$exePath", "/win32icon:$iconPath", "/win32manifest:$manifest",
        "/resource:$xaml,EdgeControl.SettingsWindow.xaml")
    if (Test-Path $hudXaml) { $cscArgs += "/resource:$hudXaml,EdgeControl.Hud.xaml" }
    foreach ($r in $refs) { $cscArgs += "/reference:$r" }
    $cscArgs += $sources

    Write-Host "Compiling $($sources.Count) source files with $csc"
    $code = Invoke-Csc $cscArgs
    if ($code -ne 0) { Fail "csc exited with code $code" }
}

# ------------------------------------------------------------------------------------------ tests

if (-not $NoTest) {
    $testSrc = @(
        (Join-Path $root 'tests\GestureEngineTests.cs'),
        (Join-Path $root 'src\Settings.cs'),
        (Join-Path $root 'src\Contracts.cs'),
        (Join-Path $root 'src\GestureEngine.cs')
    )
    $missing = @($testSrc | Where-Object { -not (Test-Path $_) })
    if ($missing.Count -gt 0) {
        Write-Warning ("Skipping tests; missing: " + ($missing -join ', '))
    } else {
        $testExe = Join-Path $buildDir 'EdgeControlTests.exe'
        $targs = @('/nologo', '/target:exe', '/optimize+', '/platform:anycpu', '/codepage:65001', "/out:$testExe",
            "/reference:$(Join-Path $fw 'System.dll')", "/reference:$(Join-Path $fw 'System.Core.dll')") + $testSrc
        Write-Host 'Compiling tests'
        $code = Invoke-Csc $targs
        if ($code -ne 0) { Fail "test compilation failed (csc exit $code)" }
        Write-Host 'Running tests'
        & $testExe
        if ($LASTEXITCODE -ne 0) { Fail "tests failed (exit $LASTEXITCODE)" }
        Write-Host 'Tests passed' -ForegroundColor Green
    }
}

if (-not $Test) {
    $size = (Get-Item $exePath).Length
    Write-Host ("Built {0} ({1:N0} bytes, {2:N1} KB)" -f $exePath, $size, ($size / 1KB)) -ForegroundColor Green
    $assetPath = Join-Path $distDir "Edge-Control-Windows-v$Version.exe"
    Copy-Item -Force $exePath $assetPath
    Write-Host "Release asset: $assetPath" -ForegroundColor Green
}
exit 0
