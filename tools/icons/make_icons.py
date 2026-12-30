"""Draws the application's icons from the example "Hollow ball with three bores" into Metaxa.Web/wwwroot (needs numpy).

Large icons show the triangle mesh (ball.ply: PLY export of the example's domain, 7 divisions, quality mesh); the favicons
show the exact surfaces, because the lines of a mesh are lost at that size. Usage: python make_icons.py [output folder]
"""
import os, struct, sys, zlib
import numpy as np

HERE=os.path.dirname(os.path.abspath(__file__))
VIEW=(1,-1.4,.9)                        # towards the camera
BACKGROUND=np.array([24,32,42])/255.    # --panel of app.css
COL=np.array([(237,115,46),(51,140,229),(89,199,97),(217,77,153),(242,199,51)])/255.
def leaves(p):
    x,y,z=p[...,0],p[...,1],p[...,2]; r=x*x+y*y+z*z
    return np.stack([r-1,.390625-r,.25-(x+.64)**2-(y-.64)**2,.25-(y+.64)**2-(z+.64)**2,.25-(z-.64)**2-(x-.64)**2],-1)
def grad(p,k):
    x,y,z=p[:,0],p[:,1],p[:,2]; o=np.zeros_like(x)
    G=np.stack([np.stack(g,-1) for g in [(x,y,z),(-x,-y,-z),(-(x+.64),-(y-.64),o),(o,-(y+.64),-(z+.64)),(-(x-.64),o,-(z-.64))]],1)
    g=G[np.arange(len(k)),k]; return g/np.linalg.norm(g,axis=1,keepdims=True)
def frame(d,up=(0,0,1)):
    d=np.array(d,float); d/=np.linalg.norm(d); r=np.cross(up,d); r/=np.linalg.norm(r); return d,r,np.cross(d,r)
def shade(srgb,N,d,r,u,gloss):
    L=.55*d+.45*u-.35*r; L/=np.linalg.norm(L); H=L+d; H/=np.linalg.norm(H)
    return np.clip(srgb**2.2*(.30+.80*np.clip(N@L,0,1))[:,None]+gloss*(np.clip(N@H,0,1)**40)[:,None],0,1)
def exact(size,d,half,ss):
    """The exact surfaces: size*ss pixels a side, linear RGBA, orthographic, transparent background."""
    n=size*ss; d,r,u=frame(d); g=((np.arange(n)+.5)/n*2-1)*half
    U,V=np.meshgrid(g,-g); m=U*U+V*V<1; u0,v0=U[m],V[m]; t0=np.sqrt(1-u0*u0-v0*v0)
    base=u0[:,None]*r+v0[:,None]*u; t=t0-1e-9; hit=np.zeros(len(t),bool); T=np.zeros(len(t)); steps=260
    inside=lambda s:leaves(base+s[:,None]*d).max(-1)<0
    prev=t0.copy()+1e-6
    for i in range(steps+1):
        s=t0-1e-7-(2*t0)*i/steps; ins=inside(s)&~hit
        if ins.any():
            lo=prev[ins].copy(); hi=s[ins].copy(); b=base[ins]
            for _ in range(30):
                mid=(lo+hi)/2; q=leaves(b+mid[:,None]*d).max(-1)<0; hi=np.where(q,mid,hi); lo=np.where(q,lo,mid)
            T[ins]=hi; hit|=ins
        prev=np.where(hit,prev,s)
    P=base[hit]+T[hit][:,None]*d; k=leaves(P).argmax(-1); N=grad(P,k)
    c=shade(COL[k],N,d,r,u,.35)
    img=np.zeros((n*n,4)); idx=np.flatnonzero(m.ravel())[hit]; img[idx,:3]=c; img[idx,3]=1
    return img.reshape(n,n,4)
def read_ply(path):
    b=open(path,'rb').read(); i=b.index(b'end_header\n')+11; h=b[:i].decode().split('\n')
    count=lambda s:int(next(l for l in h if l.startswith('element '+s)).split()[2]); nv,nf=count('vertex'),count('face')
    f=np.frombuffer(b,np.dtype([('n','u1'),('v','<i4',3),('c','u1',3),('s','<i4')]),nf,i+24*nv)
    return np.frombuffer(b,'<f8',3*nv,i).reshape(-1,3),f['v'],f['c']/255.
