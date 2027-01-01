#!/usr/bin/env python3
"""Prints a mod's section of Vintage Doctor's check-up and fails when there is a problem in it.

    doctor-verdict.py startup-checkup.txt "My Mod"

A line starting with a cross is a problem, "(not loaded)" after the name means the game refused the mod, and a problem in
the game's own section that names the mod counts too. Warnings are printed and don't fail.
"""
import re
import sys

PROBLEM = "\u2716"


def sections(text):
    found, title = {}, None
    for line in text.splitlines():
        m = re.match(r"== (.*) ==\s*$", line)
        if m:
            title = m.group(1)
            found[title] = []
        elif title is not None:
            found[title].append(line)
    return found


def verdict(text, name):
    """(lines to print, whether it is all right)"""
    all_of_it = sections(text)
    if not all_of_it:
        return ["the check-up has no sections"], False
    mine = {t: lines for t, lines in all_of_it.items() if re.fullmatch(re.escape(name) + r" (\S+|\(not loaded\))", t)}
    out, good = [], True
    for title, lines in mine.items():
        out += [f"== {title} =="] + lines
        if title.endswith("(not loaded)") or any(line.lstrip().startswith(PROBLEM) for line in lines):
            good = False
    for title, lines in all_of_it.items():
        if title.startswith("The game"):
            named = [line for line in lines if line.lstrip().startswith(PROBLEM) and name.lower() in line.lower()]
            if named:
                out += [f"== {title} =="] + named
                good = False
    return out or [f"{name} has no section of its own: nothing found against it"], good


if __name__ == "__main__":
    try:
        with open(sys.argv[1], encoding="utf-8") as f:
            lines, ok = verdict(f.read(), sys.argv[2])
    except OSError as e:
        lines, ok = [f"no check-up to read: {e}"], False
    print("\n".join(lines))
    sys.exit(0 if ok else 1)
