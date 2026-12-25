# Image Editor 1.0.0

**[Version 1.0.0 on GitHub](https://github.com/OsamaRadwan/image-editor/releases/tag/v1.0.0) · Windows 11 and Linux x64**

All packages include the .NET runtime and fonts. Editing works offline. The [acceptance results](Validation.md) and [measurements](Performance.md) describe the remaining hardware, accessibility and performance checks.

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
| Windows 11 x64 | [ImageEditor-Setup.exe](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/ImageEditor-Setup.exe) | Close the editor and run the setup as your normal user. The default folder is `%LOCALAPPDATA%\Programs\Image Editor`. Select the shortcuts and optional **Open with** entry for project files. |
| Linux x64, single file | [ImageEditor-1.0.0-x86_64.AppImage](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/ImageEditor-1.0.0-x86_64.AppImage) | [Run the AppImage](#run-the-appimage) without installing it or using administrator privileges. |
| Ubuntu 24.04 LTS or Debian 13, x64 | [image-editor_1.0.0_amd64.deb](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/image-editor_1.0.0_amd64.deb) | [Install with APT](#install-the-linux-deb) to add Image Editor to Applications for all users. |
| Fedora 44 or AlmaLinux 9, x64 | [image-editor-1.0.0-1.x86_64.rpm](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/image-editor-1.0.0-1.x86_64.rpm) | [Install with DNF](#install-the-linux-rpm) to add Image Editor to Applications for all users. |
| Linux x64, portable | [Linux archive](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/ImageEditor-1.0.0-linux-x64.tar.gz) | Extract the archive and run `./ImageEditor` in the extracted directory. For the optional menu and project file association run `./install-launcher.sh` there. Keep the extracted folder in place. |

All downloads include .NET 10.0.16. **The Windows installer is unsigned.** Save [SHA256SUMS.txt](https://raw.githubusercontent.com/OsamaRadwan/image-editor/main/docs/SHA256SUMS.txt) in the same folder as your download. Compare the SHA-256 hash with the matching entry. The hash lets you detect changes to the file. It cannot authenticate the publisher.

### Windows setup

If the installer reports a long destination path, choose a shorter folder or keep the default. You can also [build the portable Windows ZIP from source](../README.md#build-from-source).

On Windows use PowerShell in the download directory.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\ImageEditor-Setup.exe
```

### Run the AppImage

Download the AppImage and [checksum list](SHA256SUMS.txt) on a Linux desktop with an Intel or AMD 64-bit processor. The AppImage is unsigned. Open a terminal in the download folder and check the file. Continue only if the result is `OK`.

```sh
grep -F '  ImageEditor-1.0.0-x86_64.AppImage' SHA256SUMS.txt | sha256sum -c -
```

Grant permission to run the file once. Launch it as your normal user.

```sh
chmod +x ImageEditor-1.0.0-x86_64.AppImage
./ImageEditor-1.0.0-x86_64.AppImage
```

You can move the file to a folder such as `~/Applications`. To open an image or project, add its path in quotes after the command. Use `--software` if graphics initialization fails. The AppImage uses the same drafts and settings as the other Linux packages. It leaves your menu and default apps unchanged.

Normal launch uses FUSE. If your system cannot mount the file, use the [extract-and-run option](https://docs.appimage.org/user-guide/troubleshooting/fuse.html#extract-and-run-type-2-appimages).

```sh
./ImageEditor-1.0.0-x86_64.AppImage --appimage-extract-and-run
```

This option can leave about 119 MiB in a temporary folder. Both launch methods need [Linux desktop components](#linux-desktop-components), including X11 or XWayland. See the [AppImage test results](Results/AppImage.json) for the tested environments.

### Install the Linux .deb

On Ubuntu 24.04 LTS or Debian 13 with an Intel or AMD 64-bit processor, download the `.deb` and checksum list. In the download folder, check the file and wait for `OK` before installing.

```sh
grep '  image-editor_1.0.0_amd64.deb$' SHA256SUMS.txt | sha256sum -c -
```

```sh
sudo apt install ./image-editor_1.0.0_amd64.deb
```

APT can download missing system libraries. After installation, open **Image Editor** from Applications or run `image-editor` as your normal user. To open a file, use `image-editor "my photo.jpg"`. Editing works offline. The package adds an application shortcut and registers `.imedproj` projects. It leaves your default app preferences in place.

If you added the portable launcher's menu entry, run `./install-launcher.sh --remove` from the old extracted folder to avoid duplicate shortcuts. The `.deb` handles registration automatically. For a Wayland desktop, enable XWayland.

### Install the Linux RPM

On Fedora 44 or AlmaLinux 9 with a 64-bit Intel or AMD processor, download the RPM and the checksum list. This is an unsigned local package. In the download folder, check the file against the published checksum. Continue if the result is `OK`.

```sh
grep -F '  image-editor-1.0.0-1.x86_64.rpm' SHA256SUMS.txt | sha256sum -c -
```

Install it using DNF.

```sh
sudo dnf install ./image-editor-1.0.0-1.x86_64.rpm
```

DNF can download missing system libraries. Start **Image Editor** from Applications or run `image-editor` as your normal user. The installer registers `.imedproj` files. To open a project from the terminal, run `image-editor "my project.imedproj"`. Editing works offline. Use X11 or enable XWayland for Wayland sessions.

If you previously registered the portable archive, run `./install-launcher.sh --remove` in its old folder to avoid a second shortcut. The [RPM test results](Results/RpmPackage.json) list the distributions and sessions checked.

### Run the portable Linux archive

Use a fresh directory for each version. These commands assume the archive and checksum file are in the current directory.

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

For the portable archive, keep `ImageEditor` and `ImageEditor.bin` together. Start the app with `./ImageEditor` or the registered desktop shortcut. Both the `.deb` and `.rpm` provide the `image-editor` command. The launcher sets a memory threshold for large allocations before the runtime starts. It leaves an existing threshold alone. This setting applies to the launched process and its children. It makes no permanent system changes. The launcher uses `/bin/sh` and `readlink` from the standard desktop installation.

APT and DNF handle system dependencies for their respective installers. The following package names are for Ubuntu and Debian. Check the relevant components if startup, dialogs or input fail.

| Component | Packages |
| --- | --- |
| System and runtime | `libc6`, `libgcc-s1`, `libstdc++6`, `libssl3t64`, `zlib1g` and `libicu74` on Ubuntu or `libicu76` on Debian |
| Display | `libx11-6`, `libx11-xcb1`, `libxcb1`, `libxext6`, `libxrandr2`, `libxi6`, `libxrender1`, `libxfixes3`, `libxcursor1`, `libice6`, `libsm6`, `libxkbcommon0` and `xwayland` on Wayland |
| Graphics and text | `libgl1`, `libegl1`, suitable drivers, `libfontconfig1`, `libfreetype6`, `fonts-dejavu-core` and normal GNOME desktop fonts |
| Desktop services | `dbus-daemon`, a session bus, `libgtk-3-0t64` or a desktop file picker, `ibus` for composition, and `at-spi2-core` for accessibility |
| Optional integration | `desktop-file-utils` and `shared-mime-info` for the launcher and file type |

If graphics initialization fails, start `ImageEditor.exe --software` on Windows or `image-editor --software` for the Linux installers. For the portable Linux archive, use `./ImageEditor --software`. A Linux session explicitly configured for Mesa software rendering can select the CPU path automatically. On XWayland, the compositor can scale the application buffer again. The 100% command reports application pixels.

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

The [acceptance report](Validation.md#physical-checks-still-needed) identifies the remaining checks, including clean offline Windows, cross-application clipboard ownership, live input methods and physical monitors. A [Windows package check](Testing.md#recheck-an-installed-copy-without-a-developer-sdk) tests the Windows setup and portable ZIP on a separate machine using the PowerShell included with Windows.

## Protect your work

Wait for **Recovery saved** before relying on the latest applied edit. An unfinished tool, pointer gesture and undo history are session-only. Keep separate backups of important projects. The app protects the original, checks file identities and detects conflicting changes. A new name is safest on remote or removable storage. Inspect any destination marked **Outcome unknown** before trying again.

Both Windows packages use `%LOCALAPPDATA%\ImageEditor`. Linux uses `image-editor` under the XDG data, configuration, state and cache directories. The [project format guide](Project-format.md) details the folders, limits, recovery and compatibility rules.

## Update, roll back or uninstall

For the AppImage, save your work and close the editor. To update, download and verify the new file and make it executable. Keep the old file until you have checked the new version. To remove it, delete the AppImage. Projects, exports, preferences and drafts remain in place.

For the other packages, follow these steps.

1. Save your project, close the app and keep the prior package. Back up important projects and recovery data before changing versions.
2. Run the newer Windows setup, install the new local `.deb` with APT or `.rpm` with DNF, or extract a fresh portable folder. For the portable Linux archive, use `./install-launcher.sh --remove` in the old directory before registering the new one.
3. If necessary, reinstall the previous package in a clean program folder. Older readers can reject projects written by a newer version. Keep copies in a format the older version can read.
4. Use `sudo apt remove image-editor` for the Debian package or `sudo dnf remove image-editor` for the RPM. Remove the installed Windows version through **Installed apps**. For portable versions, move your own work out of the extracted folder before removing it. Program removal leaves private drafts and settings. Delete individual drafts from Home only when you no longer need them.

Updates are manual. There is no background updater, account, telemetry service, cloud upload or network font request. A runtime update requires a serviced app package. The shipped `build.json` identifies versions and hashes. The `Notices` folder contains third-party licenses including the Noto font license.

![Arabic interface with enlarged text](Arabic.png)
