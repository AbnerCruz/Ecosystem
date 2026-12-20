"""Build static Abi site. Product scope follows docs/eco/12–16 and docs/product-plans/webook.
When Abihub.apk is present, build on the validation bench with a fresh
Android 13 ARM64 emulator selected in ANDROID_SERIAL. Never import old logs.
"""
from pathlib import Path
from tempfile import TemporaryDirectory
import hashlib
import subprocess


def check_release(payload, digest):
    # Only accept receipts from this run of the checked-in probe, after signing.
    cert = '3b14d6d48e930f5e434908693a764c027607500e9679c7a610cba6eff81a4b6e'
    probe = Path(__file__).resolve().parents[1] / 'hub/tools/check-pilot-launch.sh'
    with TemporaryDirectory() as work:
        candidate = Path(work) / 'Abihub.apk'
        candidate.write_bytes(payload)
        try:
            signer = subprocess.check_output(
                ['apksigner', 'verify', '--print-certs', str(candidate)], text=True)
            if f'Signer #1 certificate SHA-256 digest: {cert}' not in signer.splitlines() or 'Signer #2' in signer:
                raise SystemExit('Unexpected signer')
            lines = subprocess.check_output(
                ['bash', str(probe), str(candidate), digest], text=True).splitlines()
        except (OSError, subprocess.CalledProcessError) as exc:
            raise SystemExit('Abihub signature or launch check failed') from exc
    proof = [line for line in lines if line.startswith('PASS launch ')]
    identity = f'package=io.ecosystem.hub.pilot sha256={digest} cert={cert} api=33'
    if proof != [f'PASS launch {n} {identity}' for n in (1, 2)]:
        raise SystemExit('Missing or mismatched Abihub launch receipts')
    print(*proof, sep='\n')


root=Path('public')
if root.exists(): raise SystemExit('Choose a clean build directory')
apk=Path('Abihub.apk')
release=apk.is_file()
if release:
    payload = apk.read_bytes()
    digest = hashlib.sha256(payload).hexdigest()
    check_release(payload, digest)
root.mkdir()
if release:
    (root / apk.name).write_bytes(payload)
products=[
('Numa','Escrita e conhecimento','Notas, referências e bancos de dados em documentos interativos.','O projeto aproxima texto e dados. Uma nota pode descrever um projeto, enquanto uma tabela organiza os registros relacionados.','13-Numa'),
('Lunet','Criação e jogos','Um ambiente para quem desenvolve jogos e para quem joga.','O Lunet Hub reúne a proposta de criação por código, descoberta de jogos e recursos para criadores. O foco inicial é 2D e 2,5D.','14-Lunet'),
('Mai','Organização do trabalho','Pessoas e agentes trabalhando em missões compartilhadas.','Uma missão descreve o trabalho. A organização define responsabilidades, recursos disponíveis e quem pode autorizar cada ação.','15-Mai'),
('Fantasy','RPG de mesa','Campanhas individuais ou compartilhadas, com regras extensíveis.','A proposta permite ao mestre criar uma campanha e escolher ou construir seu sistema de regras. Jogadores humanos e agentes fazem parte do projeto.','16-Fantasy'),
('WeBook','Literatura','Um espaço de publicação literária para diferentes plataformas.','O projeto está na etapa de definição do produto. Ainda não há uma versão anunciada aqui.','webook')]
css="""*{box-sizing:border-box}body{margin:0;background:#f8f9f6;color:#142e2a;font:17px/1.55 system-ui,sans-serif}a{color:inherit;text-underline-offset:4px}header,main,footer{width:min(1100px,90%);margin:auto}header,nav,footer,.line{display:flex;align-items:center;justify-content:space-between;gap:20px;flex-wrap:wrap}header,footer{padding:22px 0}nav a,header a,.tile,.cta{text-decoration:none}nav a:hover,.tile:hover b{text-decoration:underline}nav{font-size:15px}.logo{font-size:32px;font-weight:850;letter-spacing:-2px}.logo:after{content:'•';color:#078060;margin-left:3px}.hero{background:#103a34;color:white;border-radius:26px;padding:clamp(26px,6vw,78px);display:grid;grid-template-columns:1.6fr 1fr;align-items:center;gap:16px}.hero p{color:#d9ede7}svg{width:100%;height:auto}h1,h2,b{letter-spacing:-.045em;line-height:1.08}h1{font-size:clamp(41px,6vw,78px);margin:16px 0}h2{font-size:clamp(27px,4vw,38px);margin:44px 0 18px}p{max-width:64ch}small,.tag{font-size:13px;font-weight:650}.tag{letter-spacing:.08em;text-transform:uppercase;color:#26725e}.hero .tag{color:#b4f4c4}.cta{background:#b8f8a2;color:#112e25;display:inline-block;padding:14px 22px;border-radius:12px;font-weight:720;margin:10px 0}.cta:hover{background:#92ef85}.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(275px,100%),1fr));gap:16px}.tile,article{padding:26px;border-radius:18px;background:white;border:1px solid #dde6df}.tile:hover{border-color:#168065}.tile b{display:block;font-size:30px;margin:15px 0 8px}.tile p{margin-top:0;color:#425951}.tile span{color:#15634b;font-weight:600}article{max-width:820px;margin:24px auto;overflow-wrap:anywhere}article h1{font-size:clamp(34px,6vw,57px)}article h2{font-size:25px}li{margin:14px 0}footer{margin-top:56px;border-top:1px solid #d4ded6;font-size:14px}a:focus-visible{outline:3px solid #df7900;outline-offset:4px}@media(max-width:700px){header{gap:10px}nav{width:100%;font-size:14px;gap:9px}.hero{grid-template-columns:1fr}.hero svg{display:none}article{padding:20px}.cta{text-align:center}}"""
(root/'abi.css').write_text(css)
def page(path,title,body):
    dest=root/path/'index.html'
    dest.parent.mkdir(parents=True,exist_ok=True)
    dest.write_text(f'''<!doctype html><html lang="pt-BR"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>{title} · Abi</title><link rel="stylesheet" href="/abi.css"><body><header><a class="logo" href="/">Abi</a><nav><a href="/apps/">Aplicativos</a><a href="/docs/">Guias</a><a href="/atualizacoes/">Atualizações</a></nav></header><main>{body}</main><footer><a href="/">Abi</a><a href="/docs/conta/">Conta Abi</a><a href="/docs/abihub/">Instalação do Abihub</a></footer></body></html>''')
