import numpy as np, struct, io
from PIL import Image
from gltf import G
g=G('/mnt/user-data/uploads/infected_creature_switch_axe.glb')
def img(idx, size):
    im=g.j['images'][idx]; bv=g.j['bufferViews'][im['bufferView']]; o=bv.get('byteOffset',0)
    return Image.open(io.BytesIO(g.bin[o:o+bv['byteLength']])).convert('RGB').resize((size,size),Image.LANCZOS)
CELL=1024
# atlas cells: (column,row) per material; textured materials get their diffuse with the glow mixed in
cells={1:(0,0),2:(1,0),4:(0,1),5:(1,1)}          # 2x2 textured cells, plus a strip underneath for the plain colours
SOLID={0:0,3:1}
STRIP=64
atlas=Image.new('RGB',(CELL*2,CELL*2+STRIP))
AW,AH=CELL*2,CELL*2+STRIP
for mi,(cx,cy) in cells.items():
    ext=g.j['materials'][mi]['extensions']['KHR_materials_pbrSpecularGlossiness']; m=g.j['materials'][mi]
    d=np.asarray(img(g.j['textures'][ext['diffuseTexture']['index']]['source'],CELL)).astype(float)/255
    d*=np.array(ext.get('diffuseFactor',[1,1,1,1])[:3])
    if 'emissiveTexture' in m:   # glow laid over the colour at full strength (screen blend), like the model's own viewer shows it
        e=np.asarray(img(g.j['textures'][m['emissiveTexture']['index']]['source'],CELL)).astype(float)/255
        d=1-(1-d)*(1-e)
    atlas.paste(Image.fromarray((d*255).astype(np.uint8)),(cx*CELL,(1-cy)*CELL))   # image rows run top-down
for mi,k in SOLID.items():
    f=g.j['materials'][mi]['extensions']['KHR_materials_pbrSpecularGlossiness'].get('diffuseFactor',[.8,.8,.8,1])
    col=tuple(int(255*min(1,c)) for c in (f[:3] if mi!=3 else [.78,.78,.8]))
    atlas.paste(Image.new('RGB',(STRIP,STRIP),col),(k*STRIP,CELL*2))
def to_atlas(uv,mi,has):
    if mi in SOLID:
        k=SOLID[mi]; return np.tile([(k*STRIP+STRIP/2)/AW,(STRIP/2)/AH],(len(uv),1))
    cx,cy=cells[mi]
    u=np.clip(uv[:,0],0,1); v=1-np.clip(uv[:,1],0,1)          # glTF v is top-down
    pad=2/CELL
    return np.stack([(cx*CELL+CELL*(pad+u*(1-2*pad)))/AW,(STRIP+cy*CELL+CELL*(pad+v*(1-2*pad)))/AH],1)
TREF=1.0                                    # sword form in the model's own animation
HEAD_NODES=[15,17,19,21,23,25]; BLADE=27; HANDLE=31
def geo(nodes,t):
    P=[];UVs=[];F=[];off=0
    for n in nodes:
        prims=g.j['meshes'][g.j['nodes'][n]['mesh']]['primitives']
        for (V,Fi,UV,mi),p in zip(g.mesh_at(n,t),prims):
            has='TEXCOORD_0' in p['attributes']
            P.append(V); UVs.append(to_atlas(UV,mi,has)); F.append(Fi+off); off+=len(V)
    return np.vstack(P),np.vstack(UVs),np.vstack(F)
groups={'Grip':geo([HANDLE],TREF),'Axe_Head':geo(HEAD_NODES,TREF),'Sword':geo([BLADE],TREF)}
# item frame: grip at the end of the handle, +Z along the haft towards the head, thickness on X
HV=groups['Grip'][0]; gend=HV[np.argmin(HV[:,0])]
grip=gend+0; grip[0]+=0.07
head=g.world(12,TREF)[:3,3]
d=head-grip; d[2]=0; d/=np.linalg.norm(d)
nrm=np.array([0,0,1.]); yax=np.cross(nrm,d)
Mrot=np.stack([nrm,yax,d])                    # rows: item x,y,z (one mirror: glTF -> Unity)
zc=HV[:,2].mean(); grip[2]=zc
def item_raw(V): return (V-grip)@Mrot.T
allV=np.vstack([item_raw(v) for v,_,_ in groups.values()]); L=allV[:,2].max()-allV[:,2].min()
S=2.1/L                                       # about 2.1 m long in sword form
print('model length',round(L,3),'scale',round(S,3))
def item(V): return item_raw(V)*S
def normals(V,F):
    vn=np.zeros_like(V); fn=np.cross(V[F[:,1]]-V[F[:,0]],V[F[:,2]]-V[F[:,0]])
    for k in range(3): np.add.at(vn,F[:,k],fn)
    return vn/(np.linalg.norm(vn,axis=1,keepdims=True)+1e-12)
