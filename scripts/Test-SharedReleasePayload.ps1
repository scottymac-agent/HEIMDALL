#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
if ($env:CI_DESKTOP_MODE -ne 'hosted-test' -or [string]::IsNullOrWhiteSpace($env:SETUP_FILENAME) -or
    [string]::IsNullOrWhiteSpace($env:CI_PAYLOAD_DIR) -or [string]::IsNullOrWhiteSpace($env:CI_ACCEPTANCE_EVIDENCE_PATH)) {
    throw 'Expected provider hosted acceptance mode, installer, payload and evidence paths.'
}
& (Join-Path $PSScriptRoot 'Test-ApplicationRelease.ps1') -Mode AcceptOnly `
    -Version $env:RELEASE_VERSION -SetupFilename $env:SETUP_FILENAME -SourceCommit $env:CI_SOURCE_COMMIT `
    -PayloadDirectory $env:CI_PAYLOAD_DIR -EvidencePath $env:CI_ACCEPTANCE_EVIDENCE_PATH
