"""Мелкие картинки лица: атлас бровей 2 x 4, глаз (альфа - радужка под покраску) и ресницы."""
import os
OUT=os.getcwd().replace('\\','/')+'/Assets/Characters/Survivor/Face/'
import bpy, numpy as np
def save(n,a):
    im=bpy.data.images.new(n,a.shape[1],a.shape[0],alpha=True); im.alpha_mode='CHANNEL_PACKED'; im.pixels.foreach_set(np.clip(a,0,1).astype(np.float32).ravel()); im.filepath_raw=OUT+n+'.png'; im.file_format='PNG'; im.save()
def ss(a,b,x):
    t=np.clip((x-a)/(b-a),0,1); return t*t*(3-2*t)
def stroke(cv,p,w0,al):
    """волос: ломаная p, толщина спадает к концу"""
    n=len(p)
    for i in range(n-1):
        a,b=p[i],p[i+1]; w=w0*(1-.75*(i+.5)/n); lo=np.floor(np.minimum(a,b)-w-1.5).astype(int); hi=np.ceil(np.maximum(a,b)+w+1.5).astype(int)
        x0,y0=max(lo[0],0),max(lo[1],0); x1,y1=min(hi[0],cv.shape[1]-1),min(hi[1],cv.shape[0]-1)
        if x1<x0 or y1<y0: continue
        X,Y=np.meshgrid(np.arange(x0,x1+1)+.5,np.arange(y0,y1+1)+.5); ab=b-a; t=np.clip(((X-a[0])*ab[0]+(Y-a[1])*ab[1])/max(ab@ab,1e-9),0,1)
        d=np.hypot(X-a[0]-t*ab[0],Y-a[1]-t*ab[1]); c=np.clip(w-d+.5,0,1)*al; s=cv[y0:y1+1,x0:x1+1]; s[:]=np.maximum(s,c)+.35*np.minimum(s,c)*(1-np.maximum(s,c))
# ---- брови. x: 0 — у переносицы, 1 — хвост; y вверх
W,H=512,256
# (толщина у начала, в середине, у хвоста; подъём дуги; место излома; спуск хвоста; густота)
BR=[(.17,.20,.05,.20,.62,-.02,1.0),(.16,.17,.07,.05,.60,.02,1.0),(.14,.17,.04,.34,.60,-.06,1.0),(.09,.10,.03,.22,.60,-.03,.9),(.24,.27,.09,.16,.58,.00,1.15),(.15,.19,.05,.28,.70,-.02,1.0),(.17,.19,.10,.12,.45,.08,.8),(.23,.21,.08,.10,.66,-.05,.62)]
atlas=np.zeros((4*H,2*W),np.float32)
for k,(t0,t1,t2,arc,brk,tail,den) in enumerate(BR):
    r=np.random.default_rng(100+k); cv=np.zeros((H,W),np.float32)
    def cen(u): 
        up=arc*ss(0,brk,u); dn=(arc-tail)*ss(brk,1.02,u); return .36+up-dn
    def th(u): return np.interp(u,[0,.18,brk,1],[t0*.72,t0,t1,t2*.4])
    n=int(820*den)
    for _ in range(n):
        u=r.uniform(.0,1)**.94; v=r.uniform(-1,1); c=cen(u); h=th(u)*.5
        edge=1-ss(.0,.10,u)
        if r.uniform()<edge*.55: continue
        slope=(cen(min(u+.03,1))-cen(max(u-.03,0)))/.06*(H/ W)*1.0
        base_ang=np.arctan2((cen(min(u+.02,1))-cen(max(u-.02,0)))*H,.04*W*.86)
        # у начала волоски растут вверх, дальше ложатся вдоль брови; верхние смотрят вниз, нижние вверх
        ang=base_ang+np.radians(72)*(1-ss(0,.26,u))+np.radians(26)*(-v)*ss(.1,.4,u)+r.normal(0,.13)
        L=r.uniform(26,46)*(1-.35*u)*(.75+.25*min(1,h/.09)); p=[np.array([(.055+.89*u)*W-6,(c+v*h*.86)*H])]
        bend=-np.radians(16)*(1-ss(.1,.35,u))
        for i in range(5): a=ang+bend*i/4*1.6; p.append(p[-1]+np.array([np.cos(a),np.sin(a)])*L/5)
        stroke(cv,np.array(p),r.uniform(1.0,1.75),r.uniform(.55,.95))
    # мягкая тень кожи под волосками
    U=(np.arange(W)/W-.045)/.89; yy=np.arange(H)[:,None]/H; cu=cen(np.clip(U,0,1)); hu=th(np.clip(U,0,1))*.5
    sh=np.exp(-np.maximum(np.abs(yy-cu)/np.maximum(hu,.01)-.35,0)**2*3.2)*ss(-.03,.12,U)*ss(1.04,.93,U)*.42*min(den,1)
    cv=np.maximum(cv,sh)+.3*np.minimum(cv,sh)
    m=8; f=np.minimum(np.minimum(np.arange(W),W-1-np.arange(W))[None]/m,np.minimum(np.arange(H),H-1-np.arange(H))[:,None]/m); cv*=np.clip(f-.5,0,1)
    row,col=3-k//2,k%2; atlas[row*H:(row+1)*H,col*W:(col+1)*W]=np.clip(cv,0,1)
