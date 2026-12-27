"""
Игровые текстуры. surface считает поверхность по рецепту и сразу отдаёт карты для URP, make доводит готовую картинку.

blender.exe --background --factory-startup --python texture.py -- surface --recipe painted_metal --name Name --out DIR
blender.exe --background --factory-startup --python texture.py -- generate --prompt p.txt --out DIR [--image ref.png]
blender.exe --background --factory-startup --python texture.py -- make --input raw.png --name Name --out DIR
blender.exe --background --factory-startup --python texture.py -- check --input tex.png

Системного Python на машине нет, поэтому всё идёт через Blender: в нём есть numpy и чтение картинок.
"""
import argparse
import json
import os
import shutil
import subprocess
import sys
import threading
import time

import bpy
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
# Иначе рядом со скриптами в репозитории появится __pycache__.
sys.dont_write_bytecode = True
import recipes
from surface import Surface, normal_map

IMAGE_EXT = ('.png', '.jpg', '.jpeg', '.webp')
# Ошибки входа и оплаты повтором не лечатся: Codex переподключается полминуты впустую.
FATAL = ('deactivated_workspace', '402 Payment Required', '401 Unauthorized', 'usage_limit_reached')


# --- Картинки. Строки идут снизу вверх, как в Blender и Unity ---

def load(path):
    img = bpy.data.images.load(os.path.abspath(path))
    w, h = img.size
    if w == 0 or h == 0:
        sys.exit(f'ОШИБКА: не читается картинка {path}')
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    bpy.data.images.remove(img)
    return px.reshape(h, w, 4)


def save(path, px, colorspace='sRGB'):
    h, w, c = px.shape
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[..., :c] = np.clip(px, 0.0, 1.0)
    img = bpy.data.images.new(os.path.basename(path), w, h, alpha=(c == 4))
    img.colorspace_settings.name = colorspace
    # Straight: под прозрачными точками цвет должен остаться, иначе у краёв спрайта появится тёмная кайма.
    img.alpha_mode = 'STRAIGHT'
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = os.path.abspath(path)
    img.file_format = 'PNG'
    img.save()
    bpy.data.images.remove(img)
    print('Файл:', path)


def luminance(px):
    return px[..., :3] @ np.array([0.299, 0.587, 0.114], dtype=np.float32)


# --- Бесшовность ---

def cheapest_path(cost, first=None, last=None):
    """Путь сверху вниз с наименьшей ценой, шаг в сторону не больше точки."""
    h, w = cost.shape
    total = cost.astype(np.float64).copy()
    if first is not None:
        total[0] = np.inf
        total[0, first] = cost[0, first]
    for y in range(1, h):
        prev = np.pad(total[y - 1], 1, constant_values=np.inf)
        total[y] += np.minimum(np.minimum(prev[:-2], prev[1:-1]), prev[2:])
    path = np.empty(h, dtype=np.int64)
    path[-1] = int(np.argmin(total[-1])) if last is None else last
    for y in range(h - 2, -1, -1):
        lo = max(0, path[y + 1] - 1)
        path[y] = lo + int(np.argmin(total[y, lo:path[y + 1] + 2]))
    return path


def wrap_columns(px, overlap, feather, closed):
    """Накладывает правый край на левый и режет их по линии, где они меньше всего отличаются."""
    w = px.shape[1] - overlap
    left, right = px[:, :overlap], px[:, w:]
    margin = feather + 1
    cost = (((left - right) ** 2).sum(axis=2) + 1e-5)[:, margin:overlap - margin]
    if closed:
        # Второй разрез обязан сойтись сам с собой, иначе испортит уже готовый стык.
        h = cost.shape[0]
        start = int(cheapest_path(np.concatenate([cost, cost, cost]))[h])
        path = cheapest_path(cost, start, start)
    else:
        path = cheapest_path(cost)
    x = np.arange(overlap)[None, :]
    keep_left = np.clip((x - (path + margin)[:, None]) / (2.0 * feather) + 0.5, 0.0, 1.0)[..., None]
    out = px[:, :w].copy()
    out[:, :overlap] = right * (1.0 - keep_left) + left * keep_left
    return out.astype(np.float32)


