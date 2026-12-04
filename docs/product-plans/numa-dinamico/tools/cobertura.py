#!/usr/bin/env python3
"""Cobertura do estudo do Numa Dinâmico 1.0 (Gate G1).

Confere se cada fonte que o mandato manda estudar está mapeada num entregável:

  arquivos   cada arquivo do protótipo fixado (git ls-tree no pin) -> subsistema (estudo/subsistemas.json)
  cst        cada id CST das Consolidações 2.5/2.6 -> capacidade (estudo/capacidades.json)
  uc         cada id UC do ROADMAP C# do protótipo -> capacidade
  dossie     cada seção (#, ##, ###) do dossiê 00-10 -> estudo/rastreio-dossie.json
  ordens     cada linha de tabela das ordens do proprietário -> estudo/rastreio-ordens.json
  feedbacks  cada Issue/PR do snapshot (estudo/snapshot-github.json) -> estudo/feedbacks.json

Uso:  python3 docs/product-plans/numa-dinamico/tools/cobertura.py [--estrito] [--lista CATEGORIA]
Sem --estrito, só relata; com --estrito, sai com 1 se alguma categoria não estiver em 100%.
"""
import argparse, json, re, subprocess, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[4]
EST = ROOT / 'docs/product-plans/numa-dinamico/estudo'
DOSSIE = ROOT / 'docs/product-plans/numa-dinamico/dossie'
CONSOLIDACOES = [ROOT / 'docs/product-plans/urbe/Numa_Consolidacao_2.5.md', ROOT / 'docs/product-plans/urbe/Numa_Consolidacao_2.6.md']
ROADMAP = ROOT / 'apps/urbe/docs/csharp/ROADMAP.md'
ORDENS = ROOT / 'apps/urbe/docs/csharp/OWNER-ORDERS-STATUS.md'


def load(name, default=None):
    p = EST / name
    return json.loads(p.read_text(encoding='utf-8')) if p.exists() else default


def git(*args):
    return subprocess.run(['git', '-c', 'core.quotePath=false', '-C', str(ROOT), *args], capture_output=True, text=True, check=True).stdout


def slug(text):
    text = re.sub(r'[`*_]', '', text.strip().lower())
    return re.sub(r'[^a-z0-9à-ú]+', '-', text).strip('-')


def arquivos():
    cfg = load('subsistemas.json')
    raiz = cfg['raiz'].rstrip('/') + '/'
    files = [f[len(raiz):] for f in git('ls-tree', '-r', '--name-only', cfg['pin'], cfg['raiz']).splitlines()
             if '/bin/' not in f and '/obj/' not in f]
    regras = [(re.compile(rx), sid) for rx, sid in cfg['regras']]
    mapped, missing = {}, []
    for f in files:
        sid = next((s for rx, s in regras if rx.search(f)), None)
        if sid is None or sid not in cfg['subsistemas']: missing.append(f)
        else: mapped[f] = sid
    return files, missing, mapped


def capacidades_fontes():
    caps = load('capacidades.json', {'capacidades': []})['capacidades']
    fontes = set()
    for c in caps:
        for f in c.get('fontes', []): fontes.add(f)
    return fontes


def ids(paths, pattern):
    found = set()
    for p in paths:
        found |= set(re.findall(pattern, p.read_text(encoding='utf-8')))
    return sorted(found, key=lambda x: [int(n) if n.isdigit() else n for n in re.split(r'(\d+)', x)])


def cst():
    todos = ids(CONSOLIDACOES, r'\bCST-\d+\b'); f = capacidades_fontes()
    return todos, [x for x in todos if x not in f]


def uc():
    todos = ids([ROADMAP], r'\bUC-\d+(?:\.\d+)?\b'); f = capacidades_fontes()
    return todos, [x for x in todos if x not in f]


def secoes_dossie():
    out = []
    for p in sorted(DOSSIE.glob('*.md')):
        for line in p.read_text(encoding='utf-8').splitlines():
            m = re.match(r'^(#{1,3})\s+(.*)', line)
            if m: out.append(f'{p.stem[:2]}#{slug(m[2])}')
    return out


def dossie():
    todos = secoes_dossie(); mapa = load('rastreio-dossie.json', {'secoes': {}})['secoes']
    return todos, [s for s in todos if s not in mapa]


def linhas_ordens():
    out, secao = [], ''
    for line in ORDENS.read_text(encoding='utf-8').splitlines():
        if line.startswith('#'): secao = slug(line.lstrip('#'))
        elif line.startswith('|') and not re.match(r'^\|\s*-', line):
            cells = [c.strip() for c in line.strip('|').split('|')]
            if cells and cells[0] and cells[0] not in ('Item da ordem', 'Item', 'Caso', 'Ordem', 'Pedido'):
                out.append(f'{secao}#{slug(cells[0])[:80]}')
    return out


def ordens():
    todos = linhas_ordens(); mapa = load('rastreio-ordens.json', {'itens': {}})['itens']
    return todos, [s for s in todos if s not in mapa]


def feedbacks():
    snap = load('snapshot-github.json', None)
    if snap is None: return ['snapshot-github.json ausente'], ['snapshot-github.json ausente']
    todos = [f"{x['kind']}#{x['number']}" for x in snap['itens']]
    mapa = load('feedbacks.json', {'itens': {}})['itens']
    return todos, [t for t in todos if t not in mapa]


CATEGORIAS = {
    'arquivos': lambda: arquivos()[:2], 'cst': cst, 'uc': uc, 'dossie': dossie, 'ordens': ordens, 'feedbacks': feedbacks,
}


def main():
    ap = argparse.ArgumentParser(); ap.add_argument('--estrito', action='store_true'); ap.add_argument('--lista')
    a = ap.parse_args()
    ok = True
    for nome, fn in CATEGORIAS.items():
        todos, faltam = fn()
        pct = 100.0 * (len(todos) - len(faltam)) / len(todos) if todos else 100.0
        ok &= not faltam
        print(f'{nome:10} {len(todos) - len(faltam):5}/{len(todos):<5} {pct:6.1f}%')
        if a.lista == nome:
            for x in faltam: print('   falta:', x)
    if a.estrito and not ok: sys.exit(1)


if __name__ == '__main__':
    main()
