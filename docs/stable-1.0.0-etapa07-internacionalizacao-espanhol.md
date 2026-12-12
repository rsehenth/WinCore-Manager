# Etapa 07 — Internacionalização em espanhol

**Estado: levantamento inicial; implementação e validação pendentes.** Este documento não atesta conclusão da etapa.

## Baseline e levantamento

- Branch `feature/stable-1.0.0`; HEAD de partida `6079aa045d858875b15caa523a2f6acad7d7c93c`.
- Os recursos `Strings.resx` e `Strings.en-US.resx` contêm 5.190 chaves cada, sem diferenças de conjunto e sem valores vazios. A igualdade de 100 valores entre idiomas não indica, por si só, erro: nomes e códigos podem ser comuns.
- Ainda não existe `Strings.es.resx`. A contagem de traduções espanholas implementadas nesta etapa é zero; a cobertura por superfície não foi estabelecida.
- A primeira execução apresenta seletor com confirmação explícita. A detecção de culturas espanholas e sua interação com a seleção do instalador precisam preservar preferências anteriores.
- O atualizador instalado seleciona `ptbr` para português e `en` para os demais idiomas. A seleção do espanhol precisa ser implementada e testada.
- As sete mensagens personalizadas declaradas no instalador possuem entradas `en`, `es` e `ptbr`. Isso não comprova a localização completa do instalador ou desinstalador.

## Pendente

Tradução e revisão das 5.190 chaves e de textos fora dos recursos; seleção e persistência do idioma; detecção regional; integração com instalador, atualizador e recuperação; verificação de placeholders, layouts e acessibilidade; testes direcionados, Nebula, quatro builds Release, smoke automatizado e dois pacotes de laboratório com hashes. Nenhum candidato ou hash foi produzido neste levantamento. A versão declarada não foi alterada.

As proteções da Etapa 06 e os limites de segurança de `AGENTS.md` permanecem aplicáveis. A homologação manual e a Etapa 08 não foram iniciadas.
