"""
Генератор высокодетализированных PBR-текстур, AlphaClip-растительности и панорамного неба
для базы AQUA WASTES. Работает в Blender Python (numpy + bpy.data.images).
"""
import math
import os
import bpy
import numpy as np


def _value_noise(h, w, sy, sx=None, seed=1):
    if sx is None:
        sx = sy
    rng = np.random.default_rng(seed)
    gh = max(2, int(sy))
    gw = max(2, int(sx))
    grid = rng.random((gh, gw), dtype=np.float32)
    ys = np.linspace(0, gh, h, endpoint=False)
    xs = np.linspace(0, gw, w, endpoint=False)
    y0 = np.floor(ys).astype(np.int32) % gh
    x0 = np.floor(xs).astype(np.int32) % gw
    y1 = (y0 + 1) % gh
    x1 = (x0 + 1) % gw
    fy = (ys - np.floor(ys)).astype(np.float32)[:, None]
    fx = (xs - np.floor(xs)).astype(np.float32)[None, :]
    fy = fy * fy * (3.0 - 2.0 * fy)
    fx = fx * fx * (3.0 - 2.0 * fx)
    c00 = grid[y0[:, None], x0[None, :]]
    c10 = grid[y0[:, None], x1[None, :]]
    c01 = grid[y1[:, None], x0[None, :]]
    c11 = grid[y1[:, None], x1[None, :]]
    return (c00 * (1 - fx) + c10 * fx) * (1 - fy) + (c01 * (1 - fx) + c11 * fx) * fy


def _fbm(h, w, base_scale, octaves, seed, aspect_x=1.0):
    acc = np.zeros((h, w), dtype=np.float32)
    amp = 1.0
    norm = 0.0
    for i in range(octaves):
        sc = base_scale * (2 ** i)
        acc += _value_noise(h, w, sc, sc * aspect_x, seed + i * 19) * amp
        norm += amp
        amp *= 0.5
    return acc / norm


def _height_to_normal(height, strength=2.4):
    dx = np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)
    dy = np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)
    nx = -dx * strength
    ny = -dy * strength
    nz = np.ones_like(height)
    length = np.sqrt(nx * nx + ny * ny + nz * nz) + 1e-6
    rgb = np.stack([nx / length * 0.5 + 0.5, ny / length * 0.5 + 0.5, nz / length * 0.5 + 0.5], axis=-1)
    return np.clip(rgb, 0.0, 1.0)


def _save_png(path, rgb_or_rgba, colorspace):
    h, w, c = rgb_or_rgba.shape
    if c == 3:
        rgba = np.ones((h, w, 4), dtype=np.float32)
        rgba[..., :3] = rgb_or_rgba
    else:
        rgba = rgb_or_rgba
    rgba = np.clip(rgba, 0.0, 1.0).astype(np.float32)
    img = bpy.data.images.new(os.path.basename(path), w, h, alpha=(c == 4))
    img.colorspace_settings.name = colorspace
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = path
    img.file_format = 'PNG'
    img.save()
    bpy.data.images.remove(img)


def _save_pbr_set(out_dir, name, albedo, height, metallic, smoothness, normal_strength=2.4, alpha=None):
    if alpha is not None:
        rgba = np.zeros((albedo.shape[0], albedo.shape[1], 4), dtype=np.float32)
        rgba[..., :3] = albedo
        rgba[..., 3] = alpha
        _save_png(os.path.join(out_dir, f'{name}.png'), rgba, 'sRGB')
    else:
        _save_png(os.path.join(out_dir, f'{name}.png'), albedo, 'sRGB')
    normal = _height_to_normal(height, normal_strength)
    _save_png(os.path.join(out_dir, f'{name}_normal.png'), normal, 'Non-Color')
    ms = np.zeros((albedo.shape[0], albedo.shape[1], 4), dtype=np.float32)
    ms[..., 0] = metallic
    ms[..., 1] = metallic
    ms[..., 2] = metallic
    ms[..., 3] = smoothness
    _save_png(os.path.join(out_dir, f'{name}_metallic_smoothness.png'), ms, 'Non-Color')


