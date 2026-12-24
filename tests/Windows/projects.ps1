#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Distribution,[Parameter(Mandatory)][string]$Runner,
    [Parameter(Mandatory)][string]$Reports,[Parameter(Mandatory)][string]$Exchange)
$ErrorActionPreference='Stop'
if(!$IsWindows){throw "The Windows package is required"}
$exe=(Resolve-Path -LiteralPath "$Distribution\Windows\ImageEditor.exe").Path
$qa=(Resolve-Path -LiteralPath $Reports).Path
$preview=(Resolve-Path -LiteralPath "$PSScriptRoot\..\Fixtures\preview-v0.1.imedproj").Path
if((Get-FileHash -LiteralPath $preview).Hash -ne '642E1AD2066B90AE0F4A8A782A44C7ECAD85388055D71FDE2F5963A573F37CCA'){
    throw 'The preview fixture changed'
}
$guests=@('debian-x11-cross','debian-xwayland-cross','ubuntu-x11-cross','ubuntu-xwayland-cross')
$manifest=(Get-FileHash -LiteralPath "$Distribution\Windows\build.json").Hash.ToLowerInvariant()
$reportsText=@("WINDOWS-MANIFEST-SHA256 $manifest")
foreach($name in @('windows')+$guests){
    $path=if($name -eq 'windows'){"$Exchange\cross.imedproj"}else{"$qa\$name.imedproj"}
    $digest=(Get-FileHash -LiteralPath $path).Hash
    $reportsText+="TRANSFER $name $($digest.ToLowerInvariant())"
    $reportsText+=@(& $Runner --cross $path)
    if($LASTEXITCODE){ throw 'Layout verification failed' }
    if((Get-FileHash -LiteralPath $path).Hash -ne $digest){throw 'Project changed during test'}
}
$reportsText | Tee-Object -FilePath "$qa\cross-final.log"
foreach($name in @('preview')+$guests){
    $source=if($name -eq 'preview'){$preview}else{"$qa\$name.imedproj"}
    $digest=(Get-FileHash -LiteralPath $source).Hash
    foreach($mode in 'normal','software'){
        $log="$qa\smoke-$name-$mode"
        $flags=@('--smoke-test')
        if($mode -eq 'software'){$flags+='--software'}
        $flags+='"'+$source+'"'
        $process=Start-Process -FilePath $exe -ArgumentList $flags -WorkingDirectory (Split-Path $exe) -WindowStyle Hidden -PassThru -RedirectStandardOutput "$log.log" -RedirectStandardError "$log.err"
        try{
            if(!$process.WaitForExit(60000)){
                $process.Kill()
                throw 'Packaged application did not finish'
            }
            $process.WaitForExit()
            $output=Get-Content -LiteralPath "$log.log" -Raw
            if($process.ExitCode -or !$output.Contains('Cross-platform project opened and rendered.') -or !$output.Contains('four output modes passed.')){
                throw "Packaged workflow failed for $name on $mode"
            }
            if((Get-FileHash -LiteralPath $source).Hash -ne $digest){throw 'Source changed'}
            Add-Content -LiteralPath "$log.log" -Value "WINDOWS-MANIFEST-SHA256 $manifest"
            Add-Content -LiteralPath "$log.log" -Value "TRANSFER $name $($digest.ToLowerInvariant())"
            Write-Output "PASS $name $mode"
        }finally{$process.Dispose()}
    }
}
