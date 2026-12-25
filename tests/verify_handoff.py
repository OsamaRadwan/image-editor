"""Read-only check of the handoff, using only Python, the local downloads and the saved evidence.

This ties the records to the packages. It cannot replace a hardware test, validate
a publisher signature or establish that every acceptance condition has passed.
"""
from collections import Counter
from statistics import mean, median
from urllib.parse import unquote
import json
import re

from collect_results import (DISTRIBUTION, DPI_CHECK, MATRIX, PATH_CHECK, PATH_SPEECH,
                             PROJECT, artifacts, p95, require, sha)

DOCS = PROJECT / "docs"


def acceptance():
    spec = (DOCS / "Specification.md").read_text(encoding="utf-8")
    report = (DOCS / "Validation.md").read_text(encoding="utf-8")
    expected = re.findall(r"^\| (AT-\d+) \| ([^|]+) \|", spec, re.M)
    rows = re.findall(r"^\| (AT-\d+) \| ([^|]+) \| ([^|]+) \|", report, re.M)
    order = [f"AT-{n:02d}" for n in range(1, 33)]
    require([x[0] for x in expected] == order == [x[0] for x in rows], "Acceptance case coverage")
    require(set(re.findall(r"FR-(\d+)", " ".join(x[1] for x in expected))) ==
            {f"{n:02d}" for n in range(1, 21)}, "Functional requirement coverage")
    for (_, ref), (case, ids, status) in zip(expected, rows, strict=True):
        require(re.findall(r"\d+", ref) == re.findall(r"\d+", ids), "Requirement mapping for " + case)
        require(status in {"Pass", "Partial", "Fail", "Untested"}, "Missing status for " + case)
    status = Counter(row[2] for row in rows)
    gaps = ", ".join(case for case, _, state in rows if state != "Pass")
    print("Acceptance", dict(status), "  Open cases", gaps or "none")
    paths = [PROJECT / "README.md", PROJECT / "tests/Fixtures/README.md", *DOCS.glob("*.md")]
    headings = {}
    links = 0
    for source in paths:
        for url in re.findall(r"\]\(([^)\n]+)\)", source.read_text(encoding="utf-8")):
            if "://" in url:
                continue
            link, _, anchor = url.partition("#")
            path = (source.parent / unquote(link)).resolve() if link else source
            require(path.is_relative_to(PROJECT) and path.exists(), "Broken link in " + source.name + " to " + url)
            if anchor and path.suffix.lower() == ".md":
                if path not in headings:
                    titles = re.findall(r"^#{1,6} +(.+)$", path.read_text(encoding="utf-8-sig"), re.M)
                    headings[path] = {re.sub(r"[^\w-]", "", title.strip().lower().replace(" ", "-"))
                                      for title in titles}
                require(unquote(anchor) in headings[path], "Broken heading link in " + source.name + " to " + url)
            links += 1
    print("PASS", links, "local links and coverage of 20 requirements across 32 cases")


def verify_timings(results):
    expected = {"windows-normal", "windows-software", "debian-remote-4096"}
    expected.update(f"{os}-{desktop}-{ram}" for os, desktop in MATRIX for ram in (4096, 8192))
    require(set(results) == expected, "Missing benchmark system")
    passed = total = 0
    for label, entry in results.items():
        normal, large = entry["12MP"]["summary"], entry["48MP"]["summary"]
        for size, count in (("12MP", 20), ("48MP", 1)):
            measurement = entry[size]
            for key in ("jpeg", "first"):
                samples = measurement["samples"][key]
                require(len(samples) == count and p95(samples) == measurement["summary"][key + "Ms"],
                        f"{label} {size} {key} sample mismatch")
            if "remote" in label:
                require(measurement["summary"]["changedScreens"] >= 5, "VNC viewer did not receive changes")
        raw = entry["12MP"]["samples"]
        for key, field, count in (("launch", "launchMs", 30), ("working", "interactiveMs", 20),
                                  ("final", "settledMs", 20), ("frameTime", "frameIntervalMs", 241)):
            require(len(raw[key]) == count and p95(raw[key]) == normal[field], f"{label} {key} timing mismatch")
        rate = round(100 * sum(t <= 16.7 for t in raw["frameTime"]) / len(raw["frameTime"]), 2)
        require(rate == normal["within16_7Percent"] and normal["idle"]["seconds"] >= 60, label + " frame or idle data")
        require(normal["cycles"]["cachedPixelsAfterClose"] == 0 and len(raw["cycles"]) == 10, label + " cycles")
        goals = dict(launch=normal["launchMs"] <= 2000, firstPreview=normal["firstMs"] <= 1500,
                     interactive=normal["interactiveMs"] <= 100, settled=normal["settledMs"] <= 300,
                     panZoom=rate >= 95, jpeg=normal["jpegMs"] <= 3000,
                     idleMemory=normal["idle"]["endMiB"] <= 180, idleCpu=normal["idle"]["cpuPercent"] < 1,
                     jpegMemory12MP=normal["peakThroughJpegMiB"] <= 400, jpegMemory48MP=large["peakThroughJpegMiB"] <= 750)
        require(goals == entry["withinInitialTargets"], label + " inconsistent target summary")
        passed += sum(goals.values())
        total += len(goals)
        print(label, "missed goals", ", ".join(name for name, ok in goals.items() if not ok) or "none")
    notes = (DOCS / "Release-notes.md").read_text(encoding="utf-8")
    require(f"met {passed} of the {total} [performance targets]" in notes, "Release notes timing summary")
    print("PASS release notes match", passed, "of", total, "timing and resource goals")


def verify_fields(values):
    require(len(values) == 2 and all(0 <= v["focusedMs"] < v["submittedMs"] for v in values),
            "Incomplete File path focus or submission evidence")