def _make_wood(h, w, base_col, dark_col, planks, seed):
    y = np.linspace(0, 1, h, endpoint=False)[:, None]
    # Длинные продольные волокна по X, чёткие швы досок по Y (без «камуфляжных» клякс)
    streak = _fbm(h, w, 10, 4, seed, aspect_x=0.18)
    fine = _fbm(h, w, 40, 3, seed + 101, aspect_x=0.25)
    plank_id = np.floor(y * planks)
    plank_shift = ((plank_id * 0.6180339) % 1.0)
    grain = np.sin((y * planks * 26.0 + streak * 1.8 + plank_shift * 5.0) * np.pi) * 0.5 + 0.5
    grain = grain * 0.42 + fine * 0.43 + streak * 0.15

    plank_frac = (y * planks) % 1.0
    seam = np.exp(-((np.minimum(plank_frac, 1.0 - plank_frac)) * 70.0) ** 2)
    plank_tint = (0.86 + 0.24 * plank_shift)

    albedo = np.zeros((h, w, 3), dtype=np.float32)
    for c in range(3):
        albedo[..., c] = (dark_col[c] + (base_col[c] - dark_col[c]) * grain) * plank_tint
        albedo[..., c] *= (1.0 - 0.62 * seam)

    weather = np.clip((streak - 0.64) * 1.2, 0.0, 0.14)[..., None]
    albedo = np.clip(albedo * (1.0 - weather) + np.array([0.74, 0.67, 0.56]) * weather, 0.0, 1.0)
    height = grain * 0.30 - seam * 0.80
    metallic = np.zeros((h, w), dtype=np.float32)
    smoothness = np.clip(0.14 + grain * 0.14 - seam * 0.10, 0.04, 0.36)
    return albedo, height, metallic, smoothness


def _make_galv_and_rust(h, w, seed):
    # Крыша мастерской и катер: полосы оцинковки и потёки ржавчины по гофролисту
    x = np.linspace(0, 1, w, endpoint=False)[None, :]
    n1 = _fbm(h, w, 6, 4, seed, aspect_x=0.45)
    n2 = _fbm(h, w, 24, 3, seed + 51)
    corr = np.sin(x * 32.0 * np.pi) * 0.5 + 0.5

    sheet_id = np.floor(x * 6.0)
    sheet_rust = ((sheet_id * 0.7548 + 0.2) % 1.0) > 0.42
    rust_mask = np.clip((n1 * 0.72 + n2 * 0.40 - (0.34 if True else 0.55) - (~sheet_rust) * 0.22) * 3.0, 0.0, 1.0)

    zinc = np.array([0.52, 0.56, 0.58], dtype=np.float32) * (0.85 + 0.25 * n2[..., None])
    rust_a = np.array([0.55, 0.24, 0.11], dtype=np.float32)
    rust_b = np.array([0.33, 0.14, 0.07], dtype=np.float32)
    rust_col = rust_b[None, None, :] + (rust_a - rust_b)[None, None, :] * n2[..., None]

    albedo = zinc * (1.0 - rust_mask[..., None]) + rust_col * rust_mask[..., None]
    albedo *= (0.88 + 0.14 * corr[..., None])
    height = corr * 0.65 + (1.0 - rust_mask) * 0.12 + n2 * 0.14
    metallic = np.clip(0.82 * (1.0 - rust_mask * 0.82), 0.10, 0.88)
    smoothness = np.clip(0.46 * (1.0 - rust_mask * 0.72) + n2 * 0.08, 0.08, 0.58)
    return albedo, height, metallic, smoothness


def _make_container_rust(h, w, seed):
    # Тёплый терракотово-оранжевый морской контейнер с потёртостями и тёмными рёбрами
    y = np.linspace(0, 1, h, endpoint=False)[:, None]
    x = np.linspace(0, 1, w, endpoint=False)[None, :]
    n1 = _fbm(h, w, 7, 4, seed, aspect_x=0.6)
    n2 = _fbm(h, w, 28, 3, seed + 17)
    rib = np.sin(x * 36.0 * np.pi) * 0.5 + 0.5

    paint = np.array([0.66, 0.29, 0.15], dtype=np.float32) * (0.86 + 0.22 * n2[..., None])
    dark_rust = np.array([0.29, 0.13, 0.08], dtype=np.float32)
    rust_spots = np.clip((n1 * 0.75 + n2 * 0.35 - 0.56) * 2.6, 0.0, 1.0)
    # Вертикальные подтёки ржавчины от верхнего края контейнера
    edge_wear = np.clip((1.0 - y - 0.80) * 3.0 * n1, 0.0, 0.7)
    wear = np.clip(np.maximum(rust_spots, edge_wear), 0.0, 1.0)

    albedo = paint * (1.0 - wear[..., None]) + dark_rust[None, None, :] * wear[..., None]
    albedo *= (0.86 + 0.16 * rib[..., None])

    height = rib * 0.58 + n2 * 0.18 - wear * 0.14
    metallic = np.clip(0.18 * (1.0 - wear * 0.60), 0.05, 0.28)
    smoothness = np.clip(0.28 * (1.0 - wear * 0.60) + 0.06 * n2, 0.08, 0.40)
    return albedo, height, metallic, smoothness


