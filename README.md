# Image Editor 1.0.0

A local, reversible still-image editor for Windows 11 x64 and Linux x64. Open a photo, crop or adjust it, add editable text and drawings, then save a portable project or export a finished image. The app includes English and Arabic interfaces and the fonts it needs for annotations. Editing works offline.

## Download version 1.0.0

| Platform | Download | Getting started |
| --- | --- | --- |
| Windows 11 x64 | [Windows setup](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/ImageEditor-Setup.exe) · 40.52 MiB | Run `ImageEditor-Setup.exe` as your normal user. The installer is unsigned. |
| Linux x64, single file | [Download AppImage](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/ImageEditor-1.0.0-x86_64.AppImage) · 46.68 MiB | [Make it executable and run it](docs/Release-notes.md#run-the-appimage) as your normal user. No installation needed. |
| Ubuntu 24.04 LTS or Debian 13, x64 | [Linux installer (.deb)](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/image-editor_1.0.0_amd64.deb) · 49.93 MiB | In the download folder, run `sudo apt install ./image-editor_1.0.0_amd64.deb`. Open **Image Editor** from Applications. |
| Fedora 44 or AlmaLinux 9, x64 | [Linux installer (.rpm)](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/image-editor-1.0.0-1.x86_64.rpm) · 36.83 MiB | In the download folder, run `sudo dnf install ./image-editor-1.0.0-1.x86_64.rpm`. Open **Image Editor** from Applications. |
| Linux x64 | [Portable Linux archive](https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/ImageEditor-1.0.0-linux-x64.tar.gz) · 49.91 MiB | Extract the archive, open the `ImageEditor` folder and run `./ImageEditor`. |

All downloads include the runtime and fonts. Linux requires X11 or XWayland. APT or DNF may need internet access for missing system libraries. The AppImage and RPM are unsigned. See the [GitHub release](https://github.com/OsamaRadwan/image-editor/releases/tag/v1.0.0), [SHA-256 checksums](docs/SHA256SUMS.txt) and [installation instructions](docs/Release-notes.md#choose-a-package).

To start the AppImage in your download folder, run the following commands.

```sh
chmod +x ImageEditor-1.0.0-x86_64.AppImage
./ImageEditor-1.0.0-x86_64.AppImage
```

If FUSE is unavailable, run `./ImageEditor-1.0.0-x86_64.AppImage --appimage-extract-and-run`.

**Known limitations.** Pan and zoom missed the frame timing target. If a Windows file dialog stalls with NVDA, press **Ctrl+,** and enable **Enter file paths directly**. The [acceptance report](docs/Validation.md) records 23 passed cases and 9 partial cases. The [performance report](docs/Performance.md) covers 11 configurations.

Developers can [build a portable Windows ZIP](#build-from-source) and [prepare the Windows test kit](docs/Testing.md#recheck-an-installed-copy-without-a-developer-sdk).

![Home screen and recovery drafts](docs/Home.png)

## Everyday use

1. Open a still JPEG, PNG, WebP or BMP. Drag local files onto the window or press **Ctrl+O**. With multiple files, choose one or cancel. **Ctrl+V** on Home or the canvas starts an image from the clipboard.
2. Use **Crop**, **Adjust**, **Filters**, or **Text**. **Apply** commits the entire tool session. **Cancel** returns to its opening state. You can rotate, flip, pan, zoom, or compare with the original.
3. Draw a stroke or place a rectangle, ellipse, or arrow. Use **Select** or **Objects** to adjust position, size, rotation, color, opacity, or stacking. Text stays editable. Use **Ctrl+Z** for Undo and **Ctrl+Y** for Redo.
4. **Ctrl+S** saves an editable `.imedproj`, including the complete original. **Ctrl+Shift+S** saves a separate project. **Ctrl+Shift+E** exports a flattened PNG, JPEG or WebP. **Ctrl+Shift+C** copies the committed image at the crop's native dimensions when it fits. The clipboard may require the app to remain open.
5. **Ctrl+W** closes the document. Use **Keep recovery draft** to return to it later. Wait for **Recovery saved** before relying on the latest committed revision. Exporting never marks an edited project as saved.

Press **Ctrl+,** or choose **View → Display settings** to change the interface language, text size up to 200%, theme, or high contrast. Enable **Enter file paths directly** to type or paste a full local path for Open, Save As or Export. **Browse…** still opens the system dialog when available. Help lists shortcuts. **Ctrl+0** fits the image, **Ctrl+1** uses one image pixel per application-buffer pixel, and **Space+drag** pans. On a scaled Linux desktop the compositor may scale the buffer again.

## Build from source

Use PowerShell 7.2+, Python 3.11+ and the exact .NET SDK in [global.json](global.json). Windows setup creation requires Windows and the Inno Setup 6.7.3 compiler. The runtime is bundled in the published application. Only a build machine needs those tools.

```powershell
./build.ps1 -Test
./build.ps1 -Offline -Test -Package
# Windows setup, ZIP, Linux archive, portable Windows folder and checksums
./build.ps1 -Offline -Test -Setup -Compiler 'C:\Path\To\ISCC.exe'
```

The first build uses locked dependency resolution. The self-contained apps use ReadyToRun precompilation to reduce startup work. An offline build requires the exact packages, both runtime packs and the host's Crossgen2 compiler pack in the local NuGet cache. The script uses a private SDK under `%LOCALAPPDATA%\ImageEditor.Build` when already present, or the SDK on PATH. `ImageEditorArtifacts` can redirect intermediate files. Reuse an unmodified output for the same version or set `-OutputDirectory` to a fresh folder for a separate candidate. Run the setup build again when updating an output that includes the installer.

To create the `.deb` from the verified Linux archive in `dist`, run `python packaging/deb.py` followed by `python tests/Linux/verify_deb.py`. The installer and its separate checksum file appear under `dist/debian`. See [Debian package checks](docs/Testing.md#debian-package-checks) for the install and removal tests.

To build the RPM on an x86_64 Linux host with RPM tools, run `python3.11 packaging/build_rpm.py` and `python3.11 tests/Linux/verify_rpm.py`. The installer and its checksum are in `dist/rpm`. See [RPM package checks](docs/Testing.md#rpm-package-checks) for prerequisites and testing.

To build the AppImage on x86_64 Linux, run `python3 -B packaging/build_appimage.py` and `python3 -B tests/Linux/verify_appimage.py`. The executable and checksum are in `dist/appimage`. See [AppImage checks](docs/Testing.md#appimage-checks) for tools, offline builds and desktop tests.

[Testing instructions](docs/Testing.md) cover the integration suites, independent image verification, two Linux guests, isolated Windows tests, and release checks. [Project format](docs/Project-format.md) covers limits, migrations, retained data and publication guarantees.

## Source map

| Location | Purpose |
| --- | --- |
| [Editor.Engine](src/Editor.Engine) | Geometry, recipes, history, color transforms, codecs, memory admission, storage and publication |
| [Editor.Desktop](src/Editor.Desktop) | Avalonia windows, controls, gestures, file services, typography and localization |
| [Tests](tests) | Synthetic fixtures, renderer checks, failure injection, UI workflows, integration and timing |
| [Packaging](packaging) | Windows setup, Debian and RPM installers, Linux launcher, archives, redistributable notices and end-user instructions |
| [Original specification](docs/Specification.md) | Unmodified requirements, acceptance criteria and proposed performance targets |
