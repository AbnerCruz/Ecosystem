#!/usr/bin/env python3
"""Gera estudo/rastreio-dossie.json: cada seção do dossiê 00-10 -> capacidades (CAP), entregáveis (E0-E9),
experimentos (X1-X8) ou gates (G1, G2, L1 = lançamento) onde ela é tratada.
A chave é o id de seção que tools/cobertura.py calcula (arquivo#slug do título)."""
import json, sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import cobertura  # noqa: E402

M = {
    # 00 Índice
    '00#numa-dinâmico-dossiê-de-estudos': ['E0'],
    '00#sequência-de-leitura': ['E0'],
    '00#como-interpretar': ['E0', 'E7'],
    '00#intenção-original-do-proprietário': ['CAP-215', 'E7'],
    '00#invariante-transversal': ['CAP-215', 'CAP-041', 'E8'],
    '00#atualização-de-direção-de-produto': ['E7'],
    # 01 Excel
    '01#01-numa-excel-estudo-de-capacidades-computacionais': ['CAP-202', 'CAP-205', 'CAP-207'],
    '01#1-pergunta-e-distinção-fundamental': ['CAP-205', 'E7'],
    '01#2-capacidades-observadas': ['CAP-120', 'CAP-121', 'E2'],
    '01#3-motor-de-dados-do-numa': ['CAP-207', 'X2', 'X3'],
    '01#4-exemplo-controle-financeiro-mensal': ['CAP-207', 'CAP-203', 'E7'],
    '01#5-exemplo-orçamento-como-expressões': ['CAP-202', 'CAP-203', 'X3'],
    '01#6-exemplo-matemática-e-física': ['CAP-120', 'X3'],
    '01#7-exemplo-análise-de-vendas': ['CAP-207', 'CAP-122'],
    '01#8-ia-e-estratégia': ['CAP-213'],
    '01#9-fontes-e-limites': ['E6'],
    # 02 Empresarial
    '02#02-numa-empresarial-capacidades-aplicações-e-adaptabilidade': ['CAP-216'],
    '02#1-posicionamento-e-limites': ['CAP-216', 'E7'],
    '02#2-capacidades-de-maior-adequação': ['CAP-216', 'CAP-207', 'CAP-208'],
    '02#3-adaptações-por-departamento': ['CAP-216'],
    '02#4-caso-ilustrativo-metalúrgica-de-80-funcionários': ['CAP-216', 'E7'],
    '02#4-1-operador-registra-a-produção': ['CAP-071', 'CAP-207'],
    '02#4-2-supervisor-acompanha-indicadores': ['CAP-208', 'CAP-122'],
    '02#4-3-ia-investiga': ['CAP-213', 'CAP-137'],
    '02#4-4-ações-resultantes': ['CAP-208'],
    '02#5-pacotes-empresariais-sobre-uma-única-plataforma': ['CAP-215', 'CAP-216'],
    '02#6-referências-competitivas': ['E6'],
    '02#7-barreiras-à-adoção-corporativa': ['CAP-216', 'E8'],
    '02#8-potencial-comercial-avaliação-qualitativa-anterior': ['E6'],
    '02#9-fontes-internas': ['E2'],
    # 03 Banco e Inspector
    '03#03-banco-de-dados-entidades-e-inspector': ['CAP-207', 'CAP-206'],
    '03#1-estado-atual-existe-banco-de-dados': ['E2', 'E4'],
    '03#2-banco-proposto': ['CAP-207', 'X2'],
    '03#3-inspector-proposta-inicial-e-refinamento': ['CAP-206'],
    '03#4-relação-com-o-restante-do-app': ['CAP-206', 'CAP-207', 'E8'],
    '03#5-três-usos-diferentes-de-banco': ['CAP-207', 'E4'],
    '03#6-restrição-android-e-multiusuário': ['X2', 'CAP-214'],
    '03#7-fontes-internas-e-externas': ['E6'],
    # 04 IDE
    '04#04-ide-editor-de-código-prévia-e-execução': ['CAP-217', 'CAP-033'],
    '04#1-diagnóstico': ['E2'],
    '04#2-linguagens-e-formatos': ['CAP-033', 'E4'],
    '04#3-implementação-de-coloração-e-edição': ['CAP-033'],
    '04#4-html-css-js-prévia-ao-vivo': ['CAP-033'],
    '04#exemplo-reproduzível-em-três-arquivos-ilustrativo': ['CAP-033', 'E7'],
    '04#5-execução-geral-contrato-e-plano': ['CAP-150', 'X7'],
    '04#6-numa-lunet': ['CAP-148'],
    '04#7-avaliação-qualitativa-anterior-não-benchmark': ['E6'],
    '04#8-fontes': ['E6'],
    # 05 Autoria semântica
    '05#05-autoria-semântica-variáveis-referências-objetos-e-linguagem': ['CAP-201', 'CAP-202'],
    '05#1-intenção-e-fronteira': ['CAP-201', 'E7'],
    '05#2-precedentes-internos-e-suas-limitações': ['E2'],
    '05#2-1-calculadora': ['CAP-120', 'E2'],
    '05#2-2-propriedades-vinculadas-a-progresso': ['CAP-123'],
    '05#2-3-templates-e-plugins': ['CAP-070', 'CAP-170'],
    '05#3-gramática-ilustrativa-não-aprovada': ['E7', 'X3'],
    '05#nível-1-variáveis': ['CAP-201'],
    '05#nível-2-objetos-e-campos': ['CAP-202'],
    '05#nível-3-tipos-personalizados': ['CAP-202'],
    '05#nível-4-campos-derivados': ['CAP-203'],
    '05#nível-5-funções-reutilizáveis': ['CAP-203'],
    '05#4-inspector-localização-e-manipulação': ['CAP-206'],
    '05#5-entidades-e-banco': ['CAP-207'],
    '05#6-escopos-e-identidade': ['CAP-200', 'CAP-203', 'X5'],
    '05#7-casos-de-aplicação-transversal': ['E7'],
    '05#8-renderização-e-segurança': ['CAP-138', 'CAP-209', 'E8'],
    '05#9-arquitetura-conceitual-e-sequência-inicialmente-sugerida': ['E8', 'E9'],
    '05#10-fontes': ['E6'],
    # 06 Dinâmico
    '06#06-numa-dinâmico-mudança-de-paradigma-e-limites': ['CAP-205'],
    '06#1-hipótese-do-proprietário': ['CAP-215', 'E7'],
    '06#2-mudança-conceitual': ['CAP-205', 'E7'],
    '06#3-reatividade-demonstrada': ['CAP-205', 'X6'],
    '06#4-seis-princípios': ['E8'],
    '06#5-separar-conceitos-que-estavam-misturados': ['E8'],
    '06#6-tempo-história-e-contexto': ['CAP-204'],
    '06#7-consequências-e-contrapontos': ['E8'],
    '06#8-critério-de-avaliação': ['G2'],
    # 07 Referências
    '07#07-estudo-de-referências-externas-alternativas-e-riscos': ['E6'],
    '07#1-metodologia-e-conclusão-provisória': ['E6'],
    '07#2-referências-comparadas': ['E6'],
    '07#2-1-typst': ['E6'],
    '07#2-2-coda-tana-e-obsidian': ['E6'],
    '07#2-3-observable-e-excel': ['E6', 'X6'],
    '07#2-4-unity-glamorous-toolkit-e-word': ['E6', 'CAP-206'],
    '07#2-5-ink-e-local-first': ['E6', 'X4'],
    '07#3-motor-de-expressões-alternativas': ['X3'],
    '07#4-sqlite-e-android': ['X2'],
    '07#5-inspector-e-explorer': ['CAP-206', 'CAP-060'],
    '07#6-questões-de-semântica-e-comportamento': ['E7', 'CAP-204'],
    '07#7-experimentos-antes-da-decisão': ['G2'],
    # 08 Auditoria interna
    '08#08-auditoria-do-numa-em-relação-a-si-mesmo': ['E2'],
    '08#1-base-alcance-e-método': ['E0'],
    '08#2-anatomia-dos-projetos': ['E0', 'E2'],
    '08#3-persistência-identidade-e-recuperação': ['E4', 'CAP-010', 'CAP-012'],
    '08#4-representações-simultâneas-e-consistência': ['E2', 'CAP-041'],
    '08#4-1-fluxos-concretos-de-escrita-encontrados': ['E2'],
    '08#4-2-matriz-de-leitura': ['E2'],
    '08#5-editor-e-autoria': ['E2', 'CAP-050'],
    '08#6-organização-índices-e-grafos': ['E2', 'CAP-110'],
    '08#7-propriedades-modelos-formulários-e-captura': ['E2', 'CAP-070', 'CAP-071'],
    '08#8-matemática-dados-e-ide': ['E2', 'CAP-120'],
    '08#9-publicações-e-exportações': ['E2', 'CAP-090'],
    '08#10-vídeo-motion-graphics-áudio-e-produção': ['E2', 'CAP-100'],
    '08#11-leitura-estudo-e-educação': ['E2', 'CAP-160'],
    '08#12-agentes-ia-e-memória': ['E2', 'CAP-142'],
    '08#13-plugins-personalização-e-ui': ['E2', 'CAP-170'],
    '08#14-relação-com-consolidações-anteriores': ['E1'],
    '08#15-síntese-interna-antes-de-decidir-o-futuro': ['E8'],
    '08#16-referências-internas': ['E2'],
    # 09 Confronto
    '09#09-confronto-numa-atual-numa-dinâmico-reconsolidação-arquitetural': ['E8'],
    '09#1-conclusão-fundamentada': ['E8'],
    '09#2-matriz-de-confronto': ['E8'],
    '09#3-problema-ilustrativo-produto-em-cinco-contextos': ['E7', 'CAP-204'],
    '09#4-responsabilidades-comuns-não-necessariamente-módulos': ['E8'],
    '09#5-diagrama-alvo-conceitual': ['E8'],
    '09#6-inspector-universal-e-explorer': ['CAP-206', 'CAP-060'],
    '09#7-regras-de-comportamento-e-segurança': ['E8', 'CAP-138'],
    '09#8-ordem-revisada-de-trabalho-proposta-não-implementação-aprovada': ['E9'],
    '09#9-primeiro-experimento-vertical': ['CAP-201', 'CAP-206', 'CAP-211', 'CAP-212', 'CAP-213', 'E9'],
    '09#10-matriz-de-riscos': ['E8'],
    '09#11-experimentos-adicionais-e-decisões-em-aberto': ['G2'],
    '09#12-decisões-sugeridas-versus-aprovadas': ['E8'],
    '09#13-continuidade-e-fontes': ['E0'],
    # 10 Mandato
    '10#10-mandato-de-produto-e-desenvolvimento-numa-dinâmico-1-0': ['E7', 'L1'],
    '10#1-decisão-do-proprietário': ['CAP-215', 'E7'],
    '10#2-correção-conceitual-dos-estudos-anteriores': ['CAP-204', 'CAP-208', 'E7'],
    '10#3-objetivo-da-primeira-versão': ['E7', 'CAP-201'],
    '10#4-fase-obrigatória-anterior-à-implementação-entendimento-integral': ['G1'],
    '10#4-1-fontes-obrigatórias': ['E0', 'E5', 'E6', 'G1'],
    '10#4-2-entregáveis-de-entendimento': ['E1', 'E2', 'E3', 'E4', 'E5', 'E7', 'E8', 'E9'],
    '10#4-3-gate-de-entendimento-antes-de-código': ['G1'],
    '10#5-cobertura-transversal-da-nova-arquitetura': ['E8'],
    '10#6-implementação-do-produto-após-o-gate': ['E9'],
    '10#7-gate-de-lançamento-numa-1-0': ['L1'],
    '10#8-texto-sugerido-para-o-goal': ['E0'],
    '10#9-registro-de-alcance': ['E0'],
}


