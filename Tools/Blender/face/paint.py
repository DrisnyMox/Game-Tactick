"""Рисует кожу лица, нормали и маску (губы, гладкость) по положению точек на лице, а не по картинке: на развёртке
соседние места лица лежат порознь. Старые брови, тени ресниц и рваный рот заливаются тоном кожи вокруг."""
import os
ROOT=os.getcwd().replace('\\','/')+'/'; WORK=ROOT+'Temp/Face/'; OUT=ROOT+'Assets/Characters/Survivor/Face/'; SKIN=ROOT+'Assets/Models/20261121003938_8b8745d5_Textures/texture_pbr_20250901'
import bpy,numpy as np,time,os
N=2048; t0=time.time()
rng=np.random.default_rng(7)
A=np.load(WORK+'crop.npy'); POS=np.load(WORK+'pos.npy'); V=~np.isnan(POS[:,:,0]); STRIP=.16; SR=int(N*STRIP); VS=V.copy(); V[:SR]=False
Pz=np.nan_to_num(POS,nan=9.); X=Pz[:,:,0]-.0003; Y=Pz[:,:,1]; Z=Pz[:,:,2]; AX=np.abs(X)
def ss(a,b,x):
    t=np.clip((x-a)/(b-a),0,1); return t*t*(3-2*t)
def blur(a,r):
    """размытие ящиком в три прохода"""
    a=a.astype(np.float32)
    for _ in range(3):
        for ax in (0,1):
            c=np.cumsum(np.concatenate([np.repeat(np.take(a,[0],ax),r+1,ax),a,np.repeat(np.take(a,[-1],ax),r,ax)],ax),ax,dtype=np.float64)
            n=a.shape[ax]; a=((np.take(c,np.arange(2*r+1,2*r+1+n),ax)-np.take(c,np.arange(0,n),ax))/(2*r+1)).astype(np.float32)
    return a
def noise(sc,seed):
    r=np.random.default_rng(seed); k=max(2,int(N/sc)); g=r.standard_normal((k+2,k+2)).astype(np.float32)
    x=np.arange(N)/sc; i=np.minimum(x.astype(int),k); f=(x-i); f=f*f*(3-2*f); i1=np.minimum(i+1,k+1)
    a=g[i][:,i]*(1-f)[None]+g[i][:,i1]*f[None]; b=g[i1][:,i]*(1-f)[None]+g[i1][:,i1]*f[None]
    return a*(1-f)[:,None]+b*f[:,None]
