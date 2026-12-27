"""Traces design/logo-original.webp into clean vector paths. Run: python tools/trace-logo.py"""
import cv2, numpy as np, json
from PIL import Image

rgba = Image.open('design/logo-original.webp').convert('RGBA')
im = np.array(Image.alpha_composite(Image.new('RGBA', rgba.size, 'white'), rgba).convert('RGB'))[..., ::-1].astype(float)
b, g, r = im[..., 0], im[..., 1], im[..., 2]
white = np.array([255, 255, 255.0]); S = 48 / 2000
INK = {'blue': np.array([0x91, 0x3E, 0x00], float), 'green': np.array([0x7E, 0xBC, 0x00], float)}
is_green = (g > b + 8) & (g > r + 8)

def bez(p, t): return ((1-t)**3)[:, None]*p[0]+(3*t*(1-t)**2)[:, None]*p[1]+(3*t*t*(1-t))[:, None]*p[2]+(t**3)[:, None]*p[3]
def unit(v): return v/(np.linalg.norm(v)+1e-9)
def fit(pts, t1, t2, err):
    if len(pts) < 3:
        d = np.linalg.norm(pts[-1]-pts[0])/3; return [[pts[0], pts[0]+t1*d, pts[-1]+t2*d, pts[-1]]]
    u = np.r_[0, np.cumsum(np.linalg.norm(np.diff(pts, axis=0), axis=1))]; u /= u[-1]
    for _ in range(8):
        A1 = (3*u*(1-u)**2)[:, None]*t1; A2 = (3*u*u*(1-u))[:, None]*t2
        base = ((1-u)**3+3*u*(1-u)**2)[:, None]*pts[0]+(u**3+3*u*u*(1-u))[:, None]*pts[-1]; D = pts-base
        C = np.array([[np.sum(A1*A1), np.sum(A1*A2)], [np.sum(A1*A2), np.sum(A2*A2)]]); X = [np.sum(A1*D), np.sum(A2*D)]
        L = np.linalg.norm(pts[-1]-pts[0])
        try: a1, a2 = np.linalg.solve(C, X)
        except np.linalg.LinAlgError: a1 = a2 = L/3
        if a1 < 1e-3*L or a2 < 1e-3*L: a1 = a2 = L/3
        p = [pts[0], pts[0]+t1*a1, pts[-1]+t2*a2, pts[-1]]
        d = bez(p, u)-pts; e = np.sum(d*d, axis=1)
        if e.max() < err**2: return [p]
        d1 = 3*(((1-u)**2)[:, None]*(p[1]-p[0])+(2*u*(1-u))[:, None]*(p[2]-p[1])+(u*u)[:, None]*(p[3]-p[2]))
        u = np.clip(u-np.sum(d*d1, axis=1)/(np.sum(d1*d1, axis=1)+1e-9), 0, 1)
    k = int(np.clip(e.argmax(), 2, len(pts)-3)) if len(pts) > 6 else len(pts)//2
    w = min(12, k, len(pts)-1-k); t = unit(pts[k-w]-pts[k+w])
    return fit(pts[:k+1], t1, t, err)+fit(pts[k:], -t, t2, err)

out = {}
for name, ink in INK.items():
    # how much ink each pixel holds, then the 50% line of it with sub-pixel points
    cover = np.clip(((white-im)@(white-ink))/((white-ink)@(white-ink)), 0, 1)
    cover[is_green if name == 'blue' else ~is_green] = 0
    big = cv2.GaussianBlur(cv2.resize(cover, None, fx=2, fy=2, interpolation=cv2.INTER_CUBIC), (0, 0), 1.6)
    cs, _ = cv2.findContours((big > .5).astype(np.uint8), cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE)
    d, n = '', 0
    for c in cs:
        if cv2.contourArea(c) < 400: continue
        p = c[:, 0].astype(float)/2; N = len(p)
        q = np.stack([cv2.GaussianBlur(np.r_[p[-20:, i], p[:, i], p[:20, i]].reshape(-1, 1), (1, 25), 4.5)[20:-20, 0] for i in (0, 1)], 1)
        k = 14; a = np.roll(p, k, 0)-p; bb = np.roll(p, -k, 0)-p
        ang = np.degrees(np.arccos(np.clip(np.sum(a*bb, 1)/(np.linalg.norm(a, axis=1)*np.linalg.norm(bb, axis=1)+1e-9), -1, 1)))
        cor = [i for i in range(N) if ang[i] < 128 and ang[i] == min(ang[(i+j) % N] for j in range(-k, k+1))]
        cor = [i for j, i in enumerate(cor) if j == 0 or i-cor[j-1] > 6]
        for i in cor: q[i] = p[i]
        cor = cor or [0]; first = True
        for i, s in enumerate(cor):
            e = cor[(i+1) % len(cor)]; idx = np.arange(s, e if e > s else e+N)
            seg = q[np.r_[idx, e] % N]; seg = np.vstack([seg[:1], seg[4:-4:3], seg[-1:]]) if len(seg) > 14 else seg
            w = min(6, len(seg)-1)
            for b4 in fit(seg, unit(seg[w]-seg[0]), unit(seg[-1-w]-seg[-1]), 2.2):
                f = lambda v: f'{v[0]*S:.2f} {v[1]*S:.2f}'
                if first: d += 'M'+f(b4[0]); first = False
                d += 'C'+' '.join(map(f, b4[1:])); n += 1
        d += 'Z'
    out[name] = d; print(name, n, 'curves', len(d), 'chars')
json.dump(out, open('design/logo-paths.json', 'w'))
svg = lambda blue, green, bg='': f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48" role="img" aria-label="FaceMarq">{bg}<path fill="{blue}" fill-rule="evenodd" d="{out["blue"]}"/><path fill="{green}" d="{out["green"]}"/></svg>\n'
open('design/logo.svg', 'w').write(svg('#003e91', '#00bc7e'))
open('design/logo-dark.svg', 'w').write(svg('#8fb4f2', '#2fd39a'))
inner = f'<g transform="translate(5.5 5.500) scale(.77)"><path fill="#003e91" fill-rule="evenodd" d="{out["blue"]}"/><path fill="#00bc7e" d="{out["green"]}"/></g>'
open('web/public/icon.svg', 'w').write(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48"><rect width="48" height="48" rx="11" fill="#fff"/>{inner}</svg>\n')
