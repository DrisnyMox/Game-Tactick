"""Развёртка лица 2048: главный кусок кожи из текстуры тела и новые места для граней, которые генератор
раскидал по углам (губы, ноздри, изнанка век). Пишет в Temp/Face карту положений точек лица, кусок текстуры и uv.pkl."""
import os,time; t0=time.time()
exec(open('Tools/Blender/face/face_mesh.py',encoding='utf-8').read())
CR=(.756,.0,.980,.330)   # u0,v0,u1,v1 куска
N=2048
kidx=[i for i in range(len(FV)) if keep[i] and comp[FV[i][0]]==BODY and not (set(FV[i])&set(APEX.values()))]
main=[i for i in kidx if fu[i][:,0].min()>CR[0]+.002 and fu[i][:,0].max()<CR[2]-.002 and fu[i][:,1].max()<CR[3]-.002 and cen[i][2]>.93]
def is_main_island():
    # острова развёртки по общим вершинам (позиция+uv)
    key={}; par={}
    def fd(a):
        while par[a]!=a: par[a]=par[par[a]]; a=par[a]
        return a
    for i in main:
        ks=[(int(v),round(float(q[0]),5),round(float(q[1]),5)) for v,q in zip(FV[i],fu[i])]
        for k in ks: par.setdefault(k,k)
        for k in ks[1:]:
            a,b=fd(ks[0]),fd(k)
            if a!=b: par[a]=b
        key[i]=ks[0]
    g=defaultdict(list)
    for i in main: g[fd(key[i])].append(i)
    return max(g.values(),key=len)
ISL=is_main_island(); print('ISLAND',len(ISL),'of',len(main))
def cuv(q): return np.c_[(q[:,0]-CR[0])/(CR[2]-CR[0]),(q[:,1]-CR[1])/(CR[3]-CR[1])]
STRIP=.16   # нижняя полоса текстуры — под новые куски развёртки
NUV={i:np.c_[cuv(fu[i])[:,0],STRIP+cuv(fu[i])[:,1]*(1-STRIP)] for i in ISL}

isl=set(ISL)
off=[i for i in kidx if i not in isl and cen[i][1]<-.012 and abs(cen[i][0])<.040 and .950<cen[i][2]<1.034]
TR={('f',i):FV[i] for i in off}
for k,t in enumerate(FILL): TR[('l',k)]=np.array(t)
def nrm_(t):
    a,b,c=P[t]; n=np.cross(b-a,c-a); return n/max(np.linalg.norm(n),1e-12)
# куски: соседние грани с близкими нормалями
AXS=[np.array(a,float) for a in ((0,-1,0),(0,0,-1),(0,0,1),(1,0,0),(-1,0,0),(0,1,0),(.7,-.7,0),(-.7,-.7,0),(0,-.7,-.7),(0,-.7,.7))]
ax_={k:int(np.argmax([nrm_(t)@(a/np.linalg.norm(a)) for a in AXS])) for k,t in TR.items()}
par={k:k for k in TR}
def fd(a):
    while par[a]!=a: par[a]=par[par[a]]; a=par[a]
    return a
ed=defaultdict(list)
for k,t in TR.items():
    for a,b in ((0,1),(1,2),(2,0)): ed[tuple(sorted((int(t[a]),int(t[b]))))].append(k)
for L in ed.values():
    for k in L[1:]:
        if ax_[k]==ax_[L[0]]:
            a,b=fd(L[0]),fd(k)
            if a!=b: par[a]=b
G=defaultdict(list)
for k in TR: G[fd(k)].append(k)
DENS=6900.; boxes=[]
for g in G.values():
    a=AXS[ax_[g[0]]]/np.linalg.norm(AXS[ax_[g[0]]]); u_=np.cross([0,0,1.],a) if abs(a[2])<.9 else np.array([1.,0,0]); u_/=np.linalg.norm(u_); v_=np.cross(a,u_)
    q={k:np.c_[P[TR[k]]@u_,P[TR[k]]@v_]*DENS for k in g}; al=np.vstack(list(q.values())); mn=al.min(0); sz=al.max(0)-mn
    boxes.append((sz[1],sz[0],mn,q))