def _make_crimson_cloth(h, w, seed):
    y = np.linspace(0, 1, h, endpoint=False)[:, None]
    x = np.linspace(0, 1, w, endpoint=False)[None, :]
    weave = (np.sin(x * 160.0 * np.pi) * np.sin(y * 160.0 * np.pi)) * 0.5 + 0.5
    wear = _fbm(h, w, 6, 4, seed)

    # Красный тент с аккуратной светлой заплаткой и тёмным швом как на концепте #1
    patch1 = ((x > 0.20) & (x < 0.46) & (y > 0.34) & (y < 0.62)).astype(np.float32)
    patch1_border = (((x > 0.19) & (x < 0.47) & (y > 0.33) & (y < 0.63)).astype(np.float32)) - patch1
    patch2 = ((x > 0.60) & (x < 0.86) & (y > 0.14) & (y < 0.42)).astype(np.float32)

    base = np.array([0.74, 0.22, 0.16], dtype=np.float32)
    p1_col = np.array([0.88, 0.50, 0.34], dtype=np.float32)
    p2_col = np.array([0.55, 0.16, 0.13], dtype=np.float32)
    albedo = np.broadcast_to(base, (h, w, 3)).copy()
    albedo = albedo * (1.0 - patch1[..., None]) + p1_col * patch1[..., None]
    albedo = albedo * (1.0 - patch2[..., None]) + p2_col * patch2[..., None]
    albedo *= (1.0 - 0.35 * patch1_border[..., None])
    albedo *= (0.88 + 0.16 * wear[..., None] + 0.05 * weave[..., None])

    dust = np.clip((wear - 0.68) * 1.6, 0.0, 0.20)[..., None]
    albedo = albedo * (1.0 - dust) + np.array([0.78, 0.68, 0.54]) * dust
    height = weave * 0.18 + wear * 0.22 + (patch1 + patch2) * 0.14 + patch1_border * 0.25
    metallic = np.zeros((h, w), dtype=np.float32)
    smoothness = np.full((h, w), 0.14, dtype=np.float32)
    return albedo, height, metallic, smoothness


def _make_copper_brass(h, w, seed):
    n = _fbm(h, w, 10, 4, seed)
    patina = np.clip((n - 0.62) * 2.8, 0.0, 0.48)
    copper = np.array([0.78, 0.45, 0.25], dtype=np.float32)
    verdigris = np.array([0.24, 0.54, 0.46], dtype=np.float32)
    albedo = copper[None, None, :] * (0.84 + 0.24 * n[..., None])
    albedo = albedo * (1.0 - patina[..., None]) + verdigris[None, None, :] * patina[..., None]
    height = n * 0.32
    metallic = np.clip(0.88 * (1.0 - patina * 0.70), 0.24, 0.92)
    smoothness = np.clip(0.62 * (1.0 - patina * 0.60), 0.18, 0.76)
    return albedo, height, metallic, smoothness


def _make_solar_tech(h, w, seed):
    y = np.linspace(0, 1, h, endpoint=False)[:, None]
    x = np.linspace(0, 1, w, endpoint=False)[None, :]
    gx = (x * 6.0) % 1.0
    gy = (y * 10.0) % 1.0
    grid = ((gx < 0.04) | (gx > 0.96) | (gy < 0.04) | (gy > 0.96)).astype(np.float32)
    fine_bus = ((x * 42.0) % 1.0) < 0.05
    n = _fbm(h, w, 12, 3, seed)

    cell_col = np.array([0.07, 0.16, 0.32], dtype=np.float32) * (0.88 + 0.24 * n[..., None])
    silver = np.array([0.76, 0.80, 0.84], dtype=np.float32)
    albedo = cell_col * (1.0 - grid[..., None]) + silver * grid[..., None]
    albedo = np.where(fine_bus[..., None] & (grid[..., None] < 0.5), albedo * 0.68 + silver * 0.32, albedo)
    height = 0.25 * (1.0 - grid) + 0.12 * n
    metallic = np.clip(0.35 + 0.55 * grid, 0.25, 0.90)
    smoothness = np.clip(0.80 - 0.15 * grid - 0.08 * n, 0.40, 0.88)
    return albedo, height, metallic, smoothness


