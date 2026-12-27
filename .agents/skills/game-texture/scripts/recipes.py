"""
Рецепты поверхностей. Рецепт - функция от Surface и своих настроек, отдаёт (цвет, высота, металл, гладкость).
Новый материал - новая функция здесь; настройки с понятными именами меняются из командной строки через --set.
"""
import numpy as np

from surface import blur, cover, drips, level, mix, ramp, rgb, shade, step


def painted_metal(s, paint='3E8C8A', faded='8FB5A6', chips=0.14, rust=1.0, columns=2, rows=2, rivets=7):
    """Клёпаные листы под краской: выгорела, облупилась по краям, из сколов течёт ржавчина."""
    x, y = s.u * columns, s.v * rows
    col, row = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = x - col, y - row
    ex, ey = np.minimum(fx, 1 - fx) / columns, np.minimum(fy, 1 - fy) / rows
    edge = np.minimum(ex, ey)
    tone = s.per_cell(col + row * columns, columns * rows)

    # Заклёпки по краю листа; отступ равен половине шага, поэтому в углах ряды сходятся.
    inset_x, inset_y = 0.5 / rivets / columns, 0.5 / rivets / rows
    along_x = (fx * rivets % 1 - 0.5) / rivets / columns
    along_y = (fy * rivets % 1 - 0.5) / rivets / rows
    rivet = np.minimum(np.hypot(along_x, ey - inset_y), np.hypot(ex - inset_x, along_y))
    dome = np.sqrt(np.clip(1.0 - (rivet / 0.0085) ** 2, 0.0, 1.0))
    ring = np.exp(-np.maximum(rivet - 0.0085, 0.0) / 0.006)

    wide, mid, fine = s.fbm(3, octaves=3), s.fbm(7, octaves=7, gain=0.6), s.fbm(48, octaves=5, gain=0.7)
    worn = mid + 0.35 * wide + 0.42 * np.exp(-edge / 0.010) + 0.30 * ring + 0.12 * fine
    bare = cover(worn, chips, 0.012)
    near = cover(worn, min(0.9, chips * 1.9), 0.10)

    grain = s.fbm(90, octaves=4, gain=0.8)
    source = bare * step(0.05, 0.45, s.noise(60, 6) + 0.25 * ring)
    run = blur(drips(source, 0.075), 0.0012) * step(-0.5, 0.5, s.noise(110, 5))
    stain = np.clip(0.75 * run + 0.50 * near * step(-0.3, 0.5, mid), 0.0, 1.0) * (1.0 - bare) * rust

    sun = np.clip(0.42 + 0.55 * wide + 0.30 * mid + 0.35 * (tone - 0.5), 0.0, 1.0)
    coat = mix(rgb(paint), rgb(faded), sun * 0.75) * (1.0 + 0.05 * fine + 0.10 * (tone - 0.5))[..., None]
    corrosion = ramp(np.clip(0.48 + 0.55 * s.fbm(14, octaves=7, gain=0.7) + 0.20 * grain, 0, 1),
                     '2E1A14', '55291A', '8A4320', 'B0622C', 'C98848')
    steel = step(0.28, 0.42, s.fbm(20, octaves=5)) * bare * 0.7
    color = mix(coat, rgb('9A5A30') * (0.85 + 0.25 * grain)[..., None], stain * 0.75)
    color = mix(color, corrosion, bare)
    color = mix(color, rgb('7C7A76') * (1.0 + 0.10 * grain)[..., None], steel)
    dirt = np.clip(np.exp(-edge / 0.008) * 0.5 + 0.35 * step(0.0, 0.7, -wide + 0.4 * mid), 0, 1)
    color = color * (1.0 - 0.32 * dirt)[..., None]

    seam = step(0.0010, 0.0035, edge)
    height = 0.0060 * seam + 0.0048 * dome * seam + 0.0040 * s.fbm(4, octaves=2)
    height = height + (1.0 - bare) * 0.0011 + bare * (0.0009 * s.fbm(40, octaves=5, gain=0.7)) + 0.00010 * fine
    smooth = mix(0.42 - 0.15 * sun + 0.04 * fine, 0.10 + 0.05 * grain, np.clip(bare + 0.6 * stain, 0, 1))
    smooth = mix(smooth, 0.45, steel) * (1.0 - 0.4 * dirt)
    return shade(color, height, 0.003), height, steel, smooth


