"""Process-to-window timing and render benchmarks on an isolated desktop."""
import math,os,platform,subprocess,time,selectors
from pathlib import Path
if not Path('/qa/flags').is_file() or os.getuid()!=1000:raise RuntimeError("Disposable guests only")
software=['--software'] if os.environ['SOFTWARE']=='1' else []
large=os.environ['RUN']=='bench48'
print('BENCHMARK SESSION',os.environ['SESSION'],platform.release(),'software',bool(software),flush=True)
profile=os.environ['RUN']=='profile'
launch_only=os.environ['RUN']=='launch'
if launch_only:
    import resource
if not large and not profile:
    times=[]
    for i in range(30):
        # New process and empty data directory every time. OS page cache remains under kernel control.
        if launch_only:
            before=resource.getrusage(resource.RUSAGE_CHILDREN)
        start=time.perf_counter_ns()
        with subprocess.Popen(['/opt/app/ImageEditor','--smoke-test','--launch-only',*software],stdout=subprocess.PIPE) as app:
            try:
                with selectors.DefaultSelector() as sel:
                    sel.register(app.stdout,selectors.EVENT_READ)
                    if not sel.select(40):raise TimeoutError('Window startup')
                line=app.stdout.readline()
                times.append(round((time.perf_counter_ns()-start)/1e6,3))
                assert line.strip()==b'READY',line[:120]
                assert app.wait(timeout=15)==0
            finally:
                if app.poll() is None:app.kill()
        if launch_only:
            # CPU and context switches cover the full child lifetime. The
            # recorded ready time above still ends at the first usable frame.
            end=resource.getrusage(resource.RUSAGE_CHILDREN)
            cpu=(end.ru_utime-before.ru_utime+end.ru_stime-before.ru_stime)*1000
            print('CHILD',i+1,'cpuMs',round(cpu,3),'majorFaults',end.ru_majflt-before.ru_majflt,
                  'involuntarySwitches',end.ru_nivcsw-before.ru_nivcsw,flush=True)
    print('LAUNCH-MS',','.join(map(str,times)),flush=True)
    print('P95-MS',sorted(times)[math.ceil(.95*len(times))-1],flush=True)
if launch_only:raise SystemExit(0)
cmd=['/opt/test/Editor.Tests','--benchmark',*software,*(['--48'] if large else []),*(['--profile'] if profile else [])]
with subprocess.Popen(cmd,cwd='/opt/test') as out:
    try:
        if os.environ['SESSION']=='remote':
            if os.environ.get('DISPLAY')!=':7' or not Path('/tmp/received').is_file():
                raise RuntimeError('Missing disposable viewer')
            def x(*args,wait=10):
                return subprocess.check_output(['xdotool',*args],timeout=wait,text=True).strip()
            window=x('search','--sync','--onlyvisible','--name','Image Editor',wait=30).splitlines()[-1]
            x('windowactivate',window)
            time.sleep(.35)
            if x('getwindowfocus')!=window:x('windowfocus',window)
            assert x('getwindowfocus')==window
            print('REMOTE editor focused',flush=True)
        if out.wait(timeout=440):raise SystemExit(42)
    finally:
        if out.poll() is None:out.kill()
