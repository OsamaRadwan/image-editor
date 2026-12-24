"""Drive the real X11 app inside the disposable offline desktop. Never run in a user's session."""
import os,sys,time,subprocess,shutil,io
from PIL import Image,ImageChops
from pathlib import Path
if os.environ.get('IE_DISPOSABLE')!='yes' or os.getuid()!=1000 or not Path('/qa/flags').is_file():
    raise SystemExit('Run only inside the disposable guest')
import pyatspi
def run(*args,check=True,timeout=12,input=None):
    result=subprocess.run(args,input=input,stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=timeout)
    if check and result.returncode: raise RuntimeError(str(args[:3])+' '+result.stderr.decode(errors='replace')[:160])
    return result.stdout
def x(*args,**kwargs):return run('xdotool',*args,**kwargs).decode().strip()
def key(name):
    x('key','--clearmodifiers',name)
    time.sleep(.5)
def windows():
    names=x('search','--onlyvisible','--name','.',check=False)
    return {n:x('getwindowname',n,check=False) for n in names.splitlines()}
def until(action,seconds=16,what='condition'):
    t=time.monotonic()
    while time.monotonic()-t<seconds:
        value=action()
        if value:return value
        time.sleep(.25)
    raise RuntimeError('Timeout: '+what+' '+str(windows()))
def tree(n,depth=0):
    if depth>42:return
    yield n
    try:
        for child in n:
            if child:yield from tree(child,depth+1)
    except Exception:return
def apps():
    return list(pyatspi.Registry.getDesktop(0))
def desc(a):
    try:return a.getRoleName()+'='+str(a.name)
    except Exception:return ''
def dump():
    print('WINDOWS',windows(),flush=True)
    for app in apps():
        if 'Avalonia' in desc(app) or 'Image' in desc(app):
            print('AT',desc(app),' '.join(desc(x) for x in tree(app) if x and x.getRoleName() in ('button','push button','text','slider','dialog','frame','entry','combo box','alert'))[:1100],flush=True)
def focus(win):
    key('Escape')
    x('windowactivate',win,check=False)
    time.sleep(.7)
    if x('getwindowfocus',check=False)!=win:
        print('Main window requested focus',x('getactivewindow',check=False),x('getwindowfocus',check=False),flush=True)
        x('windowfocus',win,check=False)
    print('FOCUS',win,x('getwindowfocus'),x('getactivewindow',check=False),flush=True)
def check_display(phase):
    # Window searches alone cannot distinguish an unavailable X server from an
    # editor that has not mapped a window. Never relaunch or mask an early exit.
    reply=subprocess.run(['xprop','-root','_NET_SUPPORTING_WM_CHECK'],
                         stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=6)
    connected=reply.returncode==0
    managed=b'window id #' in reply.stdout.lower()
    print(f'DISPLAY {phase} connected={connected} managed={managed}',flush=True)
    if not connected:
        print(reply.stderr[:192].decode(errors='replace'),flush=True)
    return connected and (managed or os.environ.get('SESSION')=='xvfb')
def launch():
    if not check_display('before-launch'):
        raise RuntimeError('GNOME display unavailable before editor launch')
    with open('/tmp/app.log','wb') as log:
        editor=subprocess.Popen(['/opt/app/ImageEditor','--software'],stdout=log,stderr=subprocess.STDOUT)
    def mapped():
        code=editor.poll()
        if code is not None:
            raise RuntimeError(f'Editor exited before mapping a window (code {code})')
        return 'Image Editor' in windows().values()
    try:
        until(mapped,35,'editor window')
    except (RuntimeError, subprocess.TimeoutExpired):
        check_display('launch-failed')
        raise
    time.sleep(1)
    wins=windows()
    client=run('xprop','-root','_NET_CLIENT_LIST_STACKING').decode().lower()
    print('CLIENT',client)
    for n in wins:
        if wins[n]=='Image Editor': print(n,run('xprop','-id',n,'WM_CLASS','_NET_WM_PID',check=False))
    win=next((k for k,v in wins.items() if v=='Image Editor' and hex(int(k)) in client),max((k for k,v in wins.items() if v=='Image Editor'),key=int))
    focus(win);time.sleep(1)
    return editor,win
def element(name,role='button'):
    def lookup():
        for a in apps():
            if not ('Image Editor' in desc(a) or 'Avalonia' in desc(a)):continue
            for e in tree(a):
                if e.name==name and (not role or e.getRoleName()==role or (role=='button' and e.getRoleName()=='push button')):return e
        return None
    return until(lookup,13,'Accessible '+str(role)+' '+name)
