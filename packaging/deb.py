"""Wrap the verified Linux release in a deterministic amd64 Debian binary package.

Only the Python standard library is needed on the build host. The package
format is documented in https://manpages.debian.org/trixie/dpkg-dev/deb.5.en.html
Use tests/Linux/verify_deb.py and the disposable APT guests for validation.
"""
import argparse
import gzip
import hashlib
import io
from pathlib import Path, PurePosixPath
import re
import tarfile
from xml.etree import ElementTree

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
META = HERE / "debian"
APP_ID = "io.github.OsamaRadwan.ImageEditor"
LIB = "usr/lib/image-editor"
DOC = "usr/share/doc/image-editor"
STAMP = 1798070400  # 2026-12-24 00:00 UTC, fixed across hosts


def require(ok, message):
    if not ok:
        raise ValueError(message)


def source(dist, version):
    import json
    name = f"ImageEditor-{version}-linux-x64.tar.gz"
    path = dist / name
    require(path.is_file() and not path.is_symlink(), "Expected a Linux release archive")
    with path.open("rb") as f:
        digest = hashlib.file_digest(f, "sha256").hexdigest()
        listed = (dist / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines()
        require(listed.count(f"{digest}  {name}") == 1, "Linux archive checksum mismatch")
        f.seek(0)
        files = {}
        with tarfile.open(fileobj=f, mode="r:gz") as tar:
            for item in tar:
                rel = item.name.removeprefix("ImageEditor/")
                require(item.isfile() and rel != item.name and rel and rel not in files
                        and "\\" not in rel and all(x not in ("", ".", "..") for x in rel.split("/"))
                        and all(c.isprintable() for c in rel), "Invalid archive entry")
                files[rel] = tar.extractfile(item).read()
    manifest = json.loads(files["build.json"])
    require(manifest["version"] == version and manifest["rid"] == "linux-x64"
            and manifest["selfContained"] and manifest["configuration"] == "Release",
            "Self-contained linux-x64 Release build required")
    hashes = {p: hashlib.sha256(b).hexdigest().upper() for p, b in files.items() if p != "build.json"}
    require(hashes == manifest["sha256"], "Application payload does not match its manifest")
    require(files["ImageEditor"] == (HERE / "start-linux.sh").read_bytes().replace(b"\r\n", b"\n"),
            "Unexpected Linux launcher")
    host = files["ImageEditor.bin"]
    require(host[:6] == b"\x7fELF\x02\x01" and host[18:20] == b"\x3e\0", "Expected x64 Linux host")
    return files


def metadata(path):
    return (META / path).read_bytes().replace(b"\r\n", b"\n")


def tar_gz(files, links=None):
    # POSIX ustar, UID/GID 0, normalized permissions and no build paths.
    links = links or {}
    directories = {d.as_posix() for name in [*files, *links] for d in PurePosixPath(name).parents}
    out = io.BytesIO()
    with gzip.GzipFile(filename="", fileobj=out, mode="wb", compresslevel=8, mtime=0) as gz, \
            tarfile.open(fileobj=gz, mode="w|", format=tarfile.USTAR_FORMAT) as archive:
        for name in sorted(directories) + sorted(files) + sorted(links):
            item = tarfile.TarInfo("." if name == "." else "./" + name)
            item.uname = item.gname = "root"
            item.mtime = STAMP
            if name in directories:
                item.type, item.mode = tarfile.DIRTYPE, 0o755
                archive.addfile(item)
            elif name in links:
                item.type, item.mode, item.linkname = tarfile.SYMTYPE, 0o777, links[name]
                archive.addfile(item)
            else:
                content = files[name]
                item.size = len(content)
                item.mode = 0o755 if name in (f"{LIB}/ImageEditor", f"{LIB}/ImageEditor.bin",
                                             f"{LIB}/install-launcher.sh") else 0o644
                archive.addfile(item, io.BytesIO(content))
    return out.getvalue()


def build(dist, version):
    raw = source(dist, version)
    data = {f"{LIB}/{p}": b for p, b in raw.items()}
    data[f"usr/share/applications/{APP_ID}.desktop"] = metadata("image-editor.desktop")
    data[f"usr/share/mime/packages/{APP_ID}.xml"] = metadata("image-editor.xml")
    data[f"usr/share/icons/hicolor/256x256/apps/{APP_ID}.png"] = raw["ImageEditor.png"]
    data[f"{DOC}/README.Debian"] = metadata("README.Debian")
    data[f"{DOC}/copyright"] = (
        b"Image Editor\nhttps://github.com/OsamaRadwan/image-editor\n\n"
        b"Bundled runtime, library and font licenses are installed under\n"
        b"/usr/lib/image-editor/Notices/. The following file lists the components.\n\n"
        + raw["Notices/README.txt"])
    # The launcher resolves its own symlink and preserves the caller's working directory.
    # Standard distribution triggers discover the desktop, icon and MIME files.
    links = {"usr/bin/image-editor": "../lib/image-editor/ImageEditor"}
    size = sum((len(b) + 1023) // 1024 for b in data.values()) + len(links)
    control = metadata("control.in").decode("utf-8").format(version=version, size=size)
    sums = "".join(f"{hashlib.md5(data[p], usedforsecurity=False).hexdigest()}  {p}\n"
                   for p in sorted(data))  # dpkg --verify uses this format
    entries = [("debian-binary", b"2.0\n"),
               ("control.tar.gz", tar_gz({"control": control.encode(), "md5sums": sums.encode()})),
               ("data.tar.gz", tar_gz(data, links))]
    out = io.BytesIO()
    out.write(b"!<arch>\n")
    for filename, payload in entries:
        header = f"{filename:<16}{STAMP:<12}{0:<6}{0:<6}{'100644':<8}{len(payload):<10}" + chr(96) + "\n"
        require(len(header) == 60, "Invalid ar header")
        out.write(header.encode("ascii"))
        out.write(payload)
        if len(payload) % 2:
            out.write(b"\n")
    return out.getvalue()


def write_new_or_equal(path, data):
    if path.is_symlink() or path.exists():
        require(not path.is_symlink() and path.is_file() and path.read_bytes() == data,
                f"Existing file differs: {path}. Choose a new --output folder.")
        return
    with path.open("xb") as stream:
        stream.write(data)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distribution", type=Path, default=ROOT / "dist")
    parser.add_argument("--output", type=Path, help="Defaults to the debian subfolder of --distribution")
    args = parser.parse_args()
    version = ElementTree.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
    require(version and re.fullmatch(r"\d+\.\d+\.\d+", version), "Invalid version")
    package = build(args.distribution, version)
    require(len(package) <= 100 * 1024 * 1024, "Installer exceeds 100 MiB")
    dest = args.output or args.distribution / "debian"
    dest.mkdir(exist_ok=True, parents=True)
    path = dest / f"image-editor_{version}_amd64.deb"
    line = f"{hashlib.sha256(package).hexdigest()}  {path.name}\n"
    write_new_or_equal(path, package)
    write_new_or_equal(dest / "SHA256SUMS.txt", line.encode("ascii"))
    print(path, len(package), "bytes")
    print(line.strip())


if __name__ == "__main__":
    main()
