#!/usr/bin/env python3
"""Gera estudo/rastreio-ordens.json: cada linha de OWNER-ORDERS-STATUS.md do protótipo -> capacidade(s) do Numa 1.0.
Mapa por seção da ordem, com exceções por item. Todas as provas citadas ("Feito", "Parcial", "Aparelho") são do protótipo;
no Numa cada item vira critério do teste de aceite da capacidade (ACE-*)."""
import json, sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import cobertura  # noqa: E402

POR_SECAO = {
    'memória-dos-agentes-pr-952-15-11-2026': ['CAP-142'],
    'pdf-anexos-954-963-caso-01': ['CAP-136'],
    'auditoria-dos-8-exports-963': ['CAP-142'],
    'chat-e-pop-up-955': ['CAP-141', 'CAP-135'],
    'notebooklm-estudo-956': ['CAP-164'],
    'estudo-no-celular-902': ['CAP-160', 'CAP-161', 'CAP-163'],
    'motion-graphics-986-p0-e-auditoria-do-956-18-11-2026': ['CAP-100'],
}
POR_ITEM = {
    'memória-dos-agentes-pr-952-15-11-2026#p1-não-vazar-lembranças-entre-agentes': ['CAP-142', 'CAP-143'],
    'memória-dos-agentes-pr-952-15-11-2026#p1-grafo-com-muitas-lembranças-escala-e-conforto-no-android-tablet': ['CAP-142', 'CAP-003'],
    'memória-dos-agentes-pr-952-15-11-2026#observação-troca-de-modelo-no-export-gpt-6-luna-pro-deepseek': ['CAP-139'],
    'memória-dos-agentes-pr-952-15-11-2026#aceite-aprendizagem-comprovada-em-conversas-reais-no-android': ['CAP-142', 'CAP-006'],
    'pdf-anexos-954-963-caso-01#pdf-de-450-páginas-vindo-de-downloads-no-aparelho': ['CAP-136', 'CAP-006'],
    'auditoria-dos-8-exports-963#04-somente-leitura-memória': ['CAP-142', 'CAP-131'],
    'auditoria-dos-8-exports-963#versão-0-1-0-no-export': ['CAP-132'],
    'auditoria-dos-8-exports-963#excluir-a-branch-de-diagnóstico': ['CAP-190'],
    'chat-e-pop-up-955#estudo-de-chatgpt-claude-e-outros-com-comunidade': ['CAP-147', 'CAP-141'],
    'chat-e-pop-up-955#etapas-do-agente-em-palavras': ['CAP-144'],
    'chat-e-pop-up-955#conversa-longa-sem-travar-a-interface': ['CAP-020'],
    'chat-e-pop-up-955#aprovação-do-proprietário-ao-novo-pop-up': ['CAP-135', 'CAP-006'],
    'notebooklm-estudo-956#d-produtos-pelo-motor-de-publicações-vídeo-por-motion-graphics': ['CAP-164', 'CAP-090', 'CAP-100'],
    'notebooklm-estudo-956#aceite-5-editar-uma-cena-e-re-renderizar-o-mp4': ['CAP-100'],
    'notebooklm-estudo-956#aceites-1-8-e-9-no-aparelho': ['CAP-164', 'CAP-006'],
    'estudo-no-celular-902#navegador-de-estudo': ['CAP-162'],
    'estudo-no-celular-902#provas-no-aparelho-de-toque-ime-rotação-e-tablet': ['CAP-006', 'CAP-030'],
    'motion-graphics-986-p0-e-auditoria-do-956-18-11-2026#p1-sincronização-com-a-duração-real-da-fala': ['CAP-101'],
    'motion-graphics-986-p0-e-auditoria-do-956-18-11-2026#p2-desempenho-e-reexportação': ['CAP-100', 'CAP-003'],
    'motion-graphics-986-p0-e-auditoria-do-956-18-11-2026#aceite-no-moto-g32-com-modelo-multimodal-e-mp4': ['CAP-100', 'CAP-006'],
}


def main():
    caps = {c['id'] for c in json.loads((cobertura.EST / 'capacidades.json').read_text())['capacidades']}
    itens = {}
    for linha in cobertura.linhas_ordens():
        secao = linha.split('#', 1)[0]
        destino = POR_ITEM.get(linha) or POR_SECAO.get(secao)
        if not destino: raise SystemExit(f'sem destino: {linha}')
        bad = [d for d in destino if d not in caps]
        if bad: raise SystemExit(f'capacidade inexistente {bad} em {linha}')
        itens[linha] = destino
    out = {'gerado_por': 'docs/product-plans/numa-dinamico/tools/gerar_rastreio_ordens.py',
           'fonte': 'apps/urbe/docs/csharp/OWNER-ORDERS-STATUS.md (pin e187d0e)', 'itens': itens}
    (cobertura.EST / 'rastreio-ordens.json').write_text(json.dumps(out, ensure_ascii=False, indent=1) + '\n', encoding='utf-8')
    print(len(itens), 'itens mapeados')


if __name__ == '__main__':
    main()
