#requires -Version 7.2
[CmdletBinding()]
param([switch]$Test,[switch]$Package,[switch]$Setup,[string]$Compiler,[switch]$Offline,
    [string]$OutputDirectory=(Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_NOLOGO = '1'
if ($IsWindows -and (Test-Path -LiteralPath "$env:LOCALAPPDATA\ImageEditor.Build\dotnet\sdk\10.0.405")) {
    $cache = "$env:LOCALAPPDATA\ImageEditor.Build"
    $env:DOTNET_ROOT = Join-Path $cache dotnet
    $env:DOTNET_CLI_HOME = Join-Path $cache home
    $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
    $env:NUGET_PACKAGES = Join-Path $cache nuget
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $cache http
    if (!$env:ImageEditorArtifacts) { $env:ImageEditorArtifacts = Join-Path $cache out }
    if (!$Compiler -and (Test-Path "$cache\inno\tools\ISCC.exe")) { $Compiler="$cache\inno\tools\ISCC.exe" }
}
if (!$env:ImageEditorArtifacts) { $env:ImageEditorArtifacts = Join-Path $PSScriptRoot artifacts }
function Invoke-EditorDotnet {
    & dotnet @args
    if ($LASTEXITCODE) { throw "dotnet failed with exit code $LASTEXITCODE." }
}
if ($Offline) {
    $localSource=if ($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{Join-Path $HOME '.nuget/packages'}
    Invoke-EditorDotnet restore ImageEditor.slnx --locked-mode --source $localSource
} else { Invoke-EditorDotnet restore ImageEditor.slnx --locked-mode }
Invoke-EditorDotnet build ImageEditor.slnx -c Release --no-restore
if ($Test) {
    $rid=if ($IsWindows) {'win-x64'} else {'linux-x64'}
    $check=Join-Path $env:ImageEditorArtifacts "verify-$rid"
    Invoke-EditorDotnet publish tests/Editor.Tests -c Release -r $rid --self-contained true --no-restore -o $check
    $testApp=Join-Path $check $(if ($IsWindows){'Editor.Tests.exe'}else{'Editor.Tests'})
    $cases=@('--large','--roundtrip','--preview-pixels','--native-pixels','--lifetime','--ui','--flow','--recovery-ui','--access')
    if ($IsWindows){ $cases+='--transfer' }
    foreach($case in $cases) {
        & $testApp $case
        if($LASTEXITCODE){throw "Check failed for $case"}
    }
    $python=if ($IsWindows){'python.exe'}else{'python3'}
    & $python -B "$PSScriptRoot/tests/verify_locale.py"
    if ($LASTEXITCODE) { throw 'Localization catalog verification failed.' }
}
if ($Package -or $Setup) {
    $OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory,$PSScriptRoot)
    $stage=Join-Path $env:ImageEditorArtifacts ("publish-"+[guid]::NewGuid().ToString('N'))
    $win=Join-Path $stage win
    $linux=Join-Path $stage linux
    foreach ($os in 'win','linux') {
        Invoke-EditorDotnet publish src/Editor.Desktop -c Release -r "$os-x64" --self-contained true --no-restore '-p:DebugType=None' -o (Join-Path $stage $os)
    }
    if ($Test) {
        $appFolder=if ($IsWindows){$win}else{$linux}
        foreach($dll in 'ImageEditor.dll','Editor.Engine.dll','Avalonia.Base.dll','Avalonia.Controls.dll','SkiaSharp.dll') {
            if((Get-FileHash -LiteralPath "$appFolder/$dll").Hash -ne (Get-FileHash -LiteralPath "$check/$dll").Hash) {
                throw "Published application differs from the tested code for $dll"
            }
        }
    }
    & "$PSScriptRoot/packaging/publish.ps1" -WinFolder $win -LinuxFolder $linux -Output $OutputDirectory -Setup:$Setup -Compiler $Compiler
    $python=if ($IsWindows){'python.exe'}else{'python3'}
    & $python -B "$PSScriptRoot/tests/verify_packages.py" "$OutputDirectory"
    if ($LASTEXITCODE) { throw 'Distribution checks failed.' }
}
