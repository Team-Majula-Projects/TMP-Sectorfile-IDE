"""Satellite tracing canvas; all Tk work stays on the UI thread."""
import io
import math
import os
import re
import uuid
import queue
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from urllib.request import Request, urlopen
import tkinter as tk
from tkinter import ttk, filedialog, messagebox, simpledialog
from PIL import Image, ImageDraw, ImageTk, ImageColor, ImageEnhance, ImageFont

TILE_URL='https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}'
PROVIDERS={
    'Google': ('https://mt1.google.com/vt/lyrs=s&x={x}&y={y}&z={z}', '© Google'),
    'Yandex': ('https://sat01.maps.yandex.net/tiles?l=sat&x={x}&y={y}&z={z}', '© Яндекс'),
    'Esri': (TILE_URL, 'Esri World Imagery · Esri, Maxar, Earthstar Geographics, GIS User Community'),
}
DRAWING_COLORS={
    'APRON':('APRON','#2a2a2a'),
    'BUILDING':('BUILDING','#00c7ff'),
    'COAST':('COAST','#272727'),
    'DANGER':('DANGER','#c1ff00'),
    'PIER':('PIER','#002412'),
    'PROHIBIT':('PROHIBITED','#ff0000'),
    'RESTRICT':('RESTRICTED','#ffa300'),
    'RUNWAY':('RUNWAY','#20201f'),
    'STOPBAR':('STOPBAR','#ff0000'),
    'TAXI_CENTER':('TAXIWAYCENTER','#ffd200'),
    'TAXIWAY':('TAXIWAY','#ffba00'),
}
SIZE_UNITS={'m':1.0,'ft':0.3048,'NM':1852.0}

def rotate_points(points,anchor,degrees):
    """Clockwise rotation in the local metric plane."""
    angle=math.radians(degrees);factor=max(.001,math.cos(math.radians(anchor[1])))
    cosine,sine=math.cos(angle),math.sin(angle)
    return [(anchor[0]+((x-anchor[0])*factor*cosine+(y-anchor[1])*sine)/factor,
             anchor[1]-(x-anchor[0])*factor*sine+(y-anchor[1])*cosine) for x,y in points]

def rotate_geometry(value,anchor,degrees):
    if not degrees:return value
    from coordinates import coordinate_pairs
    rows=[]
    for row in value.splitlines(keepends=True):
        pairs=coordinate_pairs(row) if not row.lstrip().startswith('//') else []
        for lon,lat,start,end in reversed(pairs):
            x,y=rotate_points([(lon,lat)],anchor,degrees)[0]
            row=row[:start]+f'{coordinate(y,True)};{coordinate(x,False)}'+row[end:]
        rows.append(row)
    return ''.join(rows)

def arc_points(anchor,radius,start,end):
    """Bearings run clockwise from north; equal bearings describe a full circle."""
    if not all(math.isfinite(v) for v in (radius,start,end)) or radius<=0:
        raise ValueError('Radius must be positive')
    span=(end-start)%360 or 360
    count=max(2,math.ceil(span/5))
    lon,lat=map(math.radians,anchor)
    distance=radius/6371008.8
    result=[]
    for i in range(count+1):
        angle=math.radians(start+span*i/count)
        y=math.asin(math.sin(lat)*math.cos(distance)+math.cos(lat)*math.sin(distance)*math.cos(angle))
        x=lon+math.atan2(math.sin(angle)*math.sin(distance)*math.cos(lat),math.cos(distance)-math.sin(lat)*math.sin(y))
        result.append(((math.degrees(x)+180)%360-180,math.degrees(y)))
    return result

def bearing_distance(anchor,end):
    lon,lat=map(math.radians,anchor);x,y=map(math.radians,end)
    delta=x-lon
    bearing=math.degrees(math.atan2(math.sin(delta)*math.cos(y),
                          math.cos(lat)*math.sin(y)-math.sin(lat)*math.cos(y)*math.cos(delta)))%360
    a=math.sin((y-lat)/2)**2+math.cos(lat)*math.cos(y)*math.sin(delta/2)**2
    return bearing,6371008.8*2*math.asin(math.sqrt(min(1,a)))

def glyph_contours(image):
    """Trace oriented pixel boundaries, then discard staircase vertices."""
    pixels=image.load();width,height=image.size
    def filled(x,y):return 0<=x<width and 0<=y<height and pixels[x,y]>=128
    edges={}
    for y in range(height):
        for x in range(width):
            if not filled(x,y):continue
            for a,b,outside in [((x,y),(x+1,y),not filled(x,y-1)),
                                ((x+1,y),(x+1,y+1),not filled(x+1,y)),
                                ((x+1,y+1),(x,y+1),not filled(x,y+1)),
                                ((x,y+1),(x,y),not filled(x-1,y))]:
                if outside:edges.setdefault(a,[]).append(b)
    def simplify(points,tolerance=.65):
        if len(points)<=2:return points
        a,b=points[0],points[-1];dx,dy=b[0]-a[0],b[1]-a[1]
        length=dx*dx+dy*dy
        best,index=0,0
        for i,p in enumerate(points[1:-1],1):
            t=max(0,min(1,((p[0]-a[0])*dx+(p[1]-a[1])*dy)/length)) if length else 0
            distance=math.hypot(p[0]-a[0]-t*dx,p[1]-a[1]-t*dy)
            if distance>best:best,index=distance,i
        if best<=tolerance:return [a,b]
        return simplify(points[:index+1],tolerance)[:-1]+simplify(points[index:],tolerance)
    contours=[]
    while edges:
        start=next(iter(edges));current=start;loop=[start]
        while True:
            choices=edges[current]
            # At a diagonal junction keep the filled pixels on the right.
            if len(choices)>1 and len(loop)>1:
                previous=loop[-2];dx,dy=current[0]-previous[0],current[1]-previous[1]
                target=min(choices,key=lambda p:-(dx*(p[1]-current[1])-dy*(p[0]-current[0])))
                choices.remove(target)
            else:target=choices.pop()
            if not choices:del edges[current]
            current=target
            if current==start:break
            loop.append(current)
        if len(loop)>=3:
            split=max(range(len(loop)),key=lambda i:(loop[i][0]-start[0])**2+(loop[i][1]-start[1])**2)
            reduced=simplify(loop[:split+1])[:-1]+simplify(loop[split:]+[start])[:-1]
            if len(reduced)>=3:contours.append(reduced)
    return contours

def joined_glyph(contours):
    """Join counters and detached marks with retraced zero-width bridges."""
    if not contours:return []
    def area(loop):return sum(a[0]*b[1]-b[0]*a[1] for a,b in zip(loop,loop[1:]+loop[:1]))
    contours=sorted(contours,key=lambda c:abs(area(c)),reverse=True)
    joined=contours[0]
    for loop in contours[1:]:
        _,i,j=min(((a[0]-b[0])**2+(a[1]-b[1])**2,i,j)
                  for i,a in enumerate(joined) for j,b in enumerate(loop))
        ring=loop[j:]+loop[:j]
        joined=joined[:i+1]+ring+[ring[0],joined[i]]+joined[i+1:]
    return joined

def glyph_strokes(image):
    """Thin the glyph to its medial strokes without outlining its border."""
    pixels=image.load()
    ink={(x,y) for y in range(image.height) for x in range(image.width) if pixels[x,y]>=128}
    offsets=((0,-1),(1,-1),(1,0),(1,1),(0,1),(-1,1),(-1,0),(-1,-1))
    changed=True
    while changed:
        changed=False
        for phase in (0,1):
            remove=[]
            for x,y in ink:
                n=[(x+dx,y+dy) in ink for dx,dy in offsets]
                if not 2<=sum(n)<=6:continue
                if sum(not n[i] and n[(i+1)%8] for i in range(8))!=1:continue
                if phase==0:
                    allowed=not(n[0] and n[2] and n[4]) and not(n[2] and n[4] and n[6])
                else:allowed=not(n[0] and n[2] and n[6]) and not(n[0] and n[4] and n[6])
                if allowed:remove.append((x,y))
            if remove:ink.difference_update(remove);changed=True
    adjacency={}
    for x,y in ink:
        neighbours=[]
        for dx,dy in offsets:
            target=(x+dx,y+dy)
            if target not in ink:continue
            if dx and dy and ((x+dx,y) in ink or (x,y+dy) in ink):continue
            neighbours.append(target)
        adjacency[(x,y)]=neighbours
    unused={tuple(sorted((a,b))) for a,neighbours in adjacency.items() for b in neighbours}
    def simplify(points):
        if len(points)<=2:return points
        a,b=points[0],points[-1];dx,dy=b[0]-a[0],b[1]-a[1];length=dx*dx+dy*dy
        best,index=0,0
        for i,p in enumerate(points[1:-1],1):
            t=max(0,min(1,((p[0]-a[0])*dx+(p[1]-a[1])*dy)/length)) if length else 0
            distance=math.hypot(p[0]-a[0]-t*dx,p[1]-a[1]-t*dy)
            if distance>best:best,index=distance,i
        if best<=.8:return [a,b]
        return simplify(points[:index+1])[:-1]+simplify(points[index:])
    strokes=[]
    starts=sorted(adjacency,key=lambda p:(len(adjacency[p])==2,p))
    for start in starts:
        for neighbour in adjacency[start]:
            edge=tuple(sorted((start,neighbour)))
            if edge not in unused:continue
            unused.remove(edge);stroke=[start,neighbour];previous,current=start,neighbour
            while len(adjacency[current])==2:
                following=next(p for p in adjacency[current] if p!=previous)
                edge=tuple(sorted((current,following)))
                if edge not in unused:break
                unused.remove(edge);stroke.append(following);previous,current=current,following
                if current==start:break
            strokes.append(simplify(stroke))
    # Preserve dots as a short line rather than dropping isolated pixels.
    strokes.extend([[(x-.5,y),(x+.5,y)] for (x,y),neighbours in adjacency.items() if not neighbours])
    return strokes

def text_geometry(text,anchor,height,polygon,color):
    """Height applies to each line; blank lines retain their vertical spacing."""
    if not text.strip() or not math.isfinite(height) or height<=0:raise ValueError('Invalid text or height')
    lines=text.replace('\r\n','\n').replace('\r','\n').split('\n')
    unit=6371008.8*math.pi/180
    result=['// Text geometry\n']
    for index,line in enumerate(lines):
        if not line.strip():continue
        origin=(anchor[0],anchor[1]-index*height*1.4/unit)
        value=single_line_text_geometry(line,origin,height,polygon,color)
        result.append(value.removeprefix('// Text geometry\n'))
    return ''.join(result)

