"""Renders hermit.pkl + tex.png from a few angles (per-pixel texture, z-buffer) to preview.png."""
import pickle, sys, os, numpy as np
from PIL import Image
here = os.path.dirname(os.path.abspath(__file__))
(nodes, out), = pickle.load(open(os.path.join(here, "hermit.pkl"), "rb"))
tex = np.asarray(Image.open(os.path.join(here, "tex.png"))).astype(np.float32) / 255
off = []
for name, parent, lp in nodes: off.append(lp + (off[parent] if parent >= 0 else 0))

def render(yaw, W=420, H=640, eyes=None):
    img = np.ones((H, W, 3), np.float32) * np.array([.62, .7, .78]); zb = np.full((H, W), 1e9)
    c, s = np.cos(yaw), np.sin(yaw)
    R = np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
    L = np.array([.4, .8, .45]); L /= np.linalg.norm(L)
    sc = H / 2.1
    for ni, V, N, UV, F, glow in out:
        P = (V + off[ni]) @ R.T; Nr = N @ R.T
        sx = W / 2 + P[:, 0] * sc; sy = H - 20 - P[:, 1] * sc; z = -P[:, 2]
        for f in F:
            a, b, cc = f
            xs = np.array([sx[a], sx[b], sx[cc]]); ys = np.array([sy[a], sy[b], sy[cc]])
            x0, x1 = int(max(xs.min(), 0)), int(min(xs.max() + 1, W - 1)); y0, y1 = int(max(ys.min(), 0)), int(min(ys.max() + 1, H - 1))
            if x1 < x0 or y1 < y0: continue
            gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + .5, np.arange(y0, y1 + 1) + .5)
            den = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2])
            if abs(den) < 1e-9: continue
            w0 = ((ys[1] - ys[2]) * (gx - xs[2]) + (xs[2] - xs[1]) * (gy - ys[2])) / den
            w1 = ((ys[2] - ys[0]) * (gx - xs[2]) + (xs[0] - xs[2]) * (gy - ys[2])) / den
            w2 = 1 - w0 - w1
            m = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
            if not m.any(): continue
            zz = w0 * z[a] + w1 * z[b] + w2 * z[cc]
            yy = (gy[m] - .5).astype(int); xx = (gx[m] - .5).astype(int); zm = zz[m]
            ok = zm < zb[yy, xx]
            if not ok.any(): continue
            yy, xx, zm = yy[ok], xx[ok], zm[ok]
            W0, W1, W2 = w0[m][ok], w1[m][ok], w2[m][ok]
            if glow is not None:
                col = np.tile(np.array(eyes if (eyes and nodes[ni][0] == "Eyes") else glow), (len(yy), 1))
            else:
                uv = W0[:, None] * UV[a] + W1[:, None] * UV[b] + W2[:, None] * UV[cc]
                tx = np.clip((uv[:, 0] * (tex.shape[1] - 1)).astype(int), 0, tex.shape[1] - 1)
                ty = np.clip((uv[:, 1] * (tex.shape[0] - 1)).astype(int), 0, tex.shape[0] - 1)
                n = W0[:, None] * Nr[a] + W1[:, None] * Nr[b] + W2[:, None] * Nr[cc]
                n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-9
                col = tex[ty, tx] * (0.55 + 0.6 * np.clip(n @ L, 0, 1))[:, None]
            img[yy, xx] = col; zb[yy, xx] = zm
    return img

views = [render(0), render(np.pi * .3, eyes=(1, .25, .1)), render(np.pi * .5), render(np.pi)]
Image.fromarray((np.clip(np.concatenate(views, 1), 0, 1) * 255).astype(np.uint8)).save(os.path.join(here, "preview.png"))
print("ok")