def verify_dialogs(dialogs):
    verify_fields(dialogs["fieldTiming"])
    pixels = dialogs["nativeRotation"]
    require(pixels["pixels"] == 23040 and pixels["maxAlphaError"] == 0 and
            0 <= pixels["maxPremultipliedColorError"] <= 1 and
            "direct Save dialog and independently read Unicode project text" in dialogs["directTextEntry"],
            "File dialogs and rotated export")


def verify_host_samples(benchmarks):
    report = (DOCS / "Performance.md").read_text(encoding="utf-8")
    for name, item in benchmarks.items():
        host = item["host"]
        windows = name.startswith("windows-")
        require(set(host) == ({"12MP", "48MP", "launch"} if windows else {"12MP", "48MP"}),
                name + " host load coverage")
        for kind, measurement in host.items():
            samples = measurement["samples"]
            cpu = samples["cpuPercent"]
            n = len(cpu)
            require(n >= (60 if kind == "12MP" else 1) and n == len(samples["availableMiB"]) ==
                    len(samples["commitHeadroomMiB"]) and all(0 <= v <= 100 for v in cpu)
                    and min(samples["availableMiB"]) == measurement["minimumAvailableMiB"] >= 0
                    and min(samples["commitHeadroomMiB"]) >= 0
                    and round(mean(cpu), 3) == measurement["meanCpu"] and p95(cpu) == measurement["p95Cpu"],
                    name + " invalid aggregate host sample " + kind)
        a, b = host["12MP"], host["48MP"]
        launch = f"{host['launch']['meanCpu']:.1f}%" if windows else "Included"
        line = (f"| {name} | {launch} | {a['meanCpu']:.1f}% | {a['p95Cpu']:.1f}% | "
                f"{a['minimumAvailableMiB']:.0f} | {b['meanCpu']:.1f}% |")
        require(report.count(line) == 1, "Incorrect aggregate load table for " + name)
    print("PASS aggregate host CPU and memory for both Windows launch series and 22 image workloads")


def verify_reader_tables(windows):
    """Compare all printed dialog outcomes, including unfinished trials, with the log summaries."""
    report = (DOCS / "Validation.md").read_text(encoding="utf-8")
    section = report.partition("## Screen reader results")[2].split("\n## ")[0]
    visible = []
    for line in section.splitlines():
        if line.startswith(("| Default |", "| Software |")):
            visible.append(tuple(cell.strip() for cell in line.strip("|").split("|")))
    direct, native, controls = [], [], []
    completed = 0
    for key, title in (("normal", "Default"), ("software", "Software")):
        reader = windows[key]["screenReader"]
        for method in ("invoke", "enter"):
            fields = reader["directPaths"][method]["fieldTiming"]
            focus = " / ".join(str(field["focusedMs"]) for field in fields)
            direct.append((title, method.capitalize(), focus + " ms", "11 + 3", "Pass"))
            reference = reader["nativeControls"][method]["readerPickerTiming"]
            opened, saved = (f"{p['dismissedMs']:,}" for p in reference)
            controls.append((title, method.capitalize(), opened, saved, "Pass"))
        trials = [("Invoke", reader["primary"]), ("Enter", reader["enterButtonRun"])]
        trials.extend((f"Extra {i}", item) for i, item in enumerate(reader.get("additionalRuns", []), 1))
        for method, item in trials:
            outcome = item["outcome"]
            if outcome == "completed":
                completed += 1
                opened, saved = (f"{p['dismissedMs']:,}" for p in item["readerPickerTiming"])
                native.append((title, method, opened, saved, "Pass"))
            else:
                opened = f"{item['openTiming']['dismissedMs']:,}" if "openTiming" in item else "—"
                native.append((title, method, opened, "—", outcome.capitalize()))
    require(visible == direct + native + controls and f"**{completed} of {len(native)}** NVDA runs" in section,
            "Screen reader outcomes or dialog times differ from the recorded trials")
    print("PASS all", len(visible), "Windows reader and control observations in the report")


