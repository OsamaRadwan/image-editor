"""Use Pillow to validate every corner and dimension after EXIF normalization and export."""
from pathlib import Path
from PIL import Image
import sys
root=Path(sys.argv[1])/'orientations'
corners=['RBYG','BRGY','GYBR','YGRB','RYBG','YRGB','GBYR','BGRY']
patches={'R':(255,0,0),'B':(0,0,255),'G':(0,255,0),'Y':(255,255,0)}
checks=0
for index,order in enumerate(corners,1):
    for name,ext,format in [('Png','png','PNG'),('Jpeg','jpg','JPEG'),
                            ('WebpLossy','webp','WEBP'),('WebpLossless','webp','WEBP')]:
        path=root/f'exif-{index}-{name}.{ext}'
        with Image.open(path) as result:
            w,h=result.size
            if result.format!=format or result.getexif().get(274,1)!=1:
                raise ValueError('Unnormalized or incorrect format '+path.name)
            if (w,h)!=((100,160) if index>=5 else (160,100)):
                raise ValueError('Wrong size '+path.name)
            for point,expected in zip(((12,12),(w-13,12),(12,h-13),(w-13,h-13)),order):
                color=result.getpixel(point)
                if max(abs(a-b) for a,b in zip(color[:3],patches[expected]))>10:
                    raise ValueError('Wrong corner '+path.name+' '+str(point)+' '+str(color))
            checks+=1
print(f'PASS independent orientation, metadata and corner checks for {checks} exports')
