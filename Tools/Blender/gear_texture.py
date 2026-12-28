"""
Чистка текстуры части, вырезанной из модели генератора (Docs/Gear.md, «Что вышло с SunPants»). Текстура модели -
текстура целого персонажа: вокруг кусков части кожа, края кусков в развёртке её захватывают, на ткани шум, царапины
и неровный рисунок, у латуни размытые пятна. Чистка:
  1. каждый пиксель развёртки относится к грани части (texel_map) и получает класс по цвету (classify): ткань, серая
     ткань, латунь, кожа ремня, медь; кожа персонажа и размытые пятна - «плохие»;
  2. класс сглаживается по соседям (край детали ровный, без пилы), плохие пиксели заливаются соседними;
  3. пиксель перекрашивается в цвет класса с картинки генератора, яркость (складки, тени) остаётся - сглаженная,
     у ткани сильнее: царапины и пятна уходят;
  4. на ткань заново рисуется узор (suns): точки ровно по поверхности части в 3D, вокруг каждой - солнце в плоскости
     ткани. По 3D, а не по развёртке: на швах развёртки узор не рвётся.
Координаты - как в place_pants.py: лицом в -Y, Z вверх, рост тела 1,088. Пиксели - строки снизу, RGB 0..1 как
в Image.pixels.
"""
import math

import numpy as np
from mathutils import Vector
from mathutils.kdtree import KDTree

NAVY, GREY, BRASS, LEATHER, COPPER, BLACK = range(6)
BAD = -1
DEBUG = {}  # классы пикселей последней чистки - для снимков
# black - низ подошвы SunShoes: классом по цвету не бывает, только заданный гранями (force_poly)
CLASS_NAMES = ('fabric', 'grey', 'brass', 'leather', 'copper', 'black')


def texel_map(me, size):
    """Какая грань (треугольник) в каждом пикселе развёртки и где пиксель в ней. Возвращает (lt - номер
    loop-треугольника или -1, w - барицентрические веса, tri - вершины треугольников, poly - грань треугольника)."""
    me.calc_loop_triangles()
    uv = np.array([tuple(d.uv) for d in me.uv_layers.active.data])
    lts = me.loop_triangles
    tri = np.array([tuple(t.vertices) for t in lts])
    poly = np.array([t.polygon_index for t in lts])
    lt_of = np.full((size, size), -1, np.int32)
    w = np.zeros((size, size, 3), np.float32)
    for k, t in enumerate(lts):
        p = uv[list(t.loops)] * size
        x0, y0 = np.maximum(np.floor(p.min(0)).astype(int), 0)
        x1, y1 = np.minimum(np.ceil(p.max(0)).astype(int) + 1, size)
        if x1 <= x0 or y1 <= y0:
            continue
        py, px = np.mgrid[y0:y1, x0:x1] + 0.5
        (ax, ay), (bx, by), (cx, cy) = p
        den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(den) < 1e-12:
            continue
        l1 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / den
        l2 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / den
        l3 = 1 - l1 - l2
        hit = (l1 >= 0) & (l2 >= 0) & (l3 >= 0)
        lt_of[y0:y1, x0:x1][hit] = k
        w[y0:y1, x0:x1][hit] = np.stack([l1[hit], l2[hit], l3[hit]], 1)
    return lt_of, w, tri, poly


def blur(a, sigma):
    """Гаусс по двум осям (a - H x W или H x W x C)."""
    if sigma <= 0:
        return a
    r = int(math.ceil(sigma * 3))
    k = np.exp(-0.5 * (np.arange(-r, r + 1) / sigma) ** 2)
    k /= k.sum()
    out = a
    for axis in (0, 1):
        pad = [(0, 0)] * a.ndim
        pad[axis] = (r, r)
        p = np.pad(out, pad, mode='edge')
        acc = np.zeros_like(out)
        for i, kv in enumerate(k):
            acc += kv * np.take(p, np.arange(i, i + out.shape[axis]), axis=axis)
        out = acc
    return out


def masked_blur(a, m, sigma):
    """Сглаживание только по пикселям маски m (соседи других классов не смешиваются)."""
    mf = m.astype(np.float32)
    num = blur(a * (mf[..., None] if a.ndim == 3 else mf), sigma)
    den = blur(mf, sigma)
    den = den[..., None] if a.ndim == 3 else den
    return np.where(den > 1e-4, num / np.maximum(den, 1e-4), a)


def features(c):
    r, g, b = c[..., 0], c[..., 1], c[..., 2]
    mx, mn = c.max(-1), c.min(-1)
    lum = c @ np.array([0.299, 0.587, 0.114], np.float32)
    sat = (mx - mn) / np.maximum(mx, 1e-6)
    return r, g, b, lum, sat


def skin_mask(c, cfg):
    """Кожа персонажа на текстуре. У нагрудника SunChest кожи на текстуре нет, а бледная латунь (0,58 0,47 0,36)
    по этому правилу - кожа: там оно выключено (cfg['skin'] False)."""
    r, g, b, lum, sat = features(c)
    if not cfg.get('skin', True):
        return np.zeros(c.shape[:2], bool)
    return (r - g > 0.07) & (g - b > 0.02) & (g - b < 0.16) & (lum > 0.42) & (r - b < 0.42)


