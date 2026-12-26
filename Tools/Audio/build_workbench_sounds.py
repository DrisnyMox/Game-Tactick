"""Собирает звуки верстака из живых записей Tools/Audio/Workbench (CC0, источники в Docs/WorkbenchFoley.md).

"<Blender>/blender.exe" --background --factory-startup --python Tools/Audio/build_workbench_sounds.py

Blender нужен только ради Python с numpy и чтением OGG (модуль aud). Синтеза тонов здесь нет: записи режутся,
сдвигаются по высоте передискретизацией, чуть смягчаются сверху и получают отзвук небольшой мастерской.
"""
import os
import wave

import aud
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SOURCE = os.path.join(ROOT, "Tools", "Audio", "Workbench")
TARGET = os.path.join(ROOT, "Assets", "Audio", "Generated")
RATE = 48000

# Обертон наковальни 1478 Гц ложится на обертон тибетского колокольчика 1365 Гц: удар и звон звучат в лад
ANVIL_PITCH = 1365 / 1478
# Маленький колокольчик 4032 Гц опускаем к шестой гармонике тибетского (478 Гц), иначе он пищит
SMALL_BELL_PITCH = 6 * 478 / 4032


def load(name, folder=SOURCE):
    sound = aud.Sound(os.path.join(folder, name))
    return sound.data().astype(np.float64).mean(axis=1), int(sound.specs[0])


