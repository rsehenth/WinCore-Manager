# RC.27 — 06 — Interface Revisar resíduos e localização

**Em andamento; não homologada e não concluída.** O proprietário aprovou tecnicamente a Etapa 05 e autorizou prosseguir. A homologação manual ocorrerá após a Etapa 07 e ao final do ciclo RC.27. Não houve homologação manual nesta etapa.

## Progresso

A revisão apresenta um resumo de arquivos e pastas e itens do Registro selecionados, tamanho estimado, itens protegidos, inconclusivos e sujeitos a confirmação. Quando um tamanho é zero ou desconhecido no modelo existente, o resumo indica que o tamanho é desconhecido. A ação **Desmarcar todos** alcança ambas as abas e revoga os consentimentos. Os detalhes permitem copiar o caminho e abrir uma pasta existente ou a localização de um arquivo usando a navegação validada; falhas são informadas. Caminhos de Registro podem ser copiados. O estado vazio de arquivos distingue investigação parcial. A política da Etapa 05 e os bloqueios do executor legado permanecem em vigor.

## Verificação parcial

- Testes direcionados de política e seleção: 92 aprovados; regressão adicional de identidade, investigação, segurança, seleção e localização: 153 aprovados; NebulaFeaturesHarness.Tests: 54 aprovados. Logs e TRX no diretório de evidências abaixo.
- Quatro builds Release com `-warnaserror --no-incremental` passaram após a revisão visual.
- Capturas sintéticas da fixture vMix em PT-BR e EN-US, temas claro e escuro, 1280 × 820. Foram inspecionadas as capturas de arquivos, Registro e consentimento; uma mistura de idiomas e uma coluna truncada foram corrigidas e as capturas refeitas. A matriz visual ainda não cobre todos os cenários e resoluções solicitados.
- Graphify atualizado incrementalmente após as alterações de código.

Evidências: `D:\Testes\WinCoreManager-Evidence\post-rc26\06-interface-revisar-residuos`.

## Pendências para concluir a Etapa 06

Faltam a apresentação e navegação completas de pastas mistas, detalhes de origem física do Registro e acesso seguro à sua localização, tratamento completo da cobertura e cancelamento, distinção confiável entre tamanho zero e desconhecido na origem, contagem sem sobreposição também para seleções legadas, explicações individuais mais específicas e a matriz integral de testes e capturas solicitada. Faltam regressões completas das Etapas 02–05, verificações completas de localização e navegação, portátil e smoke isolado em ambos os idiomas, identificação dos binários e hashes. Nenhuma remoção dos novos itens foi implementada ou simulada. A divergência paralela de idioma da Etapa 03 permanece aberta no backlog.

A próxima etapa do roadmap é a 07, mas a 06 ainda precisa ser concluída e tecnicamente validada antes de avançar.