def planks(s, dark='4A3626', light='A8835A', gray='8E877A', weathering=0.5, boards=6):
    """Старые доски: волокно, сучки, трещины, гвозди у торцов."""
    y = s.v * boards
    row = np.floor(y).astype(int) % boards
    fy = y - np.floor(y)
    shift = s.per_cell(row, boards)
    tone = s.per_cell(row, boards)
    x = (s.u + shift) % 1.0
    side, butt = np.minimum(fy, 1 - fy) / boards, np.minimum(x, 1 - x)
    wob = 0.0016 * s.fbm(8, octaves=4)
    gap = step(0.0012, 0.0042, np.minimum(side + wob, butt + wob * 0.5))

    # Волокно своё у каждой доски: поперёк оно сдвинуто на случайную величину.
    bend = 0.020 * s.fbm(3, 5, octaves=3)
    knot = np.zeros_like(s.u)
    for i in range(boards):
        for _ in range(1 + int(s.rng.random() > 0.5)):
            kx, ky = s.rng.random(), (i + 0.3 + 0.4 * s.rng.random()) / boards
            dx = (s.u - kx + 0.5) % 1.0 - 0.5
            dist = np.hypot(dx / 1.9, (s.v - ky) * 1.0)
            blob = np.exp(-(dist / s.rng.uniform(0.006, 0.012)) ** 1.3) * (row == i)
            knot = np.maximum(knot, blob)
            bend = bend + np.sign(s.v - ky) * 0.016 * np.exp(-(dist / 0.022) ** 2) * (row == i)
    across = s.v - bend + np.round(shift * 32) / 32
    rings = s.fbm(2, 48, octaves=3, gain=0.6, v=across)
    fiber = s.fbm(5, 160, octaves=3, gain=0.8, v=across)
    split = 1.0 - step(0.0, 0.055, np.abs(s.fbm(3, 40, octaves=3, gain=0.4, v=across)))
    cracks = split * step(0.10, 0.45, s.fbm(5, 12, octaves=4) + 0.35 * np.exp(-butt / 0.05))
    patch = s.fbm(3, octaves=6)

    t = np.clip(0.50 + 0.45 * rings + 0.55 * fiber + 0.42 * (tone - 0.5), 0, 1)
    color = mix(rgb(dark), rgb(light), t)
    old = np.clip(weathering + 0.55 * patch + 0.35 * (shift - 0.5), 0, 1) * 0.8
    color = mix(color, rgb(gray) * (0.72 + 0.50 * t)[..., None], old)
    color = mix(color, rgb('2B1B12'), np.clip(knot * 0.85, 0, 1))
    color = mix(color, rgb('1F1712'), cracks * 0.75)

    nail = np.minimum(np.hypot(butt - 0.016, (fy - 0.25) / boards), np.hypot(butt - 0.016, (fy - 0.75) / boards))
    head = step(0.0052, 0.0042, nail)
    color = mix(color, rgb('6B4A38'), np.exp(-np.maximum(nail - 0.004, 0) / 0.006) * 0.55)
    color = mix(color, ramp(np.clip(0.5 + 0.6 * s.fbm(60, octaves=3), 0, 1), '33251F', '6E4630'), head)
    color = mix(rgb('17110D'), color, gap)

    crown = 0.0030 * (1.0 - (2.0 * fy - 1.0) ** 4)
    height = gap * (0.0070 + crown + 0.0028 * (tone - 0.5)) + 0.0007 * rings + 0.0010 * fiber
    height = height - 0.0022 * cracks + 0.0009 * knot + 0.0008 * head
    smooth = np.clip(0.26 - 0.12 * old + 0.05 * fiber - 0.10 * cracks, 0.04, 1) * (0.4 + 0.6 * gap)
    return shade(color, height, 0.004), height, head * 0.4, smooth


def stone(s, dark='5E5A52', light='A79F8E', moss='5C6B35', green=0.16, count=5):
    """Каменная кладка из плит неправильной формы, в швах земля и мох."""
    u, v = s.warp(5, 0.012, octaves=5)
    edge, ident = s.cells(count, 0.75, u, v)
    grit, mid = s.fbm(70, octaves=4, gain=0.8), s.fbm(9, octaves=7, gain=0.6)
    joint = step(0.006, 0.013, edge + 0.004 * mid)
    body = 1.0 - np.exp(-np.maximum(edge - 0.006, 0) / 0.014)
    pits = cover(s.fbm(60, octaves=4, gain=0.7) + 0.5 * mid, 0.05, 0.14)
    veins = 1.0 - step(0.0, 0.035, np.abs(s.fbm(4, octaves=6)))

    t = np.clip(0.48 + 0.55 * mid + 0.14 * grit + 0.55 * (ident - 0.5), 0, 1)
    color = mix(rgb(dark), rgb(light), t)
    color = mix(color, color * rgb('E8CFA8') * 1.12, step(0.55, 0.95, (ident * 7.3) % 1.0) * 0.7)
    color = color * (1.0 - 0.13 * pits - 0.12 * veins)[..., None]
    soil = ramp(np.clip(0.5 + 0.6 * grit + 0.3 * mid, 0, 1), '2C241B', '544633', '6D5C44')
    color = mix(soil, color, joint)
    lush = cover(0.55 * np.exp(-edge / 0.014) + 1.3 * s.fbm(3, octaves=7, gain=0.6), green, 0.10)
    leaf = s.fbm(120, octaves=3, gain=0.8)
    color = mix(color, rgb(moss) * (0.85 + 0.65 * leaf + 0.25 * mid)[..., None], lush * 0.9)

    height = joint * (0.004 + 0.011 * body + 0.004 * (ident - 0.5)) + 0.0040 * mid * joint
    height = height + 0.0006 * grit - 0.0011 * pits * joint + lush * (0.0030 + 0.0020 * leaf)
    smooth = np.clip(0.20 + 0.10 * mid - 0.12 * lush - 0.05 * pits, 0.03, 1) * (0.4 + 0.6 * joint)
    return shade(color, height, 0.006), height, np.zeros_like(height), smooth


