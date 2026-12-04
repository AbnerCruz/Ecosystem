#!/usr/bin/env python3
"""Gera estudo/feedbacks.json (E5): cada Issue/PR do snapshot -> capacidade(s), tipo e destino.

Classificação por regras de palavras (título + labels + trecho), em ordem; as não cobertas caem em
MANUAL (revisão humana do agente, registrada abaixo) ou falham. Tipos:
  feedback  Issue (relato, pedido ou ordem)          -> requisito do ACE da capacidade
  entrega   PR (implementação no protótipo)          -> evidência de comportamento a reconstruir/portar
Destino herda o da capacidade (incorporar/processo/historico/rejeitado)."""
import json, re, sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import cobertura  # noqa: E402

PRE = [
    (r'ecosystem 1\.0|ai-lunet|af-\d|math authoring|\bma-\d|lunet|\bhub\b|tabletop|atlas forge|ecosystem ai', None),
    (r'valida[cç][aã]o [^:]*: (aprovada|reprovada)|gate device', ['CAP-006']),
    (r'tokens?,? componentes|design tokens|linguagem visual', ['CAP-181']),
    (r'\btags? (e|de) release|tag de release', ['CAP-005']),
]
REGRAS = [
    (r'cidade|mundo|morador|bairro|decora|simula|pixel.?art|fauna|clima', ['CAP-192']),
    (r'blazor|maui|\bucs?-?0?(4|5|6|7|8|17|33|34)\b|casca|skeleton|esqueleto', ['CAP-190']),
    (r'ia local|offline.*ia|llama|gemma|modelo local', ['CAP-140']),
    (r'mem[oó]ria|recall|lembran', ['CAP-142']),
    (r'deleg|subagent|especialista', ['CAP-143']),
    (r'permiss|aprova[cç]', ['CAP-131']),
    (r'mcp|skill|code mode', ['CAP-145']),
    (r'provedor|provider|openrouter|gemini|anthropic|openai|modelo|tokens|custo|pre[cç]o', ['CAP-139']),
    (r'pesquisa web|web search|cita[cç]|fontes', ['CAP-137']),
    (r'anex|attachment|imagem.*an[aá]lise|multimodal|pdf de \d+', ['CAP-136']),
    (r'gera[cç][aã]o de imagem|generate_image|imagens? gerad|sora|v[ií]deo generativo', ['CAP-102']),
    (r'&\w+&|miniassist|pop.?up|launcher', ['CAP-135']),
    (r'agente|assistente|assistant|chat|conversa|\bia\b|\bai\b', ['CAP-130']),
    (r'motion|v[ií]deo|mp4|timeline|cena|keyframe', ['CAP-100']),
    (r'tts|narra|locu|legenda|voz.*s[ií]ntese|podcast', ['CAP-101']),
    (r'transcri|[aá]udio longo', ['CAP-083']),
    (r'widget|voz|nota r[aá]pida|quick note|captura', ['CAP-082']),
    (r'publica[cç]|est[uú]dio|epub|docx|odt|pptx|slides|livro|apostila|export', ['CAP-090', 'CAP-094']),
    (r'p[aá]ginas?|composi[cç]', ['CAP-092']),
    (r'\bcursos?\b', ['CAP-095']),
    (r'flashcard|quiz|sess[aã]o de estudo|notebooklm|infogr', ['CAP-164']),
    (r'leitor|reader|pdf|epub|quadrinho|comic|ocr|navegador|youtube|estudo', ['CAP-161', 'CAP-160']),
    (r'grafo|graph|constela|conex', ['CAP-110', 'CAP-067']),
    (r'matem|f[oó]rmula|c[aá]lculo|calculadora|latex|katex|equa|unidade', ['CAP-120']),
    (r'dados|tabela|planilha|csv|consulta|query', ['CAP-121']),
    (r'progresso|checklist', ['CAP-123']),
    (r'formul[aá]rio|form\b|template|modelo de nota|ficha', ['CAP-071', 'CAP-070']),
    (r'plugin|personaliza|tema|theme|rel[oó]gio|timer|cron[oô]metro', ['CAP-170']),
    (r'c[oó]digo|code|ide\b|html|prévia|preview|realce|syntax', ['CAP-033', 'CAP-150']),
    (r'teclado|ime|cursor|sele[cç]|al[cç]a|toque|touch|rolag|scroll', ['CAP-030', 'CAP-031']),
    (r'autoria|selo|authorship', ['CAP-050']),
    (r'coment[aá]rio|tag|marca', ['CAP-035', 'CAP-062']),
    (r'fixa|pin', ['CAP-036']),
    (r'editor|visual|fonte|markdown|negrito|formata', ['CAP-032', 'CAP-040']),
    (r'explorer|explorador|pasta|mover|renomear|arrastar|[aá]rvore|sidebar', ['CAP-060']),
    (r'[aá]rea de trabalho|caixa|projeto', ['CAP-065']),
    (r'link|backlink|wikilink|alias|embed|incorpor', ['CAP-064', 'CAP-061']),
    (r'busca|search|pesquisa', ['CAP-066']),
    (r'propriedad|frontmatter|yaml', ['CAP-062']),
    (r'lixeira|hist[oó]rico|vers[oõ]es|backup|undo|desfazer|recupera', ['CAP-012']),
    (r'import', ['CAP-013', 'CAP-014']),
    (r'vault|salvar|grava|arquivo|saf|armazen|storage|perda|perde', ['CAP-010', 'CAP-011']),
    (r'voltar|back\b', ['CAP-021']),
    (r'travament|anr|crash|trava|congela|lento|desempenho|performance|n[aã]o est[aá] respondendo', ['CAP-020', 'CAP-003']),
    (r'abertura|primeira|inicial|first.?run|setup|abrir na hora', ['CAP-023']),
    (r'tutorial|documenta[cç]|ajuda|guia', ['CAP-180']),
    (r'acessib|contraste|ux|layout|visual|design|cores|tipografia|[ií]cone|anima', ['CAP-181']),
    (r'nome|identidade|marca numa|logo', ['CAP-182']),
    (r'atalho|shortcut', ['CAP-183']),
    (r'release|beta|vers[aã]o|apk|atualiza|patch ?notes|changelog|windows|android', ['CAP-005']),
    (r'teste|test|oracle|or[aá]culo|ci\b|e2e|regress', ['CAP-004']),
    (r'consolida|roadmap|featurescheck|requisit|paridade|parity|auditoria|estudo|relat[oó]rio', ['CAP-001']),
    (r'handoff|governan|integra|decis|adr|add-|dec-', ['CAP-001']),
    (r'depend|bump|nuget|npm|dependabot', ['CAP-190']),
]
MANUAL = {  # revisão manual (Issues abertas e erros vistos na amostragem)
    'pr#276': ['CAP-120'], 'issue#1004': ['CAP-100'], 'issue#986': ['CAP-100', 'CAP-130'], 'issue#948': ['CAP-010', 'CAP-060'],
    'issue#945': ['CAP-030', 'CAP-031', 'CAP-032'], 'pr#946': ['CAP-030', 'CAP-031', 'CAP-032'], 'issue#902': ['CAP-160', 'CAP-036'],
    'issue#745': ['CAP-135', 'CAP-141'], 'issue#762': ['CAP-020', 'CAP-132', 'CAP-071'], 'issue#603': ['CAP-148'],
    'issue#651': ['CAP-001'], 'pr#586': ['CAP-190'], 'pr#998': ['CAP-190'], 'pr#1079': ['CAP-190'], 'pr#17': ['CAP-190'],
    'issue#1000': ['CAP-020', 'CAP-144'], 'issue#1005': ['CAP-181', 'CAP-041', 'CAP-130'], 'issue#956': ['CAP-164', 'CAP-100'],
    'issue#793': ['CAP-005', 'CAP-021', 'CAP-132'], 'issue#954': ['CAP-136'], 'pr#607': ['CAP-181'], 'issue#740': ['CAP-006'],
}


