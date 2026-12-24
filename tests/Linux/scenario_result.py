"""Guest-private MIME handler for a real GNOME export action."""
import json
import os
from pathlib import Path
import sys
from gi.repository import Gio
from PIL import Image

if os.getuid() != 1000 or not Path('/qa/flags').is_file() or not Path('/qa/release').is_file():
    raise SystemExit("Only available in the disposable release test")
item = Path(Gio.File.new_for_commandline_arg(sys.argv[1]).get_path())
if item.is_dir():
    result = Path('/tmp/checked-folder')
else:
    result = Path('/tmp/checked-image')
    with Image.open(item) as image:
        image.load()
        assert image.size == (120, 192) and image.format == 'PNG'
receipt = result.with_suffix('.tmp')
receipt.write_text(json.dumps(dict(path=str(item), count=len(sys.argv)-1)))
receipt.replace(result)
