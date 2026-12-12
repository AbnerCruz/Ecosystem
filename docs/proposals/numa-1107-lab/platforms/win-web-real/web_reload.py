"""Web real (lab): Chromium do Playwright (/opt/pw-browsers), deviceScaleFactor 1. Foco no que prova_e.py nao cobria:
(A) reload na mesma aba apos edicao; (B) fechamento abrupto (<1 s, antes do debounce) = perda esperada.
Uso: web_reload.py <base_url> <dir_evidencia>. Sonda de laboratorio; NAO e produto nem teste em aparelho (NN-017)."""
import asyncio, sys, os, tempfile, shutil, json
from playwright.async_api import async_playwright
BASE, EV = sys.argv[1], sys.argv[2]
ARGS = ["--no-sandbox","--use-gl=angle","--use-angle=swiftshader","--enable-unsafe-swiftshader"]
Q = "seed=1&persist=1&dump=1"
async def open_(p, prof):
    ctx = await p.chromium.launch_persistent_context(prof, executable_path="/opt/pw-browsers/chromium-1243/chrome-linux64/chrome", args=ARGS, viewport={"width":1280,"height":800}, device_scale_factor=1)
    pg = ctx.pages[0] if ctx.pages else await ctx.new_page(); logs=[]
    pg.on("console", lambda m: logs.append(m.text[:600])); pg.on("pageerror", lambda e: logs.append("PAGEERROR: "+str(e)[:300]))
    return ctx, pg, logs
async def edit(pg, mark, wait):
    await pg.mouse.click(466, 283); await pg.wait_for_timeout(4000)
    await pg.mouse.click(700, 265); await pg.wait_for_timeout(500)
    await pg.keyboard.press("End"); await pg.keyboard.type(" " + mark, delay=40); await pg.wait_for_timeout(wait)
def dump(logs): return "\n".join(l for l in logs if l.startswith("PROBE-DUMP"))
async def main():
    os.makedirs(EV, exist_ok=True); tmp = tempfile.mkdtemp(prefix="webreal-"); res = {}
    async with async_playwright() as p:
        print("chromium: /opt/pw-browsers/chromium-1243 (Playwright, explicit path)")
        # A: reload na mesma aba
        MA = "RELOAD-WEB-3310"; prof = os.path.join(tmp, "A")
        ctx, pg, logs = await open_(p, prof); await pg.goto(BASE+"/index.html?"+Q); await pg.wait_for_timeout(9000)
        await edit(pg, MA, 4000); await pg.screenshot(path=os.path.join(EV,"web-a1-editado.png"))
        await pg.reload(); await pg.wait_for_timeout(9000)
        logs2 = []; pg.on("console", lambda m: logs2.append(m.text[:600]))
        await pg.mouse.click(466, 283); await pg.wait_for_timeout(4000); await pg.screenshot(path=os.path.join(EV,"web-a2-apos-reload.png"))
        d = dump(logs); await ctx.close()
        # dump so ocorre no startup: reabrir contexto para ler o dump pos-reload de forma independente
        ctx, pg, logs = await open_(p, prof); await pg.goto(BASE+"/index.html?"+Q); await pg.wait_for_timeout(9000); res["A_marca_no_dump_apos_reload_e_reabertura"] = MA in dump(logs)
        await ctx.close()
        # B: fechamento abrupto 200 ms apos digitar
        MB = "ABRUPTO-WEB-9902"; prof = os.path.join(tmp, "B")
        ctx, pg, logs = await open_(p, prof); await pg.goto(BASE+"/index.html?"+Q); await pg.wait_for_timeout(9000)
        await edit(pg, MB, 150); await ctx.close()
        ctx, pg, logs = await open_(p, prof); await pg.goto(BASE+"/index.html?"+Q); await pg.wait_for_timeout(9000); res["B_marca_apos_fechamento_abrupto"] = MB in dump(logs)
        await pg.mouse.click(466, 283); await pg.wait_for_timeout(4000); await pg.screenshot(path=os.path.join(EV,"web-b-apos-fechamento-abrupto.png")); await ctx.close()
    print(json.dumps(res, indent=1)); open(os.path.join(EV,"web-resultado.json"),"w").write(json.dumps(res, indent=1)+"\n"); shutil.rmtree(tmp, ignore_errors=True)
asyncio.run(main())
