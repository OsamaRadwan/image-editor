#requires -Version 5.1
# Check a trusted Windows setup and portable archive using only Windows PowerShell.
# The setup's extraction mode skips shortcuts, registration and app startup.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Distribution,
    [Parameter(Mandatory)][string] $ReportDirectory,
    [switch] $RequireOffline,
    [switch] $DesktopWorkflows,
    [switch] $KeepExtracted
)
$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT -or ![Environment]::Is64BitProcess) {
    throw 'Use 64-bit Windows PowerShell.'
}
# A process started by another host can inherit a different module search path.
if ($PSVersionTable.PSEdition -eq 'Desktop') {
    Import-Module "$PSHOME\Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1" -ErrorAction Stop
}
$stock = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
$driver = Join-Path $PSScriptRoot 'isolated.ps1'
$dist = (Resolve-Path -LiteralPath $Distribution).ProviderPath
$checksums = Get-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Encoding UTF8
$packages = [ordered]@{ setup='ImageEditor-Setup.exe'; portable='ImageEditor-1.0.0-win-x64.zip' }
$hashes = @{}
foreach ($name in $packages.Values) {
    $path = Join-Path $dist $name
    $digest = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    $entries = @($checksums | Where-Object { $_.EndsWith("  $name",[StringComparison]::OrdinalIgnoreCase) })
    if ($entries.Count -ne 1 -or $entries[0] -cne "$digest  $name") { throw "Download checksum mismatch for $name" }
    $hashes[$name] = $digest
}
if ($RequireOffline -and [System.Net.NetworkInformation.NetworkInterface]::GetIsNetworkAvailable()) {
    throw 'An adapter is active. Use an offline test machine. This check never changes connectivity.'
}

if ($DesktopWorkflows) {
    $sample = Join-Path $PSScriptRoot '..\Fixtures\edges.png'
    if ((Get-FileHash -LiteralPath $sample -Algorithm SHA256).Hash -ne 'e3a538438e48667e205cae0b25ea7c6e23aee71fdca4b011b97c7c58f36e28d2') {
        throw 'Unexpected synthetic sample. Use the Fixtures folder from the matching kit.'
    }
}
$report = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReportDirectory)
# Leave enough space for the log names even with legacy Windows PowerShell path handling.
if ($report.Length -gt 225) { throw 'Choose a shorter report directory, for example .\Report01 in a folder close to the drive root.' }
if (Test-Path -LiteralPath $report) { throw 'Choose a new report directory to keep earlier observations.' }
[IO.Directory]::CreateDirectory($report) | Out-Null
$report = (Resolve-Path -LiteralPath $report).ProviderPath
$summary = Join-Path $report 'downloads.log'
# Setup and the legacy ZIP extractor can run out of filename space long
# before the requested report directory reaches the Windows path limit.
# Keep all summaries in the requested directory, including failed tests.
$working = $report
if ($report.Length -gt 118) {
    $base = [Environment]::GetFolderPath('LocalApplicationData')
    if (!$base -or ![IO.Path]::IsPathRooted($base)) { throw 'Choose a shorter report directory.' }
    $scratchName = 'ImageEditorCheck-' + [guid]::NewGuid().ToString('N')
    $working = Join-Path $base $scratchName
    if ($working.Length -gt 118 -or (Test-Path -LiteralPath $working)) {
        throw 'Choose a shorter report directory for setup and ZIP extraction.'
    }
    [IO.Directory]::CreateDirectory($working) | Out-Null
    if ((Resolve-Path -LiteralPath $working).ProviderPath -cne $working -or
        [IO.Path]::GetDirectoryName($working) -cne $base -or
        (Get-Item -LiteralPath $working).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Unexpected location for temporary checks.'
    }
    Write-Output "Using a short working folder. Generated samples and full test records stay in $working"
}
$trialName = 'extracted-' + [guid]::NewGuid().ToString('N')
$trial = Join-Path $working $trialName
[IO.Directory]::CreateDirectory($trial) | Out-Null
function Write-DownloadResult([string] $Line) {
    [IO.File]::AppendAllText($summary, $Line + [Environment]::NewLine)
    Write-Output $Line
}
function Assert-DownloadTree {
    $full = (Resolve-Path -LiteralPath $trial).ProviderPath
    if ($full -cne (Join-Path $working $trialName) -or [IO.Path]::GetDirectoryName($full) -cne $working -or
        (Get-Item -LiteralPath $working).Attributes -band [IO.FileAttributes]::ReparsePoint -or
        (Get-Item -LiteralPath $report).Attributes -band [IO.FileAttributes]::ReparsePoint -or
        (Get-Item -LiteralPath $full).Attributes -band [IO.FileAttributes]::ReparsePoint -or
        @(Get-ChildItem -LiteralPath $full -Recurse -Force -Attributes ReparsePoint).Count) {
        throw 'Unexpected location or link in the extracted files.'
    }
}
function Copy-CheckSummary([string] $Name) {
    if ($working -ceq $report) { return }
    $sourceLog = Join-Path $logFolder $Name
    if (Test-Path -LiteralPath $sourceLog -PathType Leaf) {
        [IO.File]::Copy($sourceLog, (Join-Path $reportLogs $Name), $false)
    }
}
Assert-DownloadTree
$setup = Join-Path $trial 'setup'
$portable = Join-Path $trial 'portable'
$options = @('/VERYSILENT','/NORESTART','/SP-','/NOCLOSEAPPLICATIONS','/NORESTARTAPPLICATIONS',
    '/SUPPRESSMSGBOXES','/EditorProbe=1',('/DIR="' + $setup + '"'),('/LOG="' + $report + '\extract.log"'))
