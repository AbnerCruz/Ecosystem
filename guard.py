"""One-time upgrade of pilot deployment. No new listeners or remote credentials."""
from pathlib import Path
import hashlib, os, subprocess, sys
os.umask(0o077)
source=Path('/run/ecoapk/migrate.py').read_bytes()
if hashlib.sha256(source).hexdigest()!='47213266c91585dcdb855a1aca518b2ba0ab1bc161f08e520ed4b20302bf3986':sys.exit('source mismatch')
root=Path('/var/lib/abi-cutover')
unit=Path('/etc/systemd/system/abi-cutover.service')
if unit.exists() or root.exists():sys.exit('already exists')
apk=Path('/opt/eco-identity/abi-public/Abihub.apk')
if apk.read_bytes()!=Path('/run/ecoapk/Hub.apk').read_bytes():sys.exit('wrong release')
code=source.decode().replace('if os.geteuid() != 0 or not sys.stdin.isatty() or not sys.stderr.isatty():','if os.geteuid()!=0 or not os.getenv("INVOCATION_ID") or pathlib.Path.cwd()!=pathlib.Path("/var/lib/abi-cutover"):')
code=code.replace("pathlib.Path('Hub.apk')","pathlib.Path('/opt/eco-identity/abi-public/Abihub.apk')")
code=code.replace('print(\'HTTPS checks\')','''print('Waiting for HTTPS')
limit=time.monotonic()+86400
while True:
    try:
        for h,path in [('abicruz.com.br','/Abihub.apk'),(new,'/.well-known/assetlinks.json')]:
            con=http.client.HTTPSConnection(h,timeout=12)
            try:
                con.request('HEAD',path)
                if con.getresponse().status!=200: raise OSError()
            finally:con.close()
        break
    except (OSError,http.client.HTTPException):
        if time.monotonic()>limit:fail('HTTPS not ready after 24 hours')
        time.sleep(45)
''')
code=code.replace('if not active("eco-p11-postgres.service")',"""for _ in range(90):
    if all(active(u) for u in [UNIT,'eco-p11-postgres','eco-p11-edge','eco-p11-registration','eco-abi-web']):break
    time.sleep(2)
if not active("eco-p11-postgres.service")""")
code=code.replace('response.read()' , 'response.read(1+max(1024*16,pathlib.Path("/opt/eco-identity/abi-public/Abihub.apk").stat().st_size))')
code=code.replace('previous=host',"""pathlib.Path('started').touch(exist_ok=False)
previous=host""").replace('dir="/run"', 'dir="/var/lib/abi-cutover"')
code=code.replace('    config.write_text(cfg.replace(previous,new))\n    try:', '    try:\n        config.write_text(cfg.replace(previous,new))')
code+="\npathlib.Path('verified').touch(exist_ok=False)\n"
compile(code,'run.py','exec')
root.mkdir(mode=0o700)
(root/'run.py').write_text(code)
with unit.open('x') as f:f.write("""[Unit]
Description=Abi single identity migration after verified HTTPS
After=network-online.target eco-abi-web.service eco-p11-keycloak.service eco-p11-edge.service eco-p11-registration.service
Wants=network-online.target
ConditionPathExists=!/var/lib/abi-cutover/started
[Service]
Type=simple
WorkingDirectory=/var/lib/abi-cutover
ExecStart=/usr/bin/python3 -I -u /var/lib/abi-cutover/run.py
UMask=0077
Restart=no
StandardOutput=append:/var/lib/abi-cutover/result.log
StandardError=inherit
[Install]
WantedBy=multi-user.target
""")
unit.chmod(0o644)
for args in [['daemon-reload'],['enable','--now',unit.name],['is-active',unit.name]]:
    subprocess.run(['systemctl',*args],check=True)
