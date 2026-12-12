# L17 — separar ferramentas restritas de execução nativa

**Base** [73bd7b5](https://github.com/AbnerCruz/Ecosystem/commit/73bd7b528890f7ec1364084c7af90a0308dfe94a), ECO-DP-04/05/08 e E-08/E-20. Laboratório não aprova worker geral nem libera código de produto. No executor, bwrap está instalado, mas a [tentativa anterior](README.md#capacidade-de-sandbox-observada) não abriu o isolamento de rede (`NETLINK_ROUTE ... Operation not permitted`); nesta rodada não repetimos com menos restrições. Não há `/dev/kvm` nem montagem cgroup visível no caminho padrão desta bancada; `runsc`, Firecracker e motor OCI (Docker/Podman) não estavam no PATH. Nenhuma dessas observações diz o que o plano Qnax permite.

| Opção | Carga apropriada e proteção | Custo, risco e decisão candidata |
|---|---|---|
| Wasmtime/WASI em processo dedicado | Funções WASI portáveis, por exemplo, validar um manifesto ou transformar um texto. Interface tipada, diretório explicitamente montado, operacionalmente sem shell. | Menos ferramentas compatíveis. Medir compilação/cache, RSS e latência; engine/JIT, imports e chamadas de host são parte da superfície. Fuel limita instruções do convidado, não trabalho da chamada de host ou RSS do worker. **Candidato só para classe restrita**; impor limites de processo e de saída próprios. |
| bubblewrap em Linux dedicado | Ferramenta nativa de imagem fixa, namespace/mount mínimo, não repassar credenciais e sem rede por padrão. | Compartilha kernel. O [projeto](https://github.com/containers/bubblewrap/security/policy) responsabiliza o chamador pela política; não usar sozinho para oferecer shell a tenants arbitrários. **Bloqueado no laboratório atual**. |
| gVisor/runsc em worker próprio | Ferramenta nativa/OCI com camada de kernel em espaço de usuário; testar Git, compilador, .NET e navegador sem credenciais. | Checar compatibilidade e custo por trabalho, sobretudo I/O e chamadas de sistema. [Compatibilidade](https://gvisor.dev/docs/user_guide/compatibility/) e [desempenho do projeto](https://gvisor.dev/docs/architecture_guide/performance/) não garantem todas as cargas. [Discussão de manutenção e operação](https://github.com/google/gvisor/issues/13718) é sinal, não defeito reproduzido pelo Eco. |
| Firecracker/microVM ou host dedicado | Cargas Linux nativas sob fronteira virtual completa, desde que haja KVM validado, imagem, limpeza por trabalho e política de rede. Desktop gráfico/GPU requer prova própria e não segue dessa escolha. | Mais operação e memória de base: imagens, kernel, isolamento de rede, cgroups, atualizações e observabilidade. [Requisitos](https://github.com/firecracker-microvm/firecracker/blob/main/docs/getting-started.md) e [produção](https://github.com/firecracker-microvm/firecracker/blob/main/docs/prod-host-setup.md). Não pesar custo com valores não medidos. |

## Prova real, estreita, reproduzível

Python 3.12.16, Linux amd64; [Wasmtime Python 51.0.0](https://pypi.org/project/wasmtime/51.0.0/). Wheel `wasmtime-51.0.0-py3-none-manylinux1_x86_64.whl`, SHA-256 `cb4a48bae3de3c0ca99a67e05debbe4bfe48bea7f25ac71ee42fb3fd681ef93c` publicado no PyPI e verificado. Extrair com `python3 -m zipfile -e ARTIFACT DIRECTORY` em área de laboratório, sem instalar no sistema. Do clone:

```sh
for run in 1 2 3; do
  PYTHONPATH=/caminho/da/wheel/extraida timeout 15s \
    python3 -Bu docs/proposals/eco-technical-foundation/lab/l17_wasi.py
done
```

Os seis controles tiveram saída idêntica [três vezes](lab/l17-observed.txt). A revisão independente conferiu fonte e saída por leitura, sem quarta execução. Sem preopen, leitura da fixture negada. Duas entradas explícitas, uma por vez, retornaram marcadores diferentes. O preopen de somente leitura recusou abrir para escrita; a mesma operação foi permitida num **controle mutável**, sem gravar bytes. A memória linear de 64 KiB recusou expansão; 128 KiB permitiu a segunda página. Um loop puro esgotou fuel, e uma nova instância executou a função curta. A importação real do convidado ficou somente em `path_open`, `fd_read`, `fd_close` para o primeiro e sem imports para o outro.

Essa prova **não** restringe rede do próprio processo do host, não mede CPU/RSS total, não exercita symlinks ou confinamento distribuído, e não prova ausência de todas as falhas de sandbox ou segurança de binário arbitrário. O `timeout` foi guarda da bancada e não disparou. Sem Blender, .NET, Git, compilação de projetos, GPU, runtimes concorrentes ou provedores de modelo. Não chamar a bancada de “PC do agente”. Fontes: [modelo de Isolamento](https://docs.wasmtime.dev/security.html), [ResourceLimiter](https://docs.wasmtime.dev/api/wasmtime/trait.ResourceLimiter.html) e [interrupção de convidado](https://github.com/bytecodealliance/wasmtime/blob/main/docs/examples-interrupting-wasm.md).

## Contrato de operação a provar antes da classe nativa

A capability declara classe, imagem/digest, limites, dados/retorno, dispositivo e autorização; se runner apto não estiver disponível, **não executa**, e a UI explica. Usuário escolhe orçamento e desempenho entre opções aptas; o seletor de custo não pode desligar isolamento. Se autorizados depois, comparar em Linux descartável a mesma matriz de pequenos jobs que realmente usam CLI, armazenamento e compilador. Medir p95 frio/quente, RAM/CPU, bytes de I/O, custo por trabalho finalizado, exatidão e limpeza após limite, falha ou morte do host. Testar acesso externo negado por padrão no processo completo, limites de CPU/RSS/disco reais, segregação por trabalho, observabilidade sem payload e retenção/recibo. Para rede autorizada, exigir caminho controlado separado por grant. Nenhum fallback automático para shell desprotegido ou cobrança.

**Impedimento de ambiente**: para o worker geral, precisa de executor de laboratório segregado que permita controles de kernel e cgroup, e KVM só quando a alternativa o exigir. Revalidar antes de adquirir ou oferecer capacidade nativa; não precisamos modificar Qnax para concluir a especificação ou seguir nas frentes independentes. A fundação continua sem G2 da fatia nativa.
