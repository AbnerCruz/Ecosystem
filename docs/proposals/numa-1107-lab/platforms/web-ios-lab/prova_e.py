"""Prova E Web (lab). Persistencia da sonda via IndexedDB (main.js), perfil persistente do Chromium.
Uso: prova_e.py <base_url> <dir_evidencia>. Nao e teste em aparelho (NN-017); sem Eco Sync."""
import asyncio, sys, os, shutil, tempfile, json
from playwright.async_api import async_playwright
BASE, EV = sys.argv[1], sys.argv[2]
MARK = "EDIT-PROVA-E-7431"
ARGS = ["--no-sandbox","--use-gl=angle","--use-angle=swiftshader","--enable-unsafe-swiftshader"]
RES = {}
async def session(p, profile, query, tag, edit=False, shot=None):
    ctx = await p.chromium.launch_persistent_context(profile, executable_path="/usr/bin/google-chrome", args=ARGS, viewport={"width":1280,"height":800})
    pg = ctx.pages[0] if ctx.pages else await ctx.new_page()
    logs = []
    pg.on("console", lambda m: logs.append(m.text[:600]))
    pg.on("pageerror", lambda e: logs.append("PAGEERROR: "+str(e)[:300]))
    await pg.goto(BASE + "/index.html?" + query)
    await pg.wait_for_timeout(9000)
    if edit:
        await pg.mouse.click(466, 283); await pg.wait_for_timeout(4000)
        await pg.mouse.click(700, 265); await pg.wait_for_timeout(500)
        await pg.keyboard.press("End"); await pg.keyboard.type(" " + MARK, delay=40)
        await pg.wait_for_timeout(5000)
    else:
        await pg.mouse.click(466, 283); await pg.wait_for_timeout(4000)
    if shot: await pg.screenshot(path=os.path.join(EV, shot))
    await ctx.close()
    keep = [l for l in logs if l.startswith(("PERSIST","PROBE","PAGEERROR"))]
    open(os.path.join(EV, tag + ".log"), "w").write("\n".join(keep) + "\n")
    dump = [l for l in keep if l.startswith("PROBE-DUMP")]
    return keep, "\n".join(dump)
async def main():
    os.makedirs(EV, exist_ok=True)
    tmp = tempfile.mkdtemp(prefix="provae-")
    P, F, C = (os.path.join(tmp, x) for x in ("perfil-A","perfil-fresco","perfil-controle"))
    async with async_playwright() as p:
        q = "seed=1&persist=1&dump=1"
        _, d1 = await session(p, P, q, "1-edita", edit=True, shot="prova-e-1-edicao.png")
        _, d2 = await session(p, P, q, "2-reabre-mesmo-perfil", shot="prova-e-2-reabertura-mesmo-perfil.png")
        _, d3 = await session(p, F, q, "3-perfil-fresco", shot="prova-e-3-perfil-fresco.png")
        _, d4 = await session(p, P, "seed=1&persist=0&dump=1", "4-controle-persist-desligado", shot="prova-e-4-controle-sem-persistencia.png")
        # controle sem persistencia: edita e reabre sem ?persist=1 no mesmo perfil novo
        _, d5 = await session(p, C, "seed=1&dump=1", "5a-controle-edita-sem-camada", edit=True)
        _, d6 = await session(p, C, "seed=1&dump=1", "5b-controle-reabre-sem-camada")
    RES.update({
      "1_edicao_na_propria_sessao_visivel_no_dump": None,  # dump ocorre no startup; ver 2
      "2_reabertura_mesmo_perfil_tem_marca": MARK in d2,
      "3_perfil_fresco_tem_marca": MARK in d3,
      "4_persist_desligado_mesmo_perfil_tem_marca": MARK in d4,
      "5b_sem_camada_apos_edicao_tem_marca": MARK in d6,
    })
    del RES["1_edicao_na_propria_sessao_visivel_no_dump"]
    print(json.dumps(RES, indent=1)); open(os.path.join(EV,"prova-e-resultado.json"),"w").write(json.dumps(RES, indent=1)+"\n")
    shutil.rmtree(tmp, ignore_errors=True)
asyncio.run(main())