def _make_blueprint_board(h, w, seed):
    # Деревянный пробковый щит в рамке с реальными чертежами катера и карабина, заметками и скрепками
    n = _fbm(h, w, 16, 3, seed)
    albedo = np.broadcast_to(np.array([0.46, 0.34, 0.22], dtype=np.float32), (h, w, 3)).copy()
    albedo *= (0.88 + 0.20 * n[..., None])
    height = n * 0.25

    # Деревянная рама по краям
    albedo[:24, :] *= 0.65
    albedo[-24:, :] *= 0.65
    albedo[:, :24] *= 0.65
    albedo[:, -24:] *= 0.65

    # Главная синька слева: тонкая сетка + чертёж корпуса катера (сверху) и карабина (снизу)
    bx0, bx1, by0, by1 = 42, 298, 72, 440
    bp = np.broadcast_to(np.array([0.11, 0.29, 0.50], dtype=np.float32), (by1 - by0, bx1 - bx0, 3)).copy()
    for yy in range(0, bp.shape[0], 22):
        bp[yy, :] = [0.20, 0.44, 0.68]
    for xx in range(0, bp.shape[1], 22):
        bp[:, xx] = [0.20, 0.44, 0.68]

    def bp_line(x0, y0, x1, y1, col=(0.86, 0.95, 1.0), thick=2):
        steps = max(2, int(max(abs(x1 - x0), abs(y1 - y0)) * 2))
        for s in range(steps + 1):
            t = s / steps
            px = int(round(x0 + (x1 - x0) * t))
            py = int(round(y0 + (y1 - y0) * t))
            bp[max(0, py - thick):min(bp.shape[0], py + thick + 1), max(0, px - thick):min(bp.shape[1], px + thick + 1)] = col

    # Рамка чертежа
    bp_line(10, 10, 245, 10, thick=1)
    bp_line(10, 358, 245, 358, thick=1)
    bp_line(10, 10, 10, 358, thick=1)
    bp_line(245, 10, 245, 358, thick=1)

    # Чертёж катера (верхняя половина синьки — в y ближе к 220..330 т.к. y=0 внизу)
    bp_line(30, 248, 175, 248, thick=2)   # ватерлиния
    bp_line(35, 224, 195, 224, thick=2)   # киль
    bp_line(195, 224, 225, 266, thick=2)  # нос
    bp_line(35, 224, 35, 266, thick=2)    # корма
    bp_line(35, 266, 225, 266, thick=2)   # планширь
    bp_line(58, 266, 58, 304, thick=2)    # рубка
    bp_line(58, 304, 104, 304, thick=2)
    bp_line(104, 304, 110, 266, thick=2)
    bp_line(92, 304, 92, 336, thick=1)    # мачта

    # Чертёж карабина (нижняя половина y=70..165)
    bp_line(28, 118, 226, 118, thick=2)   # ствол и рама
    bp_line(28, 118, 24, 88, thick=2)     # приклад
    bp_line(24, 88, 66, 102, thick=2)
    bp_line(66, 102, 148, 102, thick=2)   # цевьё
    bp_line(110, 102, 122, 64, thick=2)   # магазин
    bp_line(122, 64, 134, 66, thick=2)
    bp_line(134, 66, 126, 102, thick=2)
    bp_line(72, 118, 106, 134, thick=2)   # прицел
    albedo[by0:by1, bx0:bx1] = bp
    height[by0:by1, bx0:bx1] = 0.45

    # Светлая бумага справа с текстовыми строками и схемой механизма
    px0, px1, py0, py1 = 316, 468, 175, 438
    albedo[py0:py1, px0:px1] = np.array([0.87, 0.81, 0.65], dtype=np.float32) * (0.92 + 0.12 * n[py0:py1, px0:px1, None])
    for row in range(py0 + 35, py1 - 80, 24):
        albedo[row:row + 4, px0 + 18:px1 - 24] = [0.24, 0.23, 0.21]
    # Небольшая круглая схема вверху листа
    yy_p, xx_p = np.mgrid[py1 - 65:py1 - 15, px0 + 45:px0 + 95]
    circ = np.abs(np.sqrt((xx_p - (px0 + 70)) ** 2 + (yy_p - (py1 - 40)) ** 2) - 18) < 2.2
    albedo[py1 - 65:py1 - 15, px0 + 45:px0 + 95][circ] = [0.20, 0.25, 0.35]
    height[py0:py1, px0:px1] = 0.50

    # Жёлтый стикер внизу справа и красные кнопки-гвоздики
    albedo[58:145, 342:445] = [0.92, 0.78, 0.34]
    albedo[by1 - 16:by1 - 4, bx0 + 16:bx0 + 28] = [0.85, 0.20, 0.16]
    albedo[by1 - 16:by1 - 4, bx1 - 28:bx1 - 16] = [0.85, 0.20, 0.16]
    albedo[py1 - 16:py1 - 4, px0 + 68:px0 + 80] = [0.85, 0.20, 0.16]

    metallic = np.zeros((h, w), dtype=np.float32)
    smoothness = np.full((h, w), 0.16, dtype=np.float32)
    return albedo, height, metallic, smoothness


