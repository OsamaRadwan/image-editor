"""Read-only viewer in the diskless guest. No TCP, host display, or external clipboard."""
import os,socket,sys,zlib
from pathlib import Path
if os.environ.get('IE_DISPOSABLE')!='yes' or os.getuid()!=1000 or not Path('/qa/flags').is_file():
    raise SystemExit('For disposable guest sessions only')
import gi
gi.require_version('Gtk','3.0')
gi.require_version('GtkVnc','2.0')
from gi.repository import Gtk,GtkVnc,GLib
viewer=GtkVnc.Display()
viewer.set_read_only(True)
window=Gtk.Window()
window.add(viewer)
window.show_all()
private=Path(os.environ['XDG_RUNTIME_DIR'])
conn=socket.socket(socket.AF_UNIX,socket.SOCK_STREAM)
conn.connect(str(private/'desktop.sock'))
last,updates=None,0
def sample():
    global last,updates
    frame=viewer.get_pixbuf()
    if frame is not None:
        assert (frame.get_width(),frame.get_height())==(1440,900)
        # Sample the image area only. A change to the GNOME clock, panel or
        # window title is insufficient evidence that image frames were delivered.
        pixels=frame.get_pixels()
        stride=frame.get_rowstride()
        channels=frame.get_n_channels()
        sample_area=b''.join(pixels[y*stride+360*channels:y*stride+1080*channels:37] for y in range(225,675,9))
        signature=zlib.crc32(sample_area)
        if signature!=last:
            last=signature
            updates+=1
            pending=Path('/tmp/vnc-counter')
            pending.write_text(str(updates))
            pending.replace('/tmp/received')
            if updates<=12 or updates%25==0:print('Center update',updates,flush=True)
    return True
def start(display):
    print('Remote desktop connected',flush=True)
    GLib.timeout_add(100,sample)
def done(*args):Gtk.main_quit()
viewer.connect('vnc-initialized',start)
viewer.connect('vnc-disconnected',done)
viewer.connect('vnc-error',lambda widget,error:print('Connection error',error,flush=True))
if not viewer.open_fd(conn.detach()):raise RuntimeError('Viewer connection failed')
Gtk.main()
sys.exit(1)
