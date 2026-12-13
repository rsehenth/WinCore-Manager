# Etapa 01 do Stable · Desinstalador Avançado

A Etapa 01 habilita a seleção voluntária de resíduos cuja associação ao aplicativo é plausível e inconclusiva. A versão declarada permanece `1.0.0-rc.27`.

## Alterações

- A investigação preserva a relação entre uma pasta de dados observada no snapshot pré-desinstalação e seus resíduos quando a instalação desaparece. Ela confere a identidade física da pasta. Provas de instalação já reconhecidas também sustentam a revisão de componentes cuja propriedade exclusiva ficou indeterminada. Sem a evidência correspondente, o item continua somente para consulta.
- Arquivos e diretórios elegíveis exigem confirmação individual. O resumo final identifica a associação inconclusiva, lista os alvos e pede confirmação para executar a operação. A seleção por alta confiança inclui somente alvos exclusivos elegíveis.
- A revisão distingue itens protegidos de operações indisponíveis e exibe os motivos. Dados pessoais identificados, objetos comprovadamente de terceiros, referências ativas e redirecionamentos inseguros continuam protegidos. Uma árvore precisa passar na revisão de todos os seus membros.
- Uma entrada do Registro inconclusiva só entra na revisão de remoção com referência específica validada, prova de conteúdo, identidade física, snapshot vinculado e escopo do usuário. As rotas administrativas mantêm os requisitos anteriores. O executor reavalia cada alvo. A ausência de KTM preserva a origem e mantém a rota de backup verificado apenas onde já existia na RC.27.
- Foram reaproveitados o diário, a quarentena, o Histórico, os backups, a proteção contra sobrescrita e a recuperação da RC.27. O [Bulk Crap Uninstaller](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller/blob/master/source/UninstallTools/Junk/Confidence/ConfidenceGenerators.cs) serviu de referência para diferenciar confiança e escolha do usuário. As alterações desta etapa foram implementadas no código do WinCore Manager. [Licenciamento](LICENSING.md)

## Comparação

| Caso | RC.27 | Etapa 01 |
| --- | --- | --- |
| AudioRouter · estrutura do relato | 12 encontrados, 12 inconclusivos, 0 selecionáveis, investigação parcial | 12 encontrados, 12 inconclusivos, 12 selecionáveis voluntariamente, investigação parcial |
| Seleção automática no caso AudioRouter | 0 | 0 |
| Recusa e remoção no caso AudioRouter | Sem ação para a seleção | Recusa individual e recusa final preservam os arquivos. Após os dois aceites, a operação põe a pasta e seus 11 descendentes em quarentena, registra a remoção e permite recuperar os 12 objetos. |
| vMix · fixture de instalação e ProgramData | Biblioteca e arquivo sem prova exclusiva não selecionáveis | Biblioteca e arquivo de dados inconclusivos selecionáveis mediante consentimento no contexto exigido pelo alvo. Driver e backup pessoal ficam protegidos. |
| Streamlabs · fixture NSIS e Electron | Binário sem prova exclusiva não selecionável | Binário inconclusivo selecionável mediante consentimento. Alias Electron, preferências e guardas de dados pessoais continuam cobertos. |

