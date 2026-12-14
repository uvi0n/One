from PIL import Image,ImageDraw,ImageFont,ImageFilter
from pathlib import Path
import math
P=Path.cwd()
font_path=Path(r'C:\Windows\Fonts')
def font(name,size):
    return ImageFont.truetype(str(font_path/name),size)
def gradient(size,lo,hi):
    im=Image.new("RGB",size)
    d=ImageDraw.Draw(im)
    for y in range(size[1]):
        t=y/max(1,size[1]-1)
        rgb=tuple(round(a+(b-a)*t) for a,b in zip(lo,hi))
        d.line((0,y,size[0],y),fill=rgb)
    return im

icon=Image.new("RGBA",(512,512))
mask=Image.new("L",icon.size)
ImageDraw.Draw(mask).rounded_rectangle((22,22,490,490),radius=112,fill=255)
icon.paste(gradient(icon.size,(37,59,80),(12,20,30)),(0,0),mask)
d=ImageDraw.Draw(icon)
d.rounded_rectangle((24,24,487,487),radius=109,outline=(101,148,185),width=5)
d.rounded_rectangle((37,37,474,474),radius=98,outline=(35,59,80),width=3)
# A single small island, divided into a lit starting point and three audio beats.
d.rounded_rectangle((78,179,434,333),radius=77,fill=(10,21,34),outline=(100,175,226),width=5)
d.ellipse((118,223,184,289),fill=(134,222,255))
for x,h in ((273,26),(310,50),(347,35),(381,22)):
    d.rounded_rectangle((x,256-h//2,x+10,256+h//2),radius=5,fill=(215,244,255))
d.arc((40,41,472,473),190,342,fill=(146,202,234),width=4)
icon.save(P/'Assets/icon.ico',sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
icon.resize((256,256),Image.Resampling.LANCZOS).save(P/'docs/icon.png',optimize=True)

brand=P/'docs/brand'
def write_svg(name,s):
    (brand/name).write_text(s,encoding='utf-8')
pill='''<rect x="39" y="89.5" width="178" height="77" rx="38.5" fill="#0a1522" stroke="#64afe2" stroke-width="2.5"/><circle cx="75.5" cy="128" r="16.5" fill="#86deff"/><path d="M139 121v14m18-20v26m18-22v18m18-15v12" fill="none" stroke="#d7f4ff" stroke-width="5" stroke-linecap="round"/>'''
symbol='''<rect x="11" y="11" width="234" height="234" rx="55" fill="url(#tile)" stroke="#6594b9" stroke-width="2.5"/><rect x="18" y="18" width="220" height="220" rx="49" fill="none" stroke="#233b50" stroke-width="1.5"/>'''+pill
defs='''<linearGradient id="tile" x2="0" y2="100%"><stop stop-color="#253b50"/><stop offset="1" stop-color="#0c141e"/></linearGradient>'''
write_svg('one-icon.svg','<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256" role="img"><title>One</title><defs>'+defs+'</defs>'+symbol+'</svg>')
write_svg('one-glass.svg','''<svg xmlns="http://www.w3.org/2000/svg" width="960" height="246" viewBox="0 0 960 246" role="img">
<title>One — Windows desktop island</title>
<defs>'''+defs+'''<linearGradient id="back" x2="100%" y2="100%"><stop stop-color="#142437"/><stop offset=".58" stop-color="#0d1724"/><stop offset="1" stop-color="#142838"/></linearGradient></defs>
<rect x="1" y="1" width="958" height="244" rx="30" fill="url(#back)" stroke="#345167" stroke-width="2"/>
<path d="M536 245L761 1M614 245L839 1M692 245L917 1" stroke="#203c51" opacity=".8"/>
<path d="M30 198H930" stroke="#2b485d"/>
<g transform="translate(736 27) scale(.60)">'''+symbol+'''</g>
<text x="54" y="57" fill="#86deff" style="font:600 16px system-ui,Segoe UI,sans-serif;letter-spacing:4px">WINDOWS DESKTOP ISLAND</text>
<text x="52" y="130" fill="#f3f8fd" style="font:750 76px system-ui,Segoe UI,sans-serif;letter-spacing:-3px">One</text>
<text x="56" y="165" fill="#b5ccde" style="font:500 19px system-ui,Segoe UI,sans-serif">МУЗЫКА   /   ВИДЖЕТЫ   /   ЗВУК</text>
<text x="55" y="226" fill="#b5ccde" style="font:500 14px system-ui,Segoe UI,sans-serif;letter-spacing:2px">WINDOWS 10 / 11</text>
<text x="903" y="226" text-anchor="end" fill="#b5ccde" style="font:500 14px system-ui,Segoe UI,sans-serif;letter-spacing:2px">UVI0N</text>
</svg>''')
def button(name,label,w,filled,path):
    bg,stroke,fg=('#8bdcfa','#9be6ff','#102333') if filled else ('#162536','#49677d','#dcecf8')
    write_svg(name,f'''<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="54" viewBox="0 0 {w} 54" role="img"><title>{label}</title><rect x="1" y="1" width="{w-2}" height="52" rx="14" fill="{bg}" stroke="{stroke}" stroke-width="2"/><path d="{path}" fill="none" stroke="{fg}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/><text x="{52 if filled else 43}" y="34" fill="{fg}" style="font:650 18px system-ui,Segoe UI,sans-serif">{label}</text></svg>''')
button('releases.svg','Скачать One',244,True,'M31 15v15m-6-6l6 6 6-6m-15 7v5h18v-5')
button('download-source.svg','Исходный код',204,False,'M27 21l-7 6 7 6m4-15l-3 18m4-15l7 6-7 6')

for name,size in [('wizard.bmp',(164,314)),('wizard-small.bmp',(64,64))]:
    w,h=size
    canvas=gradient(size,(22,40,58),(8,15,24))
    dd=ImageDraw.Draw(canvas)
    if w==164:
        for i in [68,104,140,176]:
            dd.line((i,0,i-97,314),fill=(30,57,79),width=1)
        tile=icon.resize((108,108),Image.Resampling.LANCZOS)
        canvas.paste(tile,(28,46),tile)
        dd.text((w/2,179),'One',fill='#e8f4ff',font=font('segoeuib.ttf',36),anchor='mm')
        dd.text((w/2,210),'DESKTOP ISLAND',fill='#9ccce7',font=font('segoeui.ttf',10),anchor='mm')
        dd.line((36,245,128,245),fill='#30516c')
        dd.text((w/2,275),'WINDOWS',fill='#c0d7e9',font=font('segoeuib.ttf',11),anchor='mm')
    else:
        tile=icon.resize((62,62),Image.Resampling.LANCZOS)
        canvas.paste(tile,(1,1),tile)
    canvas.save(P/'installer'/name)
print('brand and setup ready')
