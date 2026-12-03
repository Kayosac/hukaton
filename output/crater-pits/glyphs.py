# Element glyphs painted on the pit's standing stones: chunky strokes drawn at 32 px, scaled up nearest (the game's retro look).
from PIL import Image, ImageDraw
import math
S=32
def canvas(): return Image.new("L",(S,S),0)
def save(img,name):
    rgba=Image.new("RGBA",(S,S),(255,255,255,0)); rgba.putalpha(img)
    rgba.resize((128,128),Image.NEAREST).save(name)
def poly(d,pts,w=3):
    d.line(pts,fill=255,width=w,joint="curve")
# fire: a flame with an inner tongue
im=canvas(); d=ImageDraw.Draw(im)
out=[(16,3),(20,10),(25,15),(25,21),(22,27),(16,29),(10,27),(7,21),(8,15),(11,18),(12,11),(16,3)]
poly(d,out); poly(d,[(16,14),(19,20),(18,25),(16,26),(14,25),(13,21),(16,14)],2)
save(im,"pit_glyph_fire.png")
# water: a drop over two waves
im=canvas(); d=ImageDraw.Draw(im)
drop=[(16,2)]+[(16+6*math.sin(a),15+6*math.cos(a)) for a in [i*math.pi/8 for i in range(-6,7)]]+[(16,2)]
drop=[(16,2),(21,10),(22,14),(21,18),(16,20),(11,18),(10,14),(11,10),(16,2)]
poly(d,drop)
for y in (24,29):
    pts=[(3+i,y+2*math.sin(i/2.2)) for i in range(0,27)]
    poly(d,pts,2)
save(im,"pit_glyph_water.png")
# air: three wind strokes curling at their ends
im=canvas(); d=ImageDraw.Draw(im)
def curl(y,x0,x1,r):
    pts=[(x,y) for x in range(x0,x1)]
    cx,cy=x1,y-r
    pts+=[(cx+r*math.sin(a),cy+r*math.cos(a)) for a in [i*math.pi/6 for i in range(0,9)]]
    poly(d,pts,2 if r<4 else 3)
curl(11,3,19,4); curl(19,7,24,4); curl(27,3,15,4)
save(im,"pit_glyph_air.png")
# earth: a mountain with a boulder at its foot
im=canvas(); d=ImageDraw.Draw(im)
poly(d,[(2,28),(12,8),(17,16),(21,11),(30,28),(2,28)])
poly(d,[(9,16),(12,8),(15,13)],2)
d.ellipse((13,21,19,27),outline=255,width=2)
save(im,"pit_glyph_earth.png")
# the backing: a patch of bare stone over the old abstract drawing, ragged at the edge, pixels a touch uneven
import random
random.seed(5)
im=Image.new("RGBA",(S,S),(0,0,0,0))
px=im.load()
for y in range(S):
    for x in range(S):
        dx,dy=(x-15.5)/15.5,(y-15.5)/15.5
        r=math.hypot(dx,dy)
        edge=.86+.1*math.sin(math.atan2(dy,dx)*5+1.3)+.05*math.sin(math.atan2(dy,dx)*11)
        if r<edge:
            v=random.choice([172,176,180,184])
            px[x,y]=(v,v+3,v+6,255)
im.resize((128,128),Image.NEAREST).save("pit_glyph_backing.png")