def verify_reader(label, evidence):
    logs = [evidence["primary"], evidence["enterButtonRun"], *evidence.get("additionalRuns", [])]
    interrupted = 0
    for number, record in enumerate(logs):
        is_enter = number == 1
        button_count = {"completed": 16, "open dialog not observed within 32 seconds": 1,
                        "export field could not be verified": 13,
                        "runner interrupted after adding a shape": 5 if number >= 2 else None}.get(record["outcome"])
        require(button_count is not None and (record.get("buttonsActivatedByEnter") == button_count
                 if is_enter else "buttonsActivatedByEnter" not in record) and
                all(check["elapsedMs"] >= 3000 and check["hidden"] >= 0 and check["visible"] >= 0 and
                    isinstance(check["ownerEnabled"], bool) for check in record["dialogChecks"]),
                "Missing keyboard or native picker details")
        if record["outcome"] == "open dialog not observed within 32 seconds":
            require("nvdaUtteranceMatches" not in record and "readerPickerTiming" not in record and
                    not record["pickerOnEditorThread"] and len(record["dialogChecks"]) >= 3 and
                    record["dialogChecks"][-1]["elapsedMs"] >= 24000, "Incomplete native picker timeout")
            interrupted += 1
        elif record["outcome"] in ("export field could not be verified", "runner interrupted after adding a shape"):
            timing = record["openTiming"]
            require(len(record["pickerOnEditorThread"]) == 1 and 0 < timing["submitMs"] <= timing["dismissedMs"]
                    and "nvdaUtteranceMatches" not in record and "readerPickerTiming" not in record,
                    "Incomplete native workflow after Open")
            interrupted += 1
        else:
            require(record["outcome"] == "completed" and len(record["pickerOnEditorThread"]) == 2 and
                    all(isinstance(same, bool) for same in record["pickerOnEditorThread"]) and
                    len(record["readerPickerTiming"]) == 2 and all(0 < p["submitMs"] <= p["dismissedMs"]
                    for p in record["readerPickerTiming"]), "NVDA native file pickers")
    status = "completed" if not interrupted else "incomplete" if interrupted == len(logs) else "intermittent"
    stopped = sum(r["outcome"] == "runner interrupted after adding a shape" for r in logs)
    require(evidence["status"] == status and (not interrupted or len(logs) - stopped >= 4),
            "Incorrect overall native picker status")
    if interrupted:
        report = (DOCS / "Validation.md").read_text(encoding="utf-8")
        require(re.search(r"^\| AT-26 \| [^|]+ \| (Partial|Fail) \|", report, re.M), "NVDA interruption must remain open")
        print("PARTIAL NVDA", label, interrupted, "interrupted of", len(logs), "native tests")
    trials = evidence["directPaths"]
    require(set(trials) == {"invoke", "enter"}, "Missing NVDA direct path test")
    for method, record in trials.items():
        require(record["outcome"] == "completed" and tuple(record["pathAnnouncements"]) == PATH_SPEECH
                and record.get("buttonsActivatedByEnter") == (19 if method == "enter" else None)
                and "readerPickerTiming" not in record, "NVDA accessible path controls")
        verify_fields(record["fieldTiming"])
        logs.append(record)
    require(all(r["uiAutomationClient"] == "MTA" and re.fullmatch(r"[a-f0-9]{64}", r["logSha256"]) for r in logs)
            and len(set(r["logSha256"] for r in logs)) == len(logs), "Reader test identities")
    require(all(r["nvdaUtteranceMatches"] == 11 and r["matchingSpeechLines"] >= 11
                for r in logs if r["outcome"] == "completed"), "Missing reader announcements")
    controls = evidence["nativeControls"]
    require(set(controls) == {"invoke", "enter"}, "No reader-free comparison")
    for kind, record in controls.items():
        require(record["outcome"] == "completed" and record["uiAutomationClient"] == "MTA"
                and len(record["pickerOnEditorThread"]) == 2
                and all(isinstance(on_editor, bool) for on_editor in record["pickerOnEditorThread"])
                and record.get("buttonsActivatedByEnter") == (16 if kind == "enter" else None)
                and record["readerRunning"] is False and len(record["readerPickerTiming"]) == 2
                and all(0 < p["submitMs"] <= p["dismissedMs"] for p in record["readerPickerTiming"])
                and "nvdaUtteranceMatches" not in record
                and re.fullmatch(r"[a-f0-9]{64}", record["logSha256"]), "Reader-free workflow")
    require(len({r["logSha256"] for r in [*logs, *controls.values()]}) == len(logs) + 2, "Duplicate control run")
    print("PASS Windows", label, "native dialogs without NVDA using Invoke and Enter")
    print("PASS NVDA", label, "typed path workflows, 19 keyboard activations, 11 standard and 3 path announcements")


def verify_interactions(label, mode):
    history = mode["interactionHistory"]
    records = history["completedRuns"]
    ids = [record["logSha256"] for record in records]
    require("Windows finished loading Home and reopened both recovery drafts before cleanup" in mode["controls"]
            and len(records) >= 1 and all(r["reopenedDrafts"] == 2 and r["exitCode"] == 0 for r in records),
            "Incomplete Windows recovery and shutdown checks")
    if previous := history.get("firstAttempt"):
        ids.append(previous["logSha256"])
        require(len(records) >= 2 and previous["outcome"] in (
                "test profile cleanup failed after seven interaction checks",
                "seven interaction checks completed before the additional recovery check"),
                "Missing original interaction check")
        if previous["outcome"].startswith("test profile cleanup failed"):
            print("Windows", label, "first test cleanup failed after the interaction checks")
    require(all(re.fullmatch(r"[a-f0-9]{64}", digest) for digest in ids) and len(ids) == len(set(ids)),
            "Windows recovery run identities")
    print("PASS Windows", label, len(records), "independent clean exits after checking both drafts")


