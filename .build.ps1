[CmdletBinding()]
param(
    [switch]$ContinueOnError,
    [string[]]$Only
)

Clear-Host

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = $PSScriptRoot
$selfPath = [System.IO.Path]::GetFullPath($PSCommandPath)

$psExe = if ($PSVersionTable.PSEdition -eq "Core") {
    (Get-Process -Id $PID).Path
} else {
    Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
}

$excludedProjects = [System.Collections.Generic.HashSet[string]]::new(
    [string[]]@("android-vpn-lite"),
    [System.StringComparer]::OrdinalIgnoreCase
)

$buildScripts = @(
    Get-ChildItem -Path $repoRoot -Directory |
        Where-Object { -not $excludedProjects.Contains($_.Name) } |
        ForEach-Object {
            $candidate = Join-Path $_.FullName ".build.ps1"
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                Get-Item -LiteralPath $candidate
            }
        } |
        Where-Object { [System.IO.Path]::GetFullPath($_.FullName) -ne $selfPath } |
        Sort-Object { $_.Directory.Name }
)

if ($Only -and $Only.Count -gt 0) {
    $onlySet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $Only) {
        foreach ($name in ($entry -split ",")) {
            if (-not [string]::IsNullOrWhiteSpace($name)) {
                [void]$onlySet.Add($name.Trim())
            }
        }
    }
    $buildScripts = @($buildScripts | Where-Object { $onlySet.Contains($_.Directory.Name) })
}

if ($buildScripts.Count -eq 0) {
    Write-Error "No subproject .build.ps1 scripts found under $repoRoot."
    exit 1
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host " xPrivacyGuard — Master Build ($($buildScripts.Count) scripts)" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
foreach ($s in $buildScripts) {
    Write-Host "  • $($s.Directory.Name)\.build.ps1" -ForegroundColor Gray
}
Write-Host ""

$results = [System.Collections.Generic.List[pscustomobject]]::new()
$overallTimer = [System.Diagnostics.Stopwatch]::StartNew()
$hadFailure = $false

foreach ($script in $buildScripts) {
    $projectName = $script.Directory.Name
    Write-Host "------------------------------------------------------------" -ForegroundColor DarkGray
    Write-Host "==> Running $projectName\.build.ps1 ..." -ForegroundColor Cyan
    Write-Host "------------------------------------------------------------" -ForegroundColor DarkGray

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $exitCode = 0
    try {
        & $psExe -NoProfile -ExecutionPolicy Bypass -File $script.FullName
        $exitCode = if ($null -ne $LASTEXITCODE) { [int]$LASTEXITCODE } else { 0 }
    }
    catch {
        Write-Host "[ERROR] $projectName\.build.ps1 threw: $($_.Exception.Message)" -ForegroundColor Red
        $exitCode = 1
    }
    $sw.Stop()

    $passed = ($exitCode -eq 0)
    $results.Add([pscustomobject]@{
        Project  = $projectName
        Status   = if ($passed) { "PASSED" } else { "FAILED (exit $exitCode)" }
        Duration = "{0:mm\:ss\.ff}" -f $sw.Elapsed
        ExitCode = $exitCode
    })

    if ($passed) {
        Write-Host "[OK] $projectName finished in $([Math]::Round($sw.Elapsed.TotalSeconds, 2))s" -ForegroundColor Green
    } else {
        $hadFailure = $true
        Write-Host "[FAILED] $projectName exited with code $exitCode" -ForegroundColor Red
        if (-not $ContinueOnError) {
            break
        }
    }
    Write-Host ""
}

$overallTimer.Stop()

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host (" Build Summary (Total: {0:mm\:ss\.ff})" -f $overallTimer.Elapsed) -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
foreach ($r in $results) {
    $color = if ($r.ExitCode -eq 0) { "Green" } else { "Red" }
    Write-Host ("  {0,-20} {1,-22} {2}" -f $r.Project, $r.Status, $r.Duration) -ForegroundColor $color
}

if ($hadFailure) {
    exit 1
}

exit 0
