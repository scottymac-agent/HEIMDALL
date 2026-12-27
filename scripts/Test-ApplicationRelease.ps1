#Requires -Version 7.0
param(
    [Parameter(Mandatory=$true)][string]$Version,
    [string]$Output = 'release-assets',
    [ValidateSet('Integrated','BuildOnly','AcceptOnly')][string]$Mode = 'Integrated',
    [string]$SetupFilename = 'setup.exe',
    [string]$PayloadDirectory,
    [string]$EvidencePath,
    [string]$SourceCommit = $env:GITHUB_SHA
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Version must contain four numeric components.' }
if ($SetupFilename -notmatch '^[A-Za-z0-9_][A-Za-z0-9_.-]*\.exe$' -or $SetupFilename.Contains('..')) { throw 'Invalid setup filename.' }
if ($Mode -ne 'Integrated' -and $SourceCommit -notmatch '^(?:[a-f0-9]{40}|[a-f0-9]{64})$') { throw 'Verified source commit is required.' }
if ($Mode -eq 'AcceptOnly') {
    if (-not $PayloadDirectory -or -not $EvidencePath -or -not (Test-Path -LiteralPath $PayloadDirectory -PathType Container)) { throw 'Hosted acceptance requires an existing payload and separate evidence destination.' }
    $payloadRoot = (Resolve-Path -LiteralPath $PayloadDirectory).Path
    $receiptPath = [IO.Path]::GetFullPath($EvidencePath)
    $payloadPrefix = $payloadRoot.TrimEnd([char[]]@('\','/')) + [IO.Path]::DirectorySeparatorChar
    if ($receiptPath.StartsWith($payloadPrefix, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $receiptPath)) { throw 'Acceptance evidence must be a new file outside the payload.' }
} else {
    if ($PayloadDirectory -or $EvidencePath) { throw 'Payload and evidence paths only apply to hosted acceptance.' }
    if (Test-Path -LiteralPath $Output) { throw 'Release output already exists.' }
}
$taskRoot = Join-Path $env:RUNNER_TEMP ('heimdall-release-' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $taskRoot 'publish'
$installed = Join-Path $taskRoot 'installed'
New-Item -ItemType Directory -Path $taskRoot | Out-Null
$previousLocalAppData = $env:LOCALAPPDATA
$env:LOCALAPPDATA = Join-Path $taskRoot 'setup-preferences'
$setupSettings = Join-Path $env:LOCALAPPDATA 'HEIMDALL/appsettings.json'
$setupLogs = @()
$releaseFailure = $null
. (Join-Path $PSScriptRoot 'ReleaseTestCleanup.ps1')
function Assert-Exit([string]$Operation) { if ($LASTEXITCODE -ne 0) { throw "$Operation failed: $LASTEXITCODE" } }
function Test-App([string]$Executable, [string]$Name, [string]$ExistingData = '') {
    $data = if ($ExistingData) { $ExistingData } else { Join-Path $taskRoot $Name }
    New-Item -ItemType Directory -Path $data -Force | Out-Null
    Remove-Item (Join-Path $data 'release-smoke.ok') -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $data 'release-smoke.error') -ErrorAction SilentlyContinue
    $process = Start-Process -FilePath $Executable -ArgumentList @('--release-smoke', "`"$data`"") -PassThru
    if (-not $process.WaitForExit(60000)) { $process.Kill(); throw "$Name startup timed out." }
    if ($process.ExitCode -ne 0 -or -not (Test-Path (Join-Path $data 'release-smoke.ok')) -or
        -not (Test-Path (Join-Path $data 'ipia.db'))) {
        $errorFile = Join-Path $data 'release-smoke.error'
        if (Test-Path $errorFile) { Write-Output (Get-Content $errorFile -Raw) }
        $diagnostics = Join-Path $data 'release-diagnostics'
        if (Test-Path $diagnostics) {
            $destination = Join-Path 'release-acceptance-diagnostics' $Name
            New-Item -ItemType Directory -Path $destination -Force | Out-Null
            Copy-Item (Join-Path $diagnostics '*') $destination -Recurse
        }
        throw "$Name published application verification failed."
    }
    if ((Get-Item $Executable).VersionInfo.FileVersion -ne $Version) { throw "$Name executable version differs." }
}
function Assert-ProfilePreservation {
    foreach ($file in $profileHashes.Keys) {
        if (-not (Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file).Hash -ne $profileHashes[$file]) {
            throw "Install/uninstall changed profile data: $file"
        }
    }
}
try {
    $archiveName = "HEIMDALL_v${Version}_win-x64.zip"
    if ($Mode -eq 'AcceptOnly') {
        $archive = Join-Path $payloadRoot $archiveName
        $setup = (Resolve-Path -LiteralPath (Join-Path $payloadRoot $SetupFilename)).Path
        $distribution = Get-Content -LiteralPath (Join-Path $payloadRoot 'DISTRIBUTION-EVIDENCE.json') -Raw | ConvertFrom-Json
        if ($distribution.version -ne $Version -or $distribution.sourceCommit -ne $SourceCommit) { throw 'Distribution evidence identity mismatch.' }
        Expand-Archive -LiteralPath $archive -DestinationPath $publish
        if (-not (Test-Path -LiteralPath (Join-Path $publish 'notices/dependencies.json'))) { throw 'Release dependency inventory missing.' }
    } else {
        # Build exactly once. The provider passes the canonical setup filename in BuildOnly.
        if ($Mode -eq 'BuildOnly') {
            $sdk = dotnet --version
            Assert-Exit 'Locate .NET SDK'
            if ($sdk -notmatch '^10\.') { throw '.NET 10 SDK is required on the build runner.' }
            if (-not $env:INNO_SETUP_ISCC -and -not $env:INNO_SETUP_COMPILER) { & (Join-Path $PSScriptRoot 'Initialize-ReleaseCompiler.ps1') }
        }
        dotnet publish src/Heimdall.App/Heimdall.App.csproj -c Release -r win-x64 --self-contained true `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
            "-p:Version=$Version" "-p:FileVersion=$Version" "-p:AssemblyVersion=$Version" -o $publish
        Assert-Exit 'Application publish'
        & (Join-Path $PSScriptRoot 'Write-DistributionNotices.ps1') -Publish $publish -SourceCommit $SourceCommit
        if (-not (Test-Path (Join-Path $publish 'notices/dependencies.json'))) { throw 'Release dependency inventory missing.' }

        $compilerCandidates = @(
            $env:INNO_SETUP_ISCC
            $env:INNO_SETUP_COMPILER
            'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
            'C:\Program Files\Inno Setup 6\ISCC.exe'
        )
        # Service LOCALAPPDATA differs from the interactive user's installation.
        $compilerCandidates += @(Get-ChildItem -Path 'C:\Users\*\AppData\Local\Programs\Inno Setup 6\ISCC.exe' -File -ErrorAction SilentlyContinue |
            Select-Object -ExpandProperty FullName)
        $iscc = $compilerCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
        if (-not $iscc) {
            if ($Mode -eq 'BuildOnly' -or $env:RUNNER_ENVIRONMENT -eq 'self-hosted') {
                throw 'Inno Setup compiler is unavailable to the runner service. Install it for the service or set INNO_SETUP_COMPILER.'
            }
            choco install innosetup -y --no-progress
            Assert-Exit 'Inno Setup installation'
            $iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
        }
        & $iscc "/DAppVersion=$Version" "/DPublishDir=$publish" "/DSetupBaseFilename=$([IO.Path]::GetFileNameWithoutExtension($SetupFilename))" installer/installer.iss
        Assert-Exit 'Installer build'
        $setup = (Resolve-Path -LiteralPath (Join-Path 'installer/output' $SetupFilename)).Path

        $payloadRoot = if ($Mode -eq 'BuildOnly') { $Output } else { Join-Path $taskRoot 'candidate' }
        New-Item -ItemType Directory -Path $payloadRoot | Out-Null
        Copy-Item -LiteralPath $setup -Destination (Join-Path $payloadRoot $SetupFilename)
        $setup = (Resolve-Path -LiteralPath (Join-Path $payloadRoot $SetupFilename)).Path
        $archive = Join-Path $payloadRoot $archiveName
        Compress-Archive -Path "$publish/*" -DestinationPath $archive
        # Publish readable review evidence for the exact candidate, alongside artifact checksums.
        @{
            schemaVersion=1; version=$Version; sourceCommit=$SourceCommit; runtime='win-x64'
            dependencies=@(Get-Content (Join-Path $publish 'notices/dependencies.json') -Raw | ConvertFrom-Json)
            runtimePacks=@(Get-Content (Join-Path $publish 'notices/runtime-packs.json') -Raw | ConvertFrom-Json)
            artworkReview='notices/distribution-artwork-review.json'
            distributionDecision='pending: #183; packaging evidence is not permission or notice-completeness approval'
        } | ConvertTo-Json -Depth 12 | Set-Content (Join-Path $payloadRoot 'DISTRIBUTION-EVIDENCE.json') -Encoding utf8NoBOM

        if ($Mode -eq 'BuildOnly') {
            Write-Output 'Built installer and portable archive; hosted acceptance evidence is pending.'
            return
        }
        $receiptPath = Join-Path $payloadRoot 'TEST-EVIDENCE.json'
    }
    Test-App (Join-Path $publish 'Heimdall.exe') 'portable-smoke'
    # Seed real SQLite and user files outside the install directory before testing upgrade/uninstall.
    $profileHashes = @{}
    foreach ($profile in @('HEIMDALL', 'HEIMDALL-TestProfiles/fresh-install', 'HEIMDALL-TestProfiles/second', 'DCS-IPIA', 'DCS-IPIA-TestProfiles/fresh-install', 'DCS-IPIA-TestProfiles/second')) {
        $profileRoot = Join-Path $env:LOCALAPPDATA $profile
        New-Item -ItemType Directory -Path $profileRoot -Force | Out-Null
        Copy-Item (Join-Path $taskRoot 'portable-smoke/*') $profileRoot -Recurse
        Remove-Item (Join-Path $profileRoot 'release-smoke.ok') -ErrorAction SilentlyContinue
        [IO.File]::WriteAllText((Join-Path $profileRoot 'onboarding-state.json'), '{"version":1,"completed":true}')
        Get-ChildItem $profileRoot -File -Recurse | ForEach-Object {
            $profileHashes[$_.FullName] = (Get-FileHash -LiteralPath $_.FullName).Hash
        }
    }
    $setupLog = Join-Path $taskRoot 'install.log'
    $setupLogs += $setupLog
    $install = Start-Process $setup -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/LOG=`"$setupLog`"", "/DIR=`"$installed`"") -PassThru
    if (-not $install.WaitForExit(90000)) { $install.Kill(); throw 'Installer timed out.' }
    if ($install.ExitCode -ne 0) { throw 'Silent installation failed.' }
    $initialFolder = (Get-Content $setupSettings -Raw | ConvertFrom-Json).SavedGamesDcsFolder
    if (-not [IO.Path]::IsPathFullyQualified($initialFolder) -or (Split-Path $initialFolder -Leaf) -ne 'DCS') {
        throw 'Setup did not persist a system-default DCS folder.'
    }
    $customFolder = Join-Path $taskRoot 'DCS custom instance'
    $setupLog = Join-Path $taskRoot 'custom-folder-rerun.log'
    $setupLogs += $setupLog
    $rerun = Start-Process $setup -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/LOG=`"$setupLog`"",
        "/DIR=`"$installed`"", "/SAVEDGAMES=`"$customFolder`"") -PassThru
    if (-not $rerun.WaitForExit(90000)) { $rerun.Kill(); throw 'Setup rerun timed out.' }
    if ($rerun.ExitCode -ne 0 -or (Get-Content $setupSettings -Raw | ConvertFrom-Json).SavedGamesDcsFolder -ne $customFolder) {
        throw 'Setup did not persist the chosen DCS folder.'
    }
    $setupLog = Join-Path $taskRoot 'persistence-rerun.log'
    $setupLogs += $setupLog
    $rerun = Start-Process $setup -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/LOG=`"$setupLog`"", "/DIR=`"$installed`"") -PassThru
    if (-not $rerun.WaitForExit(90000)) { $rerun.Kill(); throw 'Setup persistence rerun timed out.' }
    if ($rerun.ExitCode -ne 0 -or (Get-Content $setupSettings -Raw | ConvertFrom-Json).SavedGamesDcsFolder -ne $customFolder) {
        throw 'Setup rerun reset the assigned DCS folder.'
    }
    Test-App (Join-Path $installed 'Heimdall.exe') 'installed-smoke'
    Assert-ProfilePreservation
    Test-App (Join-Path $installed 'Heimdall.exe') 'upgrade-reopen' (Join-Path $env:LOCALAPPDATA 'HEIMDALL')
    Assert-ProfilePreservation
    Get-ChildItem $publish -File -Recurse | ForEach-Object {
        $relative = [IO.Path]::GetRelativePath($publish, $_.FullName)
        $copy = Join-Path $installed $relative
        if (-not (Test-Path -LiteralPath $copy) -or (Get-FileHash -LiteralPath $_.FullName).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) {
            throw "Installed file differs: $relative"
        }
    }
    $uninstall = Start-Process (Join-Path $installed 'unins000.exe') -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART') -PassThru
    if (-not $uninstall.WaitForExit(90000)) { $uninstall.Kill(); throw 'Uninstaller timed out.' }
    if ($uninstall.ExitCode -ne 0) { throw 'Uninstall verification failed.' }
    # The original process exits before Inno's temporary clone finishes deleting its files.
    Wait-ReleaseUninstall $installed
    if (Test-Path (Join-Path $installed 'Heimdall.exe')) { throw 'Uninstall verification failed.' }
    Assert-ProfilePreservation
    if ((Get-Content $setupSettings -Raw | ConvertFrom-Json).SavedGamesDcsFolder -ne $customFolder) {
        throw 'Uninstall did not preserve user settings.'
    }
    $setupLog = Join-Path $taskRoot 'reinstall.log'
    $setupLogs += $setupLog
    $reinstall = Start-Process $setup -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-',
        "/LOG=`"$setupLog`"", "/DIR=`"$installed`"") -PassThru
    if (-not $reinstall.WaitForExit(90000)) { $reinstall.Kill(); throw 'Reinstall timed out.' }
    if ($reinstall.ExitCode -ne 0) { throw 'Reinstall failed.' }
    Assert-ProfilePreservation
    Test-App (Join-Path $installed 'Heimdall.exe') 'reinstall-reopen' (Join-Path $env:LOCALAPPDATA 'HEIMDALL')
    Assert-ProfilePreservation
    if ((Get-Content $setupSettings -Raw | ConvertFrom-Json).SavedGamesDcsFolder -ne $customFolder) {
        throw 'Reinstall reset user settings.'
    }
    $uninstall = Start-Process (Join-Path $installed 'unins000.exe') -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART') -PassThru
    if (-not $uninstall.WaitForExit(90000)) { $uninstall.Kill(); throw 'Second uninstall timed out.' }
    if ($uninstall.ExitCode -ne 0) { throw 'Second uninstall failed.' }
    Wait-ReleaseUninstall $installed
    Assert-ProfilePreservation
    $extracted = Join-Path $taskRoot 'extracted'
    Expand-Archive -LiteralPath $archive -DestinationPath $extracted
    Test-App (Join-Path $extracted 'Heimdall.exe') 'archive-smoke'
    New-Item -ItemType Directory -Path (Split-Path -Parent $receiptPath) -Force | Out-Null
    @{
        version=$Version; sourceCommit=$SourceCommit; runtime='win-x64'; selfContained=$true
        checks=@('portable startup','installed startup','archive startup','isolated SQLite','bundled hardware integrity',
            'native PNG rendering','installed payload hashes','silent install/uninstall',
            'setup system-default folder','setup custom folder','setup rerun persistence',
            'production and two test-profile checksums across upgrade/uninstall/reinstall',
            'saved bundled/generic/custom module snapshot, PNG and native Lua behavior after installed/reinstalled reopen',
            'custom editable source and library persistence', 'privacy-scoped support capture from persisted release fixtures',
            'resolved transitive dependency metadata and available license files in exact payload')
        manualAcceptance='pending: real hardware/DCS, clean Windows, older-release upgrade, keyboard/scaling and rights review (#163/#183)'
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $receiptPath -Encoding utf8NoBOM
    if ($Mode -eq 'Integrated') {
        $lines = Get-ChildItem $payloadRoot -File | Sort-Object Name | ForEach-Object {
            "$( (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() )  $($_.Name)"
        }
        [IO.File]::WriteAllText((Join-Path (Resolve-Path $payloadRoot).Path 'SHA256SUMS.txt'), ($lines -join "`n") + "`n", [Text.UTF8Encoding]::new($false))
        if (Test-Path -LiteralPath $Output) { throw 'Release output already exists.' }
        Move-Item -LiteralPath $payloadRoot -Destination $Output
    }
    Write-Output 'Portable, installed and archived executables verified; install/uninstall and exact payload checks passed.'
} catch {
    $releaseFailure = $_
    foreach ($log in $setupLogs) {
        if (Test-Path -LiteralPath $log) {
            Write-Output "Installer log: $log"
            Get-Content -LiteralPath $log -Tail 120 | Write-Output
        }
    }
    throw
} finally {
    $env:LOCALAPPDATA = $previousLocalAppData
    Remove-ReleaseTestDirectory $taskRoot -PreserveFailure:($null -ne $releaseFailure)
}