def main():
    secoes = cobertura.secoes_dossie()
    faltam = [s for s in secoes if s not in M]
    sobram = [s for s in M if s not in secoes]
    if faltam or sobram:
        print('faltam', faltam); print('sobram', sobram); raise SystemExit(1)
    caps = {c['id'] for c in json.loads((cobertura.EST / 'capacidades.json').read_text())['capacidades']}
    validos = caps | {f'E{i}' for i in range(10)} | {f'X{i}' for i in range(1, 9)} | {'G1', 'G2', 'L1'}
    ruins = {s: [d for d in ds if d not in validos] for s, ds in M.items() if any(d not in validos for d in ds)}
    if ruins: print('destinos inválidos', ruins); raise SystemExit(1)
    out = {'gerado_por': 'docs/product-plans/numa-dinamico/tools/gerar_rastreio_dossie.py',
           'legenda': {'CAP-*': 'capacidade em capacidades.json', 'E0-E9': 'entregável do estudo', 'X1-X8': 'experimento',
                       'G1': 'gate de entendimento', 'G2': 'gate de arquitetura', 'L1': 'gate de lançamento 1.0'},
           'secoes': {s: M[s] for s in secoes}}
    (cobertura.EST / 'rastreio-dossie.json').write_text(json.dumps(out, ensure_ascii=False, indent=1) + '\n', encoding='utf-8')
    print(len(secoes), 'seções mapeadas')


if __name__ == '__main__':
    main()
