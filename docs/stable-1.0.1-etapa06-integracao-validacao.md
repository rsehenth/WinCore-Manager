# WinCore Manager 1.0.1 Stable — Etapa 06

**GO para homologação manual do portátil. NO-GO para aceite do EXE até o ciclo em Windows descartável.** Os dois candidatos ficam disponíveis para a Etapa 07 do proprietário.

## Integração

- Branch `feature/stable-1.0.1`. Base da v1.0.0 `90175d83440b0238fa0f953ba3f30f92482d9473`. Entrada aprovada `bc71c69b6dd8788c070b466e87a0da5eafdd9167`.
- As Etapas 01 a 05C constam no histórico integrado. A revisão cobriu o diff acumulado desde a base. Os cinco modelos `br.WinCoreManager`, o CI e o instalador mantiveram o conteúdo aprovado.
- O commit `f662d7f21aa33862eebef4c760edcc6d647b5cbf` definiu a versão 1.0.1 e as [notas bilíngues](releases/v1.0.1.md) com o [changelog](../CHANGELOG.md). Os auxiliares de sensores mantêm a versão de protocolo 0.3.0.
- O diff apontou a perda do atalho **Tentar novamente** com a troca da aba pelo modal. O commit `1f11121a63e5558a2459c0ea934f6cab80bc8c82` restaurou a ação para a linha com falha ativa. A seleção passa pela revisão normal de lote, após conferir a tentativa, a linha e o estado da operação. A regressão WPF abre o modal pelo controle real e confirma que apenas o item escolhido chega à revisão. O fluxo histórico continua abrindo o diagnóstico da tentativa correspondente.
- O empacotador abortou a primeira rodada ao detectar mudanças durante a correção. A rodada final partiu de `1f11121a63e5558a2459c0ea934f6cab80bc8c82` com a árvore limpa. O manifesto e o ZIP de código-fonte correspondem a esse commit. Os commits posteriores alteram apenas fixtures de teste e documentação. O HEAD de entrega consta em `head-final.txt`.
- Três fixtures de resíduos usavam o nome `WinCoreManager.exe`. Um processo preexistente com esse nome e caminho inacessível acionou a proteção `ActiveReference`. O commit `f7304ad8f7a6400909ad56bdbe6b31dacadcadcd` passou a obter a identidade dos executáveis sintéticos do assembly de testes. Os três cenários passaram com o mesmo processo ainda ativo. A guarda foi preservada, e a reexecução manteve ativas as verificações de identidade e recuperação.

## Gates

| Verificação | Resultado |
| --- | --- |
| Quatro builds Release com `-warnaserror` | Solução, VisualHarness, PortableReleaseVerifier e Nebula passaram com 0 avisos e 0 erros. Solução e VisualHarness foram reconstruídos após a restauração da ação de repetição. A solução também foi reconstruída após o ajuste das fixtures. Verificador e Nebula foram reaproveitados porque as entradas desses dois projetos ficaram idênticas. |
| Suíte integral padrão | 220 classes no snapshot `f662d7f`. A primeira rodada registrou 3.878 aprovados, 3 falhas de fixtures e 9 skips condicionais. Os 3 casos corrigidos passaram na reexecução. O detalhe por caso está em `suite-summary.json`. |
| Regressão após correção | 33 aprovados no commit dos candidatos, 0 falhas e 0 ignorados. Inclui diagnóstico, foco, atalho de repetição e revisão de lote. |
| Nebula | 54 aprovados, 0 falhas e 0 ignorados. |
| Segurança e Registro | 74 aprovados no gate final do CI reproduzido localmente, 0 falhas e 0 ignorados. Após o ajuste das fixtures, os 15 casos da guarda de Registro e dos imports de assembly também passaram. O gate da distribuição examinou 286 binários. |
| Recuperação | 50 casos de recuperação portátil, 44 de recuperação WinGet e 102 de autoatualização passaram na suíte. O pipeline executou o recuperador do pacote. Em C: e D: NTFS, os quatro testes condicionais de quarentena foram executados em 12 cenários, todos aprovados. |
| Gates de automação | Fixtures de identidade do workflow e da tag, menu oficial e notas passaram. As notas 1.0.1 também passaram pelo leitor oficial de blob Git. |
| Smoke PT-BR, EN-US e ES-ES | PT-BR → EN-US → ES-ES → PT-BR. Navegação, persistência e saídas 0. Em cada rodada, SQLite `integrity_check=ok`, `user_version=1` e zero processos da cópia em teste. |
| Dados do portátil 1.0.0 → 1.0.1 | O ZIP oficial 1.0.0 abriu em pasta isolada e criou o SQLite. A árvore `Data` de teste foi levada para a nova extração. Após o smoke, a linha de histórico continuou legível e as amostras de backup e quarentena conferiram byte a byte. A primeira comparação do fixture assumia LF. A repetição comparou com os arquivos reais da amostra, gravados em CRLF. |
| WinGet | Schema e `winget validate` aprovados em cinco cópias descartáveis com URL fictícia e hash do EXE. Configuração x64 por máquina, elevação, ARP, versão e parâmetros conferidos. O CLI inicialmente avisou que os cabeçalhos de schema haviam sido omitidos durante a cópia. A inclusão dos cabeçalhos originais eliminou os avisos. |

