#!/usr/bin/env python3
"""Keeps the pictures of checks small. A picture keeps its size in pixels; only the PNG becomes a JPEG (about a tenth).

keep-small.py check FOLDER LOG EXIT   after one check: only if it passed (exit 0, some "ok", no "FAIL", no crash)
keep-small.py films ROOT SINCE        folders of film frames (0001.png ...) in ROOT, made after the file SINCE and untouched for 3 hours

Pictures of a failed check stay PNG. Text and numbers are never touched. KEEP_PNG=1 turns it off (to compare pixels).
A PNG is removed only after its JPEG has been read back with the same width and height.
"""
import os, re, shutil, subprocess, sys, tempfile, time

def size(paths):
    out = subprocess.run(["sips", "-g", "pixelWidth", "-g", "pixelHeight", *paths], capture_output=True, text=True).stdout
    found, at = {}, None
    for line in out.splitlines():
        if line.startswith("/"): at = line.strip()
        elif at and (m := re.match(r"\s+pixel(?:Width|Height): (\d+)", line)): found.setdefault(os.path.basename(at), []).append(m[1])
    return found

def shrink(folder):
    folder = os.path.realpath(folder); done = saved = 0
    names = sorted(n for n in os.listdir(folder) if n.endswith(".png") and not os.path.islink(os.path.join(folder, n)) and not os.path.exists(os.path.join(folder, n[:-4] + ".jpg")))
    for k in range(0, len(names), 40):
        part = names[k:k + 40]; box = tempfile.mkdtemp(prefix=".small-", dir=folder)
        try:
            paths = [os.path.join(folder, n) for n in part]
            subprocess.run(["sips", "-s", "format", "jpeg", "-s", "formatOptions", "85", *paths, "--out", box], capture_output=True)
            new = [os.path.join(box, n[:-4] + ".jpg") for n in part]; new = [p for p in new if os.path.exists(p) and os.path.getsize(p) > 0]
            before, after = size(paths), size(new) if new else {}
            for n, path in zip(part, paths):
                j = n[:-4] + ".jpg"
                if len(before.get(n, [])) != 2 or before[n] != after.get(j): print(f"keep-small: {path} stays PNG", file=sys.stderr); continue
                was = os.path.getsize(path); os.replace(os.path.join(box, j), os.path.join(folder, j)); os.unlink(path)
                done += 1; saved += was - os.path.getsize(os.path.join(folder, j))
        finally: shutil.rmtree(box, ignore_errors=True)
    return done, saved

def main(a):
    if os.environ.get("KEEP_PNG") == "1": return
    if len(a) == 4 and a[0] == "check":
        if not os.path.isdir(a[1]): return
        log = open(a[2], errors="replace").read()
        if a[3] != "0" or not re.search(r"^ok", log, re.M) or re.search(r"^FAIL|Unhandled", log, re.M): return
        if any(re.fullmatch(r"\d{4}\.png", n) for n in os.listdir(a[1])): return # a film: its GIF may not be made yet
        shrink(a[1])
    elif len(a) == 3 and a[0] == "films":
        since, now, many, saved = os.path.getmtime(a[2]), time.time(), 0, 0
        for d in os.scandir(a[1]):
            if not d.is_dir(follow_symlinks=False) or not since < d.stat().st_mtime < now - 3 * 3600: continue
            if sum(1 for n in os.listdir(d.path) if re.fullmatch(r"\d{4}\.png", n)) < 30: continue
            n, b = shrink(d.path); many += n; saved += b
        if many: print(f"keep-small: {many} film frames made small, {saved / 2**30:.1f} GiB saved")
        free = shutil.disk_usage(a[1]).free / 2**30
        if free < 60: print(f"keep-small: only {free:.0f} GiB free on this disk")
    else: sys.exit(__doc__)

main(sys.argv[1:])
