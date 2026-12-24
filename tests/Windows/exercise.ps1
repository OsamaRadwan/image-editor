# Executed by isolated.ps1 in a new desktop. Do not run on the interactive desktop.
$ErrorActionPreference='Stop'
if($env:IE_DESK -notmatch '^ImageEditorQA-[0-9a-f]{32}$'){throw 'Use isolated.ps1'}
# A process started by another host can inherit a different module search path.
if ($PSVersionTable.PSEdition -eq 'Desktop') {
    Import-Module "$PSHOME\Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1" -ErrorAction Stop
}
$log=$env:IE_LOG
[IO.File]::WriteAllText($log,'')
function Write-Result([string]$detail){[IO.File]::AppendAllText($log,$detail+[Environment]::NewLine)}
$work=$null
$app=$null
$reader=$null
$success=$false
try {
 Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class EditorCheck {
 [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
 [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]
 static extern bool GetUserObjectInformationW(IntPtr h,int type,StringBuilder value,int bytes,out int written);
 delegate bool Visit(IntPtr window,IntPtr state);
 [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr desktop,Visit visit, IntPtr data);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern int GetWindowTextLengthW(IntPtr h);
 [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Visit visit, IntPtr data);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassNameW(IntPtr h,StringBuilder value,int count);
 [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
 [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
 public static IntPtr Child(IntPtr parent,uint pid,int id,string classname) {
    IntPtr result=IntPtr.Zero;
    EnumChildWindows(parent,(h,l)=>{
        uint owner;GetWindowThreadProcessId(h,out owner);
        if(owner!=pid || !IsWindowVisible(h) || GetDlgCtrlID(h)!=id)return true;
        var name=new StringBuilder(128);
        GetClassNameW(h,name,128);
        if(name.ToString()!=classname)return true;
        if(classname=="Edit" && GetDlgCtrlID(GetParent(h))!=(id==1148?1148:0))return true;
        result=h;
        return false;
    },IntPtr.Zero);
    return result;
 }
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]
 static extern IntPtr SendMessageTimeoutW(IntPtr h,uint msg,IntPtr count,string text,uint flags,uint wait,out IntPtr value);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]
 static extern IntPtr SendMessageTimeoutW(IntPtr h,uint msg,IntPtr count,StringBuilder text,uint flags,uint wait,out IntPtr value);
 [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h,uint msg,IntPtr wparam,IntPtr lparam);
 // Target only this process's editor on the verified private desktop. The
 // messages simulate committed character input without the system clipboard.
 public static void Character(IntPtr window,uint pid,char c,bool ime) {
    uint owner;GetWindowThreadProcessId(window,out owner);
    if(owner!=pid || !IsWindowVisible(window))throw new InvalidOperationException("Lost editor");
    if(c=='\n'){
       if(!PostMessageW(window,0x100,new IntPtr(13),new IntPtr(0x1c0001)) ||
          !PostMessageW(window,0x101,new IntPtr(13),new IntPtr(unchecked((int)0xc01c0001))))
           throw new InvalidOperationException("Could not send Return");
    } else if(!PostMessageW(window,ime?0x286u:0x102u,new IntPtr(c),new IntPtr(1)))
        throw new InvalidOperationException("Could not send test character");
 }
 public static bool EnterPath(IntPtr parent,uint pid,string path) {
    var edit=Child(parent,pid,1148,"Edit");
    if(edit==IntPtr.Zero)edit=Child(parent,pid,1001,"Edit");
    var ok=Child(parent,pid,1,"Button");
    if(edit==IntPtr.Zero || ok==IntPtr.Zero)return false;
    IntPtr value;
    if(SendMessageTimeoutW(edit,0xc,IntPtr.Zero,path,2,4000,out value)==IntPtr.Zero || value==IntPtr.Zero)
        throw new InvalidOperationException("Native file name field rejected the path");
    var text=new StringBuilder(path.Length+3);
    if(SendMessageTimeoutW(edit,0xd,new IntPtr(text.Capacity),text,2,4000,out value)==IntPtr.Zero || text.ToString()!=path)
        throw new InvalidOperationException("Test dialog did not accept its private path");
    if(Child(parent,pid,1,"Button")!=ok || !PostMessageW(ok,0xf5,IntPtr.Zero,IntPtr.Zero))
        throw new InvalidOperationException("Could not invoke the native file dialog");
    return true;
 }
 [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
 public static string DialogState(uint pid,IntPtr main) {
     int visible=0,hidden=0;
     EnumDesktopWindows(GetThreadDesktop(GetCurrentThreadId()),(h,unused)=>{
         uint owner;GetWindowThreadProcessId(h,out owner);
         if(owner!=pid)return true;
         var name=new StringBuilder(128);
         GetClassNameW(h,name,128);
         if(name.ToString()!="#32770")return true;
         if(IsWindowVisible(h))visible++;else hidden++;
         return true;
     },IntPtr.Zero);
     return "Test window enabled="+IsWindowEnabled(main)+" hidden dialogs="+hidden+" visible dialogs="+visible;
 }
 public static bool OnOwnerThread(IntPtr dialog,IntPtr main,uint pid) {
    uint first,second;
    var picker=GetWindowThreadProcessId(dialog,out first);
    var owner=GetWindowThreadProcessId(main,out second);
    if(first!=pid || second!=pid || picker==0 || owner==0) throw new InvalidOperationException("Lost picker or owner");
    return picker==owner;
 }
 public static IntPtr NativeDialog(uint pid) {
    IntPtr result=IntPtr.Zero;
    EnumDesktopWindows(GetThreadDesktop(GetCurrentThreadId()),(h,unused)=>{
        uint owner;GetWindowThreadProcessId(h,out owner);
        if(owner!=pid || !IsWindowVisible(h))return true;
        var name=new StringBuilder(128);
        GetClassNameW(h,name,128);
        if(name.ToString()!="#32770")return true;
        result=h;
        return false;
    },IntPtr.Zero);
    return result;
 }
 public static string Fields(IntPtr parent,uint pid) {
    var buffer=new StringBuilder();
    if(parent==IntPtr.Zero)return "No visible app-owned native dialog";
    EnumChildWindows(parent,(h,l)=>{
        uint owner;GetWindowThreadProcessId(h,out owner);
        if(owner!=pid||!IsWindowVisible(h))return true;
        var name=new StringBuilder(128);
        GetClassNameW(h,name,128);
        if(name.ToString()=="Edit" || name.ToString()=="ComboBox" || name.ToString()=="Button")
            buffer.AppendFormat("field {0} id={1} parent={2}\n",name,GetDlgCtrlID(h),GetDlgCtrlID(GetParent(h)));
        return true;
    },IntPtr.Zero);
    return buffer.ToString();
 }
 public static IntPtr Window(uint pid) {
   IntPtr result=IntPtr.Zero;
   EnumDesktopWindows(GetThreadDesktop(GetCurrentThreadId()),(handle,state)=>{
       uint owner;GetWindowThreadProcessId(handle,out owner);
       if(owner==pid && IsWindowVisible(handle) && GetWindowTextLengthW(handle)>0) {result=handle;return false;}
       return true;
   },IntPtr.Zero);
   return result;
 }
 public static string Name(){
   var buffer=new StringBuilder(200);int n;
   if(!GetUserObjectInformationW(GetThreadDesktop(GetCurrentThreadId()),2,buffer,400,out n))throw new InvalidOperationException();
   return buffer.ToString();
 }
}
"@
 if([EditorCheck]::Name() -cne $env:IE_DESK){throw 'Refusing to run on the input desktop'}
 Write-Result "Isolated Windows desktop. Mode $env:IE_WIN_TEST. Software $env:IE_SOFTWARE."
 if($env:IE_PAYLOAD){Write-Result "WINDOWS-MANIFEST-SHA256 $env:IE_PAYLOAD"}
 $exe=Join-Path $env:IE_BINARY 'ImageEditor.exe'
 $software=if($env:IE_SOFTWARE -eq '1'){' --software'}else{''}
 $work=Join-Path $env:IE_WIN_REPORT $env:IE_DESK
 [IO.Directory]::CreateDirectory($work)|Out-Null
 # Keep synthetic fixtures away from system temp cleanup during the idle interval.
 $scratch=Join-Path $work 'scratch'
 [IO.Directory]::CreateDirectory($scratch)|Out-Null
 function Start-EditorTest([string]$target,[string]$params,[bool]$redirect=$false) {
    $info=New-Object System.Diagnostics.ProcessStartInfo
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.WorkingDirectory=Split-Path -Parent $target
    $info.FileName=$target
    $info.Arguments=$params
    $info.EnvironmentVariables['TMP']=$scratch
    $info.EnvironmentVariables['TEMP']=$scratch
    if($target -eq $exe){
        # Only allow the OS and the app folder to supply runtime libraries for this test process.
        $info.EnvironmentVariables['PATH']="$env:WINDIR\System32;$env:WINDIR"
        $info.EnvironmentVariables['DOTNET_ROOT']="$work\empty-runtime"
        $info.EnvironmentVariables['DOTNET_ROOT_X64']="$work\empty-runtime"
        $info.EnvironmentVariables['DOTNET_MULTILEVEL_LOOKUP']='0'
    }
    $info.RedirectStandardOutput=$redirect
    $info.RedirectStandardError=$redirect
    return [System.Diagnostics.Process]::Start($info)
 }
 if($env:IE_WIN_TEST -eq 'Packaged'){
    # This mode needs only Windows PowerShell 5.1 and the shipped application.
    # Report local indicators. Never contact the network or change its settings.
    $link=[System.Net.NetworkInformation.NetworkInterface]::GetIsNetworkAvailable()
    $sdks=@(
        "$env:ProgramFiles\dotnet\sdk"
        "$env:LOCALAPPDATA\ImageEditor.Build\dotnet\sdk"
        "$HOME\.dotnet\sdk"
    )
    if($env:DOTNET_ROOT){$sdks+="$env:DOTNET_ROOT\sdk"}
    $found=@($sdks|Where-Object {Test-Path -LiteralPath $_ -PathType Container}).Count -gt 0
    Write-Result "Network adapter available $link. SDK in common locations $found."
    if($env:IE_OFFLINE -eq '1' -and ($link -or $found)){throw 'Offline prerequisite failed. Use a disconnected, SDK-free test computer.'}
    $manifest=Get-Content -LiteralPath "$env:IE_BINARY\build.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    if($manifest.rid -cne 'win-x64' -or $manifest.version -cne '1.0.0' -or !$manifest.selfContained -or !$manifest.readyToRun){throw 'Unexpected Windows package'}
    $entries=@($manifest.sha256.PSObject.Properties)
    if($entries.Count -ne 236){throw 'Incomplete application manifest'}
    foreach($part in $entries){
        $key=$part.Name
        if($key -notmatch '^[A-Za-z0-9._ /-]+$' -or $key -match '(^|/)\.\.(/|$)|^/'){throw 'Invalid relative path in manifest'}
        $payload=Join-Path $env:IE_BINARY $key
        if((Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash -ne $part.Value){throw "Invalid packaged file $key"}
    }
    Write-Result 'PASS Windows PowerShell verified all 236 package payload hashes.'
    $app=Start-EditorTest $exe ('--smoke-test'+$software) $true
    $readOut=$app.StandardOutput.ReadToEndAsync()
    $readError=$app.StandardError.ReadToEndAsync()
    if(!$app.WaitForExit(120000)){throw 'Timed out testing the installed application'}
    if($app.ExitCode -ne 0){throw ('Application workflow failed. '+$readError.Result)}
    if(!$readOut.Result.Contains('Desktop startup, image, text, recovery, project and four output modes passed.')){throw 'Missing application workflow result'}
    if($readOut.Result -notmatch 'Native display scale [0-9.]+'){throw 'Native window was not measured'}
    Write-Result $matches[0]
    Write-Result 'PASS packaged import, bilingual text, zoom, recovery, project and all four export modes.'
 } elseif($env:IE_WIN_TEST -eq 'Launch'){
    $values=@()
    $alternate=@()
    $baseline=$exe
    if($env:IE_CANDIDATE){
        $candidate=(Resolve-Path -LiteralPath "$env:IE_CANDIDATE\ImageEditor.exe").Path
    }
    for($i=0;$i -lt [int]$env:IE_REPEAT;$i++){
        # Alternate which build starts first in a pair to reduce order effects.
        $order=if(!$env:IE_CANDIDATE){0}elseif($i%2 -eq 0){0,1}else{1,0}
        foreach($which in $order){
            $exe=if($which -eq 0){$baseline}else{$candidate}
            $sw=[Diagnostics.Stopwatch]::StartNew()
            $app=Start-EditorTest $exe ('--smoke-test --launch-only'+$software) $true
            $line=$app.StandardOutput.ReadLineAsync()
            if(!$line.Wait(30000)){throw "Window did not report readiness"}
            $ms=[Math]::Round($sw.Elapsed.TotalMilliseconds,2)
            if(!$app.WaitForExit(10000)){throw 'Launch test did not close'}
            if($app.ExitCode -ne 0 -or $line.Result -ne 'READY'){throw ('Window failed '+$app.StandardError.ReadToEnd())}
            if($which -eq 0){$values+=$ms}else{$alternate+=$ms}
            $app.Dispose();$app=$null
        }
    }
    if($alternate.Count){Write-Result ('ALTERNATE-MS '+($alternate -join ','))}
    Write-Result ('LAUNCH-MS '+($values -join ','))
    Write-Result ('P95-MS '+($values|Sort-Object)[[Math]::Ceiling($values.Count*.95)-1])
 } elseif($env:IE_WIN_TEST -eq 'Interactions'){
    Write-Result ("Interaction trial "+[guid]::NewGuid().ToString("N"))
    $app=Start-EditorTest $env:IE_TESTS ('--windows-ui'+$software) $true
    $outText=$app.StandardOutput.ReadToEndAsync()
    $errText=$app.StandardError.ReadToEndAsync()
    if(!$app.WaitForExit(95000)){throw 'Interaction timeout'}
    Write-Result $outText.Result
    Write-Result $errText.Result
    if($app.ExitCode){throw 'Interaction checks failed'}
    Write-Result 'Interaction checks completed, exit 0.'
 } elseif($env:IE_WIN_TEST -in 'Bench','Extended','Sustained','Pan','Profile'){
    $size=if($env:IE_REPEAT -eq '48'){' --48'}else{''}
    if($env:IE_WIN_TEST -eq 'Pan'){$size=' --pan-only'}
    if($env:IE_WIN_TEST -eq 'Extended'){$size=' --extended-use'}
    if($env:IE_WIN_TEST -eq 'Sustained'){$size=' --sustained-use'}
    if($env:IE_WIN_TEST -eq 'Profile'){$size=' --profile'}
    $app=Start-EditorTest $env:IE_TESTS ('--benchmark'+$software+$size) $true
    $outText=$app.StandardOutput.ReadToEndAsync()
    $errText=$app.StandardError.ReadToEndAsync()
    if(!$app.WaitForExit(800000)){throw 'Benchmark timeout'}
    Write-Result $outText.Result
    Write-Result $errText.Result
    if($app.ExitCode){throw 'Benchmark did not complete'}
 } else {
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
    if($env:IE_WIN_TEST -eq 'Access' -or $env:IE_READER){
        if([Threading.Thread]::CurrentThread.GetApartmentState() -ne [Threading.ApartmentState]::MTA){
            throw 'Reader test needs a separate multithreaded UI Automation client'
        }
        Write-Result 'UI Automation client MTA.'
    }
    if($env:IE_WIN_TEST -eq 'Access' -and !$env:IE_READER){
        if(Get-Process -Name nvda,nvda_noUIAccess,nvda_uiAccess -ErrorAction SilentlyContinue){throw 'Control run requires NVDA to be absent'}
        Write-Result 'Control workflow without NVDA.'
    }
    if($env:IE_READER){
        if(Get-Process -Name nvda,nvda_noUIAccess,nvda_uiAccess -ErrorAction SilentlyContinue){throw 'A screen reader is already running'}
        $nvda=(Resolve-Path -LiteralPath $env:IE_READER).Path
        Import-Module "$PSHOME\Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1"
        $signature=Get-AuthenticodeSignature -LiteralPath $nvda
        if($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'NV Access'){throw 'Unverified reader'}
        $cfg=Join-Path $work 'config'
        $speech=Join-Path $work 'speech.log'
        [IO.Directory]::CreateDirectory($cfg)|Out-Null
        $dev=Join-Path $cfg 'scratchpad\globalPlugins'
        [IO.Directory]::CreateDirectory($dev)|Out-Null
        Copy-Item -LiteralPath "$PSScriptRoot\review.py" -Destination $dev
        [IO.File]::WriteAllLines("$cfg\nvda.ini",[string[]]@('showWelcomeDialogAtStartup = False','[speech]','synth = silence','[update]','autoCheck = False','allowUsageStats = False','startupNotification = False','[addonStore]','automaticUpdates = disabled','[development]','enableScratchpadDir = True'))
        $reader=Start-EditorTest $nvda ('--minimal --no-sr-flag --debug-logging --config-path="'+$cfg+'" -f "'+$speech+'"')
        $readerWait=[Diagnostics.Stopwatch]::StartNew()
        while(!(Test-Path -LiteralPath "$work\review-ready")){
            if($reader.HasExited){throw "Portable reader exited during startup code $($reader.ExitCode)"}
            if($readerWait.Elapsed.TotalSeconds -gt 40){throw 'No UI Automation callback from isolated reader within 40 seconds'}
            Start-Sleep -Milliseconds 200
        }
        Write-Result ("Reader ready after {0} ms." -f $readerWait.ElapsedMilliseconds)
        Write-Result 'NVDA started with a separate configuration and no system screen-reader flag.'
    }
    $sample=Join-Path $PSScriptRoot '..\Fixtures\edges.png'
    $native=$env:IE_NATIVE -eq '1'
    $direct=$env:IE_DIRECT_PATHS -eq '1'
    $source=(Resolve-Path -LiteralPath $sample).Path
    $initial=if($native){''}else{' "'+$source+'"'}
    $app=Start-EditorTest $exe ('--smoke-test --inspect-window'+$software+$initial)
    $until=[DateTime]::UtcNow.AddSeconds(35)
    do{
        if($app.HasExited){throw 'Application exited before UI Automation connected'}
        Start-Sleep -Milliseconds 150
        $main=[EditorCheck]::Window($app.Id)
    }while($main -eq [IntPtr]::Zero -and [DateTime]::UtcNow -lt $until)
    Write-Result ("Main window found "+$main)
    $window=[System.Windows.Automation.AutomationElement]::FromHandle($main)
    if(!$window -or $window.Current.ProcessId -ne $app.Id){throw 'No test window found'}
    function Get-EditorElement([string]$name,[int]$timeout=10){
        $limit=[DateTime]::UtcNow.AddSeconds($timeout)
        $filter=New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty),$name
        if($name -eq 'File path' -or $name -eq 'Enter file paths directly'){
            $kind=if($name -eq 'File path'){[System.Windows.Automation.ControlType]::Edit}else{[System.Windows.Automation.ControlType]::CheckBox}
            $type=New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty),$kind
            $filter=New-Object System.Windows.Automation.AndCondition $filter,$type
        }
        do{
            $front=[EditorCheck]::Window($app.Id)
            if($front -ne [IntPtr]::Zero){$window=[System.Windows.Automation.AutomationElement]::FromHandle($front)}
            $el=$window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$filter)
            if($el -and $el.Current.ProcessId -eq $app.Id -and !$el.Current.IsOffscreen -and $el.Current.IsEnabled){return $el}
            Start-Sleep -Milliseconds 170
        }while([DateTime]::UtcNow -lt $limit)
        Write-Result ("Active window "+$window.Current.Name+" Class "+$window.Current.ClassName)
        $list=$window.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
        Write-Result (($list|ForEach-Object {if($_.Current.Name){$_.Current.Name+'/'+$_.Current.IsOffscreen}}|Select-Object -First 38) -join ', ')
        throw "Missing accessible control $name"
    }
    $script:requestNumber=0
    function Test-Review([string]$name){
        if(!$reader){return}
        $script:requestNumber++
        $req=@{name=$name;pid=$app.Id;number=$script:requestNumber;window=([EditorCheck]::Window($app.Id)).ToInt64()}
        [IO.File]::WriteAllText("$work\review-request",($req|ConvertTo-Json -Compress))
        $stop=[DateTime]::UtcNow.AddSeconds(25)
        do{
            if($reader.HasExited){throw "Portable reader exited while checking $name with code $($reader.ExitCode)"}
            Start-Sleep -Milliseconds 160
            if((Test-Path -LiteralPath "$work\review-response") -and [IO.File]::ReadAllText("$work\review-response") -eq $script:requestNumber.ToString()){return}
        }while([DateTime]::UtcNow -lt $stop)
        throw "Accessible review failed for $name"
    }
    function Invoke-EditorButton([string]$name){
        $b=Get-EditorElement $name
        Test-Review $name
        $b.SetFocus()
        Start-Sleep -Milliseconds 330
        if($env:IE_ENTER_BUTTONS -eq '1'){
            # Post Return only to the focused editor control's own test window.
            # Do not use a global keystroke or the host's input desktop.
            $front=[EditorCheck]::Window($app.Id)
            if($front -eq [IntPtr]::Zero -or $b.Current.ProcessId -ne $app.Id -or !$b.Current.HasKeyboardFocus){
                throw "No keyboard focus for $name"
            }
            [EditorCheck]::Character($front,$app.Id,[char]10,$false)
            Write-Result "Pressed Enter on $name"
        }else{
            $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        }
        Start-Sleep -Milliseconds 500
        Write-Result "Invoked $name"
    }
    function Set-DirectPaths {
        $match=New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty),'ViewMenu'
        $menu=$window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$match)
        if(!$menu -or $menu.Current.ProcessId -ne $app.Id){throw 'View menu unavailable'}
        $menu.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        Start-Sleep -Milliseconds 480
        $settings=Get-EditorElement ("Display settings"+[char]8230)
        $settings.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $paths=Get-EditorElement 'Enter file paths directly' 15
        Test-Review 'Enter file paths directly'
        $toggle=$paths.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if($toggle.Current.ToggleState -ne 'Off'){throw 'Expected standard file dialogs by default'}
        $toggle.Toggle()
        Start-Sleep -Milliseconds 400
        if($toggle.Current.ToggleState -ne 'On'){throw 'Setting not enabled'}
        Invoke-EditorButton 'Apply'
        Write-Result 'PASS enabled direct file paths from the View menu'
    }
    function Complete-DirectPath([string]$path){
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $field=Get-EditorElement 'File path' 20
        $shown=$watch.ElapsedMilliseconds
        if(!$field.Current.HasKeyboardFocus){throw 'No initial focus in file path field'}
        Test-Review 'File path'
        $value=$field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $value.SetValue($path)
        Start-Sleep -Milliseconds 180
        if($value.Current.Value -cne $path){throw 'Unexpected file path value'}
        Invoke-EditorButton 'Use path'
        Write-Result ("Direct path focused at "+$shown+" ms, submitted at "+$watch.ElapsedMilliseconds+" ms.")
    }
    function Complete-EditorFileDialog([string]$path){
        if($direct){Complete-DirectPath $path;return}
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $limit=[DateTime]::UtcNow.AddSeconds(32)
        $probeAt=3000
        $entered=$false
        do{
            Start-Sleep -Milliseconds 250
            $front=[EditorCheck]::NativeDialog($app.Id)
            if(!$front.ToInt64()){
                if($app.HasExited){throw "Editor exited while waiting for the file picker"}
                if($watch.ElapsedMilliseconds -ge $probeAt){
                    Write-Result ("Picker at "+$watch.ElapsedMilliseconds+" ms. "+[EditorCheck]::DialogState($app.Id,$main))
                    $probeAt+=10500
                }
                continue
            }
            $sameThread=[EditorCheck]::OnOwnerThread($front,$main,$app.Id)
            $entered=[EditorCheck]::EnterPath($front,$app.Id,$path)
            if($entered){Write-Result ("Native picker on editor thread "+$sameThread)}
        }while(!$entered -and [DateTime]::UtcNow -lt $limit)
        if(!$entered){
            Write-Result ([EditorCheck]::Fields($front,$app.Id))
            if($app.HasExited){Write-Result ("Editor exited with code "+$app.ExitCode)}
            else{
                $visible=[EditorCheck]::Window($app.Id)
                if($visible.ToInt64()){
                    $group=[System.Windows.Automation.AutomationElement]::FromHandle($visible)
                    Write-Result ("Active editor window "+$group.Current.Name+" "+$group.Current.ClassName)
                }
            }
            throw 'No native filename field in the app-owned dialog'
        }
        # The native dialog is asynchronous. Invoking its default button can
        # precede actual dismissal by seconds. UIA cannot safely walk the
        # owner while FileOpenDialog or FileSaveDialog is still changing it.
        $submitted=$watch.ElapsedMilliseconds
        $limit=[DateTime]::UtcNow.AddSeconds(32)
        $closed=0
        $submittedProbe=$submitted+3000
        while($closed -lt 2){
            if($app.HasExited){throw 'Editor exited during native file selection'}
            if([DateTime]::UtcNow -ge $limit){throw 'Native file chooser remained visible after selection'}
            Start-Sleep -Milliseconds 240
            $pending=[EditorCheck]::NativeDialog($app.Id)
            if($pending.ToInt64()){$closed=0}else{$closed++}
            if($pending.ToInt64() -and $watch.ElapsedMilliseconds -ge $submittedProbe){
                $state=[EditorCheck]::DialogState($app.Id,$main)
                $original=($pending -eq $front)
                Write-Result ("Picker after submit at "+$watch.ElapsedMilliseconds+" ms. Same dialog "+$original+". "+$state)
                $submittedProbe+=10500
            }
        }
        Write-Result ("Native picker submitted at $submitted ms, dismissed at "+$watch.ElapsedMilliseconds+" ms.")
        Write-Result 'Completed native file chooser'
    }
    if($native){
        $sample=Join-Path $work 'fixture 01.png'
        Copy-Item -LiteralPath $source -Destination $sample
        # The Home button is present before asynchronous startup has populated
        # this new profile. Wait for the recovery list to render before invoking it.
        $null=Get-EditorElement 'No drafts yet' 35
        Start-Sleep -Milliseconds 1200
        Write-Result 'Private recovery list ready.'
        if($direct){Set-DirectPaths}
        Invoke-EditorButton 'Open image'
        Complete-EditorFileDialog $sample
    }
    $null=Get-EditorElement 'Save project' 25
    Write-Result 'Accessible editor opened a PNG.'
    if($env:IE_WIN_TEST -eq 'Text'){
        Invoke-EditorButton 'Text'
        $field=Get-EditorElement 'Text content'
        $field.SetFocus()
        $value=$field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $value.SetValue('')
        Start-Sleep -Milliseconds 350
        $arabic=-join ([char[]](0x645,0x631,0x62d,0x628,0x627))
        $wanted="Photo 42`n$arabic "+[char]0x661+[char]0x662
        foreach($character in $wanted.ToCharArray()){
            [EditorCheck]::Character($main,$app.Id,$character,$false)
            Start-Sleep -Milliseconds 55
        }
        Start-Sleep -Milliseconds 500
        $actual=$value.Current.Value.Replace("`r",'')
        if($actual -cne $wanted){throw "Unexpected native text length $($actual.Length), expected $($wanted.Length)"}
        Write-Result 'PASS native Windows multiline English and Arabic character input'
        [EditorCheck]::Character($main,$app.Id,[char]0x628,$true)
        $wanted+=[char]0x628
        Start-Sleep -Milliseconds 750
        if($value.Current.Value.Replace("`r",'') -cne $wanted){throw 'Native committed IME character mismatch'}
        Write-Result 'PASS Windows committed IME character message'
        Invoke-EditorButton 'Apply'
        Invoke-EditorButton 'Save project'
        $path=Join-Path $work ("$arabic 02 #25%.imedproj")
        Complete-EditorFileDialog $path
        $wait=[DateTime]::UtcNow.AddSeconds(15)
        while(!(Test-Path -LiteralPath $path) -and [DateTime]::UtcNow -lt $wait){Start-Sleep -Milliseconds 150}
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip=[IO.Compression.ZipFile]::OpenRead($path)
        try{
            $stream=New-Object IO.StreamReader ($zip.GetEntry('manifest.json').Open())
            try{$record=ConvertFrom-Json -InputObject $stream.ReadToEnd()}finally{$stream.Dispose()}
            if($record.recipe.marks.Count -ne 1 -or $record.recipe.marks[0].text.Replace("`r",'') -cne $wanted){
                throw 'Text mismatch in persisted project'
            }
        }finally{$zip.Dispose()}
        if($direct){Write-Result 'PASS direct Save dialog and independently read Unicode project text'}
        else{Write-Result 'PASS Windows native Save dialog and independently read Unicode project text'}
    } else {
    if($env:IE_WIN_TEST -ne 'Files'){
    Test-Review 'Save project'
    Invoke-EditorButton 'Adjust'
    $value=Get-EditorElement 'Brightness'
    Start-Sleep -Milliseconds 300
    $sliders=$window.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty),([System.Windows.Automation.ControlType]::Slider)))
    $brightness=$sliders | Where-Object {$_.Current.Name -eq 'Brightness'} |Select-Object -First 1
    if(!$brightness){throw 'No accessible Brightness slider'}
    $brightness.SetFocus()
    Start-Sleep -Milliseconds 450
    $range=$brightness.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
    $range.SetValue(18)
    if($range.Current.Value -ne 18){throw 'Slider value did not update'}
    Test-Review 'Brightness'
    Write-Result 'UIA brightness range and value passed.'
    Invoke-EditorButton 'Apply'
    Invoke-EditorButton 'Shapes'
    Invoke-EditorButton 'Add centered shape'
    Invoke-EditorButton 'Undo'
    Invoke-EditorButton 'Redo'
    Invoke-EditorButton 'Select'
    Invoke-EditorButton ("1 "+[char]183+" Rectangle")
    Invoke-EditorButton 'Compare original'
    Invoke-EditorButton 'Return to edited image'
    }else{Invoke-EditorButton 'Rotate right'}
    Invoke-EditorButton 'Export'
    $null=Get-EditorElement 'File format'
    $null=Get-EditorElement 'Width in pixels'
    if($native){
        $output=Join-Path $work 'result 01.png'
        Invoke-EditorButton 'Choose file'
        Complete-EditorFileDialog $output
        Invoke-EditorButton 'Done'
        Add-Type -AssemblyName System.Drawing
        $start=[System.Drawing.Image]::FromFile($sample)
        $end=[System.Drawing.Image]::FromFile($output)
        try{
            if($env:IE_WIN_TEST -eq 'Files'){$start.RotateFlip([System.Drawing.RotateFlipType]::Rotate90FlipNone)}
            if($end.Width -ne $start.Width -or $end.Height -ne $start.Height -or $end.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid){
                throw 'Native file dialog exported unexpected image dimensions or type'
            }
            if($env:IE_WIN_TEST -eq 'Files'){
                # Compare in premultiplied space. Transparent pixels can have arbitrary hidden RGB.
                $largest=0
                for($x=0;$x -lt $end.Width;$x++){
                    for($y=0;$y -lt $end.Height;$y++){
                        $a=$start.GetPixel($x,$y)
                        $b=$end.GetPixel($x,$y)
                        if($a.A -ne $b.A){throw 'Rotated PNG changed alpha'}
                        foreach($channel in 'R','G','B'){
                            $errorAtPixel=[Math]::Abs([Math]::Round($a.$channel*$a.A/255.0)-[Math]::Round($b.$channel*$b.A/255.0))
                            if($errorAtPixel -gt $largest){$largest=$errorAtPixel}
                        }
                    }
                }
                if($largest -gt 1){throw "Rotated PNG premultiplied color error $largest"}
                Write-Result ("PASS Windows rotated PNG pixels="+($end.Width*$end.Height)+" alphaError=0 premultipliedError="+$largest)
            }else{
                $changed=0
                for($x=0;$x -lt $end.Width;$x+=3){
                    for($y=0;$y -lt $end.Height;$y+=3){
                        if($end.GetPixel($x,$y).ToArgb() -ne $start.GetPixel($x,$y).ToArgb()){$changed++}
                    }
                }
                if($changed -lt 150){throw 'Expected edited pixels'}
            }
        }finally{$start.Dispose();$end.Dispose()}
        if((Get-FileHash -LiteralPath $sample).Hash -ne (Get-FileHash -LiteralPath $source).Hash){throw 'Source was modified'}
        if($direct){Write-Result 'Windows direct path open, edit and export passed. Independent Windows decode and source hash passed.'}
        else{Write-Result 'Windows native open, edit and export passed. Independent Windows decode and source hash passed.'}
    }else{Invoke-EditorButton 'Cancel'}
    }
    Invoke-EditorButton 'Close project'
    if($env:IE_WIN_TEST -ne 'Text'){Invoke-EditorButton 'Keep recovery draft'}
    $null=Get-EditorElement 'Open image'
    Test-Review 'Open image'
    $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    if(!$app.WaitForExit(20000)){throw 'Close did not finish'}
    Write-Result "UI Automation workflow completed, exit $($app.ExitCode)."
    if($reader){
        if($reader.HasExited){throw "Reader stopped early with code $($reader.ExitCode)"}
        if($direct){
            $pathWords=Get-Content -LiteralPath $speech | Where-Object {$_ -match 'Speaking|speech\.speech\.speak' -and $_ -match 'Enter file paths directly|File path|Use path'}
            foreach($word in 'Enter file paths directly','File path','Use path'){
                $phrase='\b'+[regex]::Escape($word)+'\b'
                if(!($pathWords -match $phrase)){throw "Missing reader output for $word"}
                Write-Result "Path speech verified $word"
            }
        }
        $spoken=Get-Content -LiteralPath $speech | Where-Object {$_ -match 'Speaking|speech\.speech\.speak' -and $_ -match 'Brightness|Save project|Apply|Export|Adjust|Shapes|Rectangle|Open image|Compare original|Close project'}
        Write-Result ("Reader utterances matched "+@($spoken).Count)
        if(!($spoken -match "Brightness.*slider.*18|Brightness.*18.*slider")){throw 'NVDA did not announce the changed slider value'}
        Write-Result "NVDA announced slider value 18"
        foreach($word in 'Brightness','Save project','Apply','Export','Adjust','Shapes','Rectangle','Open image','Compare original','Close project'){
            if(!($spoken -match $word)){throw "Missing reader output for $word"}
            Write-Result "NVDA announced $word"
        }
    }
 }
 $success=$true
} catch{
 Write-Result $_.Exception.Message
 Write-Result $_.ScriptStackTrace
} finally{
 if($app -and !$app.HasExited){$app.Kill();$null=$app.WaitForExit(4000)}
 if($reader -and !$reader.HasExited){$reader.Kill();$null=$reader.WaitForExit(4000)}
}
if(!$success){exit 1}
