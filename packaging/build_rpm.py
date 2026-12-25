"""Build the x86_64 RPM from the checked Linux archive on an RPM-based host."""
import argparse
import hashlib
import os
from pathlib import Path
import platform
import shutil
import subprocess
import tempfile

from linux_payload import (HERE, ROOT, STAMP, desktop_file, project_version,
                           require, source, write_new_or_equal)


def build(dist, version):
    require(platform.system() == "Linux" and platform.machine() == "x86_64",
            "An x86_64 Linux RPM build host is required")
    require(shutil.which("rpmbuild") and shutil.which("rpm"), "Install rpm-build and rpm first")
    archive = f"ImageEditor-{version}-linux-x64.tar.gz"
    spec = HERE / "rpm" / "image-editor.spec"
    with tempfile.TemporaryDirectory(prefix="image-editor-rpm-") as work:
        top = Path(work)
        inputs = top / "SOURCES"
        inputs.mkdir()
        # Check the same private copy consumed by rpmbuild, including the
        # manifest, x64 app host and launcher, before unpacking the archive.
        shutil.copyfile(dist / archive, inputs / archive)
        lines = (dist / "SHA256SUMS.txt").read_text("utf-8").splitlines()
        [line] = [s for s in lines if s.endswith("  " + archive)]
        (inputs / "SHA256SUMS.txt").write_text(line + "\n", encoding="ascii")
        source(inputs, version)
        for name in ("image-editor.desktop", "image-editor.xml"):
            (inputs / name).write_bytes(desktop_file(name))
        (inputs / "README.rpm").write_bytes((spec.parent / "README.rpm").read_bytes().replace(b"\r\n", b"\n"))
        for path in inputs.iterdir():
            os.utime(path, (STAMP, STAMP))

        env = dict(os.environ, SOURCE_DATE_EPOCH=str(STAMP), TZ="UTC", LC_ALL="C")
        subprocess.run(["rpmbuild", "-bb", "--define", f"_topdir {top}",
                        "--define", "_buildhost image-editor", str(spec)], env=env, check=True)
        [rpm] = (top / "RPMS" / "x86_64").glob("image-editor-*.rpm")
        require(rpm.name == f"image-editor-{version}-1.x86_64.rpm", "Unexpected RPM version")
        subprocess.run(["rpm", "-K", "--nosignature", str(rpm)], check=True, env=env)
        require(0 < rpm.stat().st_size <= 100 * 1024 * 1024, "Unexpected installer size")
        return rpm.name, rpm.read_bytes()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distribution", type=Path, default=ROOT / "dist")
    parser.add_argument("--output", type=Path, help="Defaults to the rpm subfolder of --distribution")
    args = parser.parse_args()
    name, data = build(args.distribution, project_version())
    dest = args.output or args.distribution / "rpm"
    dest.mkdir(exist_ok=True, parents=True)
    checksum = f"{hashlib.sha256(data).hexdigest()}  {name}\n"
    write_new_or_equal(dest / name, data)
    write_new_or_equal(dest / "SHA256SUMS.txt", checksum.encode("ascii"))
    print(dest / name, len(data), "bytes")
    print(checksum.strip())


if __name__ == "__main__":
    main()