def verify_coverage(data):
    prose = (DOCS / "Validation.md").read_text(encoding="utf-8").partition("## Automated coverage")[2].split("\n## ")[0]
    rows = []
    for line in prose.replace("**", "").splitlines():
        if match := re.fullmatch(r"\| [^|]+ \| (\d+) \| (\d+) \|", line):
            rows.append(tuple(map(int, match.groups())))
    order = ("engine", "roundtrip", "desktop", "workflow", "recoveryInteraction", "accessibility")
    require(len(rows) == len(order) + 1, "Incomplete assertion table")
    for label, platform in {"windows": data["windows"], **data["linux"]}.items():
        results = platform["assertions"]
        counts = [results[key] for key in order]
        column = int(label != "windows")
        require(set(order) == set(results) and [row[column] for row in rows] == counts + [sum(counts)],
                "Assertion counts do not match the report for " + label)
        for kind in ("previewPixels", "nativePixels"):
            pixels = platform[kind]
            require(pixels["errors"] == 0 and f'{pixels["pixels"]:,}' in prose, label + " pixel validation")
        triggers = platform["testGroups"]["test"] if column else platform["testGroups"]
        require(PATH_CHECK.removeprefix("PASS ") in triggers, "Missing direct file path workflow for " + label)
        if column:
            require(platform["orcaUtteranceMatches"] == 9 and
                    tuple(platform["directPaths"]["pathAnnouncements"]) == PATH_SPEECH and
                    platform["directPaths"]["focusedPastes"] == 4 and
                    "Orca path entry, bilingual filenames, rotated PNG, project reopen and original protection"
                    in platform["testGroups"]["paths"], "Incomplete screen reader results for " + label)
            if repeated := platform.get("workflowRecheck"):
                require(re.fullmatch(r"[a-f0-9]{64}", repeated["logSha256"])
                        and repeated["assertions"] == {k: results[k] for k in
                                ("engine", "desktop", "workflow", "accessibility")},
                        "Linux close workflow recheck " + label)
            drops = platform["dropHistory"]
            verified = drops["completedRuns"]
            identities = [r["logSha256"] for r in verified]
            require(verified and any(r["waitedForSourceEvents"] for r in verified)
                    and all(r["offeredFiles"] == [2, 1] and r["passed"] == len(platform["testGroups"]["ui"]) >= 9
                            for r in verified), "Missing GTK handoff in " + label)
            if "firstAttempt" in drops:
                identities.append(drops["firstAttempt"]["logSha256"])
                require(drops["firstAttempt"]["outcome"] == "no single-file offer logged before timeout"
                        and len(verified) >= 2 and all(r["waitedForSourceEvents"] for r in verified),
                        "Incomplete drag-and-drop history")
                print(label, "first single-file offer missing, two complete fresh runs")
            require(len(identities) == len(set(identities)) and
                    all(re.fullmatch(r"[a-f0-9]{64}", h) for h in identities), "Drop log identities")
            if "displayHistory" in platform:
                history = platform["displayHistory"]
                runs = history["completedRuns"]
                identifiers = [history["firstAttempt"]["logSha256"], *(run["logSha256"] for run in runs)]
                require(history["firstAttempt"]["outcome"] == "X11 display unavailable at launch"
                        and [run["connectionCheckedAtLaunch"] for run in runs] == [False, True, True]
                        and all(run["passed"] == len(platform["testGroups"]["ui"]) >= 9 for run in runs)
                        and len(set(identifiers)) == 4 and all(re.fullmatch(r"[a-f0-9]{64}", h) for h in identifiers),
                        "Incomplete desktop connection history")
                print(label, "first display connection failed, three complete fresh runs")
        require(all(r["reachable"] == 0 for r in platform["recoveryLifetime"].values()), "Detached recovery cards")
        print(label, sum(counts), "checks")


def verify_startup(trial):
    def samples(entry):
        values = entry["launchesMs"]
        require(len(values) == 30 and abs(median(values) - entry["medianMs"]) < 0.00001 and
                p95(values) == entry["p95Ms"], "Startup trial summary")
        return values

    require(set(trial["pairedLaunches"]) == {"default", "software"}, "Expected both graphics modes")
    for pair in trial["pairedLaunches"].values():
        earlier, compiled = samples(pair["earlier"]), samples(pair["readyToRun"])
        require(sum(a > b for a, b in zip(earlier, compiled, strict=True)) == pair["fasterPairs"], "Startup pairs")
    for trial_run in trial["earlierBuildBusyHostLaunches"].values():
        samples(trial_run)
    print("PASS development startup comparison and busy-host series")


def verify_launch_rechecks(current, benchmarks):
    evidence = json.loads((DOCS / "Results/StartupRechecks.json").read_text(encoding="utf-8"))
    require(evidence["version"] == "1.0.0" and evidence["session"] == "ubuntu-xwayland-4096" and
            evidence["linuxArchiveSha256"] == current, "Startup recheck context")
    original = benchmarks[evidence["session"]]["12MP"]["samples"]["launch"]
    require(evidence["primaryLaunchMs"] == original and len(evidence["runs"]) == 2 and
            len({run["logSha256"] for run in evidence["runs"]}) == 2, "Separate launch rechecks")
    report = (DOCS / "Performance.md").read_text(encoding="utf-8")
    for i, run in enumerate(evidence["runs"], 1):
        times = run["launchMs"]
        children = run["childProcesses"]
        load = run["hostCpuPercent"]
        require(re.fullmatch(r"[a-f0-9]{64}", run["logSha256"]) and len(times) == len(children) == 30 and
                all(0 < n < 40000 for n in times) and len(load) > 15 and all(0 <= n <= 100 for n in load),
                "Startup recheck observations")
        require(all(child["index"] == n and child["cpuMs"] > 0 and child["majorFaults"] >= 0 and
                    child["involuntarySwitches"] >= 0 for n, child in enumerate(children, 1)),
                "Startup recheck child processes")
        line = (f"| Recheck {i} | {median(times):.1f} | {p95(times):.1f} | {sum(n > 2000 for n in times)} | "
                f"{mean(load):.1f}% | {p95([r['cpuMs'] for r in children]):.1f} |")
        require(report.count(line) == 1, "Incorrect startup recheck table")
    print("PASS original Linux launch series and two additional 30-launch samples")


