#requires -Version 7.2
# This run creates synthetic projects and launches fresh worker processes.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Distribution,
      [Parameter(Mandatory)][string]$Runner,
      [Parameter(Mandatory)][string]$Reports)
$ErrorActionPreference='Stop'
if(!$IsWindows){throw 'This comparison uses the Windows payload.'}
$win=(Resolve-Path -LiteralPath "$Distribution\Windows").Path
$tests=(Resolve-Path -LiteralPath $Runner).Path
$dir=Split-Path -Parent $tests
[IO.Directory]::CreateDirectory($Reports)|Out-Null
$manifest=Get-Content -Raw -LiteralPath "$win\build.json"|ConvertFrom-Json -AsHashtable
foreach($file in 'ImageEditor.dll','Editor.Engine.dll','Avalonia.Base.dll','SkiaSharp.dll','libSkiaSharp.dll'){
    $digest=$manifest.sha256[$file]
    if(!$digest -or $digest -ne (Get-FileHash -LiteralPath "$win\$file").Hash -or $digest -ne (Get-FileHash -LiteralPath "$dir\$file").Hash){
        throw "Unexpected binary for $file"
    }
}
$identity=(Get-FileHash -LiteralPath "$win\build.json").Hash.ToLowerInvariant()
foreach($size in 12,48){
    $flags=@('--jpeg-profile')
    if($size -eq 48){$flags+='--48'}
    $log=Join-Path $Reports "jpeg-$size.log"
    Set-Content -LiteralPath $log -Value "WINDOWS-MANIFEST-SHA256 $identity"
    & $tests @flags *>> $log
    if($LASTEXITCODE -ne 0){throw "JPEG profile failed at $size MP"}
    $count=(Select-String -LiteralPath $log -Pattern '^JPEG-PAIR ').Count
    if($count -ne 4){throw "Incomplete profile at $size MP"}
    "PASS $size MP, $count paired native JPEG renders in separate processes"
}
