# RC.27 — 06 — Interface Revisar resíduos e localização

O proprietário aprovou tecnicamente a Etapa 05 e autorizou prosseguir. A implementação da Etapa 06 e as verificações descritas abaixo estão disponíveis para revisão técnica. A homologação manual ocorrerá após a Etapa 07 e ao final do ciclo RC.27. Não houve homologação manual nesta etapa.

## Progresso

A revisão apresenta resumo de arquivos e pastas e itens do Registro selecionados, tamanho estimado, itens protegidos, inconclusivos e sujeitos a confirmação. A evidência de investigação distingue tamanho zero de desconhecido; resultados legados que usam zero como sentinela permanecem desconhecidos. O resumo evita contar seleções sobrepostas. **Desmarcar todos** alcança ambas as abas e revoga os consentimentos. A revisão permite filtrar o conteúdo investigado de uma pasta, preservando seleções em outras pastas e abas. Os detalhes permitem copiar caminhos, consultar e copiar a origem física do Registro e abrir uma pasta existente ou a localização de um arquivo usando navegação validada; falhas são informadas. A cobertura das fontes de arquivos e Registro é consultável. Configurações, backups, licenças e logs com classificação específica recebem explicações complementares no consentimento. A política da Etapa 05 e os bloqueios do executor legado permanecem em vigor.

## Verificação parcial

- Regressão qualificada: 534 aprovados, zero falhas. A primeira rodada teve 533 aprovações e uma falha na comparação literal da grafia `Temp`/`temp` em fixture de junction; o controle isolado e a repetição com a grafia física `D:\Testes\temp` passaram. A fixture de Lixeira passou separadamente com TEMP no perfil. NebulaFeaturesHarness.Tests passou com 54 casos. Logs e TRX no diretório de evidências abaixo.
- Após a correção para permitir consultar cobertura sem achados, a verificação direcionada de revisão, pós-desinstalação e localização passou com 88 casos. A rodada qualificada de 534 casos é anterior a essa correção; as verificações afetadas foram repetidas.
- Quatro builds Release com `-warnaserror --no-incremental` passaram após as alterações visuais.
- Capturas sintéticas vMix em PT-BR e EN-US, temas claro e escuro, 1280 × 820 e 960 × 640. Arquivos, Registro, pasta mista com itens protegidos e cobertura parcial, seleção e consentimento foram inspecionados. O ajuste de altura permite consultar a lista em janela menor e alcançar detalhes e ações por rolagem.
- O candidato portátil sem assinatura foi gerado do commit `5f99769a17523c4f0375d24252f291688b42823b`. A verificação de layout passou com 311 entradas de manifesto. O smoke abriu e encerrou o aplicativo em PT-BR e EN-US, verificou `SQLite quick_check = ok` e não encontrou processos residuais nos diretórios isolados. Portátil: `D:\Testes\WinCoreManager-Evidence\post-rc26\06-interface-revisar-residuos\portable-win-x64-final\WinCoreManager.exe`.
- SHA-256: EXE `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E`; DLL `A96B83BAE536C24497A1D422A5278044D2CC3A70C79485C2D06EE078CFD3A7C8`.
- Graphify atualizado incrementalmente. A atualização automática registra análise parcial preexistente e limitações do extrator; o grafo é evidência auxiliar.

Evidências: `D:\Testes\WinCoreManager-Evidence\post-rc26\06-interface-revisar-residuos`.

## Limites e continuação

A localização do Registro é consultável e copiável, mas não existe mecanismo seguro de navegação direta até a chave sem alterar o Registro. O tamanho zero de resultados legados continua indistinguível de tamanho desconhecido. As capturas cobrem resoluções e temas, mas não comprovam uma alteração real da escala DPI do Windows. Nenhuma remoção dos novos itens foi implementada ou simulada. A divergência paralela de idioma da Etapa 03 permanece aberta no backlog.

Os diretórios temporários isolados da sessão permanecem preservados porque a revisão automática bloqueou a remoção recursiva. A próxima etapa é a 07.
