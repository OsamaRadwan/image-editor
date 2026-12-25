# Building and testing Image Editor 1.0

Use the [solution root](../README.md) as the working directory. Test only disposable files. The application tests use private profiles, synthetic pictures and per-run temporary folders. The [fixtures](../tests/Fixtures/README.md) include malformed inputs on purpose.

## Build and fast checks

Use the SDK selected by [global.json](../global.json), PowerShell 7.2 or newer and Python 3.11 or newer. The build machine used SDK 10.0.405, Python 3.12.10, Pillow 13.0.0 and zstandard 0.26.0. The additional Python packages support independent image checks and guest preparation. The app ships without Python. A setup build requires the Windows installer compiler from Inno Setup 6.7.3. The user only runs the generated setup executable.

```powershell
$env:IE_BUILD = Join-Path $env:LOCALAPPDATA 'ImageEditor.Build'
$env:IE_TEST_EXCHANGE = Join-Path $env:IE_BUILD 'linuxcheck'
$env:ImageEditorArtifacts = Join-Path $env:IE_BUILD 'out'
$qa = Join-Path $env:IE_BUILD 'quality'
foreach ($p in $qa,$env:IE_TEST_EXCHANGE) { [IO.Directory]::CreateDirectory($p) | Out-Null }
$env:PYTHONPATH = Join-Path $env:IE_BUILD 'py'
python.exe -m pip install --target $env:PYTHONPATH Pillow==13.0.0 zstandard==0.26.0
./build.ps1 -Test *> "$qa\tests-final.log"
if (!$? -or $LASTEXITCODE) { throw 'Tests failed' }
python.exe -B tests/verify_images.py $env:IE_TEST_EXCHANGE | Tee-Object -FilePath "$qa\images-final.log"
if ($LASTEXITCODE) { throw 'Image verification failed' }
python.exe -B tests/verify_orientations.py $env:IE_TEST_EXCHANGE | Tee-Object -FilePath "$qa\orientation-final.log"
if ($LASTEXITCODE) { throw 'Orientation verification failed' }
```

The release build omits debug records in the first compilation. That keeps build-account paths out of files that a later publish might reuse. The first restore requires the pinned NuGet packages, both self-contained runtime packs and the ReadyToRun compiler pack for the build host. Published app and test builds use ReadyToRun. The packaging script reads the native header of the editor, engine and core Avalonia libraries. It rejects a publish folder missing the precompiled images. The lock files are checked in. On Linux use PowerShell 7 with the .NET SDK and Python 3 on PATH, set the three environment directories to writable Linux paths and use `python3` for the independent checks. `-Offline` uses only a populated local package cache. A local install of SDK 10.0.405 in `%LOCALAPPDATA%\ImageEditor.Build\dotnet` is also recognized.

```powershell
$compiler = Join-Path $env:IE_BUILD 'inno\tools\ISCC.exe'
./build.ps1 -Test -Offline -Setup -Compiler $compiler
python.exe -B tests/verify_packages.py dist
```

Set `$compiler` to your installed compiler path if needed. Use `-Package` instead of `-Setup` to build both archives without compiling the Windows installer. Existing files from a different release or locally modified portable files require a new destination. Keep the old folder for rollback. Use `-OutputDirectory` to select an independent staging directory. This build verifies versions, native libraries, bundled font declarations, executable bits, per-file digests, package-level digests and the compressed size limit. The Windows folder must match every entry in the portable archive.

For the independent rebuild, use a fresh directory for both the intermediate build and the archives. Restore the previous intermediate location afterwards so the remaining tests can find their runner.

```powershell
$prior = $env:ImageEditorArtifacts
$second = Join-Path $qa ('rebuild-' + [guid]::NewGuid().ToString('N'))
$log = Join-Path $qa 'rebuild-final.log'
try {
    $env:ImageEditorArtifacts = "$second\artifacts"
    ./build.ps1 -Offline -Package -OutputDirectory "$second\packages" *> $log
    if (!$? -or $LASTEXITCODE) { throw 'Independent build failed' }
    foreach ($name in 'ImageEditor-1.0.0-win-x64.zip','ImageEditor-1.0.0-linux-x64.tar.gz','Windows\build.json') {
        $expected = (Get-FileHash -LiteralPath "$PWD\dist\$name").Hash
        if ((Get-FileHash -LiteralPath "$second\packages\$name").Hash -ne $expected) { throw "Different $name" }
        Add-Content -LiteralPath $log -Value "PASS independent locked rebuild $name $expected"
    }
} finally { $env:ImageEditorArtifacts = $prior }
```

## What the tests do

| Switch or file | What it exercises |
| --- | --- |
| `--large` | Full engine suite, including sampled and large renders, orientation, metadata, geometry, color, shaping, recipe limits, schema compatibility, save recovery, cancellation, failure injection and actual child-process termination |
| `--preview-pixels` | Compare all bytes of 77 filtered previews against serial rendering, including mirrors, alpha, crops, cancellation and recovery after cancellation |
| `--native-pixels` | Compare 71 native JPEG renders with the full decode, including camera orientation, crops, mirrors, shapes, bilingual text, ICC color, grayscale, progressive scans, cancellation and a truncated scan |
| `--lifetime` | Replace 20 empty recovery panels and 20 draft cards. Verify the detached controls are collectible and the displayed one follows a theme change. Only this reachability test explicitly collects garbage. |
| `--jpeg-profile` | Compare full and row-wise JPEG rendering in four alternating pairs of fresh processes. Use `--48` for 48 MP. Compare both raw RGBA values and encoded bytes. |
| `--render-profile` | Time warmed CPU rendering with and without parallel image rows in alternating order. This excludes desktop presentation. |
| `--roundtrip` | All eight EXIF cases in all four encodings, then a crop across bilingual text, undo, portable save and re-expansion |
| `--ui` | Workspace controls, history, crop, pointer events, annotation editing, invalid glyph handling, viewport and recovery list |
| `--recovery-ui` | Block two different recovery operations, exercise Stay, Retry, Leave and conflicting writes, then verify both saved and recovered files |
| `--flow` | Named-project save, export controls, invalid JPEG color, transitions, repeated paste, opaque bitmap padding, DIBV5 validation, draft recovery and the direct path workflow below |
| `--paths` | Direct path entry, typed and quoted names, settings cancellation and persistence, Arabic layout at 200%, missing files, unsupported paths, project save and reopen, nested export, replacement cancellation and original protection. Included in `--flow` for the release run. |
| `--access` | Keyboard-only annotation operations, high contrast, enlarged text, RTL, layout limits, reset and retention |
| `--transfer` | Windows OLE bitmap and file-list bridges. The test never changes the system clipboard. |
| `--cross FILE` | Imports the synthetic project made by `--large` and checks source hash, recipe, typography, placement, independently editable rectangle, PNG dimensions and glyph bounds |
| `tests/verify_locale.py` | Resource keys, formatting arguments and generated accessors |
| `tests/verify_orientations.py` | Pillow verifies all corners, pixel dimensions and normalized orientation for 32 more encoded files |
| `tests/verify_images.py` | Pillow decode, dimensions, alpha, edge colors, profile examples and metadata for 12 real output files |
| `--smoke-test [FILE]` on the packaged app | Private startup, mixed text, viewport, recovery, save, all four output modes and optional transfer file. Use a synthetic project with text. |
| `--benchmark` and optional `--48` | Full workload described in [Performance](Performance.md). Use one benchmark at a time. |