save('Brows',np.stack([atlas*0+1]*3+[atlas],2))
# ---- глаз: проекция спереди, круг радиуса 1 — глазное яблоко
N=1024; c=(np.arange(N)+.5)/N*2-1; X,Y=np.meshgrid(c,c); R=np.hypot(X,Y); A=np.arctan2(Y,X); r=np.random.default_rng(5)
def ang_noise(n,seed,amp):
    q=np.random.default_rng(seed).standard_normal(n); a=(A/(2*np.pi)%1)*n; i=a.astype(int)%n; f=a%1; f=f*f*(3-2*f); return (q[i]*(1-f)+q[(i+1)%n]*f)*amp
IR=.43; q=R/IR; PU=.40
wob=ang_noise(40,1,.018); 
fib=ang_noise(150,2,1)*.5+ang_noise(320,3,1)*.35+ang_noise(70,4,1)*.35
g=.60+.17*fib*ss(.36,.55,q)*(1-.35*ss(.75,1,q)); g+=.20*np.exp(-((q-.56-wob*2)/.075)**2)*(1+.5*ang_noise(60,8,1)); g-=.12*np.exp(-((q-.72+wob)/.06)**2)
g*=1-.62*ss(.80,1.0,q)**1.3
# кольцо потемнения у зрачка и сам зрачок
g*=ss(PU-.02,PU+.09,q+wob*.5)*.55+.45; pup=ss(PU+.025,PU-.02,q+wob*.35); g=g*(1-pup)+.012*pup
iris=ss(1.035,.955,q)
sc=np.ones((N,N,3))*np.array([.90,.885,.87]); sc=sc*(1-(.13*ss(.55,1.0,R))[...,None]*np.array([.35,.7,.72]))
v=np.zeros((N,N),np.float32)
for _ in range(46):
    a=r.uniform(0,2*np.pi) if r.uniform()<.3 else r.choice([0,np.pi])+r.normal(0,.45); rr=1.0; p=[np.array([np.cos(a),np.sin(a)])*rr]
    for i in range(14):
        rr-=r.uniform(.012,.034); a+=r.normal(0,.035); p.append(np.array([np.cos(a),np.sin(a)])*rr)
        if rr<.56: break
    stroke(v,(np.array(p)*.5+.5)*N,r.uniform(.7,1.2),r.uniform(.05,.17))
sc=sc*(1-v[...,None]*np.array([.10,.55,.55])); sc*=(1-.35*np.exp(-((q-1.02)/.06)**2))[...,None]
col=sc*(1-iris[...,None])+g[...,None]*iris[...,None]
save('Eye',np.dstack([col,iris*(1-pup*.0)]))
# ---- ресницы: нижняя половина картинки — нижние, верхняя — верхние; u вдоль века, v от корня
# волоски собраны в пучки по 3-5: кончики пучка сходятся. Ровный частокол издали сливается в серую кромку, а пучки читаются
W2,H2=1024,256; lash=np.zeros((2*H2,W2),np.float32)
for up in (0,1):
    cv=np.zeros((H2,W2),np.float32); u=0.
    while u<1:
        k=r.integers(3,6) if up else r.integers(3,5); gap=.0105 if up else .0125; mid_=u+k*gap*.5
        lean=(mid_-.42)*(90 if up else 40)+r.normal(0,9); top=H2*r.uniform(.84,.98) if up else H2*r.uniform(.74,.96)
        for i in range(k):
            x0=(u+(i+r.uniform(.2,.8))*gap)*W2; x1=x0+lean+(mid_*W2-x0)*r.uniform(.55,.9); L=top*r.uniform(.80,1.); w=r.uniform(4.2,5.6) if up else r.uniform(4.4,5.6)
            stroke(cv,np.array([[x0+(x1-x0)*q_**1.5,q_*L+1] for q_ in np.linspace(0,1,9)]),w,1.)
        u+=k*gap+(r.uniform(.001,.005) if up else r.uniform(.004,.011))
    # тёмный корень: сплошная линия у самого века
    y=np.arange(H2)[:,None]/H2; cv=np.maximum(cv,(1. if up else .85)*ss(.13 if up else .12,.03,y)); x=np.arange(W2)[None]/W2; cv=cv*ss(0,.02,x)*ss(1,.98,x)
    lash[up*H2:(up+1)*H2]=np.clip(cv,0,1)
save('Lashes',np.stack([lash*0+1]*3+[lash],2))
print('SMALL ok')
