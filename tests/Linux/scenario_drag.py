"""Small native GTK drag source for real file drops in the isolated desktop."""
import os,sys,gi
from pathlib import Path
if os.environ.get('IE_DISPOSABLE')!='yes' or os.getuid()!=1000 or not Path('/qa/flags').is_file():
    raise SystemExit('Disposable guests only')
gi.require_version('Gtk','3.0')
gi.require_version('Gdk','3.0')
from gi.repository import Gdk,Gtk
files=[Path(f).as_uri() for f in sys.argv[1:]]
w=Gtk.Window(title='Editor drag fixture')
w.set_keep_above(True)
w.set_decorated(False)
w.set_default_size(125,86)
w.move(12,120)
label=Gtk.EventBox()
label.add(Gtk.Label(label='Local images'))
w.add(label)
label.drag_source_set(Gdk.ModifierType.BUTTON1_MASK,[Gtk.TargetEntry.new('text/uri-list',0,1)],Gdk.DragAction.COPY)
def provide(widget,context,selection,info,timestamp):
    selection.set_uris(files)
    print('Offered',len(files),'local files',flush=True)
def mapped(widget,event):
    print('GTK drag source mapped',flush=True)
    return False
w.connect('map-event',mapped)
label.connect('drag-begin',lambda *_:print('GTK drag started',flush=True))
label.connect('drag-data-get',provide)
w.connect('destroy',Gtk.main_quit)
w.show_all()
Gtk.main()
