"""Sculpts and paints Township Hunts' three beasts and writes beasts.bin for the mod.
Each beast is a small tree of joints (same names the mod animates); every joint carries one sculpted mesh."""
import numpy as np, struct, io, sys
from PIL import Image
from sdf import *

def V(*a): return np.array(a, float)
def ss(e0, e1, x): t = np.clip((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t)

# ======================= BRAMBLEHORN =======================
def bramblehorn():
    nodes = []  # (name, parent, localpos)
    parts = []  # (node, tag, sdf, lo, hi, h, target, glowColour or None)
    nodes.append(("Body", -1, V(0, 1.85, 0)))
    def body(P):
        d = ell(P, (0, 0, 0), (.72, .68, 1.35))
        d = smin(d, ell(P, (0, .18, .72), (.8, .8, .72)), .25)           # shoulder hump
        d = smin(d, ell(P, (0, .06, -.82), (.7, .66, .6)), .25)          # rump
        d = smin(d, cone(P, (0, .25, .95), (0, .42, 1.4), .5, .38), .2)  # neck
        d = smin(d, ell(P, (0, -.35, .55), (.5, .38, .5)), .2)           # chest
        for s in (-1, 1):
            d = smin(d, ell(P, (.42 * s, -.25, .95), (.32, .42, .4)), .18)
            d = smin(d, ell(P, (.42 * s, -.2, -.95), (.33, .46, .44)), .18)
        # shaggy chest hanging down
        for i in range(7):
            x = (i - 3) * .12
            d = smin(d, cone(P, (x, -.45, .7 - abs(x) * .3), (x * 1.1, -.82 - .05 * (i % 2), .78 - abs(x) * .3), .07, .015), .05)
        # bark: long grain running nose to tail, broken by knots
        n = fbm(P, 2.2)
        grain = np.sin(P[:, 0] * 22 + P[:, 1] * 9 + n * 6) * .012
        d = d + grain + fbm(P * V(1, 1, .4), 5) * .03 + n * .04
        return d
    parts.append((0, "bark", body, (-1.05, -1.05, -1.75), (1.05, 1.1, 1.85), .03, 5200, None))

    def mantle(P):
        top = ell(P, (0, .45, .05), (.66, .42, 1.32))
        under = ell(P, (0, -.05, 0), (.72, .68, 1.35))
        d = smax(top, -(under - .02), .05)
        d = smin(d, ell(P, (0, .62, .72), (.6, .28, .5)), .15)
        d = d + fbm(P, 7) * .06 - np.abs(vnoise(P, 14)) * .03
        # saplings and leaf clumps growing from the moss
        for i, (x, z, hgt) in enumerate([(.22, -.75, .45), (-.3, -.35, .55), (.18, .05, .62), (-.25, .45, .5), (.05, .95, .4), (-.05, -1.05, .35)]):
            base = V(x, .7, z); tip = base + V(x * .3, hgt, -.1 + .05 * i)
            d = smin(d, cone(P, base, tip, .04, .015), .03)
            d = smin(d, ell(P, tip + V(0, .05, 0), (.14, .09, .14)) + fbm(P, 18) * .04, .05)
        return d
    parts.append((0, "moss", mantle, (-.9, .1, -1.55), (.9, 1.45, 1.4), .025, 3400, None))

    nodes.append(("Head", 0, V(0, .42, 1.4)))
    def head(P):
        d = ell(P, (0, 0, .35), (.4, .42, .55))
        d = smin(d, ell(P, (0, .2, .5), (.44, .14, .28)), .12)                    # heavy brow
        d = smin(d, cone(P, (0, -.04, .55), (0, -.12, 1.02), .3, .21), .15)       # long snout
        d = smin(d, ell(P, (0, -.1, 1.0), (.24, .18, .14)), .08)                  # nose pad
        for s in (-1, 1):
            d = smin(d, ell(P, (.3 * s, -.08, .5), (.14, .2, .24)), .08)          # cheeks
            d = smax(d, -sph(P, (.29 * s, .12, .72), .085), .03)                  # eye socket
            d = smax(d, -sph(P, (.08 * s, -.08, 1.13), .04), .02)                 # nostril
            ear = cone(P, (.34 * s, .22, .25), (.66 * s, .3, .05), .1, .03)
            d = smin(d, ear, .05)
        return d + fbm(P, 6) * .018 + np.sin(P[:, 2] * 30 + fbm(P, 3) * 4) * .004
    parts.append((1, "bark", head, (-.75, -.45, -.25), (.75, .55, 1.25), .018, 2600, None))

    def horns(P):
        d = None
        for s in (-1, 1):
            a = V(.2 * s, .3, .38); m1 = V(.5 * s, .7, .3); m2 = V(.7 * s, 1.1, .05); top = V(.78 * s, 1.55, -.3)
            h = curve(P, [a, m1, m2, top], [.11, .085, .06, .015], .04)
            h = smin(h, curve(P, [m1, m1 + V(.32 * s, .2, .32), m1 + V(.48 * s, .3, .52)], [.06, .04, .012], .03), .04)
            h = smin(h, curve(P, [m2, m2 + V(.28 * s, .18, .25), m2 + V(.45 * s, .25, .38)], [.05, .03, .01], .03), .04)
            h = smin(h, curve(P, [(m2 + top) / 2, (m2 + top) / 2 + V(-.12 * s, .3, .18), (m2 + top) / 2 + V(-.18 * s, .45, .3)], [.04, .025, .008], .02), .03)
            h = smin(h, curve(P, [m2 + V(0, -.05, 0), m2 + V(.1 * s, .1, -.3), m2 + V(.12 * s, .15, -.48)], [.045, .03, .01], .02), .03)
            d = h if d is None else np.minimum(d, h)
        rings = np.abs(np.sin(np.linalg.norm(P - V(0, .3, .38), axis=1) * 40)) * .006
        return d + rings + fbm(P, 12) * .01
    parts.append((1, "horn", horns, (-1.35, .15, -.65), (1.35, 1.75, .95), .016, 2200, None))
    parts.append((1, "glow", lambda P: np.minimum(sph(P, (.29, .12, .7), .065), sph(P, (-.29, .12, .7), .065)), (-.4, 0, .6), (.4, .25, .82), .012, 200, (1, .72, .25)))

    nodes.append(("Jaw", 1, V(0, -.2, .55)))
    def jaw(P):
        d = cone(P, (0, 0, -.05), (0, -.02, .44), .22, .17)
        d = smax(d, P[:, 1] - .04, .04)
        for i in range(6):  # beard of moss strands
            x = (i - 2.5) * .07
            d = smin(d, cone(P, (x, -.12, .1 + abs(x)), (x, -.36 - .05 * (i % 2), .12 + abs(x)), .05, .012), .04)
        return d + fbm(P, 9) * .012
    parts.append((2, "jawbark", jaw, (-.35, -.5, -.3), (.35, .25, .7), .016, 1100, None))

    hips = [(.5, -.25, .95), (-.5, -.25, .95), (.5, -.22, -.95), (-.5, -.22, -.95)]
    for i, hp in enumerate(hips):
        front = i < 2; knee = V(0, -.82, .04 if front else -.06)
        nodes.append(("Hip", 0, V(*hp)))
        hi = len(nodes) - 1
        def thigh(P, knee=knee, front=front):
            d = ell(P, (0, .02, 0), (.27, .44, .36))
            d = smin(d, curve(P, [V(0, 0, 0), V(0, -.45, .06 if front else -.1), knee], [.24, .19, .14]), .12)
            return d + np.sin(P[:, 1] * 26 + fbm(P, 3) * 5) * .006 + fbm(P, 6) * .015
        parts.append((hi, "bark", thigh, (-.4, -1.0, -.5), (.4, .5, .5), .018, 900, None))
        nodes.append(("Knee", hi, knee))
        def shin(P):
            d = curve(P, [V(0, 0, 0), V(0, -.42, .02), V(0, -.66, .05)], [.14, .11, .1])
            d = smin(d, ell(P, (0, -.58, .03), (.18, .12, .18)) + fbm(P, 16) * .035, .05)  # shaggy fetlock
            d = smin(d, ell(P, (0, -.75, .07), (.16, .09, .2)), .05)                       # hoof
            d = smax(d, -box(P, (0, -.76, .27), (.02, .1, .1)), .01)                       # split hoof
            return d + fbm(P, 8) * .01
        parts.append((len(nodes) - 1, "leg", shin, (-.3, -.9, -.25), (.3, .2, .35), .016, 800, None))

    nodes.append(("Tail", 0, V(0, .15, -1.45)))
    def tail(P):
        d = curve(P, [V(0, 0, 0), V(0, -.25, -.35), V(0, -.55, -.55)], [.14, .1, .06])
        d = smin(d, ell(P, (0, -.66, -.62), (.2, .26, .2)) + fbm(P, 9) * .07, .06)
        return d
    parts.append((len(nodes) - 1, "tailmoss", tail, (-.35, -1.0, -.95), (.35, .25, .25), .018, 700, None))

    def paint(tag, W, N, L):
        up = np.clip(N[:, 1] * .5 + .5, 0, 1)
        bark = V(.41, .29, .19); dark = V(.24, .17, .12)
        if tag in ("bark", "jawbark", "leg"):
            g = np.sin(W[:, 0] * 22 + W[:, 1] * 9 + fbm(W, 2.2) * 6) * .5 + .5
            c = dark + (bark - dark) * (0.45 + .55 * g)[:, None]
            c = c * (0.85 + .25 * fbm(W, 9)[:, None])
            if tag == "leg":
                hoof = ss(-.66, -.72, L[:, 1])[:, None]
                shag = (ss(-.5, -.55, L[:, 1]) * (1 - ss(-.64, -.68, L[:, 1])))[:, None]
                c = c * (1 - shag) + V(.3, .24, .16) * shag
                c = c * (1 - hoof) + V(.16, .13, .11) * hoof
            if tag == "jawbark":
                beard = ss(-.1, -.2, L[:, 1])[:, None]; c = c * (1 - beard) + V(.33, .42, .18) * beard
        elif tag == "moss":
            m = fbm(W, 6) * .5 + .5
            c = V(.27, .38, .15) + (V(.47, .56, .22) - V(.27, .38, .15)) * m[:, None]
            c = c + (V(.6, .58, .25) - c) * (np.clip(fbm(W, 20), 0, 1) * .5)[:, None]
            stem = (L[:, 1] > .7) & (L[:, 1] < 1.2)
            c[stem & (fbm(W, 25) > .3)] *= .8
        elif tag == "horn":
            c = V(.86, .79, .62) * (0.88 + .12 * np.sin(np.linalg.norm(W, axis=1) * 40))[:, None]
            tip = ss(1.2, 1.6, L[:, 1])[:, None]; c = c * (1 - tip * .3)
            base = ss(.6, .35, L[:, 1])[:, None]; c = c * (1 - base) + V(.6, .5, .36) * base
        elif tag == "tailmoss":
            tuft = ss(-.4, -.52, L[:, 1])[:, None]
            c = V(.36, .25, .17) * (1 - tuft) + V(.36, .48, .2) * (0.8 + .3 * fbm(W, 10)[:, None]) * tuft
        else:
            c = np.ones((len(W), 3)) * .5
        return c * (0.78 + .3 * up)[:, None]
    return nodes, parts, paint

# ======================= SHALECRAWLER =======================
def shalecrawler():
    nodes = [("Body", -1, V(0, .95, 0))]; parts = []
    def shell(P):
        d = ell(P, (0, .02, 0), (1.35, .6, 1.15))
        d = smin(d, ell(P, (0, -.15, 0), (1.48, .22, 1.27)), .1)                      # flared rim
        plates = np.abs(np.sin(np.hypot(P[:, 0] * .8, P[:, 2]) * 7.5))                 # rings of plates
        d = d + (1 - plates) ** 6 * .035
        d = d + np.maximum(fbm(P, 3.5), 0) * .09 + fbm(P, 11) * .015                    # rocky lumps
        d = smax(d, -(P[:, 1] + .3), .06)
        under = ell(P, (0, -.32, .05), (1.12, .33, .97))
        seg = np.abs(np.sin(P[:, 2] * 9)) ** 4 * .02
        d = smin(d, under + seg, .06)
        return d
    parts.append((0, "slate", shell, (-1.65, -.75, -1.45), (1.65, .9, 1.45), .028, 5000, None))
    def crystals(P):
        d = None
        rnd = np.random.default_rng(43)
        for i in range(14):
            x = (rnd.random() - .5) * 1.7; z = (rnd.random() - .5) * 1.4
            y = .5 - (x * x) * .25 - (z * z) * .2
            hgt = .3 + rnd.random() * .7; lean = V(x * .35, 1, z * .2); lean /= np.linalg.norm(lean)
            for k in range(1 + (i % 3 == 0)):
                off = V(rnd.random() - .5, 0, rnd.random() - .5) * .12
                c = hexprism(P, V(x, y - .1, z) + off, V(x, y - .1, z) + off + lean * hgt * (1 - .35 * k), .07 + rnd.random() * .06)
                d = c if d is None else np.minimum(d, c)
        return d
    parts.append((0, "crystal", crystals, (-1.2, -.1, -1.1), (1.2, 1.4, 1.1), .018, 1800, None))

    nodes.append(("Front", 0, V(0, .05, 1.0)))
    def face(P):
        d = ell(P, (0, -.05, .05), (.55, .3, .28))
        for s in (-1, 1):
            d = smin(d, curve(P, [V(.12 * s, -.18, .2), V(.18 * s, -.28, .38), V(.06 * s, -.34, .48)], [.06, .045, .015]), .03)  # mandibles
            d = smin(d, curve(P, [V(.24 * s, .12, 0), V(.28 * s, .42, .08), V(.32 * s, .62, .12)], [.055, .045, .04]), .03)   # eye stalks
        return d + fbm(P, 9) * .012
    parts.append((1, "face", face, (-.7, -.55, -.3), (.7, .8, .65), .016, 1400, None))
    parts.append((1, "glow", lambda P: np.minimum(sph(P, (.32, .66, .13), .075), sph(P, (-.32, .66, .13), .075)), (-.45, .55, 0), (.45, .78, .25), .012, 200, (.55, .95, .9)))
    for s in (-1, 1):
        nodes.append(("Arm", 1, V(.7 * s, 0, .1))); ai = len(nodes) - 1
        def arm(P, s=s):
            d = curve(P, [V(0, 0, 0), V(.14 * s, .1, .35), V(.3 * s, .12, .75)], [.17, .15, .14])
            for t in (.15, .55):
                d = smin(d, cone(P, V(.1 * s, .06, t), V(.22 * s, .25, t + .05), .05, .01), .02)
            d = d + (np.abs(np.sin(np.linalg.norm(P, axis=1) * 11)) ** 8) * .02
            return d + fbm(P, 7) * .015
        parts.append((ai, "slate", arm, (-.45, -.3, -.3), (.45, .45, 1.0), .018, 900, None))
        nodes.append(("Claw", ai, V(.3 * s, .12, .75))); ci = len(nodes) - 1
        def palm(P, s=s):
            d = ell(P, (0, 0, .2), (.3, .26, .4))
            top = curve(P, [V(0, .06, .38), V(-.04 * s, .1, .7), V(-.1 * s, .06, 1.0)], [.17, .1, .02])
            d = smin(d, top, .08)
            for k in range(5):  # serrated inner edge
                z = .55 + k * .09
                d = smin(d, cone(P, V(-.04 * s, -.02, z), V(-.05 * s, -.1, z + .03), .035, .005), .015)
            return d + fbm(P, 8) * .015
        parts.append((ci, "slate", palm, (-.45, -.4, -.3), (.45, .45, 1.15), .017, 1200, None))
        nodes.append(("Pincer", ci, V(0, -.08, .42))); pi = len(nodes) - 1
        def lower(P, s=s):
            d = curve(P, [V(0, 0, 0), V(-.04 * s, -.06, .28), V(-.09 * s, -.02, .55)], [.12, .08, .015])
            for k in range(4):
                z = .12 + k * .09
                d = smin(d, cone(P, V(-.03 * s, .02, z), V(-.04 * s, .1, z + .03), .03, .004), .012)
            return d + fbm(P, 9) * .01
        parts.append((pi, "slatedark", lower, (-.3, -.3, -.2), (.3, .3, .75), .015, 700, None))
    for i in range(6):
        s = 1 if i % 2 == 0 else -1; z = .55 - (i // 2) * .55
        nodes.append(("Hip", 0, V(1.05 * s, -.12, z))); hi = len(nodes) - 1
        knee = V(.55 * s, .35, 0)
        def upper(P, s=s, knee=knee):
            d = curve(P, [V(0, 0, 0), knee * .5 + V(0, .06, 0), knee], [.13, .11, .1])
            d = smin(d, cone(P, knee, knee + V(.08 * s, .2, 0), .07, .01), .03)  # spur on the knee
            return d + (np.abs(np.sin(np.linalg.norm(P, axis=1) * 14)) ** 10) * .02 + fbm(P, 8) * .01
        parts.append((hi, "slate", upper, (-.8, -.3, -.3), (.8, .7, .3), .017, 600, None))
        nodes.append(("Knee", hi, knee))
        def lowerleg(P, s=s):
            return curve(P, [V(0, 0, 0), V(.12 * s, -.45, 0), V(.22 * s, -.9, 0), V(.28 * s, -1.15, 0)], [.1, .08, .05, .01]) \
                + (np.abs(np.sin(P[:, 1] * 12)) ** 10) * .015 + fbm(P, 9) * .008
        parts.append((len(nodes) - 1, "slatedark", lowerleg, (-.5, -1.3, -.25), (.5, .2, .25), .016, 600, None))
    def paint(tag, W, N, L):
        up = np.clip(N[:, 1] * .5 + .5, 0, 1)
        if tag in ("slate", "slatedark", "face"):
            base = V(.43, .45, .47) if tag != "slatedark" else V(.3, .31, .34)
            strata = np.sin(W[:, 1] * 30 + fbm(W, 2) * 5) * .5 + .5
            c = base * (0.82 + .18 * strata)[:, None] * (0.85 + .3 * fbm(W, 12))[:, None]
            speck = (vnoise(W, 60) > .55)[:, None]; c = np.where(speck, c * 1.25, c)
            if tag == "slate":
                belly = ss(-.12, -.28, L[:, 1])[:, None] * (np.abs(L[:, 0]) < 1.15)[:, None]
                c = c * (1 - belly) + V(.57, .48, .35) * (0.85 + .25 * fbm(W, 8))[:, None] * belly
                lichen = np.clip(fbm(W, 4) - .25, 0, 1)[:, None] * ss(.1, .4, L[:, 1])[:, None]
                c = c + (V(.5, .55, .32) - c) * lichen
        elif tag == "crystal":
            c = V(.4, .66, .92) * (0.8 + .35 * np.clip(N[:, 1], 0, 1))[:, None] + V(.15, .15, .1) * (np.abs(N[:, 0]) > .8)[:, None]
            return np.clip(c, 0, 1)
        else:
            c = np.ones((len(W), 3)) * .5
        return c * (0.78 + .3 * up)[:, None]
    return nodes, parts, paint

# ======================= GLOOMSTALKER =======================
def gloomstalker():
    nodes = [("Body", -1, V(0, 1.15, 0))]; parts = []
    def body(P):
        d = ell(P, (0, .05, .42), (.36, .48, .56))
        d = smin(d, ell(P, (0, .14, -.42), (.24, .28, .58)), .18)
        d = smin(d, ell(P, (0, .03, -.85), (.32, .36, .32)), .15)
        d = smin(d, cone(P, (0, .22, .8), (0, .32, 1.08), .27, .2), .12)
        ribs = (np.abs(np.sin(P[:, 2] * 24)) ** 6) * .015 * ss(-.2, .2, P[:, 2]) * ss(.8, .5, P[:, 2]) * ss(.0, .25, np.abs(P[:, 0]))
        d = d - ribs
        # ruff of fur around the neck and down the back
        for i in range(16):
            a = i / 16 * np.pi * 2; z = .85 + .05 * np.sin(a * 3)
            base = V(np.cos(a) * .2, .25 + np.sin(a) * .22, z); tip = base + V(np.cos(a) * .22, np.sin(a) * .18 + .05, -.22)
            if np.sin(a) > -.6: d = smin(d, cone(P, base, tip, .07, .01), .05)
        for i in range(9):
            z = .55 - i * .16; base = V(0, .45 - abs(z + .1) * .15, z)
            d = smin(d, cone(P, base, base + V(0, .2 - i * .012, -.17), .055, .008), .04)
        return d + fbm(P * V(1, 1, .5), 9) * .02 + fbm(P, 3) * .02
    parts.append((0, "fur", body, (-.6, -.6, -1.35), (.6, .95, 1.4), .02, 4200, None))
    def stripes(P):
        d = None
        for i in range(6):
            z = .25 - i * .22; c = ell(P, (0, .34 - i * .02 - abs(z) * .02, z), (.26 - i * .015, .035, .045))
            d = c if d is None else np.minimum(d, c)
        return d
    parts.append((0, "glow", stripes, (-.35, .15, -1.0), (.35, .5, .4), .012, 600, (.45, .82, 1.0)))
    nodes.append(("Head", 0, V(0, .32, 1.05)))
    def head(P):
        d = ell(P, (0, 0, .2), (.26, .26, .32))
        d = smin(d, cone(P, (0, -.02, .35), (0, -.07, .98), .15, .07), .1)
        d = smin(d, ell(P, (0, .12, .35), (.24, .08, .2)), .06)
        for s in (-1, 1):
            d = smax(d, -sph(P, (.15 * s, .09, .5), .055), .02)
            d = smin(d, cone(P, (.14 * s, .2, .1), (.22 * s, .62, -.1), .1, .015), .05)       # ears
            d = smax(d, -cone(P, (.16 * s, .25, .13), (.22 * s, .55, -.06), .05, .005), .01)  # inner ear
            d = smin(d, cone(P, (.2 * s, -.05, .2), (.3 * s, -.12, -.05), .07, .01), .04)     # cheek tufts
        return d + fbm(P * V(1, 1, .5), 14) * .01
    parts.append((1, "fur", head, (-.45, -.35, -.3), (.45, .8, 1.15), .013, 2200, None))
    def teeth(P):
        d = None
        for s in (-1, 1):
            for k, z in enumerate((.62, .74, .86)):
                c = cone(P, V(.07 * s, -.1, z), V(.07 * s, -.19 - .03 * (k == 0), z), .022, .003)
                d = c if d is None else np.minimum(d, c)
        return d
    parts.append((1, "bone", teeth, (-.15, -.3, .5), (.15, -.05, .95), .008, 400, None))
    parts.append((1, "glow", lambda P: np.minimum(ell(P, (.15, .09, .5), (.045, .03, .04)), ell(P, (-.15, .09, .5), (.045, .03, .04))), (-.25, 0, .4), (.25, .2, .6), .008, 200, (.45, .82, 1.0)))
    nodes.append(("Jaw", 1, V(0, -.15, .38)))
    def jaw(P):
        d = cone(P, (0, 0, 0), (0, -.02, .55), .1, .05)
        for s in (-1, 1):
            for z in (.3, .45):
                d = smin(d, cone(P, V(.05 * s, .02, z), V(.05 * s, .1, z), .016, .003), .005)
        return d + fbm(P, 16) * .006
    parts.append((2, "furdark", jaw, (-.2, -.2, -.15), (.2, .2, .7), .01, 600, None))
    hips = [(.24, -.12, .55), (-.24, -.12, .55), (.22, -.1, -.82), (-.22, -.1, -.82)]
    for i, hp in enumerate(hips):
        front = i < 2; knee = V(0, -.5, .05 if front else -.15)
        nodes.append(("Hip", 0, V(*hp))); hi = len(nodes) - 1
        def thigh(P, knee=knee, front=front):
            d = ell(P, (0, .02, 0), (.15, .3, .22) if front else (.17, .33, .27))
            d = smin(d, curve(P, [V(0, 0, 0), knee * .5 + V(0, 0, .04 if front else -.08), knee], [.14, .1, .07]), .08)
            return d + fbm(P * V(1, .5, 1), 14) * .01
        parts.append((hi, "fur", thigh, (-.3, -.65, -.4), (.3, .4, .4), .013, 700, None))
        nodes.append(("Knee", hi, knee))
        def shin(P, front=front):
            foot = V(0, -.52, .05 if front else .2)
            d = curve(P, [V(0, 0, 0), V(0, -.28, 0 if front else .08), foot], [.07, .055, .05])
            d = smin(d, ell(P, foot + V(0, 0, .04), (.09, .05, .13)), .04)
            return d + fbm(P, 15) * .006
        parts.append((len(nodes) - 1, "furdark", shin, (-.2, -.65, -.2), (.2, .15, .4), .011, 600, None))
        def claws(P, front=front):
            foot = V(0, -.52, .05 if front else .2); d = None
            for k in (-1, 0, 1):
                c = cone(P, foot + V(.045 * k, -.01, .12), foot + V(.055 * k, -.05, .2), .018, .003)
                d = c if d is None else np.minimum(d, c)
            return d
        parts.append((len(nodes) - 1, "bone", claws, (-.15, -.65, -.1), (.15, -.4, .5), .007, 200, None))
    nodes.append(("Tail", 0, V(0, .12, -1.05)))
    def tail(P):
        d = curve(P, [V(0, 0, 0), V(0, .12, -.35), V(0, .22, -.7), V(0, .2, -.95)], [.09, .07, .05, .03])
        for i in range(8):
            t = .15 + i * .1; base = V(0, .12 * t * 1.6, -t)
            d = smin(d, cone(P, base, base + V(.08 * np.sin(i * 2.4), .06, -.12), .04, .005), .03)
        return d + fbm(P, 14) * .008
    parts.append((len(nodes) - 1, "furdark", tail, (-.3, -.2, -1.15), (.3, .5, .15), .012, 700, None))
    parts.append((len(nodes) - 1, "glow", lambda P: ell(P, (0, .2, -1.0), (.09, .09, .16)) + fbm(P, 20) * .02, (-.2, .05, -1.25), (.2, .35, -.8), .01, 300, (.45, .82, 1.0)))
    def paint(tag, W, N, L):
        up = np.clip(N[:, 1] * .5 + .5, 0, 1)
        if tag in ("fur", "furdark"):
            base = V(.25, .22, .33) if tag == "fur" else V(.16, .15, .21)
            strokes = np.sin(W[:, 2] * 70 + fbm(W, 6) * 8) * .5 + .5
            c = base * (0.8 + .3 * strokes * (0.6 + .4 * fbm(W, 20)))[:, None]
            mane = ss(.25, .45, W[:, 1] - 1.15) * ss(.2, .6, W[:, 2])
            c = c + (V(.36, .32, .46) - c) * mane[:, None] * .7
            belly = ss(.0, -.3, N[:, 1])[:, None] * .3; c = c * (1 - belly)
        elif tag == "bone":
            c = V(.86, .82, .72) * (0.85 + .2 * fbm(W, 30))[:, None]
        else:
            c = np.ones((len(W), 3)) * .5
        return c * (0.78 + .3 * up)[:, None]
    return nodes, parts, paint

# ======================= build =======================
def world_offsets(nodes):
    off = []
    for name, parent, lp in nodes: off.append(lp + (off[parent] if parent >= 0 else 0))
    return off

def build(name, fn, res=1024):
    nodes, parts, paint = fn()
    off = world_offsets(nodes)
    meshes = []; meta = []
    for ni, tag, sdf, lo, hi, h, target, glow in parts:
        Vt, Ft = mesh(sdf, lo, hi, h, target)
        meshes.append((Vt, Ft)); meta.append((ni, tag, glow))
        print(f"  {name} {nodes[ni][0]:7s} {tag:9s} {len(Ft):5d} tris", file=sys.stderr)
    tex_parts = [(m, mm) for m, mm in zip(meshes, meta) if mm[2] is None]
    unw = unwrap([m for m, _ in tex_parts])
    baked = []; out = []
    k = 0
    for (Vt, Ft), (ni, tag, glow) in zip(meshes, meta):
        if glow is None:
            Vu, Fu, UV = unw[k]; k += 1
            N = normals(Vu, Fu); baked.append((Vu, Fu, UV, N, tag, off[ni]))
            out.append((ni, Vu, N, UV, Fu, None))
        else:
            N = normals(Vt, Ft); out.append((ni, Vt, N, np.zeros((len(Vt), 2)), Ft, glow))
    img = bake(baked, res, paint)
    # soft crevice shading from how much each texel's surface faces open sky is already in paint; add mild edge AO
    png = io.BytesIO(); Image.fromarray((img * 255).astype(np.uint8)[::-1]).save(png, "PNG")
    tri = sum(len(o[4]) for o in out)
    print(f"{name}: {tri} triangles, {len(out)} meshes", file=sys.stderr)
    return nodes, out, png.getvalue(), img

def write(beasts, path):
    b = bytearray(b"BST1"); b += struct.pack("<i", len(beasts))
    for nodes, out, png, _ in beasts:
        b += struct.pack("<i", len(png)) + png
        b += struct.pack("<i", len(nodes))
        for name, parent, lp in nodes:
            nb = name.encode(); b += struct.pack("<i", len(nb)) + nb + struct.pack("<i3f", parent, *lp)
        b += struct.pack("<i", len(out))
        for ni, Vt, N, UV, F, glow in out:
            g = glow if glow is not None else (0, 0, 0)
            b += struct.pack("<iB3f", ni, 1 if glow is not None else 0, *g)
            b += struct.pack("<ii", len(Vt), F.size)
            b += np.hstack([Vt, N, UV]).astype("<f4").tobytes()
            b += F[:, [0, 2, 1]].astype("<i4").tobytes()   # marching cubes winds the other way round
    open(path, "wb").write(b)

if __name__ == "__main__":
    out = [build("Bramblehorn", bramblehorn), build("Shalecrawler", shalecrawler), build("Gloomstalker", gloomstalker)]
    write(out, "/home/claude/TownshipHunts/beasts.bin")
    import pickle; pickle.dump([(n, o) for n, o, _, _ in out], open("beasts.pkl", "wb"))
    for i, (_, _, _, img) in enumerate(out): Image.fromarray((img * 255).astype(np.uint8)).save(f"tex{i}.png")
