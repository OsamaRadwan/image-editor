# Image Editor 1.0.0

**Local release candidate · Windows 11 and Linux x64 · 20 December 2026**

This build includes the editor, private runtime, fonts, setup and portable packages. It is available for local use. Read the [acceptance results](Validation.md) and [measurements](Performance.md) before distributing it. Pan and zoom timing and physical-device qualification remain open.

## Highlights

- Work offline on one still image at a time. Reopen private recovery drafts from Home, even when the original has moved.
- Paste a copied image with **Ctrl+V** on Home or on the canvas. Windows preserves colors in opaque bitmaps with an unused channel. The editor can also read a transparent 32-bit DIBV5 with standard color masks. For reliable interchange between apps, choose PNG when offered.
- Fit an image, pan, zoom, inspect actual pixels or compare the edited image with its upright original. Compare preserves the previous viewport.
- Crop freely or with an aspect ratio, rotate in 90° steps, flip and resize exports without enlarging the original crop.
- Adjust brightness, contrast, saturation, warmth and tint. Apply Monochrome, Sepia, Warm, Cool or Soft with adjustable strength.
- Add multiline English and Arabic text, strokes, arrows, rectangles and ellipses. Move, resize, rotate, style, reorder or delete them from the canvas or object list.
- Use English or Arabic menus, light, dark, system or high-contrast appearance, and up to 200% interface text. The workspace adapts to narrow windows.
- Type or paste a full path for opening, saving and exporting. The new keyboard option works on both operating systems. Standard desktop dialogs remain the default.
- Save editable `.imedproj` documents and transfer them between the Windows and Linux builds. Save Project and Export Image remain separate actions.

![Editing bilingual text and drawing objects](Editing.png)

## Choose a package

| System | File | Installation |
| --- | --- | --- |
| Windows 11 x64 | [ImageEditor-Setup.exe](../dist/ImageEditor-Setup.exe) | Close the editor and run the setup as your normal user. The default folder is `%LOCALAPPDATA%\Programs\Image Editor`. Select the shortcuts and optional **Open with** entry for project files. |
| Windows 11 x64 | [Portable ZIP](../dist/ImageEditor-1.0.0-win-x64.zip) | Extract the entire `ImageEditor` directory to a user-writable folder and open `ImageEditor.exe`. |
| Ubuntu 24.04 LTS or Debian 13 GNOME x64 | [Linux archive](../dist/ImageEditor-1.0.0-linux-x64.tar.gz) | Extract the archive and run `./ImageEditor` in the extracted directory. For the optional menu and project file association run `./install-launcher.sh` there. Keep the extracted folder in place. |

All three packages include .NET 10.0.16. Windows builds are unsigned. There was no configured signing identity for this build. Compare the file with [SHA256SUMS.txt](../dist/SHA256SUMS.txt) obtained from a trusted copy of this release. Checksums detect changes to files. They do not authenticate the publisher.

The Windows installer checks the length of the selected folder before writing any app files. If a deeply nested folder is too long, go back and choose a shorter path or keep the suggested location. When extracting the ZIP, choose a short path as well.

