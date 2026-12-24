"""Measure Windows pan/zoom and no-motion intervals for five rendering settings.

Run after publishing the Windows test executable. Each run uses a new isolated
desktop, measures the aggregate host load and leaves the original logs intact.
"""
from pathlib import Path
from statistics import mean, median
import argparse
import json
import math
import os
import re
import subprocess
import sys

if __name__ == "__main__":
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import collect_results as checks
from collect_results import PROJECT, extract, p95, require, sha


# One process per observation. Each option runs once in every position.
SETTINGS = (
    ("LowLatencyDxgiSwapChain", 16, False),
    ("LowLatencyDxgiSwapChain", 32, False),
    ("DirectComposition", 16, False),
    ("RedirectionSurface", 16, False),
    ("RedirectionSurface", 16, True),
)
ORDER = [(setting + group) % 5 for group in range(5) for setting in (0, 1, 4, 2, 3)]
FIELDS = ("frameTime", "idleIntervals", "drawTime", "rendered", "renderIntervals")


def identity(index):
    mode, cache, software = SETTINGS[ORDER[index]]
    return {"run": index + 1, "mode": mode, "cacheMiB": cache, "software": software}


def expected_log(index):
    mode, cache, software = SETTINGS[ORDER[index]]
    return f"Pan-{mode}-{cache}-{int(software)}.log"


def summarize(samples):
    require(set(samples) == set(FIELDS), "Unknown frame timing metric")
    for name, values in samples.items():
        require(0 < len(values) <= 241 and all(type(x) in (int, float) and math.isfinite(x) and x >= 0 for x in values),
                "Invalid frame observation for " + name)
    require(len(samples["frameTime"]) == len(samples["idleIntervals"]) == 241
            and len(samples["renderIntervals"]) + 1 == len(samples["rendered"]), "Incomplete frame sample")
    result = {name + "P95": p95(values) for name, values in samples.items()}
    for name in ("frameTime", "idleIntervals"):
        result[name + "OnTime"] = round(100 * sum(x <= 16.7 for x in samples[name]) / 241, 2)
    return result


def read_trial(folder, index, manifest):
    mode, cache, software = SETTINGS[ORDER[index]]
    log = folder / expected_log(index)
    data = checks.read(log)
    require(f"WINDOWS-MANIFEST-SHA256 {manifest}" in data and f"Mode {mode} with {cache} MiB cache" in data
            and f"Isolated Windows desktop. Mode Pan. Software {int(software)}." in data
            and f"software={software} " in data and "longEdge=4000" in data
            and data.count("PAN-COMPLETED") == 1, "Unexpected Windows frame test " + str(index + 1))
    result = identity(index)
    samples = json.loads(extract(data, r"^PAN-SAMPLES (.*)$"))
    metrics = summarize(samples)
    for line, key, measure, tolerance in (
        ("PAN", "intervalP95", "frameTimeP95", 0.0011),
        ("PAN", "drawP95", "drawTimeP95", 0.0011),
        ("PAN", "percentWithin16.7", "frameTimeOnTime", 0.006),
        ("CADENCE", "intervalP95", "idleIntervalsP95", 0.0011),
        ("CADENCE", "percentWithin16.7", "idleIntervalsOnTime", 0.006),
        ("COMPOSITOR", "latencyP95", "renderedP95", 0.0011),
    ):
        reported = float(extract(data, rf"^{line} .*?{re.escape(key)}=([0-9.]+)"))
        require(abs(reported - metrics[measure]) < tolerance, "Mismatched " + line + " " + key)
    require(int(extract(data, r"^PAN submitted=(\d+) ")) == len(samples["drawTime"])
            and int(extract(data, r"^COMPOSITOR frames=(\d+) ")) == len(samples["rendered"]),
            "Draw or render counts do not match")
    host = checks.host_samples(folder / "load.csv", 1)
    result.update(backend=extract(data, r"^BACKEND (Skia (?:GPU|CPU))$"),
                  scale=float(extract(data, r"^BENCH .*?displayScale=([0-9.]+)")),
                  peakMiB=float(extract(data, r"^MEM peakMiB=([0-9.]+)")),
                  samples=samples, summary=metrics, hostCpuPercent=host["samples"]["cpuPercent"],
                  logSha256=sha(log))
    return result


