"""Verify a type 2 AppImage with unsquashfs, without executing the download."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import stat
import subprocess
import tarfile
import tempfile
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[2]
APP_ID = "io.github.OsamaRadwan.ImageEditor"
APP = "usr/lib/image-editor/"
OFFSET = 944632
RUNTIME = "617aa77314d57c8b8e4fae9c3f0b35af7b30d5529cb69e98f64f92510ed98a46"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def digest(file, release):
    with file.open("rb") as stream:
        value = hashlib.file_digest(stream, "sha256").hexdigest()
    for folder in [file.parent, ROOT / "docs"] if release else [file.parent]:
        sums = (folder / "SHA256SUMS.txt").read_text("utf-8").splitlines()
        require([s for s in sums if s.endswith("  " + file.name)] == [value + "  " + file.name],
                "Checksum mismatch for " + file.name)
    return value


def header(package):
    with package.open("rb") as stream:
        runtime = stream.read(OFFSET)
        require(runtime[:6] == b"\x7fELF\x02\x01" and runtime[8:11] == b"AI\x02"
                and runtime[18:20] == b"\x3e\0" and stream.read(4) == b"hsqs", "Invalid x86_64 AppImage")
    # appimagetool populates the 16-byte .digest_md5 field of this specific
    # upstream runtime. Compare all executable code to the pinned original.
    original = runtime[:932096] + bytes(16) + runtime[932112:]
    require(hashlib.sha256(original).hexdigest() == RUNTIME, "Unexpected AppImage runtime")
    require(package.stat().st_size <= 100 * 1024**2, "Download too large")
    print("PASS x86_64 type 2 runtime and SquashFS header")


def inspect(root, archive, version):
    links = {
        "AppRun": "usr/bin/image-editor",
        "usr/bin/image-editor": "../lib/image-editor/ImageEditor",
        ".DirIcon": f"{APP_ID}.png",
        f"{APP_ID}.png": f"usr/share/icons/hicolor/256x256/apps/{APP_ID}.png",
        f"{APP_ID}.desktop": f"usr/share/applications/{APP_ID}.desktop",
    }
    files = {path.relative_to(root).as_posix(): path for path in root.rglob("*")}
    for name, target in links.items():
        path = files.pop(name)
        require(path.is_symlink() and str(path.readlink()) == target and path.resolve(strict=True).is_relative_to(root),
                "Invalid internal link " + name)
    directories = set()

    def compare(name, contents, mode=0o644):
        path = files.pop(name)
        require(path.lstat().st_mode == stat.S_IFREG | mode and path.read_bytes() == contents,
                "Unexpected contents or permissions for " + name)
        directories.update(p.relative_to(root).as_posix() for p in path.parents if p != root and p.is_relative_to(root))

    count = 0
    with tarfile.open(archive, "r:gz") as tar:
        for item in tar:
            name = item.name.removeprefix("ImageEditor/")
            require(item.isfile() and item.name != name, "Unexpected archive entry")
            compare(APP + name, tar.extractfile(item).read(), item.mode)
            count += 1
    compare(links[APP_ID + ".png"], (root / APP / "ImageEditor.png").read_bytes())
    meta = ROOT / "packaging"
    compare(f"usr/share/mime/packages/{APP_ID}.xml", (meta / "linux/image-editor.xml").read_bytes())
    compare("usr/share/doc/image-editor/runtime-LICENSE.txt", (meta / "appimage/runtime-LICENSE.txt").read_bytes())
    desktop = links[APP_ID + ".desktop"]
    lines = (meta / "linux/image-editor.desktop").read_text("utf-8").splitlines()
    lines = ["Exec=image-editor %F" if s.startswith("Exec=") else s for s in lines if not s.startswith("TryExec=")]
    compare(desktop, ("\n".join(lines) + f"\nX-AppImage-Version={version}\n").encode())
    directories.add("usr/bin")
    require(set(files) == directories and all(p.lstat().st_mode == stat.S_IFDIR | 0o755 for p in files.values()),
            "Unexpected entries in AppDir")
    require((root / "AppRun").resolve() == root / APP / "ImageEditor", "AppRun does not start the editor")
    subprocess.run(["desktop-file-validate", root / desktop], check=True)
    print("PASS", count, "original Linux files, permissions, launcher, desktop entry, icon, MIME and runtime license")
    return count


def write_bundle(output, project, package):
    fixtures = ROOT / "tests/Fixtures"
    files = {
        package.name: package.read_bytes(),
        "SHA256SUMS.txt": (package.parent / "SHA256SUMS.txt").read_bytes(),
        "preview.imedproj": (fixtures / "preview-v0.1.imedproj").read_bytes(),
        "cross.imedproj": project.read_bytes(),
        "edges.png": (fixtures / "edges.png").read_bytes(),
        "appimage_lifecycle.sh": Path(__file__).with_name("appimage_lifecycle.sh").read_bytes(),
        "package_desktop.py": Path(__file__).with_name("package_desktop.py").read_bytes(),
        "allow-disposable-appimage-test": b"Image Editor disposable package tests\n",
    }
    with tarfile.open(output, "x:") as tar:
        for name, data in files.items():
            item = tarfile.TarInfo(name)
            item.size = len(data)
            tar.addfile(item, io.BytesIO(data))
    print("Created test bundle", output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distribution", type=Path, default=ROOT / "dist")
    parser.add_argument("--output", type=Path, help="Directory with the AppImage and its checksum")
    parser.add_argument("--release", action="store_true", help="Also verify public checksums and test records")
    parser.add_argument("--test-bundle", type=Path, help="Write a new tar for a disposable Linux test system")
    parser.add_argument("--cross-project", type=Path, help="Synthetic cross.imedproj from the Windows tests")
    args = parser.parse_args()
    if bool(args.test_bundle) != bool(args.cross_project):
        parser.error("Use --test-bundle and --cross-project together")
    version = ElementTree.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
    archive = args.distribution / f"ImageEditor-{version}-linux-x64.tar.gz"
    package = (args.output or args.distribution / "appimage") / f"ImageEditor-{version}-x86_64.AppImage"
    source_sha = digest(archive, args.release)
    sha = digest(package, args.release)
    header(package)
    with tempfile.TemporaryDirectory(prefix="inspect-appimage-") as work:
        root = Path(work).resolve() / "AppDir"
        subprocess.run(["unsquashfs", "-quiet", "-no-progress", "-processors", "2", "-offset", str(OFFSET),
                        "-dest", root, package], check=True)
        count = inspect(root, archive, version)
    if args.release:
        report = json.loads((ROOT / "docs/Results/AppImage.json").read_text("utf-8"))
        require(report["package"] == package.name and report["sha256"] == sha
                and report["downloadBytes"] == package.stat().st_size and report["runtimeSha256"] == RUNTIME
                and report["applicationSha256"] == source_sha and report["applicationFilesCompared"] == count,
                "Mismatched AppImage report")
        cases = report["cases"]
        coverage = {(case["os"].split()[0], case["session"]) for case in cases}
        expected = {(os, session) for os in ("Debian", "Ubuntu", "Fedora") for session in ("x11", "xwayland")}
        require(coverage == expected | {("AlmaLinux", "x11")} and all(c["result"] == "Pass" for c in cases)
                and len(coverage) == len(cases) == len({c["logSha256"] for c in cases}), "Incomplete desktop tests")
        print("PASS release checksums and seven desktop test records")
    if args.test_bundle:
        write_bundle(args.test_bundle, args.cross_project, package)
    print(sha, package.name, sep="  ")


if __name__ == "__main__":
    main()
