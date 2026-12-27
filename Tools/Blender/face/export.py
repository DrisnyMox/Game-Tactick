"""Данные лица для Unity: Assets/Characters/Survivor/Face/FaceData.json, их читает FaceModelPostprocessor.
BROWMAP - перевод развёртки в метры у бровей, числа стоят в CharacterFace.SetBrows."""
exec(open('Tools/Blender/face/face_mesh.py',encoding='utf-8').read())
import pickle,json
uvd=pickle.load(open(WORK+'uv.pkl','rb')); FN={**uvd['isl'],**uvd['off']}
gone=[i for i in range(len(FV)) if not keep[i]]
# глазница: воронка от краёв век вглубь, за глазное яблоко. Без неё сбоку в уголке глаза просвечивал фон
SOCKET=np.array([[.0552,.4712],[.0572,.4712],[.0552,.4732]])
for i in range(len(FV)):
    if keep[i] and set(FV[i])&set(APEX.values()): FN[i]=SOCKET
allT=np.array([t for t in SKIN_T]+[t for t in FILL])
def normals(Q,T,n=None):
    a,b,c=Q[T[:,0]],Q[T[:,1]],Q[T[:,2]]; f_=np.cross(b-a,c-a); N_=np.zeros_like(Q)
    for k in range(3): np.add.at(N_,T[:,k],f_)
    l=np.linalg.norm(N_,axis=1); l[l<1e-14]=1; return N_/l[:,None]
N0=normals(P,allT)
LV=[];LU=[];LTr=[];LN=[];o_=0
for s,up,Vv,R,U,T in LASH:
    # край нижних ресниц не доходит до верхней половины картинки: оттуда просвечивал корень верхних
    LV.append(Vv); u=U.copy(); u[:,1]=u[:,1]*(.5 if up else .468)+(.5 if up else 0); LU.append(u); LTr+=[[int(x)+o_ for x in t] for t in T]; o_+=len(Vv)
    d=R-ECS[s]; LN.append(d/np.linalg.norm(d,axis=1)[:,None])
r5=lambda a,n=6:[round(float(x),n) for x in np.asarray(a).ravel()]
shapes=[]
for n,f_ in S.items():
    frames=[.5,1.] if n in('BlinkL','BlinkR') else [1.]
    for fr in frames:
        kw={'frac':fr} if len(frames)>1 else {}
        D=f_(P,**kw); dn=normals(P+D,allT)-N0; 
        idx=np.where((np.linalg.norm(D,axis=1)>1e-5)|(np.linalg.norm(dn,axis=1)>.01))[0]
        ld=[]
        for s,up,Vv,R,U,T in LASH:
            if n in('BlinkL','BlinkR','EyeOpen','Squint'): 
                q=f_(Vv,root=R,**kw)
            else: q=lash_delta(n,s,up,Vv,R)
            ld.append(q)
        shapes.append(dict(name=n,weight=round(fr*100),index=[int(i) for i in idx],delta=r5(D[idx]),normal=r5(dn[idx],3),lash=r5(np.vstack(ld))))
# изнанка губ у щели рта: тёмное пятно текстуры лица вместо кожи тела. Наружная кожа здесь уже в развёртке лица, вне её остаётся только полость рта
inner=[]; du_,dv_=json.load(open(WORK+'dark.json'))
for i,f in enumerate(FV):
    if keep[i] and i not in FN:
        c=np.array(P)[list(f)].mean(0); ax=abs(c[0]-.0003)
        if ax<.0220 and abs(c[2]-.969)<.0130 and -.052<c[1]<.006: inner.append(i); FN[i]=np.array([[du_,dv_],[du_+.004,dv_],[du_,dv_+.004]])
fi=sorted(FN); print('LIPS',len(fi),'inner',len(inner))
# полость рта с обеих сторон: дальняя стенка повёрнута изнанкой, сквозь приоткрытый рот был виден фон
DARK=np.array([[du_,dv_],[du_+.004,dv_],[du_,dv_+.004]]); ADD=list(uvd['fill'])+[(tuple(int(x) for x in FV[i][::-1]),DARK) for i in inner]
# щёлочки у внутреннего края век: рёбра, у которых грань только с одной стороны, закрываются воронкой той же глазницы
weld={}; W_=[weld.setdefault(tuple((p*2e4).round().astype(int)),i) for i,p in enumerate(P)]; edges=defaultdict(int)
for t in [FV[i] for i in range(len(FV)) if keep[i]]+[t for t,_ in uvd['fill']]:
    for k in range(3): edges[tuple(sorted((W_[t[k]],W_[t[(k+1)%3]])))]+=1
for s in (1,-1):
    open_=[e for e,n in edges.items() if n==1 and np.linalg.norm(P[e[0]]-ECS[s])<.022 and P[e[0]][1]<-.02]
    near_=[e+(APEX[s],) for e in open_]+[tuple(sorted(set(a+b))) for a in open_ for b in open_ if a<b and len(set(a+b))==3]
    ADD+=[(tuple(int(x) for x in t[::k]),SOCKET) for t in near_ for k in (1,-1)]; print('SLITS',s,len(open_),len(near_))
NA=lambda v,u:-N0[v] if u is DARK else N0[v]
seal=np.where(np.abs(SEAL).max(1)>1e-6)[0]; print('SEAL',len(seal))
data=dict(points=r5(P),sealIndex=[int(i) for i in seal],sealDelta=r5(SEAL[seal]),faceTris=[int(x) for i in fi for x in FV[i]],faceUv=r5([FN[i] for i in fi],5),dropTris=[int(x) for i in gone for x in FV[i]],
 addTris=[int(x) for t,_ in ADD for x in t],addUv=r5([u for _,u in ADD],5),addNormals=r5([NA(v,u) for t,u in ADD for v in t],3),
 lashPoints=r5(np.vstack(LV)),lashNormals=r5(np.vstack(LN),3),lashUv=r5(np.vstack(LU),4),lashTris=[x for t in LTr for x in t],
 eyePoints=r5(EYE[0]),eyeTris=[int(x) for t in EYE[1] for x in t],eyeRadius=EYE_R,eyeLeft=r5(ECS[1]),eyeRight=r5(ECS[-1]),
 eyeSize=.17,eyeSpacing=.0026,eyeHeight=.0028,eyeDepth=.0022,shapes=shapes)
# место бровей в развёртке: точки над глазом и направления
pos=np.load(WORK+'pos.npy'); yy,xx=np.mgrid[0:2048:4,0:2048:4]; q=pos[::4,::4]; ok=~np.isnan(q[...,0])&(yy>2048*.17)&(q[...,2]>1.022)&(q[...,2]<1.037)&(np.abs(q[...,0]-X0)<.040)&(q[...,1]<-.015)
for s in (1,-1):
    o2=ok&((q[...,0]-X0)*s>.004); X_=np.c_[np.abs(q[...,0][o2]-X0),q[...,2][o2]-1.0295,np.ones(o2.sum())]
    print('BROWMAP',s,'u',np.linalg.lstsq(X_,(xx[o2]+.5)/2048,rcond=None)[0].round(4),'v',np.linalg.lstsq(X_,(yy[o2]+.5)/2048,rcond=None)[0].round(4))
json.dump(data,open(OUT+'FaceData.json','w'),separators=(',',':')); import os; print('EXPORT',os.path.getsize(OUT+'FaceData.json'),len(shapes),len(fi),len(gone),len(ADD))
