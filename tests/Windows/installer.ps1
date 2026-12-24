#requires -Version 7.2
# Check real release bytes without registering anything on the user's desktop.
# The lifecycle pass compiles the same installer with a private app ID, shortcut
# destinations and HKCU key. It never registers a real uninstaller or file type.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Distribution,
      [Parameter(Mandatory)][string]$Compiler,
      [Parameter(Mandatory)][string]$ReportDirectory,
      [Parameter(Mandatory)][string]$Preview,
      [Parameter(Mandatory)][string]$Fixture)
$ErrorActionPreference='Stop'
if(!$IsWindows){throw 'Requires Windows'}
$root=(Resolve-Path -LiteralPath "$PSScriptRoot\..\..").Path
$source="$root\packaging\Setup.iss"
$report=(Resolve-Path -LiteralPath $ReportDirectory).Path
$win=(Resolve-Path -LiteralPath "$Distribution\Windows").Path
$previewWin=(Resolve-Path -LiteralPath $Preview).Path
$fixturePath=(Resolve-Path -LiteralPath $Fixture).Path
$testId=[Guid]::NewGuid().ToString('N')
$reg="HKCU:\Software\ImageEditor.Build\Tests\$testId"
$base=Join-Path $report "Installer-$testId"
if((Test-Path -LiteralPath $base) -or (Test-Path -LiteralPath $reg)){throw 'Duplicate test ID'}
$install=Join-Path $base 'App 1 دورة'
# Exercise the last allowed installation directory and the very next length.
$longestFile = (Get-ChildItem -LiteralPath $win -Recurse -File -Force |
    ForEach-Object { [IO.Path]::GetRelativePath($win,$_.FullName).Length } |
    Measure-Object -Maximum).Maximum