def main():
    snap = json.loads((cobertura.EST / 'snapshot-github.json').read_text())
    caps = {c['id']: c for c in json.loads((cobertura.EST / 'capacidades.json').read_text())['capacidades']}
    regras = [(re.compile(rx, re.I), d) for rx, d in REGRAS]
    pre_rx = [(re.compile(rx, re.I), d) for rx, d in PRE]
    fonte = {f: c['id'] for c in caps.values() for f in c['fontes']}
    itens, sem = {}, []
    for x in snap['itens']:
        key = f"{x['kind']}#{x['number']}"
        texto = x['title'] + ' ' + ' '.join(x['labels']) + ' ' + x.get('trecho', '')
        fora = False
        destino = MANUAL.get(key)
        if not destino:
            pre = next(((rx, d) for rx, d in pre_rx if rx.search(x['title'])), None)
            if pre and pre[1] is None and not re.search(r'urbe|numa', x['title'], re.I): fora = True
            elif pre and pre[1]: destino = pre[1]
        if fora:
            itens[key] = {'titulo': x['title'], 'tipo': 'fora-do-escopo', 'estado_github': x['state'], 'capacidades': [],
                          'destino': 'fora-do-escopo', 'aceite': [],
                          'interpretacao': 'Pertence a outro Product; entrou no instantâneo por citar o protótipo no corpo. Sem efeito no Numa.'}
            continue
        if not destino:
            ids = re.findall(r'\b(?:UC-\d+(?:\.\d+)?|CST-\d+)\b', x['title'])
            ids = [f'CST-{int(i[4:]):03d}' if i.startswith('CST') else i for i in ids]
            destino = next(([fonte[i]] for i in ids if i in fonte), None)
        destino = destino or next((d for rx, d in regras if rx.search(x['title'])), None) \
            or next((d for rx, d in regras if rx.search(texto)), None)
        if not destino: sem.append(key + ' ' + x['title']); continue
        for d in destino: assert d in caps, d
        itens[key] = {'titulo': x['title'], 'tipo': 'entrega' if x['kind'] == 'pr' else 'feedback', 'estado_github': x['state'],
                      'capacidades': destino, 'destino': caps[destino[0]]['destino'],
                      'aceite': [caps[d]['aceite'] for d in destino if caps[d]['aceite']],
                      'interpretacao': ('Implementação no protótipo: evidência de comportamento esperado; reconstruir sobre a nova arquitetura.'
                                        if x['kind'] == 'pr' else 'Relato/pedido: vira critério do teste de aceite da capacidade.')}
    if sem:
        print('\n'.join(sem)); raise SystemExit(f'{len(sem)} sem classificação')
    out = {'gerado_por': 'docs/product-plans/numa-dinamico/tools/gerar_feedbacks.py',
           'metodo': 'Regras de palavras sobre título (prioridade) e corpo; classificação por título revista por amostragem. A interpretação detalhada de cada Issue aberta está em E5-feedbacks.md.',
           'itens': itens}
    (cobertura.EST / 'feedbacks.json').write_text(json.dumps(out, ensure_ascii=False, indent=1) + '\n', encoding='utf-8')
    from collections import Counter
    print(len(itens), Counter(v['destino'] for v in itens.values()))


if __name__ == '__main__':
    main()
