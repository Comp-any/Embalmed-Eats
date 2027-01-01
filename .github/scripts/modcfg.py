#!/usr/bin/env python3
"""The mod's settings for the build scripts, from base.json (and the version from modinfo.json).

    eval "$(python3 .github/scripts/modcfg.py)"     sets MODID, MODNAME, NAMESPACE, ASSEMBLY, COMMAND, REPO, GAME_VERSION, VERSION,
                                                    ALSO_PACK, BESIDE, SELFTEST (what smoke.sh types to start the tests)
    python3 .github/scripts/modcfg.py modid         prints one of them

The checks in tools/ read it with load().
"""
import json
import os
import pathlib
import shlex
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
NEEDED = ("modid", "name", "namespace", "assembly", "command", "repo", "gameVersion")


def load(root=ROOT):
    cfg = json.loads((pathlib.Path(root) / "base.json").read_text(encoding="utf-8"))
    missing = [k for k in NEEDED if not cfg.get(k)]
    if missing:
        raise SystemExit(f"::error::base.json has no {', '.join(missing)}")
    return cfg


def selftest(cfg):
    """With tools/harness under "beside" the tests are in a mod of their own (docs/test-mod.md): its command, and only the tests in $SELFTEST_ONLY when that is set."""
    if any(folder.strip("/").endswith("tools/harness") for folder in cfg.get("beside", [])):
        return " ".join(["/selftest", *os.environ.get("SELFTEST_ONLY", "").split()])
    return f"/{cfg['command']} selftest world"


def main():
    cfg = load()
    version = json.loads((ROOT / "modinfo.json").read_text(encoding="utf-8"))["version"]
    values = {"MODID": cfg["modid"], "MODNAME": cfg["name"], "NAMESPACE": cfg["namespace"],
              "ASSEMBLY": cfg["assembly"], "COMMAND": cfg["command"],
              "REPO": cfg["repo"], "GAME_VERSION": cfg["gameVersion"], "VERSION": version,
              "ALSO_PACK": " ".join(cfg.get("alsoPack", [])), "BESIDE": " ".join(cfg.get("beside", [])),
              "SELFTEST": selftest(cfg)}
    if len(sys.argv) > 1:
        print(cfg[sys.argv[1]])
        return
    for name, value in values.items():
        print(f"{name}={shlex.quote(str(value))}")


if __name__ == "__main__":
    main()
