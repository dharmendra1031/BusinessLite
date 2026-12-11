[CmdletBinding()]
param([switch] $IncludeIssuerTests)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$dependencyRoot = Join-Path $repositoryRoot '.sdk/Dharmu.Security'
$dependencyUrl = 'https://github.com/dharmendra1031/Dharmu.Security.git'
$dependencyCommit = 'f5a4179c861c135e72d1a12e2807a2167be2e31b'

function Invoke-CheckedGit {
    param([Parameter(Mandatory = $true)][string[]] $Arguments)
    & git @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Git command failed (exit code $LASTEXITCODE)."
    }
}

function Assert-DependencyCheckout {
    if (-not (Test-Path -LiteralPath (Join-Path $dependencyRoot '.git'))) {
        throw "The dependency path already exists but is not a Git checkout: $dependencyRoot"
    }

    $actualCommit = Invoke-CheckedGit -Arguments @('-C', $dependencyRoot, 'rev-parse', 'HEAD')
    if ($actualCommit -ne $dependencyCommit) {
        throw "Dharmu.Security must be at commit $dependencyCommit. Existing checkout was not changed."
    }

    $changes = Invoke-CheckedGit -Arguments @('-C', $dependencyRoot, 'status', '--porcelain')
    if ($changes) {
        throw 'Dharmu.Security contains local changes. Existing checkout was not changed.'
    }

    foreach ($project in @(
        'src/Dharmu.Security.Core/Dharmu.Security.Core.csproj',
        'src/Dharmu.Security.Windows/Dharmu.Security.Windows.csproj'
    )) {
        if (-not (Test-Path -LiteralPath (Join-Path $dependencyRoot $project) -PathType Leaf)) {
            throw "Required dependency project is missing: $project"
        }
    }
}

Get-Command dotnet -ErrorAction Stop | Out-Null
Push-Location $repositoryRoot
try {
    $sdk = & dotnet --version
    if ($LASTEXITCODE -ne 0 -or $sdk -notmatch '^10\.0\.\d+$') {
        throw 'Install a supported stable .NET 10 SDK before initializing BusinessLite.'
    }

    if ($IncludeIssuerTests) {
        Get-Command git -ErrorAction Stop | Out-Null
        if (-not (Test-Path -LiteralPath $dependencyRoot)) {
            New-Item -ItemType Directory -Path (Split-Path -Parent $dependencyRoot) -Force | Out-Null
            Invoke-CheckedGit -Arguments @('clone', '--no-checkout', $dependencyUrl, $dependencyRoot)
            Invoke-CheckedGit -Arguments @('-C', $dependencyRoot, 'checkout', '--detach', $dependencyCommit)
        }

        Assert-DependencyCheckout
        Write-Host "Dharmu.Security issuer test source: $dependencyCommit"
    }

    Write-Host "BusinessLite development prerequisites verified. SDK: $sdk"
    Write-Host 'Application licensing uses Dharmu.Security NuGet 0.2.0.'
    Write-Host 'Open BusinessLite.slnx or run: dotnet build BusinessLite.slnx -c Release'
}
finally {
    Pop-Location
}