def sand(s, dark='B8945F', light='EBD3A2', ripples=9, pebbles=0.35):
    """Пляжный песок: рябь от ветра, крупинки, редкая галька и осколки ракушек."""
    bend = 0.055 * s.fbm(2, octaves=3) + 0.010 * s.fbm(9, octaves=3)
    wave = 0.5 + 0.5 * np.sin(2 * np.pi * ripples * (s.v + bend))
    wave = wave ** 1.5 * (0.55 + 0.45 * step(-0.5, 0.5, s.fbm(3, octaves=3)))
    wide = s.fbm(4, octaves=5)
    grain = 0.5 * s.fbm(200, octaves=3, gain=0.9) + 0.6 * (blur(s.rng.random(s.u.shape).astype(np.float32), 0.0006) - 0.5) * 6
    specks = s.rng.random(s.u.shape).astype(np.float32)

    t = np.clip(0.42 + 0.30 * (wave - 0.4) + 0.30 * wide + 0.22 * grain, 0, 1)
    color = mix(rgb(dark), rgb(light), t)
    color = color * (1.0 - 0.28 * (specks > 0.975) + 0.10 * (specks < 0.03))[..., None]
    height = 0.0085 * wave + 0.0030 * wide + 0.00045 * grain

    stone_shape, ident = s.pebbles(22, pebbles * 0.12, 0.004, 0.011)
    tint = ramp((ident * 91.0) % 1.0, '6F675C', 'A89A85', 'EFE5D2', 'C98F6B')
    color = mix(color, tint * (1.0 + 0.12 * grain)[..., None], step(0.10, 0.35, stone_shape))
    height = height + 0.0045 * stone_shape
    smooth = 0.10 + 0.04 * grain + 0.20 * step(0.1, 0.35, stone_shape)
    return shade(color, height, 0.005), height, np.zeros_like(height), np.clip(smooth, 0.03, 1)


def cloth(s, base='8A3B32', faded='B98A6A', threads=56, dirt=0.35):
    """Грубая мешковина или парусина: переплетение нитей, складки, пятна."""
    u, v = s.warp(6, 0.0035, octaves=3)
    x, y = u * threads, v * threads
    ix, iy = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = x - ix - 0.5, y - iy - 0.5
    over = (ix + iy) % 2 == 0
    thick_x, thick_y = s.per_cell(ix, threads), s.per_cell(iy, threads)
    weft = np.sqrt(np.clip(1 - (fy / (0.40 + 0.09 * thick_y)) ** 2, 0, 1)) * (0.62 + 0.38 * np.cos(np.pi * fx) * np.where(over, 1, -1))
    warp = np.sqrt(np.clip(1 - (fx / (0.40 + 0.09 * thick_x)) ** 2, 0, 1)) * (0.62 + 0.38 * np.cos(np.pi * fy) * np.where(over, -1, 1))
    top = np.maximum(weft, warp)
    own = np.where(weft > warp, thick_y, thick_x)
    fuzz = s.fbm(150, octaves=3, gain=0.9)
    folds, patch = s.fbm(2, 3, octaves=3), s.fbm(4, octaves=6)

    t = np.clip(0.30 + 0.45 * patch + 0.45 * (own - 0.5) + 0.15 * fuzz, 0, 1)
    color = mix(rgb(base), rgb(faded), t) * (0.50 + 0.55 * top)[..., None]
    grime = np.clip(step(-0.05, 0.40, s.fbm(3, octaves=8, gain=0.68) + 0.12 * (top - 0.6)) * dirt * 1.4, 0, 1)
    color = mix(color, color * rgb('6B5641') * 1.25, grime)
    height = 0.0036 * top + 0.0140 * folds + 0.0005 * fuzz
    return shade(color, height, 0.004), height, np.zeros_like(height), np.clip(0.10 + 0.05 * top + 0.03 * fuzz, 0.03, 1)