def inpaint(a,mask):
    """заполнение дыры от крупного к мелкому (пирамида средних)"""
    w=(~mask).astype(np.float32); lv=[(a*w[...,None],w)]
    while lv[-1][1].shape[0]>4:
        c,q=lv[-1]; h=c.shape[0]//2
        lv.append((c.reshape(h,2,h,2,-1).mean((1,3)),q.reshape(h,2,h,2).mean((1,3))))
    c,q=lv[-1]; out=c/np.maximum(q,1e-6)[...,None]
    for c,q in lv[-2::-1]:
        n=c.shape[0]; yy=(np.arange(n)+.5)/2-.5; i=np.clip(np.floor(yy).astype(int),0,n//2-1); j=np.minimum(i+1,n//2-1); f=np.clip(yy-i,0,1)
        up=(out[i][:,i]*(1-f)[None,:,None]+out[i][:,j]*f[None,:,None])*(1-f)[:,None,None]+(out[j][:,i]*(1-f)[None,:,None]+out[j][:,j]*f[None,:,None])*f[:,None,None]
        k=np.clip(q,0,1)[...,None]; out=np.where(k>1e-6,c/np.maximum(k,1e-6),0)*k+up*(1-k)
    return out
# ---- что стираем
brow=(Z>1.0215)&(Z<1.0375)&(AX>.003)&(AX<.046)&(Y<-.012)
eye=(((AX-.0215)/.0165)**2+((Z-1.0145)/.0098)**2<1)&(Y<-.028)
mouth=((AX/.0215)**2+((Z-.9675)/.0125)**2<1)&(Y<-.02)
nose=(AX<.0135)&(Z>.9775)&(Z<.9905)&(Y<-.040)
noseside=(X<-.0035)&(X>-.0135)&(Z>.985)&(Z<1.004)&(Y<-.03)|(X>.0035)&(X<.0135)&(Z>.985)&(Z<1.004)&(Y<-.03)
lum=A.mean(2); dark=(lum<.42)&V&(Y<0)&(Z>.95)
temple=(AX>.036)&(AX<.052)&(Z>1.012)&(Z<1.030)&(Y<-.01)
M=brow|eye|mouth|nose|noseside|temple|(blur(dark.astype(np.float32),4)>.02)&(Y<-.012)
M=M|~V
base=inpaint(A,M); soft=blur(M.astype(np.float32),5)[...,None]; base=np.where(M[...,None],base,A*(1-soft)+base*soft)
# симметричный общий тон лица спереди: убирает пятна разной яркости слева и справа
from mathutils.kdtree import KDTree
sy,sx=np.mgrid[SR:N:6,0:N:6]; sy=sy.ravel();sx=sx.ravel(); g=V[sy,sx]&(Y[sy,sx]<.0)&(Z[sy,sx]>.94); sy=sy[g];sx=sx[g]; kd=KDTree(len(sy))
for n,(a,b) in enumerate(zip(sy,sx)): kd.insert(POS[a,b],n)
kd.balance(); ty,tx=np.mgrid[0:SR:4,0:N:4]; low=np.zeros((*ty.shape,3),np.float32); lw=np.zeros(ty.shape,np.float32)
for r in range(ty.shape[0]):
    for c in range(ty.shape[1]):
        a,b=ty[r,c],tx[r,c]
        if VS[a,b]:
            f=kd.find_n(POS[a,b],6); w=np.array([1/(q[2]+3e-4) for q in f]); low[r,c]=(np.array([base[sy[q[1]],sx[q[1]]] for q in f])*w[:,None]).sum(0)/w.sum(); lw[r,c]=1
up_=np.repeat(np.repeat(low,4,0),4,1)[:SR]; uw=np.repeat(np.repeat(lw,4,0),4,1)[:SR]
k=blur(uw,3); up_=blur(up_*uw[...,None],3)/np.maximum(k,1e-3)[...,None]; base[:SR]=np.where(k[...,None]>1e-3,up_,base[:SR]); V=VS
face=(ss(.02,-.02,Y)*ss(.935,.955,Z)*V)
# ---- кожа
sk=base.copy()
mott=noise(90,1)*.55+noise(34,2)*.35+noise(12,3)*.25
sk*=1+(mott*.012)[...,None]
red=np.exp(-(((AX-.030)/.015)**2+((Z-.992)/.013)**2))*(Y<-.01)+.8*np.exp(-((X/.007)**2+((Z-.988)/.008)**2))*(Y<-.05)+.35*np.exp(-((X/.012)**2+((Z-.950)/.008)**2))*(Y<-.02)
sk=sk*(1-red[...,None]*np.array([.00,.055,.05]))
fine=rng.standard_normal((N,N)).astype(np.float32); fine=blur(fine,1); fine/=fine.std()
sk*=1+(fine*.008*face)[...,None]
# тень глазницы и складка века
crease=np.exp(-((Z-(1.0205-.0022*((AX-.0215)/.010)**2))/.0011)**2)*ss(.0135,.0070,np.abs(AX-.0215))*ss(-.028,-.036,Y)
sk*=1-(crease*.16)[...,None]*np.array([.7,1,1])
lidz=(((AX-.0215)/.0125)**2+((Z-1.0138)/.0062)**2)
lidt=np.exp(-((np.sqrt(np.maximum(lidz,0))-1)/.28)**2)*ss(-.029,-.038,Y)
sk*=1-(lidt)[...,None]*np.array([.03,.09,.075])
# подводка по верхнему краю века
import json
rim=json.load(open(WORK+'rim.json'))
def dcurve(c):
    c=np.array(c); d=np.full((N,N),9.,np.float32); idx=(Y<-.03)&(AX>.006)&(AX<.04)&(Z>1.0)&(Z<1.03)
    q=np.stack([AX[idx],Y[idx],Z[idx]],1); best=np.full(len(q),9.)
    for a,b in zip(c[:-1],c[1:]):
        ab=b-a; t=np.clip(((q-a)@ab)/(ab@ab),0,1); best=np.minimum(best,np.linalg.norm(q-a-t[:,None]*ab,axis=1))
    d[idx]=best; return d
du,dl=dcurve(rim['up']),dcurve(rim['lo'])
sk*=1-(np.exp(-(du/.0007)**2)*.55)[...,None]*np.array([.9,1,1])
sk=sk*(1-(np.exp(-(dl/.0008)**2)*.35)[...,None])+np.array([.80,.50,.46])*(np.exp(-(dl/.0008)**2)*.35)[...,None]
# ноздри
nos=np.exp(-(((AX-.0047)/.0025)**2+((Z-.9836)/.0021)**2+((Y+.0520)/.0050)**2)**1.6)
sk=sk*(1-(nos*.9)[...,None])+np.array([.16,.07,.055])*(nos*.9)[...,None]
ala=np.exp(-((np.sqrt(((AX-.0088)/.0052)**2+((Z-.9862)/.0056)**2)-1)/.22)**2)*(AX>.0088)*(Y<-.038)
sk*=1-(ala*.07)[...,None]*np.array([.7,1,1])
# ---- губы
up=np.interp(AX,[0,.0032,.0075,.012,.0158],[.9738,.9749,.9739,.9718,.9689]); lo=np.interp(AX,[0,.005,.010,.0135,.0158],[.9611,.9613,.9631,.9656,.9683])
e=.0009; front=(Y<-.030)&(AX<.0175)
lip=(ss(up+e,up-e,Z)*ss(lo-e,lo+e,Z)*ss(.0166,.0150,AX))*front

line=.9686+.0004*np.cos(AX/.004)-.0*AX
isup=ss(line-.0003,line+.0003,Z)
lines=np.sin(AX*5200+noise(40,9)*2.2)*.5+np.sin(AX*9100+noise(25,10)*3)*.3
lc=np.array([.74,.40,.37])*(1-.13*isup[...,None])*(1+(lines*.028)[...,None])
lc=lc*(1+(.09*np.exp(-((AX/.007)**2+((Z-.9643)/.0022)**2)))[...,None])
lc=lc*(1-(.42*np.exp(-((Z-line)/.0007)**2))[...,None]*np.array([.75,1,1]))
sk=sk*(1-(lip*.93)[...,None])+lc*(lip*.93)[...,None]
corner=np.exp(-(((AX-.0160)/.0016)**2+((Z-.9680)/.0014)**2))*(Y<-.03); sk*=1-(corner*.34)[...,None]
inner=(AX<.0165)&(Z>.9635)&(Z<.9735)&(Y>-.0462)&(Y<.0)&V; inn=blur(inner.astype(np.float32),2)
sk=np.clip(sk,0,1)
# тёмное пятно: сюда export.py кладёт изнанку губ, у неё в щели рта горел край
fr=~V; fr[SR-8:]=False; fr[:8]=False; fr[:,:8]=False; fr[:,-8:]=False; free=blur((fr).astype(np.float32),1)>.999; fc=blur(free.astype(np.float32),24)
j=np.unravel_index(np.argmax(np.where(fc>.9999,1,0)*(1+np.arange(N)[:,None]/N)),fc.shape); print('DARK',j,fc[j]); json.dump([(int(j[1])+.5)/N,(int(j[0])+.5)/N],open(WORK+'dark.json','w'))
fy,fx=j; DARK=np.array([.16,.07,.06])
# ---- карта высот -> нормаль
h=fine*.35*face*(1-lip)+lines*lip*1.1+noise(7,21)*.35*face*(1-lip)+noise(3.2,22)*.3*face*(1-lip)
gx=np.gradient(h,axis=1);gy=np.gradient(h,axis=0)
nb_=bpy.data.images.load(SKIN+'_normal.png'); nb_.colorspace_settings.name='Non-Color'; S_=nb_.size[0]; b=np.empty(S_*S_*4,np.float32); nb_.pixels.foreach_get(b); b=b.reshape(S_,S_,4)[:,:,:3]
u=(np.arange(N)+.5)/N; xi=np.clip((( .756+.224*u)*S_).astype(int),0,S_-1); yi=np.clip((.33*(u-STRIP)/(1-STRIP)*S_).astype(int),0,S_-1)
nn=b[yi][:,xi]*2-1; nn=blur(nn,2); nn[:SR]=[0,0,1]; MM=blur((M|mouth|nose).astype(np.float32),6)[...,None]; nn=nn*(1-MM)+np.array([0,0,1.])*MM
print('NRM range',nn[...,0][V].std(),nn[...,1][V].std())
nn[...,0]-=gx*.10; nn[...,1]-=gy*.10; nn/=np.linalg.norm(nn,axis=2)[...,None]
# ---- маска: R губы, G гладкость, B затенение (рот между губами и ноздри изнутри: туда не достаёт ни солнце, ни небо)
from mathutils.bvhtree import BVHTree
from mathutils import Vector
import sys; sys.path.insert(0,ROOT+'Tools/Blender/face'); import face_mesh
head=face_mesh.P; allT=[t for t in face_mesh.SKIN_T]+[t for t in face_mesh.FILL]
tree=BVHTree.FromPolygons([tuple(p) for p in head],[tuple(int(i) for i in f) for f in allT])
ga=np.pi*(3-5**.5); disk=[(np.sqrt((i+.5)/20)*np.cos(i*ga),np.sqrt((i+.5)/20)*np.sin(i*ga)) for i in range(20)]
zone=V&(Y<.0)&((AX<.0175)&(np.abs(Z-line)<.0062)|(((AX-.0050)/.0050)**2+((Z-.9865)/.0065)**2<1)&(Y<-.036))
shade=np.zeros((N,N),np.float32); half=np.zeros((N//2,N//2),np.float32); hits=0
for a_,b_ in zip(*np.nonzero(zone[::2,::2])):
    p=Vector(POS[a_*2,b_*2]); q,n_,_,_=tree.find_nearest(p); t1=n_.orthogonal().normalized(); t2=n_.cross(t1); o=q+n_*.00012
    hits=sum(tree.ray_cast(o,t1*u_+t2*w_+n_*max(0,1-u_*u_-w_*w_)**.5,.025)[0] is not None for u_,w_ in disk); half[a_,b_]=hits/20
shade=np.repeat(np.repeat(blur(half,1),2,0),2,1); print('SHADE',int(zone[::2,::2].sum()),np.percentile(shade[zone],[5,50,95]).round(2))
nosezone=zone&(Z>.978); shade=np.clip(shade+.18*nosezone,0,1)*zone  # доля закрытого неба, во что её превратить, решает FaceInput.hlsl
sm=.40+.10*np.exp(-((X/.012)**2+((Z-1.0)/.03)**2))*(Y<-.03)+.07*np.exp(-((X/.03)**2+((Z-1.055)/.018)**2))*(Y<-.02)
sm=sm*(1-lip)+.60*lip+.18*np.exp(-(dl/.0012)**2)+.1*np.exp(-(du/.0012)**2); sm+=mott*.012+fine*.01
def save(n,a,alpha=None,nc=False):
    im=bpy.data.images.new(n,a.shape[1],a.shape[0],alpha=alpha is not None)
    if nc: im.colorspace_settings.name='Non-Color'
    o=np.ones((a.shape[0],a.shape[1],4),np.float32); o[:,:,:3]=a if a.ndim==3 else a[...,None]
    if alpha is not None: o[:,:,3]=alpha
    im.alpha_mode='CHANNEL_PACKED'
    im.pixels.foreach_set(np.clip(o,0,1).ravel()); im.filepath_raw=OUT+n+'.png'; im.file_format='PNG'; im.save()
def fill(a): return inpaint(a,~V) 
sk2=fill(sk); sk2[fy-34:fy+34,fx-34:fx+34]=DARK
save('Face',sk2); save('Face_normal',nn*.5+.5,nc=True)
hm=np.stack([lip,np.clip(sm,0,1),shade],2).astype(np.float32); hm=fill(hm); hm[fy-34:fy+34,fx-34:fx+34]=[0,0,1]  # за краем лоскута маска продолжается, иначе шов светится
save('Face_mask',hm.reshape(1024,2,1024,2,3).mean((1,3)),nc=True)
print('PAINT',round(time.time()-t0,1))