def _make_bougainvillea(h, w, seed):
    # Воздушные ветки тёмно-зелёных листьев + грозди ярких фуксийно-розовых цветков на прозрачном фоне
    rng = np.random.default_rng(seed)
    ys, xs = np.mgrid[0:h, 0:w].astype(np.float32)
    yy = ys / h
    xx = xs / w
    alpha = np.zeros((h, w), dtype=np.float32)
    albedo = np.zeros((h, w, 3), dtype=np.float32)
    height = np.zeros((h, w), dtype=np.float32)

    # Тонкие коричневые стебли ветки
    stem = np.abs((xx - 0.5) * 0.75 + (yy - 0.5) * 0.55) < 0.012
    albedo[stem] = [0.28, 0.19, 0.12]
    alpha[stem] = 1.0

    # Зелёные листья вокруг диагональной ветки
    for _ in range(92):
        t = rng.uniform(0.08, 0.92)
        cx = np.clip(0.14 + t * 0.72 + rng.normal(0, 0.11), 0.12, 0.88)
        cy = np.clip(0.86 - t * 0.72 + rng.normal(0, 0.11), 0.12, 0.88)
        ang = rng.uniform(0, math.pi)
        ca, sa = math.cos(ang), math.sin(ang)
        dx, dy = xx - cx, yy - cy
        u = dx * ca + dy * sa
        v = -dx * sa + dy * ca
        d = (u / 0.056) ** 2 + (v / 0.032) ** 2
        m = d < 1.0
        shade = 0.76 + 0.44 * np.clip(u / 0.056 * 0.5 + 0.5, 0.0, 1.0)
        leaf_col = np.stack([0.13 * shade, (0.39 + rng.uniform(-0.06, 0.08)) * shade, 0.12 * shade], axis=-1)
        albedo[m] = leaf_col[m]
        alpha[m] = 1.0
        height[m] = 0.4 + 0.2 * (1.0 - d[m])

    # Десятки мелких 3-лепестковых цветков бугенвиллии поверх листьев вдоль ветки
    for _ in range(110):
        t = rng.uniform(0.08, 0.92)
        fx = np.clip(0.14 + t * 0.72 + rng.normal(0, 0.10), 0.12, 0.88)
        fy = np.clip(0.86 - t * 0.72 + rng.normal(0, 0.10), 0.12, 0.88)
        r = rng.uniform(0.022, 0.038)
        rot = rng.uniform(0, 2.0 * math.pi)
        dx, dy = xx - fx, yy - fy
        ang = np.arctan2(dy, dx) + rot
        rad = np.sqrt(dx * dx + dy * dy)
        petal = rad < r * (0.72 + 0.34 * np.cos(ang * 3.0))
        core = rad < (r * 0.22)
        c_bright = rng.uniform(0.76, 1.0)
        col = np.array([0.93 * c_bright, 0.18 * c_bright, 0.50 * c_bright], dtype=np.float32)
        albedo[petal] = col
        albedo[core] = [0.98, 0.90, 0.72]
        alpha[petal] = 1.0
        height[petal] = 0.75

    metallic = np.zeros((h, w), dtype=np.float32)
    smoothness = np.full((h, w), 0.22, dtype=np.float32)
    return albedo, height, metallic, smoothness, alpha


def _make_foliage_fern(h, w, seed):
    # Веер резных листьев тропического папоротника для опушки и руин
    ys, xs = np.mgrid[0:h, 0:w].astype(np.float32)
    xx = xs / w
    yy = ys / h
    alpha = np.zeros((h, w), dtype=np.float32)
    albedo = np.zeros((h, w, 3), dtype=np.float32)
    height = np.zeros((h, w), dtype=np.float32)

    fronds = [
        (0.50, 0.04, 0.50, 0.92, 0.17, (0.28, 0.60, 0.20)),
        (0.50, 0.04, 0.24, 0.84, 0.15, (0.23, 0.54, 0.18)),
        (0.50, 0.04, 0.76, 0.84, 0.15, (0.30, 0.62, 0.22)),
        (0.50, 0.04, 0.11, 0.65, 0.13, (0.20, 0.49, 0.17)),
        (0.50, 0.04, 0.89, 0.65, 0.13, (0.32, 0.64, 0.21)),
    ]
    for x0, y0, x1, y1, width, base_col in fronds:
        vx, vy = x1 - x0, y1 - y0
        length = math.hypot(vx, vy)
        ux, uy = vx / length, vy / length
        px, py = -uy, ux
        dx, dy = xx - x0, yy - y0
        t = (dx * ux + dy * uy) / length
        s = np.abs(dx * px + dy * py)
        # Зубцы-листочки папоротника вдоль центрального стебля
        taper = np.sin(np.clip(t, 0.0, 1.0) * math.pi) * (0.65 + 0.35 * np.abs(np.sin(t * 28.0)))
        inside = (t > 0.02) & (t < 0.99) & (s < width * taper)
        tip = np.clip(t, 0.0, 1.0)
        for c in range(3):
            col = base_col[c] * (0.70 + 0.52 * tip)
            albedo[inside, c] = col[inside]
        spine = (t > 0.0) & (t < 0.94) & (s < 0.008)
        albedo[spine] = [0.28, 0.44, 0.18]
        alpha[inside | spine] = 1.0
        height[inside] = 0.55

    metallic = np.zeros((h, w), dtype=np.float32)
    smoothness = np.full((h, w), 0.24, dtype=np.float32)
    return albedo, height, metallic, smoothness, alpha


