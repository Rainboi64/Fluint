"""Compares two results of fluintRun or Fluint.Browser.Desktop: are the places the same to the last bit, and if not, how far apart?

    python3 compare.py desktop.txt page.txt
"""
import math, sys


def read(path):
    lines = open(path).read().splitlines()
    return lines[:2], dict(line.split(" | ") for line in lines[2:] if " | " in line)


(first, one), (second, other) = map(read, sys.argv[1:])
print("  " + first[0], "|", first[1])
print("  " + second[0], "|", second[1])
same = sum(one[name] == other.get(name) for name in one)
print(f"  {same} of {len(one)} the same to the last bit" + ("" if one.keys() == other.keys() else "; NOT the same things"))
apart = []
for name in one.keys() & other.keys():
    if name.startswith("cells"):
        if one[name] != other[name]:
            print("  " + name, one[name], "|", other[name])
        continue
    a, b = (list(map(float, values[name].split())) for values in (one, other))
    turn = 1 if a == b else abs(sum(x * y for x, y in zip(a[3:], b[3:])))
    apart.append((math.dist(a[:3], b[:3]), math.degrees(2 * math.acos(min(turn, 1))), name))
if apart:
    print(f"  furthest apart: {max(apart)[0]:.3g} m ({max(apart)[2]}); turned: {max(entry[1] for entry in apart):.3g} degrees")
