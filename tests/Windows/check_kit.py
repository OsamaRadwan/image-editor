"""Create or verify a portable, SDK-free Windows acceptance kit for the two downloads."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import zipfile

ROOT = Path(__file__).resolve().parents[2]
TARGET = ROOT / "artifacts/ImageEditor-1.0.0-Windows-checks.zip"
DOWNLOADS = ("ImageEditor-Setup.exe", "ImageEditor-1.0.0-win-x64.zip")
DRIVERS = ("distribution.ps1", "isolated.ps1", "exercise.ps1")
IMAGES = ("edges.png", "rgb24.bmp", "progressive.jpg", "reject-animated.png")
PROJECT = "preview-v0.1.imedproj"


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def contents(dist):
    sums = (dist / "SHA256SUMS.txt").read_text("utf-8").splitlines()
    windows = []
    for name in DOWNLOADS:
        line = digest(dist / name) + "  " + name
        require([s for s in sums if s.endswith("  " + name)] == [line], "Download changed: " + name)
        windows.append(line)
    files = {"Downloads/SHA256SUMS.txt": ("\r\n".join(windows) + "\r\n").encode("ascii"),
             "Read me.txt": (ROOT / "docs/Windows-checks.md").read_text("utf-8")
             .replace("\n", "\r\n").encode("utf-8-sig")}
    for name in DRIVERS:
        files["Windows/" + name] = (ROOT / "tests/Windows" / name).read_bytes()
    samples = ROOT / "tests/Fixtures"
    expected = json.loads((samples / "reference.json").read_text("utf-8"))["sha256"]
    expected[PROJECT] = "642e1ad2066b90ae0f4a8a782a44c7ecad85388055d71fde2f5963a573f37cca"
    for name in (*IMAGES, PROJECT):
        payload = (samples / name).read_bytes()
        require(hashlib.sha256(payload).hexdigest() == expected[name], "Unexpected sample: " + name)
        files["Fixtures/" + name] = payload
    return files


def archive(files):
    result = io.BytesIO()
    with zipfile.ZipFile(result, "w", compression=zipfile.ZIP_STORED) as pack:
        for name, data in sorted(files.items()):
            info = zipfile.ZipInfo("WindowsChecks/" + name, (2026, 12, 20, 0, 0, 0))
            info.create_system = 0
            info.external_attr = 0x20
            pack.writestr(info, data)
    return result.getvalue()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distribution", type=Path, default=ROOT / "dist")
    parser.add_argument("--output", type=Path, default=TARGET)
    parser.add_argument("--verify", action="store_true", help="Read only. Fail on a changed or missing kit.")
    args = parser.parse_args()
    files = contents(args.distribution)
    data = archive(files)
    if not args.verify and not args.output.exists():
        args.output.parent.mkdir(parents=True, exist_ok=True)
        with args.output.open("xb") as out:
            out.write(data)
    require(args.output.read_bytes() == data, "Kit differs. Keep earlier results and select a new --output.")
    with zipfile.ZipFile(args.output) as pack:
        require(pack.testzip() is None and len(pack.infolist()) == len(files), "Damaged check archive")
        for name, payload in files.items():
            require(pack.read("WindowsChecks/" + name) == payload, "Incorrect file: " + name)
    print("PASS", len(files), "kit files and two release digests.", digest(args.output), args.output.name)


if __name__ == "__main__":
    main()
