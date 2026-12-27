#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$scriptRoot = Join-Path $PSScriptRoot '../../scripts'
foreach ($name in @('Test-ApplicationRelease.ps1','Build-SharedReleasePayload.ps1','Test-SharedReleasePayload.ps1','Initialize-ReleaseCompiler.ps1','Write-DistributionNotices.ps1')) {
    $tokens = $null
    $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Join-Path $scriptRoot $name), [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw "PowerShell parse errors in ${name}: $($errors -join '; ')" }
}
$releaseScript = Join-Path $scriptRoot 'Test-ApplicationRelease.ps1'
function Assert-Rejected([hashtable]$Arguments, [string]$Expected) {
    try { & $releaseScript @Arguments } catch {
        if ($_.Exception.Message -notlike "*$Expected*") { throw }
        return
    }
    throw "Expected refusal: $Expected"
}
$commit = 'a' * 40
Assert-Rejected @{ Version='1.7.0.0'; Mode='BuildOnly'; SetupFilename='../setup.exe'; SourceCommit=$commit } 'Invalid setup filename'
Assert-Rejected @{ Version='1.7.0.0'; Mode='BuildOnly'; SetupFilename='candidate.exe'; SourceCommit='invalid' } 'Verified source commit'
Assert-Rejected @{ Version='1.7.0.0'; Mode='AcceptOnly'; SetupFilename='candidate.exe'; SourceCommit=$commit } 'Hosted acceptance requires'
Assert-Rejected @{ Version='1.7.0.0'; Mode='AcceptOnly'; SetupFilename='candidate.exe'; SourceCommit=$commit; PayloadDirectory=$PSScriptRoot; EvidencePath=(Join-Path $PSScriptRoot 'receipt.json') } 'outside the payload'
Write-Output 'Shared release mode syntax and fail-closed guards verified without a build or install.'
# Preserve the original release-specific runtime notice failure-path suite.
& (Join-Path $PSScriptRoot 'Test-RuntimePackNotices.ps1')
