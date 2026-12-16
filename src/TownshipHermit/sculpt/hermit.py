"""Sculpts and paints the Hermit for Township Hermit and writes hermit.bin (same BST1 format as Township Hunts).
He is drawn like A Township Tale's own people: a big round head, a body that floats above the ground in a long
robe, and floating hands. Joints (names the mod animates): Body, Head, Eyes, HandL, HandR, Lantern, Hem."""
import sys, os
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../TownshipHunts/sculpt"))
import numpy as np
from PIL import Image
from sdf import *
from gen import build, write, V, ss

AMBER = (1.0, 0.72, 0.32)

def hermit():
    nodes = [("Body", -1, V(0, 1.0, 0))]; parts = []

    # ---- robe: a hunched, heavy wool robe that narrows to a ragged hem ----
    def robe(P):
        y = P[:, 1]
        # bell: wider low down, rounded shoulders, a hunch at the back
        r = .2 + .1 * ss(.55, -.5, y) + .03 * np.sin(np.arctan2(P[:, 0], P[:, 2]) * 7 + y * 3) * ss(-.2, -.6, y)
        bell = np.hypot(P[:, 0] / 1.15, (P[:, 2] + .04 * ss(-.3, .5, y)) / 1.0) - r
        bell = np.maximum(bell, np.maximum(y - .42, -.62 - y))
        d = smin(bell, ell(P, (0, .38, -.03), (.33, .17, .24)), .12)         # shoulders
        d = smin(d, ell(P, (0, .36, -.12), (.24, .16, .17)), .1)            # hunch
        d = smin(d, ell(P, (0, .02, .06), (.27, .3, .22)), .12)             # belly
        # tattered hem: cut notches from the bottom edge
        notch = np.sin(np.arctan2(P[:, 0], P[:, 2]) * 11) * .5 + .5
        d = smax(d, -(y + .62 - .1 * notch ** 3), .02)
        # sleeves hanging forward to the hands
        for s in (-1, 1):
            d = smin(d, cone(P, V(.25 * s, .32, -.0), V(.36 * s, .08, .2), .1, .085), .07)
        # rope belt
        belt = np.abs(np.hypot(P[:, 0] / 1.1, P[:, 2] - .02) - .265) - .018
        belt = np.maximum(belt, np.abs(y + .02) - .025)
        d = smin(d, belt, .01)
        # folds running down
        folds = np.abs(np.sin(np.arctan2(P[:, 0], P[:, 2]) * 9 + fbm(P, 2) * 2)) ** 3 * .012 * ss(.1, -.4, y)
        return d - folds + fbm(P, 9) * .006
    parts.append((0, "robe", robe, (-.5, -.72, -.45), (.5, .62, .45), .014, 4200, None))

    # patches sewn on the robe
    def patches(P):
        a = box(P, (.14, -.25, .27), (.07, .08, .03), .01)
        b = box(P, (-.2, .18, -.29), (.08, .06, .03), .01)
        c = box(P, (-.12, -.45, .3), (.05, .06, .03), .01)
        d = np.minimum(np.minimum(a, b), c)
        # keep only a thin skin on the robe surface
        robe_d = np.hypot(P[:, 0] / 1.15, P[:, 2]) - (.2 + .1 * ss(.55, -.5, P[:, 1]))
        return smax(d, np.abs(robe_d + .005) - .02, .005)
    parts.append((0, "patch", patches, (-.35, -.6, -.4), (.35, .35, .4), .008, 500, None))

    # ---- head: round, a long drooping nose, bushy brows, a long beard, in a hood ----
    nodes.append(("Head", 0, V(0, .62, .07)))
    def head(P):
        d = ell(P, (0, .02, 0), (.19, .2, .19))
        d = smin(d, cone(P, (0, -.0, .16), (0, -.09, .31), .055, .035), .04)   # long nose
        d = smin(d, sph(P, (0, -.095, .3), .042), .02)                         # bulb
        for s in (-1, 1):
            d = smin(d, ell(P, (.1 * s, -.06, .13), (.07, .06, .06)), .04)       # cheeks
            d = smax(d, -sph(P, (.075 * s, .04, .175), .033), .015)             # eye sockets
            d = smin(d, ell(P, (.19 * s, .0, -.01), (.03, .06, .045)), .02)      # ears
        return d + fbm(P, 12) * .003
    parts.append((1, "skin", head, (-.3, -.3, -.25), (.3, .3, .4), .008, 2600, None))

    def hair(P):
        # beard: a long wedge hanging from the jaw to the chest, with strands
        beard = cone(P, V(0, -.11, .1), V(0, -.42, .13), .15, .05)
        beard = smin(beard, ell(P, (0, -.12, .07), (.17, .09, .12)), .06)
        beard = smax(beard, -(P[:, 2] + .02), .04)                              # not through the neck
        strands = np.abs(np.sin(P[:, 0] * 70 + fbm(P, 5) * 4)) * .008
        mous = np.minimum(cone(P, V(-.01, -.1, .23), V(-.12, -.15, .18), .03, .012), cone(P, V(.01, -.1, .23), V(.12, -.15, .18), .03, .012))
        brows = None
        for s in (-1, 1):
            b = cone(P, V(.03 * s, .1, .19), V(.13 * s, .13, .16), .025, .014)
            brows = b if brows is None else np.minimum(brows, b)
        return np.minimum(np.minimum(beard + strands, mous), brows) + fbm(P, 20) * .005
    parts.append((1, "beard", hair, (-.25, -.5, -.05), (.25, .2, .32), .007, 2600, None))

    def hood(P):
        outer = ell(P, (0, .05, -.05), (.25, .27, .27))
        outer = smin(outer, cone(P, V(0, .15, -.1), V(0, .02, -.36), .14, .02), .08)   # drooping point
        inner = ell(P, (0, .02, .02), (.205, .23, .23))
        d = smax(outer, -inner, .02)
        d = smax(d, P[:, 2] - .07 + .1 * ss(.25, -.15, P[:, 1]), .03)                # open face
        d = smax(d, P[:, 1] - .33, .02)
        d = smax(d, -(P[:, 1] + .2 - .1 * ss(.0, -.25, P[:, 2])), .02)
        return d + fbm(P, 8) * .006
    parts.append((1, "hood", hood, (-.35, -.3, -.45), (.35, .38, .3), .009, 2200, None))

    # eyes: small, deep set; they glow when he's hunting (the mod colours them)
    nodes.append(("Eyes", 1, V(0, .04, .17)))
    parts.append((2, "glow", lambda P: np.minimum(sph(P, (.075, 0, .0), .018), sph(P, (-.075, 0, .0), .018)), (-.12, -.05, -.05), (.12, .05, .05), .004, 200, (.12, .1, .08)))

    # ---- hands (floating, like players'): chunky mittens in worn leather gloves ----
    def hand(s):
        def f(P):
            d = ell(P, (0, 0, 0), (.055, .075, .035))
            for k in range(4):
                x = (-.033 + .022 * k)
                d = smin(d, cone(P, V(x, -.06, .0), V(x, -.12 + .008 * abs(k - 1.5), .025), .016, .013), .012)
            d = smin(d, cone(P, V(.05 * s, -.01, .015), V(.075 * s, -.05, .045), .018, .014), .015)  # thumb
            d = smin(d, cone(P, V(0, .05, 0), V(0, .11, -.01), .045, .05), .02)                   # cuff
            return d + fbm(P, 30) * .002
        return f
    nodes.append(("HandL", 0, V(-.36, .05, .26)))
    parts.append((3, "glove", hand(1), (-.15, -.2, -.1), (.15, .16, .12), .006, 1200, None))
    nodes.append(("HandR", 0, V(.36, .05, .26)))
    parts.append((4, "glove", hand(-1), (-.15, -.2, -.1), (.15, .16, .12), .006, 1200, None))

    # ---- lantern hanging from the left hand ----
    nodes.append(("Lantern", 3, V(0, -.12, .02)))
    def lantern(P):
        y = P[:, 1]
        bail = np.abs(np.hypot(P[:, 0], y + .04) - .06) - .006
        bail = np.maximum(bail, np.abs(P[:, 2]) - .006); bail = np.maximum(bail, y + .045 - .06 * 0)
        bail = smax(bail, -(y + .04), .001)
        cap = cone(P, V(0, -.07, 0), V(0, -.02, 0), .07, .025)
        base = box(P, (0, -.25, 0), (.06, .015, .06), .008)
        posts = None
        for a in range(4):
            ang = a * np.pi / 2 + np.pi / 4
            c = cone(P, V(np.cos(ang) * .058, -.24, np.sin(ang) * .058), V(np.cos(ang) * .058, -.08, np.sin(ang) * .058), .007, .007)
            posts = c if posts is None else np.minimum(posts, c)
        ring = np.maximum(np.abs(np.hypot(P[:, 0], P[:, 2]) - .06) - .006, np.abs(y + .16) - .006)
        return np.minimum(np.minimum(np.minimum(bail, cap), np.minimum(base, posts)), ring)
    parts.append((5, "iron", lantern, (-.12, -.3, -.12), (.12, .06, .12), .005, 1600, None))
    parts.append((5, "glow", lambda P: ell(P, (0, -.165, 0), (.032, .05, .032)), (-.06, -.24, -.06), (.06, -.09, .06), .005, 200, AMBER))

    def paint(tag, W, N, L):
        up = np.clip(N[:, 1] * .5 + .5, 0, 1)
        n1 = fbm(W, 6); n2 = fbm(W, 22)
        if tag == "robe":
            c = V(.36, .38, .26) * (0.86 + .16 * n1 + .06 * n2)[:, None]
            belt = (np.abs(W[:, 1] - .98) < .035) & (np.hypot(W[:, 0], W[:, 2]) < .33)
            c[belt] = V(.55, .45, .3) * (0.9 + .1 * np.sin(np.arctan2(W[belt, 0], W[belt, 2]) * 40))[:, None]
            hem = ss(.55, .38, W[:, 1])[:, None]
            c = c * (1 - .35 * hem) + V(.2, .17, .12) * .35 * hem       # muddy hem
            sleeve = ss(.3, .4, np.abs(W[:, 0])) * ss(1.0, 1.15, W[:, 1])
            c = c * (1 - .15 * sleeve)[:, None]
        elif tag == "patch":
            c = np.where((W[:, 0] > 0)[:, None], V(.52, .34, .24), V(.42, .36, .5)) * (0.9 + .1 * n2)[:, None]
            st = (np.abs(np.sin(W[:, 0] * 160)) > .9) | (np.abs(np.sin(W[:, 1] * 160)) > .9)
            c[st] *= 1.25
        elif tag == "skin":
            c = V(.86, .64, .5) * (0.95 + .05 * n2)[:, None]
            nose = ss(.1, .2, W[:, 2] - 0.07) * ss(-.05, .1, 1.62 - W[:, 1] + .05)
            c = c + (V(.82, .45, .4) - c) * (nose * .6)[:, None]               # ruddy nose
            cheek = np.exp(-((np.abs(W[:, 0]) - .1) ** 2 + (W[:, 1] - 1.56) ** 2 + (W[:, 2] - .25) ** 2) / .003)
            c = c + (V(.85, .5, .45) - c) * (cheek * .4)[:, None]
            sock = np.exp(-((np.abs(W[:, 0]) - .075) ** 2 + (W[:, 1] - 1.66) ** 2 + (W[:, 2] - .24) ** 2) / .0012)
            c = c * (1 - .55 * sock)[:, None]
        elif tag == "beard":
            c = V(.78, .77, .74) * (0.82 + .18 * (np.sin(W[:, 0] * 90 + n1 * 5) * .5 + .5))[:, None]
            c = c * (0.85 + .15 * ss(1.2, 1.55, W[:, 1]))[:, None]
        elif tag == "hood":
            c = V(.28, .3, .2) * (0.88 + .14 * n1)[:, None]
            inside = (N[:, 2] < -.2) & (W[:, 2] > -.02)
            c[inside] *= .55
        elif tag == "glove":
            c = V(.42, .3, .2) * (0.85 + .15 * n2)[:, None]
            cuff = ss(1.08, 1.12, W[:, 1])[:, None]
            c = c * (1 - cuff) + V(.33, .25, .17) * cuff
        elif tag == "iron":
            c = V(.22, .21, .2) * (0.85 + .2 * n2)[:, None]
            brass = W[:, 1] > .9
            c[brass] = V(.6, .47, .25) * (0.9 + .15 * n2[brass])[:, None]
        else:
            c = np.ones((len(W), 3)) * .5
        return np.clip(c * (0.74 + .34 * up)[:, None], 0, 1)
    return nodes, parts, paint

if __name__ == "__main__":
    out = [build("Hermit", hermit)]
    here = os.path.dirname(os.path.abspath(__file__))
    write(out, os.path.join(here, "..", "hermit.bin"))
    import pickle; pickle.dump([(n, o) for n, o, _, _ in out], open(os.path.join(here, "hermit.pkl"), "wb"))
    Image.fromarray((out[0][3] * 255).astype(np.uint8)).save(os.path.join(here, "tex.png"))
