"""Draws the pictures in samples/materials/textures. Everything in them is calculated, so nobody else has rights to them.

    python3 tools/make-sample-textures.py

Needs nothing but Python. The pictures repeat without a seam, because all noise in them wraps around.
"""
import math, os, random, struct, zlib

SIZE = 512
FOLDER = os.path.join(os.path.dirname(__file__), "..", "samples", "materials", "textures")


def noise(seed, cells, down=None):
    """Smooth random numbers from 0 to 1 that repeat after the picture; `cells` across and `down` from top to bottom."""
    down = down or cells
    rng = random.Random(seed)
    grid = [[rng.random() for _ in range(cells)] for _ in range(down)]

    def at(x, y):
        x, y = x / SIZE * cells, y / SIZE * down
        i, j = int(x), int(y)
        s, t = x - i, y - j
        s, t = s * s * (3 - 2 * s), t * t * (3 - 2 * t)
        a, b = grid[j % down], grid[(j + 1) % down]
        top = a[i % cells] * (1 - s) + a[(i + 1) % cells] * s
        return top * (1 - t) + (b[i % cells] * (1 - s) + b[(i + 1) % cells] * s) * t

    return at


def save(name, color):
    rows = bytearray()
    for y in range(SIZE):
        rows.append(0)
        for x in range(SIZE):
            rows.extend(max(0, min(255, round(c))) for c in color(x, y))

    def chunk(kind, content):
        return struct.pack(">I", len(content)) + kind + content + struct.pack(">I", zlib.crc32(kind + content))

    with open(os.path.join(FOLDER, name), "wb") as file:
        file.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", SIZE, SIZE, 8, 2, 0, 0, 0))
                   + chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + chunk(b"IEND", b""))


def brick():
    """8 rows of 4 bricks, every second row moved by half a brick."""
    fine, coarse = noise(1, 128), noise(2, 24)
    shades = [[random.Random(row * 10 + column).random() for column in range(4)] for row in range(8)]

    def color(x, y):
        row = y // 64
        across = (x + (64 if row % 2 else 0)) % SIZE
        inside = min(across % 128, 127 - across % 128, y % 64, 63 - y % 64)
        grain = fine(x, y) - 0.5 + (coarse(x, y) - 0.5) * 0.8
        if inside < 4:
            return [188 + grain * 26, 182 + grain * 26, 170 + grain * 26]
        light = (0.82 + 0.3 * shades[row][across // 128] + grain * 0.22) * (0.86 if inside < 6 else 1)
        return [172 * light, 88 * light, 66 * light]

    return color


def planks():
    """4 boards that lie across, each with its own grain and one joint."""
    grain = [noise(10 + board, 6, 128) for board in range(4)]
    wave = noise(20, 5)

    def color(x, y):
        board, inside = y // 128, y % 128
        joint = (x + board * 197) % SIZE
        line = grain[board](x, (y + wave(x, y) * 22) % SIZE)
        light = 0.8 + 0.09 * ((board * 3) % 4) + 0.26 * (line - 0.5)
        if min(inside, 127 - inside) < 2 or joint < 3:
            light *= 0.45
        return [176 * light, 126 * light, 80 * light]

    return color


def grass():
    # Quiet: what stands on it is what one should look at.
    layers = [(noise(30, 160), 0.24), (noise(31, 64), 0.12), (noise(32, 12), 0.12)]
    yellow = noise(33, 20)

    def color(x, y):
        light = 0.95 + sum((layer(x, y) - 0.5) * weight * 1.6 for layer, weight in layers)
        dry = yellow(x, y) ** 3 * 14
        return [(76 + dry) * light, (108 + dry * 0.5) * light, 56 * light]

    return color


def tiles():
    """8 rows of 8 clay tiles with round lower ends, each row over the one below it."""
    fine, coarse = noise(40, 128), noise(41, 16)
    shades = [[random.Random(900 + row * 10 + column).random() for column in range(8)] for row in range(8)]

    def color(x, y):
        # The lower end of a tile hangs over the next row, so the row above is asked first.
        for row in (y // 64, y // 64 - 1):
            across = (x + (32 if row % 2 else 0)) % SIZE
            side, down = across % 64 - 31.5, y - row * 64
            end = 60 + math.sqrt(max(0, 1 - (side / 32) ** 2)) * 14
            if row == y // 64 - 1 and down >= end:
                shadow = min(1, 0.45 + (down - end) / 22)
                continue
            if row == y // 64:
                above = (x + (32 if (row - 1) % 2 else 0)) % SIZE % 64 - 31.5
                edge = 60 + math.sqrt(max(0, 1 - (above / 32) ** 2)) * 14 - 64
                if y - row * 64 < edge:
                    continue
                shadow = min(1, 0.5 + (y - row * 64 - edge) / 20)
            else:
                shadow = 1
            shade = shades[row % 8][across // 64]
            light = (0.8 + 0.3 * shade + (fine(x, y) - 0.5) * 0.18 + (coarse(x, y) - 0.5) * 0.2) * shadow
            light *= 0.62 if abs(side) > 30.5 else 1.08 - 0.16 * (side / 32) ** 2
            return [176 * light, (84 + 14 * shade) * light, 62 * light]
        return [90, 46, 36]

    return color


if __name__ == "__main__":
    os.makedirs(FOLDER, exist_ok=True)
    for name, color in (("brick.png", brick()), ("planks.png", planks()), ("grass.png", grass()), ("tiles.png", tiles())):
        save(name, color)