On Windows use PowerShell in the download directory.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\ImageEditor-Setup.exe
Get-FileHash -Algorithm SHA256 -LiteralPath .\ImageEditor-1.0.0-win-x64.zip
```

On Linux use a fresh directory for each version. These commands assume the archive and checksum file are in the current directory.

```sh
grep '  ImageEditor-1.0.0-linux-x64.tar.gz$' SHA256SUMS.txt | sha256sum -c -
mkdir -p "$HOME/Applications/ImageEditor-1.0.0"
tar -xzf ImageEditor-1.0.0-linux-x64.tar.gz -C "$HOME/Applications/ImageEditor-1.0.0"
cd "$HOME/Applications/ImageEditor-1.0.0/ImageEditor"
./ImageEditor
```

The optional launcher does not set a default application. Spaces and Unicode names work. Choose an installation path without control characters, double quotes, backslashes, dollar signs or backticks for launcher integration.

## Linux desktop components

Use a GNOME X11 session or a Wayland session with **XWayland enabled**. The editor uses the X11 backend in both cases. It needs a working display, session D-Bus, font configuration and a system picker. GTK 3 served the native file dialogs in the test guests. A portal can supply a picker in other setups.

Keep `ImageEditor` and `ImageEditor.bin` together. Start the app with `./ImageEditor` or the registered desktop shortcut. The launcher sets a memory threshold for large allocations before the runtime starts. It leaves an existing threshold alone. This setting applies to the launched process and its children. It makes no permanent system changes. The launcher uses `/bin/sh` and `readlink` from the standard desktop installation.

An existing GNOME installation usually provides these packages. Check the relevant components if startup, dialogs or input fail.

| Component | Packages |
| --- | --- |
| System and runtime | `libc6`, `libgcc-s1`, `libstdc++6`, `libssl3t64`, `zlib1g` and `libicu74` on Ubuntu or `libicu76` on Debian |
| Display | `libx11-6`, `libx11-xcb1`, `libxcb1`, `libxext6`, `libxrandr2`, `libxi6`, `libxrender1`, `libxfixes3`, `libxcursor1`, `libice6`, `libsm6`, `libxkbcommon0` and `xwayland` on Wayland |
| Graphics and text | `libgl1`, `libegl1`, suitable drivers, `libfontconfig1`, `libfreetype6`, `fonts-dejavu-core` and normal GNOME desktop fonts |
| Desktop services | `dbus-daemon`, a session bus, `libgtk-3-0t64` or a desktop file picker, `ibus` for composition, and `at-spi2-core` for accessibility |
| Optional integration | `desktop-file-utils` and `shared-mime-info` for the launcher and file type |

If graphics initialization fails, start `ImageEditor.exe --software` on Windows or `./ImageEditor --software` on Linux. A Linux session explicitly configured for Mesa software rendering can select the CPU path automatically. On XWayland, the compositor can scale the application buffer again. The 100% command reports application pixels.

## Enter a path without the system dialog

Press **Ctrl+,** or choose **View → Display settings**. Turn on **Enter file paths directly** and choose **Apply**. The preference is stored on this device.

![The direct file path setting below Language](Preferences.png)

Open, Save As and Export now focus a **File path** field. Paste the full local path or type it, then press **Enter** or choose **Use path**. For example, use `C:\Pictures\Family photo.png` on Windows or `/home/alex/Pictures/Family photo.png` on Linux. Surrounding double quotes are optional. Windows direct entry accepts drive paths. Choose **Browse…** for the system picker when available.

For a new output the editor suggests a filename. Omitting the extension adds the selected type. A mismatched extension keeps the field open. Canceling the path step returns to the export settings. Overwrite confirmation and protection of the imported original still apply.

## Formats and privacy

| Action | Supported scope |
| --- | --- |
| Open | Ordinary still JPEG, including progressive and EXIF orientation, 8-bit PNG including indexed color and alpha, still WebP, supported BMP variants and `.imedproj` |
| Export | PNG with alpha, JPEG with a chosen matte and quality, or explicitly lossy or lossless WebP |
| Copy | The committed flattened composition at native crop size, or a smaller size only after confirmation |
| Save project | The original encoded source, including any original metadata and pixels outside the crop, plus editable objects and settings |

Share a flattened export to omit the hidden source and editable content. Standard exports use sRGB pixels and omit the original camera and location metadata. Version 1 targets still images. It rejects unsupported animation, multi-frame and high-precision input. It has no HEIC, AVIF, TIFF, RAW, SVG, PDF, PSD, GIF or animation editing contract. Unsupported font coverage and incompatible project versions are reported before committing the edit.

The encoded source limit is 256 MiB, with at most 200 million pixels and a maximum side of 32,768 pixels. A separate memory check can offer a smaller export or reject an operation. Full-size WebP can need substantially more memory than JPEG. Clipboard persistence after exit depends on the desktop.

## Known test limitations

The editor met 98 of the 110 [performance targets](Performance.md) across 11 configurations. In all 11, fewer than 95% of pan and zoom frames arrived within 16.7 ms. On Ubuntu XWayland with 4 GiB of memory, the interactive preview took 134 ms at the 95th percentile, above the 100 ms target. The Linux tests used virtual displays and memory-backed storage. Measurements on physical 4 GiB and 8 GiB reference machines remain open.

Remote desktop preview times varied. The main Debian VNC run met both preview targets. In two [follow-up tests](Performance.md#linux-preview-timing), the small preview took 194 ms and 93 ms at the 95th percentile. The larger preview took 412 ms and 251 ms. The tests measured the editor inside the remote desktop. A network connection may add further delay.

The final two Ubuntu diagnostics recorded slower JPEG export under heavier host load. The 95th percentile reached 5.23 seconds with 8 GiB and 3.67 seconds with 4 GiB. Both exceeded the 3-second target. These additional runs appear separately from the 11 full measurements.

With NVDA on an isolated Windows desktop, the native Open dialog sometimes stayed hidden. In another run the test could not confirm the filename in the Export dialog and stopped before submitting it. The [screen reader results](Validation.md#screen-reader-results) separate these tests from the direct input tests. If the dialog is slow or difficult to navigate, enable [direct path entry](#enter-a-path-without-the-system-dialog) to open, save and export. You can also open a file from the file manager or drop it onto the editor. A person still needs to check the spoken workflow on an ordinary Windows desktop.

The [acceptance report](Validation.md#physical-checks-still-needed) identifies the remaining checks, including clean offline Windows, cross-application clipboard ownership, live input methods and physical monitors. A [Windows package check](Testing.md#recheck-an-installed-copy-without-a-developer-sdk) tests both downloads on a separate machine using the PowerShell included with Windows.

## Protect your work

Wait for **Recovery saved** before relying on the latest applied edit. An unfinished tool, pointer gesture and undo history are session-only. Keep separate backups of important projects. The app protects the original, checks file identities and detects conflicting changes. A new name is safest on remote or removable storage. Inspect any destination marked **Outcome unknown** before trying again.

Both Windows packages use `%LOCALAPPDATA%\ImageEditor`. Linux uses `image-editor` under the XDG data, configuration, state and cache directories. The [project format guide](Project-format.md) details the folders, limits, recovery and compatibility rules.

## Update, roll back or uninstall

1. Save your project, close the app and keep the prior package. Back up important projects and recovery data before changing versions.
2. Run the newer Windows setup, or extract a complete fresh portable folder. On Linux, use `./install-launcher.sh --remove` in the old directory before registering the new one.
3. If necessary, reinstall the previous package in a clean program folder. Older readers can reject projects written by a newer version. Keep copies in a format the older version can read.
4. Remove the installed Windows version through **Installed apps**. For portable versions, move your own work out of the extracted folder before removing it. Program removal leaves private drafts and settings. Delete individual drafts from Home only when you no longer need them.

Updates are manual. There is no background updater, account, telemetry service, cloud upload or network font request. A runtime update requires a serviced app package. The shipped `build.json` identifies versions and hashes. The `Notices` folder contains third-party licenses including the Noto font license.

![Arabic interface with enlarged text](Arabic.png)
