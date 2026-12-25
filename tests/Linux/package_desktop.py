"""Open a real project on a private desktop in the RPM and AppImage tests."""
import ctypes as c
import os
from pathlib import Path
import subprocess
import sys
import time


portable = sys.argv[1:] == ["--appimage"]
marker = "allow-disposable-appimage-test" if portable else "allow-disposable-rpm-test"
if (os.getuid() == 0 or os.environ.get("DISPLAY") != ":93"
        or not Path("/tmp/ie-offline-test").is_file() or not (Path("/var/tmp/ie-check") / marker).is_file()):
    raise SystemExit("This test requires the disposable package desktop.")

# The raw guest has no window manager. Use its local X11 interfaces directly
# to focus the editor, send a shortcut and issue a window close request.
x = c.CDLL("libX11.so.6")
xt = c.CDLL("libXtst.so.6")
ulong, uint, ptr = c.c_ulong, c.c_uint, c.c_void_p


def api(fn, returns, *arguments):
    fn.restype, fn.argtypes = returns, arguments
    return fn


display = api(x.XOpenDisplay, ptr, c.c_char_p)(None)
if not display:
    raise SystemExit("Private display unavailable")
root = api(x.XDefaultRootWindow, ulong, ptr)(display)
intern = api(x.XInternAtom, ulong, ptr, c.c_char_p, c.c_int)
free = api(x.XFree, c.c_int, ptr)
query = api(x.XQueryTree, c.c_int, ptr, ulong, ptr, ptr, ptr, ptr)
getprop = api(x.XGetWindowProperty, c.c_int, ptr, ulong, ulong, c.c_long, c.c_long, c.c_int,
              ulong, ptr, ptr, ptr, ptr, ptr)
sync = api(x.XSync, c.c_int, ptr, c.c_int)
keycode = api(x.XKeysymToKeycode, c.c_ubyte, ptr, ulong)
keyevent = api(xt.XTestFakeKeyEvent, c.c_int, ptr, uint, c.c_int, ulong)
focus = api(x.XSetInputFocus, c.c_int, ptr, ulong, c.c_int, ulong)
send = api(x.XSendEvent, c.c_int, ptr, ulong, c.c_int, c.c_long, ptr)


class Attributes(c.Structure):
    _fields_ = [("geometry", c.c_int * 6), ("visual", ptr), ("root", ulong),
                ("gravity_and_backing", c.c_int * 4), ("planes", ulong), ("pixel", ulong),
                ("save_under", c.c_int), ("colormap", ulong), ("installed", c.c_int),
                ("map_state", c.c_int), ("event_masks", c.c_long * 3), ("override", c.c_int),
                ("screen", ptr)]


attributes = api(x.XGetWindowAttributes, c.c_int, ptr, ulong, c.POINTER(Attributes))


def windows():
    parent, actual_root, count, children = ulong(), ulong(), uint(), c.POINTER(ulong)()
    query(display, root, c.byref(actual_root), c.byref(parent), c.byref(children), c.byref(count))
    result = {}
    try:
        for i in range(count.value):
            wid = children[i]
            state = Attributes()
            if not attributes(display, wid, c.byref(state)) or state.map_state != 2:
                continue
            for key in (b"_NET_WM_NAME", b"WM_NAME"):
                kind, fmt, size, remaining, value = ulong(), c.c_int(), ulong(), ulong(), ptr()
                getprop(display, wid, intern(display, key, 0), 0, 512, 0, 0, c.byref(kind),
                        c.byref(fmt), c.byref(size), c.byref(remaining), c.byref(value))
                if value:
                    try:
                        title = c.string_at(value, size.value).decode("utf-8", "replace")
                    finally:
                        free(value)
                    if title:
                        result[wid] = title
                        break
    finally:
        if children:
            free(children)
    return result


def wait_for(predicate, label):
    deadline = time.monotonic() + 25
    while time.monotonic() < deadline:
        visible = windows()
        result = predicate(visible)
        if result:
            return result
        time.sleep(.15)
    raise RuntimeError("No " + label + " in " + str(visible))


def shortcut(wid, *symbols):
    wait_for(lambda names: wid in names, "viewable window")
    focus(display, wid, 2, 0)
    sync(display, 0)
    for pressed, keys in ((1, symbols), (0, reversed(symbols))):
        for symbol in keys:
            keyevent(display, keycode(display, symbol), pressed, 0)
    sync(display, 0)


project = Path.home() / "my work صور.imedproj"
if portable:
    program = Path.home() / "Applications صور" / "My Editor.AppImage"
    process = subprocess.Popen([program, project.name], cwd=project.parent)
else:
    subprocess.run(["gio", "launch", "/usr/share/applications/io.github.OsamaRadwan.ImageEditor.desktop",
                    str(project)], check=True, timeout=15)
main = wait_for(lambda names: next((w for w, title in names.items()
                                    if "my work" in title and "Image Editor" in title), None), "project window")
if portable:
    mounts = Path("/proc/self/mountinfo").read_text().splitlines()
    [mount] = [line for line in mounts if "/.mount_" in line and " - fuse." in line]
    print("PASS live AppImage mount", mount.split(" - ")[1].split()[0], flush=True)
print("PASS desktop launcher opened a project with spaces and Arabic text in the path", flush=True)
time.sleep(1.3)
shortcut(main, 0xFFE3, 0xFFE1, ord("e"))  # Ctrl+Shift+E
modal = wait_for(lambda names: next((w for w in names if names[w] == "Export image"), None), "Export")
time.sleep(.45)
shortcut(modal, 0xFF1B)  # Escape
wait_for(lambda names: modal not in names and main in names, "return to editor")
print("PASS opened and dismissed export options", flush=True)


class ClientMessage(c.Structure):
    _fields_ = [("type", c.c_int), ("serial", ulong), ("sent", c.c_int), ("display", ptr),
                ("window", ulong), ("message", ulong), ("format", c.c_int), ("data", c.c_long * 5)]


event = ClientMessage(33, 0, 1, display, main, intern(display, b"WM_PROTOCOLS", 0), 32)
event.data[0] = intern(display, b"WM_DELETE_WINDOW", 0)
send(display, main, 0, 0, c.byref(event))
sync(display, 0)
wait_for(lambda names: main not in names, "window close")
print("PASS editor closed through the window manager protocol", flush=True)
if portable:
    if process.wait(timeout=15) != 0:
        raise RuntimeError("AppImage returned an error")
    for _ in range(100):
        if mount not in Path("/proc/self/mountinfo").read_text().splitlines():
            break
        time.sleep(.1)
    else:
        raise RuntimeError("AppImage mount survived exit")
    print("PASS AppImage unmounted on exit", flush=True)
