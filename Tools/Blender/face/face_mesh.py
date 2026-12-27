"""Голова игрока: общая часть скриптов лица (layout.py, export.py, preview.py подключают её через exec).

Читает FBX тела, находит и убирает старые глаза и ресницы (вросшие в веко — по тёмному цвету текстуры),
сажает новые глаза и ресницы и описывает формы лица. FBX не меняется.
Координаты Blender: лицом в -Y, левая сторона персонажа на +X. Запуск — из корня проекта, порядок в README.md.
Номера вершин ниже — вершины этого FBX: для другой модели их надо найти заново.
"""
import os
from collections import defaultdict

import bpy
import numpy as np
from mathutils import Vector

ROOT = os.getcwd().replace('\\', '/') + '/'
WORK = ROOT + 'Temp/Face/'
OUT = ROOT + 'Assets/Characters/Survivor/Face/'
MODEL = ROOT + 'Assets/Models/20261121003938_8b8745d5'
SKIN = MODEL + '_Textures/texture_pbr_20250901'
os.makedirs(WORK, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=MODEL + '.fbx')
o = [x for x in bpy.context.scene.objects if x.type == 'MESH'][0]
m = o.data
P = np.array([(o.matrix_world @ v.co)[:] for v in m.vertices])


# ---- куски сетки, не связанные друг с другом: тело, глаза, ресницы, зубы, язык
def components(count, edges):
    p = list(range(count))

    def find(a):
        while p[a] != a:
            p[a] = p[p[a]]
            a = p[a]
        return a
    for a, b in edges:
        a, b = find(a), find(b)
        if a != b:
            p[a] = b
    return np.array([find(i) for i in range(count)])


comp = components(len(P), [e.vertices[:] for e in m.edges])
BODY = comp[0]


def sphere(Q):
    A = np.c_[2 * Q, np.ones(len(Q))]
    s = np.linalg.lstsq(A, (Q ** 2).sum(1), rcond=None)[0]
    return s[:3], np.sqrt(s[3] + (s[:3] ** 2).sum())


# ---- старые глаза и ресницы
OLD_PARTS = [4903, 5000, 4454, 4455, 5088, 5119, 5150, 5181]
if os.path.exists(WORK + 'tex.npy'):
    TEX = np.load(WORK + 'tex.npy', mmap_mode='r')
else:
    _i = bpy.data.images.load(SKIN + '.png')
    _b = np.empty(4096 * 4096 * 4, np.float32)
    _i.pixels.foreach_get(_b)
    TEX = _b.reshape(4096, 4096, 4)[:, :, :3].copy()
    np.save(WORK + 'tex.npy', TEX)
UV = m.uv_layers[0].data
def samp(u,v): return TEX[min(4095,int(v*4096)),min(4095,int(u*4096))]
fu=np.array([[UV[l].uv[0],UV[l].uv[1]] for p_ in m.polygons for l in p_.loop_indices]).reshape(-1,3,2)
fl=[]
for q in fu:
    s=[samp(*(q[0]*a+q[1]*b+q[2]*c)) for a,b,c in ((.34,.33,.33),(.6,.2,.2),(.2,.6,.2),(.2,.2,.6))]
    fl.append(np.mean(s,0).mean())
fl=np.array(fl)
FV=np.array([p_.vertices[:] for p_ in m.polygons])
cen=P[FV].mean(1)
def eyereg(c): return .008<abs(c[0])<.037 and 1.008<c[2]<1.024 and c[1]<-.034
keep=np.array([comp[FV[i][0]] not in OLD_PARTS and not (eyereg(cen[i]) and fl[i]<.3) for i in range(len(FV))])
KF=FV[keep]
X0=.0003
def ss(a,b,x):
    t=np.clip((x-a)/(b-a),0,1); return t*t*(3-2*t)