def _make_thatch(h, w, seed):
    # Пальмовая солома крыши с длинной пушистой бахромой вдоль нижнего края (y < 0.38)
    y = np.linspace(0, 1, h, endpoint=False)[:, None]
    x = np.linspace(0, 1, w, endpoint=False)[None, :]
    straw = _value_noise(h, w, 12, 180, seed)
    fine = _value_noise(h, w, 24, 340, seed + 19)
    n = _fbm(h, w, 8, 3, seed + 37)

    val = straw * 0.58 + fine * 0.42
    c_light = np.array([0.74, 0.62, 0.34], dtype=np.float32)
    c_dark = np.array([0.44, 0.35, 0.17], dtype=np.float32)
    albedo = c_dark[None, None, :] + (c_light - c_dark)[None, None, :] * val[..., None]
    albedo *= (0.85 + 0.25 * n[..., None])

    # Рваный край свисающих пучков соломы внизу текстуры (y от 0 до 0.38)
    cut_line = 0.06 + straw * 0.24 + fine * 0.10
    alpha = (y > cut_line).astype(np.float32)
    height = val * 0.65
    metallic = np.zeros((h, w), dtype=np.float32)
    smoothness = np.full((h, w), 0.10, dtype=np.float32)
    return albedo, height, metallic, smoothness, alpha


def _make_tropic_sky(out_dir, w=2048, h=1024, seed=17):
    # Панорамный Skybox: сочное синее небо уже на 10-25° над горизонтом + органичные FBM кучевые облака без круговых колец
    y = np.linspace(0, 1, h, endpoint=False)[:, None]
    x = np.linspace(0, 1, w, endpoint=False)[None, :]

    elev = np.clip((y - 0.5) * 2.0, 0.0, 1.0)
    # Ужимаем переход горизонт->синева в нижние ~32° (elev 0..0.36), чтобы игровая камера всегда видела глубокое синее небо
    sky_t = np.clip(elev / 0.36, 0.0, 1.0)
    horizon = np.array([0.62, 0.86, 0.94], dtype=np.float32)
    mid_sky = np.array([0.22, 0.58, 0.90], dtype=np.float32)
    zenith = np.array([0.08, 0.32, 0.74], dtype=np.float32)
    sea_under = np.array([0.36, 0.68, 0.78], dtype=np.float32)

    lower = horizon[None, None, :] * (1.0 - sky_t[..., None]) + mid_sky[None, None, :] * sky_t[..., None]
    sky_grad = lower * (1.0 - sky_t[..., None] ** 1.4) + zenith[None, None, :] * (sky_t[..., None] ** 1.4)

    under_t = np.clip((0.5 - y) * 3.0, 0.0, 1.0)
    under_grad = horizon[None, None, :] * (1.0 - under_t[..., None]) + sea_under[None, None, :] * under_t[..., None]
    sky = np.where((y >= 0.5)[..., None], sky_grad, under_grad)

    # Органичные кучевые гряды и высокая башня облаков в зоне v = 0.51..0.68 (2°..32° высоты) без резких кругов
    macro = _fbm(h, w, 6, 4, seed + 41, aspect_x=2.2)
    billows = _fbm(h, w, 14, 5, seed + 71, aspect_x=2.4)
    micro = _fbm(h, w, 34, 4, seed + 109, aspect_x=2.4)

    # Азимутальные пики облачных гряд (две мощные кучевые гряды в направлении пирса и справа/слева)
    tower_profile = (
        0.55 * np.exp(-((np.sin((x - 0.22) * math.pi) / 0.22) ** 2))
        + 0.95 * np.exp(-((np.sin((x - 0.50) * math.pi) / 0.20) ** 2))
        + 0.72 * np.exp(-((np.sin((x - 0.78) * math.pi) / 0.24) ** 2))
    )
    cloud_top_v = 0.555 + 0.145 * tower_profile + 0.080 * (macro - 0.42)
    vert_envelope = np.clip((y - 0.504) * 58.0, 0.0, 1.0) * np.clip((cloud_top_v - y) / 0.095, 0.0, 1.0)

    shape = vert_envelope * (0.58 + 0.65 * billows + 0.25 * micro)
    cloud_alpha = np.clip((shape - 0.34) * 3.8, 0.0, 1.0) * np.clip((y - 0.503) * 60.0, 0.0, 1.0)

    # Объёмная подсветка сверху и голубоватые тени снизу
    height_in_cloud = np.clip((y - 0.508) / (cloud_top_v - 0.505 + 1e-4), 0.0, 1.0)
    lit = np.clip(height_in_cloud * 0.78 + (billows - 0.45) * 0.45 + 0.18, 0.08, 1.0)
    cloud_top_col = np.array([1.0, 0.99, 0.97], dtype=np.float32)
    cloud_bot_col = np.array([0.44, 0.64, 0.82], dtype=np.float32)
    cloud_col = cloud_bot_col[None, None, :] + (cloud_top_col - cloud_bot_col)[None, None, :] * lit[..., None]

    haze = np.exp(-(elev / 0.025) ** 2) * 0.22
    sky = sky * (1.0 - cloud_alpha[..., None]) + cloud_col * cloud_alpha[..., None]
    sky = sky * (1.0 - haze[..., None]) + horizon[None, None, :] * haze[..., None]
    _save_png(os.path.join(out_dir, 'BaseTropicSky.png'), sky, 'sRGB')