# --- Слои для шейдера Worn Surface. В плитке нет приметных пятен: где проступит износ, решает маска в мире.
# Пятым такие рецепты отдают то, что ложится в альфу цвета. ---

def metal_base(s, paint='4F9A95', columns=2, rows=2, rivets=7):
    """Чистые клёпаные листы под краской. Альфа - где износ начинается раньше: швы и заклёпки."""
    fx, fy = s.u * columns % 1.0, s.v * rows % 1.0
    ex, ey = np.minimum(fx, 1 - fx) / columns, np.minimum(fy, 1 - fy) / rows
    edge = np.minimum(ex, ey)
    inset_x, inset_y = 0.5 / rivets / columns, 0.5 / rivets / rows
    along_x = (fx * rivets % 1 - 0.5) / rivets / columns
    along_y = (fy * rivets % 1 - 0.5) / rivets / rows
    rivet = np.minimum(np.hypot(along_x, ey - inset_y), np.hypot(ex - inset_x, along_y))
    dome = np.sqrt(np.clip(1.0 - (rivet / 0.0085) ** 2, 0.0, 1.0))
    ring = np.exp(-np.maximum(rivet - 0.0085, 0.0) / 0.006)

    fine = s.fbm(48, octaves=5, gain=0.7)
    # Царапины и поры мелкие и ровно рассыпаны: повтор таких деталей глаз не ловит.
    scratch = (1.0 - step(0.0, 0.04, np.abs(s.fbm(40, 6, octaves=3)))) * step(0.15, 0.5, s.fbm(16, octaves=3))
    dirt = np.clip(0.8 * np.exp(-edge / 0.007) + 0.35 * ring * (1.0 - dome), 0, 1)
    color = rgb(paint) * (1.0 + 0.06 * fine + 0.10 * scratch)[..., None]
    color = color * (1.0 - 0.42 * dirt)[..., None]
    height = 0.0060 * step(0.0010, 0.0035, edge) + 0.0048 * dome + 0.0040 * s.fbm(4, octaves=2)
    height = height + 0.00012 * fine - 0.0002 * scratch
    prone = np.clip(np.exp(-edge / 0.010) + 0.7 * ring, 0, 1)
    return shade(color, height, 0.003), height, np.zeros_like(height), 0.40 - 0.15 * dirt, prone


def rust(s):
    """Сплошная ржавчина с язвами. Альфа - высота: по ней шейдер рвёт край скола."""
    lumps, grain = s.fbm(9, octaves=7, gain=0.68), s.fbm(70, octaves=4, gain=0.8)
    pits = cover(s.fbm(26, octaves=4, gain=0.6), 0.10, 0.08)
    color = ramp(np.clip(0.48 + 0.55 * lumps + 0.22 * grain, 0, 1), '2E1A14', '55291A', '8A4320', 'B0622C', 'C98848')
    color = color * (1.0 - 0.35 * pits)[..., None]
    height = 0.0045 * lumps + 0.0012 * grain - 0.0025 * pits
    smooth = np.clip(0.12 + 0.05 * grain, 0.02, 1)
    return shade(color, height, 0.004), height, np.zeros_like(height), smooth, level(height)


def wear_mask(s, trail=0.30):
    """Маска мест для шейдера: r - где проступает износ, g - крупные перепады, b - следы потёков под ним."""
    spots = level(s.fbm(5, octaves=8, gain=0.62))
    wide = level(s.fbm(4, octaves=5, gain=0.45))
    # След слабеет вниз ровно, поэтому годится при любом пороге r. Столбцы ослаблены по-разному - получаются струйки.
    # Сдвиг разводит узлы двух шумов: вместе они сошлись бы на краю плитки и дали там резкую линию.
    column = s.noise(90, 3, u=s.u + 0.0031) + 0.6 * s.noise(200, 4, u=s.u + 0.0077)
    source = spots - 0.16 * step(-0.6, 0.7, column)
    row = np.zeros(s.n, dtype=np.float32)
    streak = np.empty_like(spots)
    for y in list(range(s.n - 1, -1, -1)) * 2:
        row = np.maximum(source[y], row - 1.0 / (trail * s.n) * 0.35)
        streak[y] = row
    return np.stack([spots, wide, np.clip(streak, 0, 1)], axis=-1)


ALL = {f.__name__: f for f in (painted_metal, planks, stone, sand, cloth, metal_base, rust)}