def ell(Q,c,r,plateau=0.):
    """Плавное пятно с центром c и полуосями r, симметрично по x"""
    q=np.c_[np.abs(Q[:,0]-X0),Q[:,1],Q[:,2]]
    t=np.linalg.norm((q-np.array(c))/np.array(r),axis=1)
    t=np.clip((t-plateau)/(1-plateau),0,1)
    return (1-t*t)**2
def mid(Q,c,r,plateau=0.):
    q=np.c_[Q[:,0]-X0,Q[:,1],Q[:,2]]
    t=np.linalg.norm((q-np.array(c))/np.array(r),axis=1)
    t=np.clip((t-plateau)/(1-plateau),0,1)
    return (1-t*t)**2
def sg(Q): return np.sign(Q[:,0]-X0)
# ---- глаз
RING_UP=[1161,1061,1025,1120,1246,1329]; RING_LO=[1302,1290,1230,1138,1074,1102,1185,1254,1244]
LID_UP=[1145,1059,977,979,1149,1234,1319]; LID_LO=[1139,1116,1057,1041,1137,1228,1317]
LID_FILL_OUT=[1187,1078,1059,975,977,979,1149,1234,1319,1329]; LID_FILL_IN=[1161,1061,1025,1120,1246,1329]
from mathutils.kdtree import KDTree
used=sorted(set(KF.ravel()))
kd=KDTree(len(used)); [kd.insert(P[i],int(i)) for i in used]; kd.balance()
def mir(i):
    p=P[i]; return kd.find((2*X0-.0001-p[0],p[1],p[2]))[1]
MIR={i:mir(i) for i in RING_UP+RING_LO+LID_UP+LID_LO+LID_FILL_OUT+LID_FILL_IN}
def side(L,s): return L if s>0 else [MIR[i] for i in L]
APEX={1:1655}
APEX[-1]=mir(1655)
ringP=P[RING_UP+RING_LO]
c0,r0=sphere(ringP)
EYE_R=.0100
# центр: шар радиуса EYE_R вплотную за кромкой
best=None
for cx in np.linspace(.0195,.0225,13):
    for cy in np.linspace(-.034,-.029,41):
        for cz in np.linspace(1.0118,1.0142,13):
            d=np.linalg.norm(ringP-[cx,cy,cz],axis=1)-EYE_R
            if d.min()<.00015: continue
            sc=(d**2).sum()
            if best is None or sc<best[0]: best=(sc,cx,cy,cz,d.max())
EC=np.array(best[1:4]); print('EYE fit',EC,'gap max',best[4],'ring fit',c0,r0)
ECS={1:EC,-1:np.array([2*X0-.0001-EC[0],EC[1],EC[2]])}
def theta(Q,C): return np.arctan2(Q[:,2]-C[2],-(Q[:,1]-C[1]))
LIDS={}
for s in (1,-1):
    C=ECS[s]; up=P[side(LID_UP,s)]; lo=P[side(LID_LO,s)]
    LIDS[s]=((up[:,0]-X0)*s,theta(up,C),(lo[:,0]-X0)*s,theta(lo,C))
def blink(Q,s,upper=1.,lower=1.,frac=1.,root=None):
    """Веко едет по глазу: поворот вокруг оси X через центр глаза. root — точки, по которым берётся угол (ресницы)"""
    C=ECS[s]; ux,ut,lx,lt=LIDS[s]
    B=Q if root is None else root
    x=(B[:,0]-X0)*s
    tu=np.interp(x,ux,ut); tl=np.interp(x,lx,lt)
    th=theta(B,C); op=np.maximum(tu-tl,0); close=tl+.14*op
    fx=ss(.0085,.0115,x)*(1-ss(.0298,.0335,x))
    front=(B[:,1]<-.033)
    isup=th>(tu+tl)*.5
    fu=np.where(isup,1-ss(0,np.radians(42),th-tu),0)
    fl_=np.where(~isup,1-ss(0,np.radians(35),tl-th),0)
    ang=(-(tu-close)*fu*upper+(close-tl)*fl_*lower)*fx*front*frac
    r=np.linalg.norm(B-C,axis=1); ang=np.where(r<.022,ang,0)
    dy=Q[:,1]-C[1]; dz=Q[:,2]-C[2]
    # угол растёт вверх: точка (-cos, sin)
    ca,sa=np.cos(ang),np.sin(ang)
    ny=dy*ca-dz*sa*-1*-1; nz=dz*ca-dy*sa
    ny=dy*ca+dz*sa
    D=np.zeros_like(Q); D[:,1]=ny-dy; D[:,2]=nz-dz
    return D
