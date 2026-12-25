"""Build one portable x86_64 AppImage from the verified Linux release."""
import argparse
import hashlib
import os
from pathlib import Path
import platform
import shutil
import subprocess
import tempfile
import urllib.request

from linux_payload import (APP_ID, HERE, ROOT, STAMP, desktop_file, project_version,
                           require, source, write_new_or_equal)

TOOL = "appimagetool-x86_64.AppImage"
RUNTIME = "runtime-x86_64"
# The upstream continuous release can change. Always verify before executing
# the tool or including its runtime, even for offline builds.
INPUTS = {
    TOOL: ("appimagetool/releases/download/1.9.1", 15092216,
           "ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0"),
    RUNTIME: ("type2-runtime/releases/download/continuous", 944632,
              "617aa77314d57c8b8e4fae9c3f0b35af7b30d5529cb69e98f64f92510ed98a46"),
}


def prepare_tools(work, tools):
    for name, (url, size, digest) in INPUTS.items():
        if tools:
            data = (tools / name).read_bytes()
        else:
            with urllib.request.urlopen(f"https://github.com/AppImage/{url}/{name}", timeout=120) as response:
                data = response.read(size + 1)
        require(len(data) == size and hashlib.sha256(data).hexdigest() == digest,
                f"{name} changed. Supply the pinned release tools with --tools DIR.")
        path = work / name
        path.write_bytes(data)
        path.chmod(0o755)


def appdir(root, files, version):
    """Use the same shell launcher, binaries, system icon and translations as the other packages."""
    def put(name, data, mode=0o644):
        path = root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
        path.chmod(mode)

    for path, content in files.items():
        executable = path in ("ImageEditor", "ImageEditor.bin", "install-launcher.sh")
        put("usr/lib/image-editor/" + path, content, 0o755 if executable else 0o644)

    # Never launch an installed DEB or RPM when the AppImage is integrated.
    desktop = desktop_file("image-editor.desktop").decode()
    desktop = desktop.replace("Exec=/usr/bin/image-editor %F", "Exec=image-editor %F")
    desktop = desktop.replace("TryExec=/usr/bin/image-editor\n", "")
    require("/usr/bin/" not in desktop and "Exec=image-editor %F\n" in desktop, "Unexpected launcher")
    desktop += f"X-AppImage-Version={version}\n"
    put(f"usr/share/applications/{APP_ID}.desktop", desktop.encode())
    put(f"usr/share/icons/hicolor/256x256/apps/{APP_ID}.png", files["ImageEditor.png"])
    put(f"usr/share/mime/packages/{APP_ID}.xml", desktop_file("image-editor.xml"))
    put("usr/share/doc/image-editor/runtime-LICENSE.txt", (HERE / "appimage/runtime-LICENSE.txt").read_bytes())
    (root / "usr/bin").mkdir()
    (root / "usr/bin/image-editor").symlink_to("../lib/image-editor/ImageEditor")
    (root / "AppRun").symlink_to("usr/bin/image-editor")
    (root / f"{APP_ID}.desktop").symlink_to(f"usr/share/applications/{APP_ID}.desktop")
    (root / f"{APP_ID}.png").symlink_to(f"usr/share/icons/hicolor/256x256/apps/{APP_ID}.png")
    for path in [root, *root.rglob("*")]:
        if not path.is_symlink() and path.is_dir():
            path.chmod(0o755)
        os.utime(path, (STAMP, STAMP), follow_symlinks=False)


def build(dist, version, tools):
    require(platform.system() == "Linux" and platform.machine() == "x86_64", "Run on x86_64 Linux")
    for command in ("file", "desktop-file-validate"):
        require(shutil.which(command, path="/usr/bin:/bin"), f"Missing {command}. Install file and desktop-file-utils.")
    name = f"ImageEditor-{version}-x86_64.AppImage"
    with tempfile.TemporaryDirectory(prefix="image-editor-") as temp:
        work = Path(temp).resolve()
        root = work / "ImageEditor.AppDir"
        appdir(root, source(dist, version), version)
        prepare_tools(work, tools)
        # Use an explicit runtime file so appimagetool never fetches a different build.
        env = dict(PATH="/usr/bin:/bin", HOME=str(work), TMPDIR=str(work), ARCH="x86_64",
                   LC_ALL="C.UTF-8", TZ="UTC", SOURCE_DATE_EPOCH=str(STAMP))
        subprocess.run([str(work / TOOL), "--appimage-extract-and-run", "--runtime-file", str(work / RUNTIME),
                        "--comp", "zstd", "--mksquashfs-opt=-processors", "--mksquashfs-opt=2",
                        "--mksquashfs-opt=-no-xattrs", str(root), str(work / name)],
                       cwd=work, env=env, check=True)
        data = (work / name).read_bytes()
        offset = INPUTS[RUNTIME][1]
        require(data[:4] == b"\x7fELF" and data[8:11] == b"AI\x02" and data[offset:offset + 4] == b"hsqs"
                and len(data) <= 100 * 1024 * 1024, "Unexpected AppImage format or size")
        return name, data


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distribution", type=Path, default=ROOT / "dist")
    parser.add_argument("--output", type=Path, help="Defaults to the appimage subfolder of --distribution")
    parser.add_argument("--tools", type=Path, help="Read the two pinned upstream binaries locally for an offline build")
    args = parser.parse_args()
    name, data = build(args.distribution, project_version(), args.tools)
    dest = args.output or args.distribution / "appimage"
    dest.mkdir(parents=True, exist_ok=True)
    line = f"{hashlib.sha256(data).hexdigest()}  {name}\n"
    file = dest / name
    write_new_or_equal(file, data)
    file.chmod(0o755)
    write_new_or_equal(dest / "SHA256SUMS.txt", line.encode("ascii"))
    print(file, len(data), "bytes")
    print(line.strip())


if __name__ == "__main__":
    main()