out=bytearray(b'HBL2'); out+=struct.pack('<i',len(groups)); bounds={}
for name,(V,UV,F) in groups.items():
    P=item(V); Fw=F[:,[0,2,1]]; N=normals(P,Fw)
    bounds[name]=(P.min(0),P.max(0))
    nb=name.encode(); out+=struct.pack('<i',len(nb))+nb+struct.pack('<ii',len(P),Fw.size)
    out+=np.hstack([P,N,UV]).astype('<f4').tobytes()+Fw.reshape(-1).astype('<i4').tobytes()
b=io.BytesIO(); atlas.save(b,'PNG'); atlas.save('atlas.png'); out+=struct.pack('<i',len(b.getvalue()))+b.getvalue()
# the model's own animation, as moves of each part relative to sword form
C=np.eye(4); C[:3,:3]=Mrot*S; C[:3,3]=-(Mrot@grip)*S; Ci=np.linalg.inv(C)
def mat2q(R):
    t=np.trace(R)
    if t>0: s=np.sqrt(t+1)*2; return np.array([(R[2,1]-R[1,2])/s,(R[0,2]-R[2,0])/s,(R[1,0]-R[0,1])/s,.25*s])
    i=np.argmax(np.diag(R))
    if i==0: s=np.sqrt(1+R[0,0]-R[1,1]-R[2,2])*2; return np.array([.25*s,(R[0,1]+R[1,0])/s,(R[0,2]+R[2,0])/s,(R[2,1]-R[1,2])/s])
    if i==1: s=np.sqrt(1+R[1,1]-R[0,0]-R[2,2])*2; return np.array([(R[0,1]+R[1,0])/s,.25*s,(R[1,2]+R[2,1])/s,(R[0,2]-R[2,0])/s])
    s=np.sqrt(1+R[2,2]-R[0,0]-R[1,1])*2; return np.array([(R[0,2]+R[2,0])/s,(R[1,2]+R[2,1])/s,.25*s,(R[1,0]-R[0,1])/s])
NODE={'Sword':26,'Axe_Head':12}
REF={k:g.world(v,TREF) for k,v in NODE.items()}
def handle_at(t): return g.mesh_at(HANDLE,t)[0][0]
H0=handle_at(TREF)
gripsel=np.linalg.norm(H0-gend,axis=1)<0.18          # the part of the handle the hands hold
def kabsch(A,B):        # rigid move that best takes A onto B
    ca,cb=A.mean(0),B.mean(0); U,_,Vt=np.linalg.svd((A-ca).T@(B-cb)); D=np.eye(3); D[2,2]=np.sign(np.linalg.det(Vt.T@U.T))
    R=Vt.T@D@U.T; M=np.eye(4); M[:3,:3]=R; M[:3,3]=cb-R@ca; return M
def anchor(t): return np.linalg.inv(kabsch(H0[gripsel],handle_at(t)[gripsel]))   # undoes the grip end's own drift
def delta(part,t):
    D=anchor(t)@g.world(NODE[part],t)@np.linalg.inv(REF[part]); Di=C@D@Ci; R=Di[:3,:3]
    U,_,Vt=np.linalg.svd(R); R=U@Vt
    return Di[:3,3],mat2q(R)
def handle_frame(t):
    V=handle_at(t); A=anchor(t); V=(np.c_[V,np.ones(len(V))]@A.T)[:,:3]; return item(V)
FR=60
clips={'close':[(1.3,2.2)], 'open':[(2.8,3.5),(0.0,0.7)]}   # to axe form / back to sword form
out+=struct.pack('<i',len(clips))
for cn,spans in clips.items():
    total=sum(b-a for a,b in spans); nf=int(total*FR)+1
    times=[]
    for k in range(nf):
        x=total*k/(nf-1)
        for a,b in spans:
            if x<=b-a+1e-9: times.append(a+x); break
            x-=b-a
    out+=struct.pack('<i',len(cn))+cn.encode()+struct.pack('<fii',total,nf,len(NODE))
    for pn in NODE:
        out+=struct.pack('<i',len(pn))+pn.encode()
        for t in times: tr,q=delta(pn,t); out+=struct.pack('<7f',*tr,*q)
SF=20                                     # handle shapes per second
out+=struct.pack('<i',len(clips))
for cn,spans in clips.items():
    total=sum(b-a for a,b in spans); nf=max(2,int(total*SF)+1)
    times=[]
    for k in range(nf):
        x=total*k/(nf-1)
        for a,b in spans:
            if x<=b-a+1e-9: times.append(a+x); break
            x-=b-a
    nb=b'Grip'; out+=struct.pack('<i',len(cn))+cn.encode()+struct.pack('<i',1)+struct.pack('<i',len(nb))+nb+struct.pack('<ii',nf,len(H0))
    for t in times: out+=handle_frame(t).astype('<f4').tobytes()
open('/home/claude/TownshipHunts/twinedge.bin','wb').write(out)
print('bytes',len(out))
for k,(lo,hi) in bounds.items(): print(k,'centre',((lo+hi)/2).round(3),'size',(hi-lo).round(3))
tr,q=delta('Sword',2.5); print('axe-form blade move',tr.round(3),q.round(3))
hp=item(head[None])[0]; print('head in item space',hp.round(3))