# ---- верх и низ рта по расстоянию вдоль сетки
import heapq
nb=defaultdict(set)
for t in KF:
    for a in t: nb[a]|=set(t)-{a}
def geo(src):
    d={src:0.}; h=[(0.,src)]
    while h:
        q,v=heapq.heappop(h)
        if q>d[v]: continue
        for n in nb[v]:
            e=q+np.linalg.norm(P[n]-P[v])
            if e<d.get(n,9): d[n]=e; heapq.heappush(h,(e,n))
    return np.array([d.get(i,9.) for i in range(len(P))])
def near(p): return kd.find(p)[1]
gU=geo(near((X0,-.0518,.9747))); gL=geo(near((X0,-.0494,.9619)))
LOWER_BASE=ss(-.0012,.0012,gU-gL)
def lower(Q):
    if len(Q)==len(P): return LOWER_BASE
    return np.zeros(len(Q))
# запас смыкания: у модели губы касаются краями впритык, и от ползунков между ними появлялась тёмная щёлочка.
# Внутренний край нижней губы заходит за верхнюю на миллиметр, снаружи его не видно. К вершинам меша прибавляется при импорте
SEAL=np.zeros_like(P)
SEAL[:,2]=.0010*((LOWER_BASE>.5)&(P[:,1]>-.0468)&(P[:,1]<-.0380)&(P[:,2]>.9679)&(P[:,2]<.9695))*(1-ss(.0090,.0125,np.abs(P[:,0]-X0)))
Z=lambda Q:np.zeros((len(Q),3))
def vec(w,x,y,z,Q):
    return np.c_[w*x*sg(Q),w*y,w*z]
def eyew(Q): return ell(Q,(EC[0]-X0,-.040,EC[2]+.001),(.0205,.022,.0185),.45)
def eyec(Q):
    return np.where((Q[:,0]>X0)[:,None],ECS[1],ECS[-1])
S={}
def faceW(Q):
    x=np.abs(Q[:,0]-X0); w=ss(.944,.965,Q[:,2])*(1-ss(1.045,1.08,Q[:,2]))*ss(.010,.034,x)*(1-ss(.015,.06,Q[:,1]))
    return vec(w*(1-ell(Q,(EC[0]-X0,-.040,EC[2]+.001),(.0235,.030,.0215),.62)),.0038,0,0,Q)
S['FaceWidth']=faceW
S['Cheekbones']=lambda Q:vec(ell(Q,(.036,-.027,.999),(.021,.024,.017)),.0044,-.0028,.0004,Q)
S['Cheeks']=lambda Q:vec(ell(Q,(.030,-.030,.978),(.021,.026,.020)),.0046,-.0040,-.0004,Q)
S['Forehead']=lambda Q:vec(mid(Q,(0,-.045,1.054),(.044,.034,.027)),0,-.0048,.0004,Q)
S['BrowRidge']=lambda Q:vec(ell(Q,(.013,-.047,1.0275),(.026,.02,.0105)),0,-.0032,-.0006,Q)
S['EyeSize']=lambda Q:(Q-eyec(Q))*(.17*eyew(Q))[:,None]
S['EyeSpacing']=lambda Q:vec(eyew(Q),.0026,0,0,Q)
S['EyeHeight']=lambda Q:vec(eyew(Q),0,0,.0028,Q)
S['EyeDepth']=lambda Q:vec(eyew(Q),0,.0022,0,Q)
def tilt(Q):
    d=Q-eyec(Q); a=np.radians(10)*eyew(Q); s=sg(Q); dx=d[:,0]*s
    return np.c_[(dx*np.cos(a)-d[:,2]*np.sin(a)-dx)*s,np.zeros(len(Q)),dx*np.sin(a)+d[:,2]*np.cos(a)-d[:,2]]
