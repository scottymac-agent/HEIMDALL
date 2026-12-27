#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
if ($env:CI_DESKTOP_MODE -ne 'build-only' -or [string]::IsNullOrWhiteSpace($env:SETUP_FILENAME)) {
    throw 'Expected provider build-only mode and canonical installer filename.'
}
& (Join-Path $PSScriptRoot 'Test-ApplicationRelease.ps1') -Mode BuildOnly `
    -Version $env:RELEASE_VERSION -SetupFilename $env:SETUP_FILENAME -SourceCommit $env:CI_SOURCE_COMMIT `
    -Output 'release-assets'
