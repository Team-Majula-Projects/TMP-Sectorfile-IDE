"""Interactive satellite preview; downloaded data never touches Tk off-thread."""
import io
import math
import queue
from concurrent.futures import ThreadPoolExecutor
from urllib.request import Request,urlopen
import tkinter as tk
from tkinter import ttk
from PIL import Image,ImageTk
from map_edit import world,geographic,TILE_URL

class CoordinatePreview(ttk.Frame):
    def __init__(self,parent,tr):
        super().__init__(parent)
        self.tr=tr;self.points=[];self.center=(128,128);self.zoom=2
        self.cache={};self.pending=set();self.failures=set();self.images=[]
        self.results=queue.Queue();self.closed=False
        self.pool=ThreadPoolExecutor(max_workers=3,thread_name_prefix='converter-map')
        ttk.Button(self,text=tr('Fit map'),command=self.fit).pack(anchor='w')
        self.canvas=tk.Canvas(self,background='#171717',highlightthickness=0,height=350)
        self.canvas.pack(fill='both',expand=True)
        self.canvas.bind('<Configure>',lambda e:self.redraw())
        self.canvas.bind('<ButtonPress-1>',self.press)
        self.canvas.bind('<B1-Motion>',self.drag)
        self.canvas.bind('<MouseWheel>',self.wheel)
        self.bind('<Destroy>',self.destroyed)
        self.poll_id=self.after(100,self.poll)

    def destroyed(self,event):
        if event.widget is not self:return
        self.closed=True;self.after_cancel(self.poll_id)
        self.pool.shutdown(wait=False,cancel_futures=True)

    def set_points(self,points):
        self.points=list(points);self.fit()

    def fit(self):
        if not self.points:
            self.redraw();return
        xs,ys=zip(*(world(lon,lat,0) for lon,lat in self.points))
        width=max(200,self.canvas.winfo_width())-70
        height=max(200,self.canvas.winfo_height())-70
        ratio=min(width/max(max(xs)-min(xs),.001),height/max(max(ys)-min(ys),.001))
        self.zoom=max(2,min(18,int(math.log2(ratio))))
        self.center=((max(xs)+min(xs))/2*2**self.zoom,(max(ys)+min(ys))/2*2**self.zoom)
        self.redraw()

    def press(self,event):
        self.start=(event.x,event.y);self.start_center=self.center

    def drag(self,event):
        self.center=(self.start_center[0]+self.start[0]-event.x,self.start_center[1]+self.start[1]-event.y)
        self.redraw()

    def wheel(self,event):
        old=self.zoom;self.zoom=max(2,min(20,old+(1 if event.delta>0 else -1)))
        width,height=self.canvas.winfo_width(),self.canvas.winfo_height()
        factor=2**(self.zoom-old)
        self.center=((self.center[0]+event.x-width/2)*factor-event.x+width/2,
                     (self.center[1]+event.y-height/2)*factor-event.y+height/2)
        self.redraw()

    def fetch(self,key):
        try:
            z,x,y=key
            request=Request(TILE_URL.format(z=z,x=x,y=y),headers={'User-Agent':'AuroraSectorEditor/1.0'})
            with urlopen(request,timeout=8) as response:data=response.read(2_000_000)
            self.results.put((key,Image.open(io.BytesIO(data)).convert('RGB')))
        except Exception:self.results.put((key,None))

    def poll(self):
        changed=False
        while not self.results.empty():
            key,tile=self.results.get_nowait();self.pending.discard(key)
            if tile is None:self.failures.add(key)
            else:self.cache[key]=tile
            changed=True
        while len(self.cache)>128:self.cache.pop(next(iter(self.cache)))
        if changed:self.redraw()
        if not self.closed:self.poll_id=self.after(100,self.poll)

    def redraw(self):
        if self.closed:return
        self.canvas.delete('all');self.images=[]
        width,height=self.canvas.winfo_width(),self.canvas.winfo_height()
        left,top=self.center[0]-width/2,self.center[1]-height/2
        if self.points:
            limit=2**self.zoom
            for y in range(math.floor(top/256),math.floor((top+height)/256)+1):
                if not 0<=y<limit:continue
                for x in range(math.floor(left/256),math.floor((left+width)/256)+1):
                    key=(self.zoom,x%limit,y);tile=self.cache.get(key)
                    if tile is None:
                        for z in range(self.zoom-1,1,-1):
                            factor=2**(self.zoom-z);parent=self.cache.get((z,(x%limit)//factor,y//factor))
                            if parent is not None:
                                size=256/factor;px=(x%factor)*size;py=(y%factor)*size
                                tile=parent.transform((256,256),Image.Transform.EXTENT,(px,py,px+size,py+size),Image.Resampling.BILINEAR)
                                break
                    if tile is not None:
                        image=ImageTk.PhotoImage(tile,master=self.canvas);self.images.append(image)
                        self.canvas.create_image(x*256-left,y*256-top,image=image,anchor='nw')
                    if key not in self.cache and key not in self.pending and key not in self.failures and len(self.pending)<48:
                        self.pending.add(key);self.pool.submit(self.fetch,key)
            for index,(lon,lat) in enumerate(self.points,1):
                x,y=world(lon,lat,self.zoom);x-=left;y-=top
                self.canvas.create_oval(x-4,y-4,x+4,y+4,fill='#00d0ff',outline='white',width=2)
                self.canvas.create_text(x+8,y-8,text=str(index),anchor='sw',fill='white')
        notice='Esri World Imagery · Esri, Maxar, Earthstar Geographics'
        if self.failures:notice=self.tr('Satellite preview unavailable; point positions remain visible.')+'\n'+notice
        self.canvas.create_text(width-8,height-8,text=notice,anchor='se',fill='white',width=max(100,width-16))