def hear(label, seconds=24):
    """Leave the focused control in place while Orca processes its AT-SPI events."""
    speech = Path('/tmp/speech.log')
    def heard():
        if not speech.is_file():
            return False
        with speech.open('rb') as log:
            log.seek(max(0,log.seek(0,2)-2*1024*1024))
            term = label.lower().encode()
            return any(b'SPEECH OUTPUT' in line and term in line.lower() for line in log)
    until(heard,seconds,'reader announcement of '+label)
    print('HEARD',label,flush=True)


def click(name):
    obj=element(name)
    try:obj.queryComponent().grabFocus()
    except Exception as e:print('FOCUS-ERROR',str(e)[:140],flush=True)
    time.sleep(.45)
    if os.environ.get('IE_LISTEN')=='yes' and name in (
            'Adjust','Apply','Shapes','Add centered shape','1 · Rectangle','Compare original'):
        hear('Rectangle' if name=='1 · Rectangle' else name)
    action=obj.queryAction()
    print('ACTION',name,action.nActions,action.getName(0),flush=True)
    assert action.doAction(0)
    time.sleep(.75)
def main():
    os.environ['IE_LISTEN']='yes'
    editor,win=launch()
    print('HOME',flush=True)
    dump()
    key('Tab');key('Tab');key('Tab')
    key('KP_Insert+KP_5')
    print('INPUT',run('ibus','engine',check=False),flush=True)
    path='/opt/fixtures/edges.png'
    clip=subprocess.Popen(['xclip','-quiet','-selection','clipboard','-t','image/png','-in',path],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    time.sleep(.6)
    key('ctrl+v');time.sleep(3)
    print('ACTIVE',x('getwindowfocus'),windows(),flush=True)
    if not any('Clipboard' in title for title in windows().values()):raise Exception('Paste did not open a project')
    key('ctrl+shift+c');time.sleep(2)
    print('CLIPBOARD',run('xclip','-o','-selection','clipboard','-t','TARGETS',check=False),flush=True)
    data=run('xclip','-o','-selection','clipboard','-t','image/png',check=False)
    print('COPY',len(data),data[:8],flush=True)
    source=Image.open(path).convert('RGBA')
    copied=Image.open(io.BytesIO(data)).convert('RGBA')
    assert copied.size==source.size
    assert ImageChops.difference(copied.getchannel('A'),source.getchannel('A')).getextrema()==(0,0)
    bg=Image.new('RGBA',copied.size,'white')
    delta=ImageChops.difference(Image.alpha_composite(bg,copied),Image.alpha_composite(bg,source))
    assert max(s[1] for s in delta.getextrema())<=2,delta.getextrema()
    print('PASS clipboard size, edge colors and alpha',flush=True)
    click('Adjust')
    slider=element('Brightness','slider')
    slider.queryComponent().grabFocus()
    value=slider.queryValue()
    value.currentValue=24
    time.sleep(.6)
    print('BRIGHTNESS',value.currentValue,'focused',slider.getState().contains(pyatspi.STATE_FOCUSED),flush=True)
    assert int(value.currentValue)==24
    hear('Brightness slider 24')
    click('Apply')
    key('ctrl+shift+c')
    time.sleep(.95)
    edited=run('xclip','-o','-selection','clipboard','-t','image/png')
    changed=Image.open(io.BytesIO(edited)).convert('RGBA')
    assert changed.size==source.size and ImageChops.difference(source,changed).convert('RGB').getbbox()
    assert ImageChops.difference(changed.getchannel('A'),source.getchannel('A')).getextrema()==(0,0)
    for attempt in range(2):
        element('Image canvas',None).queryComponent().grabFocus()
        time.sleep(.3)
        key('ctrl+v')
        until(lambda:'Save your project?' in windows().values(),10,'Paste decision')
        key('Escape')
        until(lambda:'Save your project?' not in windows().values(),10,'Cancel paste')
        assert run('xclip','-o','-selection','clipboard','-t','image/png')==edited
    print('PASS copy of committed edits and repeated paste cancellation',flush=True)
    click('Shapes')
    click('Add centered shape')
    click('Undo');click('Redo')
    click('Select')
    click('1 · Rectangle')
    print('PASS selecting the editable annotation',flush=True)
    click('Compare original');click('Return to edited image')
    key('ctrl+shift+e');time.sleep(.8)
    assert 'Export image' in windows().values()
    hear('Export image')
    click('Cancel');time.sleep(.5)
    from scenario_io import export_image
    export_image(source.size)
    with Image.open('/home/editor/Export 01.png') as edited:
        assert ImageChops.difference(source,edited.convert('RGBA')).convert('RGB').getbbox()
    print('PASS reader session exported actual edits',flush=True)
    key('ctrl+o');time.sleep(2)
    print('DIALOG',windows(),flush=True)
    assert 'Open image or project' in windows().values()
    hear('Open image or project')
    key('Escape')
    print('DONE-ASSIST',flush=True)
    time.sleep(1)
if __name__=='__main__':main()
