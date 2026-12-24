"""Real GNOME dialogs, Xdnd, IBus composition, text clipboard and second-launch handoff."""
from scenario import *
def wait_window(name):
    return until(lambda:next((k for k,v in windows().items() if v==name),None),25,name)
def wait_document(name):
    win=until(lambda:next((k for k,v in windows().items() if name in v and 'Image Editor' in v),None),26,name)
    time.sleep(.7)
    return win
def send_text(s):
    path=Path('/tmp/input.txt')
    path.write_text(s,encoding='utf-8')
    p=subprocess.Popen(['xclip','-quiet','-selection','clipboard','-t','UTF8_STRING','-in',str(path)],
                       stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    time.sleep(.35)
    key('ctrl+v')
    return p
def filename(path,save=False):
    time.sleep(.8)
    if save or 'Open image or project' in windows().values():
        title=('Export image' if path.endswith('.png') else 'Save project') if save else 'Open image or project'
        owned=[n for n,t in windows().items() if t==title and 'mutter-x11' not in run('xprop','-id',n,'WM_CLASS',check=False).decode()]
        if not owned:raise AssertionError('No filename picker')
        native=next((n for n in owned if any(hex(int(k)) in run('xprop','-id',n,'WM_TRANSIENT_FOR',check=False).decode() for k in owned if k!=n)),owned[-1])
        if native!=x('getwindowfocus'):
            print('CHOOSER NEEDS REFOCUS',native,run('xprop','-id',native,'WM_TRANSIENT_FOR','WM_CLASS','_NET_WM_USER_TIME',check=False),flush=True)
            until(lambda:x('getwindowfocus')==native,3,'native chooser focus')
    if not save:key('ctrl+l')
    key('ctrl+a')
    # Use an absolute path in the native name/location field.
    send_text(path)
    time.sleep(1)
    print('PICKER',x('getwindowfocus'),windows(),flush=True)
    key('Return');time.sleep(1.5)
    if save and not Path(path).exists() and any(title in ('Save project','Export image') for title in windows().values()):
        print('SAVE-RETRY',windows(),flush=True)
        key('ctrl+l');key('ctrl+a');send_text(path)
        time.sleep(1.2);key('Return');time.sleep(1)
    if save and not Path(path).exists():
        for app in apps():
            for obj in tree(app):
                try:
                    if obj.getState().contains(pyatspi.STATE_FOCUSED):
                        print('FOCUSED',desc(obj),obj.queryText().getText(0,-1)[:90],flush=True)
                except Exception:pass
def drag(win,*paths):
    # Keep the real source alive through the Xdnd transfer. Window mapping and
    # selection requests can lag behind pointer events under a busy compositor.
    import select
    with subprocess.Popen(['python3','/qa/scenario_drag.py',*paths],
                          stdout=subprocess.PIPE,bufsize=0) as src:
        def event(expected):
            ready=select.select([src.stdout],[],[],18)[0]
            if not ready:
                where=x('getmouselocation','--shell',check=False).replace('\n',' ')
                raise RuntimeError(f'GTK drag source did not report {expected}. {where}')
            actual=src.stdout.readline(128).decode(errors='replace').strip()
            if actual!=expected:
                raise RuntimeError(f'GTK drag event {actual!r}, expected {expected!r}')
            print(actual,flush=True)
        try:
            event('GTK drag source mapped')
            fixture=wait_window('Editor drag fixture')
            x('windowraise',fixture,check=False)
            time.sleep(.65)
            print('DRAG',x('getwindowgeometry',fixture),x('getwindowgeometry',win),flush=True)
            x('mousemove','--window',fixture,'52','34')
            time.sleep(.2)
            x('mousedown','1')
            try:
                time.sleep(.18)
                x('mousemove_relative','38','20')
                event('GTK drag started')
                for a,b in [(210,220),(270,250),(320,290),(365,320),(410,340),(450,360)]:
                    x('mousemove','--window',win,str(a),str(b))
                    time.sleep(.16)
            finally:x('mouseup','1')
            event(f'Offered {len(paths)} local files')
            wait_window('Choose one file' if len(paths)>1 else 'Save your project?')
            print('DROPPED',windows(),flush=True)
        finally:
            if src.poll() is None:src.terminate()
def input_text():
    click('Text')
    time.sleep(.7)
    box=element('Text content',None)
    box.queryComponent().grabFocus()
    key('ctrl+a')
    sample='English 42\nمرحبا ١٢'
    send_text(sample)
    def value():return box.queryText().getText(0,-1)
    print('TEXT-PASTE',repr(value()),flush=True)
    assert value().replace('\r','')==sample,repr(value())
    print('PASS multiline Unicode paste into text field',flush=True)
    key('ctrl+End')
    key('ctrl+shift+u')
    for c in '0628':x('key',c)
    key('Return')
    print('IBUS-COMMIT',repr(value()),flush=True)
    assert value().replace('\r','')==sample+'ب',repr(value())
    print('PASS IBus text composition',flush=True)
    click('Apply')
    time.sleep(1)
def draw_across_edge(win):
    # Release over the options pane. The next stroke must begin independently.
    click('Draw')
    geo=dict(line.split('=',1) for line in x('getwindowgeometry','--shell',win).splitlines() if '=' in line)
    w,h=int(geo['WIDTH']),int(geo['HEIGHT'])
    for shift,points in [(0,[.36,.43,.55,.72,.93]),(30,[.37,.42,.45,.46])]:
        x('mousemove','--window',win,str(int(w*.32)),str(h//2+shift))
        time.sleep(.12)
        x('mousedown','1')
        try:
            for i,p in enumerate(points):
                x('mousemove','--window',win,str(int(w*p)),str(h//2+shift-i*6))
                time.sleep(.10)
        finally:x('mouseup','1')
        time.sleep(.65)
def save_document():
    key('ctrl+s')
    wait_window('Save project')
    path='/home/editor/Edited 01.imedproj'
    filename(path,True)
    until(lambda:Path(path).exists(),14,'Save project')
    import zipfile,json
    with zipfile.ZipFile(path) as f:
        data=json.loads(f.read('manifest.json'))
        marks=data['recipe']['marks']
        assert len(marks)==3 and '١٢ب' in marks[0]['text'],[m['kind'] for m in marks]
        assert all(m['kind'].lower()=='pen' and len(m['points'])>=3 for m in marks[1:])
        print('PASS pointer capture across canvas edge and independent strokes',flush=True)
    print('PASS named save from native chooser',flush=True)
    return path
def export_image(size, name='Export 01.png'):
    key('ctrl+shift+e')
    wait_window('Export image')
    choose=element('Choose file')
    choose.queryComponent().grabFocus()
    time.sleep(.5);key('Return');time.sleep(1.15)
    print('EXPORT PICKER',windows(),flush=True)
    path=str(Path.home()/name)
    filename(path,True)
    wait_window('Image exported')
    with Image.open(path) as f:
        f.load()
        assert f.size==size and f.format=='PNG'
    click('Done')
    print('PASS native export and independent decode',flush=True)
def main():
    app,win=launch()
    print('OPEN',flush=True)
    key('ctrl+o');wait_window('Open image or project')
    source='/opt/fixtures/edges.png'
    second='/opt/fixtures/progressive.jpg'
    before=Path(source).read_bytes()
    filename(source)
    wait_document('edges')
    assert before==Path(source).read_bytes()
    print('PASS native chooser import',flush=True)
    input_text()
    draw_across_edge(win)
    path=save_document()
    export_image(Image.open(source).size)
    click('Shapes');click('Add centered shape')
    drag(win,second,source)
    wait_window('Choose one file')
    click('Cancel')
    until(lambda:'Choose one file' not in windows().values(),15,'Previous file chooser dismissed')
    wait_document('Edited 01')
    assert any('Edited 01' in v and '•' in v for v in windows().values())
    print('PASS multi-file cancel preserved edits',flush=True)
    drag(win,second)
    wait_window('Save your project?')
    click('Keep recovery draft')
    wait_document('progressive')
    print('PASS single file drop and modified transition',flush=True)
    launch_result=run('/opt/app/ImageEditor',path,timeout=14)
    wait_window('Save your project?')
    click('Keep recovery draft')
    wait_document('Edited 01')
    assert app.poll() is None
    assert Path(source).read_bytes()==before
    print('PASS file-manager handoff to existing process',flush=True)
    key('ctrl+w');time.sleep(1)
    wait_window('Image Editor')
    print('DONE-IO',flush=True)
if __name__=='__main__':main()