def single_line_text_geometry(text,anchor,height,polygon,color):
    """One TFL polygon per glyph; GEO uses the same simplified outlines."""
    if not text.strip() or not math.isfinite(height) or height<=0:raise ValueError('Invalid text or height')
    font=ImageFont.truetype(str(Path(os.environ.get('WINDIR','C:/Windows'))/'Fonts'/'arial.ttf'),96)
    bounds=font.getbbox(text)
    rows=max(1,bounds[3]-bounds[1]);scale=height/rows;unit=6371008.8*math.pi/180
    factor=max(.001,math.cos(math.radians(anchor[1])))
    result=['// Text geometry\n'];advance=0;line_strokes=[]
    for char in text:
        box=font.getbbox(char)
        image=Image.new('L',(max(1,box[2]-box[0]),max(1,box[3]-box[1])))
        ImageDraw.Draw(image).text((-box[0],-box[1]),char,font=font,fill=255)
        contours=glyph_contours(image) if polygon else []
        def point(p):
            x=advance+box[0]+p[0]-bounds[0];y=box[1]+p[1]-bounds[1]
            return anchor[0]+x*scale/(unit*factor),anchor[1]+(rows-y)*scale/unit
        if polygon:
            contour=joined_glyph(contours)
            if contour:result.append(serialize([point(p) for p in contour],True,color))
        else:
            for stroke in glyph_strokes(image):
                line_strokes.append([(advance+box[0]+x-bounds[0],box[1]+y-bounds[1]) for x,y in stroke])
        advance+=font.getlength(char)
    if not polygon and line_strokes:
        top=min(y for stroke in line_strokes for x,y in stroke)
        bottom=max(y for stroke in line_strokes for x,y in stroke)
        stroke_scale=height/max(1,bottom-top)
        for stroke in line_strokes:
            points=[(anchor[0]+x*stroke_scale/(unit*factor),anchor[1]+(bottom-y)*stroke_scale/unit) for x,y in stroke]
            result.append(serialize(points,False,color))
    return ''.join(result)

def world(lon,lat,zoom,elliptical=False):
    size=256*2**zoom
    lat=max(-85.05112878,min(85.05112878,lat))
    phi=math.radians(lat)
    mercator=math.asinh(math.tan(phi))
    if elliptical:
        eccentricity=0.0818191908426
        mercator-=eccentricity*math.atanh(eccentricity*math.sin(phi))
    return (lon+180)/360*size,(1-mercator/math.pi)/2*size

def geographic(x,y,zoom,elliptical=False):
    size=256*2**zoom
    mercator=math.pi*(1-2*y/size)
    phi=math.atan(math.sinh(mercator))
    if elliptical:
        eccentricity=0.0818191908426
        for _ in range(10):
            phi=math.atan(math.sinh(mercator+eccentricity*math.atanh(eccentricity*math.sin(phi))))
    return (x/size*360-180),math.degrees(phi)

def coordinate(value,latitude):
    total=round(abs(value)*3600000)
    degrees,remainder=divmod(total,3600000)
    minutes,remainder=divmod(remainder,60000)
    seconds,millis=divmod(remainder,1000)
    prefix=('N' if value>=0 else 'S') if latitude else ('E' if value>=0 else 'W')
    return f'{prefix}{degrees:03}.{minutes:02}.{seconds:02}.{millis:03}'

def serialize(points,polygon,color='WHITE'):
    pairs=[f'{coordinate(lat,True)};{coordinate(lon,False)};' for lon,lat in points]
    if polygon:
        if not color.startswith(('#', '$', '0x', '%')):
            color = '<'+color.strip('<>')+'>'
        return f'// Drawn polygon\nSTATIC;{color};1;{color};\n'+'\n'.join(pairs)+'\n'
    color = color.strip('<>')
    return '//\n'+'\n'.join(a+b+color+';' for a,b in zip(pairs,pairs[1:]))+'\n'

def shape_points(kind,anchor,end=None,radius=None):
    """Construct figures in a local metric plane, independent of tile provider."""
    lon,lat=anchor
    factor=max(.001,math.cos(math.radians(lat)))
    unit=6371008.8*math.pi/180
    def point(x,y):return lon+x/(unit*factor),lat+y/unit
    if end is not None:
        dx=(end[0]-lon)*unit*factor;dy=(end[1]-lat)*unit
    if kind=='circle':
        radius=math.hypot(dx,dy) if radius is None else radius
        if not math.isfinite(radius) or radius<=0:raise ValueError('Radius must be positive')
        return [point(radius*math.cos(i*math.tau/72),radius*math.sin(i*math.tau/72)) for i in range(72)]
    if kind=='square':
        side=max(abs(dx),abs(dy))
        dx=math.copysign(side,dx);dy=math.copysign(side,dy)
    if dx==0 or dy==0:raise ValueError('Shape dimensions must be positive')
    return [anchor,point(dx,0),point(dx,dy),point(0,dy)]

def tool_icon(name,master):
    image=Image.new('RGBA',(96,96))
    draw=ImageDraw.Draw(image)
    color='#e8e8e8'
    def line(points,fill=color,width=1.7):
        draw.line([(round(x*4),round(y*4)) for x,y in points],fill=fill,width=round(width*4),joint='curve')
    def circle(x,y,fill=color):
        draw.ellipse(tuple(round(v*4) for v in (x-1.6,y-1.6,x+1.6,y+1.6)),fill=fill)
    if name=='pan':
        # One continuous contour avoids overlapping strokes between fingers.
        line([(7,13),(7,6),(7.4,5.3),(8.2,5),(9,5.3),(9.4,6),(9.4,10),
              (9.4,3.8),(9.8,3.1),(10.6,2.8),(11.4,3.1),(11.8,3.8),(11.8,10),
              (11.8,4.8),(12.2,4.1),(13,3.8),(13.8,4.1),(14.2,4.8),(14.2,11),
              (14.2,7),(14.6,6.3),(15.4,6),(16.2,6.3),(16.6,7),
              (16.6,15),(16.2,17.5),(15,19.5),(13.2,21),(9,21),
              (7,19.5),(5.5,17),(2.8,12.5),(2.8,11.7),(3.4,11.1),
              (4.2,11),(5,11.5),(7,13)],width=1.25)
    elif name=='edit':
        line([(3,19),(8,10),(17,18)],fill='#a9b5c4')
        circle(3,19);circle(8,10,fill='#ffb74b');circle(17,18)
        line([(11,10),(17,4),(20,7),(14,13),(10,14),(11,10)])
        line([(16,5),(19,8)])
    elif name in ('line','polygon'):
        points={'line':[(4,19),(19,5)],'polygon':[(4,17),(8,4),(20,8),(18,20),(4,17)]}[name]
        line(points)
        for x,y in points:circle(x,y)
    elif name=='transform':
        line([(5,3),(5,20),(9,15),(13,21),(16,19),(12,13),(19,13),(5,3)],width=1.5)
    elif name=='satellite':
        draw.ellipse((12,12,84,84),outline=color,width=6)
        draw.ellipse((32,12,64,84),outline=color,width=4)
        line([(3,12),(21,12)],width=1.2)
    elif name=='rectangle':
        line([(3,6),(21,6),(21,18),(3,18),(3,6)],width=1.8)
    elif name=='circle':
        draw.ellipse((16,16,80,80),outline=color,width=7)
        circle(12,12,fill='#65d6a0')
        line([(12,12),(19,12)],fill='#a9b5c4',width=1.2)
    elif name=='text':
        line([(4,5),(20,5)],width=2.2)
        line([(12,5),(12,20)],width=2.2)
        line([(8,20),(16,20)],width=2.2)
    elif name in ('point','insert'):
        if name=='insert':line([(3,18),(21,6)],fill='#a9b5c4')
        circle(9,14)
        line([(17,9),(17,17)],fill='#65d6a0',width=2)
        line([(13,13),(21,13)],fill='#65d6a0',width=2)
    elif name=='finish':line([(4,12),(10,18),(21,5)],fill='#65d6a0',width=2.2)
    elif name=='undo':
        line([(9,5),(4,10),(9,15)])
        line([(4,10),(14,10),(18,11),(20,14),(20,17),(18,20),(14,21)])
    elif name=='cancel':
        line([(6,6),(18,18)],fill='#ef8888')
        line([(18,6),(6,18)],fill='#ef8888')
    elif name=='delete':
        line([(5,6),(19,6)])
        line([(9,6),(9,3),(15,3),(15,6)])
        line([(7,6),(8,21),(16,21),(17,6)])
        line([(10,10),(10,17)]);line([(14,10),(14,17)])
    return ImageTk.PhotoImage(image.resize((22,22),Image.Resampling.LANCZOS),master=master)

class ToolTip:
    def __init__(self,widget,text):
        self.widget,self.text=widget,text
        self.timer=None
        self.window=None
        widget.bind('<Enter>',self.schedule,add='+')
        widget.bind('<FocusIn>',self.schedule,add='+')
        for event in ('<Leave>','<FocusOut>','<ButtonPress>','<Destroy>'):
            widget.bind(event,self.hide,add='+')

    def schedule(self,event=None):
        self.hide()
        self.timer=self.widget.after(450,self.show)

    def show(self):
        self.timer=None
        if not self.widget.winfo_viewable():return
        self.window=tk.Toplevel(self.widget)
        self.window.overrideredirect(True)
        ttk.Label(self.window,text=self.text,padding=(8,5),relief='solid').pack()
        self.window.update_idletasks()
        x=min(self.widget.winfo_rootx(),self.widget.winfo_screenwidth()-self.window.winfo_reqwidth()-8)
        y=self.widget.winfo_rooty()+self.widget.winfo_height()+5
        self.window.geometry(f'+{max(0,x)}+{y}')

    def hide(self,event=None):
        if self.timer is not None:
            self.widget.after_cancel(self.timer)
            self.timer=None
        if self.window is not None:
            self.window.destroy()
            self.window=None

