"""The god's voice as wordless babble, like every other voice in the game (formant syllables, no words): a throat the size
of a mountain. Each line's rhythm comes from its text (one or two syllables a word, pauses at commas and full stops)
so the voice breathes with the plate, but nothing in it can be understood. Low glottal pulses at 55-80 Hz through
vowel formants pulled far down, a sub-octave, a slow chorus, rock rumbling under the words, a big hall."""
import os, re, sys
import numpy as np
from scipy import signal
from lib import *

LINES = [
    "А. Вот ты где. Маленький. Шумный.",
    "Ты шёл через мою гору. Каждый твой шаг щекотал мне ладонь.",
    "Внизу ты торгуешь. Монеты звенят до самых облаков, я слышу.",
    "Тысяча монет. Для тебя гора. Для меня пылинка на ногте.",
    "Но ты дошёл. Значит, твоя дверь теперь откроется и в другие места.",
    "Иди. Торгуй. Бросай свои карты в камни мира.",
]
OUT = sys.argv[1] if len(sys.argv) > 1 else "out"
os.makedirs(OUT, exist_ok=True)
R = np.random.default_rng(11)

# vowel formants (Hz, bandwidth) of an ordinary male voice; scaled down for a vast throat
VOWELS = {
    'a': [(730, 90), (1090, 110), (2440, 160)],
    'o': [(570, 80), (840, 100), (2410, 160)],
    'u': [(300, 70), (870, 100), (2240, 160)],
    'e': [(530, 80), (1840, 120), (2480, 160)],
    'y': [(400, 80), (1400, 120), (2300, 160)],
}
THROAT = .66
SPAN = 1.0          # pace: seconds per average syllable is ~.26 * SPAN


def resonate(x, f, bw):
    r = np.exp(-np.pi * bw / SR)
    th = 2 * np.pi * f / SR
    return signal.lfilter([1 - r], [1, -2 * r * np.cos(th), r * r], x)


def glottal(f0):
    """Band-limited pulse train following f0 (Hz per sample), a little jitter and shimmer."""
    f = f0 * (1 + .012 * lp(R.standard_normal(len(f0)), 30) * 8)
    ph = np.cumsum(f) / SR
    saw = 2 * (ph % 1) - 1
    x = lp(saw, 2400, 2)
    x = x - .6 * lp(x, 90, 1) + .4 * np.sin(2 * np.pi * ph)
    return x * (1 + .08 * lp(R.standard_normal(len(f0)), 12) * 6), ph


def syllable(f_from, f_to, dur, vowel, onset):
    n = secs(dur)
    t = np.linspace(0, 1, n)
    f0 = f_from + (f_to - f_from) * (3 * t ** 2 - 2 * t ** 3)
    src, ph = glottal(f0)
    v = sum(resonate(src, f * THROAT, bw * THROAT) * g for (f, bw), g in zip(VOWELS[vowel], (1, .55, .2)))
    sub = np.sin(np.pi * ph) * .55          # one octave under the pitch
    env = adsr(n, .05 if onset != 'm' else .09, .12, 2)
    x = (v / (np.abs(v).max() + 1e-9) + sub) * env
    if onset == 'k':      # a deep knock of stone at the start
        kn = secs(.06); k = lp(R.standard_normal(kn), 380, 3) * np.exp(-np.arange(kn) / secs(.014)) * np.minimum(1, np.arange(kn) / secs(.006)) * .9
        x[:len(k)] += k
    elif onset == 'h':    # breath before the vowel
        h = bp(R.standard_normal(secs(.09)), 250, 1400) * np.hanning(secs(.09)) * .35
        x = np.concatenate([h, x])
    elif onset == 'm':    # a closed-mouth hum leading in
        mn = secs(.1)
        m = resonate(glottal(np.full(mn, f_from))[0], 175, 60)
        m = m / (np.abs(m).max() + 1e-9) * .5 * np.sin(np.pi * np.arange(mn) / mn) ** 2
        ov = secs(.05)      # the hum opens into the vowel: overlapped, no step between them
        y = np.zeros(mn - ov + len(x)); y[:mn] += m; y[mn - ov:] += x
        x = y
    return x


def plan(line):
    """Syllables from the words, pauses from the punctuation: (syllable count, pause after) per word."""
    out = []
    for word, punct in re.findall(r"([\w\-]+)([^\w]*)", line):
        vowels = len(re.findall(r"[аеёиоуыэюяАЕЁИОУЫЭЮЯ]", word))
        n = 1 if vowels <= 2 else 2
        pause = .42 if any(c in punct for c in '.!?') else .2 if ',' in punct else .05
        out.append((n, pause))
    return out


def voice(line, base):
    words = plan(line)
    phrases, cur = [], []
    for w in words:
        cur.append(w)
        if w[1] >= .4:
            phrases.append(cur); cur = []
    if cur:
        phrases.append(cur)
    parts = []
    for p in phrases:
        total = sum(n for n, _ in p)
        k = 0
        for n, pause in p:
            for s in range(n):
                prog = k / max(1, total - 1)
                # a phrase rises a little, then falls into its last syllable
                hi = base * (1 + .12 * np.sin(np.pi * min(1, prog * 1.3)))
                last = k == total - 1
                f_to = base * .78 if last else hi * R.uniform(.94, 1.03)
                dur = (.24 + .08 * R.random() + (.22 if last else 0)) * SPAN
                parts.append(syllable(hi, f_to, dur, R.choice(list(VOWELS), p=[.3, .3, .2, .1, .1]),
                                      R.choice(['', 'k', 'h', 'm'], p=[.35, .2, .25, .2])))
                parts.append(np.zeros(secs(.035)))
                k += 1
            parts.append(np.zeros(secs(pause * SPAN)))
    return np.concatenate(parts)


def god_chain(main):
    main = hp(main, 32)
    def det(k, ms):
        z = signal.resample(main, int(len(main) / k))[:len(main)]
        z = np.pad(z, (secs(ms / 1000), 0))[:len(main)]
        return np.pad(z, (0, len(main) - len(z)))
    cl, cr = det(1.006, 19), det(.994, 29)
    body = main + .5 * lp(main, 170)
    x = np.stack([body + .3 * cl, body + .3 * cr], 1)
    x = lp(x, 4800, 2)
    e = lp(np.abs(main), 5, 1)
    e = e / (e.max() + 1e-9)
    rum = lp(brown(len(main) / SR + .01)[:len(main)], 110, 2) * e * .5
    x += widen(rum, 17)
    x = bass_harmonics(x, .35, 120)
    x = np.tanh(x / (np.abs(x).max() + 1e-9) * 1.5)
    x = np.concatenate([np.zeros((secs(.06), 2)), x])
    x = reverb(x, wet=.34, rt=4.2, dark=2400, pre=.06)
    return master(trim_tail(x, -55), -1.5)


for i, line in enumerate(LINES):
    base = [66, 62, 64, 60, 63, 58][i]
    v = god_chain(voice(line, base))
    write(f"{OUT}/gm_god_babble{i + 1}.wav", v)
    print(i + 1, f"{len(v) / SR:.1f}s")
