"""Check the Debian installer independently from its builder, without extracting it."""
import argparse
import configparser
import email.parser
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import struct
import tarfile
from xml.etree import ElementTree


REPO = Path(__file__).resolve().parents[2]
ID = "io.github.OsamaRadwan.ImageEditor"
LIB = "usr/lib/image-editor/"
COMMAND = "usr/bin/image-editor"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def members(package):
    """Read the three required ar members in order with no extra payloads."""
    entries = {}
    with package.open("rb") as data:
        require(data.read(8) == b"!<arch>\n", "Invalid ar header")
        for name in ("debian-binary", "control.tar.gz", "data.tar.gz"):
            h = data.read(60)
            require(len(h) == 60 and h[58:] == bytes([96, 10]) and
                    h[:16].rstrip().decode() == name, f"Missing {name}")
            length = int(h[48:58])
            require(0 < length <= package.stat().st_size, "Bad member length")
            entries[name] = data.read(length)
            require(len(entries[name]) == length, "Incomplete package")
            if length % 2:
                require(data.read(1) == b"\n", "Missing alignment")
        require(not data.read(1) and entries["debian-binary"] == b"2.0\n", "Unsupported format")
    return entries


def contents(blob):
    files, links, paths = {}, {}, set()
    with tarfile.open(mode="r:gz", fileobj=io.BytesIO(blob)) as tar:
        for item in tar:
            name = item.name.removeprefix("./")
            path = PurePosixPath(name)
            require(name not in paths and str(path) == name and not path.is_absolute()
                    and ".." not in path.parts, "Unsafe path or duplicate entry")
            paths.add(name)
            require(item.uid == item.gid == 0, "Unexpected ownership")
            if item.isdir():
                require(item.mode == 0o755, "Directory permissions")
            elif item.issym():
                links[name] = item.linkname
            else:
                require(item.isfile(), "Unexpected special file")
                executable = name in {LIB + n for n in ("ImageEditor", "ImageEditor.bin", "install-launcher.sh")}
                require(item.mode == (0o755 if executable else 0o644), "Permissions for " + name)
                files[name] = tar.extractfile(item).read()
    expected = set(files) | set(links)
    expected.update(str(p) for n in files for p in PurePosixPath(n).parents)
    expected.update(str(p) for n in links for p in PurePosixPath(n).parents)
    require(paths == expected, "Unexpected directories")
    return files, links


def checked_hash(folder, name, release):
    with (folder / name).open("rb") as f:
        sha = hashlib.file_digest(f, "sha256").hexdigest()
    for location in [folder, REPO / "docs"] if release else [folder]:
        lines = (location / "SHA256SUMS.txt").read_text().splitlines()
        require([s for s in lines if s.endswith("  " + name)] == [sha + "  " + name], "Hash for " + name)
    return sha


def check_results(name, package, digest, original, source_digest, count):
    report = json.loads((REPO / "docs/Results/DebianPackage.json").read_text("utf-8"))
    require(report["package"] == name and report["downloadBytes"] == package.stat().st_size
            and report["sha256"] == digest and report["architecture"] == "amd64",
            "Wrong installer in guest results")
    require(report["applicationSource"] == original and report["applicationSha256"] == source_digest
            and report["applicationFilesCompared"] == count, "Wrong Linux payload in guest results")
    expected = {(os, session) for os in ("Debian", "Ubuntu") for session in ("x11", "xwayland")}
    cases = report["cases"]
    require({(c["os"].split()[0], c["session"]) for c in cases} == expected and
            len({c["logSha256"] for c in cases}) == len(cases) == len(expected), "Guest coverage")
    for case in cases:
        require(case["result"] == "Pass" and case["installedDependencies"] > 0 and
                case["includeRecommendations"] == (case["session"] == "xwayland"), "Guest result")
    print("PASS recorded installation results cover this package on Debian and Ubuntu, X11 and XWayland")


def verify(dist, output, release):
    version = ElementTree.parse(REPO / "Directory.Build.props").findtext("PropertyGroup/Version")
    original = f"ImageEditor-{version}-linux-x64.tar.gz"
    name = f"image-editor_{version}_amd64.deb"
    source_digest = checked_hash(dist, original, release)
    sha = checked_hash(output, name, release)
    entries = members(output / name)
    control, links = contents(entries["control.tar.gz"])
    require(not links and set(control) == {"control", "md5sums"}, "Unexpected scripts or control files")
    fields = email.parser.BytesParser().parsebytes(control["control"])
    require(fields["Package"] == "image-editor" and fields["Version"] == version
            and fields["Architecture"] == "amd64" and fields["Depends"], "Control metadata")
    data, links = contents(entries["data.tar.gz"])
    require(links == {COMMAND: "../lib/image-editor/ImageEditor"}, "Unexpected symbolic link")
    require(int(fields["Installed-Size"]) >= sum(len(b) for b in data.values()) / 1024, "Installed size")
    sums = control["md5sums"].decode().splitlines()
    expected = [hashlib.md5(b, usedforsecurity=False).hexdigest() + "  " + p for p, b in data.items()]
    require(sorted(sums) == sorted(expected), "dpkg checksums differ")
    print("PASS Debian 2.0 headers, control, permissions, launcher link and", len(data), "file checksums")

    desktop = f"usr/share/applications/{ID}.desktop"
    mime = f"usr/share/mime/packages/{ID}.xml"
    icon = f"usr/share/icons/hicolor/256x256/apps/{ID}.png"
    extra = {desktop, icon, mime, "usr/share/doc/image-editor/README.Debian",
             "usr/share/doc/image-editor/copyright"}
    payload = set()
    with tarfile.open(dist / original, mode="r:gz") as archive:
        for item in archive:
            require(item.isfile() and item.name.startswith("ImageEditor/"), "Unexpected source member")
            filename = LIB + item.name.split("/", 1)[1]
            require(filename not in payload and data[filename] == archive.extractfile(item).read(),
                    "Changed application file " + filename)
            payload.add(filename)
    require(set(data) == payload | extra, "Unexpected installed files")
    require(data[icon] == data[LIB + "ImageEditor.png"] and data[icon][:8] == b"\x89PNG\r\n\x1a\n" and
            struct.unpack(">II", data[icon][16:24]) == (256, 256), "Unexpected desktop icon")
    print("PASS all", len(payload), "Linux application files match", original)

    entry = configparser.ConfigParser(interpolation=None)
    entry.read_string(data[desktop].decode())
    app = entry["Desktop Entry"]
    require(app["Exec"] == "/usr/bin/image-editor %F" and app["Icon"] == ID and
            app["TryExec"] == "/usr/bin/image-editor" and app["Type"] == "Application"
            and "application/x-imedproj" in app["MimeType"].split(";"), "Broken desktop integration")
    xml = ElementTree.fromstring(data[mime])
    require(xml.find("./{*}mime-type[@type='application/x-imedproj']/{*}glob[@pattern='*.imedproj']")
            is not None, "Project MIME association")
    print("PASS menu launcher, icon and project type")
    if release:
        check_results(name, output / name, sha, original, source_digest, len(payload))
    print(sha, name, sep="  ")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distribution", type=Path, default=REPO / "dist")
    parser.add_argument("--output", type=Path, help="Directory containing the .deb and its checksum")
    parser.add_argument("--release", action="store_true", help="Also check public hashes and guest results")
    args = parser.parse_args()
    verify(args.distribution, args.output or args.distribution / "debian", args.release)