def _make_props_atlas(h, w, seed):
    albedo = np.zeros((h, w, 3), dtype=np.float32)
    height = np.zeros((h, w), dtype=np.float32)
    metallic = np.zeros((h, w), dtype=np.float32)
    smoothness = np.full((h, w), 0.22, dtype=np.float32)

    n = _fbm(h, w, 16, 4, seed)
    q = h // 4

    def fill_cell(row, col, rgb, metal=0.0, smooth=0.25, noise_amp=0.14):
        y0, y1 = row * q, (row + 1) * q
        x0, x1 = col * q, (col + 1) * q
        mod = 1.0 - noise_amp * 0.5 + noise_amp * n[y0:y1, x0:x1, None]
        albedo[y0:y1, x0:x1] = np.clip(np.array(rgb, dtype=np.float32) * mod, 0.0, 1.0)
        height[y0:y1, x0:x1] = n[y0:y1, x0:x1] * 0.30
        metallic[y0:y1, x0:x1] = metal
        smoothness[y0:y1, x0:x1] = smooth

    # (0,0) деревянный ящик с рамкой по периметру
    fill_cell(0, 0, (0.62, 0.43, 0.24), 0.0, 0.18)
    albedo[:16, :q] *= 0.72
    albedo[q - 16:q, :q] *= 0.72
    albedo[:q, :16] *= 0.72
    albedo[:q, q - 16:q] *= 0.72

    # (0,1) армейский оливковый патронный ящик с тёмной окантовкой и тонкой жёлтой маркировкой
    fill_cell(0, 1, (0.24, 0.31, 0.18), 0.35, 0.34)
    albedo[q // 2 - 5:q // 2 + 5, q + 54:2 * q - 54] = [0.80, 0.70, 0.26]
    albedo[q - 16:q - 6, q + 18:2 * q - 18] *= 0.55

    # (0,2) синие фильтры воды с уровнем воды и белой полосой-этикеткой
    fill_cell(0, 2, (0.14, 0.44, 0.62), 0.05, 0.56)
    albedo[q // 2 - 18:q // 2 + 18, 2 * q + 12:3 * q - 12] = [0.82, 0.88, 0.90]
    albedo[q // 2 - 6:q // 2 + 6, 2 * q + 28:3 * q - 28] = [0.16, 0.36, 0.54]

    # (0,3) белая аптечка с чётким красным крестом и тёмными замками
    fill_cell(0, 3, (0.86, 0.85, 0.81), 0.15, 0.36)
    cx, cy = 3 * q + q // 2, q // 2
    arm, thick = q // 4, q // 11
    albedo[cy - arm:cy + arm, cx - thick:cx + thick] = [0.78, 0.14, 0.12]
    albedo[cy - thick:cy + thick, cx - arm:cx + arm] = [0.78, 0.14, 0.12]

    # (1,0) тёмное клёпаное железо сундука, тисков и наковальни с потёртыми гранями
    fill_cell(1, 0, (0.20, 0.22, 0.25), 0.85, 0.48, 0.22)
    for rz in range(q + 24, 2 * q - 20, 40):
        for rx in range(24, q - 20, 40):
            albedo[rz:rz + 6, rx:rx + 6] = [0.55, 0.56, 0.58]

    # (1,1) песочно-бежевый брезент со складками
    fill_cell(1, 1, (0.64, 0.57, 0.42), 0.0, 0.14, 0.22)

    # (1,2) резина покрышек с протектором
    fill_cell(1, 2, (0.12, 0.13, 0.14), 0.0, 0.18)
    for tx in range(2 * q + 10, 3 * q - 10, 22):
        albedo[q + 10:2 * q - 10, tx:tx + 6] *= 0.55

    # (1,3) пеньковый канат с витыми бороздками
    fill_cell(1, 3, (0.66, 0.53, 0.33), 0.0, 0.12)
    ys, xs = np.mgrid[q:2 * q, 3 * q:4 * q]
    rope_tex = np.sin((xs + ys) * 0.42) * 0.14 + 0.92
    albedo[q:2 * q, 3 * q:4 * q] = np.clip(albedo[q:2 * q, 3 * q:4 * q] * rope_tex[..., None], 0.0, 1.0)

    # (2,0) ткань/рубаха торговца песочно-оливковая + джинсовый карман
    fill_cell(2, 0, (0.58, 0.54, 0.44), 0.0, 0.14)
    # (2,1) стекло банок (бирюзовое с содержимым)
    fill_cell(2, 1, (0.48, 0.72, 0.68), 0.10, 0.78)
    albedo[2 * q + 10:2 * q + q // 2, q + 18:2 * q - 18] = [0.64, 0.42, 0.22]
    # (2,2) стекло кабины катера (тёмно-синее с бликом)
    fill_cell(2, 2, (0.18, 0.34, 0.42), 0.15, 0.85, 0.10)
    # (2,3) светлая ткань повязок/мешков
    fill_cell(2, 3, (0.72, 0.65, 0.50), 0.0, 0.14)

    # (3,0) тёмная кожа жилета/рюкзаков, (3,1) кожа человека, (3,2) ржавый металл горизонтных руин, (3,3) бетон неба/горизонта с тёмными окнами
    fill_cell(3, 0, (0.34, 0.22, 0.14), 0.0, 0.28)
    fill_cell(3, 1, (0.76, 0.55, 0.41), 0.0, 0.22, 0.06)
    fill_cell(3, 2, (0.44, 0.24, 0.15), 0.45, 0.24, 0.22)
    fill_cell(3, 3, (0.56, 0.59, 0.60), 0.05, 0.18, 0.16)
    for wy in range(3 * q + 18, 4 * q - 16, 36):
        for wx in range(3 * q + 16, 4 * q - 16, 36):
            albedo[wy:wy + 20, wx:wx + 18] = [0.24, 0.28, 0.30]

    return albedo, height, metallic, smoothness


def generate_all(out_dir, size=512):
    os.makedirs(out_dir, exist_ok=True)
    _save_pbr_set(out_dir, 'BaseWood', *_make_wood(size, size, (0.68, 0.50, 0.32), (0.46, 0.32, 0.19), 8, 11), normal_strength=2.8)
    _save_pbr_set(out_dir, 'BaseDarkWood', *_make_wood(size, size, (0.40, 0.27, 0.17), (0.24, 0.15, 0.09), 6, 29), normal_strength=3.0)
    _save_pbr_set(out_dir, 'BaseRustMetal', *_make_galv_and_rust(size, size, 43), normal_strength=2.8)
    _save_pbr_set(out_dir, 'BaseContainerRust', *_make_container_rust(size, size, 57), normal_strength=2.6)
    _save_pbr_set(out_dir, 'BaseCrimsonCloth', *_make_crimson_cloth(size, size, 61), normal_strength=1.8)
    _save_pbr_set(out_dir, 'BaseCopperBrass', *_make_copper_brass(size, size, 79), normal_strength=1.9)
    _save_pbr_set(out_dir, 'BaseSolarTech', *_make_solar_tech(size, size, 97), normal_strength=2.0)
    _save_pbr_set(out_dir, 'BaseBlueprintBoard', *_make_blueprint_board(size, size, 107), normal_strength=1.5)
    _save_pbr_set(out_dir, 'BasePropsAtlas', *_make_props_atlas(1024, 1024, 113), normal_strength=1.8)

    # AlphaClip растительность и бахрома соломы
    b_alb, b_h, b_m, b_s, b_a = _make_bougainvillea(size, size, 131)
    _save_pbr_set(out_dir, 'BaseBougainvillea', b_alb, b_h, b_m, b_s, normal_strength=1.4, alpha=b_a)
    f_alb, f_h, f_m, f_s, f_a = _make_foliage_fern(size, size, 149)
    _save_pbr_set(out_dir, 'BaseFoliage', f_alb, f_h, f_m, f_s, normal_strength=1.5, alpha=f_a)
    t_alb, t_h, t_m, t_s, t_a = _make_thatch(size, size, 167)
    _save_pbr_set(out_dir, 'BaseThatch', t_alb, t_h, t_m, t_s, normal_strength=2.2, alpha=t_a)

    # Тропический скайбокс с кучевыми облаками
    _make_tropic_sky(out_dir, 2048, 1024, 17)
    print(f'[BaseTextures] generated enhanced PBR sets, foliage AlphaClip & TropicSky in {out_dir}')