S['EyeTilt']=tilt
S['EyeOpen']=lambda Q,root=None:sum(blink(Q,s,-.24,-.5,1,root) for s in (1,-1))
S['NoseLength']=lambda Q:vec(mid(Q,(0,-.056,.984),(.019,.022,.019),.15),0,0,-.0036,Q)
S['NoseTip']=lambda Q:vec(mid(Q,(0,-.060,.988),(.013,.018,.015)),0,-.0042,0,Q)
S['NoseTipUp']=lambda Q:vec(mid(Q,(0,-.060,.987),(.013,.018,.014)),0,-.0006,.0030,Q)
S['NoseWidth']=lambda Q:vec(ell(Q,(.0100,-.049,.985),(.0125,.015,.0125)),.0030,0,0,Q)
S['NoseBridgeWidth']=lambda Q:vec(ell(Q,(.0065,-.050,1.003),(.010,.015,.019)),.0028,0,0,Q)
S['NoseBridge']=lambda Q:vec(mid(Q,(0,-.053,1.004),(.012,.016,.018)),0,-.0034,0,Q)
S['JawWidth']=lambda Q:vec(ell(Q,(.036,-.010,.965),(.026,.036,.022)),.0048,0,0,Q)
S['JawHeight']=lambda Q:vec(ell(Q,(.034,-.010,.960),(.026,.034,.020)),0,0,-.0045,Q)
S['ChinLength']=lambda Q:vec(mid(Q,(0,-.040,.945),(.030,.032,.0185),.1),0,0,-.0050,Q)
S['ChinWidth']=lambda Q:vec(ell(Q,(.013,-.040,.948),(.017,.024,.0145)),.0038,0,0,Q)
S['ChinForward']=lambda Q:vec(mid(Q,(0,-.045,.948),(.026,.030,.0155)),0,-.0044,0,Q)
S['MouthWidth']=lambda Q:vec(ell(Q,(.0155,-.043,.968),(.0145,.02,.0110)),.0038,0,0,Q)
# MouthHeight двигает рот вверх и вниз («Положение»), размер по высоте - MouthSize
S['MouthHeight']=lambda Q:vec(mid(Q,(0,-.046,.968),(.030,.024,.0135),.35),0,0,.0032,Q)
S['MouthForward']=lambda Q:vec(mid(Q,(0,-.050,.968),(.021,.02,.0125),.1),0,-.0030,0,Q)
# губы полнеют наружу: у линии смыкания (z=.968) вверх и вниз не едут, иначе пухлые губы раскрывали рот, а тонкие заходили друг на друга
def lip(Q,w,up):
    return np.c_[np.zeros(len(Q)),-(.0021 if up>0 else .0023)*w,.0020*up*w*ss(.0005,.0045,(Q[:,2]-.968)*up)]
S['UpperLip']=lambda Q:lip(Q,mid(Q,(0,-.050,.9715),(.0185,.013,.0062))*(1-lower(Q)),1)
S['LowerLip']=lambda Q:lip(Q,mid(Q,(0,-.048,.9642),(.0175,.013,.0068))*lower(Q),-1)
S['MouthCorners']=lambda Q:vec(ell(Q,(.0165,-.043,.9685),(.0090,.014,.0085)),0,0,.0032,Q)
# высота рта: губы растут от линии смыкания вверх и вниз вместе, сама линия стоит на месте, а кожа до носа и подбородка подстраивается
def mouth_size(Q):
    w=mid(Q,(0,-.047,.968),(.0265,.022,.0150),.3); f=mid(Q,(0,-.050,.968),(.0200,.016,.0100),.1)
    return np.c_[np.zeros(len(Q)),-.0008*f,(Q[:,2]-.968)*.36*w]
