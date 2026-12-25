"""Inspect an Image Editor RPM with native rpm tools, without installing it."""
import argparse
import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import stat
import subprocess
import tarfile
from xml.etree import ElementTree

REPO = Path(__file__).resolve().parents[2]
ID = "io.github.OsamaRadwan.ImageEditor"
APP = "/usr/lib64/image-editor/"
LINK = "/usr/bin/image-editor"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def rpm(*args):
    return subprocess.check_output(["rpm", *args], text=True, env=dict(os.environ, LC_ALL="C")).strip()


def digest(file, release):
    with file.open("rb") as f:
        actual = hashlib.file_digest(f, "sha256").hexdigest()
    for folder in [file.parent, REPO / "docs"] if release else [file.parent]:
        lines = (folder / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines()
        require([s for s in lines if s.endswith("  " + file.name)] == [actual + "  " + file.name],
                "Wrong checksum for " + file.name)
    return actual


def inspect(package, version):
    # Verify internal header and payload integrity. The public RPM is unsigned.
    rpm("-K", "--nosignature", package)
    identity = rpm("-qp", "--qf", "%{NAME} %{VERSION} %{RELEASE} %{ARCH}", package)
    require(identity == f"image-editor {version} 1 x86_64", "RPM identity")
    cleanup = """if [ "$1" -eq 0 ]; then
    /usr/bin/update-desktop-database -q /usr/share/applications || :
fi"""
    scripts = rpm("-qp", "--scripts", package)
    require(rpm("-qp", "--qf", "%{POSTUN}", package) == cleanup and
            scripts.splitlines()[1:] == cleanup.splitlines() and
            "/bin/sh" in scripts.splitlines()[0] and not rpm("-qp", "--triggers", package),
            "Expected only the desktop refresh on final removal")
    provides = rpm("-qp", "--provides", package).splitlines()
    require(all(p.split()[0] in ("image-editor", "image-editor(x86-64)") for p in provides),
            "Application-private library exported")
    requires = set(rpm("-qp", "--requires", package).splitlines())
    require({"libicu", "libssl.so.3()(64bit)", "libX11.so.6()(64bit)", "libgtk-3.so.0()(64bit)",
             "shared-mime-info", "desktop-file-utils", "/usr/bin/readlink"} <= requires,
            "Missing system requirements")
    print("PASS native RPM integrity, identity, requirements and private library isolation")

    fmt = (r"[%{FILENAMES}\t%{FILEMODES:octal}\t%{FILEUSERNAME}\t%{FILEGROUPNAME}\t"
           r"%{FILEDIGESTS}\t%{FILELINKTOS}|\n]")
    entries = {}
    for row in rpm("-qp", "--qf", fmt, package).splitlines():
        file, mode, user, group, checksum, link = row.removesuffix("|").split("\t")
        path = PurePosixPath(file)
        require(path.is_absolute() and ".." not in path.parts and str(path) == file
                and file not in entries and user == group == "root", "Unsafe RPM member " + file)
        entries[file] = (int(mode, 8), checksum, link)
    return entries


def expected_files(archive):
    files = {}
    with tarfile.open(archive, "r:gz") as tar:
        for item in tar:
            name = item.name.removeprefix("ImageEditor/")
            require(item.isfile() and name != item.name and APP + name not in files, "Invalid release entry")
            checksum = hashlib.file_digest(tar.extractfile(item), "sha256").hexdigest()
            files[APP + name] = (stat.S_IFREG | item.mode, checksum, "")
    count = len(files)
    for file, data in (
        (f"/usr/share/applications/{ID}.desktop", "linux/image-editor.desktop"),
        (f"/usr/share/mime/packages/{ID}.xml", "linux/image-editor.xml"),
        ("/usr/share/doc/image-editor/README.rpm", "rpm/README.rpm"),
    ):
        content = (REPO / "packaging" / data).read_bytes().replace(b"\r\n", b"\n")
        files[file] = (stat.S_IFREG | 0o644, hashlib.sha256(content).hexdigest(), "")
    files[f"/usr/share/icons/hicolor/256x256/apps/{ID}.png"] = files[APP + "ImageEditor.png"]
    files[LINK] = (stat.S_IFLNK | 0o777, "", "../lib64/image-editor/ImageEditor")
    for root in (APP, "/usr/share/doc/image-editor/"):
        for name in list(files):
            for parent in PurePosixPath(name).parents:
                if str(parent).startswith(root.rstrip("/")):
                    files[str(parent)] = (stat.S_IFDIR | 0o755, "", "")
    return files, count


def write_bundle(output, project, package, files):
    """Stage only synthetic test inputs, the verified installer and the guest checks."""
    sums = "".join(f"{checksum}  {path[len(APP):]}\n"
                   for path, (mode, checksum, _) in sorted(files.items())
                   if path.startswith(APP) and stat.S_ISREG(mode))
    fixtures = REPO / "tests/Fixtures"
    contents = {
        package.name: package.read_bytes(),
        "SHA256SUMS.txt": (package.parent / "SHA256SUMS.txt").read_bytes(),
        "payload.sha256": sums.encode(),
        "preview.imedproj": (fixtures / "preview-v0.1.imedproj").read_bytes(),
        "edges.png": (fixtures / "edges.png").read_bytes(),
        "cross.imedproj": project.read_bytes(),
        "rpm_lifecycle.sh": Path(__file__).with_name("rpm_lifecycle.sh").read_bytes(),
        "package_desktop.py": Path(__file__).with_name("package_desktop.py").read_bytes(),
        "allow-disposable-rpm-test": b"Image Editor disposable package tests\n",
    }
    with tarfile.open(output, "x:") as tar:
        for name, data in contents.items():
            item = tarfile.TarInfo(name)
            item.mode = 0o755 if name.endswith(".sh") else 0o644
            item.size = len(data)
            tar.addfile(item, io.BytesIO(data))
    print("Created disposable test bundle", output)


def verify(dist, output, release):
    version = ElementTree.parse(REPO / "Directory.Build.props").findtext("PropertyGroup/Version")
    archive = dist / f"ImageEditor-{version}-linux-x64.tar.gz"
    package = output / f"image-editor-{version}-1.x86_64.rpm"
    source_hash = digest(archive, release)
    package_hash = digest(package, release)
    entries = inspect(package, version)
    files, count = expected_files(archive)
    require(set(entries) == set(files), "Unexpected file list " + str(sorted(set(entries) ^ set(files))))
    for name, entry in entries.items():
        require(entry == files[name], "Different bytes, mode or target for " + name)
    print("PASS", count, "original Linux files, desktop entry, icon, MIME type, docs and symlink")
    if release:
        report = json.loads((REPO / "docs/Results/RpmPackage.json").read_text("utf-8"))
        require(report["package"] == package.name and report["sha256"] == package_hash and
                report["applicationSha256"] == source_hash and report["applicationFilesCompared"] == count
                and report["downloadBytes"] == package.stat().st_size, "Recorded package mismatch")
        cases = report["cases"]
        require({"Fedora", "AlmaLinux"} <= {item["os"].split()[0] for item in cases} and
                all(item["result"] == "Pass" for item in cases) and
                len({item["logSha256"] for item in cases}) == len(cases), "Installation test coverage")
        print("PASS published hashes and installation records")
    print(package_hash, package.name, sep="  ")
    return package, files


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distribution", type=Path, default=REPO / "dist")
    parser.add_argument("--output", type=Path, help="Folder containing the RPM and its checksum")
    parser.add_argument("--release", action="store_true", help="Check published hashes and test results")
    parser.add_argument("--test-bundle", type=Path, help="Write a new tar for the disposable test systems")
    parser.add_argument("--cross-project", type=Path, help="Synthetic cross.imedproj from the Windows tests")
    args = parser.parse_args()
    if bool(args.test_bundle) != bool(args.cross_project):
        parser.error("Supply --test-bundle and --cross-project together")
    package, files = verify(args.distribution, args.output or args.distribution / "rpm", args.release)
    if args.test_bundle:
        write_bundle(args.test_bundle, args.cross_project, package, files)
