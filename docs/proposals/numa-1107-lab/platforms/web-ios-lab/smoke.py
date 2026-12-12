"""Smoke headless do probe browser-wasm (laboratorio web-ios-lab). Uso: smoke.py <url> <png> [segundos]
Mede: tempo ate existir <canvas> em #out, ate a captura deixar de ser identica a um quadro em branco,
bytes baixados e as mensagens do console. Nao e teste em aparelho (NN-017)."""
import asyncio, sys, time, hashlib
from playwright.async_api import async_playwright
async def main():
    url, png = sys.argv[1], sys.argv[2]
    wait = int(sys.argv[3]) if len(sys.argv) > 3 else 60
    async with async_playwright() as p:
        b = await p.chromium.launch(executable_path="/usr/bin/google-chrome", args=["--no-sandbox", "--use-gl=angle", "--use-angle=swiftshader", "--enable-unsafe-swiftshader"])
        pg = await b.new_page(viewport={"width": 1280, "height": 800})
        logs, total = [], [0]
        pg.on("console", lambda m: logs.append(m.type + ": " + m.text[:400]))
        pg.on("pageerror", lambda e: logs.append("PAGEERROR: " + str(e)[:400]))
        async def on_resp(r):
            try:
                total[0] += len(await r.body())
            except Exception: pass
        pg.on("response", lambda r: asyncio.ensure_future(on_resp(r)))
        t0 = time.time()
        await pg.goto(url, wait_until="load")
        t_load = time.time() - t0
        t_canvas = t_paint = None
        first = None
        while time.time() - t0 < wait:
            if t_canvas is None and await pg.query_selector("#out canvas"):
                t_canvas = time.time() - t0
            if t_canvas is not None:
                h = hashlib.md5(await pg.screenshot()).hexdigest()
                if first is None: first = h
                elif h != first and t_paint is None:
                    t_paint = time.time() - t0
                if t_paint is not None and time.time() - t0 > t_paint + 3 and not __import__("os").environ.get("FULL"): break
            await pg.wait_for_timeout(500)
        await pg.screenshot(path=png)
        print(f"load_event_s={t_load:.1f} canvas_s={t_canvas and round(t_canvas,1)} first_change_after_canvas_s={t_paint and round(t_paint,1)} downloaded_bytes_uncompressed={total[0]}")
        print("\n".join(logs[:30]))
        await b.close()
asyncio.run(main())
