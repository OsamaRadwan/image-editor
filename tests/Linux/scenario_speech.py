"""Keep Orca's debug text line-buffered while a check waits for actual speech."""
import os
import tty
from pathlib import Path

if (os.environ.get('IE_DISPOSABLE')!='yes' or os.getuid()!=1000
        or not Path('/qa/flags').is_file() or os.environ.get('RUN') not in ('assist','paths')):
    raise SystemExit('Disposable guest only')

# Orca opens its --debug-file in normal text mode. On a regular file a short
# announcement can stay in the buffer until the next control is activated.
# The private terminal requests line buffering. Copy its raw output verbatim.
master, slave = os.openpty()
tty.setraw(slave)
with open('/tmp/speech.log', 'xb', buffering=0) as output:
    ready = Path('/tmp/orca-tty.ready')
    ready.write_text(os.ttyname(slave))
    ready.rename('/tmp/orca-tty')
    while True:
        chunk = os.read(master, 65536)
        if not chunk:
            break
        view = memoryview(chunk)
        while view:
            view = view[output.write(view):]