cta='<a class="cta" href="/Abihub.apk" download>Baixar Abihub ↓</a>' if release else '<a class="cta" href="/atualizacoes/">Acompanhar o lançamento →</a>'
art='<svg viewBox="0 0 320 320" aria-hidden="true">'+''.join(f'<g transform="translate(160 160) rotate({i*72})"><rect x="-41" y="-146" width="82" height="119" rx="39" fill="{c}"/></g>' for i,c in enumerate(['#b8f8a2','#62d7a7','#ede59e','#79c9c1','#f1f5de']))+'<circle cx="160" cy="160" r="19" fill="#fff"/></svg>'
cards='';guides=''
for name,kind,intro,detail,source in products:
    slug=name.lower()
    cards+=f'<a class="tile" href="/apps/{slug}/"><small class="tag">{kind}</small><b>{name}</b><p>{intro}</p><span>Conhecer o projeto →</span></a>'
    guides+=f'<li><a href="/docs/{slug}/">{name} · {kind}</a></li>'
    page('apps/'+slug,name,f'<article><small class="tag">{kind}</small><h1>{name}</h1><p>{intro}</p><p>{detail}</p><a href="/docs/{slug}/">Documentação de {name} →</a><h2>Disponibilidade</h2><p>Consulte o catálogo do Abihub para saber se há uma versão compatível com seu dispositivo.</p><a href="/docs/abihub/">Como obter o Abihub</a></article>')
    ref='eco/'+source+'.md' if source!='webook' else 'product-plans/webook/00-Indice.md'
    page('docs/'+slug,name+' · Documentação',f'<article><small class="tag">Escopo do projeto</small><h1>{name}</h1><p>{detail}</p><p>Esta é a proposta do produto. Os recursos disponíveis dependem da versão instalada.</p><p><a href="https://github.com/AbnerCruz/Ecosystem/blob/main/docs/{ref}">Especificação do projeto ↗</a></p><a href="/docs/">Todos os guias</a></article>')
grid='<div class="grid">'+cards+'</div>'
page('','Abihub',f'<section class="hero"><div><span class="tag">Abi para Android</span><h1>Abihub</h1><p>Conheça os aplicativos do Abi. O Abihub é o ponto de partida para consultar o catálogo, instalar aplicativos e acompanhar atualizações.</p>{cta}<br><small>Android 12 ou superior · ARM64</small></div>{art}</section><h2>Aplicativos do Abi</h2>'+grid)
page('apps','Aplicativos','<h1>Aplicativos</h1><p>Conheça os projetos. As instalações dos aplicativos apresentados aqui são feitas pelo Abihub.</p>'+grid)
page('docs','Guias','<article><h1>Guias</h1><p><a href="/docs/abihub/">Instalar o Abihub</a></p><p><a href="/docs/conta/">Criar uma Conta Abi</a></p><h2>Documentação dos projetos</h2><ul>'+guides+'</ul></article>')
page('docs/abihub','Instalação',f'<article><h1>Instalar o Abihub</h1><p>O piloto é destinado a celulares ARM64 com Android 12 ou superior.</p>{cta}<ol><li>Quando o download estiver disponível, baixe o APK neste site e abra o arquivo.</li><li>Se o Android pedir permissão para instalar pelo navegador, libere apenas para essa instalação. Depois, remova a permissão nas configurações.</li><li>Abra o Abihub e toque em “Entrar ou criar Conta Abi”.</li></ol><a href="/docs/conta/">Guia da Conta Abi →</a></article>')
page('docs/conta','Conta Abi','<article><h1>Conta Abi</h1><ol><li>Inicie o acesso pelo Abihub. O navegador abre a página de login em <strong>conta.abicruz.com.br</strong>.</li><li>Escolha o cadastro, informe seus dados e crie uma senha de pelo menos 12 caracteres, diferente do nome de usuário.</li><li>Conclua o cadastro e volte ao aplicativo.</li></ol><h2>Guarde a senha</h2><p>O piloto ainda não confirma o e-mail nem envia links de recuperação. Se houver muitas tentativas de cadastro, tente novamente mais tarde.</p></article>')
notes=f'<h2>Abihub · Piloto Android</h2><p>Cadastro e login da Conta Abi. A recuperação por e-mail ainda não está disponível.</p>{cta}<p>SHA-256 do APK</p><code>{digest}</code>' if release else '<p>O primeiro APK assinado do Abihub ainda não está disponível neste site.</p>'
page('atualizacoes','Atualizações','<article><h1>Atualizações</h1>'+notes+'</article>')
