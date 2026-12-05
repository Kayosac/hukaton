"""Anthill ceiling collapse: the warning rumble (dust trickles, earth groans) and the crash of the fall
(a heavy earth thud, stones knocking as they land, gravel settling). Synthesized, mono 44.1 kHz.
Run in the cloud (needs numpy + scipy): python3 collapse_sounds.py <out dir>"""
import numpy as np, wave, os, sys
from scipy.signal import butter, sosfilt
SR = 44100
OUT = sys.argv[1] if len(sys.argv) > 1 else '.'

def bp(x, lo, hi, order=2): return sosfilt(butter(order, [lo, hi], 'bandpass', fs=SR, output='sos'), x)
def lp(x, hz, order=2): return sosfilt(butter(order, hz, 'lowpass', fs=SR, output='sos'), x)
def hp(x, hz, order=2): return sosfilt(butter(order, hz, 'highpass', fs=SR, output='sos'), x)
def norm(x, rms):
    """Scaled to a given loudness (RMS over the part that sounds)."""
    live = x[np.abs(x) > 1e-4]
    return x * (rms / (np.sqrt(np.mean(live ** 2)) + 1e-12)) if len(live) else x
def env(n, decay): return np.exp(-np.arange(n) / SR * decay)
def modal(seconds, partials, rng):
    n = int(SR * seconds); t = np.arange(n) / SR; y = np.zeros(n)
    for hz, amp, decay in partials: y += amp * np.sin(2 * np.pi * hz * t + rng.uniform(0, 6.28)) * env(n, decay)
    return y
def add(y, at, piece):
    at = int(at)
    if at >= len(y): return
    m = min(len(piece), len(y) - at); y[at:at + m] += piece[:m]

def stone_knock(rng, base, gain):
    """One stone landing on packed earth: a short dull tock, a little click, a soft low body."""
    tock = modal(.09, [(base, 1, 110), (base * 1.79, .55, 150), (base * 2.83, .3, 210)], rng)
    click = lp(rng.standard_normal(int(SR * .02)), 3500) * env(int(SR * .02), 300) * 1.8
    body = modal(.12, [(base * .23, .6, 55)], rng)
    n = max(len(tock), len(body)); y = np.zeros(n)
    y[:len(tock)] += tock; y[:len(click)] += click; y[:len(body)] += body
    return y * gain

def trickle(rng, seconds, rate, lo=1800, hi=6500):
    """Grit and dry earth pouring: sparse tiny clicks, denser as rate grows (rate: per-sample curve of grains/s)."""
    n = int(SR * seconds); y = np.zeros(n)
    t = 0.0
    while True:
        r = max(1.0, float(rate(min(1, t / seconds))))
        t += rng.exponential(1 / r)
        if t >= seconds: break
        g = rng.standard_normal(int(SR * .004)) * env(int(SR * .004), 1400) * rng.uniform(.2, 1)
        add(y, t * SR, g)
    return bp(y, lo, hi)

def rumble(seed, seconds=1.5):
    """The warning: the vault groans and gives, dust and grit start to pour."""
    rng = np.random.default_rng(seed); n = int(SR * seconds); t = np.arange(n) / SR
    # Deep groan of the earth: low noise with a slow, uneven swell.
    low = lp(rng.standard_normal(n), 140, 4)
    swell = np.clip(t / (seconds * .55), 0, 1) ** 1.5
    swell *= 1 + .35 * np.sin(2 * np.pi * rng.uniform(3, 5) * t + rng.uniform(0, 6)) * np.sin(2 * np.pi * .9 * t)
    groan = low * swell
    groan /= np.abs(groan).max() + 1e-9
    # A muffled creak: pitched resonance gliding down, as packed earth shears.
    f = rng.uniform(95, 130) * (1 - .25 * t / seconds)
    creak = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.clip((t - .25) / .3, 0, 1) * np.exp(-np.clip(t - .55, 0, None) * 4)
    creak = lp(creak * (1 + .6 * rng.standard_normal(n) * .2), 600)
    # Grit pouring, thin at first, heavier towards the fall.
    grit = trickle(rng, seconds, lambda u: 40 + 900 * u ** 2)
    # Two or three cracks of the vault giving way.
    y = norm(groan, .30) + norm(creak, .07) + norm(grit, .035)
    for k in range(int(rng.integers(2, 4))):
        at = rng.uniform(.2, seconds * .8)
        crack = hp(rng.standard_normal(int(SR * .05)), 300) * env(int(SR * .05), 90)
        crack = norm(lp(crack, 2000), rng.uniform(.12, .2))
        add(y, at * SR, crack)
        # A clod or two drops right after a crack.
        add(y, (at + rng.uniform(.05, .2)) * SR, stone_knock(rng, rng.uniform(600, 1100), rng.uniform(.12, .25)))
    fade_in = np.clip(t / .12, 0, 1)
    tail = np.clip((seconds - t) / .25, 0, 1)
    return y * fade_in * tail

def crash(seed, seconds=2.2):
    """The fall lands: a heavy thud of earth, chunks knocking down around it, gravel and dust settling."""
    rng = np.random.default_rng(seed); n = int(SR * seconds); y = np.zeros(n); t = np.arange(n) / SR
    # The mass of earth hitting the floor: a low thump with a very short attack.
    thump = modal(.9, [(rng.uniform(42, 55), 1, 7), (rng.uniform(70, 90), .7, 11), (rng.uniform(120, 150), .4, 18)], rng)
    thump *= np.clip(np.arange(len(thump)) / (SR * .004), 0, 1)
    add(y, 0, norm(thump, .30))
    # The burst of it: broadband noise, dark (earth, not glass).
    burst = lp(rng.standard_normal(int(SR * .5)), 1600, 4) * env(int(SR * .5), 11)
    add(y, 0, norm(burst, .16))
    # Chunks landing all round, most in the first half second.
    for k in range(int(rng.integers(14, 22))):
        at = .015 + rng.exponential(.32)
        if at > seconds - .3: continue
        add(y, at * SR, stone_knock(rng, rng.uniform(260, 900), rng.uniform(.25, .7) * np.exp(-at * .9)))
    # Bounces: a few small ones later, quieter.
    for k in range(int(rng.integers(4, 8))):
        at = rng.uniform(.4, 1.4)
        add(y, at * SR, stone_knock(rng, rng.uniform(800, 1500), rng.uniform(.08, .18)))
    # Gravel and earth settling: a hiss that dies away, and grit pouring a little longer.
    settle = norm(bp(rng.standard_normal(n), 200, 2500) * env(n, 2.6), .06)
    grit = norm(trickle(rng, seconds, lambda u: 1400 * (1 - u) ** 2 + 30), .02)
    y += settle + grit
    tail = np.clip((seconds - t) / .3, 0, 1)
    return y * tail

def save(name, y, peak=.89):
    y = y - np.mean(y)
    y = y / max(1e-9, np.abs(y).max()) * peak
    fade = int(SR * .005); y[-fade:] *= np.linspace(1, 0, fade)
    with wave.open(os.path.join(OUT, name + '.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes((y * 32767).astype('<i2').tobytes())

os.makedirs(OUT, exist_ok=True)
save('anthill_collapse_rumble_01', rumble(101)); save('anthill_collapse_rumble_02', rumble(102, 1.6))
save('anthill_collapse_crash_01', crash(201)); save('anthill_collapse_crash_02', crash(202, 2.4)); save('anthill_collapse_crash_03', crash(203, 2.0))
