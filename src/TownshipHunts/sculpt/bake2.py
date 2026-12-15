import numpy as np, struct, io, trimesh, sys
from PIL import Image
s=trimesh.load('/mnt/user-data/uploads/double-edged_switchaxe.glb')
S=0.6; ZG=-0.3                 # metres per unit; the main grip is at model z=-0.3
HZ=1.6; HY=0.05                # hinge at the top of the axe frame
UP=['Object_4','Object_18','Object_20','Object_28','Object_30','Object_38']
groups={'Sword':[], 'Axe_Head':[], 'Vial':[], 'Head':[], 'Grip':[], 'Shaft':[], 'Shaft2':[]}
GRIP=['Object_16','Object_14','Object_22']
E=1.0   # how far the head rides out along the shaft in axe form (model units)
D=1.25  # how far the blade slides down into the frame in axe form
for name,g in s.geometry.items():
    node=s.graph.geometry_nodes[name][0]; T,_=s.graph.get(node)
    v=trimesh.transform_points(g.vertices,T); n=g.vertex_normals@T[:3,:3].T; uv=np.asarray(g.visual.uv,np.float32); f=np.asarray(g.faces)
    if node in UP: groups['Sword'].append((v,n,uv,f))
    elif node=='Object_32': groups['Axe_Head'].append((v,n,uv,f))
    elif node=='Object_26': groups['Vial'].append((v,n,uv,f))
    elif node=='Object_6':          # the long spine: the part above the hinge folds with the blade
        c=v[f].mean(1)[:,2]; groups['Sword'].append((v,n,uv,f[c>HZ])); groups['Head'].append((v,n,uv,f[c<=HZ]))
    elif node in GRIP:
        groups['Grip'].append((v,n,uv,f))
        if node=='Object_16':       # a copy of the handle becomes the extra shaft that slides out in axe form
            for k,gname in ((0.5,'Shaft'),(1.0,'Shaft2')):
                vv=v.copy(); vv[:,0]*=0.94-0.03*k; vv[:,1]=(vv[:,1]-0.233)*(0.94-0.03*k)+0.233; vv[:,2]+=k*E
                groups[gname].append((vv,n,uv,f))
    else: groups['Head'].append((v,n,uv,f))
def item(v): return np.stack([v[:,0], -v[:,1], v[:,2]-ZG],1)*S      # glTF -> Unity (one mirror), edge faces +Y
def itemn(n): return np.stack([n[:,0], -n[:,1], n[:,2]],1)
out=bytearray(b'HBL2'); out+=struct.pack('<i',len(groups)); bounds={}
for gname,lst in groups.items():
    P=[];N=[];U=[];F=[];off=0
    for v,n,uv,f in lst:
        if len(f)==0: continue
        used=np.unique(f); remap=-np.ones(len(v),int); remap[used]=np.arange(len(used))
        P.append(item(v[used])); N.append(itemn(n[used])); U.append(uv[used]); F.append(remap[f]+off); off+=len(used)
    P=np.vstack(P);N=np.vstack(N);U=np.vstack(U);F=np.vstack(F)[:,[0,2,1]].reshape(-1)
    bounds[gname]=(P.min(0),P.max(0))
    nb=gname.encode(); out+=struct.pack('<i',len(nb))+nb+struct.pack('<ii',len(P),len(F))
    out+=np.hstack([P,N,U]).astype('<f4').tobytes()+F.astype('<i4').tobytes()
mat=list(s.geometry.values())[0].visual.material
img=mat.baseColorTexture.convert('RGB').resize((1024,1024),Image.LANCZOS); img.save('base_1024.png')
b=io.BytesIO(); img.save(b,'PNG'); out+=struct.pack('<i',len(b.getvalue()))+b.getvalue()
# authored fold: blade turns 180 degrees about the hinge (item X axis) and slides up the haft as it goes
H=np.array([0,-HY,HZ-ZG])*S; SLIDE=0.6*S; LEN=1.4; FR=60
ID=np.array([0,0,0,1.])
def ease(x): x=min(max(x,0),1); return x*x*(3-2*x)
def pose(part,k):  # k=0 sword form (as modelled), k=1 axe form: long shaft, short broad head
    ext=ease(k)*E*S                 # the shaft slides out (or in)
    sink=ease(k)*D*S                # the blade slides into (or out of) the frame
    if part=='Shaft': return np.array([0,0,(ext/(E*S)-1)*0.5*E*S]),ID
    if part=='Shaft2': return np.array([0,0,(ext/(E*S)-1)*1.0*E*S]),ID
    if part in ('Head','Axe_Head','Vial'): return np.array([0,0,ext]),ID
    if part=='Sword': return np.array([0,0,ext-sink]),ID
    return np.zeros(3),ID
MOVING=['Sword','Axe_Head','Vial','Head','Shaft','Shaft2']
clips={'open':lambda p,u: pose(p,1-u), 'close':lambda p,u: pose(p,u)}
out+=struct.pack('<i',len(clips))
for cn,fn in clips.items():
    nf=int(LEN*FR)+1; out+=struct.pack('<i',len(cn))+cn.encode()+struct.pack('<fii',LEN,nf,len(MOVING))
    for pn in MOVING:
        out+=struct.pack('<i',len(pn))+pn.encode()
        for i in range(nf):
            t,q=fn(pn,i/(nf-1)); out+=struct.pack('<7f',*t,*q)
open('/home/claude/TownshipHunts/twinedge.bin','wb').write(out)
print('bytes',len(out))
for k,(lo,hi) in bounds.items(): print(k,lo.round(3),hi.round(3),'centre',((lo+hi)/2).round(3),'size',(hi-lo).round(3))
print('hinge',H.round(3))