def check_record(record, manifest):
    require(record["version"] == "1.0.0" and record["windowsManifestSha256"] == manifest
            and record["specificationSha256"] == sha(PROJECT / "docs/Specification.md"), "Wrong frame profile build")
    rows = record["runs"]
    require(len(rows) == len(ORDER) and len({r["logSha256"] for r in rows}) == len(rows), "Frame profile coverage")
    for i, item in enumerate(rows):
        require(all(item[key] == val for key, val in identity(i).items())
                and re.fullmatch(r"[0-9a-f]{64}", item["logSha256"])
                and item["backend"] in (["Skia CPU"] if item["software"] else ["Skia GPU", "Skia CPU"])
                and item["hostCpuPercent"] and all(0 <= x <= 100 for x in item["hostCpuPercent"])
                and item["scale"] > 0 and item["peakMiB"] > 0
                and summarize(item["samples"]) == item["summary"], "Invalid presentation trial " + str(i + 1))
    print("PASS", len(rows), "Windows frame trials with", 241 * len(rows), "moving and as many stationary intervals")
    return rows


def summarize_groups(rows):
    for index, (mode, mb, cpu) in enumerate(SETTINGS):
        group = [item for n, item in enumerate(rows) if ORDER[n] == index]
        names = ("frameTimeOnTime", "idleIntervalsOnTime", "frameTimeP95", "drawTimeP95", "renderedP95")
        values = [median(item["summary"][name] for item in group) for name in names]
        yield mode, mb, cpu, median(mean(r["hostCpuPercent"]) for r in group), *values


def run_trial(folder, index, distribution, runner):
    folder.mkdir()
    host = Path(os.environ["WINDIR"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
    here = Path(__file__).resolve().parent
    mode, cache, software = SETTINGS[ORDER[index]]
    run = [str(host), "-NoProfile", "-NonInteractive", "-File", str(here / "isolated.ps1"),
           "-Test", "Pan", "-Folder", str(distribution / "Windows"), "-ReportFolder", str(folder),
           "-Tests", str(runner), "-Mode", mode, "-CacheMB", str(cache)]
    if software:
        run.append("-Software")
    monitor = subprocess.Popen([sys.executable, "-B", str(here / "load.py"), str(folder / "load.csv"),
                                "--seconds", "1300"], creationflags=subprocess.CREATE_NO_WINDOW)
    try:
        with (folder / "driver.log").open("xb") as driver:
            result = subprocess.run(run, stdout=driver, stderr=subprocess.STDOUT,
                                    creationflags=subprocess.CREATE_NO_WINDOW, timeout=1250)
        require(result.returncode == 0, f"Windows frame test {index + 1} did not complete")
    finally:
        (folder / "load.stop").touch(exist_ok=False)
        require(monitor.wait(timeout=30) == 0, "Aggregate host monitor failed")
    (folder / "complete").touch(exist_ok=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distribution", type=Path, default=PROJECT / "dist")
    operation = parser.add_mutually_exclusive_group(required=True)
    operation.add_argument("--run", type=Path, help="New series directory or partially completed series")
    operation.add_argument("--collect", type=Path, help="Read original logs and compare with FrameProfile.json")
    operation.add_argument("--verify", type=Path, help="Read an existing filtered FrameProfile.json")
    parser.add_argument("--runner", type=Path, help="Published Editor.Tests.exe, required when running")
    args = parser.parse_args()
    dist = args.distribution.resolve()
    manifest = sha(dist / "Windows/build.json")
    if args.verify:
        record = json.loads(args.verify.read_text("utf-8"))
        check_record(record, manifest)
        return
    path = (args.run or args.collect).resolve()
    if args.run:
        require(os.name == "nt" and args.runner is not None and args.runner.is_file(), "Publish the Windows tests first")
        path.mkdir(parents=True, exist_ok=True)
    rows = []
    for index in range(len(ORDER)):
        folder = path / f"trial-{index+1:02d}"
        if not folder.exists() and args.run:
            run_trial(folder, index, dist, args.runner.resolve())
        require((folder / "complete").is_file(), "Keep the interrupted series. Use a fresh directory to start again.")
        item = read_trial(folder, index, manifest)
        rows.append(item)
        print("Measured", index + 1, item["mode"], item["cacheMiB"], item["backend"],
              "moving", item["summary"]["frameTimeOnTime"], "stationary", item["summary"]["idleIntervalsOnTime"],
              "host CPU", round(mean(item["hostCpuPercent"]), 1), flush=True)
    record = {"version": "1.0.0", "windowsManifestSha256": manifest,
              "specificationSha256": sha(PROJECT / "docs/Specification.md"), "runs": rows}
    check_record(record, manifest)
    for summary in summarize_groups(rows):
        print(*summary)
    out = path / "FrameProfile.json"
    payload = (json.dumps(record, separators=(",", ":"), allow_nan=False) + "\n").encode("ascii")
    if args.collect or out.exists():
        require(out.read_bytes() == payload, "Saved profile differs from the original measurements")
    else:
        with out.open("xb") as stream:
            stream.write(payload)


if __name__ == "__main__":
    main()
