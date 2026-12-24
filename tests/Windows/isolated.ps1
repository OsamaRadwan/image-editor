#requires -Version 5.1
# Keep UI Automation and any optional screen reader on an isolated non-input desktop.
# This launcher never switches the user's visible desktop, sends global keys or changes settings.
[CmdletBinding()]
param([ValidateSet('Access','Files','Text','Launch','Bench','Extended','Sustained','Pan','Profile','Interactions','Packaged')][string]$Test='Access',
    [Parameter(Mandatory)][string]$Folder,[string]$Reader,[string]$ReportFolder,
    [string]$Tests,[switch]$Native,[switch]$Software,[ValidateRange(1,100)][int]$Repeat=30,
    [string]$CompareWith,[switch]$RequireOffline,[switch]$EnterButtons,[switch]$DirectPaths,
    [ValidateSet('DirectComposition','LowLatencyDxgiSwapChain','RedirectionSurface','WinUIComposition')][string]$Mode='DirectComposition',
    [ValidateRange(4,64)][int]$CacheMB=12)
$ErrorActionPreference='Stop'
if([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT){throw 'Requires Windows'}
# A process started by another host can inherit a different module search path.
if ($PSVersionTable.PSEdition -eq 'Desktop') {
    Import-Module "$PSHOME\Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1" -ErrorAction Stop
}
if($RequireOffline -and $Test -ne 'Packaged'){throw 'RequireOffline applies to the Packaged check'}
if($EnterButtons -and ($Test -ne 'Access' -or !$Native -or $CompareWith)){
    throw 'EnterButtons requires the native Access test'
}
if($DirectPaths -and (!$Native -or $Test -notin 'Access','Files','Text')){throw 'DirectPaths needs an interactive file workflow with -Native'}
$env:IE_DIRECT_PATHS=[string][int]$DirectPaths.IsPresent
$env:IE_ENTER_BUTTONS=[string][int]$EnterButtons.IsPresent
$env:IE_OFFLINE=[string][int]$RequireOffline.IsPresent
$Folder=(Resolve-Path -LiteralPath $Folder).Path
if(!(Test-Path -LiteralPath "$Folder\ImageEditor.exe")){throw 'Publish folder required'}
if(!$ReportFolder){$ReportFolder=Join-Path ([IO.Path]::GetTempPath()) ('ImageEditor-Results-'+[guid]::NewGuid().ToString('N'))}
[IO.Directory]::CreateDirectory($ReportFolder)|Out-Null
$ReportFolder=(Resolve-Path -LiteralPath $ReportFolder).Path
Add-Type -TypeDefinition @"
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
public static class EditorTestDesktop {
 [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
 struct StartupInfo {
    public int size;
    public string reserved,desktop,title;
    public int x,y,width,height,charsX,charsY,attr,flags;
    public short showWord,reservedWord;
    public IntPtr reservedPtr,stdin,stdout,stderr;
 }
 [StructLayout(LayoutKind.Sequential)]
 struct ProcessInfo { public IntPtr process,thread; public int id,threadId; }
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, uint flags, uint permissions, IntPtr attributes);
 [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr desktop);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool CreateProcessW(string name,StringBuilder args,IntPtr sa,IntPtr ta,bool inherit,uint flags,
    IntPtr env,string cwd,ref StartupInfo startup, out ProcessInfo process);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
 [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(IntPtr handle,uint ms);
 [DllImport("kernel32.dll")]static extern bool GetExitCodeProcess(IntPtr process,out int result);
 public static int Run(string desktop,string host,string script,string dir,bool automationMta) {
    var h=CreateDesktopW(desktop,IntPtr.Zero,IntPtr.Zero,0,0x01ff,IntPtr.Zero);
    if(h==IntPtr.Zero)throw new Win32Exception();
    try {
        var si=new StartupInfo{size=Marshal.SizeOf(typeof(StartupInfo)),desktop=desktop,flags=1,showWord=0};
        // Use the same UI Automation apartment for the with-reader and
        // without-reader accessibility workflows on the private desktop.
        var apartment=automationMta?" -Mta":"";
        var args=new StringBuilder("\""+host+"\" -NoLogo -NoProfile -NonInteractive"+apartment+" -File \""+script+"\"");
        ProcessInfo info;
        if(!CreateProcessW(host,args,IntPtr.Zero,IntPtr.Zero,false,0x08000000,IntPtr.Zero,dir,ref si,out info))throw new Win32Exception();
        CloseHandle(info.thread);
        try{
            if(WaitForSingleObject(info.process,1200000)!=0)throw new TimeoutException();
            int result;if(!GetExitCodeProcess(info.process,out result))throw new Win32Exception();
            return result;
        } finally{CloseHandle(info.process);}
    } finally{CloseDesktop(h);}
 }
}
"@
$desk='ImageEditorQA-'+[guid]::NewGuid().ToString('N')
$env:IE_DESK=$desk
$env:IE_BINARY=$Folder
$env:IE_CANDIDATE=''
if($CompareWith){
    if($Test -ne 'Launch'){throw 'CompareWith requires the Launch test'}
    $env:IE_CANDIDATE=(Resolve-Path -LiteralPath $CompareWith).Path
    if(!(Test-Path -LiteralPath "$env:IE_CANDIDATE\ImageEditor.exe" -PathType Leaf)){throw 'Second publish folder required'}
}
$env:IE_PAYLOAD=''
if(Test-Path -LiteralPath "$Folder\build.json"){
    $env:IE_PAYLOAD=(Get-FileHash -Algorithm SHA256 -LiteralPath "$Folder\build.json").Hash.ToLowerInvariant()
    if($Test -in 'Interactions','Bench','Extended','Sustained','Profile','Pan'){
        if(!$Tests){throw 'Test runner required'}
        $runnerFolder=Split-Path -Parent (Resolve-Path -LiteralPath $Tests).Path
        foreach($file in 'ImageEditor.dll','Editor.Engine.dll','Avalonia.Base.dll','SkiaSharp.dll','libSkiaSharp.dll'){
            if((Get-FileHash -LiteralPath "$Folder\$file").Hash -ne (Get-FileHash -LiteralPath "$runnerFolder\$file").Hash){
                throw "The published and instrumented versions differ for $file"
            }
        }
    }
}
$env:IE_WIN_REPORT=$ReportFolder
if($Reader){
    # Keep each reader configuration and its picker fixtures together, in
    # a fresh directory separate from prior runs. The summary log stays in
    # the specified report folder for the results collector.
    $env:IE_WIN_REPORT=Join-Path $ReportFolder ('reader-'+[guid]::NewGuid().ToString('N').Substring(0,12))
}
$env:IE_WIN_TEST=$Test
$env:IE_READER=$Reader
$env:IE_TESTS=$Tests
$env:IE_SOFTWARE=[string][int]$Software.IsPresent
$env:IE_NATIVE=[string][int]$Native.IsPresent
$env:IE_REPEAT=[string]$Repeat
$env:IE_PAN_MODE=$Mode
$env:IE_PAN_MB=[string]$CacheMB
$label=if($Test -eq "Bench" -and $Repeat -eq 48){"Bench48"}else{$Test}
if($EnterButtons){$label='AccessEnter'}
if($DirectPaths){$label+='Paths'}
if($Test -eq 'Pan'){$label="Pan-$Mode-$CacheMB"}
if($CompareWith){$label='CompareLaunch'}
$env:IE_LOG=Join-Path $ReportFolder "$label-$env:IE_SOFTWARE.log"
$hostFile=Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
$result=[EditorTestDesktop]::Run($desk,$hostFile,"$PSScriptRoot\exercise.ps1",$PSScriptRoot,($Test -eq 'Access' -or [bool]$Reader))
if(Test-Path -LiteralPath $env:IE_LOG){Get-Content -LiteralPath $env:IE_LOG -Tail 25 |Where-Object {$_ -notlike "SAMPLES *"}}
if($result){throw "Desktop check failed with exit code $result"}