S['MouthSize']=mouth_size
# форма губ. Черты зависят от расстояния до середины рта: 0 - середина, 3,5 мм - вершины «галочки», 9,5 мм - бока, 14 мм - углы
def bell(Q,c,r): return (1-np.clip(np.abs(np.abs(Q[:,0]-X0)-c)/r,0,1)**2)**2
def front(Q): return 1-ss(-.041,-.034,Q[:,1])
def hill(v,c,lo,hi): return (1-np.clip(np.where(v<c,(c-v)/lo,(v-c)/hi),0,1)**2)**2
# «галочка»: середина верхнего края вниз, вершины вверх
def lip_bow(Q):
    w=hill(Q[:,2],.9750,.0058,.0070)*front(Q)*(1-lower(Q))
    return np.c_[np.zeros(len(Q)),-.0003*bell(Q,.0038,.0040)*w,(.0010*bell(Q,.0042,.0052)-.0010*bell(Q,0,.0038))*w]
S['LipBow']=lip_bow
# полнота к краям: бока губ толще, середина верхней чуть тоньше; -1 - губы бантиком. Линия смыкания стоит
def lip_sides(Q):
    low=lower(Q); d=Q[:,2]-.968; up=hill(Q[:,2],.9738,.0055,.0085)*ss(.0005,.0040,d)*(1-low); dn=hill(Q[:,2],.9632,.0055,.0085)*ss(.0005,.0040,-d)*low
    k=bell(Q,.0095,.0080)-.25*bell(Q,0,.0050)*(1-low)
    return np.c_[np.zeros(len(Q)),-.0011*k*(up+dn)*front(Q),k*(.0016*up-.0013*dn)*front(Q)]
S['LipSides']=lip_sides
# линия рта: обе губы вместе изгибаются волной - середина вниз, бока вверх, углы на месте
def lip_line(Q):
    w=hill(Q[:,2],.9683,.0065,.0065)*(1-ss(-.036,-.028,Q[:,1]))
    return np.c_[np.zeros(len(Q)),np.zeros(len(Q)),(.0009*bell(Q,.0075,.0062)-.0009*bell(Q,0,.0060))*w]
S['LipLine']=lip_line
CUSTOM=list(S)
# ---- мимика
S['BlinkL']=lambda Q,root=None,frac=1.:blink(Q,1,1,1,frac,root)
S['BlinkR']=lambda Q,root=None,frac=1.:blink(Q,-1,1,1,frac,root)
S['Squint']=lambda Q,root=None:sum(blink(Q,s,.12,3.2,1,root) for s in (1,-1))+vec(ell(Q,(.026,-.036,1.002),(.018,.02,.010)),0,-.0006,.0012,Q)
S['BrowUp']=lambda Q:vec(ell(Q,(.017,-.047,1.031),(.027,.022,.0155)),0,0,.0032,Q)
S['BrowFrown']=lambda Q:vec(ell(Q,(.009,-.049,1.029),(.014,.02,.012)),-.0016,-.0004,-.0020,Q)
S['Smile']=lambda Q:vec(ell(Q,(.0170,-.043,.9685),(.013,.018,.0115)),.0024,.0008,.0028,Q)+vec(ell(Q,(.028,-.034,.986),(.018,.02,.015)),.0010,-.0010,.0014,Q)
S['LipPress']=lambda Q:vec(mid(Q,(0,-.050,.968),(.019,.014,.0085)),0,.0012,0,Q)+np.c_[np.zeros(len(Q)),np.zeros(len(Q)),mid(Q,(0,-.050,.968),(.019,.014,.0095))*(2*lower(Q)-1)*.0006]
def jaw(Q):
    # поворот нижней челюсти вокруг оси у ушей
    piv=np.array([0,.004,.985]); a=np.radians(9); low=lower(Q) if len(Q)==len(P) else np.ones(len(Q))
    w=low*(1-ss(.000,.022,Q[:,1]))*(1-ss(.9715,.985,Q[:,2])*ss(.012,.03,np.abs(Q[:,0]-X0)))*ss(.925,.945,Q[:,2]+np.clip(-Q[:,1]-.02,0,.03)*.6)
    w=w*(1-ss(.974,.988,Q[:,2])); dy=Q[:,1]-piv[1]; dz=Q[:,2]-piv[2]; an=a*w
    return np.c_[np.zeros(len(Q)),dy*np.cos(an)-dz*np.sin(an)-dy,dy*np.sin(an)+dz*np.cos(an)-dz]
