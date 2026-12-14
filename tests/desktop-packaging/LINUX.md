# Pacote Linux local do Numa (P60)

Script e teste recuperados do commit da Mai `b18e202b57bf13c90144003162fb249980c8cdc0` (`mai/p60-numa-linux-package-20261212`). Ficam neste diretório, e não em `apps/urbe/csharp/tools/`, para o ciclo de release não tratar a mudança como produto.

**DECISÃO (coordenador):** o empacotamento reproduzível entra por este caminho. **FATO (14/12/2026):** a branch `mai/m1-pacote-windows-20261214` em `9cfc49af` já usa o mesmo diretório para o ZIP Windows (`package-windows.py`, `test-package-windows.py`), sem `README.md`. Esta nota chama-se `LINUX.md` para não disputar um arquivo comum com essa frente.

## Uso

Host Linux x86_64, checkout Git limpo, SDK .NET capaz de publicar `apps/urbe/csharp/src/Urbe.Desktop/Urbe.Desktop.csproj` como `linux-x64` self-contained:

```bash
bash tests/desktop-packaging/package-linux.sh /caminho/novo/de/saida
```

A saída é um diretório novo com `Numa-Linux-x64.tar.gz` e `SHA256SUMS.txt`. `BUILD-INFO.txt` dentro do arquivo registra o commit, o SDK, `rid=linux-x64` e `channel=local-unsigned`. O script não assina, não instala, não publica release e não altera canal.

## Prova deste repositório

```bash
bash -n tests/desktop-packaging/package-linux.sh
shellcheck tests/desktop-packaging/package-linux.sh
python3 tests/desktop-packaging/test-package-linux.py
```

O teste usa um `dotnet` falso. Confere hash estável, modos (`Urbe` executável, `libcoreclr.so` leitura), dono 0, data do commit e proveniência. Recusa checkout sujo, publish incompleto e diretório de saída já existente. Não gera o pacote real e não abre a interface.