def make_seamless(px, part):
    overlap = max(24, int(min(px.shape[:2]) * part))
    feather = max(2, overlap // 24)
    px = wrap_columns(px, overlap, feather, closed=False)
    return wrap_columns(px.transpose(1, 0, 2), overlap, feather, closed=True).transpose(1, 0, 2)


def blur(field, sigma):
    """Размытие по кругу: края плитки видят друг друга."""
    h, w = field.shape
    fy, fx = np.fft.fftfreq(h)[:, None], np.fft.rfftfreq(w)[None, :]
    kernel = np.exp(-2.0 * (np.pi * sigma) ** 2 * (fx * fx + fy * fy))
    return np.fft.irfft2(np.fft.rfft2(field) * kernel, s=(h, w)).astype(np.float32)


def remove_light(px):
    """До бесшовности: убирает общий перепад света от края к краю, пятна поверхности не трогает."""
    h, w = px.shape[:2]
    y, x = np.mgrid[-1:1:complex(0, h), -1:1:complex(0, w)]
    basis = np.stack([np.ones_like(x), x, y, x * x, y * y, x * y], axis=-1).reshape(-1, 6)
    lum = luminance(px)
    fit = np.linalg.lstsq(basis[::7], lum.reshape(-1)[::7], rcond=None)[0]
    light = np.maximum((basis @ fit).reshape(h, w), 0.05)
    out = px.copy()
    out[..., :3] *= np.clip(lum.mean() / light, 0.5, 2.0)[..., None]
    return out.astype(np.float32)


def weights(src, dst, wrap):
    scale = src / dst
    radius = max(1.0, scale)
    centers = (np.arange(dst) + 0.5) * scale - 0.5
    m = np.zeros((dst, src), dtype=np.float32)
    span = np.arange(-int(np.ceil(radius)) - 1, int(np.ceil(radius)) + 2)
    for i, c in enumerate(centers):
        at = int(round(c)) + span
        value = np.maximum(0.0, 1.0 - np.abs(at - c) / radius)
        np.add.at(m[i], at % src if wrap else np.clip(at, 0, src - 1), value)
    return m / m.sum(axis=1, keepdims=True)


def resize(px, w, h, wrap):
    rows, cols = weights(px.shape[0], h, wrap), weights(px.shape[1], w, wrap)
    # Цвет усредняется с весом прозрачности, иначе в края спрайта подмешивается фон.
    alpha = np.maximum(px[..., 3:4], 1e-4)
    weighted = np.concatenate([px[..., :3] * alpha, alpha], axis=2)
    out = np.einsum('yi,ijc->yjc', rows, weighted, optimize=True)
    out = np.einsum('xj,yjc->yxc', cols, out, optimize=True)
    out[..., :3] /= out[..., 3:4]
    return out


# --- Проверка и карты ---

def seam_report(px):
    """Сравнивает скачок на стыке со скачками между соседними линиями внутри картинки."""
    ok = True
    for axis, title in ((1, 'левый и правый край'), (0, 'верх и низ')):
        jump = np.abs(np.roll(px[..., :3], -1, axis=axis) - px[..., :3]).mean(axis=(1 - axis, 2))
        seam, inner = float(jump[-1]), jump[:-1]
        # Шов кладки может честно лечь на край, но тогда и соседние линии рядом с ним такие же резкие.
        near = np.concatenate([inner[:4], inner[-4:]])
        limit = max(float(np.percentile(inner, 98)), 1.5 * float(np.median(inner)), 1.2 * float(near.max()))
        good = seam <= limit
        ok &= good
        print(f'Стык ({title}): {seam:.4f}, предел {limit:.4f} — {"PASS" if good else "FAIL"}')
    return ok


def save_preview(path, px):
    size = min(512, px.shape[1])
    small = resize(px, size, max(1, round(size * px.shape[0] / px.shape[1])), True)
    save(path, np.tile(small[..., :3], (3, 3, 1)))


def save_maps(folder, name, px, strength, metallic, smooth_dark, smooth_light):
    """Все карты берутся из одной картинки, поэтому совпадают с цветом точка в точку."""
    lum = luminance(px)
    # Крупные пятна — это цвет, а не рельеф: в высоту идут только детали.
    height = lum - blur(lum, px.shape[1] / 24.0)
    height = 0.6 * height + 0.4 * blur(height, 1.5)
    dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * strength
    dy = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) * strength
    n = np.stack([-dx, -dy, np.ones_like(dx)], axis=-1)
    save(os.path.join(folder, name + '_normal.png'), n / np.linalg.norm(n, axis=-1, keepdims=True) * 0.5 + 0.5, 'Non-Color')
    lo, hi = np.percentile(lum, (5, 95))
    t = np.clip((lum - lo) / max(hi - lo, 1e-4), 0.0, 1.0)
    ms = np.empty(lum.shape + (4,), dtype=np.float32)
    ms[..., :3] = metallic
    ms[..., 3] = smooth_dark + (smooth_light - smooth_dark) * t
    save(os.path.join(folder, name + '_metallic_smoothness.png'), ms, 'Non-Color')


