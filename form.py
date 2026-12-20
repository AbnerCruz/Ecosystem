import http.client,http.cookies,urllib.parse as u,hashlib,secrets,base64,html,re,pathlib
host=re.search(r'@valid host ([a-z0-9.-]+)',pathlib.Path('/etc/eco-p11/Caddyfile').read_text())[1]
origin='https://'+host
cookies={}
def get(path):
    conn=http.client.HTTPConnection('127.0.0.1',17611,timeout=10)
    conn.request('GET',path,headers={'Host':host,'Cookie':'; '.join(k+'='+v for k,v in cookies.items())})
    r=conn.getresponse()
    for k,v in r.getheaders():
        if k.lower()=='set-cookie':
            cookies.update({n:m.coded_value for n,m in http.cookies.SimpleCookie(v).items()})
    print(r.status,u.urlsplit(path).path)
    if r.status!=200: raise SystemExit(1)
    body=r.read().decode()
    conn.close()
    return body
q=u.urlencode(dict(client_id='eco-hub',response_type='code',scope='openid',redirect_uri=origin+'/hub/account/callback',state=secrets.token_urlsafe(24),code_challenge=base64.urlsafe_b64encode(hashlib.sha256(secrets.token_bytes(40)).digest()).rstrip(b'=').decode(),code_challenge_method='S256'))
page=get('/realms/eco/protocol/openid-connect/auth?'+q)
route='/realms/eco/login-actions/registration'
link=next(html.unescape(s) for s in re.findall('href="([^"]+)"',page) if route in s)
url=u.urlsplit(u.urljoin(origin,link))
if url.scheme!='https' or url.netloc!=host or url.path!=route:raise SystemExit('invalid destination')
form=get(route+'?'+url.query)
if not all(('name="'+f+'"') in form for f in ['email','password','password-confirm']) or route not in form:raise SystemExit('form incomplete')
print('REGISTER FORM OK; NO POST')