def brass_mask(c, cfg, lum_min=None):
    """Латунь: (g-b, r-b, яркость для класса, яркость для деталей) из cfg['brass_rule']. По умолчанию - как
    у SunPants; у SunChest латунь бледнее: g-b у неё 0,06-0,15. У AtlantisPants класс brass - матовое серебро:
    почти без цвета, насыщенность не больше cfg['brass_sat'] (иначе рыжая изнанка пояса тоже «серебро»)."""
    r, g, b, lum, sat = features(c)
    gb, rb, lum_cls, lum_det = cfg.get('brass_rule', (0.12, 0.2, 0.26, 0.2))
    m = (g - b > gb) & (r - b > rb) & (lum > (lum_cls if lum_min is None else lum_det))
    if 'brass_sat' in cfg:
        m &= sat < cfg['brass_sat']
    return m


def copper_mask(c, cfg):
    """Медь (провода SunPants). У AtlantisPants класс copper - бирюзовый свет: cfg['glow_rule'] (g-r, b-r, яркость)."""
    r, g, b, lum, sat = features(c)
    if 'glow_rule' in cfg:
        gr, br, lm = cfg['glow_rule']
        return (g - r > gr) & (b - r > br) & (lum > lm)
    return (r - g > 0.16) & (r - b > 0.3) & (sat > 0.5)


def classify(c, grey_only, grey_ok, leather_ok, cfg=None):
    """Класс пикселя по цвету. grey_only - грани, помеченные пользователем под цвет качества (там только серая ткань),
    grey_ok - где серое может быть (на латуни серое - размытое пятно генератора), leather_ok - грани ремня."""
    cfg = cfg or {}
    r, g, b, lum, sat = features(c)
    skin = skin_mask(c, cfg)
    grey = (sat < 0.14) & (lum > 0.40)
    brass = brass_mask(c, cfg) & ~skin
    copper = copper_mask(c, cfg) & ~brass
    leather = (r - b > 0.07) & (lum > 0.1) & (lum < 0.34) & ~brass & ~copper
    cls = np.full(c.shape[:2], NAVY, np.int8)
    cls[leather & leather_ok] = LEATHER
    cls[copper] = COPPER
    cls[brass] = BRASS
    cls[grey & grey_ok] = GREY
    cls[skin] = BAD
    # серая ткань под цвет качества: тёмно-синее и кожа там - захваченная ткань или кожа рядом с куском развёртки
    g_bad = (b > r + 0.01) & (lum < 0.32) | skin | (sat > 0.3)
    cls[grey_only] = np.where(g_bad[grey_only], BAD, GREY)
    return cls


def vote(cls, valid, n_classes, size=2, rounds=2):
    """Сглаживание класса: каждый пиксель берёт самый частый класс в окне (2*size+1)^2 среди пикселей valid.
    Край детали становится ровным, одиночные пиксели другого класса уходят."""
    for _ in range(rounds):
        counts = []
        for k in range(n_classes):
            m = ((cls == k) & valid).astype(np.float32)
            acc = np.zeros_like(m)
            p = np.pad(m, size)
            for dy in range(2 * size + 1):
                for dx in range(2 * size + 1):
                    acc += p[dy:dy + m.shape[0], dx:dx + m.shape[1]]
            counts.append(acc)
        counts = np.stack(counts, -1)
        best = counts.argmax(-1).astype(np.int8)
        has = counts.max(-1) > 0
        cls = np.where(valid & (cls >= 0) & has, best, cls)
    return cls


def inpaint(cls, lum, region, steps=400):
    """Плохие пиксели (cls == BAD) внутри region берут класс и яркость соседей того же класса: пятна кожи и размытые
    места заливаются окружающей деталью."""
    cls, lum = cls.copy(), lum.copy()
    todo = region & (cls == BAD)
    n0 = int(todo.sum())
    for _ in range(steps):
        if not todo.any():
            break
        good = region & (cls >= 0)
        best_cnt = np.zeros(cls.shape, np.float32)
        best_cls = np.full(cls.shape, BAD, np.int8)
        best_lum = np.zeros(cls.shape, np.float32)
        for k in range(len(CLASS_NAMES)):
            m = good & (cls == k)
            cnt = np.zeros(cls.shape, np.float32)
            acc = np.zeros(cls.shape, np.float32)
            for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                cnt += np.roll(np.roll(m, dy, 0), dx, 1)
                acc += np.roll(np.roll(lum * m, dy, 0), dx, 1)
            more = cnt > best_cnt
            best_cnt[more] = cnt[more]
            best_cls[more] = k
            best_lum[more] = acc[more] / cnt[more]
        fill = todo & (best_cnt > 0)
        if not fill.any():
            break  # остались пиксели без соседей того же куска: дальше ничего не изменится
        cls[fill] = best_cls[fill]
        lum[fill] = best_lum[fill]
        todo &= ~fill
    return cls, lum, n0, int(todo.sum())


