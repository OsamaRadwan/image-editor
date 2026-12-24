"""Compare two Linux entry points in four independent 4 GiB Debian VNC sessions."""
import argparse
import csv
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tarfile
import time

TESTS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TESTS))
from collect_results import DISTRIBUTION, p95, read, require, sha, timing

ARCHIVE = "ImageEditor-1.0.0-linux-x64.tar.gz"
ORDER = ("previous", "current", "current", "previous")


def inspect_package(folder, current):
    package = folder / ARCHIVE
    digest = sha(package)
    require(digest + "  " + ARCHIVE in (folder / "SHA256SUMS.txt").read_text().splitlines(), "Release digest")
    with tarfile.open(package) as tar:
        manifest = json.load(tar.extractfile("ImageEditor/build.json"))["sha256"]
        require(len(manifest) == (237 if current else 236), "Unexpected payload size")
        require(all(hashlib.sha256(tar.extractfile("ImageEditor/" + name).read()).hexdigest() == expected.lower()
                    for name, expected in sorted(manifest.items(), key=lambda pair: tar.getmember(
                        "ImageEditor/" + pair[0]).offset)), "A payload does not match its manifest")
        if current:
            manifest.pop("ImageEditor")
            manifest["ImageEditor"] = manifest.pop("ImageEditor.bin")
    return digest, manifest


def trial(qa, case, label, folder, digest):
    suffix = "-remote-check-" + case
    guest = qa / ("debian-remote-4096-benchmark" + suffix + ".log")
    report = qa / (case + "-comparison.log")
    cpu = qa / (case + "-comparison.csv")
    stop = cpu.with_suffix(".stop")
    if not guest.exists():
        require(not any(p.exists() for p in (report, cpu, stop)), "Use a fresh series name")
        print("Starting", case, label, flush=True)
        with report.open("xb") as out:
            meter = subprocess.Popen([sys.executable, "-B", str(TESTS / "Windows/load.py"), str(cpu)],
                                     creationflags=subprocess.CREATE_NO_WINDOW)
            try:
                start = time.monotonic()
                subprocess.run([sys.executable, "-B", str(TESTS / "Linux/guest.py"), "debian", "--release",
                                "--distribution", str(folder), "--session", "remote", "--software",
                                "--memory", "4096", "--run", "benchmark", "--seconds", "900", "--extra=" + suffix],
                               check=True, stdout=out, stderr=subprocess.STDOUT)
                print("Host elapsed", round(time.monotonic() - start, 1), "seconds", flush=True)
            finally:
                stop.touch(exist_ok=False)
                require(meter.wait(timeout=15) == 0, "Host load monitor failed")
    log = read(guest)
    require("RELEASE-SHA256 " + digest in log and "GUEST-EXIT=0" in log and
            "START-IMAGE-EDITOR-CHECK benchmark remote" in log, "Missing comparison result")
    result = timing(log, False, remote=True)
    with cpu.open(encoding="ascii") as data:
        load = [float(row["cpuPercent"]) for row in csv.DictReader(data)]
    require(len(load) > 60 and all(0 <= n <= 100 for n in load), "Incomplete host utilization")
    summary = result["summary"]
    print(label, "preview p95", summary["interactiveMs"], summary["settledMs"],
          "frame %", summary["within16_7Percent"], "viewer changes", summary["changedScreens"], flush=True)
    return {"build": label, "guestLogSha256": sha(guest), "hostCpuPercent": load, "hostCpuP95": p95(load),
            "summary": summary, "samples": {k: result["samples"][k] for k in
                ("working", "final", "frameTime", "drawTime", "idleIntervals", "jpeg", "launch")}}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--previous", type=Path, required=True, help="Earlier Linux release directory")
    parser.add_argument("--current", type=Path, default=DISTRIBUTION)
    parser.add_argument("--series", required=True, help="New short identifier for the test logs")
    args = parser.parse_args()
    require(os.name == "nt" and re.fullmatch("[a-z0-9-]{1,32}", args.series), "Windows host and safe name required")
    qa = Path(os.environ["IE_BUILD"]) / "quality"
    packages = {"previous": args.previous.resolve(), "current": args.current.resolve()}
    earlier, old = inspect_package(packages["previous"], False)
    current, new = inspect_package(packages["current"], True)
    require(old == new and earlier != current, "The comparison requires identical app and runtime files")
    hashes = {"previous": earlier, "current": current}
    runs = [trial(qa, f"{args.series}-{n}", name, packages[name], hashes[name]) for n, name in enumerate(ORDER, 1)]
    evidence = {"version": "1.0.0", "archiveSha256": hashes, "commonFiles": len(new), "runs": runs}
    text = json.dumps(evidence, indent=2, allow_nan=False) + "\n"
    destination = qa / (args.series + "-RemoteComparison.json")
    if destination.exists():
        require(destination.read_text(encoding="utf-8") == text, "Earlier evidence differs")
    else:
        destination.write_text(text, encoding="utf-8", newline="\n")
    print("PASS comparison checked", len(runs), "independent sessions")


if __name__ == "__main__":
    main()
