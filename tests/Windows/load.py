"""Measure aggregate host utilization during a local benchmark without enumerating other applications."""
import argparse
import ctypes as c
from ctypes import wintypes as w
import os
from pathlib import Path
import time


def watch(output, seconds):
    if os.name != "nt":
        raise SystemExit("Requires a Windows test host")

    class Stats(c.Structure):
        _fields_ = ([("cb", w.DWORD)]
                    + [(k, c.c_size_t) for k in ("commit", "limit", "peak", "physical",
                       "available", "cache", "kernel", "paged", "nonpaged", "page")]
                    + [(k, w.DWORD) for k in ("handles", "processes", "threads")])

    kernel = c.WinDLL("kernel32", use_last_error=True)
    system_times = kernel.GetSystemTimes
    system_times.argtypes = [c.POINTER(w.FILETIME)] * 3
    system_times.restype = w.BOOL
    perf = c.WinDLL("psapi", use_last_error=True).GetPerformanceInfo
    perf.argtypes = [c.POINTER(Stats), w.DWORD]
    perf.restype = w.BOOL

    def read():
        values = [w.FILETIME() for _ in range(3)]
        if not system_times(*(c.byref(n) for n in values)):
            raise c.WinError(c.get_last_error())
        return tuple((n.dwHighDateTime << 32) | n.dwLowDateTime for n in values)

    stop = output.with_suffix(".stop")
    if stop.exists():
        raise SystemExit("Use a new report name")
    deadline = time.monotonic() + seconds
    with output.open("x", encoding="ascii", newline="\n") as out:
        out.write("utcSeconds,cpuPercent,availableMiB,commitHeadroomMiB\n")
        previous = read()
        while not stop.exists() and time.monotonic() < deadline:
            time.sleep(1)
            current = read()
            idle, system, user = (x-y for x, y in zip(current, previous))
            previous = current
            total = system + user
            if total <= 0:
                continue
            info = Stats()
            info.cb = c.sizeof(info)
            if not perf(c.byref(info), info.cb):
                raise c.WinError(c.get_last_error())
            mib = info.page / 1048576
            out.write(f"{time.time():.3f},{100*(total-idle)/total:.3f},"
                      f"{info.available*mib:.2f},{(info.limit-info.commit)*mib:.2f}\n")
            out.flush()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--seconds", type=int, default=1800)
    args = parser.parse_args()
    watch(args.output, args.seconds)
