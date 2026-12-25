"""Shared, verified application payload for Linux desktop packages."""
import hashlib
from pathlib import Path
import re
import tarfile
from xml.etree import ElementTree

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
APP_ID = "io.github.OsamaRadwan.ImageEditor"
STAMP = 1798070400  # 2026-12-24 00:00 UTC, fixed across hosts


def project_version():
    version = ElementTree.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/Version")
    require(version and re.fullmatch(r"\d+\.\d+\.\d+", version), "Invalid version")
    return version


def desktop_file(name):
    return (HERE / "linux" / name).read_bytes().replace(b"\r\n", b"\n")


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


def write_new_or_equal(path, data):
    if path.is_symlink() or path.exists():
        require(not path.is_symlink() and path.is_file() and path.read_bytes() == data,
                f"Existing file differs: {path}. Choose a new --output folder.")
        return
    with path.open("xb") as stream:
        stream.write(data)
