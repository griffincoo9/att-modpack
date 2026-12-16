import json,struct,numpy as np
CT={5120:np.int8,5121:np.uint8,5122:np.int16,5123:np.uint16,5125:np.uint32,5126:np.float32}
NC={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}
class G:
    def __init__(s,path):
        b=open(path,'rb').read(); cl,_=struct.unpack('<II',b[12:20]); s.j=json.loads(b[20:20+cl]); o=20+cl
        bl,_=struct.unpack('<II',b[o:o+8]); s.bin=b[o+8:o+8+bl]
        s.parent={c:i for i,n in enumerate(s.j['nodes']) for c in n.get('children',[])}
        s.anim=s.j['animations'][0] if s.j.get('animations') else None
        s.ch={}
        if s.anim:
            for c in s.anim['channels']:
                sm=s.anim['samplers'][c['sampler']]; s.ch[(c['target']['node'],c['target']['path'])]=(s.acc(sm['input'])[:,0],s.acc(sm['output']),sm.get('interpolation','LINEAR'))
    def acc(s,i):
        a=s.j['accessors'][i]; bv=s.j['bufferViews'][a['bufferView']]; n=NC[a['type']]; dt=np.dtype(CT[a['componentType']])
        o=bv.get('byteOffset',0)+a.get('byteOffset',0); st=bv.get('byteStride',dt.itemsize*n)
        raw=np.frombuffer(s.bin,np.uint8,count=st*(a['count']-1)+dt.itemsize*n,offset=o)
        out=np.lib.stride_tricks.as_strided(raw[:dt.itemsize*n].view(dt) if False else np.frombuffer(s.bin,dt,count=1,offset=o),shape=(1,),strides=(1,)) if False else None
        rows=[np.frombuffer(s.bin,dt,count=n,offset=o+k*st) for k in range(a['count'])] if st!=dt.itemsize*n else None
        arr=np.vstack(rows) if rows is not None else np.frombuffer(s.bin,dt,count=a['count']*n,offset=o).reshape(a['count'],n)
        arr=arr.astype(np.float64)
        if a.get('normalized'):
            if dt==np.uint8: arr/=255
            elif dt==np.uint16: arr/=65535
            elif dt==np.int8: arr=np.maximum(arr/127,-1)
            elif dt==np.int16: arr=np.maximum(arr/32767,-1)
        return arr
    def samp(s,node,path,t,default):
        k=(node,path)
        if k not in s.ch: return np.array(default,float)
        T,V,interp=s.ch[k]
        if path=='weights':
            nw=len(V)//len(T); V=V.reshape(len(T),nw)
        if interp=='CUBICSPLINE': V=V.reshape(len(T),3,-1)[:,1]
        if t<=T[0]: v=V[0]
        elif t>=T[-1]: v=V[-1]
        else:
            i=np.searchsorted(T,t)-1; f=(t-T[i])/(T[i+1]-T[i])
            if interp=='STEP': v=V[i]
            elif path=='rotation':
                a,b=V[i],V[i+1]; d=np.dot(a,b)
                if d<0: b=-b; d=-d
                if d>.9995: v=a+(b-a)*f; v/=np.linalg.norm(v)
                else: th=np.arccos(d); v=(np.sin((1-f)*th)*a+np.sin(f*th)*b)/np.sin(th)
            else: v=V[i]+(V[i+1]-V[i])*f
        return np.array(v).reshape(-1)
    @staticmethod
    def q2m(q):
        x,y,z,w=q; return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
    def local(s,i,t):
        n=s.j['nodes'][i]
        if 'matrix' in n: return np.array(n['matrix']).reshape(4,4).T
        tr=s.samp(i,'translation',t,n.get('translation',[0,0,0])); r=s.samp(i,'rotation',t,n.get('rotation',[0,0,0,1])); sc=s.samp(i,'scale',t,n.get('scale',[1,1,1]))
        M=np.eye(4); M[:3,:3]=s.q2m(r)*sc; M[:3,3]=tr; return M
    def world(s,i,t):
        M=s.local(i,t)
        while i in s.parent: i=s.parent[i]; M=s.local(i,t)@M
        return M
    def mesh_at(s,node,t):
        """world-space vertices of every primitive on a node, with skinning and morph targets applied"""
        n=s.j['nodes'][node]; m=s.j['meshes'][n['mesh']]; out=[]
        wts=s.samp(node,'weights',t,n.get('weights',m.get('weights',[])))
        for pi,p in enumerate(m['primitives']):
            P=s.acc(p['attributes']['POSITION']).copy()
            for ti,tg in enumerate(p.get('targets',[])):
                if ti<len(wts) and wts[ti]!=0 and 'POSITION' in tg: P+=wts[ti]*s.acc(tg['POSITION'])
            F=s.acc(p['indices']).astype(int).reshape(-1,3) if 'indices' in p else np.arange(len(P)).reshape(-1,3)
            UV=s.acc(p['attributes']['TEXCOORD_0']) if 'TEXCOORD_0' in p['attributes'] else np.zeros((len(P),2))
            if 'skin' in n:
                sk=s.j['skins'][n['skin']]; ibm=s.acc(sk['inverseBindMatrices']).reshape(-1,4,4).transpose(0,2,1)
                J=s.acc(p['attributes']['JOINTS_0']).astype(int); W=s.acc(p['attributes']['WEIGHTS_0']).copy()
                z=W.sum(1)<1e-6; W[z,0]=1.0; W/=W.sum(1,keepdims=True)   # unweighted points follow the first bone listed for them
                mats=np.array([s.world(jn,t)@ibm[k] for k,jn in enumerate(sk['joints'])])
                Ph=np.c_[P,np.ones(len(P))]; acc=np.zeros_like(Ph)
                for c in range(4): acc+=W[:,c:c+1]*np.einsum('nij,nj->ni',mats[J[:,c]],Ph)
                V=acc[:,:3]
            else:
                V=(np.c_[P,np.ones(len(P))]@s.world(node,t).T)[:,:3]
            out.append((V,F,UV,p.get('material')))
        return out
