"""Abre o probe com ?seed=1, clica no cartao 'Calculo', digita e captura. Uso: interact.py <url> <png>"""
import asyncio, sys
from playwright.async_api import async_playwright
async def main():
    async with async_playwright() as p:
        b = await p.chromium.launch(executable_path="/usr/bin/google-chrome", args=["--no-sandbox","--use-gl=angle","--use-angle=swiftshader","--enable-unsafe-swiftshader"])
        pg = await b.new_page(viewport={"width":1280,"height":800})
        logs=[]
        pg.on("console", lambda m: logs.append(m.type+": "+m.text[:300]))
        pg.on("pageerror", lambda e: logs.append("PAGEERROR: "+str(e)[:300]))
        await pg.goto(sys.argv[1]); await pg.wait_for_timeout(9000)
        await pg.mouse.click(466, 283)   # cartao "Calculo"
        await pg.wait_for_timeout(4000)
        await pg.screenshot(path=sys.argv[2].replace(".png","-a.png"))
        await pg.mouse.click(700, 265); await pg.wait_for_timeout(500); await pg.keyboard.press("End"); await pg.keyboard.type(" editado no navegador", delay=40)
        await pg.wait_for_timeout(3000)
        await pg.screenshot(path=sys.argv[2])
        print("\n".join(l for l in logs if "WebGL" not in l and "GL Driver" not in l))
        await b.close()
asyncio.run(main())
