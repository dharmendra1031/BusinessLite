param(
    [Parameter(Mandatory = $true)]
    [string] $CaptureDirectory,

    [Parameter(Mandatory = $true)]
    [ValidateSet('WinForms', 'Wpf')]
    [string] $HostKind
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$pages = @(
    '01-initial-setup', '02-login', '03-business-setup', '04-modules',
    '05-licence', '06-owner-login', '07-owner-selection', '08-owner-dashboard',
    '09-products', '10-product-create', '11-product-price'
)
if ($HostKind -eq 'Wpf') { $pages += '16-developer-dashboard' }
$feedback = @('13-popup-failure', '14-state-processing', '15-state-loading')
if ($HostKind -eq 'WinForms') { $feedback += '12-popup-success' }
$expected = @(
    foreach ($page in $pages) {
        $page
        "$page-compact"
        "$page-narrow"
    }
    $feedback
    if ($HostKind -eq 'Wpf') { '12-inline-success' }
)
$actual = @(Get-ChildItem -LiteralPath $CaptureDirectory -Filter '*.png' -File | ForEach-Object { $_.BaseName })
if (Compare-Object ($expected | Sort-Object) ($actual | Sort-Object)) {
    throw 'Capture manifest mismatch: expected all declared page and feedback images.'
}

$metricsPath = Join-Path $CaptureDirectory 'display-metrics.txt'
$metrics = @{}
foreach ($line in Get-Content -LiteralPath $metricsPath) {
    if ($HostKind -eq 'WinForms') {
        if ($line -notmatch '^([^;]+); dpi=(\d+); window=\d+x\d+; client=(\d+)x(\d+); workArea=\d+x\d+$') {
            throw "Invalid WinForms metric: $line"
        }
        $name = $Matches[1]
        $width = [int] $Matches[3]
        $height = [int] $Matches[4]
        if ([int] $Matches[2] -le 0) { throw "Invalid DPI: $name" }
    }
    else {
        if ($line -notmatch '^([^;]+); dpi=(\d+)x(\d+); windowDIP=\d+x\d+; clientDIP=(\d+)x(\d+); workAreaDIP=\d+x\d+$') {
            throw "Invalid WPF metric: $line"
        }
        $name = $Matches[1]
        $dpiX = [int] $Matches[2]
        $dpiY = [int] $Matches[3]
        if ($dpiX -le 0 -or $dpiY -le 0) { throw "Invalid DPI: $name" }
        $width = [int] [Math]::Ceiling([int] $Matches[4] * $dpiX / 96.0)
        $height = [int] [Math]::Ceiling([int] $Matches[5] * $dpiY / 96.0)
    }
    if ($metrics.ContainsKey($name) -or $width -le 0 -or $height -le 0) {
        throw "Duplicate or invalid display metric: $name"
    }
    $metrics.Add($name, @($width, $height))
}

$pageCaptures = @($expected | Where-Object { $_ -notin $feedback })
if (Compare-Object ($pageCaptures | Sort-Object) (@($metrics.Keys) | Sort-Object)) {
    throw 'Display metrics must cover every page capture exactly once.'
}

$report = @(
    foreach ($name in $expected) {
        $file = Join-Path $CaptureDirectory "$name.png"
        $bitmap = [System.Drawing.Bitmap]::new($file)
        try {
            if ($bitmap.RawFormat.Guid -ne [System.Drawing.Imaging.ImageFormat]::Png.Guid) {
                throw "Invalid PNG format: $name"
            }
            if ($bitmap.Width -lt 100 -or $bitmap.Height -lt 80) {
                throw "Capture is too small: $name"
            }
            if ($metrics.ContainsKey($name)) {
                $size = $metrics[$name]
                $tolerance = if ($HostKind -eq 'WinForms') { 1 } else { 4 }
                if ([Math]::Abs($bitmap.Width - $size[0]) -gt $tolerance -or
                    [Math]::Abs($bitmap.Height - $size[1]) -gt $tolerance) {
                    throw "Capture dimensions disagree with display metrics: $name"
                }
            }

            # Sample a deterministic grid rather than scanning every pixel.
            $colors = New-Object 'System.Collections.Generic.HashSet[int]'
            for ($row = 0; $row -lt 40; $row++) {
                for ($column = 0; $column -lt 40; $column++) {
                    $x = [int] [Math]::Floor(($column + 0.5) * $bitmap.Width / 40)
                    $y = [int] [Math]::Floor(($row + 0.5) * $bitmap.Height / 40)
                    $pixel = $bitmap.GetPixel($x, $y)
                    if ($pixel.A -gt 0) { [void] $colors.Add($pixel.ToArgb()) }
                }
            }
            if ($colors.Count -lt 3) {
                throw "Blank or nearly uniform capture: $name"
            }
            [pscustomobject] @{
                Name = $name
                Width = $bitmap.Width
                Height = $bitmap.Height
                SampledColors = $colors.Count
                SHA256 = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
            }
        }
        finally {
            $bitmap.Dispose()
        }
    }
)
foreach ($page in $pages) {
    $normal = $report | Where-Object Name -eq $page
    $compact = $report | Where-Object Name -eq "$page-compact"
    $narrow = $report | Where-Object Name -eq "$page-narrow"
    if ($normal.Width -lt $compact.Width -or $compact.Width -le $narrow.Width -or
        $normal.Height -lt $compact.Height -or $compact.Height -le $narrow.Height) {
        throw "Responsive capture sizes are inconsistent: $page"
    }
}
$report | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $CaptureDirectory 'visual-verification.json') -Encoding UTF8
Write-Host "PASS independent visual artifact checks: $HostKind, $($report.Count) PNGs, $( $pageCaptures.Count ) display metrics, responsive dimensions and nonblank content"
