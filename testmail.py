import subprocess as sp, smtplib, time, socket
from pathlib import Path
unit=Path('/etc/systemd/system/abi-mail.service')
conf=Path('/etc/abi-mail/config')
for f,old,new in [(unit,'User=abi_mail','User=Debian-exim'),(conf,'exim_user = abi_mail','exim_user = Debian-exim')]:
    f.write_text(f.read_text().replace(old,new))
sp.run(['chown','-R','Debian-exim:abi_mail','/var/lib/abi-mail'],check=True)
def ctl(*args):sp.run(['systemctl',*args],check=True)
ctl('daemon-reload')
ctl('reset-failed','abi-mail')
ctl('start','abi-mail')
time.sleep(2)
if sp.call(['systemctl','is-active','abi-mail']):
    sp.run(['journalctl','-u','abi-mail','-n','9','-o','cat'])
    raise SystemExit(1)
lines=sp.check_output(['ss','-H','-ltn','sport = :17625']).decode().splitlines()
if len(lines)!=1 or '127.0.0.1:17625' not in lines[0]:
    ctl('stop','abi-mail')
    raise SystemExit('bad listener')
print('loopback only')
try:
    with smtplib.SMTP('127.0.0.1',17625,timeout=10) as s:
        s.ehlo()
        sender='conta@mail.abicruz.com.br'
        r=s.mail(sender)[0]
        print('unauthenticated',r)
        if r!=550:raise ValueError()
        s.rset()
        s.login('abi',Path('/etc/abi-mail/pass').read_text())
        print('auth OK')
        if s.mail('other@mail.abicruz.com.br')[0]!=550:raise ValueError()
        s.rset()
        if s.mail(sender)[0]!=250:raise ValueError()
        print('sender OK no mail sent')
        s.rset()
except Exception as e:
    print(type(e).__name__,getattr(e,'smtp_code',''))
    ctl('stop','abi-mail')
    raise SystemExit(1)
ctl('enable','abi-mail')
print('DKIM PUBLIC', Path('/etc/abi-mail/public').read_text())
