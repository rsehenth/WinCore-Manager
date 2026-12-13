# WinCore Manager 1.0.0 Stable

A primeira versão estável será publicada como `v1.0.0`, no canal Stable, em uma GitHub Release regular. O ciclo de RCs terminou na RC.27. A Etapa 08 passou a declarar `1.0.0` nos candidatos de laboratório.

## Baseline e ambiente

- [RC.27](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.0-rc.27), commit `4b11e66b9d18bda65cefa584d4d3dc4993fb6884`. A tag local e remota apontam para o mesmo commit. [CI oficial](https://github.com/rsehenth/WinCore-Manager/actions/runs/48989023184)
- Baseline informada pelo proprietário com 3.648 testes aprovados, zero falhas, nove ignorados, 74 verificações elevadas, Nebula 54/54, quatro builds Release e distribuição assinada e validada.
- Branch `feature/stable-1.0.0`, worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0` e evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0`.
- Referências técnicas em [roadmap da RC.27](post-rc26-roadmap.md), [backlog da RC.27](post-rc26-backlog.md) e [verificação 15B](post-rc26-etapa15b-verificacao-final.md).

## Sequência

| Etapa | Entrega | Modelo recomendado | Estado |
| --- | --- | --- | --- |
| 01 | [Seleção voluntária de resíduos inconclusivos elegíveis](stable-1.0.0-etapa01-desinstalador.md) | GPT 6.2 Sol · Extra High | Implementada e validada em laboratório. Ciclo real do AudioRouter pendente. |
| 02 | [Aviso localizado ao lado de Corrigir Explorer e MarkText na Central de Apps](stable-1.0.0-etapa02-aviso-explorer-marktext.md) | DeepSeek 4.1 Flash | Implementada; validação de laboratório registrada. |
| 03 | [Modal de Saúde dos Discos em Sensores](stable-1.0.0-etapa03-modal-saude-discos.md) | Sonnet 5.5 · High | Implementada; validação de laboratório registrada. |
| 04 | [Menu lateral recolhível em todos os módulos](stable-1.0.0-etapa04-menu-lateral-recolhivel.md) | Sonnet 5.5 · High | Implementada. O smoke complementar foi concluído na Etapa 05. |
| 05 | [Preferência por usuário para solicitar elevação em aberturas manuais](stable-1.0.0-etapa05-preferencia-administrador.md) | GPT 6.2 Sol · High | Implementada e validada em laboratório. |
| 06 | [Instalador próprio EXE e distribuição portátil ZIP](stable-1.0.0-etapa06-instalador-distribuicao-dupla.md) | A definir | Implementada. Candidatos verificados localmente. Ciclo real do instalador pendente em Windows descartável. |
| 07 | [Internacionalização em espanhol](stable-1.0.0-etapa07-internacionalizacao-espanhol.md) | A definir | Implementada e validada em laboratório; candidatos e smoke nos três idiomas. |
| 08 | [Integração e validação consolidada](stable-1.0.0-etapa08-integracao-validacao.md) | GPT 6.1 Terra · High | Candidatos Stable gerados e transição portátil validada. O ciclo instalado em Windows descartável é condição de publicação. |
| 09 | [Revisão técnica direcionada](stable-1.0.0-etapa09-revisao-tecnica.md) e [correções 09B](stable-1.0.0-etapa09b-correcoes.md) | Opus 5.5 · High | Concluída. M-01, M-02, M-03, B-01 e B-03 a B-06 foram corrigidos. B-02 foi revertido por decisão do proprietário, e a elevação direta do EXE verificado continua, sem reabertura automática. Candidatos definitivos de `53a73c1`. O ciclo instalado descartável continua sendo condição de publicação. |
| 09C | [Acelerar abertura de menus](stable-1.0.0-etapa09c-menu-show-delay.md) | GPT 6.2 Sol · High | Implementada e validada em laboratório. Ajuste único de `MenuShowDelay` por usuário, com backup exato, reversão verificada, 22 testes novos, quatro builds Release, Nebula 54/54, candidatos EXE e ZIP e smoke nos três idiomas. O teste real da API e a homologação manual ficam para a Etapa 10. |
| 09D | [Revisão técnica final direcionada](stable-1.0.0-etapa09d-revisao-final.md) | Opus 5.5 · High | Concluída. D-01 (tipo de Registro não restaurável no MenuShowDelay) foi corrigido em `f944571`, que é o novo commit dos binários. Suíte integral com 3.745 aprovados, 2 falhas dependentes de KTM indisponível no host (I-01) e 30 ignorados. Quatro builds, Nebula 54/54, recuperação 13/13, smoke nos três idiomas e paridade EXE↔ZIP aprovados. Candidatos em `etapa09d\candidatos`. O ciclo instalado continua sendo condição de publicação. |
| 09E | [Efeitos sonoros](stable-1.0.0-etapa09e-efeitos-sonoros.md) | — | Validada em laboratório; candidatos de `4b46a34`. Direitos dos áudios confirmados na Etapa 12. |
| 10 | Homologação manual pelo proprietário | Proprietário | Aprovada pelo proprietário, conforme informado. As verificações técnicas pendentes das Etapas 09D e 09E não ficam aprovadas por isso. |
| 11 | [Screenshots oficiais EN-US e READMEs](stable-1.0.0-etapa11-screenshots-readme.md) | Haiku 5.5 | Concluída. A [Etapa 11B](stable-1.0.0-etapa11b-menu-delay-candidatos.md) corrigiu o MenuShowDelay, incluiu a captura EN-US do cartão e gerou candidatos não assinados em `42edc3e`. Capturas do instalador, do modal de Saúde dos Discos, do MarkText e da análise de espaço continuam pendentes. |
| 11B | [Correção do MenuShowDelay e novos candidatos](stable-1.0.0-etapa11b-menu-delay-candidatos.md) | Haiku 5.5 | Concluída. Constantes corrigidas (`e9f85e1`), tradução do cartão corrigida (`e311bab`), candidatos verificados em `42edc3e`. Homologação manual pelo proprietário pendente. |
| 12 | [Preparação final para publicação Stable](stable-1.0.0-etapa12-preparacao-publicacao.md) | Codex | Homologação aprovada pelo proprietário, com encerramento das rodadas na VM. Corrigidos o roteiro de saída e a verificação de remoção no Stage13A. Resultados históricos, casos NOT-RUN e direitos dos MP3 registrados. A publicação depende do CI oficial, da validação do SHA de `main` e da assinatura pelo proprietário. |

O proprietário confirmou na Etapa 12 os direitos de redistribuição dos dois áudios da Etapa 09E, inclusive no binário e no ZIP de código-fonte.

**Achado bloqueante da Etapa 11:** o MenuShowDelay usava as constantes incorretas `0x0069` e `0x006A`. A leitura alterava a rolagem e Aplicar deixava o atraso dos menus intacto. A Etapa 11B corrigiu ambos os códigos em `e9f85e1`. A Etapa 12 revalidou a leitura real e levou a correção aos candidatos de `e013802`. Aplicação e reversão em VM passaram na Etapa 12, com roda e tipo originais preservados. [Registro do achado](stable-1.0.0-etapa11-screenshots-readme.md#menushowdelay-achado-bloqueante)

A distribuição Stable inclui o instalador EXE e o ZIP portátil, produzidos juntos a partir do mesmo commit. Ambos são verificados antes da publicação. Site oficial, divulgação e candidatura ao SignPath Foundation estão fora do escopo. A chave privada, a assinatura e a publicação ficam sob responsabilidade do proprietário. Push, PR, merge e tag dependem de autorização.

[Backlog e critérios de aceite](stable-1.0.0-backlog.md)