class EditMap:
    def __init__(self,editor,parent):
        self.editor=editor
        self.frame=ttk.Frame(parent)
        bar=ttk.Frame(self.frame,padding=4)
        bar.pack(fill='x')
        self.tool=tk.StringVar(value='pan')
        style=ttk.Style(bar)
        style.configure('Map.Toolbutton',padding=4,borderwidth=0,relief='flat')
        style.map('Map.Toolbutton',background=[('selected','#124553'),('active','#282828')],
                  bordercolor=[('selected',editor.root.ui_accent),('focus',editor.root.ui_accent)])
        style.configure('Map.TButton',padding=4,width=0)
        self.tool_icons={name:tool_icon(name,bar) for name in ('pan','transform','edit','line','polygon','circle','rectangle','text','point','insert','finish','undo','cancel','delete','satellite')}
        self.tooltips=[]
        self.tool_buttons={}
        for name,value in [('Pan','pan'),('Transform object','transform'),('Edit vertices','edit'),('Draw line','line'),('Draw polygon','polygon'),
                           ('Draw circle','circle'),('Draw rectangle','rectangle'),('Draw text','text'),
                           ('Add named point','point'),('Insert vertex on line or polygon','insert')]:
            def choose_tool(value=value):
                self.cancel()
                if value in ('circle','rectangle'):self.show_dimensions()
                elif value=='text':
                    editor.status.set(editor.tr('Click the map to place text.'))
                elif value=='insert':editor.status.set(editor.tr('Click an edge or inside a polygon to insert a vertex.'))
            button=ttk.Radiobutton(bar,image=self.tool_icons[value],style='Map.Toolbutton',variable=self.tool,value=value,command=choose_tool,takefocus=True)
            self.tool_buttons[value]=button
            button.pack(side='left',padx=1)
            hint=editor.tr(name)
            if value=='edit':hint+=' · '+editor.tr('Ctrl+click: select chain between // separators')
            self.tooltips.append(ToolTip(button,hint))
        ttk.Separator(bar,orient='vertical').pack(side='left',fill='y',padx=5)
        for name,icon,key,action in [('Finish drawing','finish','Enter',self.finish),('Undo vertex','undo','Backspace',self.undo),('Cancel drawing','cancel','Esc',self.cancel)]:
            button=ttk.Button(bar,image=self.tool_icons[icon],style='Map.TButton',width=0,command=action,takefocus=True)
            button.pack(side='left',padx=1)
            self.tooltips.append(ToolTip(button,f'{editor.tr(name)} ({key})'))
        self.delete_button=ttk.Button(bar,image=self.tool_icons['delete'],style='Map.TButton',width=0,
                                     command=self.delete_vertex,state='disabled')
        self.delete_button.pack(side='left',padx=1)
        self.tooltips.append(ToolTip(self.delete_button,f"{editor.tr('Delete vertex or selected chain')} (Delete)"))
        self.provider=tk.StringVar(value='Google')
        self.current_provider='Google'
        self.provider_button=ttk.Menubutton(bar,image=self.tool_icons['satellite'],style='Map.TButton')
        provider_menu=tk.Menu(self.provider_button,tearoff=False)
        for name in PROVIDERS:
            provider_menu.add_radiobutton(label=name,variable=self.provider,value=name,command=self.change_provider)
        self.provider_button.configure(menu=provider_menu)
        self.provider_button.pack(side='left',padx=(6,2))
        self.provider_tooltip=ToolTip(self.provider_button,editor.tr('Satellite imagery')+' · '+self.current_provider)
        self.tooltips.append(self.provider_tooltip)
        object_menu=tk.Menu(bar,tearoff=False)
        object_menu.add_command(label=editor.tr('Optimize selected text'),command=self.optimize_selected_text)
        object_menu.add_command(label=editor.tr('Radius…'),command=self.set_radius)
        self.tool_buttons['transform'].bind('<Button-3>',lambda e:object_menu.tk_popup(e.x_root,e.y_root))
        self.draw_color=tk.StringVar(value='<APRON>')
        self.color_choice=ttk.Combobox(bar,textvariable=self.draw_color,state='normal',width=18,
                                     postcommand=self.refresh_drawing_colors)
        self.color_choice.pack(side='left')
        self.color_choice.bind('<<ComboboxSelected>>',self.change_drawing_color)
        self.color_choice.bind('<KeyRelease>',self.change_drawing_color)
        self.color_choice.bind('<Return>',self.change_drawing_color)
        self.color_swatch=tk.Label(bar,width=2,background='#ffffff',relief='solid',borderwidth=1)
        self.color_swatch.pack(side='left',padx=4)
        self.refresh_drawing_colors()
        self.object_selection=None
        self.object_preview={}
        self.object_drag=None
        self.object_frame_timer=None
        self.object_frame_event=None
        self.object_drag_ready=False
        self.size_unit=tk.StringVar(value='m')
        self.figure_format=tk.StringVar(value='TFL')
        self.figure_arc=False
        self.selected=None
        self.selected_chain=None
        self.edit_position=None
        self.snap_target=None
        self.snap_position=None
        self.canvas=tk.Canvas(self.frame,background='#171717',highlightthickness=0)
        self.canvas.pack(fill='both',expand=True)
        self.canvas.bind('<Configure>',lambda e:self.redraw())
        self.canvas.bind('<ButtonPress-1>',self.press)
        self.canvas.bind('<B1-Motion>',self.drag)
        self.canvas.bind('<ButtonRelease-1>',self.release)
        self.canvas.bind('<Motion>',self.motion)
        self.canvas.bind('<MouseWheel>',self.zoom_at)
        for button in (2,3):
            self.canvas.bind(f'<ButtonPress-{button}>',self.object_context_menu if button==3 else self.pan_press)
            self.canvas.bind(f'<B{button}-Motion>',lambda e:self.drag(e,True))
            self.canvas.bind(f'<ButtonRelease-{button}>',lambda e:'break')
        for key in ('Left','Right','Up','Down'):
            self.canvas.bind(f'<{key}>',self.pan_key)
        self.canvas.bind('<Return>',lambda e:self.finish())
        self.canvas.bind('<Escape>',lambda e:self.cancel())
        self.canvas.bind('<BackSpace>',lambda e:self.undo())
        self.canvas.bind('<Delete>',lambda e:self.delete_vertex())
        self.zoom=15
        self.center=world(37.5,55.5,self.zoom)
        self.points=[]
        self.pointer=None
        self.cache={}
        self.tile_images={}
        self.pending=set()
        self.failures=set()
        self.results=queue.Queue()
        self.pool=ThreadPoolExecutor(max_workers=4,thread_name_prefix='satellite')
        self.active=False
        self.images=[]
        self.poll_id=editor.root.after(100,self.poll)
        editor.root.bind('<Destroy>',self.destroy,add='+')

    def destroy(self,event):
        if event.widget is self.editor.root:
            for tooltip in self.tooltips:tooltip.hide()
            self.editor.root.after_cancel(self.poll_id)
            self.pool.shutdown(wait=False,cancel_futures=True)

    def enter(self):
        self.active=True
        self.refresh_drawing_colors()
        self.frame.pack(fill='both',expand=True)
        self.fit()
        self.canvas.focus_set()

    def refresh_drawing_colors(self):
        from main import project_symbols
        self.drawing_colors={name:self.editor.scheme_colors.get(name,self.editor.scheme_colors.get(role,fallback))
                             for name,(role,fallback) in DRAWING_COLORS.items()}
        self.drawing_colors.update(self.editor.defined_colors)
        files=dict(self.editor.project_texts)
        files.update({path:layer['text'] for path,layer in self.editor.layers.items() if path.suffix.lower() in ('.def','.isc','.txt')})
        if self.editor.path:
            files[self.editor.path]=self.editor.content()
        _,defined=project_symbols(files)
        self.drawing_colors.update(defined)
        self.drawing_colors = {('<'+key.strip('<>')+'>'): value for key, value in self.drawing_colors.items()
                              }
        self.color_choice.configure(values=list(self.drawing_colors))
        self.color_swatch.configure(background=self.drawing_color())

    def drawing_color(self):
        value=self.draw_color.get().strip()
        if re.fullmatch(r'#?[0-9a-fA-F]{6}',value):return '#'+value.lstrip('#')
        return self.drawing_colors.get('<'+value.strip('<>').upper()+'>','#808080')

    def drawing_color_token(self):
        value=self.draw_color.get().strip()
        if re.fullmatch(r'#?[0-9a-fA-F]{6}',value):return '#'+value.lstrip('#').upper()
        token='<'+value.strip('<>').upper()+'>'
        if token not in self.drawing_colors:raise ValueError(self.editor.tr('Choose a DEFINE colour or enter HEX as #RRGGBB.'))
        return token

    def change_drawing_color(self,event=None):
        self.color_swatch.configure(background=self.drawing_color())
        self.redraw()

    def fit(self):
        rows=self.shapes()
        points=[v for _,s in rows for v in s.vertices]
        if points:
            xs,ys=zip(*(world(v.x,v.y,0,self.current_provider=='Yandex') for v in points))
            width=max(300,self.canvas.winfo_width())-60
            height=max(300,self.canvas.winfo_height())-60
            ratio=min(width/max(max(xs)-min(xs),.001),height/max(max(ys)-min(ys),.001))
            self.zoom=max(2,min(19,int(math.log2(ratio))))
            self.center=((min(xs)+max(xs))/2*2**self.zoom,(min(ys)+max(ys))/2*2**self.zoom)
        self.redraw()

    def shapes(self):
        from main import display_geometry
        result=[]
        self.editor.remember_active_layer()
        for path,layer in self.editor.layers.items():
            if layer['visible']:
                mode=self.editor.display_modes.get(path,'auto')
                cached=self.editor.geometry_cache.get(path)
                if cached is None or cached[:2]!=(layer['text'],mode):
                    cached=(layer['text'],mode,display_geometry(layer['text'],path,mode,self.editor.references,
                            {**self.editor.scheme_colors,**self.editor.defined_colors}),layer['text'].splitlines())
                    self.editor.geometry_cache[path]=cached
                result.extend((path,shape) for shape in cached[2] if self.editor.polygon_visible(path, shape))
        return result

    def screen(self,point):
        x,y=world(*point,self.zoom,self.current_provider=='Yandex')
        return x-self.center[0]+self.canvas.winfo_width()/2,y-self.center[1]+self.canvas.winfo_height()/2

    def location(self,x,y):
        return geographic(x+self.center[0]-self.canvas.winfo_width()/2,y+self.center[1]-self.canvas.winfo_height()/2,self.zoom,self.current_provider=='Yandex')

    def change_provider(self,event=None):
        center=geographic(*self.center,self.zoom,self.current_provider=='Yandex')
        self.current_provider=self.provider.get()
        self.provider_tooltip.text=self.editor.tr('Satellite imagery')+' · '+self.current_provider
        self.center=world(*center,self.zoom,self.current_provider=='Yandex')
        self.cancel()

    def fetch(self,key):
        try:
            provider,z,x,y=key
            request=Request(PROVIDERS[provider][0].format(z=z,x=x,y=y),headers={'User-Agent':'AuroraSectorEditor/1.0'})
            with urlopen(request,timeout=8) as response:data=response.read(2_000_000)
            tile=Image.open(io.BytesIO(data)).convert('RGB')
            self.results.put((key,tile))
        except Exception:
            self.results.put((key,None))

    def poll(self):
        changed=False
        while not self.results.empty():
            key,tile=self.results.get_nowait()
            self.pending.discard(key)
            if tile is None:self.failures.add(key)
            else:self.cache[key]=tile
            changed=True
        while len(self.cache)>192:
            key=next(iter(self.cache))
            self.cache.pop(key)
            self.tile_images.pop(key,None)
        if changed and self.active:self.redraw()
        self.poll_id=self.editor.root.after(100,self.poll)

    def tile_source(self,key):
        """Find the most detailed cached ancestor of a missing tile."""
        if key in self.cache:return key,None
        provider,z,x,y=key
        for parent_zoom in range(z-1,-1,-1):
            factor=2**(z-parent_zoom)
            parent=(provider,parent_zoom,x//factor,y//factor)
            if parent in self.cache:
                size=256/factor
                left,top=(x%factor)*size,(y%factor)*size
                return parent,(left,top,left+size,top+size)
        return None,None

    def redraw(self):
        self.delete_button.configure(state='normal' if self.tool.get()=='edit' and self.selected else 'disabled')
        if not self.active:return
        if self.object_drag and self.object_drag_ready:
            self.paint_object_preview()
            return
        from main import SCHEME_ROLES, point_label, POINT_FIELDS
        width,height=max(1,self.canvas.winfo_width()),max(1,self.canvas.winfo_height())
        self.editor.update_polygon_filter(self.canvas)
        self.canvas.delete('all')
        self.images=[]
        left,top=self.center[0]-width/2,self.center[1]-height/2
        limit=2**self.zoom
        for y in (range(math.floor(top/256),math.floor((top+height)/256)+1) if self.editor.show_satellite.get() else ()):
            if not 0<=y<limit:continue
            for x in range(math.floor(left/256),math.floor((left+width)/256)+1):
                key=(self.current_provider,self.zoom,x%limit,y)
                source,bounds=self.tile_source(key)
                if source is not None:
                    image_key=key if bounds is None else (key,source)
                    if image_key not in self.tile_images:
                        tile=self.cache[source]
                        contrast=self.editor.satellite_contrast.get()
                        if contrast!=1.0:tile=ImageEnhance.Contrast(tile).enhance(contrast)
                        if bounds is not None:
                            tile=tile.transform((256,256),Image.Transform.EXTENT,bounds,Image.Resampling.BILINEAR)
                        self.tile_images[image_key]=ImageTk.PhotoImage(tile,master=self.canvas)
                    image=self.tile_images[image_key]
                    self.images.append(image)
                    self.canvas.create_image(x*256-left,y*256-top,image=image,anchor='nw')
                if key not in self.cache and key not in self.pending and key not in self.failures and len(self.pending)<64:
                    self.pending.add(key)
                    self.pool.submit(self.fetch,key)
        while len(self.tile_images)>384:self.tile_images.pop(next(iter(self.tile_images)))
        overlay=Image.new('RGBA',(width,height))
        draw=ImageDraw.Draw(overlay)
        labels=[]
        for path,shape in sorted(self.shapes(),key=lambda row:not row[1].polygon):
            if self.object_drag and self.object_selection and path==self.object_selection['path'] and all(
                    self.object_selection['first']<=v.line<self.object_selection['last'] for v in shape.vertices):
                continue
            xy=[self.screen(self.object_preview.get((path,v.line,v.start,v.end),
                 self.edit_position if self.selected and self.edit_position and
                 path==self.selected[0] and (v.x,v.y)==(self.selected[1].x,self.selected[1].y)
                 else (v.x,v.y))) for v in shape.vertices]
            if not xy:continue
            if max(x for x,y in xy)<0 or min(x for x,y in xy)>width or max(y for x,y in xy)<0 or min(y for x,y in xy)>height:continue
            color=shape.outline or self.editor.scheme_colors.get(SCHEME_ROLES.get(shape.role or path.suffix.lower(),''),'#65d6c2')
            chain=self.selected_chain if self.selected else None
            chain_selected=chain and path==chain[0] and all(chain[1]<=v.line<chain[2] for v in shape.vertices)
            if shape.polygon and len(xy)>=3:
                fill=(*ImageColor.getrgb(shape.fill or color),80) if shape.filled else None
                draw.polygon(xy,fill=fill,outline=color,width=max(1,int(shape.width)))
            elif len(xy)>=2:draw.line(xy,fill=color,width=max(2,int(shape.width)))
            if chain_selected and len(xy)>=2:
                draw.line(xy+([xy[0]] if shape.polygon else []),fill='#ffb74b',width=4)
            for vertex,(x,y) in zip(shape.vertices,xy):
                if self.editor.show_vertices.get() or len(xy)==1 or self.tool.get()=='edit':
                    radius=5 if self.tool.get()=='edit' else 2
                    draw.ellipse((x-radius,y-radius,x+radius,y+radius),fill=color,outline='white')
                    if chain_selected or (self.selected and path==self.selected[0] and (vertex.line,vertex.start)==(self.selected[1].line,self.selected[1].start)):
                        draw.ellipse((x-7,y-7,x+7,y+7),outline='#ffb74b',width=2)
                caption=shape.label or shape.caption
                if not caption and path.suffix.lower() in POINT_FIELDS:
                    caption=point_label(self.editor.geometry_cache[path][3][vertex.line-1],vertex)
                if caption:labels.append((x,y,caption))
        if self.points:
            color=self.drawing_color()
            xy=[self.screen(point) for point in self.points]
            if self.pointer:
                if self.tool.get() in ('circle','square','rectangle'):
                    try:xy=[self.screen(p) for p in shape_points(self.tool.get(),self.points[0],self.location(*self.pointer))]
                    except ValueError:pass
                else:xy.append(self.pointer)
            if len(xy)>=3 and self.tool.get() in ('polygon','circle','square','rectangle'):
                draw.polygon(xy,fill=(*ImageColor.getrgb(color),85),outline=color,width=2)
            if len(xy)>=2:draw.line(xy,fill=color,width=2)
            for x,y in xy[:len(self.points)]:draw.ellipse((x-4,y-4,x+4,y+4),fill=color,outline='white')
        if self.snap_position is not None:
            x,y=self.screen(self.snap_position)
            draw.ellipse((x-10,y-10,x+10,y+10),outline='#65d6a0',width=3)
        image=ImageTk.PhotoImage(overlay,master=self.canvas)
        self.images.append(image)
        self.canvas.create_image(0,0,image=image,anchor='nw')
        for x,y,label in labels:
            self.canvas.create_text(x+6,y-6,text=label,anchor='sw',fill='white',font=('Segoe UI',9))
        if self.object_selection and self.tool.get()=='transform' and not self.object_drag:
            xy=[self.screen(self.object_preview.get((self.object_selection['path'],v.line,v.start,v.end),(v.x,v.y)))
                for v in self.object_selection['vertices']]
            if xy:
                left=min(p[0] for p in xy);right=max(p[0] for p in xy)
                top=min(p[1] for p in xy);bottom=max(p[1] for p in xy)
                self.object_bounds=(left,top,right,bottom)
                self.canvas.create_rectangle(left,top,right,bottom,outline='#ffb74b',dash=(5,3),width=2)
                self.object_handles={'scale':(right,bottom),'rotate':((left+right)/2,top-28)}
                self.canvas.create_line((left+right)/2,top,*self.object_handles['rotate'],fill='#ffb74b')
                for name,(x,y) in self.object_handles.items():
                    self.canvas.create_oval(x-6,y-6,x+6,y+6,fill='#ffb74b',outline='white')
        notice=PROVIDERS[self.current_provider][1] if self.editor.show_satellite.get() else ''
        if self.editor.show_satellite.get() and any(key[0]==self.current_provider for key in self.failures):notice=self.editor.tr('Some satellite tiles could not be loaded. Check your internet connection.')+'\n'+notice
        self.canvas.create_text(width-8,height-8,text=notice,anchor='se',fill='white',font=('Segoe UI',8))
        if self.object_drag:
            self.object_drag_ready=True
            self.paint_object_preview()

    def change_contrast(self):
        self.tile_images.clear()
        self.redraw()

    def pan_press(self,event):
        self.canvas.focus_set()
        self.start=(event.x,event.y)
        self.start_center=self.center
        return 'break'

    def pan_key(self,event):
        dx,dy={'Left':(-40,0),'Right':(40,0),'Up':(0,-40),'Down':(0,40)}[event.keysym]
        self.center=(self.center[0]+dx,self.center[1]+dy)
        self.redraw()
        return 'break'

    def snap_vertex(self,x,y):
        """Prefer vertices, then project onto the nearest visible segment."""
        self.snap_target=None
        self.snap_position=None
        nearest=10
        rows=self.shapes()
        def moving(source,vertex):
            return self.selected and source==self.selected[0] and (vertex.x,vertex.y)==(self.selected[1].x,self.selected[1].y)
        for source,shape in rows:
            for vertex in shape.vertices:
                if moving(source,vertex):continue
                sx,sy=self.screen((vertex.x,vertex.y))
                distance=math.hypot(sx-x,sy-y)
                if distance<=nearest:
                    nearest=distance
                    self.snap_target=vertex
        if self.snap_target is not None:
            self.snap_position=(self.snap_target.x,self.snap_target.y)
            return self.snap_position
        for point in self.points:
            sx,sy=self.screen(point)
            distance=math.hypot(sx-x,sy-y)
            if distance<=nearest:
                nearest=distance
                self.snap_position=point
        if self.snap_position is not None:return self.snap_position
        for source,shape in rows:
            pairs=list(zip(shape.vertices,shape.vertices[1:]))
            if shape.polygon and len(shape.vertices)>2:pairs.append((shape.vertices[-1],shape.vertices[0]))
            for a,b in pairs:
                if moving(source,a) or moving(source,b):continue
                ax,ay=self.screen((a.x,a.y))
                bx,by=self.screen((b.x,b.y))
                dx,dy=bx-ax,by-ay
                length=dx*dx+dy*dy
                if not length:continue
                t=max(0,min(1,((x-ax)*dx+(y-ay)*dy)/length))
                sx,sy=ax+t*dx,ay+t*dy
                distance=math.hypot(sx-x,sy-y)
                if distance<=nearest:
                    nearest=distance
                    self.snap_position=self.location(sx,sy)
        if self.snap_position is not None:return self.snap_position
        return self.location(x,y)

    def press(self,event):
        self.canvas.focus_set()
        self.start=(event.x,event.y)
        self.start_center=self.center
        if self.tool.get()=='transform':
            self.begin_object_drag(event)
            return
        self.selected=None
        self.selected_chain=None
        self.edit_position=None
        self.snap_target=None
        self.snap_position=None
        if self.tool.get() in ('edit','resize_circle') and getattr(event,'num',1)==1:
            candidates=[]
            for path,shape in self.shapes():
                for vertex in shape.vertices:
                    x,y=self.screen((vertex.x,vertex.y))
                    distance=math.hypot(x-event.x,y-event.y)
                    if distance<=10:candidates.append((distance,path,vertex))
            if candidates:
                _,path,vertex=min(candidates,key=lambda row:row[0])
                if path==self.editor.path or self.editor.load(path,preserve_view=True):
                    self.selected=(path,vertex)
                    if getattr(event,'state',0)&0x0004:self.select_chain()
            self.redraw()

    def select_chain(self):
        path,vertex=self.selected
        lines=self.editor.content().splitlines()
        def boundary(line):
            return line.lstrip().startswith(('//','['))
        first=vertex.line-1
        last=vertex.line
        while first>0 and not boundary(lines[first-1]):first-=1
        while last<len(lines) and not boundary(lines[last]):last+=1
        start,end=first+1,last+1
        self.selected_chain=(path,start,end,self.editor.text.get(f'{start}.0',f'{end}.0'))

    def delete_chain(self):
        path,start,end,original=self.selected_chain
        if self.editor.path!=path:return
        first,last=f'{start}.0',f'{end}.0'
        if self.editor.text.get(first,last)!=original:
            self.cancel();return
        self.editor.text.edit_separator()
        self.editor.text.delete(first,last)
        self.editor.text.edit_separator()
        self.selected=None
        self.selected_chain=None
        self.edit_position=None
        self.snap_target=None
        self.editor.autosave()
        self.editor.refresh()
        self.redraw()

    def drag(self,event,force=False):
        if self.tool.get()=='transform' and not force:
            self.object_frame_event=(event.x,event.y)
            if self.object_frame_timer is None:
                self.object_frame_timer=self.editor.root.after(16,self.flush_object_frame)
            return
        if self.tool.get() in ('edit','resize_circle') and self.selected and not force:
            if self.selected_chain is not None:return
            self.edit_position=self.snap_vertex(event.x,event.y)
            self.redraw()
            return
        if self.tool.get()=='pan' or force:
            self.center=(self.start_center[0]+self.start[0]-event.x,self.start_center[1]+self.start[1]-event.y)
            self.redraw()

    def release(self,event):
        if self.tool.get()=='transform':
            self.cancel_object_frame()
            if self.object_drag:
                self.preview_object_drag(event)
                self.commit_object_transform()
            return
        if self.tool.get()=='text':
            if math.hypot(event.x-self.start[0],event.y-self.start[1])<4:
                if getattr(self,'inline_text_frame',None) is None:self.show_text_dialog()
                self.inline_text_position=(event.x,event.y)
                self.inline_text_frame.place(x=event.x,y=event.y)
                self.text_input.focus_set()
            return
        if self.tool.get() in ('circle','square','rectangle'):
            if math.hypot(event.x-self.start[0],event.y-self.start[1])<4:
                point=self.snap_vertex(event.x,event.y)
                if not self.points:self.points=[point]
                else:
                    try:self.points=shape_points(self.tool.get(),self.points[0],point)
                    except ValueError:
                        self.editor.status.set(self.editor.tr('Choose a different edge or corner.'));return
                    self.pointer=None
                    self.finish()
                self.redraw()
            return
        if self.tool.get()=='insert':
            if math.hypot(event.x-self.start[0],event.y-self.start[1])<4:self.insert_vertex(event.x,event.y)
            return
        if self.tool.get() in ('edit','resize_circle'):
            if self.selected and self.edit_position:
                self.edit_position=self.snap_vertex(event.x,event.y)
                if self.tool.get()=='resize_circle':self.resize_circle(end=self.edit_position)
                else:self.save_vertex()
                self.selected=None
            self.edit_position=None
            self.snap_target=None
            self.snap_position=None
            self.redraw()
            return
        if self.tool.get() in ('line','polygon','point') and math.hypot(event.x-self.start[0],event.y-self.start[1])<4:
            point=self.snap_vertex(event.x,event.y)
            if self.tool.get()=='point':self.points=[point]
            else:self.points.append(point)
            self.redraw()
            if self.tool.get()=='point':
                self.finish_point()
                if self.points:self.cancel()

    def motion(self,event):
        if self.tool.get() in ('line','polygon','point','circle','square','rectangle'):
            point=self.snap_vertex(event.x,event.y)
            self.pointer=self.screen(point) if self.points and self.tool.get()!='point' else None
            self.redraw()
            return
        self.pointer=(event.x,event.y) if self.points else None
        if self.points:self.redraw()

    def save_vertex(self):
        path,vertex=self.selected
        if self.editor.path!=path:return
        # Move coincident endpoints together, retaining styles and comments.
        targets={}
        for source,shape in self.shapes():
            if source!=path:continue
            for candidate in shape.vertices:
                if (candidate.x,candidate.y)==(vertex.x,vertex.y):
                    targets[(candidate.line,candidate.start,candidate.end)]=candidate
        lon,lat=self.edit_position
        replacement=(self.snap_target.literal if self.snap_target is not None else
                     f'{coordinate(lat,True)};{coordinate(lon,False)}')
        self.editor.text.edit_separator()
        for (line,start,end),candidate in sorted(targets.items(),reverse=True):
            first,last=f'{line}.{start}',f'{line}.{end}'
            if self.editor.text.get(first,last)!=candidate.literal:continue
            self.editor.text.delete(first,last)
            self.editor.text.insert(first,replacement)
        self.editor.text.edit_separator()
        self.editor.autosave()
        self.editor.refresh()

    def set_radius(self):
        radius=simpledialog.askfloat(self.editor.tr('Draw circle'),self.editor.tr('Radius:')+' '+self.size_unit.get(),
                                    minvalue=.001,parent=self.editor.root)
        if radius is None:return
        radius*=SIZE_UNITS[self.size_unit.get()]
        if self.tool.get()=='resize_circle' and self.selected:
            self.resize_circle(radius=radius)
        elif self.tool.get()=='circle' and len(self.points)==1:
            self.points=shape_points('circle',self.points[0],radius=radius)
            self.pointer=None
            self.finish()
        else:self.editor.status.set(self.editor.tr('Select a circle vertex or click the centre of a new circle first.'))

    def show_dimensions(self):
        from converter import parse_coordinate_input
        window=self.editor.create_dialog()
        self.dimensions_dialog=window
        window.title(self.editor.tr('Dimensions / arc…'));window.transient(self.editor.root)
        panel=ttk.Frame(window,padding=12);panel.pack(fill='both',expand=True)
        kinds={self.editor.tr(label):value for label,value in [('Circle','circle'),('Square','square'),('Rectangle','rectangle')]}
        current=self.tool.get() if self.tool.get() in ('circle','square','rectangle') else 'circle'
        kind=tk.StringVar(value=next(label for label,value in kinds.items() if value==current))
        unit=tk.StringVar(value=self.size_unit.get())
        mode=tk.StringVar(value='full')
        output_format=tk.StringVar(value=self.figure_format.get())
        rotation=tk.StringVar(value='0')
        entries={}
        ttk.Label(panel,text=self.editor.tr('Shapes')).grid(row=0,column=0,sticky='w')
        ttk.Combobox(panel,textvariable=kind,values=list(kinds),state='readonly').grid(row=0,column=1)
        ttk.Label(panel,text=self.editor.tr('Units')).grid(row=1,column=0,sticky='w')
        ttk.Combobox(panel,textvariable=unit,values=list(SIZE_UNITS),state='readonly').grid(row=1,column=1)
        anchor=self.points[0] if len(self.points)==1 else self.location(self.canvas.winfo_width()/2,self.canvas.winfo_height()/2)
        for row,(key,label,default) in enumerate([
            ('anchor','Centre / first corner (latitude; longitude)',f'{anchor[1]:.8f};{anchor[0]:.8f}'),
            ('radius','Radius:','100'),('width','Width / square side:','100'),('height','Height:','100'),
            ('start','Start bearing (°):','0'),('end','End bearing (°):','90'),
            ('first','Arc start (latitude; longitude)',''),('last','Arc end (latitude; longitude)','')],2):
            ttk.Label(panel,text=self.editor.tr(label)).grid(row=row,column=0,sticky='w',padx=4,pady=3)
            entries[key]=tk.StringVar(value=default)
            ttk.Entry(panel,textvariable=entries[key],width=40).grid(row=row,column=1,sticky='ew')
        for row,(label,value) in enumerate([('Full circle','full'),('Arc by bearings','angles'),('Arc by coordinates','coordinates')],10):
            ttk.Radiobutton(panel,text=self.editor.tr(label),variable=mode,value=value).grid(row=row,column=0,columnspan=2,sticky='w')
        ttk.Label(panel,text=self.editor.tr('Bearings: 0° north, 90° east; clockwise. TFL closes an arc with a chord; GEO leaves it open.'),
                  wraplength=470).grid(row=13,column=0,columnspan=2,pady=8)
        ttk.Label(panel,text=self.editor.tr('Figure format')).grid(row=14,column=0,sticky='w')
        ttk.Combobox(panel,textvariable=output_format,values=['TFL','GEO'],state='readonly').grid(row=14,column=1)
        ttk.Label(panel,text=self.editor.tr('Rotation (°):')).grid(row=15,column=0,sticky='w')
        ttk.Entry(panel,textvariable=rotation).grid(row=15,column=1,sticky='ew')
        self.dimensions_fields={**entries,'unit':unit,'format':output_format,'rotation':rotation,'mode':mode,'kind':kind}
        def apply():
            try:
                def number(key):
                    value=float(entries[key].get().replace(',','.'))
                    if not math.isfinite(value):raise ValueError(self.editor.tr('Enter finite numbers.'))
                    return value
                def position(key):
                    points,_=parse_coordinate_input(entries[key].get())
                    if len(points)!=1:raise ValueError(self.editor.tr('Enter one coordinate pair.'))
                    return points[0]
                centre=position('anchor');scale=SIZE_UNITS[unit.get()]
                figure=kinds[kind.get()]
                is_arc=figure=='circle' and mode.get()!='full'
                if figure=='circle':
                    radius=number('radius')*scale
                    if mode.get()=='coordinates':
                        first,last=position('first'),position('last')
                        start,radius=bearing_distance(centre,first)
                        end,other=bearing_distance(centre,last)
                        if abs(other-radius)>max(1,radius*.001):
                            raise ValueError(self.editor.tr('Arc endpoints must be equally distant from the centre.'))
                    else:start,end=number('start'),number('end')
                    points=arc_points(centre,radius,start,end) if is_arc else shape_points('circle',centre,radius=radius)
                    if mode.get()=='coordinates':points[0]=first;points[-1]=last
                else:
                    width=number('width')*scale
                    height=width if figure=='square' else number('height')*scale
                    if width<=0 or height<=0:raise ValueError(self.editor.tr('Dimensions must be positive.'))
                    unit_length=6371008.8*math.pi/180
                    end=(centre[0]+width/(unit_length*max(.001,math.cos(math.radians(centre[1])))),centre[1]+height/unit_length)
                    points=shape_points(figure,centre,end)
                degrees=float(rotation.get().replace(',','.'))
                if not math.isfinite(degrees):raise ValueError(self.editor.tr('Enter finite numbers.'))
                points=rotate_points(points,centre,degrees)
                if any(not (-180<=x<=180 and -85<=y<=85) for x,y in points):
                    raise ValueError(self.editor.tr('Figure is outside map bounds.'))
            except ValueError as error:
                messagebox.showerror(window.title(),str(error),parent=window);return
            self.tool.set(figure);self.points=points;self.pointer=None;self.figure_arc=is_arc
            self.size_unit.set(unit.get());self.figure_format.set(output_format.get())
            window.destroy();self.finish();self.redraw()
        self.dimensions_apply=ttk.Button(panel,text=self.editor.tr('Draw'),command=apply)
        self.dimensions_apply.grid(row=16,column=0,pady=8)
        ttk.Button(panel,text=self.editor.tr('Cancel'),command=window.destroy).grid(row=16,column=1)

    def show_text_dialog(self):
        self.close_inline_text()
        x=max(10,self.canvas.winfo_width()/2-130);y=max(10,self.canvas.winfo_height()/2-60)
        self.inline_text_position=(x,y)
        frame=ttk.Frame(self.canvas,padding=5,relief='solid',borderwidth=1)
        self.inline_text_frame=frame
        self.text_dialog=frame
        frame.place(x=x,y=y,width=280,height=130)
        self.text_input=tk.Text(frame,height=3,wrap='none',undo=True,background='#111111',
                                foreground='#ffffff',insertbackground='white',font=('Segoe UI',14))
        controls=ttk.Frame(frame);controls.pack(side='bottom',fill='x',pady=(4,0))
        self.text_input.pack(side='top',fill='both',expand=True)
        self.inline_text_format=tk.StringVar(value=self.figure_format.get())
        ttk.Combobox(controls,textvariable=self.inline_text_format,values=['TFL','GEO'],state='readonly',width=5).pack(side='left')
        self.inline_text_add=ttk.Button(controls,text=self.editor.tr('Add text'),command=self.finish_inline_text)
        self.inline_text_add.pack(side='right',padx=(4,0))
        self.inline_text_cancel=ttk.Button(controls,text=self.editor.tr('Cancel'),command=self.cancel)
        self.inline_text_cancel.pack(side='right',padx=(4,0))
        frame.update_idletasks()
        frame.place_configure(width=max(320,controls.winfo_reqwidth()+12),
                              height=self.text_input.winfo_reqheight()+controls.winfo_reqheight()+16)
        self.text_input.bind('<Control-Return>',lambda e:(self.finish_inline_text(),'break')[1])
        self.text_input.bind('<Escape>',lambda e:(self.cancel(),'break')[1])
        self.text_input.focus_set()

    def close_inline_text(self):
        frame=getattr(self,'inline_text_frame',None)
        if frame is not None and frame.winfo_exists():frame.destroy()
        self.inline_text_frame=None

    def finish_inline_text(self):
        frame=getattr(self,'inline_text_frame',None)
        if frame is None or not frame.winfo_exists():return
        text=self.text_input.get('1.0','end-1c')
        if not text.strip():return
        x,y=self.inline_text_position
        anchor=self.location(x,y+70)
        below=self.location(x,y+100)
        height=max(.001,abs(anchor[1]-below[1])*6371008.8*math.pi/180)
        suffix='.'+self.inline_text_format.get().lower()
        try:
            value=text_geometry(text,anchor,height,suffix=='.tfl',self.drawing_color_token())
            value=rotate_geometry(value,anchor,self.magnetic_variation())
        except (ValueError,OSError) as error:
            self.editor.status.set(str(error));return
        if suffix=='.geo' and self.drawing_color_token().startswith('#'):
            self.editor.status.set(self.editor.tr('HEX colours are not allowed in GEO. Use a named colour from DEFINE.'));return
        self.figure_format.set(self.inline_text_format.get())
        self.save_drawn(value,suffix)

    def resize_circle(self,end=None,radius=None):
        if not self.selected:return
        path,vertex=self.selected
        if path!=self.editor.path:return
        shape=next((s for p,s in self.shapes() if p==path and s.polygon and
                    any((v.line,v.start)==(vertex.line,vertex.start) for v in s.vertices)),None)
        targets=shape.vertices if shape else []
        unique=list(dict.fromkeys((v.x,v.y) for v in targets))
        if shape is None and path.suffix.lower()=='.geo':
            rows=self.editor.content().splitlines()
            first=vertex.line-1;last=vertex.line
            while first>0 and not rows[first-1].lstrip().startswith('//'):first-=1
            while last<len(rows) and not rows[last].lstrip().startswith('//'):last+=1
            targets=[v for p,s in self.shapes() if p==path for v in s.vertices if first<v.line<=last]
            unique=list(dict.fromkeys((v.x,v.y) for v in targets))
        if len(unique)!=72:
            self.editor.status.set(self.editor.tr('Select a circle created with the circle tool.'));return
        anchor=(sum(p[0] for p in unique)/72,sum(p[1] for p in unique)/72)
        points=shape_points('circle',anchor,end,radius)
        replacements=dict(zip(unique,points))
        self.editor.text.edit_separator()
        targets={(v.line,v.start,v.end):v for v in targets}
        for key,v in sorted(targets.items(),reverse=True):
            p=replacements[(v.x,v.y)]
            self.editor.text.delete(f'{v.line}.{v.start}',f'{v.line}.{v.end}')
            self.editor.text.insert(f'{v.line}.{v.start}',f'{coordinate(p[1],True)};{coordinate(p[0],False)}')
        self.editor.text.edit_separator()
        self.editor.autosave();self.editor.refresh();self.redraw()

    def delete_vertex(self):
        if self.tool.get()!='edit' or not self.selected:return
        path,vertex=self.selected
        if path!=self.editor.path:return
        shapes=[shape for source,shape in self.shapes() if source==path and
                any((v.line,v.start)==(vertex.line,vertex.start) for v in shape.vertices)]
        if not shapes:return
        shape=shapes[0]
        if shape.polygon and len(shape.vertices)<=3 and self.selected_chain is None:
            self.editor.status.set(self.editor.tr('A polygon must retain at least three vertices.'))
            return
        line=self.editor.text.get(f'{vertex.line}.0',f'{vertex.line}.end')
        if line[vertex.start:vertex.end]!=vertex.literal:
            self.cancel();return
        # Structured point/route records have mandatory fields; do not remove those.
        if not shape.polygon and path.suffix.lower() not in ('.geo','.plf','.tfl','.fcl') and shape.role!='.geo':
            self.editor.status.set(self.editor.tr('Vertex deletion is supported for lines and polygons.'))
            return
        if self.selected_chain is not None:
            self.delete_chain()
            return
        same_line=[v for v in shape.vertices if v.line==vertex.line]
        if not shape.polygon and len(same_line)<=2:
            first,last=f'{vertex.line}.0',f'{vertex.line+1}.0'
            comment=line.partition('//')[2]
            replacement='//'+comment+'\n' if comment else ''
        else:
            end=vertex.end
            if line[end:end+1]==';':end+=1
            first,last=f'{vertex.line}.{vertex.start}',f'{vertex.line}.{end}'
            replacement=''
        self.editor.text.edit_separator()
        separators=self.editor.text.cget('autoseparators')
        self.editor.text.configure(autoseparators=False)
        try:
            self.editor.text.delete(first,last)
            if replacement:self.editor.text.insert(first,replacement)
        finally:
            self.editor.text.configure(autoseparators=separators)
        self.editor.text.edit_separator()
        self.selected=None
        self.edit_position=None
        self.editor.autosave()
        self.editor.refresh()
        self.redraw()

    def zoom_at(self,event):
        zoom=max(2,min(20,self.zoom+(1 if event.delta>0 else -1)))
        point=self.location(event.x,event.y)
        self.zoom=zoom
        x,y=world(*point,zoom,self.current_provider=='Yandex')
        self.center=(x-event.x+self.canvas.winfo_width()/2,y-event.y+self.canvas.winfo_height()/2)
        self.redraw()

    def undo(self):
        if self.points:self.points.pop()
        self.redraw()

    def cancel(self):
        self.close_inline_text()
        self.cancel_object_frame()
        self.object_drag_ready=False
        self.object_selection=None
        self.object_preview={}
        self.object_drag=None
        self.figure_arc=False
        self.selected=None
        self.selected_chain=None
        self.edit_position=None
        self.snap_target=None
        self.snap_position=None
        self.points=[]
        self.pointer=None
        self.canvas.configure(cursor='arrow' if self.tool.get()=='pan' else 'crosshair')
        self.redraw()

    def finish(self):
        if self.tool.get()=='text':
            self.finish_inline_text()
            return
        if self.tool.get()=='point':
            self.finish_point()
            return
        polygon=self.tool.get() in ('polygon','circle','square','rectangle')
        if self.tool.get() not in ('line','polygon','circle','square','rectangle') or len(self.points)<(3 if polygon else 2):
            self.editor.status.set(self.editor.tr('Add at least three vertices for a polygon or two for a line.'))
            return
        figure=self.tool.get() in ('circle','square','rectangle')
        suffix=('.tfl' if self.figure_format.get()=='TFL' else '.geo') if figure else ('.tfl' if polygon else '.geo')
        closed=polygon and not self.figure_arc
        points=self.points+([self.points[0]] if suffix=='.geo' and closed else [])
        try:value=serialize(points,suffix=='.tfl',self.drawing_color_token())
        except ValueError as error:
            messagebox.showerror(self.editor.tr('Save drawn geometry'),str(error),parent=self.editor.root);return
        self.save_drawn(value,suffix)

    def draw_text(self,anchor):
        text=simpledialog.askstring(self.editor.tr('Draw text'),self.editor.tr('Text (English or Russian):'),parent=self.editor.root)
        if not text or not text.strip():return
        height=simpledialog.askfloat(self.editor.tr('Draw text'),self.editor.tr('Text height:')+' '+self.size_unit.get(),
                                    minvalue=.001,parent=self.editor.root)
        if height is None:return
        suffix='.'+self.figure_format.get().lower()
        try:
            value=text_geometry(text,anchor,height*SIZE_UNITS[self.size_unit.get()],suffix=='.tfl',self.drawing_color_token())
            value=rotate_geometry(value,anchor,self.magnetic_variation())
        except (ValueError,OSError) as error:
            messagebox.showerror(self.editor.tr('Draw text'),str(error),parent=self.editor.root);return
        self.save_drawn(value,suffix)

    def save_drawn(self,value,suffix):
        if suffix=='.geo':
            from diagnostics import check_syntax
            issue=next((p for p in check_syntax('drawn.geo',value) if p.message.startswith('HEX colours are not allowed')),None)
            if issue:
                messagebox.showerror(self.editor.tr('Save drawn geometry'),self.editor.tr(issue.message),parent=self.editor.root)
                return
        path=self.editor.path
        if not path or path.suffix.lower()!=suffix:
            target=filedialog.asksaveasfilename(title=self.editor.tr('Save drawn geometry'),defaultextension=suffix,
                      filetypes=[('Aurora geometry','*'+suffix)],initialdir=self.editor.folder or Path.cwd())
            if not target:return
            path=Path(target).resolve()
            if not path.exists():
                try:path.write_text('',encoding='utf-8')
                except OSError as error:
                    messagebox.showerror(self.editor.tr('Save drawn geometry'),str(error));return
            if not self.editor.load(path,guarded=False):return
            self.editor.project_files.add(path)
            self.editor.refresh_project_tree()
        separator='' if not self.editor.content() or self.editor.content().endswith('\n') else '\n'
        object_id=uuid.uuid4().hex
        value=f'// @object begin {object_id}\n'+value+f'// @object end {object_id}\n'
        first=int(self.editor.text.index('end-1c').split('.')[0])+(1 if separator else 0)
        self.editor.text.edit_separator()
        self.editor.text.insert('end-1c',separator+value)
        self.editor.text.edit_separator()
        if self.editor.autosave():
            self.cancel()
            self.editor.refresh()
            self.tool.set('transform')
            self.select_object(path,first+1)
            self.redraw()

    def magnetic_variation(self):
        from sector import read_sector_text
        path=getattr(self.editor,'sector_path',None)
        if self.editor.path and self.editor.path.suffix.lower()=='.isc':
            value=self.editor.content()
        elif path:
            value=self.editor.project_texts.get(path)
            if value is None:
                try:value=read_sector_text(path)
                except (OSError,ValueError):return 0.0
        else:return 0.0
        section='';rows=[]
        for raw in value.splitlines():
            line=raw.split('//',1)[0].strip()
            if line.startswith('['):
                section=line.upper()
                continue
            if section=='[INFO]' and line and not line.startswith(';'):rows.append(line.rstrip(';').strip())
        try:
            variation=float(rows[4].replace(',','.'))
            return variation if math.isfinite(variation) else 0.0
        except (IndexError,ValueError):return 0.0

    def marked_object_ranges(self):
        result={}
        for path,layer in self.editor.layers.items():
            if not layer['visible']:continue
            value=self.editor.content() if path==self.editor.path else layer['text']
            start=None
            for number,line in enumerate(value.splitlines(),1):
                if line.startswith('// @object begin '):start=(number,line.split()[-1])
                elif start and line=='// @object end '+start[1]:
                    result.setdefault(path,[]).append((start[0],number+1));start=None
        return result

    def object_context_menu(self,event):
        if self.tool.get()!='transform' or not self.object_selection:return self.pan_press(event)
        self.object_drag=None;self.object_drag_ready=False;self.cancel_object_frame()
        menu=tk.Menu(self.canvas,tearoff=False)
        menu.add_command(label=self.editor.tr('Rotate object…'),command=self.rotate_selected_object)
        menu.add_command(label=self.editor.tr('Optimize selected text'),command=self.optimize_selected_text)
        try:menu.tk_popup(event.x_root,event.y_root)
        finally:menu.grab_release()
        return 'break'

    def rotate_selected_object(self):
        if not self.object_selection:return
        degrees=simpledialog.askfloat(self.editor.tr('Rotate object…'),self.editor.tr('Clockwise rotation to apply (°):'),
                                      initialvalue=0,parent=self.editor.root)
        if degrees is None or not math.isfinite(degrees):return
        selection=self.object_selection;vertices=selection['vertices']
        anchor=((min(v.x for v in vertices)+max(v.x for v in vertices))/2,
                (min(v.y for v in vertices)+max(v.y for v in vertices))/2)
        points=rotate_points([(v.x,v.y) for v in vertices],anchor,degrees)
        self.object_preview={(selection['path'],v.line,v.start,v.end):point for v,point in zip(vertices,points)}
        self.commit_object_transform()

    def object_range(self,path,line):
        """Comments keep multi-polygon text grouped in ordinary GEO/TFL files."""
        value=self.editor.content() if path==self.editor.path else self.editor.layers[path]['text']
        rows=value.splitlines()
        index=line-1
        for start in range(index,-1,-1):
            if rows[start].startswith('// @object end '):break
            if rows[start].startswith('// @object begin '):
                identity=rows[start].split()[-1]
                end=next((i for i in range(start+1,len(rows)) if rows[i]=='// @object end '+identity),None)
                if end is not None and index<end:return start+1,end+2
                break
        return None

    def optimize_selected_text(self):
        selection=self.object_selection
        if not selection or '// Text geometry' not in selection['original']:
            self.editor.status.set(self.editor.tr('Select a text object first.'));return
        path=selection['path']
        if path.suffix.lower()!='.tfl':return
        rows=[s for p,s in self.shapes() if p==path and s.polygon and
              all(selection['first']<=v.line<selection['last'] for v in s.vertices)]
        if not rows:return
        # Existing strip geometry is sampled only once, never during dragging.
        left=min(v.x for s in rows for v in s.vertices);right=max(v.x for s in rows for v in s.vertices)
        bottom=min(v.y for s in rows for v in s.vertices);top=max(v.y for s in rows for v in s.vertices)
        factor=max(.001,math.cos(math.radians((top+bottom)/2)))
        size=192/max(top-bottom,1e-12)
        width=max(1,math.ceil((right-left)*factor*size))
        if width>16384:return
        mask=Image.new('L',(width+2,194));draw=ImageDraw.Draw(mask)
        for shape in rows:
            draw.polygon([((v.x-left)*factor*size,(top-v.y)*size) for v in shape.vertices],fill=255)
        contours=glyph_contours(mask)
        def area(c):return sum(a[0]*b[1]-b[0]*a[1] for a,b in zip(c,c[1:]+c[:1]))
        outers=[c for c in contours if area(c)>0];holes=[c for c in contours if area(c)<0]
        groups=[[c] for c in outers]
        for hole in holes:
            if groups:
                index=min(range(len(groups)),key=lambda i:min((a[0]-b[0])**2+(a[1]-b[1])**2 for a in groups[i][0] for b in hole))
                groups[index].append(hole)
        value='// Text geometry\n'
        color=rows[0].fill_token or self.draw_color.get()
        for group in groups:
            value+=serialize([(left+x/(factor*size),top-y/size) for x,y in joined_glyph(group)],True,color)
        identity=uuid.uuid4().hex
        value=f'// @object begin {identity}\n'+value+f'// @object end {identity}\n'
        first,last=selection['first'],selection['last']
        if self.editor.text.get(f'{first}.0',f'{last}.0')!=selection['original']:self.cancel();return
        self.editor.text.edit_separator()
        self.editor.text.delete(f'{first}.0',f'{last}.0');self.editor.text.insert(f'{first}.0',value)
        self.editor.text.edit_separator()
        self.editor.autosave();self.editor.refresh();self.select_object(path,first+1)

    def select_object(self,path,line):
        bounds=self.object_range(path,line)
        if bounds is None:return False
        if path!=self.editor.path and not self.editor.load(path,preserve_view=True):return False
        first,last=bounds
        targets={(v.line,v.start,v.end):v for p,s in self.shapes() if p==path
                 for v in s.vertices if first<=v.line<last}
        if not targets:return False
        self.object_selection={'path':path,'first':first,'last':last,'vertices':list(targets.values()),
                               'original':self.editor.text.get(f'{first}.0',f'{last}.0')}
        self.object_preview={}
        self.redraw()
        self.editor.status.set(self.editor.tr('Drag the object to move; bottom-right handle to resize; top handle to rotate. Esc cancels.'))
        return True

    def begin_object_drag(self,event):
        mode=None
        if self.object_selection and self.object_selection['path']==self.editor.path:
            for name,(x,y) in getattr(self,'object_handles',{}).items():
                if math.hypot(x-event.x,y-event.y)<=12:mode=name;break
            if mode is None:
                left,top,right,bottom=self.object_bounds
                if left<=event.x<=right and top<=event.y<=bottom:mode='move'
        if mode is None:
            best=None;distance=12
            ranges=self.marked_object_ranges()
            for path,shape in self.shapes():
                if not shape.vertices or not any(first<=shape.vertices[0].line<last for first,last in ranges.get(path,[])):continue
                xy=[self.screen((v.x,v.y)) for v in shape.vertices]
                for i,v in enumerate(shape.vertices):
                    x,y=xy[i];d=math.hypot(event.x-x,event.y-y)
                    if len(xy)>1:
                        bx,by=xy[(i+1)%len(xy)]
                        dx,dy=bx-x,by-y
                        length=dx*dx+dy*dy
                        t=max(0,min(1,((event.x-x)*dx+(event.y-y)*dy)/length)) if length else 0
                        d=min(d,math.hypot(event.x-x-t*dx,event.y-y-t*dy))
                    if d<=distance:distance=d;best=(path,v.line)
                if best is None and shape.polygon and len(xy)>=3:
                    inside=False;j=len(xy)-1
                    for i,(x,y) in enumerate(xy):
                        bx,by=xy[j]
                        if (y>event.y)!=(by>event.y) and event.x<(bx-x)*(event.y-y)/(by-y)+x:inside=not inside
                        j=i
                    if inside:best=(path,shape.vertices[0].line)
            if best is None or not self.select_object(*best):
                self.object_selection=None;self.redraw();return
            mode='move'
        vertices=self.object_selection['vertices']
        anchor=((min(v.x for v in vertices)+max(v.x for v in vertices))/2,
                (min(v.y for v in vertices)+max(v.y for v in vertices))/2)
        self.object_drag={'mode':mode,'anchor':anchor,'start':self.location(event.x,event.y)}
        self.object_drag_ready=False
        self.object_draw_rows=[(p,s) for p,s in self.shapes() if p==self.object_selection['path'] and
                               all(self.object_selection['first']<=v.line<self.object_selection['last'] for v in s.vertices)]
        self.redraw()

    def cancel_object_frame(self):
        if self.object_frame_timer is not None:
            self.editor.root.after_cancel(self.object_frame_timer)
        self.object_frame_timer=None
        self.object_frame_event=None

    def flush_object_frame(self):
        self.object_frame_timer=None
        position=self.object_frame_event
        self.object_frame_event=None
        if position and self.object_drag:
            from types import SimpleNamespace
            self.preview_object_drag(SimpleNamespace(x=position[0],y=position[1]))

    def paint_object_preview(self):
        """Only the selected object is repainted; satellite and other layers stay put."""
        from main import SCHEME_ROLES
        self.canvas.delete('object_preview')
        width,height=max(1,self.canvas.winfo_width()),max(1,self.canvas.winfo_height())
        overlay=Image.new('RGBA',(width,height));draw=ImageDraw.Draw(overlay)
        bounds=[]
        for path,shape in getattr(self,'object_draw_rows',[]):
            xy=[self.screen(self.object_preview.get((path,v.line,v.start,v.end),(v.x,v.y))) for v in shape.vertices]
            bounds.extend(xy)
            color=shape.outline or self.editor.scheme_colors.get(SCHEME_ROLES.get(shape.role or path.suffix.lower(),''),'#65d6c2')
            if shape.polygon and len(xy)>=3:
                draw.polygon(xy,fill=(*ImageColor.getrgb(shape.fill or color),80) if shape.filled else None,
                             outline=color,width=max(1,int(shape.width)))
            elif len(xy)>=2:draw.line(xy,fill=color,width=max(2,int(shape.width)))
        self.object_preview_image=ImageTk.PhotoImage(overlay,master=self.canvas)
        self.canvas.create_image(0,0,image=self.object_preview_image,anchor='nw',tags='object_preview')
        if bounds:
            left=min(x for x,y in bounds);right=max(x for x,y in bounds)
            top=min(y for x,y in bounds);bottom=max(y for x,y in bounds)
            self.object_bounds=(left,top,right,bottom)
            self.object_handles={'scale':(right,bottom),'rotate':((left+right)/2,top-28)}
            self.canvas.create_rectangle(left,top,right,bottom,outline='#ffb74b',dash=(5,3),tags='object_preview')
            for x,y in self.object_handles.values():
                self.canvas.create_oval(x-6,y-6,x+6,y+6,fill='#ffb74b',outline='white',tags='object_preview')

    def preview_object_drag(self,event):
        if not self.object_drag or not self.object_selection:return
        anchor=self.object_drag['anchor'];start=self.object_drag['start'];end=self.location(event.x,event.y)
        factor=max(.001,math.cos(math.radians(anchor[1])))
        sx,sy=(start[0]-anchor[0])*factor,start[1]-anchor[1]
        ex,ey=(end[0]-anchor[0])*factor,end[1]-anchor[1]
        mode=self.object_drag['mode']
        angle=math.atan2(ey,ex)-math.atan2(sy,sx) if mode=='rotate' else 0
        scale=max(.01,math.hypot(ex,ey)/max(1e-12,math.hypot(sx,sy))) if mode=='scale' else 1
        dx,dy=(end[0]-start[0],end[1]-start[1]) if mode=='move' else (0,0)
        self.object_preview={}
        for v in self.object_selection['vertices']:
            x,y=(v.x-anchor[0])*factor,v.y-anchor[1]
            lon=anchor[0]+scale*(x*math.cos(angle)-y*math.sin(angle))/factor+dx
            lat=anchor[1]+scale*(x*math.sin(angle)+y*math.cos(angle))+dy
            self.object_preview[(self.object_selection['path'],v.line,v.start,v.end)]=(lon,lat)
        self.redraw()

    def commit_object_transform(self):
        selection=self.object_selection
        self.object_drag=None
        self.object_drag_ready=False
        self.cancel_object_frame()
        if not selection or not self.object_preview:return
        path=selection['path'];first,last=selection['first'],selection['last']
        if path!=self.editor.path or self.editor.text.get(f'{first}.0',f'{last}.0')!=selection['original']:
            self.cancel();return
        if any(not (-180<=x<=180 and -85<=y<=85) for x,y in self.object_preview.values()):
            self.object_preview={};self.redraw();return
        rows=selection['original'].splitlines(keepends=True)
        for (_,line,start,end),(lon,lat) in sorted(self.object_preview.items(),key=lambda row:row[0][1:],reverse=True):
            index=line-first
            rows[index]=rows[index][:start]+f'{coordinate(lat,True)};{coordinate(lon,False)}'+rows[index][end:]
        self.editor.text.edit_separator()
        automatic=self.editor.text.cget('autoseparators')
        self.editor.text.configure(autoseparators=False)
        try:
            self.editor.text.delete(f'{first}.0',f'{last}.0')
            self.editor.text.insert(f'{first}.0',''.join(rows))
        finally:self.editor.text.configure(autoseparators=automatic)
        self.editor.text.edit_separator()
        self.object_preview={}
        self.editor.autosave();self.editor.refresh()
        self.select_object(path,first+1)
        self.redraw()

    def finish_point(self):
        if not self.points:return
        name=simpledialog.askstring(self.editor.tr('Add named point'),
                                   self.editor.tr('Point name (optional; blank = automatic):'),parent=self.editor.root)
        if name is None:return
        name=name.strip()
        if ';' in name or '\n' in name or '//' in name:return
        path=self.editor.path
        if not path or path.suffix.lower() not in ('.fix','.gts','.txi'):
            target=filedialog.asksaveasfilename(title=self.editor.tr('Save point'),defaultextension='.fix',
                filetypes=[('FIX','*.fix'),('Gates','*.gts'),('Taxiway labels','*.txi')],
                initialdir=self.editor.folder or Path.cwd())
            if not target:return
            path=Path(target).resolve()
        if path.suffix.lower() not in ('.fix','.gts','.txi'):return
        if not name:
            if path==self.editor.path:existing=self.editor.content()
            elif path.exists():
                from sector import read_sector_text
                existing=read_sector_text(path)
            else:existing=''
            names={row.split(';',1)[0].strip().upper() for row in existing.splitlines()}
            prefix={'.fix':'FIX','.gts':'GATE','.txi':'TAXI'}[path.suffix.lower()]
            number=1
            while f'{prefix}{number}' in names:number+=1
            name=f'{prefix}{number}'
        airport=''
        if path.suffix.lower() in ('.gts','.txi'):
            airport=simpledialog.askstring(self.editor.tr('Add named point'),'ICAO:',parent=self.editor.root)
            if not airport or len(airport)!=4 or not airport.isalnum():return
        lon,lat=self.points[0]
        pair=f'{coordinate(lat,True)};{coordinate(lon,False)};'
        value=(f'{name};{pair}0;0;\n' if path.suffix.lower()=='.fix' else
               f'{name};{airport.upper()};{pair}\n')
        if path!=self.editor.path:
            if not self.editor.guard():return
            try:
                if not path.exists():path.write_text('',encoding='utf-8')
            except OSError as error:
                messagebox.showerror(self.editor.tr('Save point'),str(error));return
            if not self.editor.load(path,guarded=True,preserve_view=True):return
            self.editor.project_files.add(path)
            self.editor.refresh_project_tree()
        self.editor.text.edit_separator()
        separator='' if not self.editor.content() or self.editor.content().endswith('\n') else '\n'
        self.editor.text.insert('end-1c',separator+value)
        self.editor.text.edit_separator()
        if self.editor.autosave():self.cancel()

    def insert_vertex(self,x,y):
        best=None
        best_score=None
        for path,shape in self.shapes():
            if not shape.polygon and path.suffix.lower() not in ('.geo','.rwy','.txo','.txc','.stp','.apr','.pier','.bld'):continue
            xy=[self.screen((v.x,v.y)) for v in shape.vertices]
            inside=False
            if shape.polygon and len(xy)>=3:
                previous=xy[-1]
                for point in xy:
                    ax,ay=previous;bx,by=point
                    if (ay>y)!=(by>y) and x<(bx-ax)*(y-ay)/(by-ay)+ax:inside=not inside
                    previous=point
            pairs=list(zip(shape.vertices,shape.vertices[1:]))
            if shape.polygon and len(shape.vertices)>2:pairs.append((shape.vertices[-1],shape.vertices[0]))
            for a,b in pairs:
                ax,ay=self.screen((a.x,a.y));bx,by=self.screen((b.x,b.y))
                dx,dy=bx-ax,by-ay
                length=dx*dx+dy*dy
                if not length:continue
                t=((x-ax)*dx+(y-ay)*dy)/length
                if not 0<t<1:continue
                sx,sy=ax+t*dx,ay+t*dy
                distance=math.hypot(sx-x,sy-y)
                if distance<=18 or inside:
                    score=(distance>18,distance,path!=self.editor.path)
                    if best_score is None or score<best_score:
                        best_score=score;best=(path,shape,a,b,self.location(sx,sy))
        if best is None:
            self.editor.status.set(self.editor.tr('Click an edge or inside a polygon to insert a vertex.'));return
        path,shape,a,b,point=best
        if path!=self.editor.path and not self.editor.load(path,preserve_view=True):return
        for vertex in (a,b):
            if self.editor.text.get(f'{vertex.line}.{vertex.start}',f'{vertex.line}.{vertex.end}')!=vertex.literal:return
        lon,lat=point
        pair=f'{coordinate(lat,True)};{coordinate(lon,False)}'
        if pair in (a.literal,b.literal):return
        if shape.polygon:
            if a.line==b.line:
                from coordinates import coordinate_pairs
                row=self.editor.text.get(f'{a.line}.0',f'{a.line}.end')
                literals=[]
                for _,_,start,end in coordinate_pairs(row.split('//',1)[0]):
                    literals.append(row[start:end])
                    if start==a.start:literals.append(pair)
                first,last=f'{a.line}.0',f'{a.line}.end'
                replacement=';\n'.join(literals)+';'
                if '//' in row:replacement+=' //'+row.split('//',1)[1]
            elif b.line>a.line:
                first=last=f'{b.line}.0';replacement=pair+';\n'
            else:
                first=last=f'{a.line}.end';replacement='\n'+pair+';'
        elif a.line==b.line:
            row=self.editor.text.get(f'{a.line}.0',f'{a.line}.end')
            suffix=row[b.end:]
            first,last=f'{a.line}.0',f'{a.line}.end'
            replacement=row[:a.end]+';'+pair+suffix+'\n'+pair+';'+b.literal+suffix
        else:return
        self.editor.text.edit_separator()
        separators=self.editor.text.cget('autoseparators')
        self.editor.text.configure(autoseparators=False)
        try:
            self.editor.text.delete(first,last)
            self.editor.text.insert(first,replacement)
        finally:self.editor.text.configure(autoseparators=separators)
        self.editor.text.edit_separator()
        self.editor.autosave()
        self.editor.refresh()
        self.redraw()
        self.editor.status.set(self.editor.tr('Vertex inserted.'))
