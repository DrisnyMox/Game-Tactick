"""Раскадровка форм лица: preview.py -- <имя> <форма,форма> [размер] [face|close|eye|mouth]. Base - без форм.
Картинка Temp/Face/<имя>.png: форма на -1 и +1 (мимика - на 0,5 и 1), спереди и сбоку."""
import sys,math
exec(open('Tools/Blender/face/face_mesh.py',encoding='utf-8').read())
args=sys.argv[sys.argv.index('--')+1:]; out=args[0]; names=args[1].split(','); 
D=WORK
sc=bpy.context.scene; o.hide_render=True
def mat(n,col,rough=.6):
    a=bpy.data.materials.new(n);a.use_nodes=True;b=[x for x in a.node_tree.nodes if x.type=='BSDF_PRINCIPLED'][0];b.inputs['Base Color'].default_value=col;b.inputs['Roughness'].default_value=rough;a.diffuse_color=col;return a,b
ms,bs=mat('skin',(1,1,1,1)); ti=ms.node_tree.nodes.new('ShaderNodeTexImage'); ti.image=bpy.data.images.load(SKIN+'.png'); ms.node_tree.links.new(ti.outputs[0],bs.inputs['Base Color'])
ml,_=mat('lash',(.02,.015,.01,1)); mw,_=mat('white',(.85,.83,.8,1),.1); mi,_=mat('iris',(.12,.25,.4,1),.1); mp,_=mat('pupil',(.0,.0,.0,1),.1)
def mk(name,V,F,mats,mi_=None,uvs=None):
    me=bpy.data.meshes.new(name); me.from_pydata([tuple(map(float,v)) for v in V],[],F)
    if uvs is not None:
        l=me.uv_layers.new(); l.data.foreach_set('uv',np.array(uvs,dtype=np.float32).ravel())
    for a in mats: me.materials.append(a)
    if mi_ is not None: me.polygons.foreach_set('material_index',mi_)
    me.polygons.foreach_set('use_smooth',[True]*len(F)); me.update()
    ob=bpy.data.objects.new(name,me); sc.collection.objects.link(ob); return ob
kidx=[i for i in range(len(FV)) if keep[i] and not (set(FV[i])&set(APEX.values()))]
rimuv={}
for i in kidx:
    for a,q in zip(FV[i],fu[i]):
        if q[0]>.76 and q[1]<.33: rimuv[int(a)]=q
def nuv(v):
    if v in rimuv: return rimuv[v]
    return rimuv[min(rimuv,key=lambda i:np.linalg.norm(P[i]-P[v]))]
import pickle
uvd=pickle.load(open(WORK+'uv.pkl','rb')); FN={**uvd['isl'],**uvd['off']}
mf,bf=mat('face',(1,1,1,1),.55); tf=mf.node_tree.nodes.new('ShaderNodeTexImage'); tf.image=bpy.data.images.load(OUT+'Face.png'); mf.node_tree.links.new(tf.outputs[0],bf.inputs['Base Color'])
skin=mk('skin',P,[tuple(map(int,FV[i])) for i in kidx]+[tuple(map(int,t)) for t,_ in uvd['fill']],[ms,mf],[1 if i in FN else 0 for i in kidx]+[1]*len(uvd['fill']),[q for i in kidx for q in (FN[i] if i in FN else fu[i])]+[q for _,u in uvd['fill'] for q in u])
lo_=[mk('l',V,T,[ml]) for s,up,V,R,U,T in LASH]
EV,ET=EYE
def irisidx():
    r=[]
    for t in ET:
        c=EV[list(t)].mean(0); d=np.hypot(c[0],c[2]); r.append(2 if d<.0017 else 1 if d<.0043 else 0)
    return r
eo={s:mk('e',EV,ET,[mw,mi,mp],irisidx()) for s in (1,-1)}
def pose(W):
    Q=P.copy()
    for n,w in W.items(): Q+=w*S[n](P)
    skin.data.vertices.foreach_set('co',Q.astype(np.float32).ravel()); skin.data.update()
    for ob,(s,up,V,R,U,T) in zip(lo_,LASH):
        q=V.copy()
        for n,w in W.items(): q+=w*lash_delta(n,s,up,V,R)
        ob.data.vertices.foreach_set('co',q.astype(np.float32).ravel()); ob.data.update()
    k,off=eye_xform(W)
    for s in (1,-1): eo[s].location=ECS[s]+off[s]; eo[s].scale=(k,)*3
w=bpy.data.worlds.new('w'); sc.world=w; w.use_nodes=True; w.node_tree.nodes['Background'].inputs[0].default_value=(.75,.8,.95,1); w.node_tree.nodes['Background'].inputs[1].default_value=.6
l=bpy.data.objects.new('L',bpy.data.lights.new('L','SUN')); l.data.energy=3; l.rotation_euler=(math.radians(55),0,math.radians(-35)); sc.collection.objects.link(l)
cam=bpy.data.objects.new('C',bpy.data.cameras.new('C')); sc.collection.objects.link(cam); sc.camera=cam; cam.data.lens=85; cam.data.clip_start=.01
sc.render.engine='BLENDER_WORKBENCH'; sc.display.shading.color_type='TEXTURE'; sc.display.shading.light='STUDIO'; sc.display.render_aa='5'
sc.view_settings.view_transform='Standard'
N=int(args[2]) if len(args)>2 else 300
view=args[3] if len(args)>3 else 'face'
sc.render.resolution_x=sc.render.resolution_y=N
def shot(yaw,pit=0,t=(0,0,1.0),d=.42):
    a=math.radians(yaw);e=math.radians(pit);t=Vector(t)
    cam.location=t+Vector((math.sin(a)*math.cos(e)*d,-math.cos(a)*math.cos(e)*d,math.sin(e)*d)); cam.rotation_euler=(t-cam.location).to_track_quat('-Z','Y').to_euler()
    sc.render.filepath=D+out+'_tmp.png'; bpy.ops.render.render(write_still=True)
    im=bpy.data.images.load(D+out+'_tmp.png'); a=np.empty(N*N*4,np.float32); im.pixels.foreach_get(a); a=a.reshape(N,N,4); bpy.data.images.remove(im); return a
rows=[]
for n in names:
    if n=='Base': Ws=[({},{})]
    parts=[]
    lst=[{}, {}] if n=='Base' else [{n:-1},{n:1}] if n in CUSTOM else [{n:.5},{n:1}]
    if n=='BlinkBoth': lst=[{'BlinkL':.0,'BlinkR':1},{'BlinkL':1,'BlinkR':1}]
    for W in lst:
        pose(W)
        if view=='close': parts+=[shot(0,0,(0,-.03,.985),.3),shot(35,0,(0,-.03,.985),.3)]
        elif view=='mouth': parts+=[shot(0,0,(0,-.04,.972),.13),shot(25,-25,(0,-.04,.975),.13)]
        elif view=='eye': parts+=[shot(0,0,(.021,-.03,1.013),.12),shot(50,0,(.021,-.03,1.013),.12)]
        else: parts+=[shot(0),shot(50)]
    rows.append(np.hstack(parts))
R=np.vstack(rows[::-1]); im=bpy.data.images.new('s',R.shape[1],R.shape[0]); im.pixels.foreach_set(R.ravel()); im.filepath_raw=D+out+'.png'; im.file_format='PNG'; im.save(); print('OK',names)