The test runner is a console application. Exit code zero indicates completion without a failed group. Use the published test executable so the program libraries match the released binaries. On Windows, `build.ps1 -Test` writes the runner into `verify-win-x64` under `ImageEditorArtifacts`. The equivalent Linux directory is `verify-linux-x64`. Setting `IE_BUILD` enables diagnostic screenshots and `IE_TEST_EXCHANGE` designates scratch files that can be replaced on repeat runs.

## Windows desktop, setup and update tests

Run in a non-elevated Windows 11 PowerShell 7 session. The desktop helper starts a separate, non-input desktop. All dialog interactions are restricted to its own child process. The helper never switches desktops, sends global input, or writes to the user's clipboard. The test process has a system-only path and private runtime lookup. The test host itself has development tools.

```powershell
$desktop = "$PWD\dist\Windows"
$runner = "$env:ImageEditorArtifacts\verify-win-x64\Editor.Tests.exe"
$common = @{ Folder=$desktop; ReportFolder=(Join-Path $qa final) }
$stock = Join-Path $qa stock
powershell.exe -NoProfile -NonInteractive -File .\tests\Windows\distribution.ps1 -Distribution "$PWD\dist" -ReportDirectory "$qa\packages-windows"
if ($LASTEXITCODE) { throw 'Windows download check failed' }
powershell.exe -NoProfile -NonInteractive -File .\tests\Windows\isolated.ps1 -Test Packaged -Folder $desktop -ReportFolder $stock
if ($LASTEXITCODE) { throw 'Packaged test failed' }
powershell.exe -NoProfile -NonInteractive -File .\tests\Windows\isolated.ps1 -Test Packaged -Folder $desktop -ReportFolder $stock -Software
if ($LASTEXITCODE) { throw 'Software rendering test failed' }
& $runner --transfer
./tests/Windows/ole-transfer.ps1 -Distribution "$PWD\dist" -Runner $runner -Reports $qa
./tests/Windows/isolated.ps1 @common -Test Interactions -Tests $runner
./tests/Windows/isolated.ps1 @common -Test Interactions -Tests $runner -Software
./tests/Windows/isolated.ps1 @common -Test Text -Native
./tests/Windows/isolated.ps1 @common -Test Text -Native -Software
./tests/Windows/isolated.ps1 @common -Test Text -Native -DirectPaths
./tests/Windows/isolated.ps1 @common -Test Text -Native -DirectPaths -Software
./tests/Windows/isolated.ps1 @common -Test Files -Native
./tests/Windows/isolated.ps1 @common -Test Files -Native -Software
foreach ($mode in 'normal','software') {
    $controlRun = @{ Folder=$desktop; Test='Access'; Native=$true; Software=($mode -eq 'software') }
    ./tests/Windows/isolated.ps1 @controlRun -ReportFolder "$qa\control-invoke-$mode"
    ./tests/Windows/isolated.ps1 @controlRun -ReportFolder "$qa\control-enter-$mode" -EnterButtons
    $readerRun = @{ Folder=$desktop; Test='Access'; Native=$true; Software=($mode -eq 'software'); Reader=$nvda }
    ./tests/Windows/isolated.ps1 @readerRun -ReportFolder "$qa\reader-keyboardpaths-$mode" -DirectPaths -EnterButtons
    ./tests/Windows/isolated.ps1 @readerRun -ReportFolder "$qa\reader-paths-$mode" -DirectPaths
    ./tests/Windows/isolated.ps1 @readerRun -ReportFolder "$qa\reader-windows-$mode"
    ./tests/Windows/isolated.ps1 @readerRun -ReportFolder "$qa\reader-enter-$mode" -EnterButtons
}
./tests/Windows/isolated.ps1 @common -Test Launch -Repeat 30
./tests/Windows/isolated.ps1 @common -Test Launch -Repeat 30 -Software
./tests/Windows/isolated.ps1 @common -Test Bench -Tests $runner
./tests/Windows/isolated.ps1 @common -Test Bench -Tests $runner -Repeat 48
./tests/Windows/isolated.ps1 @common -Test Bench -Tests $runner -Software
./tests/Windows/isolated.ps1 @common -Test Bench -Tests $runner -Software -Repeat 48
./tests/Windows/isolated.ps1 @common -Test Extended -Tests $runner
./tests/Windows/isolated.ps1 @common -Test Sustained -Tests $runner
./tests/Windows/jpeg-profile.ps1 -Distribution "$PWD\dist" -Runner $runner -Reports $qa
```

`Extended` repeats the full workflow 50 times. `Sustained` uses the same 50 brightness levels in four successive groups and records 200 post-close observations. It counts live slider, draft card and workspace objects via weak references, native handles and Windows UI resources. It also records the private memory size and the last reported managed heap size excluding fragmentation. It does not force garbage collection.

Set `$nvda` to the signed portable reader executable before running the Windows commands. Use fresh report directories for all eight NVDA runs and the four controls without a reader. Both groups use the same multithreaded UI Automation client on an isolated desktop. Each NVDA run uses a new private reader profile. The driver waits for both native file dialogs to appear, accepts only the private path in a dialog owned by the app, and waits for dismissal before inspecting the editor again. The normal 32-second bounds apply separately to finding the dialog and confirming dismissal. All runs must complete an export and an independent decode, and verify that the source digest did not change. With NVDA enabled they must also produce all 11 expected announcements.

The `-DirectPaths` runs enable **Enter file paths directly** in View → Display settings. They check initial focus, exact text, the **Use path** action and the resulting files. NVDA must also announce the setting, **File path** and **Use path**. The separate `Files` tests open a PNG with the native picker and rotate it. An independent Windows decoder checks all 23,040 alpha samples and premultiplied colors with an allowance of one color level.

The reader test runs its UI Automation client in a separate multithreaded COM apartment. This follows [Microsoft’s guidance for UI Automation clients](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-threading). The private NVDA review module checks the exact test desktop, editor process and window before reading any control. It resolves its Windows calls independently of the reader’s shared API bindings. The helper records the process exit code if the reader stops early.

