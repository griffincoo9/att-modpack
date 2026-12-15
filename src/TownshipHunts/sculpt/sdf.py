"""Small signed-distance sculpting kit: shapes, smooth blends, noise, meshing, unwrapping and texture baking."""
import numpy as np
from skimage.measure import marching_cubes
import fast_simplification, xatlas

# ---------- shapes (P: (N,3) points) ----------
def sph(P, c, r): return np.linalg.norm(P - np.asarray(c, float), axis=1) - r

def ell(P, c, r):
    r = np.asarray(r, float); q = (P - np.asarray(c, float)) / r
    k0 = np.linalg.norm(q, axis=1); k1 = np.linalg.norm(q / r, axis=1)
    return k0 * (k0 - 1.0) / np.maximum(k1, 1e-6)

def cone(P, a, b, ra, rb):
    """rounded tapered capsule from a (radius ra) to b (radius rb)"""
    a = np.asarray(a, float); b = np.asarray(b, float); ba = b - a
    t = np.clip(((P - a) @ ba) / max(ba @ ba, 1e-9), 0, 1)
    return np.linalg.norm(P - (a + t[:, None] * ba), axis=1) - (ra + (rb - ra) * t)

def curve(P, pts, radii, k=0.03):
    """a bent limb through several points with a radius at each"""
    d = None
    for i in range(len(pts) - 1):
        s = cone(P, pts[i], pts[i + 1], radii[i], radii[i + 1])
        d = s if d is None else smin(d, s, k)
    return d

def box(P, c, h, r=0.0):
    q = np.abs(P - np.asarray(c, float)) - (np.asarray(h, float) - r)
    return np.linalg.norm(np.maximum(q, 0), axis=1) + np.minimum(q.max(1), 0) - r

def hexprism(P, a, b, r):
    """a pointed crystal from a towards b"""
    a = np.asarray(a, float); b = np.asarray(b, float); ax = b - a; L = np.linalg.norm(ax); ax /= L
    ref = np.array([1, 0, 0]) if abs(ax[1]) > .9 else np.array([0, 1, 0])
    u = np.cross(ax, ref); u /= np.linalg.norm(u); w = np.cross(ax, u)
    d = P - a; h = d @ ax; x = d @ u; y = d @ w
    ang = np.arctan2(y, x); rr = np.hypot(x, y)
    hexr = r * np.cos(np.pi / 6) / np.cos((ang % (np.pi / 3)) - np.pi / 6)
    taper = np.clip((h - L * 0.72) / (L * 0.28), 0, 1)
    side = rr - hexr * (1 - taper)
    return np.maximum(np.maximum(side, -h), h - L)

def smin(a, b, k):
    h = np.clip(0.5 + 0.5 * (b - a) / k, 0, 1)
    return b + (a - b) * h - k * h * (1 - h)

def smax(a, b, k): return -smin(-a, -b, k)

# ---------- noise ----------
_rng = np.random.default_rng(7)
_lat = _rng.random((64, 64, 64)).astype(np.float32)

def vnoise(P, f):
    q = P * f; i = np.floor(q).astype(int); t = q - i; t = t * t * (3 - 2 * t)
    def g(dx, dy, dz): return _lat[(i[:, 0] + dx) & 63, (i[:, 1] + dy) & 63, (i[:, 2] + dz) & 63]
    x00 = g(0, 0, 0) * (1 - t[:, 0]) + g(1, 0, 0) * t[:, 0]; x10 = g(0, 1, 0) * (1 - t[:, 0]) + g(1, 1, 0) * t[:, 0]
    x01 = g(0, 0, 1) * (1 - t[:, 0]) + g(1, 0, 1) * t[:, 0]; x11 = g(0, 1, 1) * (1 - t[:, 0]) + g(1, 1, 1) * t[:, 0]
    y0 = x00 * (1 - t[:, 1]) + x10 * t[:, 1]; y1 = x01 * (1 - t[:, 1]) + x11 * t[:, 1]
    return (y0 * (1 - t[:, 2]) + y1 * t[:, 2]) * 2 - 1

def fbm(P, f, octaves=4):
    s = 0; a = 0.5; tot = 0
    for o in range(octaves):
        s = s + vnoise(P + o * 17.3, f * (2 ** o)) * a; tot += a; a *= 0.5
    return s / tot

