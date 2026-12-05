#!/usr/bin/env python3
"""
Ferramenta de linha de comando para processar extrato bancário CSV e gerar resumo em Markdown.

Uso: python main.py <caminho_do_csv> [--output <arquivo_saida.md>]
"""

import argparse
import csv
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import List, Optional


@dataclass
class Transacao:
    """Representa uma transação bancária."""
    data: str
    descricao: str
    valor: float


def parse_valor(valor_str: str) -> float:
    """
    Converte string de valor com vírgula decimal para float.
    
    Args:
        valor_str: String no formato "1.234,56" ou "-1.234,56"
        
    Returns:
        Valor como float
    """
    # Remove espaços e substitui vírgula por ponto
    valor_limpo = valor_str.strip().replace('.', '').replace(',', '.')
    return float(valor_limpo)


def ler_csv(caminho: Path) -> List[Transacao]:
    """
    Lê arquivo CSV com separador ponto e vírgula.
    
    Args:
        caminho: Caminho para o arquivo CSV
        
    Returns:
        Lista de transações
        
    Raises:
        FileNotFoundError: Se arquivo não existir
        ValueError: Se formato do CSV for inválido
    """
    if not caminho.exists():
        raise FileNotFoundError(f"Arquivo não encontrado: {caminho}")
    
    transacoes = []
    
    with open(caminho, 'r', encoding='utf-8') as f:
        # Usa csv.reader com delimitador ponto e vírgula
        reader = csv.reader(f, delimiter=';')
        
        # Pula cabeçalho se existir
        try:
            primeira_linha = next(reader)
            # Verifica se é cabeçalho (não é data válida)
            if not primeira_linha[0].count('/') == 2:
                # É cabeçalho, pula
                pass
            else:
                # Não é cabeçalho, processa
                data, desc, valor = primeira_linha
                transacoes.append(Transacao(data, desc, parse_valor(valor)))
        except StopIteration:
            raise ValueError("Arquivo CSV vazio")
        except (IndexError, ValueError) as e:
            raise ValueError(f"Formato inválido na primeira linha: {e}")
        
        # Processa restantes
        for i, linha in enumerate(reader, start=2):
            if not linha or len(linha) < 3:
                continue  # Pula linhas vazias ou incompletas
            try:
                data, desc, valor = linha[0], linha[1], linha[2]
                transacoes.append(Transacao(data, desc, parse_valor(valor)))
            except (IndexError, ValueError) as e:
                raise ValueError(f"Erro na linha {i}: {e}")
    
    return transacoes


def calcular_resumo(transacoes: List[Transacao]) -> dict:
    """
    Calcula resumo financeiro das transações.
    
    Args:
        transacoes: Lista de transações
        
    Returns:
        Dicionário com totais e maiores gastos
    """
    total_entradas = sum(t.valor for t in transacoes if t.valor > 0)
    total_saidas = sum(t.valor for t in transacoes if t.valor < 0)
    saldo_final = total_entradas + total_saidas
    
    # 3 maiores gastos (valores negativos, ordenados do menor para maior = maiores gastos)
    gastos = [t for t in transacoes if t.valor < 0]
    maiores_gastos = sorted(gastos, key=lambda t: t.valor)[:3]
    
    return {
        'total_entradas': total_entradas,
        'total_saidas': total_saidas,
        'saldo_final': saldo_final,
        'maiores_gastos': maiores_gastos,
        'total_transacoes': len(transacoes)
    }


def formatar_valor(valor: float) -> str:
    """Formata valor para exibição em reais com 2 casas decimais."""
    return f"R$ {valor:,.2f}".replace(',', 'X').replace('.', ',').replace('X', '.')


def gerar_markdown(resumo: dict, arquivo_entrada: str) -> str:
    """
    Gera relatório em Markdown.
    
    Args:
        resumo: Dicionário com dados do resumo
        arquivo_entrada: Nome do arquivo CSV processado
        
    Returns:
        String em formato Markdown
    """
    linhas = [
        "# Resumo do Extrato Bancário",
        "",
        f"**Arquivo processado:** {arquivo_entrada}",
        f"**Total de transações:** {resumo['total_transacoes']}",
        "",
        "## Resumo Financeiro",
        "",
        f"- **Total de Entradas (Depósitos):** {formatar_valor(resumo['total_entradas'])}",
        f"- **Total de Saídas (Gastos):** {formatar_valor(resumo['total_saidas'])}",
        f"- **Saldo Final:** {formatar_valor(resumo['saldo_final'])}",
        "",
        "## Top 3 Maiores Gastos",
        "",
    ]
    
    if resumo['maiores_gastos']:
        linhas.append("| Data | Descrição | Valor |")
        linhas.append("|------|-----------|-------|")
        for gasto in resumo['maiores_gastos']:
            linhas.append(f"| {gasto.data} | {gasto.descricao} | {formatar_valor(gasto.valor)} |")
    else:
        linhas.append("Nenhum gasto registrado.")
    
    linhas.append("")
    linhas.append("---")
    linhas.append("*Relatório gerado automaticamente*")
    
    return "\n".join(linhas)


def main():
    parser = argparse.ArgumentParser(
        description="Processa extrato bancário CSV e gera resumo em Markdown"
    )
    parser.add_argument(
        'csv_path',
        type=str,
        help='Caminho para o arquivo CSV de entrada'
    )
    parser.add_argument(
        '-o', '--output',
        type=str,
        default='resumo_extrato.md',
        help='Arquivo de saída Markdown (padrão: resumo_extrato.md)'
    )
    
    args = parser.parse_args()
    
    try:
        csv_path = Path(args.csv_path)
        transacoes = ler_csv(csv_path)
        resumo = calcular_resumo(transacoes)
        markdown = gerar_markdown(resumo, csv_path.name)
        
        output_path = Path(args.output)
        output_path.write_text(markdown, encoding='utf-8')
        
        print(f"Resumo gerado com sucesso: {output_path}")
        print(markdown)
        
    except FileNotFoundError as e:
        print(f"Erro: {e}", file=sys.stderr)
        sys.exit(1)
    except ValueError as e:
        print(f"Erro no formato do CSV: {e}", file=sys.stderr)
        sys.exit(1)
    except Exception as e:
        print(f"Erro inesperado: {e}", file=sys.stderr)
        sys.exit(1)


if __name__ == '__main__':
    main()