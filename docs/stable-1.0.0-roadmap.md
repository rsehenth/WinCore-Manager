# WinCore Manager 1.0.0 Stable

A primeira versão estável será publicada como `v1.0.0`, no canal Stable, em uma GitHub Release regular. O ciclo de RCs terminou na RC.27. A versão declarada durante o desenvolvimento permanece `1.0.0-rc.27`.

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
| 03 | Modal de Saúde dos Discos em Sensores | Sonnet 5.5 · High | Planejada |
| 04 | Menu lateral recolhível em todos os módulos | Sonnet 5.5 · High | Planejada |
| 05 | Preferência por usuário para solicitar elevação em aberturas manuais | GPT 6.1 Terra · High | Planejada |
| 06 | Integração e validação consolidada | GPT 6.1 Terra · High | Depois das etapas 01 a 05 |
| 07 | Uma revisão técnica independente das alterações e reteste dos achados concretos | Opus 5.5 · High | Depois da integração |
| 08 | Candidato portátil e roteiro para homologação manual pelo proprietário | Proprietário | Depois da revisão |
| 09 | Preparação definitiva para a primeira publicação Stable | GPT 6.2 Sol · High | Exige autorização explícita |

A distribuição portátil ZIP é obrigatória. Instalador EXE, site oficial, divulgação e candidatura ao SignPath Foundation ficam fora do escopo. A chave privada, a assinatura e a publicação ficam sob responsabilidade do proprietário. Push, PR, merge e tag dependem de autorização.

[Backlog e critérios de aceite](stable-1.0.0-backlog.md)
