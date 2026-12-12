import asyncio, sys
from playwright.async_api import async_playwright
async def main():
    async with async_playwright() as p:
        b = await p.chromium.launch(executable_path="/usr/bin/google-chrome", args=["--no-sandbox"])
        pg = await b.new_page(viewport={"width":1280,"height":800})
        logs=[]
        pg.on("console", lambda m: logs.append(m.type+": "+m.text[:300]))
        pg.on("pageerror", lambda e: logs.append("PAGEERROR: "+str(e)[:300]))
        await pg.goto("http://127.0.0.1:8765/index.html")
        await pg.wait_for_timeout(35000)
        await pg.screenshot(path=sys.argv[1])
        print("\n".join(logs[:25]))
        await b.close()
asyncio.run(main())