def resample(x, count):
    spectrum = np.fft.rfft(x)
    out = np.zeros(count // 2 + 1, complex)
    n = min(len(spectrum), len(out))
    out[:n] = spectrum[:n]
    return np.fft.irfft(out, count) * (count / len(x))


def cut(source, start, length, pitch=1.0, fade_in=0.002, fade_out=0.08):
    """Кусок записи с высотой pitch. length — длина в игре, в секундах."""
    x, rate = source
    pad = 0.02
    begin = max(0, int((start - pad) * rate))
    part = x[begin:int((start + length * pitch + pad) * rate)]
    part = resample(part, int(len(part) * RATE / rate / pitch))
    skip = int((start - begin / rate) / pitch * RATE)
    part = part[skip:skip + int(length * RATE)].copy()
    a, b = int(fade_in * RATE), min(int(fade_out * RATE), len(part))
    part[:a] *= np.sin(np.linspace(0, np.pi / 2, a)) ** 2
    part[-b:] *= np.cos(np.linspace(0, np.pi / 2, b)) ** 2
    return part


def shape(x, low_cut=0.0, soften=None, top=None):
    """Плавная правка тембра: срез гула, полка (частота, дБ) и мягкий срез верха."""
    n = len(x) * 2
    f = np.fft.rfftfreq(n, 1 / RATE)
    gain = np.ones_like(f)
    if low_cut:
        gain *= 1 / np.sqrt(1 + (low_cut / np.maximum(f, 1e-3)) ** 4)
    if soften:
        hz, db = soften
        gain *= 10 ** (db / 20 / (1 + (hz / np.maximum(f, 1e-3)) ** 4))
    if top:
        gain *= 1 / np.sqrt(1 + (f / top) ** 6)
    return np.fft.irfft(np.fft.rfft(x, n) * gain, n)[:len(x)]


def level(x, db):
    """Пик на заданном уровне: слои разных записей сводятся предсказуемо."""
    return x * (10 ** (db / 20) / np.abs(x).max())


def mix(length, *layers):
    out = np.zeros(int(length * RATE))
    for at, x in layers:
        i = int(at * RATE)
        part = x[:len(out) - i]
        out[i:i + len(part)] += part
    return out


def room(x, amount, seconds=0.45, seed=7):
    """Отзвук дощатой мастерской: плотный и глухой, без эха."""
    rng = np.random.default_rng(seed)
    n = int(seconds * RATE)
    t = np.arange(n) / RATE
    tail = rng.standard_normal(n) * np.exp(-6.9 * t / seconds) * (1 - np.exp(-t / 0.006))
    tail = shape(tail, low_cut=220, top=3200)
    tail /= np.sqrt((tail ** 2).sum())
    size = len(x) + n
    wet = np.fft.irfft(np.fft.rfft(x, size) * np.fft.rfft(tail, size), size)[:len(x)]
    return x + amount * wet


def save(name, x, loudness, peak=0.75):
    """loudness — громкость самых громких 0,2 с (дБ): дубли с разной остротой удара звучат ровно."""
    end = int(0.06 * RATE)
    x = x.copy()
    x[-end:] *= np.linspace(1, 0, end) ** 2
    window = int(0.2 * RATE)
    power = np.convolve(x ** 2, np.ones(window) / window, "valid").max()
    x *= min(10 ** (loudness / 20) / np.sqrt(power), peak / np.abs(x).max())
    data = np.round(x * 32767).astype("<i2")
    path = os.path.join(TARGET, name + ".wav")
    with wave.open(path, "wb") as f:
        f.setnchannels(1)
        f.setsampwidth(2)
        f.setframerate(RATE)
        f.writeframes(data.tobytes())
    print(f"{name}: {len(x) / RATE:.2f} с, пик {np.abs(x).max():.2f}, rms {np.sqrt((x ** 2).mean()):.3f}")


anvil = load("anvil_alan3809_103071.ogg")
tools = load("toolbox_greekirish_265311.ogg")
wrench = load("wrench_anthousai_399011.ogg")
small = load("bell_steffcaffrey_452379.ogg")
tibetan = load("tibetan_steaq_346328.ogg")
planks = load("Wood_01.wav", os.path.join(ROOT, "Assets", "Audio", "Footsteps"))


def onset(source, near, span=0.12):
    """Точное начало удара рядом с near: первый отсчёт в 1/8 от пика."""
    x, rate = source
    a = max(0, int((near - span) * rate))
    part = np.abs(x[a:int((near + span) * rate)])
    return (a + int(np.argmax(part > part.max() / 8))) / rate - 0.002


def strike(near, pitch=1.0, length=0.62):
    x = cut(anvil, onset(anvil, near), length, ANVIL_PITCH * pitch, 0.001, 0.25)
    return shape(x, low_cut=90, soften=(2700, -13), top=7500)


def bench():
    """Глухая отдача доски верстака под молотом."""
    x = cut(planks, 0.0, 0.3, 0.72, 0.001, 0.2)
    return shape(x, low_cut=70, top=900)


def rattle(near, length, pitch=1.0):
    x = cut(tools, onset(tools, near), length, pitch, 0.003, length * 0.5)
    return shape(x, low_cut=160, soften=(4000, -4), top=9000)


def clicks(pitch=1.0):
    return shape(cut(wrench, 0.02, 0.1, pitch, 0.002, 0.02), low_cut=300, soften=(5000, -9), top=9000)


def bell(pitch, length):
    x = cut(tibetan, max(0.0, onset(tibetan, 0.05)), length, pitch, 0.002, length * 0.75)
    # У записи сильнее всего нижний тон, и один он похож на электронный сигнал. Поднимаем живые обертоны
    return shape(x, low_cut=150, soften=(900, 12), top=8000)


def tap(pitch=1.0):
    """Касание металла в начале звона: слышно, что колокольчик ударили, а не включили."""
    return strike(15.67, pitch, 0.5)


def sparkle(length):
    x = cut(small, 0.0, length, SMALL_BELL_PITCH, 0.002, length * 0.7)
    return shape(x, top=7000)


# Изготовление вещи: инструмент лёг в руку, ключ провернулся, один удар молота. Удар совпадает с появлением вещи
for i, (hit, tool, tune) in enumerate(((3.2, 5.70, 1.0), (5.99, 13.58, 0.972), (9.3, 21.05, 1.029)), 1):
    x = mix(0.95, (0.0, level(clicks(tune), -13)), (0.02, level(rattle(tool, 0.2), -15)),
            (0.095, level(strike(hit, tune), -1)), (0.093, level(bench(), -5)),
                (0.29, level(rattle(tool + 0.24, 0.2), -23)))
    save(f"WorkbenchCraft_{i}", room(x, 0.32), -19)

# Припасы: молота нет, детали и готовая партия ложатся в ящик
for i, (first, second) in enumerate(((10.57, 23.58), (13.58, 24.71)), 1):
    x = mix(0.75, (0.0, level(clicks(0.95 + 0.06 * i), -12)), (0.05, level(rattle(first, 0.2), -8)),
            (0.19, level(rattle(second, 0.34, 0.94), -1)), (0.19, level(bench(), -9)))
    save(f"WorkbenchSupply_{i}", room(x, 0.3), -20)

save("WorkbenchReady", room(mix(1.5, (0.0, level(bell(1.0, 1.4), -1)), (0.0, level(tap(), -9))), 0.2), -24)
save("WorkbenchRare", room(mix(2.1, (0.0, level(bell(1.0, 1.9), -2)), (0.0, level(tap(), -9)),
                               (0.13, level(bell(1.5, 1.8), -4)), (0.13, level(tap(1.12), -12)),
                               (0.26, level(sparkle(1.3), -20))), 0.24), -22)
save("WorkbenchLevelUp", room(mix(2.7, (0.0, level(bell(0.75, 2.2), -3)), (0.0, level(tap(0.8), -9)),
                                  (0.15, level(bell(1.0, 2.2), -3)), (0.15, level(tap(), -11)),
                                  (0.30, level(bell(1.5, 2.3), -2)), (0.30, level(tap(1.12), -12)),
                                  (0.42, level(sparkle(1.6), -20))), 0.28), -21)