O executável original do [AudioRouter 0.0.38](https://github.com/MrDesjardins/audiorouter/releases/tag/v0.0.38) foi extraído de uma imagem administrativa MSI em diretório descartável. A tabela do MSI confirma `LocalAppDataFolder\AudioRouterApp` e a versão dos metadados do executável. A regressão usa esse executável e recria a disposição relatada dos resíduos. A retirada da instalação e a limitação do snapshot foram controladas no teste. O teste confirma recusa, aceite, quarentena real no NTFS, Histórico e restauração da estrutura e do conteúdo de laboratório. As fixtures vMix e Streamlabs também exercitam o executor nativo de desinstalação de processos, Registro e recuperação em alvos descartáveis.

A reprodução do ciclo completo de instalação, abertura e desinstalação do AudioRouter publicado pelo projeto permanece pendente em um Windows descartável. O Windows Sandbox estava indisponível e o acesso ao inventário Hyper-V foi recusado ao token da sessão. A homologação manual é do proprietário.

## Validação técnica

A regressão direcionada executou 261 casos, com 258 aprovados, zero falhas e três ignorados. Os casos ignorados exigem criação de link simbólico, teste nativo elevado em ProgramData ou cenário de máquina entre volumes. Os cenários nativos representativos de vMix e Streamlabs passaram. A sonda local de KTM em modo leitura retornou 0 em HKCU e HKLM. As regressões com indisponibilidade simulada confirmaram a preservação das chaves e de escritas concorrentes.

A verificação do portátil confere arquivos, procedência, manifesto e os 273 binários do pacote. Os builds intermediários e demais temporários desta tarefa permanecem nos diretórios do laboratório. A política automática da ferramenta bloqueou a remoção recursiva. O arquivo `cleanup.log` registra os locais preservados.

## Evidências

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0`.

- `baseline-ref.txt`, `baseline-ci-counts.txt`, `baseline-nebula.json`, `baseline-four-builds.txt` e `baseline-signed-verification.log` registram identidade, CI, testes e verificação ECDSA P-256 do ZIP oficial. A chave pública foi extraída do ZIP oficial cuja soma SHA-256 já havia sido conferida.
- `baseline-repro.trx` registra a regressão intencional sobre o commit oficial. `etapa01-verificado.trx` e `etapa01-verificado.log` registram a validação da implementação. Os logs incluem os cenários representativos e as condições de KTM.
- `reference/audiorouter-admin-image-retry.log` registra a extração do MSI original. SHA-256 do MSI `6694525d3b2c073e956900398b5f5bde1c3f3ac3ad8ed2e5420b37dfb3120914`. SHA-256 do executável extraído `3a1d5f37c144827faa78ac589fa6c96f95903ce6002797fd202181b83a53bf0d`.
- `graphify-etapa01.log` registra a atualização do grafo da worktree.
- `etapa01-candidato/` contém o ZIP portátil de laboratório, seu código-fonte correspondente e `SHA256SUMS.txt`. A validação é do tipo `UnsignedCandidate`. O pacote corresponde ao commit `50d142b288f96486ffabe742b3346d5e92f70776`. SHA-256 do ZIP portátil `464408844eb9f7f6999de5e191a18ea949f7fa019e6dd51a888aef57fa9d10c1`.

## Roteiro para homologação do proprietário

1. Em um Windows descartável, instale o AudioRouter 0.0.38, abra o programa e encerre-o. Guarde uma cópia dos dados de teste e ponha uma gravação identificável em uma pasta de dados para verificar a proteção.
2. Desinstale pelo WinCore Manager portátil e aceite a investigação. Confira os motivos, os itens protegidos e a quantidade de resultados inconclusivos. Use **Selecionar alta confiança** e confirme que nenhum inconclusivo foi marcado.
3. Selecione manualmente um arquivo inconclusivo, recuse a confirmação individual e confira a caixa desmarcada. Depois confirme a seleção individual, recuse a limpeza no resumo e confira o arquivo na origem.
4. Repita com aceite final. Confira a saída dos alvos selecionados e o resultado em Histórico e Backups. Recupere os dados e verifique o conteúdo e a proteção contra sobrescrita de um novo arquivo no destino.
5. Repita em PT-BR e EN-US. Para vMix e Streamlabs, confirme a preservação de configurações, backups pessoais e dados de terceiros quando protegidos. Em um ambiente que já esteja sem KTM, verifique a mensagem do Registro e a preservação da origem.

Próxima atividade, após autorização do proprietário. Etapa 02 com DeepSeek 4.1 Flash e raciocínio baixo.
