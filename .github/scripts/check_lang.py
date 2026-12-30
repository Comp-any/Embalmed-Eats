#!/usr/bin/env python3
"""Checks that every text the code asks for is in assets/embalmedeats/lang/en.json.

Finds T(lang, "key"...) / DoctorText.T(..., "key"...) (texts "embalmedeats:doctor-<key>") and
Lang.Get/GetL/HasTranslation("embalmedeats:<key>") in the C# code. Keys put together at run time ("doctor-reason-" + reason) are checked by the self-test instead.
Also checks that a text's {n} places are no more than the arguments passed, where the call is on one line.
And that no text, and no string in the code, has a character the game's fonts can't draw (game-font-chars.txt,
the same list as Vintage Doctor's and Base's): the game has no second font to fall back on, so arrows, ticks,
warning signs and small triangles are empty boxes in chat and windows on many computers. A line of code ending in
"font-ok: why" is let be (Vintage Doctor's marks in what it is sent: it draws those itself).
Exit 1 when something is missing.
"""
import json
import pathlib
import re
import sys

root = pathlib.Path(__file__).resolve().parents[2]
lang = json.loads((root / "assets/embalmedeats/lang/en.json").read_text(encoding="utf-8"))

doctor_call = re.compile(r'\bT\(\s*(?:lang|lang \?\? "en"|"en")\s*,\s*"([a-z0-9-]+)"((?:[^()]|\([^()]*\))*)\)')
full_key = re.compile(r'Lang\.(?:Get|GetL|HasTranslation)\((?:[^,()"]+,\s*)?"embalmedeats:([a-z0-9-]+)"')

problems = []
seen = 0
doctor_key = re.compile(r'\bT\(\s*(?:lang|lang \?\? "en"|"en")\s*,\s*"([a-z0-9-]+)"')

for cs in sorted((root / "src").rglob("*.cs")):
    text = cs.read_text(encoding="utf-8")
    where = cs.relative_to(root)
    for m in doctor_key.finditer(text):
        if m.group(1).endswith("-"):  # a prefix put together at run time
            continue
        seen += 1
        if "doctor-" + m.group(1) not in lang:
            problems.append(f"{where}: missing text doctor-{m.group(1)}")
    # The number of arguments, where the call is simple enough to read (one level of brackets inside)
    for m in doctor_call.finditer(text):
        key = "doctor-" + m.group(1)
        if key not in lang:
            continue
        places = {int(n) for n in re.findall(r"\{(\d+)\}", lang[key])}
        rest = m.group(2).strip()
        args = 0 if not rest else len([a for a in re.split(r",(?![^(]*\))", rest.lstrip(",")) if a.strip()])
        if places and max(places) >= args:
            problems.append(f"{where}: {key} has {{{max(places)}}} but only {args} argument(s) are passed")
    for m in full_key.finditer(text):
        key = m.group(1)
        if key.endswith("-"):
            continue
        seen += 1
        if key not in lang:
            problems.append(f"{where}: missing text {key}")

# Characters the game can draw
drawable = set("\n\t")
for line in (root / ".github/scripts/game-font-chars.txt").read_text(encoding="utf-8").splitlines():
    if line.startswith("#"):
        continue
    for word in line.split():
        first, _, last = word.partition("-")
        drawable.update(chr(c) for c in range(int(first, 16), int(last or first, 16) + 1))


def undrawable(text):
    return ", ".join(sorted({f"'{c}' U+{ord(c):04X}" for c in text if c not in drawable}))


literal = re.compile(r'"((?:[^"\\]|\\.)*)"')
for key, value in lang.items():
    if bad := undrawable(value):
        problems.append(f"lang {key}: {bad} can't be drawn by the game (an empty box)")
for cs in sorted((root / "src").rglob("*.cs")):
    where = cs.relative_to(root)
    for n, line in enumerate(cs.read_text(encoding="utf-8").splitlines(), 1):
        code = line.split("//")[0] if "font-ok:" not in line else ""
        for s in literal.findall(code):
            s = re.sub(r"\\u([0-9A-Fa-f]{4})", lambda m: chr(int(m.group(1), 16)), s)
            if bad := undrawable(s):
                problems.append(f"{where}:{n}: {bad} can't be drawn by the game (an empty box); end the line with // font-ok: why if it never reaches the screen as it is")

print(f"{seen} text uses checked against {len(lang)} texts")
for p in problems:
    print("::error::" + p)
sys.exit(1 if problems else 0)