def render(path, folder, name):
    """Снимок стены 2 x 2 плитки под косым солнцем: рельеф и блеск на плоской картинке не видны."""
    scene = bpy.context.scene
    for o in list(scene.objects):
        bpy.data.objects.remove(o)
    bpy.ops.mesh.primitive_plane_add(size=2, rotation=(np.pi / 2, 0, 0))
    wall = bpy.context.object
    for loop in wall.data.uv_layers[0].data:
        loop.uv = loop.uv * 2
    mat = bpy.data.materials.new('Preview')
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    bsdf = next(n for n in nodes if n.type == 'BSDF_PRINCIPLED')

    def picture(suffix, data):
        node = nodes.new('ShaderNodeTexImage')
        node.image = bpy.data.images.load(os.path.abspath(os.path.join(folder, name + suffix)))
        if data:
            node.image.colorspace_settings.name = 'Non-Color'
            node.image.alpha_mode = 'CHANNEL_PACKED'
        return node

    links.new(picture('.png', False).outputs['Color'], bsdf.inputs['Base Color'])
    ms = picture('_metallic_smoothness.png', True)
    links.new(ms.outputs['Color'], bsdf.inputs['Metallic'])
    invert = nodes.new('ShaderNodeMath')
    invert.operation = 'SUBTRACT'
    invert.inputs[0].default_value = 1.0
    links.new(ms.outputs['Alpha'], invert.inputs[1])
    links.new(invert.outputs[0], bsdf.inputs['Roughness'])
    normal = nodes.new('ShaderNodeNormalMap')
    links.new(picture('_normal.png', True).outputs['Color'], normal.inputs['Color'])
    links.new(normal.outputs['Normal'], bsdf.inputs['Normal'])
    wall.data.materials.append(mat)
    bpy.ops.object.light_add(type='SUN', rotation=(np.radians(48), 0, np.radians(-50)))
    bpy.context.object.data.energy = 4.0
    bpy.context.object.data.color = (1.0, 0.94, 0.84)
    scene.world = bpy.data.worlds.new('Preview')
    sky = next(n for n in scene.world.node_tree.nodes if n.type == 'BACKGROUND')
    sky.inputs['Color'].default_value = (0.55, 0.70, 0.90, 1)
    sky.inputs['Strength'].default_value = 0.6
    bpy.ops.object.camera_add(location=(-0.9, -2.0, 0.15))
    camera = bpy.context.object
    camera.rotation_euler = (-camera.location).to_track_quat('-Z', 'Y').to_euler()
    camera.data.lens = 46
    scene.camera = camera
    scene.render.engine = 'BLENDER_EEVEE'
    scene.eevee.taa_render_samples = 16
    scene.view_settings.view_transform = 'Standard'
    scene.render.resolution_x = scene.render.resolution_y = 700
    scene.render.filepath = os.path.abspath(path)
    bpy.ops.render.render(write_still=True)
    print('Файл:', path)


# --- Команды ---

def surface(a):
    options = {}
    recipe = recipes.ALL[a.recipe]
    defaults = dict(zip(recipe.__code__.co_varnames[1:recipe.__code__.co_argcount], recipe.__defaults__ or ()))
    for item in a.set:
        key, _, value = item.partition('=')
        if key not in defaults:
            sys.exit(f'ОШИБКА: у {a.recipe} нет настройки {key}. Есть: {defaults}')
        options[key] = type(defaults[key])(value)
    os.makedirs(a.out, exist_ok=True)
    # Вдвое крупнее, чем нужно: мелкие края сглаживаются при уменьшении.
    started = time.time()
    color, height, metallic, smooth, *alpha = recipe(Surface(a.size * 2, a.seed), **options)
    normal = normal_map(height * a.relief)

    def half(px):
        return px.reshape(a.size, 2, a.size, 2, -1).mean(axis=(1, 3), dtype=np.float32)

    color, normal = half(np.clip(color, 0, 1)), half(normal)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    ms = np.concatenate([np.repeat(half(metallic), 3, axis=2), half(smooth)], axis=2)
    # Альфа есть только у слоёв шейдера Worn Surface.
    save(os.path.join(a.out, a.name + '.png'), np.dstack([color, half(alpha[0])]) if alpha else color)
    save(os.path.join(a.out, a.name + '_normal.png'), normal * 0.5 + 0.5, 'Non-Color')
    save(os.path.join(a.out, a.name + '_metallic_smoothness.png'), ms, 'Non-Color')
    save_preview(os.path.join(a.out, a.name + '_preview3x3.png'), np.dstack([color, np.ones((a.size, a.size), np.float32)]))
    counted = time.time()
    if not a.no_render:
        render(os.path.join(a.out, a.name + '_render.png'), a.out, a.name)
    print(f'Время: расчёт {counted - started:.0f} с, снимок {time.time() - counted:.0f} с')
    if not seam_report(color):
        sys.exit(1)