def verify_remote_trials(previous, current):
    trial = json.loads((DOCS / "Results/RemoteComparison.json").read_text(encoding="utf-8"))
    require(trial["version"] == "1.0.0" and trial["commonFiles"] == 236 and
            trial["archiveSha256"] == {"previous": previous, "current": current},
            "Remote comparison versions")
    runs = trial["runs"]
    require([row["build"] for row in runs] == ["previous", "current", "current", "previous"] and
            len(set(row["guestLogSha256"] for row in runs)) == 4, "Remote run order or duplicate observations")
    report = (DOCS / "Performance.md").read_text(encoding="utf-8")
    for i, row in enumerate(runs, 1):
        raw, summary = row["samples"], row["summary"]
        load = row["hostCpuPercent"]
        require(len(load) > 60 and all(0 <= n <= 100 for n in load) and p95(load) == row["hostCpuP95"]
                and re.fullmatch(r"[0-9a-f]{64}", row["guestLogSha256"]), "Remote comparison host data")
        for key, metric, count in (("working", "interactiveMs", 20), ("final", "settledMs", 20),
                                   ("frameTime", "frameIntervalMs", 241), ("idleIntervals", "idleIntervalMs", 241),
                                   ("jpeg", "jpegMs", 20), ("launch", "launchMs", 30)):
            require(len(raw[key]) == count and p95(raw[key]) == summary[metric], "Remote comparison " + key)
        rate = round(100 * sum(value <= 16.7 for value in raw["frameTime"]) / len(raw["frameTime"]), 2)
        require(rate == summary["within16_7Percent"] and p95(raw["drawTime"]) == summary["drawMs"]
                and summary["backend"] == "Skia CPU" and summary["changedScreens"] >= 5
                and summary["cycles"]["cachedPixelsAfterClose"] == 0, "Remote comparison display evidence")
        label = "System default" if row["build"] == "previous" else "256 KiB"
        line = (f"| {i} | {label} | {mean(load):.1f}% | {summary['launchMs']:.1f} | "
                f"{summary['interactiveMs']:.1f} | {summary['settledMs']:.1f} | {summary['jpegMs']:.1f} | "
                f"{rate:.2f}% | {summary['peakThroughJpegMiB']:.1f} | "
                f"{summary['changedScreens']} |")
        require(report.count(line) == 1, "Remote comparison row " + str(i))
    print("PASS four remote trials, matching package identities, timing summaries, viewer counts and host load")


def verify_linux_trials(packages):
    trial = json.loads((DOCS / "Results/LinuxMemoryComparison.json").read_text(encoding="utf-8"))
    current = packages["ImageEditor-1.0.0-linux-x64.tar.gz"]["sha256"]
    require(trial["finalLinuxArchiveSha256"] == current and
            re.fullmatch(r"[0-9a-f]{64}", trial["earlierLinuxArchiveSha256"]) and
            trial["earlierLinuxArchiveSha256"] != current, "Linux allocator comparison versions")
    verify_remote_trials(trial["earlierLinuxArchiveSha256"], current)
    launcher = (PROJECT / "packaging/start-linux.sh").read_text(encoding="utf-8")
    require(f'export MALLOC_MMAP_THRESHOLD_={trial["shippedThresholdBytes"]}\n' in launcher,
            "Linux memory setting differs from trial report")
    series = trial["earlierTrials"]
    require(len(series) == 3 and {s["thresholdBytes"] for s in series} == {None, 131072, 262144},
            "Missing Linux comparison case")
    for row in series:
        require(len(row["afterCloseMiB"]) == 50 and row["maxCachedBytesAfterClose"] == 0 and
                len(row["jpegMs"]) == 20 and p95(row["jpegMs"]) == row["jpegP95Ms"] and
                row["peakMiB"] >= max(max(row["afterCloseMiB"]), row["peakThroughJpegMiB"]),
                "Linux allocation trial counts or timings")
    previous = trial["earlierProcess"]
    require(len(previous["peakMiB"]) == len(previous["afterCloseMiB"]) == 500 and
            sorted(previous["peakMiB"]) == previous["peakMiB"] and
            all(p >= c for p, c in zip(previous["peakMiB"], previous["afterCloseMiB"], strict=True)) and
            previous["maxCachedBytesAfterClose"] == 0 and
            [x["cycle"] for x in previous["allocationSnapshots"]] == [1, *range(10, 501, 10)],
            "Earlier Linux diagnostic series")
    print("PASS Linux allocation comparison, three settings and 500 earlier closes")


