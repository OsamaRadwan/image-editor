"""Build compact, path-free test records. Incomplete checks stop collection by default.

Run from the solution root with Python 3.11 or later. Reruns write into a separate
folder by default so they do not replace the recorded measurements.
"""
import argparse
import base64
import csv
import hashlib
import json
import math
import re
import tarfile
import zipfile
from pathlib import Path
from statistics import mean

PROJECT = Path(__file__).resolve().parents[1]
DISTRIBUTION = PROJECT / "dist"
DPI_CHECK = "Windows simulated DPI at 100, 150 and 200 percent, zoom, anchored pan, Compare, Cancel and 23040 identical pixels"
MATRIX = [(os, session) for os in ("debian", "ubuntu") for session in ("x11", "xwayland")]
CROSS = "CROSS layoutHeight=181 inkBounds=205,226,597,372 output=800x600"
OPENED = "Desktop startup, image, text, recovery, project and four output modes passed."


def require(condition, description):
    if not condition:
        raise ValueError(description)


def sha(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def artifacts():
    result = {}
    for row in (DISTRIBUTION / "SHA256SUMS.txt").read_text(encoding="utf-8").splitlines():
        digest, name = row.split("  ", 1)
        require(Path(name).name == name and name not in result, "Unexpected package name")
        file = DISTRIBUTION / name
        require(sha(file) == digest, "Package digest " + name)
        item = {"sha256": digest, "downloadBytes": file.stat().st_size}
        if name.endswith(".zip"):
            with zipfile.ZipFile(file) as z:
                sizes = [f.file_size for f in z.infolist()]
        elif name.endswith(".tar.gz"):
            with tarfile.open(file, "r:gz") as tar:
                sizes = [f.size for f in tar if f.isfile()]
        else:
            require(name == "ImageEditor-Setup.exe", name)
            sizes = [f.stat().st_size for f in (DISTRIBUTION / "Windows").rglob("*") if f.is_file()]
        item.update(payloadFiles=len(sizes), payloadBytes=sum(sizes))
        result[name] = item
    require(len(result) == 3, "Three deliverables expected")
    return result


def read(path):
    require(0 < path.stat().st_size < 5_000_000, "Missing or excessively large log " + path.name)
    data = path.read_text(encoding="utf-8-sig", errors="replace")
    require(not re.search(r"^(FAIL |Unhandled exception|Traceback |GUEST-EXIT=[1-9])", data, re.M),
            "Unsuccessful run " + path.name)
    return data


def extract(data, expression, group=1):
    match = re.search(expression, data, re.M)
    require(match is not None, "Missing result " + expression)
    return match[group]


def groups(data):
    # Only record test labels. Never keep source paths, speech, binary transfers,
    # environment variables, temporary identifiers or desktop diagnostic text.
    names = re.findall(r"^PASS ([^\\/\r\n]{1,174})$", data, re.M)
    return list(dict.fromkeys(names))


def checks(data):
    result = {}
    for key, suffix in [("engine", "checks, 0 failed groups"), ("desktop", "desktop checks"),
                        ("workflow", "workflow checks"), ("accessibility", "accessibility and retention checks")]:
        result[key] = int(extract(data, "^([0-9]+) " + suffix + "$"))
    require("PASS clipboard DIBV5 directions=2 alphaModes=2 rejected=25 budget=1" in data, "DIBV5 input validation")
    require("PASS forced process termination" in data and "PASS 12 MP and 48 MP bounded export" in data, "Engine scope")
    return result


def guest(folder, name, run, memory=4096):
    filename = f"{name}-{memory}-{run}-final.log"
    log = read(folder / filename)
    require("GUEST-EXIT=0" in log and f"START-IMAGE-EDITOR-CHECK {run} " in log, filename)
    checksum = extract((DISTRIBUTION / "SHA256SUMS.txt").read_text(), r"^([a-f0-9]{64})  ImageEditor-1\.0\.0-linux-x64\.tar\.gz$")
    require("RELEASE-SHA256 " + checksum in log, "Wrong Linux release in " + filename)
    return log


def desktop(path):
    data = read(path)
    require("WINDOWS-MANIFEST-SHA256 " + sha(DISTRIBUTION / "Windows" / "build.json") in data,
            "Wrong Windows release in " + path.name)
    return data


def compare_pixels(log):
    case = extract(log, r"^PREVIEW-CHECK (.+)$")
    values = {k: int(v) for k, v in re.findall(r"(\w+)=(\d+)", case)}
    require(values["pixels"] == 69216380 and values["renders"] == 77 and values["errors"] == 0
            and values["canceled"] > 0, "Parallel preview parity")
    return values


def compare_native_pixels(log):
    record = extract(log, r"^NATIVE-CHECK (.+)$")
    values = {k: int(v) for k, v in re.findall(r"(\w+)=(\d+)", record)}
    require(values["renders"] == 71 and values["pixels"] == 46639904 and values["errors"] == 0
            and values["canceled"] > 0 and "PASS native JPEG rows and cancellation" in log,
            "Native JPEG render parity, cancellation or truncated input")
    return values


def recovery_lifetime(log):
    result = {}
    for state in ("False", "True"):
        label = "populated" if state == "True" else "empty"
        require(f"DRAFT-CARDS populated={state} detached=20 reachable=0" in log, "Recovery card retention")
        result[label] = {"detached": 20, "reachable": 0}
    require("PASS detached recovery cards and live theme" in log, "Recovery list theme change")
    return result


def windows_transfer(log):
    count = int(extract(log, r"^PASS matched (\d+) release libraries in OLE test$"))
    require(count >= 7, "Windows transfer binary provenance")
    expected = {"to-wpf", "from-v5", "editor-both", "from-png", "dib24", "dib32", "dib8", "dib1"}
    entries = re.findall(r"^PASS Windows OLE process transfer ([a-z0-9-]+) 192x120 max alpha (\d+) "
                         r"max premultiplied color (\d+)$", log, re.M)
    require(len(entries) == len(expected) and {e[0] for e in entries} == expected, "Windows transfer cases")
    require(all(a == "0" and int(c) <= 1 for _, a, c in entries), "Windows transfer pixels")
    return {"matchingReleaseLibraries": count, "pixelsPerTransfer": 192 * 120, "sharedClipboardUsed": False,
            "cases": {case: {"maxAlphaError": int(a), "maxPremultipliedColorError": int(c)} for case, a, c in entries}}


PATH_CHECK = "PASS direct file paths, saved settings, keyboard, RTL, project, export and original protection"
PATH_SPEECH = ("Enter file paths directly", "File path", "Use path")
READER_ACTIONS = ["Open image", "Adjust", "Apply", "Shapes", "Add centered shape", "Undo", "Redo",
                  "Select", "1 · Rectangle", "Compare original", "Return to edited image", "Export",
                  "Choose file", "Done", "Close project", "Keep recovery draft"]


def direct_run(driver):
    require("PASS enabled direct file paths from the View menu" in driver
            and "Native picker" not in driver and "Completed native file chooser" not in driver
            and driver.count("Invoked Use path\n") == 2
            and "UI Automation workflow completed, exit 0." in driver, "Direct path selection")
    times = [{"focusedMs": int(start), "submittedMs": int(end)} for start, end in
             re.findall(r"^Direct path focused at (\d+) ms, submitted at (\d+) ms\.$", driver, re.M)]
    require(len(times) == 2 and all(0 <= t["focusedMs"] < t["submittedMs"] for t in times),
            "Initial File path focus and submission")
    return times


def reader_run(path, index, *, enter=False, direct=False, record_incomplete=False, control=False):
    driver = desktop(path)
    with_reader = "NVDA started with a separate configuration and no system screen-reader flag." in driver
    without_reader = "Control workflow without NVDA." in driver
    require(f"Isolated Windows desktop. Mode Access. Software {index}." in driver
            and with_reader != control and without_reader == control
            and "Private recovery list ready." in driver and "Invoked Open image" in driver
            and "UI Automation client MTA." in driver, "Expected accessibility test and graphics mode")
    record = {"logSha256": sha(path), "uiAutomationClient": "MTA"}
    order = READER_ACTIONS
    if direct:
        order = ["Apply", order[0], "Use path", *order[1:13], "Use path", *order[13:]]
    pressed = re.findall(r"^Pressed Enter on (.+)$", driver, re.M)
    invoked = re.findall(r"^Invoked (.+)$", driver, re.M)
    require(pressed == (invoked if enter else []) and invoked == order[:len(invoked)], "Reader activation order")
    if enter:
        record["buttonsActivatedByEnter"] = len(pressed)
    if not direct:
        probes = re.findall(r"^Picker at (\d+) ms\. Test window enabled=(True|False) "
                            r"hidden dialogs=(\d+) visible dialogs=(\d+)$", driver, re.M)
        record["dialogChecks"] = [{"elapsedMs": int(t), "ownerEnabled": enabled == "True",
                                   "hidden": int(hidden), "visible": int(visible)}
                                  for t, enabled, hidden, visible in probes]
        record["pickerOnEditorThread"] = [v == "True" for v in
                                           re.findall(r"^Native picker on editor thread (True|False)$", driver, re.M)]
        # A timed-out Open is incomplete evidence, even when a later attempt worked.
        if record_incomplete and "No visible app-owned native dialog" in driver:
            require("No native filename field in the app-owned dialog" in driver
                    and "Active editor window Image Editor MainWindow" in driver
                    and invoked == order[:1] and not record["pickerOnEditorThread"]
                    and len(probes) >= 3 and int(probes[-1][0]) >= 24000
                    and not any(text in driver for text in ("Completed native file chooser", "Reader utterances matched",
                                                            "UI Automation workflow completed", "Editor exited")),
                    "Unrecognized failure during picker test")
            return {**record, "outcome": "open dialog not observed within 32 seconds"}
        pickers = [dict(submitMs=int(start), dismissedMs=int(end)) for start, end in
                   re.findall(r"^Native picker submitted at (\d+) ms, dismissed at (\d+) ms\.$", driver, re.M)]
        interruption = path.with_suffix(".interrupted")
        if record_incomplete and interruption.is_file():
            # An external runner reset stopped a follow-up after the shape was added.
            # Bind the manual interruption note to that exact log. Never accept the
            # truncated run as a successful edit, export or speech check.
            require(not enter and re.fullmatch(r"reader-observation[1-9][0-9]*-(normal|software)", path.parent.name)
                    and interruption.read_text(encoding="ascii").strip() == record["logSha256"]
                    and invoked == order[:5] and driver.rstrip().endswith("Invoked Add centered shape")
                    and len(pickers) == len(record["pickerOnEditorThread"]) == 1
                    and pickers[0]["dismissedMs"] >= pickers[0]["submitMs"] > 0
                    and driver.count("Completed native file chooser") == 1
                    and "Accessible editor opened a PNG." in driver and "UIA brightness range and value passed." in driver
                    and not any(s in driver for s in ("Exception", "Reader utterances matched",
                                                      "UI Automation workflow completed", "Editor exited")),
                    "Unexpected interrupted reader log")
            return {**record, "outcome": "runner interrupted after adding a shape", "openTiming": pickers[0]}
        if record_incomplete and "Test dialog did not accept its private path" in driver:
            # The test sent the value but could not read it back. It deliberately
            # never proceeds to submit an unverified path. Count no export here.
            require(invoked == order[:13] and len(pickers) == len(record["pickerOnEditorThread"]) == 1
                    and pickers[0]["dismissedMs"] >= pickers[0]["submitMs"] > 0
                    and driver.count("Completed native file chooser") == 1
                    and "Accessible editor opened a PNG." in driver and "UIA brightness range and value passed." in driver
                    and "at Complete-EditorFileDialog" in driver and "Invoked Choose file" in driver
                    and not any(word in driver for word in ("Reader utterances matched", "UI Automation workflow completed",
                                                             "Independent Windows decode", "Editor exited", "Invoked Done")),
                    "Unexpected native Export interruption")
            return {**record, "outcome": "export field could not be verified", "openTiming": pickers[0]}
        require(len(pickers) == len(record["pickerOnEditorThread"]) == 2
                and all(p["dismissedMs"] >= p["submitMs"] > 0 for p in pickers)
                and driver.count("Completed native file chooser") == 2, "Native picker selection and dismissal")
        record["readerPickerTiming"] = pickers
    else:
        record["fieldTiming"] = direct_run(driver)
        words = re.findall(r"^Path speech verified (.+)$", driver, re.M)
        require(tuple(words) == PATH_SPEECH, "NVDA path label checks")
        record["pathAnnouncements"] = words
    method = "direct path" if direct else "native"
    require(invoked == order and "UIA brightness range and value passed." in driver
            and f"Windows {method} open, edit and export passed. Independent Windows decode and source hash passed." in driver
            and "UI Automation workflow completed, exit 0." in driver, "Accessible file workflow")
    if control:
        require("NVDA announced" not in driver and "Reader utterances matched" not in driver,
                "Expected a reader-free reference")
        return {**record, "outcome": "completed", "readerRunning": False}
    spoken = re.findall(r"^NVDA announced (.+)$", driver, re.M)
    expected = {"slider value 18", "Brightness", "Save project", "Apply", "Export", "Adjust", "Shapes",
                "Rectangle", "Open image", "Compare original", "Close project"}
    # A repeated review of Apply can create more speech log lines than distinct targets.
    lines = int(extract(driver, r"Reader utterances matched (\d+)"))
    require(lines >= len(expected) and len(spoken) == len(expected) and set(spoken) == expected, "NVDA announcements")
    return {**record, "outcome": "completed", "nvdaUtteranceMatches": len(spoken), "matchingSpeechLines": lines}


def reader_evidence(folder, label, index, retests):
    def run(kind, *, enter=False, direct=False):
        name = "Access" + ("Enter" if enter else "") + ("Paths" if direct else "")
        path = folder / f"reader-{kind}-{label}" / f"{name}-{index}.log"
        return reader_run(path, index, enter=enter, direct=direct, record_incomplete=retests and not direct)

    evidence = {"primary": run("windows"), "enterButtonRun": run("enter", enter=True)}
    attempts = list(evidence.values())
    observations = {path.name for path in folder.glob(f"reader-observation*-{label}")}
    if observations:
        require(retests, "Extra NVDA observations require --reader-retests")
        numbers = range(1, len(observations) + 1)
        require(observations == {f"reader-observation{i}-{label}" for i in numbers},
                "Keep consecutive observation folders starting at 1 for " + label)
        extra = [run(f"observation{i}") for i in numbers]
        attempts.extend(extra)
        evidence["additionalRuns"] = extra
    completed = sum(test["outcome"] == "completed" for test in attempts)
    if completed != len(attempts):
        stopped = sum(test["outcome"] == "runner interrupted after adding a shape" for test in attempts)
        require(retests and len(attempts) - stopped >= 4, "Keep the interruption and collect separate native observations")
        # Preserve every attempt, including an entire series with no successful
        # selections. Such a series cannot qualify the native dialog workflow.
        print("PARTIAL NVDA", label, completed, "of", len(attempts), "native file workflows completed.")
    evidence["status"] = ("completed" if completed == len(attempts) else
                          "intermittent" if completed else "incomplete")
    evidence["directPaths"] = {"invoke": run("paths", direct=True),
                               "enter": run("keyboardpaths", enter=True, direct=True)}
    controls = {}
    if any((folder / f"control-{kind}-{label}").exists() for kind in ("invoke", "enter")):
        for kind, file in (("invoke", "Access"), ("enter", "AccessEnter")):
            path = folder / f"control-{kind}-{label}" / f"{file}-{index}.log"
            controls[kind] = reader_run(path, index, enter=kind == "enter", control=True)
        evidence["nativeControls"] = controls
    records = [*attempts, *evidence["directPaths"].values(), *controls.values()]
    require(len({r["logSha256"] for r in records}) == len(records), "Duplicate reader observation")
    return evidence


def windows_files(folder, index):
    direct = desktop(folder / f"TextPaths-{index}.log")
    require(f"Isolated Windows desktop. Mode Text. Software {index}." in direct and
            "PASS native Windows multiline English and Arabic character input" in direct and
            "PASS Windows committed IME character message" in direct and
            "PASS direct Save dialog and independently read Unicode project text" in direct, "Typed project path")
    timing = direct_run(direct)
    native = desktop(folder / f"Files-{index}.log")
    require(f"Isolated Windows desktop. Mode Files. Software {index}." in native and
            "Windows native open, edit and export passed. Independent Windows decode and source hash passed." in native
            and native.count("Completed native file chooser") == 2 and "Invoked Rotate right" in native
            and "UI Automation workflow completed, exit 0." in native, "Windows picker and rotated PNG")
    error = int(extract(native, r"^PASS Windows rotated PNG pixels=23040 alphaError=0 premultipliedError=([01])$"))
    return {"directTextEntry": groups(direct), "fieldTiming": timing, "nativeRotation": {
        "pixels": 23040, "maxAlphaError": 0, "maxPremultipliedColorError": error}}


def linux_paths(log):
    require("ASSIST-EXIT=0" in log and "DONE-PATHS" in log
            and log.count("PASS focused path field accepted an exact pasted value") == 4
            and "PASS Orca path entry, bilingual filenames, rotated PNG, project reopen and original protection" in log,
            "Linux path input, project round trip and PNG verification")
    for label, count in zip(PATH_SPEECH, (1, 4, 4), strict=True):
        require(log.count("HEARD " + label + "\n") == count and "PASS Orca announced " + label in log,
                "Orca path announcements for " + label)
    return {"pathAnnouncements": list(PATH_SPEECH), "focusedPastes": 4}


def packaged_check(data, mode):
    require(f"Isolated Windows desktop. Mode Packaged. Software {mode}." in data and
            "PASS Windows PowerShell verified all 236 package payload hashes." in data and
            "PASS packaged import, bilingual text, zoom, recovery, project and all four export modes." in data,
            "Windows stock PowerShell workflow")
    connected = extract(data, r"^Network adapter available (True|False)\.") == "True"
    sdk = extract(data, r"SDK in common locations (True|False)\.") == "True"
    return {"packagedWorkflow": groups(data),
            "displayScale": float(extract(data, r"^Native display scale ([0-9.]+)$")),
            "adapterAvailable": connected, "sdkDetected": sdk}


def windows_downloads(folder):
    summary = read(folder / "downloads.log")
    offline = extract(summary, r"^PASS setup and portable archive in both rendering modes\. Offline required (True|False)\.$")
    digest = sha(DISTRIBUTION / "Windows" / "build.json")
    evidence = {"offlineRequired": offline == "True"}
    for kind, filename in [("setup", "ImageEditor-Setup.exe"), ("portable", "ImageEditor-1.0.0-win-x64.zip")]:
        actual = sha(DISTRIBUTION / filename)
        require(extract(summary, rf"^DOWNLOAD {kind} ([a-f0-9]{{64}})$") == actual, kind + " download digest")
        evidence[kind] = {"sha256": actual}
        for index, label in enumerate(("normal", "software")):
            require(f"PASS {kind} software={index} manifest={digest}" in summary, kind + " manifest")
            record = packaged_check(desktop(folder / kind / f"Packaged-{index}.log"), index)
            require(offline == "False" or not (record["adapterAvailable"] or record["sdkDetected"]),
                    "Offline prerequisite failed")
            evidence[kind][label] = record
    return evidence


def windows_kit(folder):
    kit = PROJECT / "artifacts/ImageEditor-1.0.0-Windows-checks.zip"
    manifest = sha(DISTRIBUTION / "Windows/build.json")
    reports = folder / "kit-outcome"
    summary = read(reports / "downloads.log")
    downloads = windows_downloads(reports)
    require(summary.count("PASS desktop ") == 8, "Expected eight checks from the extracted Windows kit")
    for kind in ("setup", "portable"):
        for index, mode in enumerate(("normal", "software")):
            for driver in ("Files", "TextPaths"):
                require(f"PASS desktop {kind} {driver} software={index} manifest={manifest}" in summary,
                        "Kit did not verify " + kind + " " + driver)
            downloads[kind][mode]["fileDialogs"] = windows_files(reports / kind, index)
    return {"kitSha256": sha(kit), "downloads": downloads}


def display_history(folder, label, current):
    """Keep the original X connection failure visible if rechecks were recorded."""
    checksum = extract(current, r"^RELEASE-SHA256 ([a-f0-9]{64})$")
    stem = f"{label}-4096-ui"
    first = folder / f"{stem}-first-{checksum[:8]}.log"
    if not first.exists():
        return None
    # Keep read() strict for every successful run. This one failed before its first input.
    require(0 < first.stat().st_size < 5_000_000, "Invalid display failure log")
    attempt = first.read_text(encoding="utf-8-sig", errors="replace")
    require(f"RELEASE-SHA256 {checksum}" in attempt and "IO-EXIT=1" in attempt and "GUEST-EXIT=1" in attempt
            and "Cannot open the X11 display." in attempt and "Timeout: editor window {}" in attempt
            and "GUEST-EXIT=0" not in attempt and not groups(attempt),
            "Unrecognized original display failure for " + label)
    results = []
    for suffix in ("originalretry", "final", "confirmation1"):
        path = folder / f"{stem}-{suffix}.log"
        attempt = read(path)
        probe = "DISPLAY before-launch connected=True managed=True" in attempt
        require(f"RELEASE-SHA256 {checksum}" in attempt and "GUEST-EXIT=0" in attempt
                and "IO-EXIT=0" in attempt and "DONE-IO" in attempt and "PASS IBus text composition" in attempt
                and groups(attempt) == groups(current) and len(groups(attempt)) >= 9
                and probe == (suffix != "originalretry"), "Incomplete repeat of " + label)
        results.append({"logSha256": sha(path), "connectionCheckedAtLaunch": probe, "passed": len(groups(attempt))})
    return {"firstAttempt": {"logSha256": sha(first), "outcome": "X11 display unavailable at launch"},
            "completedRuns": results}


def drop_history(folder, label, primary):
    """Keep unsuccessful drags separate from successful handoffs."""
    stem = f"{label}-4096-ui"
    checksum = extract(primary, r"^RELEASE-SHA256 ([a-f0-9]{64})$")
    failed = folder / f"{stem}-unoffered-{checksum[:8]}.log"
    repeat = folder / f"{stem}-handshake.log"
    history = {}
    if failed.exists():
        require(0 < failed.stat().st_size < 5_000_000, "Unexpected first drag log")
        data = failed.read_text(encoding="utf-8-sig", errors="replace")
        require(f"RELEASE-SHA256 {checksum}" in data and "IO-EXIT=1" in data and "GUEST-EXIT=1" in data
                and "PASS multi-file cancel preserved edits" in data and "Offered 2 local files" in data
                and data.count("DRAG Window") == 2 and "Offered 1 local files" not in data
                and "RuntimeError: Timeout: Save your project?" in data
                and not any(x in data for x in ("PASS single file drop", "GUEST-EXIT=0", "DONE-IO")),
                "Unrecognized first drop failure for " + label)
        history["firstAttempt"] = {"logSha256": sha(failed), "outcome": "no single-file offer logged before timeout"}
        require(repeat.is_file(), "A separate drag recheck is required for " + label)

    def check(data, path, require_events):
        events = re.findall(r"^(GTK drag source mapped|GTK drag started|Offered [12] local files)$", data, re.M)
        sequence = ["GTK drag source mapped", "GTK drag started"]
        expected = [*sequence, "Offered 2 local files", *sequence, "Offered 1 local files"]
        observed = events == expected
        require((observed or (not require_events and events == [expected[2], expected[5]]))
                and f"RELEASE-SHA256 {checksum}" in data and "GUEST-EXIT=0" in data
                and "IO-EXIT=0" in data and "DONE-IO" in data and "PASS IBus text composition" in data
                and "PASS multi-file cancel preserved edits" in data
                and "PASS single file drop and modified transition" in data
                and "PASS file-manager handoff to existing process" in data
                and groups(data) == groups(primary) and len(groups(data)) >= 9, "Incomplete drop test " + label)
        return {"logSha256": sha(path), "waitedForSourceEvents": observed,
                "offeredFiles": [2, 1], "passed": len(groups(data))}

    records = [check(primary, folder / f"{stem}-final.log", failed.exists())]
    if repeat.exists():
        records.append(check(read(repeat), repeat, True))
    require(len({row["logSha256"] for row in records}) == len(records), "Duplicate drop observation")
    return {**history, "completedRuns": records}


def interaction_history(folder, index, primary):
    """A run must close its recovery readers and the process before it can pass."""
    ident = sha(DISTRIBUTION / "Windows/build.json")
    prefix = f"Isolated Windows desktop. Mode Interactions. Software {index}."
    home = "PASS Windows finished loading Home and reopened both recovery drafts before cleanup"
    identities = set()

    def completed(path):
        driver = desktop(path)
        sequence = extract(driver, r"^Interaction trial ([a-f0-9]{32})$")
        require(sequence not in identities and prefix in driver and home in driver
                and groups(driver) == groups(primary) and len(groups(driver)) >= 8
                and "Interaction checks completed, exit 0." in driver
                and "Interaction checks failed" not in driver, "Recovery shutdown and exit status")
        identities.add(sequence)
        return {"logSha256": sha(path), "reopenedDrafts": 2, "exitCode": 0}

    first = folder / "final" / f"Interactions-{index}-initial.log"
    records = [completed(folder / "final" / f"Interactions-{index}.log")]
    result = {"completedRuns": records}
    for n in range(1, 11):
        path = folder / f"home-recheck-{n}" / f"Interactions-{index}.log"
        if not path.exists():
            break
        records.append(completed(path))
    if first.exists():
        require(0 < first.stat().st_size < 1_000_000 and len(records) >= 2, "Incomplete recovery recheck")
        attempt = first.read_text(encoding="utf-8-sig", errors="replace")
        require("WINDOWS-MANIFEST-SHA256 " + ident in attempt and prefix in attempt
                and groups(attempt) == groups(primary)[:-1] and home not in attempt, "Original interaction context")
        error = "Unhandled exception. System.IO.IOException:" in attempt
        if error:
            require("location.json" in attempt and "Interaction checks failed" in attempt
                    and "at Program.Main" in attempt, "Unexpected Windows cleanup failure")
            outcome = "test profile cleanup failed after seven interaction checks"
        else:
            read(first)
            require("Interaction checks failed" not in attempt, "Unexpected earlier Windows error")
            outcome = "seven interaction checks completed before the additional recovery check"
        result["firstAttempt"] = {"logSha256": sha(first), "outcome": outcome}
    return result


def workflow_recheck(folder, label, test):
    suffix = f"{label}-4096-test-postclose"
    log = folder / (suffix + ".log")
    if not log.exists():
        return None
    repeated = read(log)
    release = extract(test, r"^RELEASE-SHA256 ([a-f0-9]{64})$")
    require("GUEST-EXIT=0" in repeated and "APP-EXIT=0" in repeated and "RELEASE-SHA256 " + release in repeated
            and PATH_CHECK in repeated and "PASS save, export dialog, clipboard and close" in repeated
            and "PASS independent decode" in repeated and "PASS unmounted volume" in repeated
            and repeated.count(CROSS) == 2 and checks(repeated) == checks(test), "Linux workflow after close " + label)
    transfer = extract(repeated, r"^PROJECT-TRANSFER=([A-Za-z0-9+/=]{1,32767})$")
    require(hashlib.sha256(base64.b64decode(transfer, validate=True)).hexdigest() ==
            sha(folder / (suffix + ".imedproj")), "Repeated project transfer " + label)
    return {"logSha256": sha(log), "assertions": checks(repeated)}


def setup_limits(installed):
    digest = extract(installed, r"^INSTALLER-SHA256 ([a-f0-9]{64})$")
    require(digest == sha(DISTRIBUTION / "ImageEditor-Setup.exe"), "Wrong installer for lifecycle checks")
    accepted = int(extract(installed, r"^PASS setup opened the test project at the (\d+) character folder limit\.$"))
    rejected = int(extract(installed, r"^PASS setup refused (\d+) characters before writing and preserved the existing file\.$"))
    base = DISTRIBUTION / "Windows"
    longest = max(len(str(p.relative_to(base)).encode("utf-16-le")) // 2 for p in base.rglob("*") if p.is_file())
    require(accepted == 258 - longest and rejected == accepted + 1, "Setup installation path length")
    return {"setupSha256": digest, "longestRelativePath": longest, "acceptedFolder": accepted,
            "refusedFolder": rejected, "existingFilePreserved": True}


def validation(folder, *, reader_retests=False):
    app = read(folder / "tests-final.log")
    images = read(folder / "images-final.log")
    orientations = read(folder / "orientation-final.log")
    installed = read(folder / "installer.log")
    cross = desktop(folder / "cross-final.log")
    exchanged = {"preview": sha(PROJECT / "tests/Fixtures/preview-v0.1.imedproj")}
    for system, session in MATRIX:
        label = f"{system}-{session}"
        key = label + "-cross"
        data = guest(folder, label, "test")
        transfers = re.findall(r"^PROJECT-TRANSFER=([A-Za-z0-9+/=]{1,32767})$", data, re.M)
        require(len(transfers) == 1, label + " guest project count")
        digest = hashlib.sha256(base64.b64decode(transfers[0], validate=True)).hexdigest()
        require(sha(folder / (key + ".imedproj")) == digest and f"TRANSFER {key} {digest}" in cross,
                label + " project changed between operating systems")
        exchanged[key] = digest
    require("0 Warning(s)" in app and "0 Error(s)" in app and "Build succeeded." in app, "Release build")
    require(PATH_CHECK in app, "Windows direct path handling")
    require("PASS Windows OLE bitmap transfer" in app and "maximum alpha error 0" in app, "Windows OLE")
    require("PASS independent decode" in images and "for 12 outputs" in images, "Independent decode")
    require("PASS independent orientation" in orientations and "for 32 exports" in orientations, "EXIF decode")
    require(cross.count(CROSS) == 5 and cross.count("PASS portable cross-platform") == 5
            and re.search(r"^TRANSFER windows [a-f0-9]{64}$", cross, re.M), "Windows project exchange")
    require("PASS Windows lifecycle complete" in installed and installed.count("PASS 237 installed files") >= 3,
            "Installation lifecycle")
    win = {
        "assertions": checks(app), "previewPixels": compare_pixels(app), "nativePixels": compare_native_pixels(app),
        "recoveryLifetime": recovery_lifetime(app), "testGroups": groups(app),
        "oleInteroperability": windows_transfer(desktop(folder / "interop-win.log")),
        "downloads": windows_downloads(folder / "packages-windows"),
        "resourcesPerLanguage": int(extract(app, r"^PASS (\d+) resource keys in each language")),
        "installer": groups(installed), "setupPathCheck": setup_limits(installed),
        "independentChecks": groups(images + "\n" + orientations),
        "edgeErrorP99": {k: int(v) for k, v in re.findall(r"^(\w+) composited edge p99 error (\d+)$", images, re.M)},
        "crossPlatformChecks": cross.count(CROSS), "projectDigests": exchanged
    }
    if (folder / "kit-outcome").exists():
        win["verificationKit"] = windows_kit(folder)
    rebuilt = read(folder / "rebuild-final.log")
    win["reproduced"] = {}
    for name in ("ImageEditor-1.0.0-win-x64.zip", "ImageEditor-1.0.0-linux-x64.tar.gz", r"Windows\build.json"):
        actual = sha(DISTRIBUTION / name.replace("\\", "/"))
        require(f"PASS independent locked rebuild {name} {actual.upper()}" in rebuilt, "Reproducible " + name)
        win["reproduced"][name.replace("\\", "/")] = actual
    win["assertions"]["roundtrip"] = int(extract(app, r"^(\d+) export round-trip checks, 0 failed groups"))
    win["assertions"]["recoveryInteraction"] = int(extract(app, r"^(\d+) recovery interaction checks"))
    for index, label in enumerate(("normal", "software")):
        reader = reader_evidence(folder, label, index, reader_retests)
        interactions = desktop(folder / "final" / f"Interactions-{index}.log")
        stock = packaged_check(desktop(folder / "stock" / f"Packaged-{index}.log"), index)
        require(len(groups(interactions)) >= 7 and DPI_CHECK in groups(interactions) and
                "PASS Windows text client showed preedit, canceled it and inserted a mixed commit without leaking into history" in interactions,
                "Windows drop, composition client and window checks")
        characters = desktop(folder / "final" / f"Text-{index}.log")
        require("PASS native Windows multiline English and Arabic character input" in characters and
                "PASS Windows committed IME character message" in characters and
                "PASS Windows native Save dialog and independently read Unicode project text" in characters and
                "UI Automation workflow completed, exit 0." in characters, "Windows multilingual input")
        outputs = []
        for project, digest in exchanged.items():
            smoke = desktop(folder / f"smoke-{project}-{label}.log")
            require(OPENED in smoke and "Cross-platform project opened and rendered." in smoke
                    and f"TRANSFER {project} {digest}" in smoke, "Packaged launch " + project)
            outputs.append(project)
        win[label] = {"screenReader": reader, "controls": groups(interactions),
                      "interactionHistory": interaction_history(folder, index, interactions),
                      "textEntry": groups(characters), "fileDialogs": windows_files(folder / "final", index),
                      "projectsOpened": outputs,
                      **stock}
    linux = {}
    for os, session in MATRIX:
        label = f"{os}-{session}"
        suite = {run: guest(folder, label, run) for run in ("test", "formats", "package", "ui", "assist", "displays", "actions", "paths")}
        if session == "xwayland":
            scale = guest(folder, label, "scale")
            require("SCALE-EXIT=0" in scale and
                    "PASS unchanged project recipe and all 480000 exported pixels after mixed monitor scales" in scale and
                    all(f"PASS active edit across GNOME monitors at {percent} percent" in scale
                        for percent in (100, 150, 200)), label + " mixed monitor scales")
            suite["scale"] = scale
        test = suite["test"]
        require(PATH_CHECK in test, label + " direct path handling")
        require("PASS unmounted volume" in test and test.count(CROSS) == 2 and test.count(OPENED) >= 4, label)
        require("PASS independent decode" in test and "for 12 outputs" in test, "Pillow")
        scales = sorted(set(map(float, re.findall(r"^Native display scale ([0-9.]+)$", test, re.M))))
        require(scales == [1, 1.5, 2], "Expected three application scale factors")
        require("for 32 exports" in suite["formats"] and "PASS independent orientation" in suite["formats"], "EXIF")
        package = suite["package"]
        require("PASS package offline launch" in package and "PASS verified 237 published files" in package and
                "PASS Linux entry point preserved relative paths, symlinks, arguments and allocator overrides" in package
                and package.count(OPENED) == package.count("Cross-platform project opened and rendered.") == 3
                and "PASS native library resolution" in package
                and "PASS menu launch from a Unicode path with an editable project" in package
                and "PASS package opened and dismissed export settings" in package
                and "PASS packaged project opened and edited workspace closed" in package, label + " packaging")
        require("PASS IBus text composition" in suite["ui"] and "IO-EXIT=0" in suite["ui"] and len(groups(suite["ui"])) >= 9,
                label + " input")
        require("PASS live monitor removal" in suite["displays"], label + " displays")
        actions = suite["actions"]
        require("ACTIONS-EXIT=0" in actions and
                "PASS Open image received the exact Unicode path as one argument" in actions and
                "PASS Show in folder received the exact Unicode path as one argument" in actions and
                "PASS rename, canceled deletion and reopening a recovery draft with edits" in actions and
                "PASS confirmed draft deletion preserved both exports and the external original" in actions,
                label + " desktop actions")
        assist = suite["assist"]
        names = ("Adjust", "Brightness slider 24", "Apply", "Shapes", "Add centered shape", "Rectangle",
                 "Compare original", "Export image", "Open image or project")
        require("PASS clipboard size" in assist and "BRIGHTNESS 24.0 focused True" in assist
                and all("PASS Orca announced " + name in assist and "HEARD " + name in assist for name in names),
                label + " accessibility")
        info = {
            "kernel": extract(test, r"^Linux editor-test ([\w.+-]+) "),
            "gnome": extract(test, r"^GNOME Shell ([\d.]+)$"),
            "mutter": extract(test, r"^mutter ([\d.]+)$"),
            "xwaylandPackage": extract(test, r"Xwayland Version ([\d.]+)"),
            "assertions": checks(test), "previewPixels": compare_pixels(suite["formats"]),
            "nativePixels": compare_native_pixels(suite["formats"]), "recoveryLifetime": recovery_lifetime(suite["formats"]),
            "applicationScales": scales, "crossPlatformChecks": test.count(CROSS),
            "projectSha256": exchanged[label + "-cross"],
            "directPaths": linux_paths(suite["paths"]), "dropHistory": drop_history(folder, label, suite["ui"]),
            "orcaUtteranceMatches": len(names), "brightnessValueWithFocus": 24,
            "testGroups": {run: groups(data) for run, data in suite.items()}
        }
        info["assertions"]["roundtrip"] = int(extract(suite["formats"], r"^(\d+) export round-trip checks, 0 failed groups"))
        info["assertions"]["recoveryInteraction"] = int(extract(suite["formats"], r"^(\d+) recovery interaction checks"))
        delayed = folder / f"{label}-4096-readiness-final.log"
        if session == "xwayland" and delayed.is_file():
            startup = guest(folder, label, "readiness")
            attempts = int(extract(startup, r"^Nested desktop ready after (\d+) additional checks$"))
            require(1 <= attempts <= 25 and "Delaying nested desktop by two seconds" in startup
                    and "_NET_SUPPORTING_WM_CHECK(WINDOW): window id #" in startup
                    and startup.count(OPENED) == 2 and startup.count("Cross-platform project opened and rendered.") == 2
                    and "APP-EXIT=0" in startup, label + " delayed desktop")
            info["delayedDesktop"] = {"logSha256": sha(delayed), "additionalChecks": attempts, "projectsOpened": 2}
        if repeated := workflow_recheck(folder, label, test):
            info["workflowRecheck"] = repeated
        if history := display_history(folder, label, suite["ui"]):
            info["displayHistory"] = history
        linux[label] = info
    return {"windows": win, "linux": linux, "sharedLayout": CROSS.removeprefix("CROSS ")}


def p95(values):
    return sorted(values)[math.ceil(0.95 * len(values)) - 1]


def timing(data, large, launch=None, remote=False):
    """Verify counts and independently recompute percentiles from the individual sample list."""
    require(data.count("COMPLETED") == 1 and f"longEdge={8000 if large else 4000}" in data, "Incomplete benchmark")
    samples = json.loads(extract(data, r"^SAMPLES (.*)$"))
    expected = {"first": 20, "working": 20, "final": 20, "jpeg": 20, "frameTime": 241, "memory": 19, "cycles": 10, "idleIntervals": 241}
    for key, number in expected.items():
        n = int(key in ("first", "jpeg")) if large else number
        require(len(samples[key]) == n, f"Unexpected sample count for {key}")
    for key in ("drawTime", "rendered"):
        require(0 < len(samples[key]) <= 241 if not large else not samples[key], "Draw samples " + key)
    for values in samples.values():
        require(all(isinstance(v, (int, float)) and v >= 0 and math.isfinite(v) for v in values), "Measurement values")

    def row(key):
        text = extract(data, "^" + key + r" (.*)$")
        return {k: float(v) for k, v in re.findall(r"([\w.]+)=(\d+(?:\.\d+)?)(?: |$)", text)}

    def verify(metric, value):
        require(abs(value - p95(samples[metric])) < 0.0011, "Percentile mismatch for " + metric)

    jpeg = row("JPEG")
    require(jpeg["quality"] == 90 and jpeg["outputs"] == len(samples["jpeg"]), "JPEG count")
    verify("first", row("OPEN")["firstPreviewP95"])
    verify("jpeg", jpeg["exportP95"])
    summary = {"backend": extract(data, r"^BACKEND (Skia (?:CPU|GPU))$"),
               "processors": int(row("BENCH")["processors"]),
               "displayScale": row("BENCH")["displayScale"],
               "firstMs": p95(samples["first"]), "jpegMs": p95(samples["jpeg"]),
               "peakThroughJpegMiB": jpeg["peakMiB"]}
    if remote:
        require("REMOTE editor focused" in data and "Remote desktop connected" in data, "Remote editor focus")
        summary["changedScreens"] = int(extract(data, r"REMOTE changed screenshots received (\d+)"))
        require(summary["changedScreens"] >= 5, "VNC viewer evidence")
    if not large:
        idle = row("IDLE")
        require(idle["seconds"] >= 60, "Idle time")
        samples["launch"] = list(map(float, extract(launch or data, r"^LAUNCH-MS ([0-9.,]+)$").split(",")))
        require(len(samples["launch"]) == 30, "Launch count")
        verify("launch", float(extract(launch or data, r"^P95-MS ([0-9.]+)$")))
        verify("working", row("PREVIEW")["interactiveP95"])
        verify("final", row("PREVIEW")["settledP95"])
        verify("rendered", row("COMPOSITOR")["latencyP95"])
        verify("idleIntervals", row("CADENCE")["intervalP95"])
        require(len(samples["renderIntervals"]) == len(samples["rendered"]) - 1, "Render interval count")
        pan = row("PAN")
        verify("frameTime", pan["intervalP95"])
        verify("drawTime", pan["drawP95"])
        fraction = 100 * sum(t <= 16.7 for t in samples["frameTime"]) / len(samples["frameTime"])
        require(abs(fraction - pan["percentWithin16.7"]) < 0.006, "Frame percentage")
        still = 100 * sum(t <= 16.7 for t in samples["idleIntervals"]) / len(samples["idleIntervals"])
        require(abs(still - row("CADENCE")["percentWithin16.7"]) < 0.006, "No-motion percentage")
        require(row("CADENCE")["count"] == len(samples["idleIntervals"]) and
                row("COMPOSITOR")["frames"] == len(samples["rendered"]) and
                pan["submitted"] == len(samples["drawTime"]), "Render sample counts")
        cycles = row("CYCLES")
        require(cycles["count"] == len(samples["cycles"]) and cycles["cachedPixelsAfterClose"] == 0 and
                cycles["firstCloseMiB"] == samples["cycles"][0] and cycles["lastCloseMiB"] == samples["cycles"][-1],
                "Repeated-use sample counts and memory")
        require("CROP native=2000x1500 " in data and "cachedPixelsAfterClose=0" in data, "Native crop and cycles")
        summary.update(launchMs=p95(samples["launch"]), interactiveMs=p95(samples["working"]),
                       settledMs=p95(samples["final"]), frameIntervalMs=p95(samples["frameTime"]),
                       within16_7Percent=round(fraction, 2), drawMs=p95(samples["drawTime"]),
                       idleIntervalMs=p95(samples["idleIntervals"]), renderIntervalMs=p95(samples["renderIntervals"]),
                       idleWithin16_7Percent=round(still, 2),
                       renderThreadMs=p95(samples["rendered"]), idle=idle,
                       pngMs=row("PNG")["milliseconds"], peakThroughPngMiB=row("PNG")["peakMiB"],
                       nativeCropMs=row("CROP")["milliseconds"], cycles=cycles)
    return {"summary": summary, "samples": samples}


def host_samples(path, minimum):
    """Keep only aggregate system data, without timestamps or process identities."""
    with path.open(encoding="ascii", newline="") as stream:
        records = list(csv.DictReader(stream))
    require(minimum <= len(records) <= 3600, "Incomplete host measurements " + path.name)
    timestamps = [float(row["utcSeconds"]) for row in records]
    values = {name: [float(row[name]) for row in records]
              for name in ("cpuPercent", "availableMiB", "commitHeadroomMiB")}
    require(all(0 <= value <= 100 for value in values["cpuPercent"])
            and all(v >= 0 and math.isfinite(v) for name in ("availableMiB", "commitHeadroomMiB") for v in values[name])
            and all(y > x for x, y in zip(timestamps, timestamps[1:])), "Invalid aggregate measurements " + path.name)
    return {"samples": values, "meanCpu": round(mean(values["cpuPercent"]), 3),
            "p95Cpu": p95(values["cpuPercent"]), "minimumAvailableMiB": min(values["availableMiB"])}


def add_host_samples(folder, results):
    # These measurements are optional when reproducing the main suite. A recorded
    # comparison needs every set to avoid sampling only a quiet or busy period.
    if not any(folder.glob("system-*.csv")):
        return
    for name, item in results.items():
        if name.startswith("windows-"):
            mode = name.split("-")[1]
            keys = {"launch": f"launch-{mode}", "12MP": f"bench-{mode}", "48MP": f"bench48-{mode}"}
        else:
            keys = {"12MP": name + "-benchmark", "48MP": name + "-bench48"}
        item["host"] = {key: host_samples(folder / f"system-{suffix}.csv", 60 if key == "12MP" else 1)
                        for key, suffix in keys.items()}


def benchmarks(folder):
    results = {}
    for index, label in enumerate(("windows-normal", "windows-software")):
        source = folder / "final"
        results[label] = {"12MP": timing(desktop(source / f"Bench-{index}.log"), False, desktop(source / f"Launch-{index}.log")),
                          "48MP": timing(desktop(source / f"Bench48-{index}.log"), True)}
    for os, session in MATRIX + [("debian", "remote")]:
        remote = session == "remote"
        for ram in ((4096,) if remote else (4096, 8192)):
            key = f"{os}-{session}"
            results[f"{key}-{ram}"] = {size: timing(guest(folder, key, run, ram), size == "48MP", remote=remote)
                                        for size, run in (("12MP", "benchmark"), ("48MP", "bench48"))}
    for name, measurements in results.items():
        normal, large = (measurements[size]["summary"] for size in ("12MP", "48MP"))
        require(normal["backend"] == large["backend"], "Mismatched backend in " + name)
        if name == "windows-software" or "remote" in name:
            require(normal["backend"] == "Skia CPU", "Expected software rendering in " + name)
        measurements["withinInitialTargets"] = {
            "launch": normal["launchMs"] <= 2000,
            "firstPreview": normal["firstMs"] <= 1500,
            "interactive": normal["interactiveMs"] <= 100,
            "settled": normal["settledMs"] <= 300,
            "panZoom": normal["within16_7Percent"] >= 95,
            "jpeg": normal["jpegMs"] <= 3000,
            "idleMemory": normal["idle"]["endMiB"] <= 180,
            "idleCpu": normal["idle"]["cpuPercent"] < 1,
            "jpegMemory12MP": normal["peakThroughJpegMiB"] <= 400,
            "jpegMemory48MP": large["peakThroughJpegMiB"] <= 750
        }
    add_host_samples(folder, results)
    return results


def extended(data, repetitions=50, *, windows=False):
    """Correlate the long-session counter stream with the samples saved after every close."""
    samples = json.loads(extract(data, r"^SAMPLES (.*)$"))["cycles"]
    require(len(samples) == repetitions and "COMPLETED" in data and f"CYCLES count={repetitions} " in data,
            f"Expected {repetitions} completed cycles")
    rows = []
    for fields in re.findall(r"^REPEAT-USE (.+)$", data, re.M):
        row = {k: float(v) if "." in v else int(v) for k, v in re.findall(r"(\w+)=(\d+(?:\.\d+)?)", fields)}
        require(row["cycle"] == len(rows) + 1 and row["cachedBytes"] == 0, "Closed image still cached")
        require(row["closeMiB"] == samples[len(rows)] and row["peakMiB"] >= row["closeMiB"], "Resident data mismatch")
        require(0 <= row["reachable"] <= row["cycle"] and row["handles"] > 0, "Resource counts")
        if repetitions > 50:
            require(0 <= row["sliders"] <= row["cycle"] and 0 <= row["cards"] <= row["cycle"]
                    and row["managedAtLastGcMiB"] > 0 and row["privateMiB"] > 0, "Long-session counters")
            if windows:
                require(row["gdi"] >= 0 and row["user"] >= 0, "Windows native resources")
        rows.append(row)
    require(len(rows) == repetitions, "Missing repeated-use measurements")
    return {"backend": extract(data, r"^BACKEND (Skia (?:CPU|GPU))$"), "observations": rows}


def allocator_observations(log):
    report = extended(log, 500)
    points = []
    for record in re.findall(r"^ALLOCATIONS (.+)$", log, re.M):
        counters = {k: int(v) for k, v in re.findall(r"(\w+)=(\d+)", record)}
        require(0 <= counters["freeBytes"] <= counters["arenaBytes"] and counters["mappedBytes"] >= 0
                and counters["gcCommittedBytes"] > 0 and counters["heaps"] > 0 and counters["threads"] > 0
                and counters["anonymousKiB"] > 0 and counters["fileKiB"] >= 0 and counters["sharedKiB"] >= 0,
                "Invalid process or allocator snapshot")
        points.append(counters)
    require([p["cycle"] for p in points] == [1, *range(10, 501, 10)], "Missing allocator snapshot")
    report["allocationSnapshots"] = points
    return report


def sustained_observations(folder):
    """Keep a pre-test desktop failure separate from completed edit cycles."""
    log = guest(folder, "ubuntu-xwayland", "sustained", 8192)
    result = extended(log, 200)
    checksum = extract(log, r"^RELEASE-SHA256 ([a-f0-9]{64})$")
    base = "ubuntu-xwayland-8192-sustained"
    first = folder / f"{base}-unready-{checksum[:8]}.log"
    if first.exists():
        require(0 < first.stat().st_size < 5_000_000, "Invalid guest startup record")
        attempt = first.read_text(encoding="utf-8-sig", errors="replace")
        require(f"RELEASE-SHA256 {checksum}" in attempt and "START-IMAGE-EDITOR-CHECK sustained xwayland" in attempt
                and "unable to open display ':0'" in attempt and "System.Exception: XOpenDisplay failed" in attempt
                and "GUEST-EXIT=55" in attempt and "GUEST-EXIT=0" not in attempt and "BENCH ubuntu " not in attempt,
                "Unexpected failure in the first endurance guest")
        retries = int(extract(log, r"^Nested desktop ready after (\d+) additional checks$"))
        require(retries <= 25 and "_NET_SUPPORTING_WM_CHECK(WINDOW): window id #" in log
                and "BENCH ubuntu " in log, "Missing GNOME readiness check")
        result["desktopStartup"] = {
            "firstAttempt": {"outcome": "XWayland unavailable before benchmark", "logSha256": sha(first)},
            "completedRun": {"logSha256": sha(folder / f"{base}-final.log"), "additionalChecks": retries}
        }
    return result


def endurance(folder):
    return {
        "windows-normal": extended(desktop(folder / "final" / "Extended-0.log")),
        "windows-200": extended(desktop(folder / "final" / "Sustained-0.log"), 200, windows=True),
        "ubuntu-xwayland-8192": extended(guest(folder, "ubuntu-xwayland", "extended", 8192)),
        "ubuntu-xwayland-8192-200": sustained_observations(folder),
        "ubuntu-xwayland-8192-500": allocator_observations(guest(folder, "ubuntu-xwayland", "allocator", 8192))
    }


def jpeg_profile(folder):
    """Check alternating process order, exact output equality and allocation counters."""
    from statistics import median
    results = {}
    for mp in (12, 48):
        data = desktop(folder / f"jpeg-{mp}.log")
        require("PASS native JPEG profiling" in data, "Full render comparison")
        pairs = [json.loads(line) for line in re.findall(r"^JPEG-PAIR (.+)$", data, re.M)]
        require(len(pairs) == 4, "JPEG test pairs")
        peaks = {"full": [], "rows": []}
        for i, pair in enumerate(pairs):
            a, b = pair["first"], pair["second"]
            order = ["rows", "full"] if i % 2 else ["full", "rows"]
            require([a["Method"], b["Method"]] == order, "Pair order")
            for field in ("RasterSha256", "JpegSha256"):
                require(a[field] == b[field] and re.fullmatch(r"[a-fA-F0-9]{64}", a[field]), "Render mismatch")
            for sample in (a, b):
                full = sample["Method"] == "full"
                require(sample["PixelsMiB"] == (round(mp * 1_000_000 * 4 / 1048576, 2) if full else 0),
                        "Decoded image retained")
                require(0 < sample["PeakMiB"] < 10000 and 0 < sample["Milliseconds"] < 150000, "Measurements")
                peaks[sample["Method"]].append(sample["PeakMiB"])
        results[f"{mp}MP"] = {"pairs": pairs, "medianPeakMiB": {k: median(v) for k, v in peaks.items()}}
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path, help="Private QA log directory")
    parser.add_argument("--output", type=Path, help="Destination for filtered evidence")
    parser.add_argument("--distribution", type=Path, help="Measured build folder, defaults to dist")
    parser.add_argument("--only", choices=("Validation", "Benchmarks", "Endurance", "JpegProfile"))
    parser.add_argument("--reader-retests", action="store_true",
                        help="Report known native NVDA interruptions explicitly and keep at least two separate follow-up trials.")
    args = parser.parse_args()
    if args.distribution:
        global DISTRIBUTION
        DISTRIBUTION = args.distribution.resolve()
    dest = args.output or (args.folder / "results")
    dest.mkdir(exist_ok=True, parents=True)
    common = {"version": "1.0.0", "specificationSha256": sha(PROJECT / "docs/Specification.md"),
              "windowsManifestSha256": sha(DISTRIBUTION / "Windows" / "build.json"),
              "packages": artifacts()}
    for title, function in [("Validation", validation), ("Benchmarks", benchmarks), ("Endurance", endurance), ("JpegProfile", jpeg_profile)]:
        if args.only and args.only != title:
            continue
        kwargs = {"reader_retests": args.reader_retests} if title == "Validation" else {}
        report = {**common, "results": function(args.folder, **kwargs)}
        content = json.dumps(report, indent=2, ensure_ascii=False, allow_nan=False) + "\n"
        require(not re.search(r"[A-Za-z]:[\\/]|/home/|/Users/|PROJECT-TRANSFER|speech\.log", content), "Unexpected local data")
        (dest / (title + ".json")).write_text(content, encoding="utf-8", newline="\n")
        print(f"Recorded {title} evidence after checking samples, test markers and package hashes.")


if __name__ == "__main__":
    main()
