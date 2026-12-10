#!/usr/bin/env python3
"""Minimal X11 driver (XTEST) for the headless Linux run: click X Y [N] | scroll X Y N | type TEXT | key NAME | shot FILE.
Needs python-xlib and ImageMagick `import`. DISPLAY must point at the Xvfb."""
import sys, os, time, subprocess
from Xlib import X, display, XK
from Xlib.ext import xtest
d = display.Display()
def click(x, y, n=1):
    d.screen().root.warp_pointer(x, y); d.sync(); time.sleep(.15)
    for _ in range(n):
        xtest.fake_input(d, X.ButtonPress, 1); d.sync(); time.sleep(.05)
        xtest.fake_input(d, X.ButtonRelease, 1); d.sync(); time.sleep(.08)
def key(name, mods=()):
    ks = XK.string_to_keysym(name); kc = d.keysym_to_keycode(ks)
    shifted = False
    if kc == 0: return
    for m in mods:
        xtest.fake_input(d, X.KeyPress, d.keysym_to_keycode(XK.string_to_keysym(m)))
    xtest.fake_input(d, X.KeyPress, kc); xtest.fake_input(d, X.KeyRelease, kc)
    for m in reversed(mods):
        xtest.fake_input(d, X.KeyRelease, d.keysym_to_keycode(XK.string_to_keysym(m)))
    d.sync(); time.sleep(.05)
def typ(text):
    names = {' ': 'space', '\n': 'Return', '.': 'period', ':': 'colon', '/': 'slash', '-': 'minus', '#': 'numbersign', '_': 'underscore', ',': 'comma', '[': 'bracketleft', ']': 'bracketright', '*': '*'}
    for ch in text:
        n = names.get(ch, ch)
        ks = XK.string_to_keysym(n); kc = d.keysym_to_keycode(ks)
        if kc == 0: continue
        need_shift = ch.isupper() or ch in ':#_'
        if need_shift: xtest.fake_input(d, X.KeyPress, d.keysym_to_keycode(XK.string_to_keysym('Shift_L')))
        xtest.fake_input(d, X.KeyPress, kc); xtest.fake_input(d, X.KeyRelease, kc)
        if need_shift: xtest.fake_input(d, X.KeyRelease, d.keysym_to_keycode(XK.string_to_keysym('Shift_L')))
        d.sync(); time.sleep(.03)
def scroll(x, y, n):
    d.screen().root.warp_pointer(x, y); d.sync(); time.sleep(.1)
    for _ in range(abs(n)):
        b = 5 if n > 0 else 4
        xtest.fake_input(d, X.ButtonPress, b); xtest.fake_input(d, X.ButtonRelease, b); d.sync(); time.sleep(.05)
cmd, *a = sys.argv[1:]
if cmd == 'click': click(int(a[0]), int(a[1]), int(a[2]) if len(a) > 2 else 1)
elif cmd == 'type': typ(' '.join(a))
elif cmd == 'key': key(a[0], a[1:])
elif cmd == 'scroll': scroll(int(a[0]), int(a[1]), int(a[2]))
elif cmd == 'shot': subprocess.run(['import', '-window', 'root', a[0]], check=True)
