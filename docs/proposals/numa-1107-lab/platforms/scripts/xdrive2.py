#!/usr/bin/env python3
"""Driver X11 (XTEST) do laboratorio da Prova A: click X Y [N] | key NAME [MODS] | type TEXT | shot FILE. Digita qualquer caractere latin-1 (shift por keysym)."""
import sys, time, subprocess
from Xlib import X, display, XK
from Xlib.ext import xtest
d = display.Display()
SH = d.keysym_to_keycode(XK.string_to_keysym('Shift_L'))
def click(x, y, n=1):
    d.screen().root.warp_pointer(x, y); d.sync(); time.sleep(.15)
    for _ in range(n):
        xtest.fake_input(d, X.ButtonPress, 1); d.sync(); time.sleep(.05)
        xtest.fake_input(d, X.ButtonRelease, 1); d.sync(); time.sleep(.08)
def key(name, mods=()):
    kc = d.keysym_to_keycode(XK.string_to_keysym(name))
    for m in mods: xtest.fake_input(d, X.KeyPress, d.keysym_to_keycode(XK.string_to_keysym(m)))
    xtest.fake_input(d, X.KeyPress, kc); xtest.fake_input(d, X.KeyRelease, kc)
    for m in reversed(mods): xtest.fake_input(d, X.KeyRelease, d.keysym_to_keycode(XK.string_to_keysym(m)))
    d.sync(); time.sleep(.06)
def typ(text):
    for ch in text:
        if ch == '\n': key('Return'); continue
        ks = ord(ch); kc = d.keysym_to_keycode(ks)
        if kc == 0:
            # sem tecla no mapa do Xvfb: liga o keysym a um keycode livre (255) so para este caractere
            d.change_keyboard_mapping(255, [(ks, ks, ks, ks)]); d.sync(); time.sleep(.1); kc = 255
        shift = d.keycode_to_keysym(kc, 0) != ks
        if shift: xtest.fake_input(d, X.KeyPress, SH)
        xtest.fake_input(d, X.KeyPress, kc); xtest.fake_input(d, X.KeyRelease, kc)
        if shift: xtest.fake_input(d, X.KeyRelease, SH)
        d.sync(); time.sleep(.04)
cmd, *a = sys.argv[1:]
if cmd == 'click': click(int(a[0]), int(a[1]), int(a[2]) if len(a) > 2 else 1)
elif cmd == 'key': key(a[0], a[1:])
elif cmd == 'type': typ(a[0])
elif cmd == 'shot': subprocess.run(['import', '-window', 'root', a[0]], check=True)