$installer = Start-Process -FilePath (Join-Path $dist $packages.setup) -ArgumentList $options -PassThru -WindowStyle Hidden -Wait
if ($installer.ExitCode -ne 0) { throw "Setup extraction ended with code $($installer.ExitCode)" }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $dist $packages.portable), $portable)
Assert-DownloadTree

$folders = @{ setup=$setup; portable=(Join-Path $portable 'ImageEditor') }
$manifest = $null
foreach ($kind in $packages.Keys) {
    $folder = $folders[$kind]
    $files = @(Get-ChildItem -LiteralPath $folder -Recurse -Force -File)
    if ($files.Count -ne 237) { throw "Unexpected $kind file count" }
    $current = (Get-FileHash -LiteralPath (Join-Path $folder 'build.json') -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($manifest -and $manifest -cne $current) { throw 'The two packages have different build manifests.' }
    $manifest = $current
    Write-DownloadResult "DOWNLOAD $kind $($hashes[$packages[$kind]])"
    $reportLogs = Join-Path $report $kind
    [IO.Directory]::CreateDirectory($reportLogs) | Out-Null
    $logFolder = Join-Path $working $kind
    foreach ($software in 0,1) {
        $options = @('-NoProfile','-NonInteractive','-File',$driver,'-Test','Packaged',
            '-Folder',$folder,'-ReportFolder',$logFolder)
        if ($software) { $options += '-Software' }
        if ($RequireOffline) { $options += '-RequireOffline' }
        & $stock @options
        Copy-CheckSummary "Packaged-$software.log"
        if ($LASTEXITCODE) { throw "$kind software=$software failed. See the preserved report." }
        $log = Get-Content -LiteralPath (Join-Path $logFolder "Packaged-$software.log") -Raw -Encoding UTF8
        if (!$log.Contains("WINDOWS-MANIFEST-SHA256 $manifest") -or
            !$log.Contains('PASS Windows PowerShell verified all 236 package payload hashes.') -or
            !$log.Contains('PASS packaged import, bilingual text, zoom, recovery, project and all four export modes.')) {
            throw "Incomplete application check for $kind software=$software"
        }
        Write-DownloadResult "PASS $kind software=$software manifest=$manifest"
        if ($DesktopWorkflows) {
            foreach ($test in 'Files','Text') {
                if ($RequireOffline -and [System.Net.NetworkInformation.NetworkInterface]::GetIsNetworkAvailable()) {
                    throw 'Connection detected during offline check. Keep the incomplete report.'
                }
                $extra = @('-NoProfile','-NonInteractive','-File',$driver,'-Test',$test,'-Native',
                           '-Folder',$folder,'-ReportFolder',$logFolder)
                if ($software) { $extra += '-Software' }
                $label = $test
                if ($test -eq 'Text') {
                    $extra += '-DirectPaths'
                    $label = 'TextPaths'
                }
                & $stock @extra
                Copy-CheckSummary "$label-$software.log"
                if ($LASTEXITCODE) { throw "$kind $label software=$software failed. Keep the report for review." }
                $details = Get-Content -LiteralPath (Join-Path $logFolder "$label-$software.log") -Encoding UTF8 -Raw
                if (!$details.Contains("WINDOWS-MANIFEST-SHA256 $manifest") -or
                    !$details.Contains('UI Automation workflow completed, exit 0.')) { throw 'Missing desktop results' }
                if ($test -eq 'Files') {
                    if ($details -notmatch 'PASS Windows rotated PNG pixels=23040 alphaError=0 premultipliedError=[01]\r?\n' -or
                        !$details.Contains('Independent Windows decode and source hash passed.')) { throw 'Unverified rotation' }
                } elseif (!$details.Contains('PASS direct Save dialog and independently read Unicode project text') -or
                          !$details.Contains('PASS native Windows multiline English and Arabic character input') -or
                          !$details.Contains('PASS Windows committed IME character message')) {
                    throw 'Unverified project text'
                }
                Write-DownloadResult "PASS desktop $kind $label software=$software manifest=$manifest"
            }
        }
    }
}
Assert-DownloadTree
if ($RequireOffline -and [System.Net.NetworkInformation.NetworkInterface]::GetIsNetworkAvailable()) {
    throw 'Active adapter at the end of offline checks. Keeping the report for review.'
}
if (@(Get-ChildItem -LiteralPath $trial -Recurse -Force -File).Count -ne 474) {
    throw 'Unexpected additional files. Keeping both extracted packages.'
}
if (!$KeepExtracted) { Remove-Item -LiteralPath $trial -Recurse -Force }
Write-DownloadResult "PASS setup and portable archive in both rendering modes. Offline required $($RequireOffline.IsPresent)."
