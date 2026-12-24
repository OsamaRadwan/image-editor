"""Separate the UI draw and the next callback for Ubuntu and remote Debian previews.

Use the disposable Linux guest setup from docs/Testing.md. This supplementary
profile keeps its own samples and never substitutes them for the main benchmarks.
"""
import argparse
import json
import math
import os
from pathlib import Path
import re
import subprocess
import sys
from statistics import mean

TESTS = Path(__file__).resolve().parents[1]
if __name__ == "__main__":
    sys.path.insert(0, str(TESTS))
from collect_results import DISTRIBUTION, PROJECT, extract, host_samples, p95, read, require, sha

ARCHIVE = "ImageEditor-1.0.0-linux-x64.tar.gz"
CASES = (("ubuntu", "xwayland", 4096), ("ubuntu", "xwayland", 8192), ("debian", "remote", 4096))
ORDER = (*CASES, *reversed(CASES))


def summary(stages):
    fields = {"setter", "draw", "callback", "settledDraw", "settledCallback"}
    require(len(stages) == 20, "Expected twenty slider changes")
    for x in stages:
        require(set(x) == fields and all(type(s) in (float, int) and math.isfinite(s) for s in x.values())
                and 0 <= x["setter"] <= x["draw"] <= x["callback"]
                and x["draw"] <= x["settledDraw"] <= x["settledCallback"]
                and x["callback"] <= x["settledCallback"], "Unexpected preview event order")
    result = {k + "P95": p95([x[k] for x in stages]) for k in sorted(fields)}
    result["waitP95"] = p95([round(x["callback"] - x["draw"], 3) for x in stages])
    result["above100"] = sum(x["callback"] > 100 for x in stages)
    result["above300"] = sum(x["settledCallback"] > 300 for x in stages)
    return result


def check_record(record, digest):
    require(record["version"] == "1.0.0" and record["linuxArchiveSha256"] == digest
            and record["specificationSha256"] == sha(PROJECT / "docs/Specification.md"),
            "Unexpected preview comparison build")
    runs = record["runs"]
    require(len(runs) == len(ORDER) == len({r["logSha256"] for r in runs}), "Comparison run count")
    for case, run in zip(ORDER, runs, strict=True):
        require((run["os"], run["session"], run["ramMiB"]) == case
                and re.fullmatch(r"[0-9a-f]{64}", run["logSha256"]) and run["sharedFiles"] == 223
                and run["backend"] == "Skia CPU" and run["scale"] == 1
                and len(run["hostCpuPercent"]) >= 10 and all(0 <= x <= 100 for x in run["hostCpuPercent"])
                and run["summary"] == summary(run["stages"]), "Preview comparison fields")
        exports = run["jpegMs"]
        require(len(exports) == 20 and all(type(v) in (int, float) and math.isfinite(v) and v > 0 for v in exports)
                and p95(exports) == run["jpegP95"], "Inconsistent exports in preview diagnostics")
        if case[1] == "remote":
            require(run["viewerChanges"] >= 5, "Remote changes were not observed")
    print("PASS", len(runs), "preview diagnostics,", 20 * len(runs), "adjustments and as many exports")
    return runs


