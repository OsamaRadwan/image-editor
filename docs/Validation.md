# Image Editor 1.0.0 validation

20 December 2026 · Pre-release test results · x64

The tests covered the Windows installer, the locally built portable ZIP and the Linux archive. **Full release sign-off remains open.** The acceptance log records **23 passed cases and 9 partial cases**. The gaps concern live Windows clipboard and input methods, file-link permissions, accessibility, display changes and a clean offline Windows installation. The [performance report](Performance.md) lists measured targets and any misses. No target has been waived. The [Windows dialog tests](#screen-reader-results) found a specific problem with NVDA on an isolated desktop. All four tests using **Enter file paths directly** passed. Open **View → Display settings** or press **Ctrl+,** to enable this option.

[Original specification](Specification.md) · [Test instructions](Testing.md) · [Recorded results](Results/Validation.json) · [Download checksums](SHA256SUMS.txt) · [Release notes](Release-notes.md)

## Automated coverage

The six main suites ran **5,212 assertions** across Windows and four Linux desktop configurations. Independent decodes, pixel comparisons, installation, accessibility and timing checks run separately. Repeating a check on another system tests compatibility with that system.

| Suite | Windows | Each Linux configuration |
| --- | ---: | ---: |
| Engine, formats, storage, geometry, color, failure injection and large files | 574 | 587 |
| Export, orientation and cropped text | 121 | 121 |
| Desktop interaction | 67 | 67 |
| Save, clipboard, file paths, dialogs and close | 172 | 172 |
| Recovery failure and project conflicts | 55 | 55 |
| Keyboard, accessibility, appearance and retention | 43 | 43 |
| **Total** | **1032** | **1045** |

In a separate preview test, each platform compared 69,216,380 rendered pixels across 77 images, including transparency, text, crops, flips and rotations. The parallel path matched the serial renderer byte for byte. Each platform also canceled rendering in progress and produced the correct result on the next render. The number of canceled requests depends on how many renders finished first.

A second comparison checked the lower-memory JPEG path against the original full-image decode for 71 outputs and 46,639,904 pixels on each system. All four channels matched exactly. Tests covered EXIF orientation, quarter turns, mirrors, partial last rows, cropped marks, the 12 MP text and drawing fixture, grayscale, progressive scans and Display P3. A truncated scan failed. A complete export succeeded after canceling a render. The tests kept the original source digest. Together the two rendering comparisons checked **579,281,420 pixels** across all five environments with zero differences.

The clipboard checks include pasting two opaque images whose unused channel contains every byte value, then reopening both retained PNGs. Four small DIBV5 fixtures exercised both row orders with two alpha encodings. The decoder rejected 25 malformed or oversized variants and refused a valid image with an insufficient allocation budget. The [Windows process tests](../tests/Windows/OleTransfer/Program.cs) ran separately from the assertion counts.

Linux includes additional checks for real symbolic links, out-of-space failures and an unmounted filesystem. On Windows the account permitted hard links and NTFS junctions. It lacked file symbolic-link privileges.

All **34 Linux functional runs** passed after the retests described below. Each run started in a fresh offline guest. The [retest notes](#retests) preserve the earlier failures. The application opened a Windows-created project and the older preview document. The Linux test runner matched 223 files in the application package. The package test unpacked the release archive in each guest and verified 237 hashes, including the launcher and native executable.

| Guest and session | Engine and desktop | Format and recovery | Launcher | Dialogs, input and drops | Clipboard and Orca | Direct paths | Display removal | Export actions and drafts | GNOME scale changes |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Debian 13 GNOME, X11 | Pass | Pass | Pass | Pass | Pass | Pass | Pass | Pass | XWayland only |
| Debian 13 GNOME, XWayland | Pass | Pass | Pass | Pass | Pass | Pass | Pass | Pass | Pass |
| Ubuntu 24.04 LTS GNOME, X11 | Pass | Pass | Pass | Pass | Pass | Pass | Pass | Pass | XWayland only |
| Ubuntu 24.04 LTS GNOME, XWayland | Pass | Pass | Pass | Pass | Pass | Pass | Pass | Pass | Pass |

## Systems and test boundaries

| System | Configuration |
| --- | --- |
| Windows 11 Enterprise 25H2 | Build 26200.9974, x64. Intel Core i7-1355U, Iris Xe driver 32.0.101.7088, 23.7 GiB installed memory visible to Windows, NVMe SSD. Primary display 1920 × 1080, reported 59 Hz. The packaged workflow reported 100% scaling. A preceding build used 125%. Tests ran in a non-input desktop. |
| Ubuntu 24.04 LTS | Kernel 6.8.0-31-generic, GNOME Shell and Mutter 46.0, XWayland 23.2.6, Orca 46.1. |
| Debian 13 | Kernel 6.12.117+deb13-amd64, GNOME Shell and Mutter 48.7, XWayland 24.1.6, Orca 48.1. |
| Linux test host | QEMU x64 with WHPX, four virtual CPUs, 4 GiB for functional tests, a RAM filesystem and no network interface or shared drive. The normal desktop user ran the editor without an SDK. These minimal GNOME sessions omit unrelated distribution services. |
| Display paths | Windows used the normal and forced software paths. Linux used software rendering, GNOME X11 on Xvfb, nested GNOME Wayland with XWayland, and Xorg dummy outputs for X11 monitor tests. No native Wayland qualification is claimed. |
| Application | Release with ReadyToRun, SDK 10.0.405, bundled .NET 10.0.16, Avalonia 12.2.2, SkiaSharp 3.119.4, HarfBuzzSharp 8.3.1.5. [Locked versions](../Directory.Packages.props) and the per-package `build.json` identify the payload. |

## Acceptance log

**Pass** means the stated check passed within the environments above. **Partial** identifies a specific gap in direct testing. The original [acceptance table](Specification.md#15-acceptance-tests) defines the scope. The FR column lists all 20 functional requirements through the cases that exercise them.

| Case | FR | Outcome | What ran and what remains |
| --- | --- | --- | --- |
| AT-01 | 01, 12 | Pass | Direct path entry, Windows and GTK file dialogs, launch arguments, Linux launcher and second-instance forwarding, Windows OLE data routed through the drop handlers and GTK file drops. Original file digests stayed unchanged. Windows Explorer shell integration used isolated registration. |
| AT-02 | 01, 15 | Pass | A multi-file drop offered a single choice. Canceling the chooser or save prompt preserved the current work. The Windows test selected and opened the second file. |
| AT-03 | 02, 13 | Partial | Text paste stayed in the field. A test clipboard and Linux exercised image paste, repeat paste and modified-document cancellation. A second Windows process sent PNG, four bitmap depths and an alpha-masked DIBV5 through the actual OLE bridge. The live Windows clipboard still needs an isolated session. |
| AT-04 | 02, 11 | Partial | Linux checked real clipboard dimensions, edited pixels, colors and transparency. A separate Windows process decoded the outgoing PNG. All eight Windows OLE transfers matched all 23,040 pixels exactly. Windows refused a named private window station. An exclusive, system-named request found an existing station. The test used a temporary OLE object to protect the user's clipboard. |
| AT-05 | 04 | Pass | All eight EXIF orientations, including mirrors, went through JPEG, PNG and both WebP modes. A separate reader verified dimensions, corner colors and orientation metadata for 32 outputs per platform run. |
| AT-06 | 04, 08 | Pass | Crop rounding, inverse coordinates, quarter turns, flips on visible axes and history were checked against source geometry. |
| AT-07 | 05, 08 | Pass | Many slider changes formed a single Apply step. Cancel restored the opening values. Undo, Redo and Reset stayed unavailable during active transactions. |
| AT-08 | 05, 20 | Pass | The color matrix was checked against the reference calculation for all five filters, different strengths, adjustment values and identity. Solid samples used one 8-bit level of tolerance. |
| AT-09 | 03, 06, 07 | Partial | Both Windows renderers received simulated 100%, 150% and 200% scale changes. A zoomed anchor, the pending edit, Compare, Cancel, stroke and text sizes and all 23,040 composed pixels survived. Both GNOME XWayland sessions moved an active edit between differently scaled virtual monitors at 100%, 150% and 200%. Each saved recipe and all 480,000 RGBA pixels matched after Cancel and Compare. Mixed-DPI physical monitors remain untested. |
| AT-10 | 04, 06 | Pass | Cropped through bilingual text, rendered, undid, saved, reopened, expanded and edited it. Hidden content and the original pixels returned. |
| AT-11 | 06, 20 | Partial | Tests covered English, Arabic, mixed numbers, direction, wrapping, alignment, missing glyphs and real Linux IBus composition. In both Windows graphics modes, the real text field showed and canceled provisional Arabic text. A mixed commit stayed inside the tool until cancellation. Separate tests checked multiline character input, a committed IME character message and the exact saved text. An installed Windows input method still needs a live test. |
| AT-12 | 07, 08 | Pass | Independent strokes, pointer release outside the canvas, keyboard drawing, shape creation, movement, opacity, ordering, deletion, undo and committed image contents were checked. |
| AT-13 | 04, 11 | Pass | Native, cropped, rotated and reduced dimensions reopened correctly. Invalid enlarged sizes were rejected. Edited text and marks were included at output scale. |
| AT-14 | 11 | Pass | Pillow reopened 12 reference exports per run. The checks cover JPEG matting, PNG alpha, WebP VP8 and VP8L, profile conversion, edges and metadata removal. |
| AT-15 | 09, 15 | Pass | An actual child process was terminated after saving a revision. Another process reopened the retained image and last durable edits with empty history. |
| AT-16 | 09, 15 | Pass | Deletion and replacement of the external source left the private copy intact. Linux also detached a mounted source volume and reopened the draft. |
| AT-17 | 10, 20 | Pass | Transferred projects in both directions. Each of the four Linux project hashes matched its file on Windows. Source hashes, recipe, output dimensions and bilingual layout matched. The previous version's project opened and could be edited without changing its bytes. |
| AT-18 | 10, 15 | Pass | Saved a named project, edited and exported it. Its modified state and the saved file stayed intact. Close, Open, paste and drop paths protected the active document. |
| AT-19 | 12 | Pass | Tested a locked file, read-only paths, a full 1 MiB filesystem, removal during publication, a partial stream and failed recovery writes. The target and last durable work survived. Actual unmount and out-of-space tests ran on Linux. |
| AT-20 | 12 | Pass | Created or changed a destination after preparing the save. The conflicting target survived and the editor required a fresh decision. |
| AT-21 | 12 | Partial | Canonical aliases, long Unicode paths, hard links and Windows directory junctions passed. Linux also exercised real file and directory symlinks. A Windows file symlink remains untested. |
| AT-22 | 11, 15 | Pass | Canceled before publication and after success. Killed a writer around publication. Inspected the journal against the exact target and retained uncertain provider outcomes without automatic duplication. |
| AT-23 | 17 | Pass | Tested 12 MP, 48 MP, panorama, excessive dimensions, small explicit budgets, reduced-size proposals and controlled refusal. Separate performance thresholds appear in [Measurements](Performance.md). |
| AT-24 | 08, 17 | Pass | History bounds, preservation of marks, confirmed reset, undo and disabled transaction commands passed. The [long tests](Performance.md#longer-sessions-and-recovery-cards) covered 50 and 200 cycles each on Windows and Ubuntu, plus 500 on Ubuntu. All 1,000 closes emptied the decode cache. The lifetime test found no discarded Home cards still in memory after collection. |
| AT-25 | 03, 15 | Partial | In all four Linux sessions a second virtual display was disabled with the dialog open. Both frames stayed reachable and Apply and Undo worked. Windows exercised real resize, minimize and restore, then a simulated monitor notification with both windows off screen. A physical Windows disconnect remains open. |
| AT-26 | 13, 14 | Partial | NVDA and Orca verified direct file entry, editing, object selection, changing values and export. Large text, keyboard controls, contrast and RTL passed automated checks. The [Windows dialog results](#screen-reader-results) record the native picker interruptions separately. A person still needs to navigate by ear. |
| AT-27 | 18 | Partial | Linux guests were offline and SDK-free. Both packages ran with a system-only path and empty runtime lookup location on an SDK-equipped Windows host. The stock Windows PowerShell test passed with both graphics modes. A fresh offline Windows machine is still required. |
| AT-28 | 18, 20 | Pass | All four GNOME sessions exercised native dialogs, clipboard transfer, file drops, pointer capture, IBus input, application-buffer scaling, direct file paths and Orca. The two XWayland sessions also passed GNOME fractional compositor scaling. Linux hardware acceleration remains outside these runs. |
| AT-29 | 09, 19 | Pass | Checked safe cache cleanup, draft removal, preview schema compatibility, install, upgrade, rollback and uninstall. Existing work and unrelated user files survived. There is one supported project schema. |
| AT-30 | 12, 15 | Pass | Tested a competing process, alias locks, an externally replaced project, read-only reopening and canceling Save As. No conflicting file was overwritten. |
| AT-31 | 16 | Partial | Both Linux distributions completed import, edit, save, recovery, clipboard and export without a network interface. Windows used only local test data. The Windows host network was left untouched. |
| AT-32 | 01, 10, 19 | Pass | Corrupt files, animation, unsafe archives, malformed records, excessive complexity, unsupported schema and missing fonts failed without accepting an invalid edit or damaging a valid project. |

## Release and integration evidence

- A locked, offline rebuild in a different output folder reproduced the digests of the Windows ZIP and Linux archive. The Windows setup has its own checksum. The app and engine DLLs omit local build paths. Windows signing was unavailable.
- All five [public downloads](SHA256SUMS.txt) are below 100 MiB. The [DEB tests](Results/DebianPackage.json) on Debian and Ubuntu and the [RPM tests](Results/RpmPackage.json) on Fedora and AlmaLinux verified installation, reinstallation and removal. Both packages matched all 238 application files in the Linux archive.
- The [AppImage tests](Results/AppImage.json) checked those same 238 files, then ran the public download offline on X11 on all four distributions and on XWayland on Debian, Ubuntu and Fedora. The tests verified that the AppImage mounted, opened a project and the export dialog, and unmounted on exit. The extraction fallback also worked. These Linux package checks are separate from the 32 application acceptance cases.
- The real Windows installer was run in extraction mode. Its payload and the extracted ZIP each matched all 237 files from the Windows publish folder. The same installer recipe with private shortcut targets, application ID and current-user registry keys passed preview install, upgrade, removal, rollback, removal, fresh install and removal. A test project and unrelated user files remained. No global associations or system startup changes were needed. The installer accepted a 189-character destination and opened the preview project. At 190 characters it stopped before writing, explained how to choose a shorter path and left the existing test file intact. The longest packaged file requires another 70 characters including the separator.
- The [Windows download test](../tests/Windows/distribution.ps1) checked both hashes, extracted both downloads and verified 237 application files in each. Stock Windows PowerShell 5.1 checked every payload digest against the shared manifest. The setup payload and ZIP passed with normal and software rendering at 100% scale. Each run opened an image, edited English and Arabic text, zoomed, saved recovery data and a project, reopened it and produced JPEG, PNG, lossy WebP and lossless WebP.
- The [standalone kit](Testing.md#recheck-an-installed-copy-without-a-developer-sdk) reproduced the four package runs and added eight desktop workflows. An independent decoder checked every pixel of a rotated PNG. A separate check verified the saved Arabic and English project text. The kit's [offline option](Windows-checks.md) stopped before extraction on the connected host. Successful Windows runs used the development machine. Network configuration and SDK installations were left unchanged.
- The Linux package verified its launcher, 237 payload hashes, real symlink launch from a Unicode path, relative project arguments, inherited memory settings, shared libraries, launcher and MIME discovery, refusal to overwrite an unrelated launcher, repeated registration, a real project launch from a Unicode path, repeated removal and preservation of the existing defaults, old preferences, draft, project and export.
- Both Windows graphics modes opened each of four Linux projects and the earlier preview. The test matched the digest of every received project with the exact bytes sent by its Linux session. Projects created by the Windows, Debian and Ubuntu writers reopened with 800 × 600 output, a 181-pixel layout height and ink bounds (205, 226) through (597, 372). This tests one mixed-direction layout with the bundled fonts. It does not guarantee identical compressed bytes or glyph rasterization for every possible document.
- On Windows, the 99th percentile of the composited edge error in the independent checks was 1 level for PNG, 5 for JPEG, 2 for lossy WebP and 1 for lossless WebP. Lossy edge checks are separate from the reference color-matrix checks. All 417 English resource keys matched their Arabic counterparts and substitutions.
- Every Linux session invoked **Open image** and **Show in folder** with private guest handlers. The handlers received exactly one correct path containing Arabic, spaces, `#` and `%`. Each session also renamed a draft, canceled removal, reopened and verified a rotation, then confirmed deletion and verified both exported files and the source were intact. Default applications on the Windows host were left untouched.
- For each XWayland scaling test, GNOME used two virtual 1920 × 1200 monitors. The first stayed at 100%. The second went from 100% to 150%, then 200%, then 100%. The editor moved onto each screen at each step. Brightness stayed at 37 until Cancel. Project comparison included two freehand strokes, a rectangle and a mixed-language text object. Pillow decoded and compared the exported images.
- With **Ctrl+,** or **View → Display settings**, users can enable **Enter file paths directly** and type a local path for Open, Save As or Export. File selectors remain available. The tests checked quoted names, automatic suffixes, invalid paths, active focus, field direction in Arabic layout, persistence, cancellation, collision handling and protection of originals.

## Screen reader results

Linux used Orca with AT-SPI, Speech Dispatcher and eSpeak. Each of the four sessions reported the nine expected announcements, including the brightness value of 24 and the selected rectangle. Direct input added three checks for **Enter file paths directly**, **File path** and **Use path**. Orca verified the field and action during each of four exact pastes in every session. The tests reopened the saved project and checked the rotated PNG’s 23,040 alpha values.

Windows used NVDA 2026.3.2 with a private, silent configuration. UI Automation focused the controls. The Invoke trial used the automation action and the Enter trial sent Return to each focused button. The direct workflow required 19 button activations and 14 distinct announcement checks, including the brightness value of 18 and the selected rectangle. It also checked the decoded PNG and the original file hash. Field times start when the driver begins checking focus after it activates the preceding button. They exclude the driver's fixed delay.

| Windows graphics | Direct path action | Field focus, Open / Export | Announcement checks | Result |
| --- | --- | ---: | ---: | --- |
| Default | Invoke | 16 / 28 ms | 11 + 3 | Pass |
| Default | Enter | 5 / 21 ms | 11 + 3 | Pass |
| Software | Invoke | 6 / 20 ms | 11 + 3 | Pass |
| Software | Enter | 14 / 14 ms | 11 + 3 | Pass |

The next table covers Windows system dialogs with NVDA running. Each timer starts after the automation wait following button activation. It ends after two checks confirm the dialog closed. A complete run requires 11 speech targets, the edit, selection, export, independent decode and unchanged source. Times are in milliseconds. A dash means the test did not confirm that the dialog closed.

| Windows graphics | Native action | Open dismissed | Export dismissed | Outcome |
| --- | --- | ---: | ---: | --- |
| Default | Invoke | — | — | Open dialog not observed within 32 seconds |
| Default | Enter | — | — | Open dialog not observed within 32 seconds |
| Default | Extra 1 | — | — | Open dialog not observed within 32 seconds |
| Default | Extra 2 | 11,430 | 11,200 | Pass |
| Default | Extra 3 | — | — | Open dialog not observed within 32 seconds |
| Software | Invoke | 10,789 | — | Export field could not be verified |
| Software | Enter | — | — | Open dialog not observed within 32 seconds |
| Software | Extra 1 | 10,848 | — | Runner interrupted after adding a shape |
| Software | Extra 2 | — | — | Open dialog not observed within 32 seconds |
| Software | Extra 3 | 10,907 | 1,172 | Pass |
| Software | Extra 4 | 10,907 | 1,945 | Pass |

With the native dialogs, **3 of 11** NVDA runs completed. All additional attempts used Invoke. The runner restarted during the first extra software test, after the editor opened the image and added a shape. That incomplete log is included above. One replacement brought the number of extra attempts that reached a test outcome to three per graphics mode. The driver could not find a visible Open dialog within 32 seconds in 6 runs. During each check the editor was disabled and Windows reported a hidden dialog. In one other run, the driver stopped when it could not verify the Export filename. No unverified path was submitted.

We repeated the same native workflow without NVDA, using the same automation client. Each run checked selection, changes to the brightness value, the exported image and the original file. The Enter runs activated 16 buttons. Dialog dismissal times are in milliseconds.

| Windows graphics | Action without NVDA | Open dismissed | Export dismissed | Outcome |
| --- | --- | ---: | ---: | --- |
| Default | Invoke | 813 | 754 | Pass |
| Default | Enter | 868 | 785 | Pass |
| Software | Invoke | 891 | 754 | Pass |
| Software | Enter | 818 | 765 | Pass |

With NVDA, all four direct path runs completed. The editor’s direct path setting offers a way to work without waiting for a system dialog. The [filtered records](Results/Validation.json) retain the individual results. A person still needs to navigate with each reader and confirm the spoken names, errors, focus and tab order on an input desktop.

On the [preceding build](Results/BeforePathEntry/Validation.json) a native picker sometimes remained hidden for at least 32 seconds in both graphics modes. The main window was disabled while the application waited for a Windows dialog. A separate Windows test with no editor code also showed longer waits on some NVDA runs. Moving a test picker to the owner thread did not resolve the issue consistently. That experimental change is absent from the release. The measurements do not establish a cause or show how often this occurs on a physical input desktop.

## Retests

Two initial Debian X11 checks stopped in the test harness. The new Orca case was missing from the list of allowed guest scenarios. A second test supplied an extensionless device path to a PNG output field. That selected a different path after the expected .png suffix was added. The corrected test points a .png alias at the device and verifies refusal. Both passed on the same application package after the test fixes. The Windows workflow suite also ran again with the updated test runner.

The first Windows interaction test passed its seven control checks, then tried to remove a private test profile while Home was still reading the recovery list. Cleanup failed on location.json. The corrected test waits for the Home operation to finish, checks both cards and reopens both recovery drafts before exiting. It verifies that the first document kept its brightness setting, the second kept its text and stroke, and the canceled change stayed out of recovery. All ten fresh runs completed and exited cleanly, five per graphics mode. A similar wait in the shared close test was also checked on all four Linux desktops. Repeats are excluded from the 5,212 assertions above. The earlier interruption remains in the [recorded results](Results/Validation.json).

The first standalone Windows check used a 175-character report folder. Setup rolled back when a generated destination reached 264 characters. The kit now uses a shorter working folder for long report paths. The next run passed at the same folder depth and saved all summaries in the requested folder. The setup now checks a custom installation path before replacing files. The updated setup, portable ZIP and revised kit went through the full checks again. Only the installer changed. The two portable archives and Windows build manifest matched the first candidate by SHA-256.

One Ubuntu XWayland run timed out waiting for the prompt after the second file drop. The GTK source logged the first two files and the cancellation left the project modified. It never logged the single-file offer. The [test](../tests/Linux/scenario_io.py) now waits for the source to map and start a drag and keeps it open until it has supplied the files and the editor responds. Two fresh Ubuntu XWayland runs completed the entire workflow. All three other environments passed with this change as well. The [records](Results/Validation.json) keep the timeout and all completed observations. These tests do not establish why the original offer was missing.

In an earlier Debian XWayland run the editor could not connect to the display. Three fresh sessions passed. The [driver](../tests/Linux/scenario.py) now checks the X connection and window manager just before launch and records early exits. The [earlier records](Results/BeforePathEntry/Validation.json) retain those results separately.

The first [Ubuntu 200-cycle test](Performance.md#longer-sessions-and-recovery-cards) stopped before the benchmark because the nested X server was unavailable. The [test launcher](../tests/Linux/session.sh) now waits for the desktop to answer. In two separate checks we delayed GNOME by two seconds and started probing immediately. Ubuntu needed 3 additional checks and Debian needed 3. On each desktop the published editor then opened the earlier sample and the current Windows project. Both projects passed the text, recovery, save and export checks. The two deliberately delayed starts are separate from the performance samples.

An independent Windows process exposed two paste errors. A 24-bit image arrived as opaque pixels with zero padding. Treating the padding as transparency erased all the color. The [conversion](../src/Editor.Desktop/ClipboardImages.cs) now reads the stored colors and sets alpha to 255 only for explicitly opaque inputs. The standard decoder also failed on a transparent DIBV5 transferred without a file header. The editor checks the packed bitmap header, masks, size and memory allowance before reading the rows. It preserves premultiplied pixels and converts straight colors if a color component exceeds alpha. The formats lack a separate flag for these two encodings, so an ambiguous image uses the Windows premultiplied convention.

The [Windows transfer check](../tests/Windows/ole-transfer.ps1) matched 30 release libraries. It compared PNG in both directions, the combined formats the editor offers, a transparent DIBV5 alone and 1-, 8-, 24- and 32-bit bitmaps. Each of the eight cases used an independent process. Windows Imaging Component supplied the expected pixels. The maximum alpha and premultiplied channel errors were zero.

When the editor refreshed the list on Home, discarded recovery cards remained connected to the main window’s theme notifications. A test with 20 empty and 20 populated cards found all 40 still reachable. Each card now tracks its own resources. The [lifetime test](../tests/Editor.Tests/RecoveryListLifetime.cs) found no detached cards after collection, and the visible card still responded to a theme change. Only that focused test requests collection. The editor and the timed runs rely on the runtime’s normal memory management.

The Linux process originally peaked at 434.01 MiB during a 500-cycle workload. The [launcher](../packaging/start-linux.sh) now supplies a 256 KiB threshold for large allocations unless the user already set it. The initial repeat reached 266.41 MiB. The [performance report](Performance.md#detailed-linux-memory-check) gives the separate 500-cycle result for this release candidate and the [earlier measurements](Results/LinuxMemoryComparison.json).

Early remote desktop tests did not prove that the viewer received image updates. The GNOME overview could cover the editor. The [test driver](../tests/Linux/scenario_benchmark.py) now checks focus on the editor, and a [separate read-only viewer](../tests/Linux/scenario_remote.py) samples the central 720 × 450 region every 100 ms. This excludes panel and clock changes. Each workload must produce at least five changes. The current 4 GiB Debian runs recorded 305 changes with the 12 MP image and 11 with the 48 MP image. Both runs used the requested software renderer.

The first Ubuntu XWayland launcher test sent the window manager shortcut at the client layer and timed out after the document had opened. Sending it via the parent seat of the nested compositor completed the close. One NVDA run missed Open while startup work was still pending. The editor now keeps Home commands disabled until that work finishes. The driver waits for the recovery list before using Open and for the previous dialog action to finish before sending another drop.

The first Ubuntu XWayland screen-reader pass moved on before the brightness value and Apply were recorded. Waiting for each announcement uncovered a second issue on both XWayland systems. Orca wrote its diagnostic file in blocks, so a driver waiting for a particular line could stall until the next control received focus. A private virtual terminal now captures the unchanged output line by line. Each required announcement has a timeout. Both XWayland retests passed all nine required announcements with the original reader and editor binaries.

The exported records omit personal paths, clipboard contents, the full speech logs and image text.

## Physical checks still needed

Use the [Windows check kit](Windows-checks.md) for the disconnected machine and physical desktop cases. Record the exact OS, device, result and any reproducible problem. A restricted test environment can verify parts of a case without completing the full acceptance test.

1. On a freshly provisioned, offline Windows 11 x64 system without a developer runtime, test both the setup and ZIP. Open a local image with the native dialog, drop two files from Explorer, paste an image, apply edits, save a project and export all four outputs. Verify the optional Open with entry, rollback and removal on that test account.
2. Use a disposable Windows clipboard. Copy a transparent image with a crop and a selected mark into a second PNG-capable program. Check dimensions, alpha and absence of handles. Paste an external image twice, then paste English and Arabic text into the text tool. Exercise an installed input method, including canceling composition and committing mixed text.
3. On Windows with file symlink creation enabled, run the storage suite again. Test file, directory and hard-link aliases. A locked destination must offer recovery without deleting the previous file. The automated lock tests create sharing violations directly. No antivirus configuration was changed.
4. With displays at 100%, 150% and 200%, move a zoomed document between displays during an active edit. Disconnect the external display with a modal open. Check access to every action, Cancel, Apply, Undo, text size, stroke width, original comparison and the exported pixels. Repeat on a hardware-accelerated Linux desktop with fractional compositor scaling. The virtual GNOME outputs exercised software rendering.
5. Have a person complete a keyboard-only import, edit, object selection and export using NVDA and Orca. Repeat Windows Open and Export with NVDA in both graphics modes and check that the system dialogs become usable promptly. Also repeat with direct file paths. Include enlarged text, contrast, RTL and a small display. Confirm focus order, changed values, errors and the save confirmation by listening.
6. Repeat the performance procedure on dedicated 8 GiB and 4 GiB reference systems with SSDs, 60 Hz displays and the actual GPU drivers. Review any remaining misses before public distribution.