A suíte integral usou o runner de log persistente indicado em `AGENTS.md` e um snapshot isolado. Resultados e saídas completas ficam em `verified/` e `gates/`. Os gates que exigem infraestrutura de CI ou laboratório constam abaixo.

## Candidatos e procedência

Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa06`. Os cinco arquivos da automação unsigned ficam em `candidatos-finais\`.

| Arquivo | SHA-256 |
| --- | --- |
| `WinCoreManager-1.0.1-win-x64-setup.exe` | `bcd1b2228db134ae270b01557fdba8a9e24aa5ffc0385053b26214781a36d8c0` |
| `WinCoreManager-1.0.1-win-x64-portable.zip` | `159606467163cef5268149b5d21d7950b86b9b7602dff5ce8c8a73d2b9c5c3ff` |
| `WinCoreManager-1.0.1-win-x64-distribution.txt` | `5616c888657225d9f1acdd904abc38f12b2b897793e1923762061a8d1da072ee` |
| `WinCoreManager-1.0.1-source.zip` | `73b82d2de43dc521b5bad52c18aac1c87350d1e8b38b1a4f81c109a3977486c1` |
| `SHA256SUMS.txt` | `8106d7ef5c1ea07a6f826d46a8ce2416b9339fd03bd1edc0c299a7d17aded340` |

O pipeline usou o compilador Inno Setup 7.1.1 x64 com os hashes fixados. Recompilar o instalador a partir da extração do ZIP produziu o mesmo SHA-256 do EXE. O gate oficial conferiu o manifesto, os hashes, o ZIP de código-fonte contra o Git, a identidade interna e os limites do pacote. O ZIP tem 328 arquivos e uma entrada para a pasta `Data`, totalizando 88.345.237 bytes comprimidos. O filtro de artefatos de build e a presença do WebView2 passaram.

O instalador, o aplicativo, o atualizador e o recuperador reportam versão de produto 1.0.1. Os dois MP3 distribuídos estão incorporados ao assembly do aplicativo com os mesmos bytes do código-fonte. A paridade do EXE cobre esse assembly. Os 39 casos de `StableEtapa09eTests`, que cobrem os fluxos de som e suas preferências, passaram na suíte.

## SBOM

`WinCoreManager-1.0.1-win-x64.cdx.json`, SHA-256 `ade49c835badf29a03c74200c1d42b3b12fe819845ac62a0ab93f8d4aa562bff`. O CycloneDX 1.6 foi gerado do EXE e do ZIP finais. Passou no schema, na checagem das referências e na regeneração byte a byte. Os 362 registros incluem o inventário de 328 arquivos do ZIP com hashes. Os 264 ativos do grafo principal de runtime foram reconciliados com o conteúdo distribuído.

A composição permanece `incomplete`. A origem e a licença por recurso incorporado, as dependências internas dos bundles e do binário Native AOT e o inventário interno do motor Inno e da arte do assistente ainda têm cobertura parcial. O SBOM fica nas evidências. O contrato de oito artefatos da publicação é o mesmo do pipeline existente.

## Cenários NOT-RUN

- **Instalação real em Windows descartável.** Windows Sandbox indisponível e `Get-VM` recusou acesso ao token local. Ficaram pendentes instalação nova, atualização/reparo 1.0.0 → 1.0.1, desinstalação, interrupções, dois perfis, preservação dos dados instalados e execução real dos modos silenciosos e com progresso. A instalação existente no host ficou fora dos ensaios.
- **Laboratório elevado.** Os dois casos exigidos pelo CI elevado e a sonda de execução do SensorSetup requerem laboratório com elevação. O gate binário e de hash do SensorSetup passou. A automação de conta dedicada do CI e a execução oficial do workflow ficaram para a integração posterior.
- **Outros cenários.** Três benchmarks com E/S física ficaram no padrão do CI, com o opt-in desativado. A reprodução audível e a homologação manual pertencem à Etapa 07. Nenhuma submissão ao catálogo ou envio a serviços de análise foi executado.

Roadmap público, roadmap do ciclo e backlog registram o aceite local e as pendências da Etapa 07. A atualização do Graphify e o resultado da checagem de árvore limpa estão nas evidências.