def trial(qa, dist, digest, series, number, case, rerun):
    system, session, ram = case
    tag = f"-{series}-{number}"
    job = f"{system}-{session}-{ram}-profile{tag}"
    log, driver = qa / (job + ".log"), qa / (job + "-driver.log")
    meter_file = qa / (job + ".csv")
    stop = meter_file.with_suffix(".stop")
    marker = qa / (job + ".complete")
    if rerun and not marker.exists():
        require(not any(p.exists() for p in (log, driver, meter_file, stop)), "Keep incomplete reports in their series")
        print("Starting", job, flush=True)
        command = [sys.executable, "-B", str(TESTS / "Linux/guest.py"), system, "--session", session,
                   "--memory", str(ram), "--release", "--distribution", str(dist), "--seconds", "720",
                   "--run", "profile", "--extra=" + tag]
        if session == "remote":
            command.append("--software")
        with driver.open("xb") as out:
            monitor = subprocess.Popen([sys.executable, "-B", str(TESTS / "Windows/load.py"),
                                        str(meter_file), "--seconds", "850"], creationflags=subprocess.CREATE_NO_WINDOW)
            try:
                subprocess.run(command, check=True, stdout=out, stderr=subprocess.STDOUT,
                               creationflags=subprocess.CREATE_NO_WINDOW, timeout=800)
            finally:
                stop.touch(exist_ok=False)
                require(monitor.wait(timeout=30) == 0, "Host monitor failed")
        marker.touch(exist_ok=False)
    require(marker.is_file(), "Missing completed process " + job)
    data = read(log)
    require("RELEASE-SHA256 " + digest in data and f"START-IMAGE-EDITOR-CHECK profile {session}" in data
            and f"BENCH {system} processors=4 " in data and "longEdge=4000" in data
            and f"software={session == 'remote'} " in data
            and 1 <= float(extract(data, r"^IDLE seconds=([0-9.]+)")) < 10
            and "GUEST-EXIT=0" in data and data.count("COMPLETED") == 1, "Wrong profile " + job)
    stages = json.loads(extract(data, r"^PREVIEW-STAGES (.*)$"))
    samples = json.loads(extract(data, r"^SAMPLES (.*)$"))
    result = summary(stages)
    require([x["callback"] for x in stages] == samples["working"]
            and [x["settledCallback"] for x in stages] == samples["final"]
            and abs(float(extract(data, r"^PREVIEW interactiveP95=([0-9.]+)")) - result["callbackP95"]) < 0.0011
            and abs(float(extract(data, r"^PREVIEW .*?settledP95=([0-9.]+)")) - result["settledCallbackP95"]) < 0.0011,
            "Preview diagnostics differ from the input-to-frame results")
    # Retain the exports following the preview samples, including slow runs.
    jpeg = float(extract(data, r"^JPEG quality=90 outputs=20 exportP95=([0-9.]+)"))
    require(len(samples["jpeg"]) == 20 and jpeg == p95(samples["jpeg"]), "Export samples differ from the log")
    cpu = host_samples(meter_file, 10)["samples"]["cpuPercent"]
    count = int(extract(read(driver), r"^Matched (\d+) Linux test files with the release manifest"))
    record = {"os": system, "session": session, "ramMiB": ram, "sharedFiles": count,
              "backend": extract(data, r"^BACKEND (Skia (?:CPU|GPU))$"),
              "scale": float(extract(data, r"^BENCH .*?displayScale=([0-9.]+)")),
              "logSha256": sha(log), "stages": stages, "summary": result, "hostCpuPercent": cpu,
              "jpegMs": samples["jpeg"], "jpegP95": jpeg}
    if session == "remote":
        require("REMOTE editor focused" in data and "Remote desktop connected" in data, "Remote desktop session")
        record["viewerChanges"] = int(extract(data, r"REMOTE changed screenshots received (\d+)"))
    print("Measured", job, "UI draw p95", result["drawP95"], "callback interval p95", result["waitP95"],
          "interactive p95", result["callbackP95"], "settled p95", result["settledCallbackP95"],
          "host CPU", round(mean(cpu), 1), flush=True)
    return record


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--distribution", type=Path, default=DISTRIBUTION)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--run", help="A fresh series identifier or the name of a partially finished series")
    mode.add_argument("--collect", help="Check an existing filtered series against its original logs")
    mode.add_argument("--verify", type=Path, help="Verify a filtered profile without a test environment")
    args = parser.parse_args()
    dist = args.distribution.resolve()
    digest = sha(dist / ARCHIVE)
    if args.verify:
        check_record(json.loads(args.verify.read_text("utf-8")), digest)
        return
    name = args.run or args.collect
    require(os.name == "nt" and re.fullmatch(r"[a-z0-9-]{1,30}", name), "Windows host and safe series name required")
    qa = Path(os.environ["IE_BUILD"]) / "quality"
    runs = [trial(qa, dist, digest, name, n, cfg, bool(args.run)) for n, cfg in enumerate(ORDER, 1)]
    record = {"version": "1.0.0", "linuxArchiveSha256": digest,
              "specificationSha256": sha(PROJECT / "docs/Specification.md"), "runs": runs}
    check_record(record, digest)
    saved = qa / (name + "-PreviewTiming.json")
    result = json.dumps(record, indent=2, allow_nan=False) + "\n"
    if args.collect or saved.exists():
        require(saved.read_text("utf-8") == result, "Saved profile does not match the original measurements")
    else:
        with saved.open("x", encoding="utf-8", newline="\n") as writer:
            writer.write(result)


if __name__ == "__main__":
    main()
