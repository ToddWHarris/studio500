# Studio 500 Machine Sim icon: same design language as the Launcher tiles (navy rounded tile, white outlines, green accent).
# A ladder rung (rails + normally-open contact) with a green play triangle: the sim runs the ladder.
# Writes studio500-machine-sim.ico (16 to 256) and PNGs 16 to 256 here, plus the Launcher tile studio500-sim-32.png.
# Run from the repo root:  python3 dev/installer/icons/make-machine-sim-icon.py   (needs Pillow)
from PIL import Image, ImageDraw
import os
NAVY=(13,50,106,255); WHITE=(255,255,255,255); GREEN=(31,138,76,255)
HERE=os.path.dirname(os.path.abspath(__file__))
TILE=os.path.join(HERE,'..','..','..','src','Studio500.Launcher','Assets','studio500-sim-32.png')
def draw(size):
    ss=8; S=size*ss; u=S/32.0
    im=Image.new('RGBA',(S,S),(0,0,0,0)); d=ImageDraw.Draw(im)
    R=lambda a,b,c,e: [a*u,b*u,c*u,e*u]
    d.rounded_rectangle(R(1,1,31,31), radius=6.5*u, fill=NAVY)
    d.rectangle(R(6,7,7.6,25), fill=WHITE)            # left rail
    d.rectangle(R(24.4,7,26,25), fill=WHITE)          # right rail
    d.rectangle(R(7.6,15.2,11.5,16.8), fill=WHITE)    # rung in
    d.rectangle(R(11.5,11.5,13,20.5), fill=WHITE)     # contact bar 1
    d.rectangle(R(15.5,11.5,17,20.5), fill=WHITE)     # contact bar 2
    d.rectangle(R(17,15.2,19.2,16.8), fill=WHITE)     # rung out
    d.polygon([(19.4*u,10.6*u),(24.2*u,16*u),(19.4*u,21.4*u)], fill=GREEN)   # play (sim running), where a coil would be
    return im.resize((size,size), Image.LANCZOS)
sizes=[16,24,32,48,64,128,256]
imgs={s:draw(s) for s in sizes}
for s in sizes: imgs[s].save(os.path.join(HERE,f'studio500-machine-sim-{s}.png'), optimize=True)
imgs[256].save(os.path.join(HERE,'studio500-machine-sim.ico'), sizes=[(s,s) for s in sizes])
imgs[32].save(TILE, optimize=True)
