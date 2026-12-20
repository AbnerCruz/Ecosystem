import hashlib,pathlib,os,subprocess,json,re,http.client,time,shutil
P=pathlib.Path
def run(*args):return subprocess.check_output(args,stderr=subprocess.STDOUT)
def check(ok):
    if not ok: raise RuntimeError('validation failed')
cert=hashlib.sha256(P('/root/eco-hub-pilot-signing/hub-pilot.cer').read_bytes()).hexdigest()
info=run('java','-cp','/run/ecoapk/tools/usr/share/java/*:/run/ecoapk/tools/usr/lib/android-sdk/build-tools/debian/lib/*','com.android.apksigner.ApkSignerTool','verify','--print-certs','Hub.apk').decode().splitlines()
check('Signer #1 certificate SHA-256 digest: '+cert in info and not any('Signer #2' in i for i in info))
finger=':'.join(re.findall('..',cert.upper()))
root=P('/opt/eco-identity/hub-download')
root.mkdir(mode=0o755)
root.chmod(0o755)
shutil.copyfile('Hub.apk',root/'Hub.apk')
(root/'assetlinks.json').write_text(json.dumps([dict(relation=['delegate_permission/common.handle_all_urls'],target=dict(namespace='android_app',package_name='io.ecosystem.hub.pilot',sha256_cert_fingerprints=[finger]))]))
for name in ['Hub.apk','assetlinks.json']:(root/name).chmod(0o644)
edge=P('/etc/eco-p11/Caddyfile')
old=edge.read_text()
host=re.search(r'@valid host ([a-z0-9.-]+)',old)[1]
marker='    # assetlinks.json remains denied until the actual APK signing fingerprint\n    # has been verified and separately provisioned.'
check(old.count(marker)==1 and '17612' in old)
block="""    @appverify {
      method GET HEAD
      path /.well-known/assetlinks.json
    }
    handle @appverify {
      root * /opt/eco-identity/hub-download
      rewrite * /assetlinks.json
      header Content-Type application/json
      file_server
    }
    @hubapk {
      method GET HEAD
      path /Hub.apk
    }
    handle @hubapk {
      root * /opt/eco-identity/hub-download
      rewrite * /Hub.apk
      header Content-Type application/vnd.android.package-archive
      header Content-Disposition "attachment; filename=Hub.apk"
      header Cache-Control no-store
      file_server
    }"""
def install(s):
    tmp=edge.with_name('Caddyfile.hub')
    with tmp.open('x') as f:f.write(s)
    os.chown(tmp,0,edge.stat().st_gid)
    tmp.chmod(0o640)
    run('runuser','-u','eco_p11_edge','--','/opt/eco-identity/caddy','validate','--config',str(tmp),'--adapter','caddyfile')
    tmp.replace(edge)
    run('systemctl','restart','eco-p11-edge')
    time.sleep(1)
def get(url,status=200):
    c=http.client.HTTPConnection('127.0.0.1',17611,timeout=12)
    c.request('GET',url,headers={'Host':host})
    r=c.getresponse()
    check(r.status==status)
    b=r.read()
    c.close()
    return b
try:
    install(old.replace(marker,block))
    check(get('/.well-known/assetlinks.json')==(root/'assetlinks.json').read_bytes())
    check(get('/Hub.apk')==P('Hub.apk').read_bytes())
    check(json.loads(get('/realms/eco/.well-known/openid-configuration'))['issuer']=='https://'+host+'/realms/eco')
    for path in ['/admin/','/assetlinks.json','/','/realms/master/.well-known/openid-configuration']:get(path,404)
    print('SIGNED APK + APP LINKS + DISCOVERY OK; ADMIN DENIED')
except Exception:
    if edge.read_text()!=old:install(old)
    raise