$maxFolder = 258 - $longestFile
if ($base.Length + 1 -ge $maxFolder) { throw 'Choose a shorter report root for the boundary tests.' }
$probe = Join-Path $base ('p' * ($maxFolder - $base.Length - 1))
$tooLong = $probe + 'x'
$log=Join-Path $report 'installer.log'
[IO.Directory]::CreateDirectory($base) | Out-Null
[IO.File]::WriteAllText($log,'')
function Write-Checked([string]$message){
    [IO.File]::AppendAllText($log,$message+[Environment]::NewLine)
    Write-Output $message
}
function Invoke-InstallerTest([string]$binary,[string[]]$opts){
    $p=Start-Process -FilePath $binary -ArgumentList $opts -WindowStyle Hidden -PassThru -Wait
    if($p.ExitCode -ne 0){ throw "Test process failed with exit $($p.ExitCode): $binary"}
}
function Install-EditorPackage([string]$file,[string]$folder,[string]$name,[string[]]$opts){
    if($folder -notin $install,$probe){throw 'Unexpected install target'}
    $switches=@('/VERYSILENT','/NORESTART','/SP-','/NOCLOSEAPPLICATIONS','/NORESTARTAPPLICATIONS','/SUPPRESSMSGBOXES',
        ('/DIR="'+$folder+'"'),('/LOG="'+$base+'\'+$name+'.log"'))+$opts
    Invoke-InstallerTest $file $switches
}
function Compare-EditorInstall([string]$folder,[string]$expected){
    $n=0
    foreach($file in (Get-ChildItem -LiteralPath $expected -Recurse -File -Force)){
        $relative=[IO.Path]::GetRelativePath($expected,$file.FullName)
        if((Get-FileHash -LiteralPath "$folder\$relative").Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash){
            throw "Installed content mismatch $relative"
        }
        $n++
    }
    Write-Checked "PASS $n installed files match the expected build."
}
function New-TestSetup([string]$folder,[string]$key){
    $out=Join-Path $base $key
    [IO.Directory]::CreateDirectory($out) | Out-Null
    $longest = (Get-ChildItem -LiteralPath $folder -Recurse -File -Force |
        ForEach-Object { [IO.Path]::GetRelativePath($folder,$_.FullName).Length } |
        Measure-Object -Maximum).Maximum
    & $Compiler /Q "/DSourceFolder=$folder" "/DOutputFolder=$out" "/DLongestRelativePath=$longest" "/DAcceptance=$testId" $source *> "$base\$key-compile.log"
    if($LASTEXITCODE -ne 0){throw "Installer compilation failed, see $base\$key-compile.log"}
}
function Test-Preserved {
    foreach($path in $kept.Keys){
        if((Get-FileHash -LiteralPath $path).Hash -ne $kept[$path]){throw "Retention failed for $path"}
    }
}
function Test-TestInstall([string]$kind,[string]$product){
    if([Diagnostics.FileVersionInfo]::GetVersionInfo("$install\ImageEditor.exe").ProductVersion -ne $product){throw 'Version mismatch'}
    $key=Get-Item -LiteralPath "$reg\ImageEditor.Document\shell\open\command"
    if($key.GetValue('') -ne ('"'+$install+'\ImageEditor.exe" "%1"')){throw 'Incorrect Open with command'}
    if(!(Test-Path -LiteralPath "$reg\.imedproj\OpenWithProgids")){throw 'Missing project handler'}
    foreach($dir in 'Start','Desktop'){
        if(!(Test-Path -LiteralPath "$install\TestShortcuts\$dir\Image Editor.lnk")){throw "Missing $dir shortcut"}
    }
    $options=@('--smoke-test')
    if($product -eq '1.0.0'){$options+=@('--software',('"'+$fixturePath+'"'))}
    Invoke-InstallerTest "$install\ImageEditor.exe" $options
    Test-Preserved
    Write-Checked "PASS $kind to $product, private Open with, menu, desktop, startup and user data."
}
function Uninstall-EditorTest([string]$kind){
    $uninstall=Get-ChildItem -LiteralPath $install -File -Filter 'unins*.exe'
    if(@($uninstall).Count -ne 1){throw 'Expected one uninstaller'}
    Invoke-InstallerTest $uninstall.FullName @('/VERYSILENT','/NORESTART','/SUPPRESSMSGBOXES',('/LOG="'+$base+'\remove-'+$kind+'.log"'))
    if((Test-Path -LiteralPath $reg) -or (Test-Path -LiteralPath "$install\ImageEditor.exe")){throw 'Uninstall left test registration or app'}
    if(@(Get-ChildItem -LiteralPath $install -File -Filter '*.lnk' -Recurse).Count){throw 'Uninstall left a shortcut'}
    Test-Preserved
    Write-Checked "PASS $kind uninstall removed binaries, shortcuts and test registry entries, kept projects and other files."
}
try{
    $setupHash=(Get-FileHash -LiteralPath "$Distribution\ImageEditor-Setup.exe" -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Checked "INSTALLER-SHA256 $setupHash"
    $kept=@{}
    foreach($f in 'Saved project.imedproj','Drafts\Recovery.imedproj','UserData\display.json','Exports\final.png'){
        $dest=Join-Path $base $f
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))|Out-Null
        if($f.EndsWith('.png')){Copy-Item -LiteralPath "$root\tests\Fixtures\edges.png" -Destination $dest}
        elseif($f.EndsWith('.json')){[IO.File]::WriteAllText($dest,'{"theme":"Dark","textPercent":150}')}
        else{Copy-Item -LiteralPath $fixturePath -Destination $dest}
        $kept[$dest]=(Get-FileHash -LiteralPath $dest).Hash
    }
    # A failed upgrade must leave an existing file in the chosen folder intact.
    [IO.Directory]::CreateDirectory($tooLong) | Out-Null
    $sentinel = Join-Path $tooLong 'Getting started.txt'
    [IO.File]::WriteAllText($sentinel,'Existing file')
    $blockedLog = Join-Path $base 'too-long.log'
    $blockedArgs = @('/VERYSILENT','/NORESTART','/SP-','/NOCLOSEAPPLICATIONS','/NORESTARTAPPLICATIONS',
        '/SUPPRESSMSGBOXES','/EditorProbe=1',('/DIR="'+$tooLong+'"'),('/LOG="'+$blockedLog+'"'))
    $blocked = Start-Process -FilePath "$Distribution\ImageEditor-Setup.exe" -ArgumentList $blockedArgs -WindowStyle Hidden -PassThru -Wait
    if ($blocked.ExitCode -ne 7 -or !(Select-String -LiteralPath $blockedLog -SimpleMatch -Pattern 'Choose a shorter folder' -Quiet) -or
        (Select-String -LiteralPath $blockedLog -SimpleMatch -Pattern 'Installing the file.' -Quiet) -or
        @(Get-ChildItem -LiteralPath $tooLong -Force).Count -ne 1 -or
        [IO.File]::ReadAllText($sentinel) -cne 'Existing file') {
        throw 'The long destination must stop before replacing existing content.'
    }
    Write-Checked "PASS setup refused $($tooLong.Length) characters before writing and preserved the existing file."
    Install-EditorPackage "$Distribution\ImageEditor-Setup.exe" $probe probe @('/EditorProbe=1')
    Compare-EditorInstall $probe $win
    if(@(Get-ChildItem -LiteralPath $probe -File -Filter 'unins*.exe').Count){throw 'Probe created an uninstaller'}
    Invoke-InstallerTest "$probe\ImageEditor.exe" @('--smoke-test',('"'+$fixturePath+'"'))
    Write-Checked "PASS setup opened the test project at the $maxFolder character folder limit."
    Write-Checked 'PASS release setup extraction, the preview project and installed workflow.'
    $zip=Get-Item -LiteralPath "$Distribution\ImageEditor-1.0.0-win-x64.zip"
    [System.IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName,"$base\Zip")
    Compare-EditorInstall "$base\Zip\ImageEditor" $win
    Invoke-InstallerTest "$base\Zip\ImageEditor\ImageEditor.exe" @('--smoke-test','--software',('"'+$fixturePath+'"'))
    Write-Checked 'PASS portable ZIP opens the preview project, self-contained in a new directory.'
    New-TestSetup $previewWin Previous
    New-TestSetup $win Current
    $options=@('/TASKS="start,desktop,projects"')
    Install-EditorPackage "$base\Previous\ImageEditor-Setup.exe" $install old $options
    $own=Join-Path $install 'a project saved by the user.imedproj'
    Copy-Item -LiteralPath $fixturePath -Destination $own
    $kept[$own]=(Get-FileHash -LiteralPath $own).Hash
    Test-TestInstall Install '0.1.0'
    Install-EditorPackage "$base\Current\ImageEditor-Setup.exe" $install upgrade $options
    Compare-EditorInstall $install $win
    Test-TestInstall Upgrade '1.0.0'
    Uninstall-EditorTest upgrade
    Install-EditorPackage "$base\Previous\ImageEditor-Setup.exe" $install rollback $options
    Test-TestInstall Rollback '0.1.0'
    Uninstall-EditorTest rollback
    Install-EditorPackage "$base\Current\ImageEditor-Setup.exe" $install fresh $options
    Test-TestInstall Fresh '1.0.0'
    Uninstall-EditorTest final
    Write-Checked 'PASS Windows lifecycle complete. Private registration targets used throughout.'
    $resolved=(Resolve-Path -LiteralPath $base).Path
    if($resolved -cne (Join-Path $report "Installer-$testId") -or (Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint -or
       @(Get-ChildItem -LiteralPath $resolved -Recurse -Force -Attributes ReparsePoint).Count){throw 'Unexpected test path'}
    Remove-Item -LiteralPath $resolved -Recurse -Force
}catch{
    [IO.File]::AppendAllText($log,$_.Exception.Message+[Environment]::NewLine)
    throw
}
