param(
    [Parameter(Mandatory=$true)][string]$Framework,
    [string]$OutputDirectory = (Join-Path $PWD 'ui-results'),
    [int]$Launches = 1
)
$ErrorActionPreference = 'Stop'
if ($Framework -notin @('WinForms','Wpf')) { throw 'Unknown framework' }
if ($Launches -lt 1) { throw 'Launches must be positive' }
$exe = (Resolve-Path "$PSScriptRoot/$Framework/bin/Release/net10.0-windows/$Framework.exe").Path
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path
# Record actual runner/PC specifications; never label hosted CI as a 4GB machine.
$machine = Get-CimInstance Win32_ComputerSystem
$cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
$os = Get-CimInstance Win32_OperatingSystem
$environment = [ordered]@{ processor=$cpu.Name; logicalProcessors=$machine.NumberOfLogicalProcessors; ramBytes=$machine.TotalPhysicalMemory; os=$os.Caption; build=$os.BuildNumber; dotnet=(& dotnet --version); hostedCI=($env:GITHUB_ACTIONS -eq 'true') }
$environment | ConvertTo-Json | Set-Content (Join-Path $OutputDirectory 'environment.json')
foreach ($size in @(500,50000)) {
    $prepare = @('--prepare')
    if ($size -eq 500) { $prepare += '--small' }
    $p = Start-Process -FilePath $exe -ArgumentList $prepare -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "Prepare failed: $($p.ExitCode)" }
    for ($i=1; $i -le $Launches; $i++) {
        $out = Join-Path $OutputDirectory "$Framework-$size-$i.json"
        Remove-Item $out,"$out.ready" -ErrorAction SilentlyContinue
        $arguments = @('--ui-test', ('"' + $out + '"'))
        if ($size -eq 500) { $arguments += '--small' }
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath $exe -ArgumentList $arguments -PassThru
        try {
            while (!(Test-Path "$out.ready")) {
                $p.Refresh()
                if ($p.HasExited -or $clock.Elapsed.TotalSeconds -gt 60) { throw 'UI ready marker missing' }
                Start-Sleep -Milliseconds 20
            }
            $externalStartupMs = $clock.Elapsed.TotalMilliseconds
            if (!$p.WaitForExit(120000)) { throw 'UI probe timed out' }
            if (Test-Path $out) { Get-Content $out }
            if ($p.ExitCode -ne 0 -or !(Test-Path $out)) { throw "UI probe failed: $($p.ExitCode)" }
            $result = Get-Content $out -Raw | ConvertFrom-Json
            if ($result.status -ne 'PASS') { throw 'UI probe not successful' }
            $result | Add-Member -NotePropertyName externalStartupMs -NotePropertyValue $externalStartupMs
            $result | ConvertTo-Json -Depth 8 | Set-Content $out
            Write-Host "External startup: $externalStartupMs ms"
            Remove-Item "$out.ready"
        } finally {
            $p.Refresh()
            if (!$p.HasExited) { Stop-Process -Id $p.Id -Force }
            $p.Dispose()
        }
    }
}