def mask(a):
    os.makedirs(a.out, exist_ok=True)
    px = recipes.wear_mask(Surface(a.size * 2, a.seed)).reshape(a.size, 2, a.size, 2, 3).mean(axis=(1, 3), dtype=np.float32)
    save(os.path.join(a.out, a.name + '.png'), px, 'Non-Color')
    if not seam_report(px):
        sys.exit(1)


def generate(a):
    codex = shutil.which('codex')
    if codex is None:
        sys.exit('ОШИБКА: Codex не найден.')
    os.makedirs(a.out, exist_ok=True)
    with open(a.prompt, encoding='utf-8') as f:
        prompt = ('Use the imagegen skill with the built-in image_gen tool. Make exactly ONE image_gen call, then stop. '
                  'No CLI fallback, no shell commands, do not move files. Reply with the saved file path.\n\n' + f.read())
    # Настройки пользователя не берём: там самое долгое рассуждение и плагины, картинке они не нужны.
    cmd = [codex, 'exec', '--ignore-user-config', '--skip-git-repo-check', '-s', 'read-only',
           '-c', 'model_reasoning_effort=low', '--json', '-C', os.path.abspath(a.out)]
    for ref in a.image:
        cmd += ['-i', os.path.abspath(ref)]
    started = time.time()
    run = subprocess.Popen(cmd + ['-'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                           encoding='utf-8', errors='replace')

    def stop():
        # codex.cmd запускает node: без /T он остался бы работать и тратить лимит.
        subprocess.run(['taskkill', '/PID', str(run.pid), '/T', '/F'], capture_output=True)

    timer = threading.Timer(a.timeout, stop)
    timer.start()
    run.stdin.write(prompt)
    run.stdin.close()
    thread, fatal, log = '', '', []
    for line in run.stdout:
        log.append(line)
        if '"thread.started"' in line:
            thread = json.loads(line)['thread_id']
        # Только служебные ошибки: те же слова в ответе модели ничего не значат.
        is_error = '"type":"error"' in line or '"turn.failed"' in line or ' ERROR ' in line
        fatal = next((f for f in FATAL if is_error and f in line), '')
        if fatal:
            stop()
            break
    run.wait()
    timer.cancel()
    with open(os.path.join(a.out, 'codex.log'), 'w', encoding='utf-8') as f:
        f.writelines(log)
    if fatal:
        sys.exit(f'ОШИБКА: OpenAI не пустил Codex ({fatal}). Нужен пользователь: проверить подписку или codex login.')

    root = os.path.join(os.environ.get('CODEX_HOME') or os.path.expanduser('~/.codex'), 'generated_images')
    found = [os.path.join(d, n) for d, _, names in os.walk(root) for n in names if n.lower().endswith(IMAGE_EXT)]
    found = [p for p in found if os.path.getmtime(p) >= started - 1]
    # Рядом может рисовать другой запуск: чужую картинку не берём.
    found = [p for p in found if thread and thread in p] or found
    if not found:
        sys.exit(f'ОШИБКА: картинки нет за {time.time() - started:.0f} с, см. {os.path.join(a.out, "codex.log")}')
    for i, source in enumerate(sorted(found, key=os.path.getmtime)):
        target = os.path.join(a.out, f'raw_{time.strftime("%H%M%S")}_{i}{os.path.splitext(source)[1].lower()}')
        shutil.copyfile(source, target)
        print('Черновик:', target)


def make(a):
    os.makedirs(a.out, exist_ok=True)
    px = load(a.input)
    target = os.path.join(a.out, a.name + '.png')
    if a.sprite:
        scale = a.size / max(px.shape[:2])
        px = resize(px, max(1, round(px.shape[1] * scale)), max(1, round(px.shape[0] * scale)), False)
        print(f'Прозрачных точек: {(px[..., 3] < 0.5).mean():.0%}')
        save(target, px)
        return
    side = min(px.shape[:2])
    y, x = (px.shape[0] - side) // 2, (px.shape[1] - side) // 2
    px = px[y:y + side, x:x + side]
    if side * (1.0 - a.overlap) < a.size:
        print(f'ВНИМАНИЕ: черновик {side} px мал для {a.size}, будет мыло.')
    if not a.keep_light:
        px = remove_light(px)
    px = resize(make_seamless(px, a.overlap), a.size, a.size, True)
    save(target, px[..., :3])
    if not a.no_maps:
        save_maps(a.out, a.name, px, a.normal, a.metallic, *a.smoothness)
    save_preview(os.path.join(a.out, a.name + '_preview3x3.png'), px)
    if not seam_report(px):
        sys.exit(1)


def check(a):
    px = load(a.input)
    save_preview(os.path.splitext(a.input)[0] + '_preview3x3.png' if a.preview is None else a.preview, px)
    if not seam_report(px):
        sys.exit(1)


def main():
    p = argparse.ArgumentParser(prog='texture.py')
    sub = p.add_subparsers(required=True)
    s = sub.add_parser('surface', help='посчитать поверхность по рецепту')
    s.add_argument('--recipe', required=True, choices=sorted(recipes.ALL))
    s.add_argument('--name', required=True)
    s.add_argument('--out', required=True)
    s.add_argument('--size', type=int, default=1024)
    s.add_argument('--seed', type=int, default=1, help='другой рисунок того же материала')
    s.add_argument('--relief', type=float, default=1.0, help='сила рельефа')
    s.add_argument('--no-render', action='store_true')
    s.add_argument('--set', action='append', default=[], metavar='ИМЯ=ЗНАЧЕНИЕ', help='настройка рецепта')
    s.set_defaults(run=surface)
    w = sub.add_parser('mask', help='маска износа для шейдера Worn Surface')
    w.add_argument('--name', required=True)
    w.add_argument('--out', required=True)
    w.add_argument('--size', type=int, default=512)
    w.add_argument('--seed', type=int, default=1)
    w.set_defaults(run=mask)
    g = sub.add_parser('generate', help='нарисовать черновик через Codex')
    g.add_argument('--prompt', required=True, help='файл с запросом')
    g.add_argument('--out', required=True)
    g.add_argument('--image', action='append', default=[], help='образец стиля, можно несколько раз')
    g.add_argument('--timeout', type=float, default=300)
    g.set_defaults(run=generate)
    m = sub.add_parser('make', help='черновик -> бесшовная текстура с картами или спрайт')
    m.add_argument('--input', required=True)
    m.add_argument('--name', required=True)
    m.add_argument('--out', required=True)
    m.add_argument('--size', type=int, default=512)
    m.add_argument('--overlap', type=float, default=0.18, help='доля стороны под стык')
    m.add_argument('--normal', type=float, default=2.4, help='сила рельефа')
    m.add_argument('--metallic', type=float, default=0.0)
    m.add_argument('--smoothness', type=float, nargs=2, default=(0.1, 0.35), metavar=('DARK', 'LIGHT'))
    m.add_argument('--keep-light', action='store_true', help='не выравнивать перепад света')
    m.add_argument('--no-maps', action='store_true')
    m.add_argument('--sprite', action='store_true', help='с прозрачностью, без стыков и карт')
    m.set_defaults(run=make)
    c = sub.add_parser('check', help='проверить стыки готовой текстуры')
    c.add_argument('--input', required=True)
    c.add_argument('--preview')
    c.set_defaults(run=check)
    a = p.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else [])
    a.run(a)


# Без этого Blender после ошибки в скрипте выходит с кодом 0, и сбой похож на успех.
try:
    main()
except SystemExit as e:
    if isinstance(e.code, str):
        print(e.code)
    sys.stdout.flush()
    os._exit(e.code if isinstance(e.code, int) else 0 if e.code is None else 1)
except BaseException:
    import traceback
    traceback.print_exc()
    sys.stderr.flush()
    os._exit(1)
