"""
Из чего собираются поверхности: шум, ячейки, швы, сколы, потёки. Всё считается по кругу, поэтому стыка нет сразу,
а цвет, рельеф и гладкость берутся из одних и тех же масок и совпадают точка в точку.

Координаты u (вправо) и v (вверх) идут от 0 до 1 на плитку, высота - в долях ширины плитки.
"""
import numpy as np


def rgb(text):
    """Цвет из записи 'RRGGBB'."""
    return np.array([int(text[i:i + 2], 16) for i in (0, 2, 4)], dtype=np.float32) / 255.0


def step(lo, hi, x):
    t = np.clip((x - lo) / (hi - lo), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def mix(a, b, t):
    """Смешивает поля или цвета; маска - поле."""
    if np.ndim(a) == 3 or np.ndim(b) == 3 or np.shape(a) == (3,) or np.shape(b) == (3,):
        t = np.asarray(t)[..., None]
    return a + (b - a) * t


def ramp(t, *colors):
    """Плавный переход через цвета, t от 0 до 1."""
    stops = np.linspace(0.0, 1.0, len(colors))
    table = np.array([rgb(c) for c in colors])
    return np.stack([np.interp(t, stops, table[:, i]) for i in range(3)], axis=-1).astype(np.float32)


def blur(field, sigma):
    """Размытие по кругу, sigma в долях плитки."""
    n = field.shape[0]
    fy, fx = np.fft.fftfreq(n)[:, None], np.fft.rfftfreq(n)[None, :]
    kernel = np.exp(-2.0 * (np.pi * sigma * n) ** 2 * (fx * fx + fy * fy))
    return np.fft.irfft2(np.fft.rfft2(field) * kernel, s=field.shape).astype(np.float32)


def cover(field, share, soft=0.02):
    """Маска, которая занимает заданную долю плитки: порог подбирается сам, soft - мягкость края."""
    level = np.quantile(field[::4, ::4], 1.0 - share)
    return step(level - soft, level + soft, field)


def drips(mask, length):
    """Потёки вниз от маски, length в долях плитки."""
    n = mask.shape[0]
    decay = float(np.exp(-1.0 / (length * n)))
    out, row = np.empty_like(mask), np.zeros(n, dtype=np.float32)
    # Два круга: потёк с нижнего края продолжается сверху плитки.
    for y in list(range(n - 1, -1, -1)) * 2:
        row = np.maximum(mask[y], row * decay)
        out[y] = row
    return out


def level(field):
    """Раскладывает значения поровну от 0 до 1: тогда порог по маске равен доле закрытой площади."""
    marks = np.quantile(field[::2, ::2], np.linspace(0.0, 1.0, 257))
    return np.interp(field, marks, np.linspace(0.0, 1.0, 257)).astype(np.float32)


class Surface:
    """Плитка n x n точек. Каждый вызов шума берёт своё зерно, повторный запуск даёт ту же картинку."""

    def __init__(self, n, seed):
        self.n = n
        self.rng = np.random.default_rng(seed)
        axis = (np.arange(n, dtype=np.float32) + 0.5) / n
        self.u, self.v = np.meshgrid(axis, axis)

    def noise(self, px, py=None, u=None, v=None):
        """Один слой шума Перлина, px и py - целое число волн на плитку, примерно от -1 до 1."""
        py = py or px
        x, y = (self.u if u is None else u) * px, (self.v if v is None else v) * py
        angle = self.rng.random((py, px)) * 2.0 * np.pi
        gx, gy = np.cos(angle).astype(np.float32), np.sin(angle).astype(np.float32)
        x0, y0 = np.floor(x), np.floor(y)
        fx, fy = (x - x0).astype(np.float32), (y - y0).astype(np.float32)
        x0, y0 = x0.astype(np.int32) % px, y0.astype(np.int32) % py
        x1, y1 = (x0 + 1) % px, (y0 + 1) % py
        sx, sy = fx ** 3 * (fx * (fx * 6 - 15) + 10), fy ** 3 * (fy * (fy * 6 - 15) + 10)
        a = gx[y0, x0] * fx + gy[y0, x0] * fy
        b = gx[y0, x1] * (fx - 1) + gy[y0, x1] * fy
        c = gx[y1, x0] * fx + gy[y1, x0] * (fy - 1)
        d = gx[y1, x1] * (fx - 1) + gy[y1, x1] * (fy - 1)
        low, high = a + (b - a) * sx, c + (d - c) * sx
        return (low + (high - low) * sy) * 1.5

    def fbm(self, px, py=None, octaves=6, gain=0.5, u=None, v=None):
        """Шум со всё более мелкими деталями; слои мельче трёх точек пропускаются."""
        py = py or px
        out, amp, total = 0.0, 1.0, 0.0
        for i in range(octaves):
            if max(px, py) * 2 ** i * 3 > self.n:
                break
            out = out + self.noise(px * 2 ** i, py * 2 ** i, u, v) * amp
            total += amp
            amp *= gain
        return out / total

    def warp(self, px, amount, octaves=4):
        """Сдвинутые координаты: ровные линии становятся живыми."""
        return self.u + self.fbm(px, octaves=octaves) * amount, self.v + self.fbm(px, octaves=octaves) * amount

    def cells(self, count, jitter=0.8, u=None, v=None):
        """Ячейки Вороного: расстояние до границы (доли плитки) и случайное число ячейки."""
        x, y = (self.u if u is None else u) * count, (self.v if v is None else v) * count
        px = 0.5 + (self.rng.random((count, count)) - 0.5) * jitter
        py = 0.5 + (self.rng.random((count, count)) - 0.5) * jitter
        ident = self.rng.random((count, count)).astype(np.float32)
        x0, y0 = np.floor(x).astype(np.int32), np.floor(y).astype(np.int32)
        best = np.full(x.shape, 9.0, dtype=np.float32)
        bx, by, who = np.zeros_like(best), np.zeros_like(best), np.zeros_like(best)
        near = [(i, j) for j in (-1, 0, 1) for i in (-1, 0, 1)]
        points = []
        for i, j in near:
            cx, cy = (x0 + i) % count, (y0 + j) % count
            dx = (x0 + i + px[cy, cx] - x).astype(np.float32)
            dy = (y0 + j + py[cy, cx] - y).astype(np.float32)
            points.append((dx, dy))
            d = dx * dx + dy * dy
            hit = d < best
            best = np.where(hit, d, best)
            bx, by = np.where(hit, dx, bx), np.where(hit, dy, by)
            who = np.where(hit, ident[cy, cx], who)
        edge = np.full(x.shape, 9.0, dtype=np.float32)
        for dx, dy in points:
            ex, ey = dx - bx, dy - by
            size = np.sqrt(ex * ex + ey * ey)
            line = ((dx + bx) * ex + (dy + by) * ey) * 0.5 / np.maximum(size, 1e-6)
            edge = np.where(size > 1e-4, np.minimum(edge, line), edge)
        return edge / count, who

    def pebbles(self, count, share, small, large):
        """Окатанные камешки: выпуклость от 0 до 1 и случайное число камня. share - доля занятых ячеек."""
        shape, who = np.zeros_like(self.u), np.zeros_like(self.u)
        rough = self.fbm(40, octaves=2)
        for cy, cx in np.argwhere(self.rng.random((count, count)) < share):
            size, ident = self.rng.uniform(small, large), self.rng.random()
            turn, flat = self.rng.random() * np.pi, self.rng.uniform(0.55, 0.95)
            x = (self.u - (cx + self.rng.random()) / count + 0.5) % 1.0 - 0.5
            y = (self.v - (cy + self.rng.random()) / count + 0.5) % 1.0 - 0.5
            a, b = x * np.cos(turn) + y * np.sin(turn), y * np.cos(turn) - x * np.sin(turn)
            dome = 1.0 - (a / size) ** 2 - (b / size / flat) ** 2 + 0.5 * rough
            dome = np.sqrt(np.clip(dome, 0.0, 1.0)) * (np.abs(a) < 2 * size) * (np.abs(b) < 2 * size)
            who = np.where(dome > shape, ident, who)
            shape = np.maximum(shape, dome)
        return shape.astype(np.float32), who

    def per_cell(self, index, count):
        """Случайное число от 0 до 1 на каждый номер доски, листа или ряда."""
        return self.rng.random(count).astype(np.float32)[index % count]


def shade(albedo, height, depth):
    """Лёгкое затемнение впадин: свет в игре их сам не закроет. depth - глубина, которая считается щелью."""
    cavity = np.clip((blur(height, 0.006) - height) / depth, 0.0, 1.0) * 0.6
    cavity += np.clip((blur(height, 0.025) - height) / (depth * 2.0), 0.0, 1.0) * 0.4
    return albedo * (1.0 - 0.45 * np.clip(cavity, 0.0, 1.0))[..., None]


def normal_map(height):
    """Рельеф в нормали (зелёный вверх, как ждёт Unity)."""
    n = height.shape[0]
    dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * n * 0.5
    dy = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) * n * 0.5
    out = np.stack([-dx, -dy, np.ones_like(dx)], axis=-1)
    return out / np.linalg.norm(out, axis=-1, keepdims=True)