def mesh(size,d,half,ss,line):
    """The triangle mesh, with lines of the given width (pixels of the icon)."""
    n=size*ss; d,r,u=frame(d); X,F,C=read_ply(HERE+'/ball.ply'); A=X[F]
    N=np.cross(A[:,1]-A[:,0],A[:,2]-A[:,0]); N/=np.linalg.norm(N,axis=1,keepdims=True); c=shade(C,N,d,r,u,.10)
    px=(A@r/half+1)*n/2-.5; py=(1-A@u/half)*n/2-.5; pz=A@d; img=np.zeros((n,n,4)); dep=np.full((n,n),-9.)
    for t in np.flatnonzero(N@d>0):
        x,y,z=px[t],py[t],pz[t]; x0,x1=max(int(x.min()),0),min(int(x.max())+2,n); y0,y1=max(int(y.min()),0),min(int(y.max())+2,n)
        gx,gy=np.meshgrid(np.arange(x0,x1),np.arange(y0,y1)); D=(x[1]-x[0])*(y[2]-y[0])-(x[2]-x[0])*(y[1]-y[0])
        w=np.stack([((x[(k+1)%3]-gx)*(y[(k+2)%3]-gy)-(x[(k+2)%3]-gx)*(y[(k+1)%3]-gy))/D for k in range(3)])
        far=np.min([w[k]*abs(D)/np.hypot(x[(k+1)%3]-x[(k+2)%3],y[(k+1)%3]-y[(k+2)%3]) for k in range(3)],0)
        q=(w[0]*z[0]+w[1]*z[1]+w[2]*z[2]); s=(w.min(0)>=-1e-9)&(q>dep[y0:y1,x0:x1])
        dep[y0:y1,x0:x1][s]=q[s]; dark=np.where(far<line*ss/2,.13,1.)[s]
        img[y0:y1,x0:x1][s]=np.concatenate([c[t]*dark[:,None],np.ones((s.sum(),1))],1)
    return img
def down(img,ss):
    n=img.shape[0]//ss; return img.reshape(n,ss,n,ss,4).mean((1,3))
def over(img,bg):   # premultiplied linear -> srgb 0..255
    c=img[...,:3]+(1-img[...,3:])*bg**2.2; return (np.clip(c,0,1)**(1/2.2)*255+.5).astype(np.uint8)
def clear(img):     # premultiplied linear -> straight sRGB with alpha
    a=img[...,3:]; c=img[...,:3]/np.maximum(a,1e-9)
    return (np.concatenate([np.clip(c,0,1)**(1/2.2),a],-1)*255+.5).astype(np.uint8)
def png(path,a):
    h,w,ch=a.shape; raw=b''.join(b'\0'+a[y].tobytes() for y in range(h)); C=lambda t,x:struct.pack('>I',len(x))+t+x+struct.pack('>I',zlib.crc32(t+x))
    open(path,'wb').write(b'\x89PNG\r\n\x1a\n'+C(b'IHDR',struct.pack('>IIBBBBB',w,h,8,6 if ch==4 else 2,0,0,0))+C(b'IDAT',zlib.compress(raw,9))+C(b'IEND',b''))

if __name__=='__main__':
    out=sys.argv[1] if len(sys.argv)>1 else HERE+'/../../Metaxa.Web/wwwroot'
    for s in (16,32,48): png(f'{out}/favicon-{s}.png',clear(down(exact(s,VIEW,1.02,16),16)))
    png(out+'/logo.png',clear(down(exact(132,VIEW,1.02,6),6)))       # in the app, 44 px: sharp up to 3 device pixels per px
    for s in (192,512): png(f'{out}/icon-{s}.png',clear(down(mesh(s,VIEW,1.04,4,s/190),4)))
    # filled squares: iOS rounds the corners, Android may cut a circle of 80 % of the side (the ball stays inside it)
    png(out+'/apple-touch-icon.png',over(down(mesh(180,VIEW,1.2,4,1),4),BACKGROUND))
    for s in (192,512): png(f'{out}/icon-maskable-{s}.png',over(down(mesh(s,VIEW,1.38,4,s/210),4),BACKGROUND))
