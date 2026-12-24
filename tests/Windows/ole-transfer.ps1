# Run the opt-in Windows interoperability check after the published application
# and tests have been built. No shared clipboard is read, written or cleared.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Distribution,
    [Parameter(Mandatory)][string]$Runner,
    [Parameter(Mandatory)][string]$Reports
)
$ErrorActionPreference="Stop"
$package=(Resolve-Path -LiteralPath "$Distribution\Windows").Path
$testBin=Split-Path -Parent (Resolve-Path -LiteralPath $Runner).Path
$project="$PSScriptRoot\OleTransfer"
if(!(Test-Path -LiteralPath "$testBin\Avalonia.Headless.dll" -PathType Leaf)){
    throw "Supply the published Windows test runner."
}
$null=New-Item -ItemType Directory -Path $Reports -Force
$Reports=(Resolve-Path -LiteralPath $Reports).Path
$manifest=(Get-Content -LiteralPath "$package\build.json" -Raw|ConvertFrom-Json -AsHashtable).sha256
$log="$Reports\interop-win.log"
$bin=Join-Path $Reports ('OleTransfer-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $bin
dotnet restore $project --locked-mode -p:NuGetAudit=false "-p:EditorBin=$testBin" -v:q
if($LASTEXITCODE){throw "Transfer test restore failed"}
dotnet build $project -c Release --no-restore "-p:EditorBin=$testBin" -o $bin -v:q
if($LASTEXITCODE){throw "Transfer test build failed"}
$matched=0
foreach($item in Get-ChildItem -LiteralPath $bin -Filter *.dll -File){
    if($item.Name -eq 'OleTransfer.dll'){continue}
    if($item.Name -in 'Avalonia.Headless.dll','Avalonia.Fonts.Inter.dll'){
        if((Get-FileHash -LiteralPath $item.FullName).Hash -ne (Get-FileHash -LiteralPath (Join-Path $testBin $item.Name)).Hash){throw "Unexpected test library"}
        continue
    }
    if((Get-FileHash -LiteralPath $item.FullName).Hash -ne $manifest[$item.Name]){throw "Different library $($item.Name)"}
    $matched++
}
foreach($name in 'ImageEditor.dll','Editor.Engine.dll','Avalonia.Win32.dll','Avalonia.Base.dll','Avalonia.Skia.dll','MicroCom.Runtime.dll','libSkiaSharp.dll'){
    if(!(Test-Path -LiteralPath "$bin\$name" -PathType Leaf)){throw "Missing $name"}
}
"WINDOWS-MANIFEST-SHA256 "+(Get-FileHash -LiteralPath "$package\build.json").Hash.ToLowerInvariant()|Set-Content -LiteralPath $log
"PASS matched $matched release libraries in OLE test"|Add-Content -LiteralPath $log
& "$bin\OleTransfer.exe" *>> $log
$status=$LASTEXITCODE
Get-Content -LiteralPath $log
if($status){throw "Cross-process transfer failed ($status)"}