S['JawOpen']=jaw
S['Nostrils']=lambda Q:vec(ell(Q,(.0100,-.049,.984),(.009,.012,.008)),.0009,0,.0003,Q)
# задумчивый рот. MouthSide: рот едет вбок, угол с той стороны поднимается, с другой опускается; -1 - зеркально
def mouth_side(Q):
    w=mid(Q,(0,-.046,.968),(.034,.026,.019),.25); c=ell(Q,(.0170,-.043,.9685),(.013,.018,.0115))
    return np.c_[w*.0046,np.zeros(len(Q)),c*sg(Q)*.0016]
S['MouthSide']=mouth_side
# губы трубочкой: углы сходятся к середине, губы выходят вперёд и чуть полнеют
def pucker(Q):
    w=mid(Q,(0,-.046,.968),(.031,.026,.0175),.2); f=mid(Q,(0,-.050,.968),(.021,.020,.0130),.1)
    return np.c_[-(Q[:,0]-X0)*.36*w,-.0036*f,(Q[:,2]-.968)*.16*f]
S['Pucker']=pucker
# «хм»: подбородок подпирает нижнюю губу, обе губы идут вверх, углы опускаются
S['LipShrug']=lambda Q:vec(mid(Q,(0,-.049,.966),(.021,.02,.0125),.15),0,-.0010,.0022,Q)+vec(ell(Q,(.0170,-.043,.9675),(.0105,.016,.0095)),0,.0002,-.0026,Q)+vec(mid(Q,(0,-.046,.951),(.018,.02,.011)),0,-.0006,.0018,Q)
def strip(A,B):
    i=j=0;T=[]
    while i<len(A)-1 or j<len(B)-1:
        if j==len(B)-1 or (i<len(A)-1 and np.linalg.norm(P[A[i+1]]-P[B[j]])<np.linalg.norm(P[A[i]]-P[B[j+1]])): t=(A[i],A[i+1],B[j]);i+=1
        else: t=(A[i],B[j+1],B[j]);j+=1
        if len(set(t))==3: T.append(t)
    return T
FILL=[]
for s in (1,-1):
    for t in strip(side(LID_FILL_OUT,s),side(LID_FILL_IN,s)):
        a,b,c=(P[v] for v in t); n=np.cross(b-a,c-a); g=(a+b+c)/3
        # видимая сторона вниз и вперёд
        if n@np.array([0,-.5,-1])<0: t=t[::-1]
        FILL.append(t)
SKIN_T=[tuple(int(x) for x in t) for t in KF if not (set(t)&set(APEX.values()))]
def smooth_curve(pts,n):
    d=np.r_[0,np.cumsum(np.linalg.norm(np.diff(pts,axis=0),axis=1))]; d/=d[-1]
    t=np.linspace(0,1,n)
    out=np.c_[[np.interp(t,d,pts[:,k]) for k in range(3)]].T
    for _ in range(2): out[1:-1]=(out[:-2]+2*out[1:-1]+out[2:])/4
    return out,t