# ---------- meshing ----------
def mesh(sdf, lo, hi, h, target):
    lo = np.asarray(lo, float); hi = np.asarray(hi, float)
    n = np.ceil((hi - lo) / h).astype(int) + 1
    xs = [np.linspace(lo[i], lo[i] + (n[i] - 1) * h, n[i]) for i in range(3)]
    G = np.stack(np.meshgrid(*xs, indexing='ij'), -1).reshape(-1, 3)
    D = np.empty(len(G), np.float32)
    for s in range(0, len(G), 400000): D[s:s + 400000] = sdf(G[s:s + 400000])
    D = D.reshape(n)
    D[0, :, :] = D[-1, :, :] = D[:, 0, :] = D[:, -1, :] = D[:, :, 0] = D[:, :, -1] = 1.0
    V, F, _, _ = marching_cubes(D, 0.0, spacing=(h, h, h))
    V = V + lo
    if target and len(F) > target:
        V, F = fast_simplification.simplify(V.astype(np.float32), F.astype(np.int32), 1 - target / len(F))
    return np.asarray(V, np.float64), np.asarray(F, np.int64)

def normals(V, F):
    vn = np.zeros_like(V); fn = np.cross(V[F[:, 1]] - V[F[:, 0]], V[F[:, 2]] - V[F[:, 0]])
    for k in range(3): np.add.at(vn, F[:, k], fn)
    return vn / (np.linalg.norm(vn, axis=1, keepdims=True) + 1e-9)

def unwrap(meshes):
    """one UV atlas for all of a beast's parts; returns per mesh (V, F, UV)"""
    atlas = xatlas.Atlas()
    for V, F in meshes: atlas.add_mesh(V.astype(np.float32), F.astype(np.uint32))
    co = xatlas.ChartOptions(); co.max_iterations = 2
    po = xatlas.PackOptions(); po.resolution = 1024; po.padding = 4; po.bilinear = True
    atlas.generate(co, po)
    out = []
    for i, (V, F) in enumerate(meshes):
        vmap, idx, uv = atlas[i]
        out.append((V[vmap], idx.astype(np.int64), uv))
    return out

def bake(parts, res, paint):
    """parts: list of (V, F, UV, N, tag, offset). paint(tag, P_world, N, P_local) -> (n,3) colours"""
    img = np.zeros((res, res, 3), np.float32); hit = np.zeros((res, res), bool)
    for V, F, UV, N, tag, off in parts:
        T = UV[F] * (res - 1)
        for f in range(len(F)):
            t = T[f]; x0, y0 = np.floor(t.min(0)).astype(int); x1, y1 = np.ceil(t.max(0)).astype(int)
            xs, ys = np.meshgrid(np.arange(max(x0, 0), min(x1, res - 1) + 1), np.arange(max(y0, 0), min(y1, res - 1) + 1))
            px = np.stack([xs.ravel() + 0.5, ys.ravel() + 0.5], 1)
            a, b, c = t; v0 = b - a; v1 = c - a; den = v0[0] * v1[1] - v1[0] * v0[1]
            if abs(den) < 1e-12: continue
            d = px - a; w1 = (d[:, 0] * v1[1] - v1[0] * d[:, 1]) / den; w2 = (v0[0] * d[:, 1] - d[:, 0] * v0[1]) / den; w0 = 1 - w1 - w2
            m = (w0 >= -0.02) & (w1 >= -0.02) & (w2 >= -0.02)
            if not m.any(): continue
            W = np.stack([w0[m], w1[m], w2[m]], 1)
            P = W @ V[F[f]]; Nn = W @ N[F[f]]; Nn /= np.linalg.norm(Nn, axis=1, keepdims=True) + 1e-9
            col = paint(tag, P + off, Nn, P)
            yy = ys.ravel()[m]; xx = xs.ravel()[m]
            img[yy, xx] = col; hit[yy, xx] = True
    # bleed colour into the padding so no seams show
    for _ in range(6):
        sh = [np.roll(img, s, a) for a in (0, 1) for s in (-1, 1)]; hs = [np.roll(hit, s, a) for a in (0, 1) for s in (-1, 1)]
        acc = np.zeros_like(img); cnt = np.zeros(hit.shape)
        for s, h in zip(sh, hs): acc += s * h[..., None]; cnt += h
        fill = (~hit) & (cnt > 0); img[fill] = acc[fill] / cnt[fill][:, None]; hit |= fill
    return np.clip(img, 0, 1)
