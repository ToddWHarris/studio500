# Studio 500 View (HMI) window icon, redrawn from the suite's Launcher tile studio500-hmi-32.png (same design, colours and
# geometry, in 32-unit space): navy rounded tile, white HMI bezel outline with stand, green status dot.
from PIL import Image, ImageDraw
import shutil, os
NAVY=(13,50,106,255); WHITE=(255,255,255,255); GREEN=(31,138,76,255)
HERE=os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT=os.path.join(HERE,'src','Studio500.View','Assets')
TILE=os.path.join(HERE,'..','src','Studio500.Launcher','Assets','studio500-hmi-32.png')   # the suite Launcher tile (repo layout view/ beside src/)
def draw(size):
    ss=8; S=size*ss; u=S/32.0
    im=Image.new('RGBA',(S,S),(0,0,0,0)); d=ImageDraw.Draw(im)
    R=lambda a,b,c,e: [a*u,b*u,c*u,e*u]
    d.rounded_rectangle(R(1,1,31,31), radius=6.5*u, fill=NAVY)
    sw=max(1.0, 1.0)*u
    d.rounded_rectangle(R(8,8,25,21), radius=1.6*u, outline=WHITE, width=round(sw))   # bezel
    d.rectangle(R(15,21,17,22), fill=WHITE)    # neck
    d.rounded_rectangle(R(11,22,19,24), radius=0.4*u, fill=WHITE)  # base
    d.ellipse(R(18,10,23,15), fill=GREEN)      # status dot
    return im.resize((size,size), Image.LANCZOS)
sizes=[16,24,32,48,64,128,256]
imgs={}
for s in sizes:
    p=f'{OUT}/studio500-view-{s}.png'
    if s==32: shutil.copyfile(TILE,p)        # the Launcher tile itself, byte for byte
    else: draw(s).save(p, optimize=True)
    imgs[s]=Image.open(p).convert('RGBA')
imgs[256].save(f'{OUT}/studio500-view.ico', sizes=[(s,s) for s in sizes])
# preview: each size at 1:1 on light and dark strips, plus 32 vs our 32-style redraw x8
W=1100; H=600
pv=Image.new('RGBA',(W,H),(236,238,241,255)); dd=ImageDraw.Draw(pv)
dd.rectangle([0,300,W,H],fill=(40,44,52,255))
x=20
for s in sizes:
    pv.alpha_composite(imgs[s],(x,20+(256-s)//2 if s<256 else 20)); pv.alpha_composite(imgs[s],(x,300+20+(256-s)//2 if s<256 else 320)); x+=s+24
tile8=Image.open(TILE).convert('RGBA').resize((128,128),Image.NEAREST); red=draw(256).resize((128,128),Image.LANCZOS)
pv.alpha_composite(tile8,(W-300,140)); pv.alpha_composite(red,(W-150,140))
dd.text((W-300,272),"Launcher 32px x4 / redraw",fill=(0,0,0,255))
pv.save('view-icon-preview.png')
print(sorted(os.listdir(OUT)))
