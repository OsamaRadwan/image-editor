"""Synthetic codec interoperability test data. No personal or third-party images.
Run with Pillow 13.0.0 and its bundled LittleCMS, libjpeg, libwebp libraries.
"""
from pathlib import Path
import hashlib,io,json,struct,zlib
from PIL import Image,ImageCms,ImageDraw,ImageFilter,ImageOps,PngImagePlugin
from PIL import __version__ as version

here=Path(__file__).parent
def save(n,b): (here/n).write_bytes(b)
def color_profile(p3):
    # D50-adapted Display P3 matrix with sRGB transfer curve.
    data=bytearray(ImageCms.ImageCmsProfile(ImageCms.createProfile('sRGB')).tobytes())
    data[24:36]=struct.pack('>6H',2026,1,1,0,0,0)
    data[84:100]=bytes(16)
    if p3:
        columns={b'rXYZ':(.515102,.241182,-.001049),b'gXYZ':(.291965,.692236,.041881),b'bXYZ':(.157153,.066581,.784378)}
        for i in range(struct.unpack_from('>I',data,128)[0]):
            name,start,size=struct.unpack_from('>4sII',data,132+12*i)
            if name in columns:struct.pack_into('>iii',data,start+8,*(round(v*65536) for v in columns[name]))
    return bytes(data)

def jpeg_app(chunk,data):
    return bytes((0xff,chunk))+struct.pack('>H',len(data)+2)+data
def extra_png(tag,body):
    return struct.pack('>I',len(body))+tag+body+struct.pack('>I',zlib.crc32(tag+body))
def to_bytes(image,kind,**kwargs):
    f=io.BytesIO()
    image.save(f,kind,**kwargs)
    return f.getvalue()

img=Image.new('RGB',(192,120),'white')
paint=ImageDraw.Draw(img)
patches=[(170,73,112),(85,180,150),(253,210,74),(25,100,244)]
for i,c in enumerate(patches):
    paint.rectangle((i*48,0,(i+1)*48-1,119),fill=c)
for col in range(0,192,16):paint.line((col,110,col+10,100),fill='white',width=2)
im2=ImageOps.mirror(img)
meta=Image.Exif();meta[271]='v1 synthetic camera';meta[272]='private-location-test'
img.save(here/'progressive.jpg',quality=97,progressive=True,subsampling=0,exif=meta)
img.convert('L').save(here/'gray.jpg',quality=95)
img.convert('CMYK').save(here/'reject-cmyk.jpg',quality=96)
img.save(here/'rgb24.bmp')
img.convert('RGBA').save(here/'rgba32.bmp')
img.convert('P',palette=Image.Palette.ADAPTIVE,colors=8).save(here/'indexed.bmp')
img.convert('1').save(here/'mono.bmp')
img.convert('P',palette=Image.Palette.ADAPTIVE,colors=8).save(here/'indexed.png',bits=4)
img.convert('I;16').save(here/'reject-16bit.png')
img.save(here/'reject-animated.gif',save_all=True,append_images=[im2],duration=150)
img.save(here/'reject-animated.webp',save_all=True,append_images=[im2],duration=150)
img.save(here/'reject-animated.png',save_all=True,append_images=[im2],duration=150)
img.save(here/'reject-tiff.tif',compression='tiff_lzw')
png=to_bytes(img,'PNG')
save('reject-hdr.png',png[:33]+extra_png(b'cICP',bytes((9,16,0,1)))+png[33:])
save('srgb-cicp.png',png[:33]+extra_png(b'cICP',bytes((1,13,0,1)))+png[33:])
save('reject-bad-crc.png',png[:-1]+bytes((png[-1]^1,)))
save('reject-profile.png',png[:33]+extra_png(b'iCCP',b'bad\0\0'+zlib.compress(b'nonsense'))+png[33:])
save('reject-profile-large.png',png[:33]+extra_png(b'iCCP',b'bad\0\0'+zlib.compress(bytes(6*1024*1024)))+png[33:])
jpg=(here/'progressive.jpg').read_bytes()
save('reject-interrupted.jpg',jpg[:-130])
save('reject-truncated.jpg',jpg[:-2])
save('reject-hdr.jpg',jpg[:2]+jpeg_app(225,b'http://ns.adobe.com/xap/1.0/\0hdrgm:Version="1.0"')+jpg[2:])
save('reject-mpo.jpg',jpg[:2]+jpeg_app(226,b'MPF\0bad')+jpg[2:])
save('reject-icc.jpg',jpg[:2]+jpeg_app(226,b'ICC_PROFILE\0\x01\x02incomplete')+jpg[2:])
save('reject-second.jpg',jpg+jpg)
save('reject-segment.jpg',jpg[:2]+b'\xff\xe1\xff\xff'+jpg[2:])
p3=color_profile(True)
srgb=color_profile(False)
img.save(here/'srgb.png',icc_profile=srgb)
img.save(here/'display-p3.png',icc_profile=p3)
img.save(here/'display-p3.jpg',quality=100,subsampling=0,icc_profile=p3)
img.save(here/'display-p3.webp',lossless=True,icc_profile=p3)
img.save(here/'lossy.webp',quality=85)
webp=to_bytes(img,'WEBP',lossless=True)
save('reject-truncated.webp',webp[:-6])
ref=ImageCms.profileToProfile(img,ImageCms.ImageCmsProfile(io.BytesIO(p3)),ImageCms.ImageCmsProfile(io.BytesIO(srgb)),outputMode='RGB')
alpha=Image.new('L',img.size,0)
ImageDraw.Draw(alpha).ellipse((5,5,176,112),fill=255)
alpha=alpha.filter(ImageFilter.GaussianBlur(3))
img.putalpha(alpha)
img.save(here/'edges.png')
img.save(here/'edges.webp',lossless=True)
(here/'reference.json').write_text(json.dumps(dict(pillow=version,
    p3=[ref.getpixel((24+i*48,30)) for i in range(4)],raw=patches,
    sha256={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(here.iterdir()) if p.suffix in ['.png','.jpg','.bmp','.tif','.webp','.gif']}),indent=2)+'\n',newline='\n')
print('Generated fixtures in',here, 'P3 > sRGB', [ref.getpixel((24+i*48,30)) for i in range(4)])
