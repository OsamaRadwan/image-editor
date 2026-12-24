# Image Editor 1.0.0 Windows checks

This kit tests the Windows setup and portable ZIP on a disposable Windows 11 x64 account. It contains the expected download hashes, three PowerShell scripts and five synthetic samples. It includes no photos, credentials or installer. Use a trusted copy of the kit. The Windows downloads are unsigned.

## Check both downloads offline

1. Start with a freshly provisioned Windows 11 x64 test PC, disconnected and without a developer SDK. Extract this kit to a writable folder. Open WindowsChecks.
2. Copy ImageEditor-Setup.exe and ImageEditor-1.0.0-win-x64.zip into Downloads next to the supplied SHA256SUMS.txt. Leave the ZIP compressed. Keep the checksum file supplied with the kit.
3. In WindowsChecks, open a terminal using Windows PowerShell. Run the following command as a standard user.

~~~powershell
powershell.exe -NoProfile -NonInteractive -File .\Windows\distribution.ps1 -Distribution .\Downloads -ReportDirectory .\Report01 -RequireOffline -DesktopWorkflows
~~~

The command checks both hashes, extracts the installer without registering it, unpacks the ZIP and runs both copies in normal graphics and software mode. Each run checks the 236 application files against the manifest, opens a sample, edits bilingual text, checks zoom and recovery, saves a project and exports all four output types. It uses an isolated desktop. It leaves the network configuration and clipboard alone.

The extra desktop tests open the synthetic PNG through a system dialog, rotate it and verify all 23,040 pixels in the export. They also use the direct path setting to open the picture, type English and Arabic text and verify that the saved project contains exactly the same text. These tests run on both packages and in both graphics modes. They use an automated character message. A live input method still needs the hands-on check below.

For a deeply nested report folder the kit uses a shorter working folder under the current account’s local application data. It prints that folder’s location and leaves the generated samples there. The individual test logs and overall result still appear in the requested report folder. If the report path itself is too long, choose a shorter directory.

Look for four package PASS lines, eight desktop PASS lines with matching manifest hashes and a final PASS in Report01\downloads.log. The setup and portable subfolders contain individual reports. Use a new report name for each attempt. Preserve failed checks. An active network adapter or SDK detected in the common locations stops the offline check. A pass cannot prove that the machine was freshly provisioned.

## Finish the desktop checks

Use only the disposable account and synthetic samples. Copy the Fixtures folder to a new work folder so the original samples remain available. The clipboard steps replace anything on the test clipboard. Save all projects and exports outside the program folders. Record a separate result for each case. An unavailable device or condition leaves that case open.

| Cases | Actions and expected results |
| --- | --- |
| AT-27, AT-31 | Run the actual setup as a standard user. Try Open with for a project if selected. Start both the installed and extracted portable versions separately. Open progressive.jpg, drop two files and cancel the choice. Apply a brightness change. Wait for Recovery saved. Keep the draft on close and reopen it. Save a new project. Export JPEG, PNG, lossy WebP and lossless WebP to new files. Reopen all four offline. Opening reject-animated.png must give an error and leave the existing work intact. Check upgrade, rollback and removal on the test account with the corresponding trusted packages. Projects must survive. |
| AT-03, AT-04 | Copy the pixels of rgb24.bmp from another program. Paste on Home, then paste again after an edit. Cancel the transition and verify the edit remains. Try text paste inside a text field. Open edges.png at 192 × 120. Add and select a small rectangle. Use Ctrl+Shift+C and keep the editor open. Paste into a PNG-capable program. Check 192 × 120 dimensions, transparent corners, soft edges, correct colors and no selection handles. Repeat after cropping and compare with a PNG export of the same crop. |
| AT-11 | With an installed input method in the text tool, begin composition, cancel, then commit a second phrase. Include English, Arabic, digits and two lines. Check the caret, alignment, line breaks and saved text after reopening. Compare the export. |
| AT-09, AT-25 | Open preview-v0.1.imedproj. Save a separate copy and export a reference PNG. Zoom in and start an adjustment. Move the window between displays at 100%, 150% and 200%. Check the same image point, text and mark sizes. Compare the original, then cancel the adjustment. Confirm the export matches the reference. Repeat with a stroke. Unplug the secondary monitor with a dialog open. Verify both windows are reachable and Apply, Cancel and Undo still work. |
| AT-21 | On a test account already allowed to create symbolic links, make a file symlink and a hard link to a disposable copy of edges.png. Open the source and try exporting an edit over each alias. Both attempts must protect the original. Check its hash against the untouched sample. Repeat through a directory alias. Record a skipped link type explicitly. |
| AT-26 | With NVDA and only the keyboard, open edges.png, adjust brightness, add and select a rectangle and export a PNG. Listen for names, values, errors and unsaved-work prompts. Time Open and Export from activation to a usable dialog. Repeat in software mode by starting ImageEditor.exe with --software. Repeat with large text, high contrast and right-to-left layout. Record any hidden dialog, missed speech or lost focus even if a retry succeeds. Repeat both modes with Ctrl+, and **Enter file paths directly** enabled. Listen for the field and Use path action. Enter a quoted path with spaces, cancel inside Export and verify the chosen dimensions remain. Save a project with a new name. Check that a missing extension is supplied and a mismatched one is refused. |

## Record each attempt

Copy this section for each run. Keep personal paths, clipboard contents, speech logs and unrelated desktop information out of shared reports.

- Date, Windows build and edition
- CPU, GPU, driver, memory, storage type, monitor refresh rates and scaling
- Clean machine and offline status, SDK check and account type
- Setup or portable, download hash, graphics mode and report directory
- Input method, screen reader and version when used
- Case number and result of pass, fail or untested
- Observed behavior, elapsed times, expected result and steps to reproduce

The samples were generated for Image Editor. The compatibility project contains an 800 × 600 synthetic source, English and Arabic text and a rectangle. The remaining samples contain generated colors, transparency or deliberate animation. Keep the original kit intact for repeat tests.