boxes.sort(key=lambda b:-b[0]); x=y=4.; rowh=0.; PADD=6
for h_,w_,mn,q in boxes:
    if x+w_+PADD>N-4: x=4.; y+=rowh+PADD; rowh=0.
    for k,v in q.items(): NUV[k]=(v-mn+[x,y])/N
    x+=w_+PADD; rowh=max(rowh,h_)
print('CHARTS',len(boxes),'faces',len(TR),'height',y+rowh,'of',STRIP*N)
assert y+rowh<STRIP*N-4
POS=np.full((N,N,3),np.nan,np.float32)
def rast(q,T3,pad):
    q=q*N; x0,y0=np.floor(q.min(0)).astype(int)-3; x1,y1=np.ceil(q.max(0)).astype(int)+3
    x0=max(x0,0);y0=max(y0,0);x1=min(x1,N-1);y1=min(y1,N-1)
    Xg,Yg=np.meshgrid(np.arange(x0,x1+1)+.5,np.arange(y0,y1+1)+.5); a,b,c=q; d=(b[0]-a[0])*(c[1]-a[1])-(c[0]-a[0])*(b[1]-a[1])
    if abs(d)<1e-7: return
    w1=((Xg-a[0])*(c[1]-a[1])-(c[0]-a[0])*(Yg-a[1]))/d; w2=((b[0]-a[0])*(Yg-a[1])-(Xg-a[0])*(b[1]-a[1]))/d; w0=1-w1-w2
    W=np.stack([w0,w1,w2],-1)
    if pad:
        # на 2 точки наружу — запас от просвечивания шва; берётся ближайшая точка грани
        L2=[np.linalg.norm(q[(k+2)%3]-q[(k+1)%3]) for k in range(3)]; dist=np.stack([W[...,k]*abs(d)/max(L2[k],1e-6) for k in range(3)],-1)
        ok=(dist>-2.2).all(-1); W=np.clip(W,0,None); W/=W.sum(-1,keepdims=True)
    else: ok=(W>=-1e-4).all(-1)
    pp=W@T3; sub=POS[y0:y1+1,x0:x1+1]; ok=ok&(np.isnan(sub[...,0])|(not pad)); sub[ok]=pp[ok]
for pad in (False,True):
    for k,q in NUV.items(): rast(q,P[TR[k]] if isinstance(k,tuple) else P[FV[k]],pad)
np.save(WORK+'pos.npy',POS)
import pickle
pickle.dump({'isl':{int(i):NUV[i] for i in ISL},'off':{int(k[1]):NUV[k] for k in TR if k[0]=='f'},'fill':[(FILL[k],NUV[('l',k)]) for k in range(len(FILL))],'strip':STRIP},open(WORK+'uv.pkl','wb'))
xs=(np.arange(N)+.5)/N*(CR[2]-CR[0])*4096+CR[0]*4096-.5; ys=((np.arange(N)+.5)/N-STRIP)/(1-STRIP)*(CR[3]-CR[1])*4096+CR[1]*4096-.5
xi=np.clip(np.floor(xs).astype(int),0,4094); yi=np.clip(np.floor(ys).astype(int),0,4094); fx=(xs-xi)[None,:,None]; fy=np.clip(ys-yi,0,1)[:,None,None]
C=np.asarray(TEX[yi[0]:yi[-1]+2,xi[0]:xi[-1]+2]); yy=yi-yi[0]; xx=xi-xi[0]
A=(C[yy][:,xx]*(1-fx)+C[yy][:,xx+1]*fx)*(1-fy)+(C[yy+1][:,xx]*(1-fx)+C[yy+1][:,xx+1]*fx)*fy
np.save(WORK+'crop.npy',A.astype(np.float32)); print('crop',A.shape,time.time()-t0)
print('done',time.time()-t0)
import json
json.dump({'up':[[abs(P[i][0]-X0),P[i][1],P[i][2]] for i in LID_UP],'lo':[[abs(P[i][0]-X0),P[i][1],P[i][2]] for i in LID_LO]},open(WORK+'rim.json','w'))