def release_sizes(packages):
    """Keep the original benchmark inputs separate from the later Linux packages."""
    archive = "ImageEditor-1.0.0-linux-x64.tar.gz"
    linux = packages[archive]
    labels = {"Windows setup": "ImageEditor-Setup.exe", "Linux tar.gz": archive,
              "Windows ZIP (local build)": "ImageEditor-1.0.0-win-x64.zip"}
    sizes = {label: (packages[name]["downloadBytes"], packages[name]["payloadBytes"])
             for label, name in labels.items()}
    published = {name: packages[name]["sha256"] for name in ("ImageEditor-Setup.exe", archive)}
    base = "https://github.com/OsamaRadwan/image-editor/releases/download/v1.0.0/"
    for label, folder, record, name, runs in (
        ("Linux DEB", "debian", "DebianPackage.json", "image-editor_1.0.0_amd64.deb", 4),
        ("Linux RPM", "rpm", "RpmPackage.json", "image-editor-1.0.0-1.x86_64.rpm", 2),
        ("Linux AppImage", "appimage", "AppImage.json", "ImageEditor-1.0.0-x86_64.AppImage", 7),
    ):
        info = json.loads((DOCS / "Results" / record).read_text(encoding="utf-8"))
        require(info["version"] == "1.0.0" and info["package"] == name and info["publicAsset"] == base + name
                and info["applicationSource"] == archive and info["applicationSha256"] == linux["sha256"]
                and info["applicationFilesCompared"] == linux["payloadFiles"]
                and re.fullmatch("[a-f0-9]{64}", info["sha256"]) and 0 < info["downloadBytes"] <= 100 * 2**20,
                label + " release record")
        cases = info["cases"]
        require(len(cases) == len({c["logSha256"] for c in cases}) == runs
                and all(c["result"] == "Pass" for c in cases), label + " desktop test results")
        directory = DISTRIBUTION / folder
        if directory.exists():
            file = directory / name
            require(file.is_file() and file.stat().st_size == info["downloadBytes"] and sha(file) == info["sha256"],
                    "Different or missing package " + name)
            sums = (directory / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines()
            require(sums == [info["sha256"] + "  " + name], label + " package checksum file")
            print("PASS local package", name)
        published[name] = info["sha256"]
        sizes[label] = (info["downloadBytes"], linux["payloadBytes"])
    lines = (DOCS / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines()
    require(sorted(lines) == sorted(digest + "  " + name for name, digest in published.items()),
            "Public download checksums")
    for path in (PROJECT / "README.md", DOCS / "Release-notes.md"):
        text = path.read_text(encoding="utf-8")
        require(all("](" + base + name + ")" in text for name in published), path.name + " download links")
    print("PASS all five published checksums, download links and Linux package records")
    return sizes


def verify_tables(packages, benchmarks, endurance):
    """Keep the readable results in sync with the measured releases."""
    rows = {}
    for line in (DOCS / "Performance.md").read_text(encoding="utf-8").splitlines():
        if line.startswith("| ") and line.endswith(" |"):
            label, *fields = [item.strip(" *%") for item in line[1:-1].split("|")]
            rows.setdefault(label, []).append(fields)
    for label, values in release_sizes(packages).items():
        sizes = [f"{value / 2**20:.2f} MiB" for value in values]
        require(rows.get(label) == [[*sizes, "Pass"]], label + " sizes in report")

    def compare(label, index, values, decimals):
        cells = rows[label][index]
        require(len(cells) == len(values) == len(decimals), label + " number of results")
        for i, (shown, actual, places) in enumerate(zip(cells, values, decimals, strict=True)):
            require(abs(float(shown) - actual) <= 0.5 * 10 ** (-places) + 1e-8,
                    f"{label} table {index + 1} column {i + 1} differs from measured data")
        return len(values)

    count = 0
    labels = {"windows-normal": "Windows GPU", "windows-software": "Windows CPU",
              "debian-remote-4096": "Debian VNC · 4 GiB"}
    for os, session in MATRIX:
        for ram in (4, 8):
            platform = "X11" if session == "x11" else "XWayland"
            labels[f"{os}-{session}-{ram * 1024}"] = f"{os.title()} {platform} · {ram} GiB"
    for key, label in labels.items():
        a, b = (benchmarks[key][size]["summary"] for size in ("12MP", "48MP"))
        idle, cycles = a["idle"], a["cycles"]
        require(len(rows.get(label, [])) == 5, "Expected five performance rows for " + label)
        count += compare(label, 0, [a[k] for k in ("launchMs", "firstMs", "interactiveMs", "settledMs", "jpegMs")],
                         [1] * 5)
        count += compare(label, 1, [idle["startMiB"], idle["endMiB"], idle["cpuPercent"],
                                   a["peakThroughJpegMiB"], b["peakThroughJpegMiB"]], [1, 1, 4, 1, 1])
        count += compare(label, 2, [a[k] for k in ("within16_7Percent", "idleWithin16_7Percent",
                         "frameIntervalMs", "idleIntervalMs", "drawMs", "renderThreadMs", "renderIntervalMs")], [2] * 7)
        count += compare(label, 3, [a["pngMs"], a["peakThroughPngMiB"], a["nativeCropMs"], b["firstMs"], b["jpegMs"]],
                         [1] * 5)
        count += compare(label, 4, [cycles[k] for k in ("count", "firstCloseMiB", "lastCloseMiB", "peakMiB",
                                                       "cachedPixelsAfterClose")], [0, 1, 1, 1, 0])
    session = endurance["ubuntu-xwayland-8192-500"]
    for start in range(0, 500, 50):
        block = session["observations"][start:start + 50]
        # The extra sample after the first close precedes the ten-cycle snapshots.
        snaps = session["allocationSnapshots"][start // 10 + 1:start // 10 + 6]
        label = f"{start + 1}–{start + 50}"
        require(len(rows.get(label, [])) == 1 and len(snaps) == 5, "Allocator interval " + label)
        values = [mean(r["closeMiB"] for r in block), max(r["peakMiB"] for r in block),
                  mean(r["arenaBytes"] - r["freeBytes"] for r in snaps) / 2**20]
        for field in ("freeBytes", "mappedBytes", "gcCommittedBytes", "anonymousKiB"):
            values.append(mean(r[field] for r in snaps) / (1024 if field.endswith("KiB") else 2**20))
        count += compare(label, 0, values, [1] * 7)
    print("PASS download sizes and", count, "displayed measurements against the records")


def verify_comparison_context(current, spec, windows):
    """Only the archived build was measured in the controlled launcher comparisons."""
    path = DOCS / "Results/BeforePathEntry"
    earlier = {}
    for title in ("Validation", "Benchmarks", "Endurance", "JpegProfile"):
        record = json.loads((path / (title + ".json")).read_text(encoding="utf-8"))
        require(record["version"] == "1.0.0" and record["specificationSha256"] == spec,
                "Wrong comparison specification")
        if not earlier:
            packages, manifest = record["packages"], record["windowsManifestSha256"]
        require(record["packages"] == packages and record["windowsManifestSha256"] == manifest,
                "Mixed builds in archived comparison data")
        earlier[title] = record["results"]
    linux = "ImageEditor-1.0.0-linux-x64.tar.gz"
    require(manifest != windows and packages[linux]["sha256"] != current[linux]["sha256"]
            and earlier["Validation"]["windows"]["reproduced"]["Windows/build.json"] == manifest
            and earlier["Validation"]["windows"]["reproduced"][linux] == packages[linux]["sha256"],
            "Unexpected historical build")
    verify_linux_trials(packages)
    verify_launch_rechecks(packages[linux]["sha256"], earlier["Benchmarks"])
    trial = json.loads((DOCS / "Results/StartupComparison.json").read_text(encoding="utf-8"))
    require(trial["finalWindowsManifestSha256"] == manifest, "Unexpected startup comparison context")
    verify_startup(trial)
    previous = earlier["Endurance"]["ubuntu-xwayland-8192-500"]["observations"]
    require(len(previous) == 500 and all(row["cachedBytes"] == 0 for row in previous),
            "Missing earlier allocation comparison")
    print("PASS earlier performance comparisons are distinct from both current platform packages")


def verify_preview_timing(digest):
    from Linux.compare_previews import check_record

    record = json.loads((DOCS / "Results/PreviewTiming.json").read_text(encoding="utf-8"))
    runs = check_record(record, digest)
    report = (DOCS / "Performance.md").read_text(encoding="utf-8")
    section = report.partition("### Linux preview timing")[2].partition("\n### ")[0]
    table = [[cell.strip() for cell in line[1:-1].split("|")] for line in section.splitlines()
             if re.match(r"^\| \d+ \|", line)]
    require(len(table) == len(runs), "Missing diagnostic runs in preview table")
    for i, (row, run) in enumerate(zip(table, runs, strict=True), 1):
        desktop = "Ubuntu XWayland" if run["os"] == "ubuntu" else "Debian VNC"
        name = f"{desktop} · {run['ramMiB'] // 1024} GiB"
        summary = run["summary"]
        numbers = [f"{summary[k]:.1f}" for k in ("setterP95", "drawP95", "waitP95", "callbackP95", "settledCallbackP95")]
        require(row == [str(i), name, f"{mean(run['hostCpuPercent']):.1f}%", *numbers, str(summary["above100"]),
                        f"{run['jpegP95']:.1f}"],
                "Preview table differs from the raw measurements")
    print("PASS all six preview timing rows")


def verify_frames(manifest):
    """Verify the follow-up separately so it cannot replace a primary benchmark."""
    from Windows.frame_profile import check_record, summarize_groups

    record = json.loads((DOCS / "Results/FrameProfile.json").read_text(encoding="utf-8"))
    entries = check_record(record, manifest)
    report = (DOCS / "Performance.md").read_text(encoding="utf-8")
    section = report.partition("### Windows frame comparison")[2].partition("\n### ")[0]
    expected = []
    for mode, mb, software, cpu, move, still, frame, draw, render in summarize_groups(entries):
        expected.append([mode, str(mb), "Software" if software else "Default", f"{cpu:.1f}%",
                         f"{move:.2f}%", f"{still:.2f}%", f"{frame:.2f}", f"{draw:.2f}", f"{render:.2f}"])
    actual = [[cell.strip() for cell in line[1:-1].split("|")] for line in section.splitlines()
              if line.startswith(("| LowLatency", "| DirectComposition", "| RedirectionSurface"))]
    require(expected == actual, "Frame comparison table differs from the measured runs")
    print("PASS Windows frame comparison table for all five settings")


def verify_records():
    payloads = artifacts()
    require(len(payloads) == 3 and all(p["payloadFiles"] == (238 if file.endswith(".tar.gz") else 237)
                                      and p["downloadBytes"] <= 100 * 1048576
                                      for file, p in payloads.items()), "Unexpected delivery sizes")
    win = sha(DISTRIBUTION / "Windows/build.json")
    spec = sha(DOCS / "Specification.md")
    data = {}
    for title in ("Validation", "Benchmarks", "JpegProfile", "Endurance"):
        record = json.loads((DOCS / "Results" / (title + ".json")).read_text(encoding="utf-8"))
        require(record["version"] == "1.0.0" and record["specificationSha256"] == spec and
                record["windowsManifestSha256"] == win and record["packages"] == payloads,
                title + " is from a different version, specification or package set")
        data[title] = record["results"]
    verify_comparison_context(payloads, spec, win)
    validation = data["Validation"]
    require(set(validation["linux"]) == {a + "-" + b for a, b in MATRIX}, "Incomplete Linux sessions")
    verify_coverage(validation)
    probes = {name: info["delayedDesktop"] for name, info in validation["linux"].items()
              if "delayedDesktop" in info}
    if probes:
        require(set(probes) == {"ubuntu-xwayland", "debian-xwayland"} and
                len({p["logSha256"] for p in probes.values()}) == 2 and
                all(1 <= p["additionalChecks"] <= 25 and p["projectsOpened"] == 2
                    and re.fullmatch(r"[a-f0-9]{64}", p["logSha256"]) for p in probes.values()),
                "Delayed desktop results")
        print("PASS two delayed desktops, two packaged projects each")
    transfers = validation["windows"]["projectDigests"]
    require(validation["windows"]["crossPlatformChecks"] == len(transfers) == 5
            and transfers["preview"] == sha(PROJECT / "tests/Fixtures/preview-v0.1.imedproj")
            and all(re.fullmatch(r"[a-f0-9]{64}", digest) for digest in transfers.values()),
            "Missing cross-platform results")
    for label, suite in validation["linux"].items():
        require(suite["crossPlatformChecks"] == 2 and suite["projectSha256"] == transfers[label + "-cross"],
                "Incorrect project transfer " + label)
    for mode in ("normal", "software"):
        opened = validation["windows"][mode]["projectsOpened"]
        require(len(opened) == len(transfers) and set(opened) == set(transfers), "Packaged project exchange")
        verify_reader(mode, validation["windows"][mode]["screenReader"])
        verify_interactions(mode, validation["windows"][mode])
        dialogs = validation["windows"][mode]["fileDialogs"]
        verify_dialogs(dialogs)
        require(DPI_CHECK in validation["windows"][mode]["controls"], mode + " Windows scaling check")
    verify_reader_tables(validation["windows"])
    limits = validation["windows"]["setupPathCheck"]
    base = DISTRIBUTION / "Windows"
    longest = max(len(str(p.relative_to(base)).encode("utf-16-le")) // 2 for p in base.rglob("*") if p.is_file())
    require(limits["setupSha256"] == payloads["ImageEditor-Setup.exe"]["sha256"]
            and limits["longestRelativePath"] == longest and limits["existingFilePreserved"] is True
            and limits["acceptedFolder"] == 258 - longest and limits["refusedFolder"] == 259 - longest
            and "Windows lifecycle complete. Private registration targets used throughout."
            in validation["windows"]["installer"], "Incomplete installer boundary or lifecycle results")
    print("PASS setup destination lengths", limits["acceptedFolder"], "accepted and", limits["refusedFolder"],
          "refused without changing existing files")
    packages = validation["windows"]["downloads"]
    kit = validation["windows"]["verificationKit"]
    require(kit["kitSha256"] == sha(PROJECT / "artifacts/ImageEditor-1.0.0-Windows-checks.zip"),
            "Mismatched Windows test kit")
    for kind, filename in (("setup", "ImageEditor-Setup.exe"), ("portable", "ImageEditor-1.0.0-win-x64.zip")):
        require(packages[kind]["sha256"] == payloads[filename]["sha256"], "Wrong Windows download")
        for mode in ("normal", "software"):
            extra = kit["downloads"]
            entry = extra[kind][mode]
            require(extra[kind]["sha256"] == payloads[filename]["sha256"]
                    and entry["displayScale"] > 0 and len(entry["packagedWorkflow"]) == 2
                    and (not extra["offlineRequired"] or not (entry["sdkDetected"] or entry["adapterAvailable"])),
                    "Windows kit package run")
            verify_dialogs(entry["fileDialogs"])
            evidence = packages[kind][mode]
            require(evidence["displayScale"] > 0 and len(evidence["packagedWorkflow"]) == 2, "Packaged test")
            require(not packages["offlineRequired"] or not (evidence["adapterAvailable"] or evidence["sdkDetected"]),
                    "Windows offline result conflicts with the test environment")
    print("PASS both Windows downloads in both modes, offline checks required", packages["offlineRequired"])
    print("PASS standalone kit, four package runs and eight desktop tests, offline checks required",
          kit["downloads"]["offlineRequired"])
    transfers = validation["windows"]["oleInteroperability"]["cases"]
    require(len(transfers) == 8 and all(x["maxAlphaError"] == 0 and x["maxPremultipliedColorError"] <= 1
                                        for x in transfers.values()), "OLE transfer evidence")
    startup = data["Endurance"]["ubuntu-xwayland-8192-200"].get("desktopStartup")
    note = "XWayland was unavailable before the first 200-cycle run"
    require((startup is not None) == (note in (DOCS / "Performance.md").read_text(encoding="utf-8")),
            "The endurance report must identify the same interrupted test as the records")
    if startup is not None:
        require(len(probes) == 2, "Retest the launch on both delayed desktops")
        first, retry = startup["firstAttempt"], startup["completedRun"]
        require(first["outcome"] == "XWayland unavailable before benchmark" and
                first["logSha256"] != retry["logSha256"] and 0 <= retry["additionalChecks"] <= 25 and
                all(re.fullmatch(r"[a-f0-9]{64}", item["logSha256"]) for item in (first, retry)),
                "Invalid endurance desktop startup history")
        print("PASS interrupted desktop startup preserved separately from the 200 completed cycles")
    for label, count in (("windows-200", 200), ("windows-normal", 50), ("ubuntu-xwayland-8192", 50),
                         ("ubuntu-xwayland-8192-200", 200), ("ubuntu-xwayland-8192-500", 500)):
        rows = data["Endurance"][label]["observations"]
        require(len(rows) == count and all(row["cachedBytes"] == 0 and row["cycle"] == i
                                           for i, row in enumerate(rows, 1)), label + " resource evidence")
        if count == 500:
            points = data["Endurance"][label]["allocationSnapshots"]
            require([p["cycle"] for p in points] == [1, *range(10, 501, 10)] and
                    all(0 <= p["freeBytes"] <= p["arenaBytes"] and p["gcCommittedBytes"] > 0 and
                        p["heaps"] > 0 and p["threads"] > 0 and p["anonymousKiB"] > 0 and
                        p["fileKiB"] >= 0 and p["sharedKiB"] >= 0 and p["mappedBytes"] >= 0 for p in points),
                    "Linux memory snapshots")
        if count >= 200:
            require(all(r["privateMiB"] > 0 and r["managedAtLastGcMiB"] > 0 and
                        0 <= r["sliders"] <= r["cycle"] and 0 <= r["cards"] <= r["cycle"]
                        for r in rows), label + " UI and process counters")
        print(label, "cycles", count, "peak MiB", max(r["peakMiB"] for r in rows), "cached bytes at close 0")
    for size in ("12MP", "48MP"):
        profile = data["JpegProfile"][size]
        require(len(profile["pairs"]) == 4, "JPEG profile pairs")
        peaks = {"rows": [], "full": []}
        for pair in profile["pairs"]:
            for field in ("RasterSha256", "JpegSha256"):
                require(pair["first"][field] == pair["second"][field], "JPEG render mismatch")
            for sample in (pair["first"], pair["second"]):
                peaks[sample["Method"]].append(sample["PeakMiB"])
        require(all(len(v) == 4 and median(v) == profile["medianPeakMiB"][k] for k, v in peaks.items()),
                "JPEG profile median")
    verify_timings(data["Benchmarks"])
    verify_host_samples(data["Benchmarks"])
    verify_frames(win)
    verify_preview_timing(payloads["ImageEditor-1.0.0-linux-x64.tar.gz"]["sha256"])
    verify_tables(payloads, data["Benchmarks"], data["Endurance"])
    print("PASS evidence consistency for five public downloads and the local Windows ZIP.")


if __name__ == "__main__":
    acceptance()
    verify_records()
