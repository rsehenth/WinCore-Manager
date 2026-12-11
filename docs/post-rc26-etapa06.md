# RC.27 — 06 — Interface Revisar resíduos e localização

**Em andamento; não homologada e não concluída.** O proprietário aprovou tecnicamente a Etapa 05 e autorizou prosseguir. A homologação manual ocorrerá após a Etapa 07 e ao final do ciclo RC.27. Não houve homologação manual nesta etapa.

## Progresso

A revisão apresenta resumo de arquivos e pastas e itens do Registro selecionados, tamanho estimado, itens protegidos, inconclusivos e sujeitos a confirmação. A evidência de investigação distingue tamanho zero de desconhecido; resultados legados que usam zero como sentinela permanecem desconhecidos. O resumo evita contar seleções sobrepostas. **Desmarcar todos** alcança ambas as abas e revoga os consentimentos. A revisão permite filtrar o conteúdo investigado de uma pasta, preservando seleções em outras pastas e abas. Os detalhes permitem copiar caminhos, consultar e copiar a origem física do Registro e abrir uma pasta existente ou a localização de um arquivo usando navegação validada; falhas são informadas. A cobertura das fontes de arquivos e Registro é consultável. Configurações, backups, licenças e logs com classificação específica recebem explicações complementares no consentimento. A política da Etapa 05 e os bloqueios do executor legado permanecem em vigor.

## Verificação parcial

- Regressão qualificada: 534 aprovados, zero falhas. A primeira rodada teve 533 aprovações e uma falha na comparação literal da grafia `Temp`/`temp` em fixture de junction; o controle isolado e a repetição com a grafia física `D:\Testes\temp` passaram. A fixture de Lixeira passou separadamente com TEMP no perfil. NebulaFeaturesHarness.Tests passou com 54 casos. Logs e TRX no diretório de evidências abaixo.
- Quatro builds Release com `-warnaserror --no-incremental` passaram após as alterações visuais.
- Capturas sintéticas vMix em PT-BR e EN-US, temas claro e escuro, 1280 × 820 e 960 × 640. Arquivos, Registro, pasta mista com itens protegidos e cobertura parcial, seleção e consentimento foram inspecionados. O ajuste de altura permite consultar a lista em janela menor e alcançar detalhes e ações por rolagem.

Evidências: `D:\Testes\WinCoreManager-Evidence\post-rc26\06-interface-revisar-residuos`.

## Pendências para concluir a Etapa 06

Faltam o portátil e o smoke isolado em ambos os idiomas, a identificação dos binários e hashes e a conferência final das evidências. A localização do Registro é consultável e copiável, mas não existe mecanismo seguro de navegação direta até a chave sem alterar o Registro. Nenhuma remoção dos novos itens foi implementada ou simulada. A divergência paralela de idioma da Etapa 03 permanece aberta no backlog.

A próxima etapa do roadmap é a 07, mas a 06 ainda precisa ser concluída e tecnicamente validada antes de avançar.
