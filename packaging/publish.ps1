#requires -Version 7.2
param([Parameter(Mandatory)][string]$WinFolder,[Parameter(Mandatory)][string]$LinuxFolder,
      [Parameter(Mandatory)][string]$Output,[switch]$Setup,[string]$Compiler)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$version=([xml](Get-Content -Raw -LiteralPath "$root/Directory.Build.props")).Project.PropertyGroup.Version
$Output=[IO.Path]::GetFullPath($Output)
if(!$Setup -and (Test-Path -LiteralPath "$Output/ImageEditor-Setup.exe")){
    throw 'A setup file is already here. Build with -Setup or choose a fresh output directory.'
}
function Assert-EditorReadyToRun([string]$Path) {
    $file=[IO.File]::OpenRead($Path)
    try {
        $reader=[System.Reflection.PortableExecutable.PEReader]::new($file)
        try {
            $directory=$reader.PEHeaders.CorHeader.ManagedNativeHeaderDirectory
            if($directory.Size -lt 4 -or $reader.GetSectionData($directory.RelativeVirtualAddress).GetReader().ReadUInt32() -ne 0x00525452) {
                throw "Expected a ReadyToRun image in $Path"
            }
        } finally {$reader.Dispose()}
    } finally {$file.Dispose()}
}
$fontFiles=[ordered]@{}
foreach($f in Get-ChildItem "$root/src/Editor.Desktop/Assets/Fonts" -Filter '*.ttf'){
    $fontFiles[$f.Name]=(Get-FileHash -LiteralPath $f.FullName).Hash
}
New-Item -ItemType Directory -Path $Output -Force | Out-Null
$python=if ($IsWindows){'python.exe'}else{'python3'}
foreach ($os in 'win','linux') {
    $linux=$os -eq 'linux'
    $folder=if($linux){$LinuxFolder}else{$WinFolder}
    $app=if($linux){'ImageEditor'}else{'ImageEditor.exe'}
    if(!(Test-Path -LiteralPath "$folder/$app")){throw "Missing published $app"}
    $runtime=(Get-Content -Raw -LiteralPath "$folder/ImageEditor.runtimeconfig.json" | ConvertFrom-Json).runtimeOptions.includedFrameworks[0].version
    if ($runtime -ne '10.0.16'){throw 'Unexpected .NET runtime version'}
    Copy-Item -LiteralPath "$PSScriptRoot/Getting started.txt" -Destination $folder -Force
    Copy-Item -Path "$PSScriptRoot/Notices/*" -Destination "$folder/Notices" -Force
    if ($linux) {
        Copy-Item -LiteralPath "$PSScriptRoot/install-launcher.sh" -Destination $folder -Force
        # The entry point sets the memory policy before glibc and the CLR
        # create worker threads. Keep the original self-contained ELF intact.
        $linuxHost = Get-Item -LiteralPath (Join-Path $folder 'ImageEditor') -Force
        $header = [IO.File]::ReadAllBytes($linuxHost.FullName)
        if ($linuxHost.Attributes -band [IO.FileAttributes]::ReparsePoint -or
            [Convert]::ToHexString($header,0,4) -ne '7F454C46' -or
            (Test-Path -LiteralPath "$folder/ImageEditor.bin")) {
            throw 'Expected a fresh Linux publish folder with a native ImageEditor executable.'
        }
        Rename-Item -LiteralPath $linuxHost.FullName -NewName 'ImageEditor.bin'
        $launcher = [IO.File]::ReadAllText("$PSScriptRoot/start-linux.sh").Replace([string][char]13,'')
        [IO.File]::WriteAllText("$folder/ImageEditor",$launcher,[Text.UTF8Encoding]::new($false))
        if (!$IsWindows) {
            & chmod 755 -- "$folder/ImageEditor"
            if ($LASTEXITCODE) { throw 'Unable to set the Linux launcher permissions.' }
        }
    }
    foreach($dll in 'ImageEditor.dll','Editor.Engine.dll','Avalonia.Base.dll','Avalonia.Controls.dll') {
        Assert-EditorReadyToRun (Join-Path $folder $dll)
    }
    $manifest=[ordered]@{}
    $libraries=(Get-Content -Raw -LiteralPath "$folder/ImageEditor.deps.json" | ConvertFrom-Json).libraries
    foreach($library in $libraries.PSObject.Properties.Name | Sort-Object) {
        $key,$v=$library.Split('/')
        if($key -in 'ImageEditor','Editor.Engine'){
            if($v -ne $version){throw "Unexpected $key build version $v"}
        }else{$manifest[$key]=$v}
    }
    $fileHashes=[ordered]@{}
    foreach($file in Get-ChildItem -Recurse -File -LiteralPath $folder | Sort-Object FullName) {
        $relative=[IO.Path]::GetRelativePath($folder,$file.FullName).Replace('\','/')
        if($relative -ne 'build.json'){$fileHashes[$relative]=(Get-FileHash -LiteralPath $file.FullName).Hash}
    }
    $report=[ordered]@{product='Image Editor';version=$version;rid="$os-x64";configuration='Release';selfContained=$true;readyToRun=$true;sdk='10.0.405';runtime=$runtime;dependencies=$manifest;fonts=$fontFiles;sha256=$fileHashes}
    [IO.File]::WriteAllText("$folder/build.json",($report|ConvertTo-Json -Depth 6))
    if($linux){
        & $python -B "$PSScriptRoot/archive.py" $folder "$Output/ImageEditor-$version-linux-x64.tar.gz" --linux
    }else{
        & $python -B "$PSScriptRoot/archive.py" $folder "$Output/ImageEditor-$version-win-x64.zip"
    }
    if($LASTEXITCODE){throw "Archive verification failed for $os"}
    if(!$linux) {
        $unpacked=Join-Path $Output Windows
        if(Test-Path -LiteralPath $unpacked) {
            $previous=Get-Content -Raw -LiteralPath "$unpacked/build.json" | ConvertFrom-Json -AsHashtable
            if($previous.product -ne 'Image Editor' -or $previous.version -ne $version){throw 'Choose a new output directory for each version.'}
            foreach($f in Get-ChildItem -Recurse -Force -LiteralPath $unpacked) {
                if($f.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link in distribution.'}
                if($f.PSIsContainer -or $f.Name -eq 'build.json'){continue}
                $name=[IO.Path]::GetRelativePath($unpacked,$f.FullName).Replace('\','/')
                if(!$fileHashes.Contains($name) -or (Get-FileHash -LiteralPath $f.FullName).Hash -ne $previous.sha256[$name]){
                    throw "Unexpected or modified unpacked file $name. Choose a fresh output."
                }
            }
        }
        [IO.Directory]::CreateDirectory($unpacked) | Out-Null
        Copy-Item -Path "$folder/*" -Destination $unpacked -Recurse -Force
    }
}
if ($Setup) {
    if (!$Compiler) { $Compiler=(Get-Command ISCC.exe -ErrorAction Stop).Source }
    $sourcePath = (Resolve-Path -LiteralPath $WinFolder).Path
    $longest = (Get-ChildItem -LiteralPath $sourcePath -Recurse -File -Force |
        ForEach-Object { [IO.Path]::GetRelativePath($sourcePath,$_.FullName).Length } |
        Measure-Object -Maximum).Maximum
    & $Compiler /Qp "/DSourceFolder=$sourcePath" "/DOutputFolder=$Output" "/DLongestRelativePath=$longest" "$PSScriptRoot/Setup.iss"
    if($LASTEXITCODE){throw 'Setup build failed'}
}
$files=Get-ChildItem -File -LiteralPath $Output | Where-Object { $_.Name -in @("ImageEditor-$version-linux-x64.tar.gz","ImageEditor-$version-win-x64.zip",'ImageEditor-Setup.exe') }
$sums=foreach($file in $files){(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()+'  '+$file.Name}
[IO.File]::WriteAllLines("$Output/SHA256SUMS.txt",[string[]]$sums)
$files|Format-Table Name,Length
