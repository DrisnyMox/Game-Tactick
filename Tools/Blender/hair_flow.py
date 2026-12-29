"""
Куда идут пряди: направление волоса в каждой точке причёски для шейдера Game Tactick/Hair (блик ложится поперёк
прядей). Развёртка порезана на куски и направления не хранит, зато пряди нарисованы на текстуре: вдоль волоса яркость
почти не меняется, поперёк — меняется часто. По каждому треугольнику собирается это «вдоль», переводится на
поверхность и сглаживается по соседям. Где рисунка нет, решает слабая подсказка guide. Зовёт place_hair.py.
"""
import numpy as np


def strand_flow(me, lum, inside, lt_of, guide, nb, rounds=6):
    """Единичное направление волоса у вершин. lum — яркость текстуры (строками снизу), lt_of — треугольник в пикселе
    (gear_texture.texel_map), guide — примерное направление от корня к концу, nb — соседи вершин."""
    me.calc_loop_triangles()
    size = lum.shape[0]
    co = np.array([tuple(v.co) for v in me.vertices])
    normal = np.array([tuple(v.normal) for v in me.vertices])
    uv = np.array([tuple(d.uv) for d in me.uv_layers.active.data])
    tri = np.array([tuple(t.vertices) for t in me.loop_triangles])
    tri_uv = uv[np.array([tuple(t.loops) for t in me.loop_triangles])] * size

    # Перепад яркости; у края куска соседний пиксель чужой, такой перепад не считается
    light = np.log(np.maximum(lum, 0.02))
    gu, gv = np.zeros_like(light), np.zeros_like(light)
    ok = inside.copy()
    for axis in (0, 1):
        ok &= np.roll(inside, 1, axis) & np.roll(inside, -1, axis)
    gu[ok] = (np.roll(light, -1, 1) - np.roll(light, 1, 1))[ok]
    gv[ok] = (np.roll(light, -1, 0) - np.roll(light, 1, 0))[ok]
    t = lt_of[ok]
    # Вдоль волоса — поперёк перепада
    along = np.zeros((len(tri), 2, 2))
    np.add.at(along, (t, 0, 0), gv[ok] ** 2)
    np.add.at(along, (t, 1, 1), gu[ok] ** 2)
    np.add.at(along, (t, 0, 1), -(gu * gv)[ok])
    along[:, 1, 0] = along[:, 0, 1]

    # Оси развёртки на поверхности треугольника
    e = np.stack([co[tri[:, 1]] - co[tri[:, 0]], co[tri[:, 2]] - co[tri[:, 0]]], 2)
    d = np.stack([tri_uv[:, 1] - tri_uv[:, 0], tri_uv[:, 2] - tri_uv[:, 0]], 2)
    det = d[:, 0, 0] * d[:, 1, 1] - d[:, 0, 1] * d[:, 1, 0]
    good = np.abs(det) > 1e-6
    axes = np.zeros((len(tri), 3, 2))
    axes[good] = e[good] @ np.linalg.inv(d[good])
    axes /= np.maximum(np.linalg.norm(axes, axis=1, keepdims=True), 1e-12)
    surface = axes @ along @ axes.transpose(0, 2, 1)

    field = np.zeros((len(co), 3, 3))
    for k in range(3):
        np.add.at(field, tri[:, k], surface)
    # Сила рисунка у вершин разная: важнее, насколько он однозначен, чем насколько контрастен
    weight = np.trace(field, axis1=1, axis2=2)
    field /= (weight + 0.1 * np.median(weight[weight > 0]))[:, None, None]
    # Вершины на стыке кусков лежат в одной точке: им нужно одно направление
    _, same = np.unique(co.round(5), axis=0, return_inverse=True)
    same = same.ravel()
    count = np.bincount(same)

    def weld(f):
        total = np.zeros((len(count), 3, 3))
        np.add.at(total, same, f)
        return (total / count[:, None, None])[same]

    guide = guide - normal * (guide * normal).sum(1, keepdims=True)
    guide /= np.maximum(np.linalg.norm(guide, axis=1, keepdims=True), 1e-9)
    field = weld(field) + 0.12 * guide[:, :, None] * guide[:, None, :]
    pairs = np.array([(i, j) for i, near in enumerate(nb) for j in near])
    degree = np.maximum(np.bincount(pairs[:, 0], minlength=len(co)), 1)
    for _ in range(rounds):
        around = np.zeros_like(field)
        np.add.at(around, pairs[:, 0], field[pairs[:, 1]])
        field = weld(0.5 * field + 0.5 * around / degree[:, None, None])

    # Главная ось в касательной плоскости
    flat = np.eye(3) - normal[:, :, None] * normal[:, None, :]
    values, vectors = np.linalg.eigh(flat @ field @ flat)
    flow = vectors[:, :, 2]
    clear = 1 - values[:, 1] / np.maximum(values[:, 2], 1e-9)
    flow *= np.where((flow * guide).sum(1) < 0, -1.0, 1.0)[:, None]
    turn = np.degrees(np.arccos(np.clip((flow * guide).sum(1), 0, 1)))
    print(f'[Flow] clarity 10/50 % {np.percentile(clear, [10, 50]).round(2)}, off the guide 50/90 % '
          f'{np.percentile(turn, [50, 90]).round(0)} deg')
    return flow


def write_flow(me, flow, loose, name='Flow'):
    """Направление и подвижность — в цвет вершин: R, G — направление по осям развёртки (касательная и вторая ось),
    поэтому в игре оно поворачивается вместе с прядью, B — насколько прядь свободна (сквозь неё светит солнце),
    A — 1 у волос и 0 у подложки, которой в flow нет."""
    me.calc_tangents()
    n = len(me.loops)
    vertex, tangent, normal, sign = np.empty(n, int), np.empty(n * 3), np.empty(n * 3), np.empty(n)
    me.loops.foreach_get('vertex_index', vertex)
    me.loops.foreach_get('tangent', tangent)
    me.loops.foreach_get('normal', normal)
    me.loops.foreach_get('bitangent_sign', sign)
    tangent, normal = tangent.reshape(-1, 3), normal.reshape(-1, 3)
    second = np.cross(normal, tangent) * sign[:, None]
    own = vertex < len(flow)
    v = np.minimum(vertex, len(flow) - 1)
    ab = np.stack([(flow[v] * tangent).sum(1), (flow[v] * second).sum(1)], 1)
    ab /= np.maximum(np.linalg.norm(ab, axis=1, keepdims=True), 1e-9)
    color = np.zeros((n, 4), np.float32)
    color[:, :2] = np.where(own[:, None], ab, 0) * 0.5 + 0.5
    color[:, 2] = np.where(own, loose[v], 0)
    color[:, 3] = own
    me.free_tangents()
    for old in list(me.color_attributes):
        me.color_attributes.remove(old)
    me.color_attributes.new(name, 'FLOAT_COLOR', 'CORNER').data.foreach_set('color', color.ravel())