def poisson_points(V, tris, spacing, seed=7):
    """Точки на поверхности треугольников tris (вершины V) не ближе spacing друг к другу: ровная россыпь узора."""
    A, B, C = V[tris[:, 0]], V[tris[:, 1]], V[tris[:, 2]]
    area = 0.5 * np.linalg.norm(np.cross(B - A, C - A), axis=1)
    rng = np.random.default_rng(seed)
    n = int(area.sum() / (spacing * spacing) * 12)
    pick = rng.choice(len(tris), n, p=area / area.sum())
    u, v = rng.random(n), rng.random(n)
    flip = u + v > 1
    u[flip], v[flip] = 1 - u[flip], 1 - v[flip]
    P = A[pick] + (B[pick] - A[pick]) * u[:, None] + (C[pick] - A[pick]) * v[:, None]
    N = np.cross(B - A, C - A)[pick]
    N /= np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-12)
    cell = spacing / math.sqrt(3)
    grid = {}
    keep = []
    for i, p in enumerate(P):
        key = tuple((p // cell).astype(int))
        ok = True
        for dx in (-2, -1, 0, 1, 2):
            for dy in (-2, -1, 0, 1, 2):
                for dz in (-2, -1, 0, 1, 2):
                    j = grid.get((key[0] + dx, key[1] + dy, key[2] + dz))
                    if j is not None and np.linalg.norm(P[j] - p) < spacing:
                        ok = False
                        break
                if not ok:
                    break
            if not ok:
                break
        if ok:
            grid[key] = i
            keep.append(i)
    return P[keep], N[keep]


def sun_coverage(x, y, radius, aa):
    """Солнце в плоскости ткани (x, y от центра): кольцо, точка в середине и 12 треугольных лучей. 0..1."""
    r = np.hypot(x, y) / radius
    a = np.arctan2(y, x)
    soft = aa / radius
    step = lambda e, v: np.clip((v - e) / soft + 0.5, 0, 1)
    ring = step(0.36, r) * (1 - step(0.48, r))
    dot = 1 - step(0.16, r)
    ray_a = np.abs(((a + math.pi / 12) % (math.pi / 6)) - math.pi / 12)  # угол до оси ближайшего луча
    t = np.clip((r - 0.58) / 0.42, 0, 1)
    half = 0.17 * (1 - t)  # полуширина луча в радианах, к концу сходит на нет
    ray = step(0.58, r) * (1 - step(1.0, r)) * np.clip((half - ray_a) * r * radius / aa + 0.5, 0, 1)
    return np.clip(ring + dot + ray, 0, 1)


def draw_suns(img, where, pos, nrm, centers, cnormals, radius, color, alpha, texel):
    """Узор на пикселях where: ближайшее солнце по 3D, координаты в плоскости ткани у его центра (ось x - вбок,
    y - вверх по телу). Солнце не рисуется на дальней стороне (другая нога): нормаль пикселя должна смотреть
    туда же, и пиксель - лежать в плоскости солнца."""
    kd = KDTree(len(centers))
    for i, c in enumerate(centers):
        kd.insert(c, i)
    kd.balance()
    ys, xs = np.nonzero(where)
    P, Nn = pos[ys, xs], nrm[ys, xs]
    near = np.empty(len(P), np.int64)
    dist = np.empty(len(P))
    for k, p in enumerate(P):
        _, j, d = kd.find(Vector(p))
        near[k], dist[k] = j, d
    ok = dist < radius * 1.2
    C, CN = centers[near], cnormals[near]
    up = np.array([0.0, 0.0, 1.0])
    e1 = np.cross(up, CN)
    e1 /= np.maximum(np.linalg.norm(e1, axis=1, keepdims=True), 1e-9)
    e2 = np.cross(CN, e1)
    d = P - C
    x, y, h = (d * e1).sum(1), (d * e2).sum(1), (d * CN).sum(1)
    ok &= (np.abs(h) < radius * 0.6) & ((Nn * CN).sum(1) > 0.4)
    cov = np.where(ok, sun_coverage(x, y, radius, texel), 0.0)
    sub = img[ys, xs]
    img[ys, xs] = sub + (np.array(color) - sub) * (cov * alpha)[:, None]
    return int((cov > 0.5).sum())


def bleed(img, good, steps):
    """Цвет кусков продлевается наружу на steps пикселей (мип-уровни смешивают соседей)."""
    good = good.copy()
    for _ in range(steps):
        acc = np.zeros_like(img)
        cnt = np.zeros(good.shape, np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            cnt += np.roll(np.roll(good, dy, 0), dx, 1)
            acc += np.roll(np.roll(img * good[..., None], dy, 0), dx, 1)
        fill = ~good & (cnt > 0)
        img[fill] = acc[fill] / cnt[fill][:, None]
        good |= fill
    return img


def opening(m, n):
    """Сжатие маски на n пикселей и расширение обратно: остаются только пятна толще 2n."""
    def shift_all(a, op):
        out = a.copy()
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            out = op(out, np.roll(np.roll(a, dy, 0), dx, 1))
        return out
    for _ in range(n):
        m = shift_all(m, np.logical_and)
    for _ in range(n + 1):
        m = shift_all(m, np.logical_or)
    return m


def components(m):
    """Связные (по 4 соседям) пятна маски m: список (строки, столбцы)."""
    lab = np.zeros(m.shape, np.int32)
    out = []
    h, w = m.shape
    for y0, x0 in zip(*np.nonzero(m)):
        if lab[y0, x0]:
            continue
        lab[y0, x0] = len(out) + 1
        stack, ys, xs = [(y0, x0)], [], []
        while stack:
            y, x = stack.pop()
            ys.append(y)
            xs.append(x)
            for ny, nx in ((y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)):
                if 0 <= ny < h and 0 <= nx < w and m[ny, nx] and not lab[ny, nx]:
                    lab[ny, nx] = len(out) + 1
                    stack.append((ny, nx))
        out.append((np.array(ys), np.array(xs)))
    return out


def enclosed(me, wall, max_area):
    """Грани, отрезанные от остальной сетки гранями wall, - связные куски площадью меньше max_area (окошко в рамке
    наколенника). Соседи - по общему ребру."""
    faces_of = {}
    for p in me.polygons:
        for ek in p.edge_keys:
            faces_of.setdefault(ek, []).append(p.index)
    nb = [[] for _ in me.polygons]
    for fs in faces_of.values():
        for a in fs:
            nb[a] += [b_ for b_ in fs if b_ != a]
    area = np.array([p.area for p in me.polygons])
    out = np.zeros(len(me.polygons), bool)
    seen = wall.copy()
    for s in range(len(me.polygons)):
        if seen[s]:
            continue
        comp, stack, touches = [], [s], False
        seen[s] = True
        while stack:
            a = stack.pop()
            comp.append(a)
            for b_ in nb[a]:
                if wall[b_]:
                    touches = True
                elif not seen[b_]:
                    seen[b_] = True
                    stack.append(b_)
        if touches and area[comp].sum() < max_area:
            out[comp] = True
    return out


def behind(me, co, cover, pos, nrm, where, reach):
    """Пиксели where ближе reach к граням cover. Панель на бедре - открытая коробка: сквозь окна видна ткань бедра
    под разными углами, и генератор нарисовал на ней продолжение решётки."""
    from mathutils.bvhtree import BVHTree
    polys = [tuple(p.vertices) for p in me.polygons]
    cov = np.flatnonzero(cover)
    tree = BVHTree.FromPolygons([Vector(p) for p in co], [polys[i] for i in cov])
    vs = co[np.unique(np.concatenate([np.array(polys[i]) for i in cov]))]
    lo, hi = vs.min(0) - reach, vs.max(0) + reach
    ys, xs = np.nonzero(where & np.all((pos > lo) & (pos < hi), -1))
    out = np.zeros(where.shape, bool)
    for y, x in zip(ys, xs):
        p, n = Vector(pos[y, x]), Vector(nrm[y, x])
        out[y, x] = tree.find_nearest(p, reach)[0] is not None
    return out


def bleed_into(img, good, todo, steps=300):
    """Пиксели todo берут средний цвет соседей good, слой за слоем от края пятна."""
    img, good, todo = img.copy(), good.copy(), todo.copy()
    for _ in range(steps):
        if not todo.any():
            break
        acc = np.zeros_like(img)
        cnt = np.zeros(good.shape, np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            cnt += np.roll(np.roll(good, dy, 0), dx, 1)
            acc += np.roll(np.roll(img * good[..., None], dy, 0), dx, 1)
        fill = todo & (cnt > 0)
        if not fill.any():
            break
        img[fill] = acc[fill] / cnt[fill][:, None]
        good |= fill
        todo &= ~fill
    return img


def own_uv(obj, sources, size, margin=0.004, tag='[Tex]', normal=None, angle=60):
    """Своя развёртка (Smart UV Project) и перенос картинок sources (H x W x 4, строками снизу) со старой развёртки
    по тем же граням: точка грани в новой развёртке берёт цвет той же точки в старой. Нужна, когда часть вырезана
    из модели целого персонажа и её развёртка - сотни мелких кусков среди кожи (AtlantisPants: 899 кусков, 9 % текстуры
    4096): уменьшение и мип-уровни смешивают их с соседями. Так же сделано в place_gloves.py и place_head_fitted.py.
    normal - номер картинки в sources, которая карта нормалей в осях развёртки: острова новой развёртки повёрнуты
    и отражены иначе, чем в старой, и наклон нормали (x, y) поворачивается так же, как оси развёртки на этой грани,
    иначе свет на рельефе идёт не с той стороны (AtlantisChest, 29.11.2026; у AtlantisPants без поворота).
    Возвращает картинки size x size и маску пикселей под частью."""
    import bpy
    me = obj.data
    old = me.uv_layers.active.name
    new = me.uv_layers.new(name='OwnUV')
    me.uv_layers.active = new
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(angle), island_margin=margin, area_weight=0.0)
    # плотнее упаковка с поворотом: после Smart UV Project под частью было 26-28 % текстуры
    bpy.ops.uv.select_all(action='SELECT')
    bpy.ops.uv.pack_islands(rotate=True, margin=margin)
    bpy.ops.object.mode_set(mode='OBJECT')
    me.calc_loop_triangles()
    uv_old = np.array([tuple(d.uv) for d in me.uv_layers[old].data])
    uv_new = np.array([tuple(d.uv) for d in me.uv_layers['OwnUV'].data])
    outs = [np.zeros((size, size, 4), np.float32) for _ in sources]
    filled = np.zeros((size, size), bool)
    for lt in me.loop_triangles:
        t = uv_new[list(lt.loops)] * size
        s = uv_old[list(lt.loops)]
        x0, y0 = np.maximum(np.floor(t.min(0)).astype(int) - 1, 0)
        x1, y1 = np.minimum(np.ceil(t.max(0)).astype(int) + 2, size)
        if x1 <= x0 or y1 <= y0:
            continue
        py, px = np.mgrid[y0:y1, x0:x1] + 0.5
        (ax, ay), (bx, by), (cx, cy) = t
        den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(den) < 1e-12:
            continue
        l1 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / den
        l2 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / den
        l3 = 1 - l1 - l2
        # пиксель у края куска берёт цвет ближайшей точки грани: ребро соседней грани закроет его своим
        tol = 1.5 / max(abs(den) ** 0.5, 1.0)
        hit = (l1 >= -tol) & (l2 >= -tol) & (l3 >= -tol) & ~filled[y0:y1, x0:x1]
        if not hit.any():
            continue
        w = np.clip(np.stack([l1[hit], l2[hit], l3[hit]], 1), 0, None)
        w /= w.sum(1, keepdims=True)
        uv = w @ s
        for k, (src, dst) in enumerate(zip(sources, outs)):
            h, wd = src.shape[:2]
            fx = np.clip(uv[:, 0] * wd - 0.5, 0, wd - 1.001)
            fy = np.clip(uv[:, 1] * h - 0.5, 0, h - 1.001)
            ix, iy = fx.astype(int), fy.astype(int)
            dx, dy = (fx - ix)[:, None], (fy - iy)[:, None]
            c = (src[iy, ix] * (1 - dx) * (1 - dy) + src[iy, ix + 1] * dx * (1 - dy) +
                 src[iy + 1, ix] * (1 - dx) * dy + src[iy + 1, ix + 1] * dx * dy)
            if k == normal:
                # оси старой развёртки -> новой на этой грани: A = (новые рёбра) (старые рёбра)^-1, поворот (с отражением)
                # - ближайшая к A ортогональная матрица
                E_old = np.array([s[1] - s[0], s[2] - s[0]]).T
                E_new = np.array([t[1] - t[0], t[2] - t[0]]).T
                if abs(np.linalg.det(E_old)) > 1e-14:
                    U_, _, Vt = np.linalg.svd(E_new @ np.linalg.inv(E_old))
                    xy = (c[:, :2] * 2 - 1) @ (U_ @ Vt).T
                    c = c.copy()
                    c[:, :2] = xy * 0.5 + 0.5
            dst[y0:y1, x0:x1][hit] = c
        filled[y0:y1, x0:x1] |= hit
    me.uv_layers.remove(me.uv_layers[old])
    for dst in outs:
        dst[..., :3] = bleed(dst[..., :3], filled, 12)
        dst[..., 3] = 1.0
    print(f'{tag} own UV: {filled.mean() * 100:.0f} % of the texture {size} under the part')
    return outs, filled


def piece_axis(P, step=0.01):
    """Ось куска по высоте: центр рамки вершин и средний радиус на каждом уровне (через step), сглажено."""
    zs = np.arange(P[:, 2].min(), P[:, 2].max() + step, step)
    cx, cy, rr = [], [], []
    for z in zs:
        m = np.abs(P[:, 2] - z) < step
        if m.sum() < 6:
            cx.append(np.nan), cy.append(np.nan), rr.append(np.nan)
            continue
        q = P[m]
        c = (q[:, :2].min(0) + q[:, :2].max(0)) / 2
        cx.append(c[0]), cy.append(c[1]), rr.append(np.median(np.linalg.norm(q[:, :2] - c, axis=1)))
    out = []
    for a in (cx, cy, rr):
        a = np.array(a)
        good = ~np.isnan(a)
        a = np.interp(np.arange(len(a)), np.flatnonzero(good), a[good])
        k = np.exp(-0.5 * (np.arange(-3, 4) / 1.5) ** 2)
        out.append(np.convolve(np.pad(a, 3, mode='edge'), k / k.sum(), mode='valid'))
    return zs, out


def draw_hexes(img, where, pos, pix_piece, V, poly_piece, me, pieces, hcfg, texel):
    """Мелкие шестигранники на пикселях where (AtlantisPants). Кусок ткани (чулок, поножь, трусы) - почти цилиндр:
    точка пикселя переводится в развёртку цилиндра вокруг оси куска (дуга по окружности среднего радиуса на этой
    высоте, высота), и на ней - сетка шестигранников со стороной cell. Шов сетки - сзади по середине (+Y): у чулка
    и поножи там бирюзовая полоса. Линии сетки светлее ткани в line_gain раз. Возвращает число пикселей линий."""
    s, line, gain = hcfg['cell'], hcfg['line'], hcfg['line_gain']
    h = s * math.sqrt(3) / 2
    n_line = 0
    for name in pieces:
        vid = np.unique(np.concatenate([np.array(p.vertices) for p, pn in zip(me.polygons, poly_piece) if pn == name]))
        zs, (cx, cy, rr) = piece_axis(V[vid])
        ys, xs = np.nonzero(where & (pix_piece == name))
        P = pos[ys, xs]
        z = P[:, 2]
        dx, dy = P[:, 0] - np.interp(z, zs, cx), P[:, 1] - np.interp(z, zs, cy)
        u = np.arctan2(dx, -dy) * np.interp(z, zs, rr)
        v = z
        # ближайший узел треугольной решётки (базис (s, 0) и (s/2, h)) - один из четырёх углов ромба
        fj = v / h
        fi = (u - fj * s / 2) / s
        best = np.full(len(u), np.inf)
        off = np.zeros((len(u), 2))
        for di in (0, 1):
            for dj in (0, 1):
                i, j = np.floor(fi) + di, np.floor(fj) + dj
                ox, oy = u - (i * s + j * s / 2), v - j * h
                d2 = ox * ox + oy * oy
                m = d2 < best
                best[m] = d2[m]
                off[m] = np.stack([ox[m], oy[m]], 1)
        # расстояние до края ячейки (шестигранник Вороного: края - серединные перпендикуляры к 6 соседям)
        dh = np.max(np.abs(np.stack([off[:, 0], off[:, 0] / 2 + off[:, 1] * math.sqrt(3) / 2,
                                     off[:, 0] / 2 - off[:, 1] * math.sqrt(3) / 2], 1)), 1)
        to_edge = s / 2 - dh
        cov = np.clip((line / 2 - to_edge) / texel + 0.5, 0, 1)
        img[ys, xs] *= (1 + (gain - 1) * cov)[:, None]
        n_line += int((cov > 0.5).sum())
    return n_line


def clean(me, co, poly_piece, quality_poly, base, normal, rough, size, cfg, tag='[Tex]', grey_poly=None,
          force_poly=None, plain_poly=None):
    """Чистка текстур части по правилам cfg (place_pants.PARTS[...]['texture']). me - сетка с развёрткой и
    материалами, co - вершины (рисунок узора - по этой форме), poly_piece - имя куска модели у каждой грани,
    quality_poly - грани, помеченные пользователем под цвет качества (там только серая ткань), base/normal/rough -
    пиксели size x size x 4. grey_poly - грани, где серое без пометки может быть (окантовка у края нагрудника SunChest;
    светлое пятно посреди спины - мусор генератора), None - везде. force_poly - {имя класса: грани}: класс пикселей
    этих граней задан, а не по цвету (кроме деталей). plain_poly - грани, которые не детали, даже если в латуни (рисунок
    генератора, который стирается: солнце сбоку изнутри у SunShoes). Возвращает новые (base, normal, rough)."""
    lt_of, w, tri, poly = texel_map(me, size)
    inside = lt_of >= 0
    li = np.maximum(lt_of, 0)
    pid = poly[li]
    npoly = len(me.polygons)
    quality = quality_poly[pid] & inside
    rgb = base[..., :3].copy()
    r, g, b, lum, sat = features(rgb)

    def share(px):
        """Доля пикселей px у каждой грани."""
        tot = np.bincount(pid[inside], minlength=npoly)
        return np.bincount(pid[inside & px], minlength=npoly) / np.maximum(tot, 1)

    # Мелкие детали (латунь, ячейки панелей, провода, решётка наколенников) - тонкие линии в 1-3 пикселя: класс
    # по соседям их стирает. Их пиксели остаются своими, только цвет подтягивается к картинке, а кожа и размытые
    # серые пятна заливаются соседями. Это куски hard и грани с латунью (наколенники)
    brass_px = brass_mask(rgb, cfg, lum_min=True)
    # окошки наколенников (тёмные ячейки и тонкая светлая решётка) - куски граней, со всех сторон окружённые латунью
    brassy = share(brass_px) > cfg['brass_share']
    # hard 'rest' - все куски, кроме ткани и soft_pieces (AtlantisPants: 70 мелких кусков - пластины, пряжки, заклёпки)
    hard_names = cfg['hard']
    if hard_names == 'rest':
        hard_names = [n for n in set(poly_piece) if n not in cfg['fabric_pieces'] and n not in cfg.get('soft_pieces', ())]
    hard_poly = np.isin(poly_piece, hard_names)
    if cfg.get('brassy_hard', True):
        hard_poly |= brassy | enclosed(me, brassy, cfg['window_area'])
    # AtlantisPants (brassy_hard False): пластины на чулке и поноже - грани той же сетки, что ткань. Деталями они
    # красились своим рисунком, а ткань рядом - цветом картинки: на ткани проступали треугольники граней. Серебро
    # там - класс по пикселям, как ткань
    # серые ремни AtlantisPants по цвету - «серебро», но класс у них задан (force_poly), они не детали
    hard_poly &= ~np.isin(poly_piece, cfg.get('soft_pieces', ()))
    if plain_poly is not None:
        hard_poly &= ~plain_poly
    # ткань под панелью на бедре: у панели в сетке два окна, и сквозь них видна ткань, на которую генератор
    # нарисовал продолжение решётки. Чистая ткань там выглядела дырой в панели
    # точка и нормаль ткани в каждом пикселе (по форме co)
    V = np.asarray(co)
    pos = (V[tri[li]] * w[..., None]).sum(2)
    tn = np.cross(V[tri[:, 1]] - V[tri[:, 0]], V[tri[:, 2]] - V[tri[:, 0]])
    area = 0.5 * np.linalg.norm(tn, axis=1).sum()
    tn /= np.maximum(np.linalg.norm(tn, axis=1, keepdims=True), 1e-12)
    nrm = tn[li]
    hard = hard_poly[pid] & inside & ~quality
    panel = np.isin(poly_piece, cfg['panel'])
    near_panel = behind(me, V, panel, pos, nrm, inside & ~hard & ~quality, cfg['behind_reach']) if panel.any() else \
        np.zeros_like(inside)
    hard |= near_panel
    # Ремень под коленом - грани, где коричневого больше половины: тёмно-рыжий ореол вокруг латуни на ткани - не ремень
    leather_px = (r - b > 0.07) & (lum > 0.1) & (lum < 0.34) & ~brass_px
    leather_ok = (share(leather_px) > 0.5)[pid] & inside
    if not cfg.get('leather', True):
        # AtlantisPants: ремней из кожи нет, рыжее (изнанка пояса - кожа модели в тени) - ткань
        leather_ok[:] = False
    leather_patch = None
    if 'leather_thick' in cfg:
        # кожаные накладки SunGloves на ладони и пальцах: край накладки идёт по рисунку, а не по граням (по граням
        # накладка выходила зубчатой). Накладка - тёплые тёмные пиксели пятном толще 2 * leather_thick; тонкие рыжие
        # линии по краям кусков и швам - не накладка, они становятся тканью
        warm = (r - b > 0.03) & (lum > 0.05) & (lum < 0.4) & ~brass_px & inside & ~hard
        leather_patch = opening(warm, cfg['leather_thick'])
        # мелкие пятна (на пальцах со стороны ладони у модели рыжие крапины) - не накладки
        sizes = []
        for comp in components(leather_patch):
            sizes.append(len(comp[0]))
            if len(comp[0]) < cfg['leather_min_px']:
                leather_patch[comp] = False
        sizes.sort(reverse=True)
        print(f'{tag} leather patches: {sum(1 for s in sizes if s >= cfg["leather_min_px"])} kept {sizes[:8]}, '
              f'small dropped {sum(1 for s in sizes if s < cfg["leather_min_px"])}')
        leather_ok = leather_patch
    grey_ok = inside & ~hard & ~quality
    if grey_poly is not None:
        grey_ok &= grey_poly[pid]
    cls = classify(rgb, quality, grey_ok, leather_ok, cfg)
    cls[~inside] = BAD
    soft = inside & ~hard
    if leather_patch is not None:
        cls[soft & leather_patch & (cls == NAVY)] = LEATHER
    # серое на ткани - только полосы толще 2 пикселей: светлые царапины на ткани уходят, а полосы по шву и решётка
    # окошек наколенников остаются (сглаживание класса по соседям стирало тонкую решётку)
    thin = soft & ~quality & (cls == GREY) & ~opening(soft & (cls == GREY), 1)
    cls[thin] = NAVY
    # тёмно-синие пятна на ремне (генератор закрасил ремень тканью) - заливка ремнём
    cls[leather_ok & soft & (b > r)] = BAD
    if 'soft_classes' in cfg:
        # у SunChest вся латунь и медь - на деталях (hard); латунный или рыжий пиксель на ткани - царапина или пятно
        allowed = [CLASS_NAMES.index(n) for n in cfg['soft_classes']]
        cls[soft & (cls >= 0) & ~np.isin(cls, allowed)] = BAD
    if cfg.get('brass_faces_only'):
        # AtlantisPants: серое без цвета в тени ткани (пах, низ трусов) - не серебро. Серебро на ткани - только на гранях,
        # где его больше brass_share (пластины чулка и поножи), остальное заливается соседями
        cls[soft & (cls == BRASS) & ~brassy[pid]] = BAD
    forced = np.full(cls.shape, BAD, np.int8)
    for cname, fp in (force_poly or {}).items():
        # класс, заданный гранями (SunShoes: шнурки - серые и в тени, подошва - коричневая сбоку и чёрная снизу):
        # по цвету тень шнурка - ткань, а подошва модели серо-оливковая
        forced[soft & fp[pid]] = CLASS_NAMES.index(cname)
    if cfg.get('force_fill'):
        # AtlantisGloves: пиксели другого класса на грани с заданным классом (ткань пятнами на серебряной пластине пальца)
        # берут яркость соседей своего класса, иначе остались бы пятнами другой яркости
        cls[(forced >= 0) & (cls != forced)] = BAD
        cls[(forced >= 0) & (cls >= 0)] = forced[(forced >= 0) & (cls >= 0)]
    else:
        cls[forced >= 0] = forced[forced >= 0]
    cls, lum_f, n_bad, n_left = inpaint(cls, lum, soft)
    cls[forced >= 0] = forced[forced >= 0]
    print(f'{tag} texture: {int(inside.sum())} px under the part (details {int(hard.sum())}), '
          f'repainted spots on cloth {n_bad} px, left {n_left}')

    out = np.zeros_like(rgb)
    for k, name in enumerate(CLASS_NAMES):
        m = soft & (cls == k)
        if not m.any():
            continue
        ref = np.array(cfg['palette'][name], np.float32)
        sigma, lo, hi = cfg['shade'][name]
        lm = lum_f.copy()
        med = float(np.median(lm[m]))
        lm = np.clip(lm, med * lo, med * hi)  # царапины и пятна ярче и темнее предела срезаются
        sh = masked_blur(lm, m, sigma) / med
        out[m] = ref * sh[m][:, None]
        print(f'{tag}   {name}: {int(m.sum())} px ({m.sum() / inside.sum() * 100:.0f} %), model median luma {med:.3f}')

    # детали: кожа и серые размытые пятна (у панелей генератор закрасил ячейки серым) - заливка соседями
    skin = skin_mask(rgb, cfg)
    # серое пятно - крупное: тонкие светлые линии решётки панелей и наколенников остаются (открытие на 2 пикселя)
    # (у панели на ткани серое - полоса по шву, она остаётся)
    # У AtlantisPants (grey_blobs False) детали - серебро, светлое без цвета: это не пятна
    blob = opening((sat < 0.12) & (lum > 0.38) & hard & ~near_panel, 2) if cfg.get('grey_blobs', True) else \
        np.zeros_like(hard)
    hard_bad = hard & (skin | blob)
    hc = rgb.copy()
    # detail_classes - какие классы деталей тянутся к цвету картинки. AtlantisPants: без ткани - «ткань» на деталях там
    # тени между пластинами, к бирюзово-зелёному они светлели и зеленели
    for k, name in [(k, n) for k, n in ((BRASS, 'brass'), (NAVY, 'fabric'), (COPPER, 'copper'))
                    if n in cfg.get('detail_classes', ('brass', 'fabric', 'copper'))]:
        m = hard & ~hard_bad & (cls == k) if k != NAVY else hard & ~hard_bad & ~brass_px & (cls != COPPER)
        if m.any():
            # наполовину к цвету картинки: полный сдвиг белил латунь (у модели она темнее и рыжее)
            gain = np.sqrt(np.array(cfg['palette'][name], np.float32) / np.median(rgb[m], 0))
            hc[m] = rgb[m] * gain
    if cfg.get('detail_neutral'):
        # AtlantisPants: детали - серебро, кроме света. Цвет - серебро картинки, яркость - пикселя модели (тени, фаски,
        # заклёпки остаются), но не светлее белого
        m = hard & ~hard_bad & (cls != COPPER)
        ref = np.array(cfg['palette']['brass'], np.float32)
        hc[m] = np.clip(lum[m, None] / float(ref @ np.array([0.299, 0.587, 0.114])) * ref, 0, 1)
    good = hard & ~hard_bad
    hc = bleed_into(hc, good, hard_bad)
    out[hard] = hc[hard]
    print(f'{tag}   details: {int(hard.sum())} px, repainted spots {int(hard_bad.sum())} px')

    texel = math.sqrt(area / max(inside.sum(), 1))  # размер пикселя на поверхности
    if 'hex' in cfg:
        # AtlantisPants: мелкие шестигранники по ткани вместо солнц
        where = soft & (cls == NAVY) & np.isin(poly_piece, cfg['fabric_pieces'])[pid]
        n_hex = draw_hexes(out, where, pos, poly_piece[pid], V, poly_piece, me, cfg['fabric_pieces'], cfg['hex'], texel)
        print(f'{tag}   hexes: {n_hex} px of lines, cell {cfg["hex"]["cell"] * 1000:.1f} mm, texel {texel * 1000:.2f} mm')
        return finish(base, normal, rough, out, soft, inside, cls, hard, hard_bad, quality)
    # узор солнц на ткани (не на латуни и проводах)
    fabric_tris = np.isin(poly_piece[poly], cfg['fabric_pieces']) & ~quality_poly[poly]
    centers, cn = poisson_points(V, tri[fabric_tris], cfg['sun_spacing'])
    # солнц нет у латуни: окошки наколенников - тёмные ячейки, это не ткань. Грани ближе SUN_CLEAR к граням,
    # где латуни больше четверти
    pc = np.array([tuple(p.center) for p in me.polygons])
    brassy = np.flatnonzero(brassy)
    kd = KDTree(len(brassy))
    for k_, i_ in enumerate(brassy):
        kd.insert(pc[i_], k_)
    kd.balance()
    near_brass = np.array([kd.find(Vector(p))[2] < cfg['sun_clear'] if len(brassy) else False for p in pc])
    where = soft & (cls == NAVY) & ~near_brass[pid]
    n_sun = draw_suns(out, where, pos, nrm, centers, cn, cfg['sun_radius'], cfg['palette']['sun'], cfg['sun_alpha'],
                      texel * 0.75)
    print(f'{tag}   suns: {len(centers)} on the fabric, {n_sun} px, texel {texel * 1000:.2f} mm')
    return finish(base, normal, rough, out, soft, inside, cls, hard, hard_bad, quality)


def finish(base, normal, rough, out, soft, inside, cls, hard, hard_bad, quality):
    """Край классов без ступенек, цвет за край кусков, сглаженные нормали и шероховатость ткани."""
    out = np.where(soft[..., None], masked_blur(out, soft, 0.6), out)  # край классов ткани без ступенек
    res = base.copy()
    res[..., :3] = np.clip(bleed(out, inside, 12), 0, 1)

    # нормали и шероховатость ткани: царапины и старый рисунок узора убираются сглаживанием
    nm = normal.copy()
    fab = soft & (cls == NAVY)
    nm[..., :3] = np.where(fab[..., None], masked_blur(normal[..., :3], fab, 2.5), normal[..., :3])
    ro = rough.copy()
    ro[..., :3] = np.where(fab[..., None], masked_blur(rough[..., :3], fab, 4.0), rough[..., :3])
    DEBUG.update(cls=cls, hard=hard, hard_bad=hard_bad, inside=inside, quality=quality)
    return res, nm, ro


def face_mask(me, faces, size, gutter=8):
    """Маска цвета качества по граням faces (0..1, size x size строками снизу). Край - по краю граней: у штанов
    Культа Солнца грани под цвет качества - сами повязки и обмотки. Маска продлена в пустоту развёртки на gutter
    пикселей (мип-уровни смешивают соседей, иначе край полосы темнел бы)."""
    lt_of, _, _, poly = texel_map(me, size)
    inside = lt_of >= 0
    m = np.where(inside, faces[poly[np.maximum(lt_of, 0)]], False).astype(np.float32)
    good = inside.copy()
    for _ in range(gutter):
        acc = np.zeros_like(m)
        cnt = np.zeros_like(m)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            cnt += np.roll(np.roll(good, dy, 0), dx, 1)
            acc += np.roll(np.roll(m * good, dy, 0), dx, 1)
        fill = ~good & (cnt > 0)
        m[fill] = acc[fill] / cnt[fill]
        good |= fill
    print(f'[Tex] quality mask: {int((m > 0.5).sum())} px ({(m > 0.5).mean() * 100:.1f} % of texture)')
    return m