`Interactions` passes real Windows OLE file data into the window’s drag and drop events. It requests the Windows text box’s composition client, displays provisional Arabic text, cancels it, inserts a final mixed-language string and checks the edit and undo state. Both software and normal display paths use the same test. It also resizes, minimizes and restores a live edit. It moves the actual editor and a modal off screen, then invokes the screen-change handler and checks both final frames. The test also sends [WM_DPICHANGED](https://learn.microsoft.com/en-us/windows/win32/hidpi/wm-dpichanged) to its own top-level window on the UI thread, cycling through 96, 144 and 192 DPI and back. It checks the scale that the editor received, the source coordinate under a zoomed point, pan in physical pixels, a pending adjustment, Compare, Cancel and every pixel in a composition with a pen stroke and bilingual text. It leaves the physical display configuration unchanged.

The interaction test waits for the recovery list to finish reading the profile after the editor clears its current document. It checks the two Home cards, reopens both draft revisions, verifies the original brightness adjustment and the second document's marks, then requires a successful process exit. It rejects a failed cleanup even when all earlier check lines are present.

For the additional shutdown trials, run the following after the two primary `Interactions` checks. The results collector includes each fresh run under `interactionHistory`. The earlier incomplete cleanup log and its software-rendered counterpart remain separate as `final/Interactions-0-initial.log` and `final/Interactions-1-initial.log`. They are only needed to preserve this run’s prior evidence.

```powershell
foreach ($n in 1..4) {
    $folder = Join-Path $qa "home-recheck-$n"
    if (Test-Path -LiteralPath $folder) { throw 'Use a fresh report directory' }
    foreach ($mode in 0,1) {
        ./tests/Windows/isolated.ps1 -Folder $desktop -ReportFolder $folder -Test Interactions -Tests $runner -Software:([bool]$mode)
    }
}
```

For a separate check of the shared workflow after the same change, repeat each Linux `test` case with `--extra=-postclose`. These additional runs store project copies next to their individual logs. The collector verifies the repeated assertion counts, transfer bytes and independent images without adding the repeated checks to the main totals.

The [Windows transfer test](../tests/Windows/ole-transfer.ps1) uses the SDK and Windows Desktop runtime on the test host. The script builds a separate [test program](../tests/Windows/OleTransfer/Program.cs) against the published binaries and checks their hashes. Windows Presentation Foundation (WPF) is used only by this test. It does not ship with the editor.

The source process exposes a temporary OLE data object with a unique name. The reader runs in another process and requests the same formats that a clipboard client would use. The source revokes the name on exit. The Windows image decoder provides the expected pixels. The incoming path uses the editor’s actual paste conversion. Outgoing PNG, incoming PNG, DIBV5 alone, the editor’s combined format list, and 1-, 8-, 24- and 32-bit bitmaps are checked separately. Each 192 × 120 image must match in size and alpha. The maximum permitted difference in a premultiplied color channel is one level.

A second desktop shares the user’s clipboard. These tests avoid reading or replacing its contents. Testing the clipboard owner, format negotiation through the system clipboard and delayed rendering after application exit requires a disposable Windows desktop session.

`Text` delivers English and Arabic characters, Return and a committed IME character message directly to the editor window in the private desktop. It compares the editable field and the saved project with the input, including a Unicode project path containing spaces, `#` and `%`. A real input method with pre-edit text and canceled composition requires a separate check.

For the complete validation record, both graphics modes must run with NVDA. For an accessibility test, set `$nvda` to the full path of the signed portable `nvda_noUIAccess.exe` from NV Access. The helper checks the signature, refuses to interfere with another running NVDA instance and gives the reader a temporary configuration with silent output. [review.py](../tests/Windows/review.py) uses NVDA navigator objects on the app's UI Automation tree. The test requires actual speech-log entries including the changed slider value, object, Apply and Export. These are automated speech checks. A user navigating by ear is a separate test.

The optional Windows `-Test Profile -Tests $runner` mode skips the full idle and repetition checks for fast investigation. `-Test Bench` measures the standard workload. `-Test Extended` repeats the same workload with 50 open, edit, export, undo and close cycles. It logs the shared renderer’s retained bytes, live document weak references, natural garbage collections, managed allocations, resident size and process handle counts. It never forces a collection.

For a paired launch comparison, pass the earlier build as `-Folder` and use `-CompareWith` for the second folder. Use `-Test Launch -Repeat 30` in each display mode. Each pair launches both self-contained applications with new private data directories, alternating which goes first. Compare all samples, including the first. Each build must report a usable workspace.

The delivered timing record includes aggregate host CPU, available physical memory and remaining commit capacity. The monitor records no application identities. For an independent run without the host table, omit the monitor entirely. To reproduce the table, bracket each timing command with the function below. The collector requires all 24 CSVs when any of these files exists. Report names on Windows are `launch-normal`, `launch-software`, `bench-normal`, `bench-software`, `bench48-normal` and `bench48-software`. For Linux use the OS, session, RAM and test name, such as `ubuntu-xwayland-4096-benchmark` and `debian-remote-4096-bench48`. One CSV covers a full guest run. The samples include host activity outside the editor.

```powershell
function Measure-EditorHostLoad {
    param([ValidatePattern('^[a-z0-9-]+$')][string]$Name, [scriptblock]$Run)
    $csv = Join-Path $qa "system-$Name.csv"
    $stop = Join-Path $qa "system-$Name.stop"
    if ((Test-Path -LiteralPath $csv) -or (Test-Path -LiteralPath $stop)) { throw 'Use fresh results' }
    $python = (Get-Command python.exe -CommandType Application | Select-Object -First 1).Source
    $meter = Start-Process -FilePath $python -WindowStyle Hidden -PassThru -ArgumentList @(
        '-B','tests/Windows/load.py',('"' + $csv + '"'),'--seconds','2400')
    try {
        & $Run
    } finally {
        New-Item -ItemType File -Path $stop | Out-Null
        $meter.WaitForExit()
        if ($meter.ExitCode) { throw 'Measurement failed' }
        $meter.Dispose()
    }
}
Measure-EditorHostLoad 'launch-normal' {
    ./tests/Windows/isolated.ps1 @common -Test Launch -Repeat 30
}
```

Use the example in place of the corresponding unmonitored command in a fresh results directory. Run only one benchmark at a time.

### Compare Windows pan and zoom

The [frame comparison](Results/FrameProfile.json) is a separate diagnostic with five rendering settings, including two GPU cache sizes. The [driver](../tests/Windows/frame_profile.py) varies the order so each setting runs once in each position. It starts 25 fresh processes on isolated desktops. Each uses the published Windows test runner, opens one 12 MP image, changes brightness twice and measures a stationary callback loop before moving the canvas. It records 241 intervals for each loop, UI drawing times, render markers, host load and the application manifest digest.

Run after the main measurements, one job at a time. Use the same `$runner`, `$qa` and distribution as above. Do not run another benchmark or guest at the same time.

```powershell
python.exe -B tests/Windows/frame_profile.py --run "$qa\frames" --runner $runner
if ($LASTEXITCODE) { throw 'Frame measurements failed' }
python.exe -B tests/Windows/frame_profile.py --collect "$qa\frames"
if ($LASTEXITCODE) { throw 'Frame log comparison failed' }
python.exe -B tests/Windows/frame_profile.py --verify "$qa\frames\FrameProfile.json"
```

The last command checks the filtered record without using raw test logs. Use `--distribution` for a separate release directory. A stopped series can resume between complete trials. Keep interrupted trials in the original directory and start a fresh series if a trial failed. Preserve the original timing results and identify this comparison separately.

### Windows installation and removal

The [installer harness](../tests/Windows/installer.ps1) needs the archived preview's complete Windows publish folder. The golden test project is included in the source. The real release installer is run in extraction mode. The test measures the longest relative filename in the Windows publish folder, verifies the last folder length that fits and tries one more character. The long case must stop before writing and leave a pre-existing file unchanged. For lifecycle testing, builds of the same installer recipe use a unique per-run ID, private shortcuts and a separate current-user registry subtree. The test verifies install, launch, upgrade, uninstall, reinstall of the previous build, fresh install, second removal and retention of unrelated files. It protects existing user associations.

```powershell
./tests/Windows/installer.ps1 -Distribution "$PWD\dist" -Compiler $compiler -ReportDirectory $qa -Preview "$PWD\dist-preview-0.1.0\Windows" -Fixture "$PWD\tests\Fixtures\preview-v0.1.imedproj"
```

### Recheck an installed copy without a developer SDK

The [Windows checklist](Windows-checks.md) covers the automated package check and the nine remaining acceptance cases. The ready-to-copy kit is `artifacts/ImageEditor-1.0.0-Windows-checks.zip`. To reproduce or verify it on the build machine, use Python 3.11 or newer from the project root.

```powershell
python.exe -B tests/Windows/check_kit.py
python.exe -B tests/Windows/check_kit.py --verify
```

The [kit builder](../tests/Windows/check_kit.py) checks both Windows hashes and five synthetic samples. It packs the scripts, samples, Windows checksum list and a plain-text checklist. It never replaces a different kit. Use `--output` to select another destination. Extract the kit on the test computer and place the two Windows downloads alongside the checksum file in `WindowsChecks/Downloads`. The test machine needs no Python installation. The kit stays separate from the app downloads. The kit’s `-DesktopWorkflows` switch adds eight desktop checks using the bundled `Fixtures/edges.png`. For each download in each graphics mode, the script checks a rotated export from the Windows file picker and a bilingual project saved using direct path input. The command below runs the four basic checks using just the scripts and downloads.

The [download check](../tests/Windows/distribution.ps1) uses only the PowerShell that ships with Windows 11 x64. It can be taken to a disconnected test system. Bring trusted copies of the setup, ZIP and checksum file in one folder. In another folder place `distribution.ps1`, `isolated.ps1` and `exercise.ps1` from [tests/Windows](../tests/Windows). Use a new report folder on each run. For example, from the folder containing the scripts on a disconnected test account run the following command with the paths adjusted for the test system.

```powershell
powershell.exe -NoProfile -NonInteractive -File .\distribution.ps1 -Distribution D:\Downloads -ReportDirectory C:\EditorChecks\FirstRun -RequireOffline
```

This checks the two download hashes against the supplied list before running either file. Verify the list separately against a trusted copy. Setup extracts to a private folder without changing shortcuts, file associations or uninstall registration. The script checks the ZIP in a separate folder, compares both manifests and runs each copy with normal and software graphics. It retains separate reports for the four checks. Use `-KeepExtracted` to retain the copies for additional tests. Extraction alone does not cover shell registration or uninstallation. Those still require the [installation checks](Validation.md#physical-checks-still-needed).

The `Packaged` check runs with the Windows PowerShell 5.1 included in Windows 11. It needs the two scripts `tests/Windows/isolated.ps1` and `tests/Windows/exercise.ps1` side by side. No test executable or image fixture is required. Use a trusted copy of the scripts and the [recorded package hashes](Results/Validation.json) to verify the distribution before testing it.

The example assumes the setup used its default destination and the ZIP was extracted beside the scripts to a folder called `ImageEditor`. Run it from the folder containing the two scripts. The check creates a temporary non-input desktop and fresh private data for each attempt. It leaves any open document, system clipboard and network settings alone.

```powershell
$installed = Join-Path $env:LOCALAPPDATA 'Programs\Image Editor'
$portable = Join-Path $PWD 'ImageEditor'
foreach ($folder in $installed,$portable) {
    $params = @('-NoProfile','-NonInteractive','-File',"$PWD\isolated.ps1",
        '-Test','Packaged','-Folder',$folder,'-RequireOffline')
    & powershell.exe @params
    if ($LASTEXITCODE) { throw 'Packaged test failed' }
    & powershell.exe @params -Software
    if ($LASTEXITCODE) { throw 'Software rendering test failed' }
}
```

The check compares 236 bundled files with the manifest, limits the test process’s runtime search to its private installation, opens an image, applies a bilingual composition, tests viewport coordinates and recovery, saves a project and produces all four outputs. A successful run prints the payload digest and display scale. Use the checks on a freshly provisioned, disconnected test system. The optional `-RequireOffline` switch rejects an active network adapter or SDK folder in the common locations it inspects. These checks alone cannot prove a clean installation. Omit the switch for a development machine. Complete the [remaining hands-on checks](Validation.md#physical-checks-still-needed) separately.

## Linux guests

The Windows-hosted [guest harness](../tests/Linux/guest.py) builds a disposable RAM filesystem from distribution packages. It needs the Windows x64 QEMU emulator and its supporting files in `$env:IE_TEST_EXCHANGE\qemu`, including `qemu-system-x86_64.exe` and `share`. WHPX is the normal accelerator. The optional `--tcg` fallback is for functional investigation only. One guest at a time uses the shared temporary image.

Build the Windows suite with `IE_TEST_EXCHANGE` defined first. It produces `cross.imedproj`. Prepare the self-contained Linux test runner with the same SDK and package cache. The first preparation step downloads the guest packages. It checks the distribution catalog digest against the HTTPS release metadata and each package against its catalog SHA-256. This is a test environment. No guest packages are bundled in the application.

```powershell
dotnet publish tests/Editor.Tests --no-restore -c Release -r linux-x64 --self-contained true '-p:DebugType=None' -o "$env:IE_BUILD\checks"
foreach ($os in 'debian','ubuntu') {
    python.exe -B tests/Linux/packages.py $os --assist --displays --remote --fetch
    if ($LASTEXITCODE) { throw "Package verification failed for $os" }
    python.exe -B tests/Linux/guest.py $os --base --run prepare
    if ($LASTEXITCODE) { throw "Guest preparation failed for $os" }
}
```

No guest has a network interface, host disk, shared clipboard, user home or developer SDK. Each boots its distribution kernel, launches GNOME and runs the editor as a normal UID. These minimal sessions do not include every distribution service. The remote test connects a separate read-only GTK VNC viewer to TigerVNC through a guest-private Unix socket. The application has no remote server or VNC dependency.

The following sequence checks the archive digest, uses the exact published application, and writes per-run logs to `$qa`. A fresh guest is used for each case. For runs that include the test host, the driver checks the shared files against the release manifest before boot. This includes the original app host, renamed `ImageEditor.bin` in the archive, and 222 other matching files. `Editor.Tests` uses the same entry script as the app. The package case additionally extracts the original tarball inside the guest and runs its launcher installation and removal.

```powershell
foreach ($os in 'debian','ubuntu') {
    foreach ($session in 'x11','xwayland') {
        foreach ($case in 'test','package','ui','assist','paths','displays','formats','actions') {
            python.exe -B tests/Linux/guest.py $os --release --session $session --run $case --extra=-final
            if ($LASTEXITCODE) { throw "Failed $os $session $case" }
        }
        & $runner --cross "$qa\$os-$session-cross.imedproj"
        if ($LASTEXITCODE) { throw "Failed project verification for $os $session" }
    }
    python.exe -B tests/Linux/guest.py $os --release --session xwayland --run scale --extra=-final
    if ($LASTEXITCODE) { throw "Failed mixed monitor scaling for $os" }
    python.exe -B tests/Linux/guest.py $os --release --session xwayland --run readiness --extra=-final
    if ($LASTEXITCODE) { throw "Failed delayed desktop startup for $os" }
}
```

- `test` includes actual out-of-space and unmount failures, link aliases, both desktop projects, independent Pillow checks and application-buffer scales of 1, 1.5 and 2.
- `formats` runs the round-trip suite, preview and native JPEG pixel comparisons, recovery card lifetime, profiling, recovery dialog failures, conflict handling and the independent 32-file orientation check.
- `ui` drives native GTK opening, multiline paste, Arabic IBus composition, drawing across the canvas boundary, save, export, GTK file drops and second-launch forwarding. The desktop driver checks the X connection and window manager immediately before launch. If the app exits early or no window appears, it checks the connection again, records the failure and includes the end of the guest compositor log. There is no automatic relaunch. The [earlier Debian XWayland results](Results/BeforePathEntry/Validation.json) include a failed first connection, one complete repeat with the original driver and two complete runs with the additional display check. The collector keeps that history in `displayHistory`, including a distinct log digest for each run. The drag source reports when GTK maps its window and starts the drag. The driver keeps that source open until GTK supplies the expected file count and the editor responds. It checks that canceling the two-file choice leaves the document modified. Each session records the two file counts and its log digest in `dropHistory`.
- `assist` uses an actual Orca process, AT-SPI, Speech Dispatcher and eSpeak with a null audio device. A guest-only terminal records the reader’s output line by line. The driver waits for each required control announcement before continuing and fails if it is absent. It checks the clipboard, an edit, shape selection, undo/redo, comparison, dialogs and an exported file.
- `paths` opens settings with **Ctrl+,** and verifies the setting, input and confirmation announcements with Orca. It pastes four exact paths, opens a quoted PNG, saves a project without typing the suffix, exports a rotated PNG and reopens the project. It checks the output’s alpha plane and verifies the original bytes.
- `actions` registers two temporary MIME handlers inside the disposable guest. It checks the Open image and Show in folder buttons against an exact path containing Arabic, spaces, `#` and `%`. It also renames a draft, cancels deletion, reopens the edited draft, confirms deletion and checks the source and both exports.
- `displays` activates two virtual outputs, resizes and minimizes an editor with an active adjustment, opens a dialog on the second display, disables that display, checks absolute window bounds, and verifies Apply followed by Undo. The X11 test uses the Xorg dummy driver. XWayland uses nested GNOME outputs.
- `scale` checks the compositor in each XWayland guest. GNOME uses two virtual 1920 × 1200 panels and a private configuration with fractional scaling enabled. One display stays at 100% while the second changes to 150%, 200% and back to 100%. A live slider must retain its value during each move. After Cancel and a Compare round trip, the test compares the full saved recipe and all 480,000 RGBA output pixels with the original export.
- `readiness` starts probing immediately and delays the nested GNOME desktop by two seconds. It must see an unavailable desktop, wait for a response, then open both the old sample and the current Windows project with the published editor. Each run checks text, recovery and all four export modes. The delay applies only to this test.
- `benchmark` and `bench48` additionally take `--memory 4096` or `--memory 8192`. Use `--seconds 800` for the longer run. `--session remote --software` enables the separate VNC test. The driver dismisses the initial overview and verifies focus on the editor. A private read-only client samples the central 720 × 450 pixels every 100 ms. It requires at least five changes during each run, excluding the clock and window title. The development-only `profile` case skips launch repetition and the full idle period. It cannot establish a release pass.

The [Windows project test](../tests/Windows/projects.ps1) reopens all four projects, one from each distribution and desktop session, plus the old preview with both graphics modes. It compares source digests after every packaged run. The collector verifies each transferred file against the bytes produced by that exact guest. The numeric test checks the saved source, annotation recipe and rendered geometry.

```powershell
./tests/Windows/projects.ps1 -Distribution "$PWD\dist" -Runner $runner -Reports $qa -Exchange $env:IE_TEST_EXCHANGE
foreach ($os in 'debian','ubuntu') {
    foreach ($session in 'x11','xwayland') {
        foreach ($memory in 4096,8192) {
            foreach ($case in 'benchmark','bench48') {
                python.exe -B tests/Linux/guest.py $os --release --session $session --memory $memory --run $case --seconds 800 --extra=-final
                if ($LASTEXITCODE) { throw "Failed $os $session $memory $case" }
            }
        }
    }
}
foreach ($case in 'benchmark','bench48') {
    python.exe -B tests/Linux/guest.py debian --release --session remote --software --run $case --memory 4096 --seconds 800 --extra=-final
    if ($LASTEXITCODE) { throw "Failed remote $case" }
}
foreach ($case in 'extended','sustained','allocator') {
    $seconds = if ($case -eq 'allocator') { 2000 } else { 1220 }
    python.exe -B tests/Linux/guest.py ubuntu --release --session xwayland --memory 8192 --run $case --seconds $seconds --extra=-final
    if ($LASTEXITCODE) { throw "Failed repeated-use run $case" }
}
python.exe -B tests/collect_results.py $qa
```

One Ubuntu XWayland run timed out waiting for the single-file prompt. The source had logged the earlier two files but never logged the single file. For the captured release, the original log is preserved under `ubuntu-xwayland-4096-ui-unoffered-<first eight characters of the Linux SHA-256>.log`. Run the corrected `ui` case with `--extra=-final` and a second time with `--extra=-handshake`. A saved interruption requires two full workflows with the drag events. The other three sessions can also record a separate `--extra=-handshake` observation. Keep every attempt in a different log. A normal run with no prior interruption needs just the updated `ui` test.

The first 200-cycle guest had a Wayland socket and an authority file, but both `xprop` and the test runner failed to connect to XWayland before the benchmark began. Its log is preserved as `ubuntu-xwayland-8192-sustained-unready-<first eight characters of the Linux SHA-256>.log`. The session now waits for GNOME’s outer window and a response from the nested window manager before it starts a test. A new guest must finish all 200 cycles. The collector keeps the two log digests separate. For the longer 500-cycle run the process timeout is 1,800 seconds and the guest timeout is 2,000 seconds. These limits allow time for boot and logging and do not change any measured target.

The 8 GiB Ubuntu XWayland session runs the same 50- and 200-cycle tests as Windows. Each cycle saves the edit for recovery, writes a JPEG, undoes the edit, closes the project and verifies that the decode cache is empty. The 200-cycle run also measures live sliders, Home cards and managed memory after the most recent natural collection. The Linux resource count represents open file descriptors. Only Windows has GDI and USER counts.

The separate `allocator` diagnostic repeats that sequence 500 times in a fresh guest. At cycle 1 and each tenth close, it records the [allocator totals](https://man7.org/linux/man-pages/man3/malloc_info.3.html) for all heaps, Linux resident page counts, thread count and committed managed heap memory. It discards the temporary XML report from the test process. The [sampling code](../tests/Editor.Tests/AllocationObservation.cs) only runs in the Linux test executable. It never changes allocator settings or forces collection. The observations measure the instrumented process and include the cost of its own bookkeeping.

For the [Linux allocation comparison](Results/LinuxMemoryComparison.json), the earlier package used the system defaults. Two further 50-cycle trials used 256 KiB and 128 KiB as the threshold for mapping large allocations. Run `--run extended` with `--mmap-kib 256` or `--mmap-kib 128` and a separate `--extra` suffix to repeat a trial. The normal release tests use the [shipped entry script](../packaging/start-linux.sh) for both the application and its measurement executable. This script supplies the default before the runtime starts. It respects an existing threshold in the environment. The package test checks default behavior, both supported overrides, symlinks, relative arguments and names with Arabic text, spaces, percent and hash characters.

### Follow-up performance checks

The controlled startup, memory and remote comparisons used builds made before the direct path setting. Their [original timings](Results/BeforePathEntry/Benchmarks.json) and [memory observations](Results/BeforePathEntry/Endurance.json) remain separate from the [current timings](Results/Benchmarks.json) and [current endurance checks](Results/Endurance.json).

The [Ubuntu startup rechecks](Results/StartupRechecks.json) keep the original 30 times alongside two additional sets of 30. The `launch` case runs only the application startup portion of the benchmark. After each process exits, it also records CPU time, major page faults and involuntary context switches. The time to a usable window still ends at the original readiness signal.

Run from the project root after preparing the guest. Use a new series name for each investigation. The commands below sample total host CPU once per second during each guest. They leave the original benchmark logs intact.

```powershell
$series = 'startup-' + [guid]::NewGuid().ToString('N').Substring(0,8)
$python = (Get-Command python.exe -CommandType Application | Select-Object -First 1).Source
foreach ($number in 1,2) {
    $name = "$series-$number"
    $csv = Join-Path $qa "$name.csv"
    $meter = Start-Process -FilePath $python -WindowStyle Hidden -PassThru -ArgumentList @(
        '-B','tests/Windows/load.py',('"' + $csv + '"'))
    try {
        & $python -B tests/Linux/guest.py ubuntu --release --session xwayland --memory 4096 --run launch --seconds 600 "--extra=-$name"
        if ($LASTEXITCODE) { throw "Startup check failed for $name" }
    } finally {
        New-Item -ItemType File -Path (Join-Path $qa "$name.stop") | Out-Null
        $meter.WaitForExit()
        if ($meter.ExitCode) { throw 'Host monitor failed' }
        $meter.Dispose()
    }
}
```

### Check preview timing on Linux

The main benchmarks measure the time from the slider change to the first animation callback after the UI draws the 1,024-pixel or 2,048-pixel version. The [preview diagnostics](Results/PreviewTiming.json) also record when the handler returns, when each new image is submitted for drawing and the times for the 20 JPEG exports after the slider changes. The follow-up report retains every export in all six runs, including the slower measurements under load. The comparison checks those times against the original callback samples from the same run. It uses 20 brightness adjustments in each of six fresh guests, in forward and reverse order. These short profiles omit the 30 launches and use a one-second idle period. Keep the full benchmarks for startup, idle and release targets.

Use the same Linux test runner, Windows host and guest directories as in the preceding steps. Choose a new series name. Keep a failed series intact if a run stops. The collector can resume between complete trials.

```powershell
$series = 'preview-' + [guid]::NewGuid().ToString('N').Substring(0,8)
python.exe -B tests/Linux/compare_previews.py --run $series
if ($LASTEXITCODE) { throw 'Preview profile failed' }
python.exe -B tests/Linux/compare_previews.py --collect $series
if ($LASTEXITCODE) { throw 'Preview samples differ from the original logs' }
python.exe -B tests/Linux/compare_previews.py --verify "$qa\$series-PreviewTiming.json"
```

The profile driver checks the exact Linux release archive, the 223 files shared by the test runner, the session and the test exit. The Debian remote sessions require visible changes at a separate client. Use `--distribution` when working with a staged build. The saved records contain timings, aggregate CPU samples and log digests.

### Remote desktop comparison

The [remote comparison](Results/RemoteComparison.json) uses two versions of the Linux archive. The [driver](../tests/Linux/compare_remote.py) checks both archives and compares 236 files before starting. The earlier version contains a native `ImageEditor` executable. In the second test version it is named `ImageEditor.bin` and the launcher is named `ImageEditor`. Supply the directory containing the earlier archive and its checksum list as `$previous` and its matched successor as `$successor`. The driver rejects any unrelated payload changes. The primary tests do not need those older packages.

```powershell
$series = 'remote-' + [guid]::NewGuid().ToString('N').Substring(0,8)
python.exe -B tests/Linux/compare_remote.py --previous $previous --current $successor --series $series
if ($LASTEXITCODE) { throw 'Remote comparison failed' }
```

The driver runs the earlier package first and last, with its matched successor in the middle two sessions. Each guest has 4 GiB of RAM, a separate VNC viewer and no network device. The results go to `$qa` under the series name. Compare the two orders separately. Host load includes other activity and can vary across runs.

For the complete handoff, run the extracted [Windows kit](Windows-checks.md) with `-DesktopWorkflows`. Select a new report folder named `kit-outcome` under `$qa`. Keep `-RequireOffline` for a disconnected clean machine. Omit it only when recording an explicitly identified development-machine run. Both the basic and desktop test reports must be present. The collector includes the kit hash and both downloads’ results when that folder exists. The handoff check requires this record.

[The results collector](../tests/collect_results.py) checks the expected run counts, exit markers, release sizes, hashes and timing arithmetic. It exports compact, filtered records to `$qa\results`. Use `--distribution` to check a separate release folder. Use `--only Validation`, `--only Benchmarks`, `--only JpegProfile` or `--only Endurance` to verify one group separately. A missing run stops collection. A fully collected run can miss the timing goal. See the [interpretation of the measurements](Performance.md).

The standard collection command stops on a native Windows reader interruption. Preserve the log and run any remaining cases in their own directories. Decide how many additional observations to collect before starting them. The example repeats the native Invoke workflow three times per graphics mode. Keep all results, including incomplete ones. Run the observations one at a time.

```powershell
foreach ($number in 1..3) {
    foreach ($mode in 'normal','software') {
        $observation = Join-Path $qa "reader-observation$number-$mode"
        if (Test-Path -LiteralPath $observation) { throw 'Keep each original observation' }
        try {
            ./tests/Windows/isolated.ps1 -Folder $desktop -ReportFolder $observation -Test Access -Native -Software:($mode -eq 'software') -Reader $nvda
        } catch {
            Write-Warning "Incomplete observation in $observation. Inspect the log before collection."
        }
    }
}
python.exe -B tests/collect_results.py $qa --reader-retests
```

With `--reader-retests` the collector records all native attempts, including their log digests. An interrupted series requires at least two additional observations in that graphics mode. The collector recognizes an Open dialog that stayed unobservable for 32 seconds and a failure to read back the Export filename after a completed Open. The driver stops before submitting an unverified path. An interruption never counts as a pass. A mix of complete and interrupted trials is marked intermittent. If none complete, the series is incomplete. Either result keeps AT-26 open. One extra software-mode trial ended when the runner restarted immediately after the shape was added. The record includes that interrupted trial and a replacement. For this specific external interruption the private report directory contains an `Access-1.interrupted` note with the SHA-256 of the truncated log. The collector checks the exact stopping point and digest and excludes that record from the minimum follow-up count. Other failures stop collection. Both direct input trials and the reader-free controls must succeed in each graphics mode for the handoff checks to pass.

The `-EnterButtons` runs use UI Automation to focus each button, verify focus and send Return to the private window. They check 16 activations with the Windows dialogs and 19 with direct input. The driver uses the slider’s accessibility interface. It fills the Windows picker by control ID or the editor’s path box using its value property. When a native picker takes more than three seconds to appear, the driver records the number of visible and hidden dialogs and the owner’s enabled state. The 32-second limit stays the same. The test leaves full Tab navigation and listening to a person.

## Debian package checks

The [builder](../packaging/deb.py) uses Python 3.11+ and the original release archive and checksum list in `dist`. It works on Windows and Linux. It refuses to overwrite different files. To repeat a build in a separate directory, pass the same `--output` directory to both commands.

```sh
python packaging/deb.py
python tests/Linux/verify_deb.py --release
```

The [independent verifier](../tests/Linux/verify_deb.py) checks the package structure, permissions, metadata, symlink, file checksums, desktop entry, icon and project file registration. It compares every application file to the portable archive. The `--release` option also checks the published hashes and four recorded installation results. Omit that option for a new candidate.

### Exercise installation on both distributions

First prepare the GNOME guests, synthetic cross-platform project and environment variables described under [Linux guests](#linux-guests). Keep the original archive at `dist/ImageEditor-1.0.0-linux-x64.tar.gz` and the installer in `dist/debian`. These tests use the Windows QEMU host. They fetch pinned official Debian and Ubuntu root filesystems and distribution dependencies on the host. The virtual machines have no network adapter or host disk.

```powershell
foreach ($os in 'debian','ubuntu') {
    python.exe -B tests/Linux/deb_guest.py $os --fetch-root
    if ($LASTEXITCODE) { throw "Missing base for $os" }
    foreach ($seat in 'x11','xwayland') {
        python.exe -B tests/Linux/guest.py $os --session $seat --run deb-plan --distribution dist/debian --seconds 480
        if ($LASTEXITCODE) { throw "APT planning failed for $os $seat" }
        python.exe -B tests/Linux/deb_guest.py $os --fetch-packages $seat
        if ($LASTEXITCODE) { throw "Missing dependency for $os $seat" }
        python.exe -B tests/Linux/guest.py $os --session $seat --run deb --distribution dist/debian --seconds 620 --extra=-final
        if ($LASTEXITCODE) { throw "Install test failed for $os $seat" }
    }
}
```

[Guest preparation](../tests/Linux/deb_guest.py) verifies cached files, adds the local package indexes and includes only the files selected by APT. [Installation checks](../tests/Linux/deb_lifecycle.sh) run in a fresh filesystem inside the guest. The test enables documentation that minimal container images normally omit. It uses the minimal required dependencies on X11 and includes recommendations on XWayland.

After installation and reinstallation, the guest verifies every installed application file against the published Linux archive. The editor runs as a normal user. The desktop driver opens a project through the registered launcher, tests the export dialog and closes the editor. After APT purges the package, the test checks for leftover files and menu entries and compares checksums of pre-existing user data. The [results](Results/DebianPackage.json) cover the installer separately from the original application acceptance report.

## RPM package checks

Use an x86_64 RPM build host. The tested build used AlmaLinux 9.9, RPM 4.16.1.3 and Python 3.11. Supply the unmodified `dist/ImageEditor-1.0.0-linux-x64.tar.gz` and `dist/SHA256SUMS.txt`. On AlmaLinux 9, install the build tools first.

```sh
sudo dnf install python3.11 rpm-build desktop-file-utils tar gzip xz findutils diffutils file
```

Run the [builder](../packaging/build_rpm.py) and [verifier](../tests/Linux/verify_rpm.py) as an ordinary user from the project root.

```sh
python3.11 -B packaging/build_rpm.py
python3.11 -B tests/Linux/verify_rpm.py --release
```

The builder checks the archive and manifest, then gives the original binaries to [rpmbuild](../packaging/rpm/image-editor.spec). The RPM installs the self-contained program in `/usr/lib64/image-editor`, with a command in `/usr/bin` and system desktop integration. The only removal script refreshes the desktop database when the last installed version is removed. DNF can remove that tool in the same transaction on minimal systems.

The verifier checks the internal RPM digests, dependency and script metadata, file list, SHA-256 digests, owners, permissions and symlink target. The package is unsigned. Use `--release` to compare it with the published checksums and [installation results](Results/RpmPackage.json). Omit that flag for an unpublished build. The build host and compression tools can affect the RPM bytes. Use a fresh `--output` directory on both commands for a separate candidate.

### Exercise the downloaded RPM

Use the synthetic `cross.imedproj` created by the Windows test suite. Place the downloaded RPM and its matching one-line `SHA256SUMS.txt` in `dist/rpm`. Generate the test bundle on the build host.

```sh
python3.11 -B tests/Linux/verify_rpm.py --test-bundle ie-qa.tar --cross-project /path/to/cross.imedproj
```

Use a new disposable x86_64 system for each test. The [lifecycle script](../tests/Linux/rpm_lifecycle.sh) creates a local test account and performs real DNF transactions. It needs root inside the guest, access to the distribution repositories and permission to create private mount, PID and network namespaces. In each guest, run the following commands as root with the bundle in the current directory.

```sh
set -e
mkdir /var/tmp/ie-check
tar -xf ie-qa.tar -C /var/tmp/ie-check
cd /var/tmp/ie-check
bash rpm_lifecycle.sh prepare
bash rpm_lifecycle.sh install
bash rpm_lifecycle.sh reinstall
bash rpm_lifecycle.sh tools
bash rpm_lifecycle.sh x11
# Also check XWayland on Fedora.
. /etc/os-release
if [ "$ID" = fedora ]; then
    bash rpm_lifecycle.sh wayland-tools
    bash rpm_lifecycle.sh wayland
fi
bash rpm_lifecycle.sh remove
```

AlmaLinux uses required dependencies only. Fedora includes recommended dependencies. Both include the packaged README even if the container image normally omits documentation. The installed app runs as the test user with no network connection. The [desktop test](../tests/Linux/package_desktop.py) uses Xvfb or a headless Weston session with XWayland, opens a project through GIO, opens and dismisses the export dialog and closes the editor. The removal test checks that registration is gone and verifies five existing user files by checksum.

## AppImage checks

Use a regular account on x86_64 Linux with Python 3.11 or later. Supply the original `dist/ImageEditor-1.0.0-linux-x64.tar.gz` and its entry in `dist/SHA256SUMS.txt`. On Debian 13 or Ubuntu 24.04, these commands install the build and inspection tools.

```sh
sudo apt update
sudo apt install python3 ca-certificates file desktop-file-utils squashfs-tools
```

Build and inspect the executable from the project root.

```sh
python3 -B packaging/build_appimage.py
python3 -B tests/Linux/verify_appimage.py --release
```

The [builder](../packaging/build_appimage.py) verifies the archive, its internal manifest and the Linux launcher. It downloads [appimagetool 1.9.1](https://github.com/AppImage/appimagetool/releases/tag/1.9.1) and the [type 2 runtime](https://github.com/AppImage/type2-runtime/tree/fedfad51acc2860b2916a1eef32ba4a500ff31ef). Both must match the pinned SHA-256 digests. It uses the tool's extraction mode, so the build does not need FUSE. The [AppDir](https://docs.appimage.org/reference/appdir.html) includes the application, a relative launcher, translated desktop entry, icon, MIME data and the [runtime license](../packaging/appimage/runtime-LICENSE.txt).

For an offline build, pass `--tools /path/to/tools` with the verified files `appimagetool-x86_64.AppImage` and `runtime-x86_64` in that folder. Keep these files when reproducing a release. The upstream continuous runtime download can change. The builder rejects different bytes. The [results](Results/AppImage.json) record both hashes and the signing key used to verify the upstream runtime. The final AppImage is unsigned.

The [verifier](../tests/Linux/verify_appimage.py) uses `unsquashfs` to inspect the file without executing it. It checks the runtime, internal links, file modes, metadata and every application file against the Linux archive. Use `--release` to check the published hashes and seven test records. Omit it for a new candidate. A separate build can use the same fresh `--output` directory on both commands.

### Exercise the downloaded AppImage

Place the public download and its single matching line from the [checksum list](SHA256SUMS.txt) in `dist/appimage`, naming the checksum file `SHA256SUMS.txt`. Use the synthetic Windows test project to create the test bundle.

```sh
python3 -B tests/Linux/verify_appimage.py --release --test-bundle appimage-qa.tar --cross-project /path/to/cross.imedproj
```

Use a fresh x86_64 test system with the [desktop libraries](Release-notes.md#linux-desktop-components), FUSE 3 with a working `/dev/fuse`, Python 3, Bash, coreutils, diffutils, util-linux, D-Bus, Xvfb and libXtst. For the Wayland test, add Weston and XWayland. Start with no installed Image Editor or .NET. The test system must support mount, PID and network namespaces. Run the following as root only inside that disposable system.

```sh
set -e
useradd --create-home --user-group --shell /bin/bash editor
mkdir /var/tmp/ie-check
tar -xf appimage-qa.tar -C /var/tmp/ie-check
cd /var/tmp/ie-check
bash appimage_lifecycle.sh x11
# Also run on Debian 13, Ubuntu 24.04 and Fedora 44 with Weston and XWayland.
bash appimage_lifecycle.sh wayland
```

The [test](../tests/Linux/appimage_lifecycle.sh) isolates the desktop and runs the editor as a normal user with a temporary home and no network connection. It tests direct and symlink launch, default and software graphics, project paths with spaces and Arabic text, recovery, export and extraction. The [desktop driver](../tests/Linux/package_desktop.py) checks the live FUSE mount, opens and dismisses export options and verifies unmount on exit. Finally the test removes the copy of the AppImage and compares the original user files by checksum.

## Check the delivered records without the private test machines

Run these read-only checks from the project directory after copying the complete handoff, including `dist`, `artifacts`, `docs/Results` and `tests`. Python 3.11 or newer is sufficient.

The check compares all five published checksums with the release records and verifies the download links in the README and release notes. It checks the Windows ZIP as a local build. When `dist/debian`, `dist/rpm` or `dist/appimage` is present, it also checks that package and its checksum directly. For native package inspection, use the [DEB](#debian-package-checks), [RPM](#rpm-package-checks) and [AppImage](#appimage-checks) checks above.

```powershell
python.exe -B tests/verify_packages.py dist
python.exe -B tests/verify_handoff.py
python.exe -B tests/Windows/check_kit.py --verify
```

[The handoff check](../tests/verify_handoff.py) compares the saved package and specification digests with this copy. It checks local files and heading links, case coverage, assertion counts, startup comparisons, both Windows downloads, the install path boundary, render equality, screen-reader observations, clipboard evidence and repeated-use counters. It also checks the dialog times, focus times and outcomes in all three screen reader tables against the filtered logs. It recomputes the p95 timings and frame percentage for each of the 11 configurations, checks the summary in the release notes and verifies both follow-up comparisons against their raw samples. It also checks the two launch rechecks, the four comparison sessions and the download and expanded sizes. It checks the host load summaries and compares 367 numbers in the [performance tables](Performance.md) with the saved samples and summaries, allowing only for the displayed rounding. A consistent handoff can contain missed performance goals and open acceptance cases. Both are printed explicitly. A checksum confirms file identity against a trusted copy. It cannot establish the publisher’s identity.

## Remaining manual verification

Use the original [acceptance table](Specification.md) and the [recorded results](Validation.md). On a physical test desktop, try mouse and keyboard workflows with real clipboard consumers, the file manager, IME, screen readers, and mixed-scale monitor disconnects. Use a clean Windows test account for ordinary shell registration. For independent performance qualification use the specified display and memory configurations and record their hardware. Keep the original results when a rerun changes the measured outcome.
