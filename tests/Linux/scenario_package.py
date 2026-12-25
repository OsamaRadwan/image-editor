"""Test the desktop launcher and file association in the actual GNOME session."""
from scenario import *
# The .deb case runs GIO in the clean APT root, using its own MIME database.
if os.environ.get('RUN')!='deb':
    gi=__import__('gi')
    from gi.repository import Gio
    app=Gio.DesktopAppInfo.new('local.image-editor.desktop')
    assert app and app.supports_files(),app
    fixture=Path.home()/'my work.imedproj'
    content,uncertain=Gio.content_type_guess(str(fixture),None)
    assert content=='application/x-imedproj',content
    assert any(candidate.get_id()=='local.image-editor.desktop' for candidate in Gio.AppInfo.get_all_for_type(content))
    assert app.launch([Gio.File.new_for_path(str(fixture))],None)
until(lambda:any('my work' in v and 'Image Editor' in v for v in windows().values()),35,'Open with editor')
print('PASS menu launch from a Unicode path with an editable project',flush=True)
time.sleep(1.5)
main=next(k for k,v in windows().items() if 'my work' in v and b'mutter-x11' not in run('xprop','-id',k,'WM_CLASS'))
focus(main)
time.sleep(.6)
key('ctrl+shift+e')
until(lambda:'Export image' in windows().values(),12,'Export settings')
modal=next(k for k,v in windows().items() if v=='Export image' and b'mutter-x11' not in run('xprop','-id',k,'WM_CLASS'))
until(lambda:x('getwindowfocus')==modal,10,'Export dialog focus')
key('Escape')
until(lambda:all(v!='Export image' for v in windows().values()),10,'Close export options')
until(lambda:x('getwindowfocus')==main,10,'Return to main window')
print('PASS package opened and dismissed export settings',flush=True)
# Alt+F4 is handled by the window manager. Inject it at the parent seat of nested
# Mutter so the request travels through the actual compositor on both backends.
if os.environ['SESSION']=='xwayland':
    run('env','DISPLAY=:7','XAUTHORITY=','xdotool','key','--clearmodifiers','alt+F4')
    time.sleep(.8)
else:key('alt+F4')
if 'Save your project?' in windows().values():click('Keep recovery draft')
until(lambda:all('Image Editor' not in v for v in windows().values()),20,'Exit')
print('PASS packaged project opened and edited workspace closed',flush=True)
