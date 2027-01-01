# Publicação automática do Numa Conta Abi pelo Eco-Deploy

Em 1º de janeiro de 2027, o titular autorizou a publicação automática de atualizações no Abihub, com as verificações de segurança e sem custo adicional. A partir da geração 3, a VPS decide cada publicação do Numa conforme a política local `eco-deploy-v1`. Essa autorização substitui a confirmação humana recorrente da DEC-0083 para este canal e mantém a confirmação de identidade na primeira inscrição. A decisão não autoriza migrar produtos, chaves ou estágios. É vedado simular a revisão de uma pessoa.

## Quando há uma versão

O integrador existente precisa juntar em `main` uma alteração de produto de um PR do titular no repositório oficial. O coordenador valida os dois pais, o autor e o integrador, o PR encerrado por merge, o diff efetivo e os testes da revisão. A alteração isolada de números da beta, dos testes ou deste fluxo não publica. Separe modificações de infraestrutura e de produto. Um evento de conclusão ou a reconciliação agendada pode encontrar o trabalho. A fila geral conserva o horário original. Cada etapa admite uma execução, sem repetição de uma tentativa malsucedida.

O catálogo HTTPS fornece o predecessor. A primeira atualização parte de 2.0.3, código 2000089, geração 2, SHA-256 `6360bca70228368ffe089c0dab99b056f6e421091308ab5eb7768e83683fd4c8`. Incrementar patch, código e geração em uma unidade. A intenção é derivada do primeiro pai, da data do commit, da edição estável, da associação do domínio e da oferta pública de transporte da VPS. Ela dura até seis horas após a integração e precisa caber nos certificados. O hash canônico vincula compilação, destinatários e provas. A intenção antiga em disco fica como histórico.

## Separação de autoridade

O GitHub compila sem a chave Android e autentica a procedência dos jobs. O hash do workflow de verificação deve coincidir com `NUMA_ADMITTED_DEFINITION` e com a medição da VPS. Os dois jobs de `numa-account-attest.yml` têm apenas leitura e destinatários distintos. Eles conferem o APK recebido por transporte cifrado, o certificado, a versão, o conteúdo e o recibo. Só provas e compromissos públicos são devolvidos pela verificação. O ambiente histórico `numa-account-promotion` continua protegido. A reentrega de 2000089 terminou. O fluxo novo recusa uma aprovação humana emprestada de outro fluxo.

O Eco-Deploy recompõe a intenção com o histórico de GETs e os certificados locais. Exige definições medidas, revisão corrente, testes oficiais, identidade inscrita e provas de ambos os jobs sobre o mesmo hash. A VPS mantém a chave e a publicação HTTPS. A seleção atômica é seguida de conferência por download e recibo. O canal de APKs no GitHub continua desligado.

Uma revisão superada, oferta expirada, versão consumida, mudança de chave ou de controles, falha dos testes ou prova incompleta impede a autorização. Investigue o registro do servidor antes de qualquer recuperação. A versão anterior e o histórico são preservados. Não dispare novamente uma assinatura após falha. O teste em aparelho, o acesso pelo seletor de pastas e a sincronização offline continuam separados da prova de entrega.

## Conferência local

Na raiz do repositório, execute `python3 -B -m unittest discover -s tools/numa-automatic`. Os testes simulam as APIs e as provas. Não geram APK, credenciais nem publicações.