def lash(s,up,layer=0):
    """Полоска ресниц вдоль века. Верхних слоёв два: второй короче и ниже, просветы между пучками не доходят до века"""
    C=ECS[s]; base=P[side(LID_UP if up else LID_LO,s)]
    n=21; root,t=smooth_curve(base,n); V=[];R=[];UVs=[];T=[]
    out=(root-C); out/=np.linalg.norm(out,axis=1)[:,None]
    side_=np.zeros((n,3)); side_[:,0]=s*np.clip((t-.35)*1.1,-.35,.75)
    if up:
        # у переносицы коротко, длиннее всего у внешней трети
        L=(.0088 if layer==0 else .0070)*(.48+.52*ss(.05,.70,t))*(1-.22*ss(.88,1.,t)); lift=(-8,70) if layer==0 else (-20,42)
    else:
        L=np.full(n,.0054)*(.55+.45*ss(.10,.65,t))*(1-.3*ss(.92,1,t)); lift=(-14,-46)
    # изгиб: волосок выходит вперёд и плавно загибается (наклон в градусах у корня и у кончика)
    m_=7 if up else 4; an=np.radians(np.linspace(lift[0],lift[1],m_-1)); step=1/(m_-1)
    rows=list(zip(np.r_[0,np.cumsum(np.cos(an))*step],np.r_[0,np.cumsum(np.sin(an))*step]))
    fw=out*np.array([.6,1.,.15 if up else .5]); fw=fw+side_*.6; fw/=np.linalg.norm(fw,axis=1)[:,None]
    for r,(f_,z) in enumerate(rows):
        q=root+fw*(L*f_)[:,None]; q[:,2]+=z*L; q-=out*(.00025 if r==0 else 0)
        V.append(q);R.append(root);UVs.append(np.c_[t*.985+.015*layer,np.full(n,r/(m_-1))])
    for r in range(m_-1):
        for i in range(n-1):
            a=r*n+i;b=a+1;c=a+n;d=c+1
            T+= [(a,b,d),(a,d,c)] if s>0 else [(a,d,b),(a,c,d)]
    return np.vstack(V),np.vstack(R),np.vstack(UVs),T
def eyeball(seg=28,rings=12,cap=1.95):
    """Передняя часть шара, полюс смотрит в -Y; роговица чуть выпуклая"""
    V=[(0,-EYE_R*1.035,0)];T=[]
    for r in range(1,rings+1):
        a=cap*(r/rings)**1.05
        bulge=1+.035*(1-ss(.0,.62,a))
        for k in range(seg):
            f_=2*np.pi*k/seg
            V.append((np.sin(a)*np.cos(f_)*EYE_R*bulge,-np.cos(a)*EYE_R*bulge,np.sin(a)*np.sin(f_)*EYE_R*bulge))
    for k in range(seg): T.append((0,1+k,1+(k+1)%seg))
    for r in range(rings-1):
        for k in range(seg):
            a=1+r*seg+k;b=1+r*seg+(k+1)%seg;c=a+seg;d=b+seg
            T+=[(a,c,d),(a,d,b)]
    return np.array(V),T
LASH=[(s,up)+lash(s,up,layer) for s in (1,-1) for up,layer in ((True,0),(True,1),(False,0))]
EYE=eyeball()
def lash_delta(name,s,up,V,R):
    f_=S[name]
    import inspect
    if 'root' in inspect.signature(f_).parameters: return f_(V,root=R)
    return f_(R) if name!='EyeSize' and name!='EyeTilt' else f_(V)
def eye_xform(W):
    """сдвиг и масштаб глаз от настроек"""
    k=1+.17*W.get('EyeSize',0); off={}
    for s in (1,-1): off[s]=np.array([.0026*W.get('EyeSpacing',0)*s,.0022*W.get('EyeDepth',0),.0028*W.get('EyeHeight',0)])
    return k,off
