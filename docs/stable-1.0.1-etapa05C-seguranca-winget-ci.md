# WinCore Manager 1.0.1 — Etapa 05C — Segurança, WinGet e estabilidade do CI

Execução local em `feature/stable-1.0.1`, a partir de `3b316f107ff381a02b399bb5525e1fcf8990309a`, HEAD aprovado da Etapa 05B. A referência pública é v1.0.0, `90175d83440b0238fa0f953ba3f30f92482d9473`. Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.1\etapa05C`. O relatório e os commits cobrem a preparação local. O inventário final, o ciclo da 1.0.1 e a aprovação pelo catálogo ainda dependem das etapas posteriores. Authenticode permanece um objetivo futuro, sem previsão de implementação.

## WinGet

### Identificador e manifestos

Em 14/12/2026, o WinGet v1.30.320 consultou a fonte `winget` pelo ID exato `br.WinCoreManager` e pelos nomes `WinCore` e `WinCore Manager`, todos sem resultado. A API de `microsoft/winget-pkgs` retornou 404 para `manifests/b/br` e a busca de PRs abertos por `WinCoreManager` veio vazia. Nesse recorte, nenhum conflito foi encontrado. O esquema 1.28.0 aceita `br.WinCoreManager` e a estrutura `b/br/WinCoreManager`. A convenção usual é `Publisher.Package` e o identificador é sensível a maiúsculas no caminho. O prefixo `br` não identifica o Publisher na convenção usual, mas não há proibição formal encontrada. O catálogo poderá questionar a associação entre prefixo e editor. O valor escolhido e a identidade registrada foram preservados. [Authoring](https://github.com/microsoft/winget-pkgs/blob/master/doc/Authoring.md) · [Schema 1.28.0](https://github.com/microsoft/winget-pkgs/tree/master/doc/manifest/schema/1.28.0) · [Políticas](https://github.com/microsoft/winget-pkgs/blob/master/doc/Policies.md)

Os [cinco modelos](../manifests/b/br/WinCoreManager/1.0.1) têm locale padrão `en-US` e traduções `pt-BR` e `es-ES`. A licença do aplicativo combinado é GPLv3. Os modelos omitem `InstallerUrl`, `InstallerSha256` e o link das notas até a release real. Os quatro arquivos que trazem todos os campos obrigatórios passaram pelo schema. O arquivo de instalador aponta somente as duas ausências obrigatórias esperadas, confirmadas também por `winget validate`. Em uma cópia descartável para v1.0.0, com dados oficiais e o hash conferido, os cinco passaram no schema e no `winget validate` com saída 0. Isso comprova o formato. A correlação ARP e o ciclo via catálogo exigem validação separada.

### Instalador e coexistência

| Aspecto | Evidência e limite |
| --- | --- |
| Identidade e arquitetura | Inno Setup 7.1.1 x64, por máquina, com elevação e destino padrão em Program Files x64. Nome `WinCore Manager` e Publisher `Lucas Sehnem` no fonte e nos metadados do EXE oficial. Registro ARP em HKLM 64-bit, chave `{7E5B1C3A-9D42-4F6B-8A17-2C0E5D9B4F31}_is1`, com `DisplayVersion`. O ProductCode do manifesto é o sufixo da chave ARP existente. O CI confirmou a chave e a versão 1.0.0. [Instalador](../installer/WinCoreManager.iss) |
| Windows mínimo | O instalador declara `MinVersion=10.0`. O manifesto usa `10.0.17763.0` porque Windows 10 1809 é o piso documentado do cliente WinGet. O suporte das edições depende do ciclo de inclusão no .NET e da disponibilidade do App Installer. Este é um limite para a distribuição, com validação do produto feita no ambiente histórico do CI. [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) · [.NET 10](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md) |
| Parâmetros e UAC | `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-` oculta a interface de setup. `/SILENT` no lugar de `/VERYSILENT` mantém progresso, conforme Inno. O CI histórico exercitou o primeiro modo; o progresso via cliente e a experiência UAC do WinGet ficam para o candidato real. UAC continua obrigatório em sessão sem elevação, mesmo com argumentos silenciosos. O `[Run]` usa `skipifsilent`. [Parâmetros do Inno](https://jrsoftware.org/ishelp/topic_setupcmdline.htm) |
| Instalação, atualização e downgrade | O CI v1.0.0 executou instalação inicial, reinstalação, argumentos do atualizador, recusa de downgrade 0.9.0, testes de app aberto e recuperação após interrupção. CI conferiu 323 arquivos comuns ao ZIP. O manifesto usa atualização no lugar (`UpgradeBehavior: install`). Confirmar a atualização real da v1.0.0 para a v1.0.1 e o tratamento de registros legados em Windows descartável. [CI v1.0.0](https://github.com/rsehenth/WinCore-Manager/actions/runs/49171077411) |
| Desinstalação e dados | A remoção comprovou propriedade do destino, removeu arquivos próprios, preservou arquivo alheio, dados de perfil e cópia portátil, e limpou as entradas de startup da edição instalada nos dois perfis carregados. O CI usa o comando de desinstalação registrado. Reconfirmar a origem ARP e a remoção pelo WinGet no ciclo final. [Teste de ciclo](../tools/Test-WinCoreInstaller.ps1) |
| Códigos e reinício | Em Inno, `0` indica conclusão nos modos de instalação usados e `1–8` descrevem falha, cancelamento ou recusa. As fixtures exigem `0` no sucesso e código diferente de zero na recusa. O manifesto não remapeia recusas para sucesso. O Setup usa `/NORESTART` no caminho silencioso e o instalador tem `RestartApplications=no`; conferir logs e ausência de reinício de ambos os comandos na matriz final de WinGet. [Códigos do Setup](https://jrsoftware.org/ishelp/topic_setupexitcodes.htm) · [Desinstalador](https://jrsoftware.org/ishelp/topic_uninstcmdline.htm) |

O cliente WinGet correlaciona nome, editor, versão e chave ARP da instalação e usa o SHA-256 do catálogo para conferir o EXE. O atualizador próprio compara a versão do assembly com a versão da release, diferencia registro instalado de cópia portátil e exige as verificações ECDSA do canal. A edição instalada eleva o setup autenticado com `/WINCOREUPDATE /NORESTART /LANG=...`. O modo especial exige instalação existente e aguarda a saída da instância instalada. O WinGet usa o modo normal e o setup recusa instalação ou desinstalação com o aplicativo aberto. A cópia portátil usa ZIP, reserva da transação, verificação de integridade e recuperação próprios. Ela fica fora do pacote inicial do catálogo. [Atualizador instalado](../src/WinCoreManager/Services/SelfUpdate/InstalledUpdate.cs) · [Transação portátil](../src/WinCoreManager/Services/SelfUpdate/PortableUpdateTransaction.cs)

A reserva de lote em `SelfUpdateViewModel` coordena as operações iniciadas no WinCore. Um `winget.exe` externo trabalha fora dessa reserva. A contenção de duas operações de setup passa pelo mutex global, pelo marcador bloqueado enquanto a edição instalada está aberta, pela comprovação do destino e pelo bloqueio de downgrade. A simultaneidade do WinGet externo com o handoff do atualizador é cenário de laboratório pendente. Nessa situação, fechar o aplicativo e executar uma atualização por vez. Não houve alteração no instalador, nos caminhos de atualização ou nas proteções do SensorHost.

### Etapa 08B — submissão futura

1. Obter o EXE oficial da 1.0.1 e verificar a assinatura de distribuição, o manifesto e a origem do download. Confirmar SHA-256 com `Get-FileHash` ou `winget hash` e com o digest da release.
2. Preencher `InstallerUrl`, `InstallerSha256` e `ReleaseNotesUrl` com os dados oficiais. Conferir o schema aceito na ocasião, ID, caminho, ARP, versão e Publisher. Remover os avisos de modelo apenas na cópia final.
3. Usar `winget validate --manifest <diretório>`. Em Windows descartável autorizado, testar os modos silencioso, progresso e interativo, elevação e recusa de UAC, atualização 1.0.0 → 1.0.1, downgrade, dados, ARP, concorrência e desinstalação. Registrar códigos e logs.
4. Com autorização, criar o PR em `microsoft/winget-pkgs` e acompanhar automação e revisão. Se a equipe do catálogo exigir outro prefixo, obter uma decisão do proprietário antes de mudar `br.WinCoreManager`.
5. Após aprovação, executar os comandos abaixo em ambiente isolado e atualizar READMEs e site somente após confirmar a resolução pelo catálogo. [Submissão](https://learn.microsoft.com/windows/package-manager/package/) · [Validação do catálogo](https://github.com/microsoft/winget-pkgs/blob/master/doc/Validation.md)

```powershell
winget install --id br.WinCoreManager --exact
winget upgrade --id br.WinCoreManager --exact
winget uninstall --id br.WinCoreManager --exact
```

## Segurança, SBOM e licenças

O [guia público de verificação](../CODE_SIGNING.md) complementa `SIGNING.md`, `SECURITY.md` e o manual de publicação. Os sete hashes de `SHA256SUMS.txt` da v1.0.0 conferiram. O verificador existente autenticou o ZIP, o EXE e o manifesto com o SPKI público fixado, validou os metadados de versão, commit e canal e verificou a identidade interna esperada. Nenhum instalador ou executável de release foi aberto. A publicação oficial continua com oito arquivos.

O [SBOM preliminar e o procedimento da Etapa 06](sbom/README.md) usam CycloneDX 1.6. O inventário básico tem 34 componentes e a variante com arquivos 365. Ambos passaram o schema e a checagem de referências. A segunda geração sem hashes de arquivos produziu o mesmo SHA-256. Dependências internas dos auxiliares e direitos por ativo continuam identificados como lacunas.

A revisão de atribuições confirmou os textos GPLv3 e MIT originais, avisos do BCUninstaller e StellarHub, licenças NuGet, .NET/WPF, SQLite, WebView2 SDK e componentes de monitoramento no ZIP de referência. O instalador distribui o engine Inno. Os avisos agora distinguem o motor do compilador, SDK do runtime WebView2 e imagens locais de downloads externos. Fontes de interface são referenciadas no Windows e não foram encontradas como fontes distribuídas. Os avisos registram Blender Open Data e o código gráfico derivado.

A autorização de redistribuição dos MP3 foi confirmada pelo proprietário. O histórico não estabelece autoria, origem individual, alcance da autorização, direito de modificação ou de redistribuição por terceiros. Registrar a autorização e seu alcance por arquivo, mantendo qualquer documento privado sob controle do proprietário. As marcas do App Center, o ícone VSCodium e imagens do assistente merecem verificação de origem e condições por ativo, preservando a atribuição existente. A presença de uma imagem no bundle, de um texto de licença do código associado ou de uma marca identificadora, por si só, deixa a licença da imagem em aberto. Nenhum recurso foi alterado. [Avisos](../THIRD-PARTY-NOTICES.md) · [Inventário histórico dos ícones](APPCENTER-ICONES-LOCAIS.md)

## CI

### Investigação e correção

Hipótese testada: a espera de 200 ciclos ociosos do dispatcher termina antes de o inventário assíncrono abrir o diálogo pós-desinstalação. A regressão adia a segunda leitura da fixture por 220 ciclos ociosos e retém o caminho real de WPF. Antes da correção o teste falhou no limite de 25 s de `WpfTestThread`; a sessão de reprodução foi interrompida pelo VSTest para evitar repetir o bloqueio em todos os testes. Critério de parada: obter falha dirigida antes, aprovação repetida depois, e preservar as verificações do diálogo, comandos, histórico e inventário.

O diff integral de `52cdea86713996fdac635baff5e23fd601b95523` tem três arquivos. O primeiro troca a contagem ociosa por polling temporizado. O segundo tenta fechar todas as janelas da aplicação após timeout e marca o dispatcher perdido. O terceiro comprova a liberação após um diálogo abandonado de propósito. O HEAD de 05B mantinha a espera por contagem e não tinha correção equivalente. O teste desta etapa mantém o handler real da página e agenda o clique no próprio momento em que ele abre o diálogo. Isso elimina a corrida sem aumentar limites. O encerramento global proposto poderia fechar janelas de outra execução quando o timeout pertencesse a uma espera pelo lease e ainda deixar uma operação de encerramento enfileirada. A mudança de infraestrutura compartilhada e o teste de recuperação genérico ficaram na branch original, preservada no mesmo SHA. [Teste atualizado](../tests/WinCoreManager.Tests/UninstallerSelectionTests.cs)

### Histórico remoto

A amostra contém as últimas 80 execuções consultadas em 14/12: 62 verdes e 18 falhas. Identidade, etapas, trechos de logs e asserções estão em `ci-runs.json`, `ci-etapas-falhas.txt`, `ci-failure-excerpts.log` e `ci-detalhes.log`. A mesma revisão pode gerar mais de uma execução.

| Execuções | Classificação sustentada |
| --- | --- |
| `49162712173`, `49163467096`, `49164531368` | Infraestrutura/fixture do ciclo de instalação. Perda do handle do processo, interrupção na fase errada do Inno, atalho opcional ausente no cenário de reinstalação. Recusar o diretório sem prova de propriedade era comportamento esperado do gate. Correções anteriores já estão na Stable. [Relatório histórico](stable-1.0.0-etapa12-preparacao-publicacao.md#correções-e-validação-final) |
| `48982491728`, `48982489720` | Contexto ambiental e configuração do executor RC.27. Fixtures de HKCU rodaram com token elevado e foram recusadas. A execução como usuário padrão e a verificação de KTM, perfil e hive já estão na Stable. A asserção separada de lançamento nativo também foi observada. [Diagnóstico RC.27](post-rc26-etapa17-preparacao-publicacao.md) |
| `48643560651`, `48615421113`, `48429574959`, `48292911238` | Divergências em asserções de reconciliação, conclusão e recuperação WinGet. Há sinais de temporização de fixtures e ordem de leitura, sem causa comum comprovada para todos os casos. As famílias dirigidas `14D`, `12M2` e `12M` passaram nesta etapa. |
| `48614876093`, `48213857358`, `48213607160` | Enumeração modificada em RC.25, compatível com concorrência. O passo de testes e uma exceção aparecem nos metadados/trechos, com acesso completo aos logs limitado. Em RC.23, o mesmo SHA falhou também em asserções da Limpeza. A causa do produto ou fixture não foi demonstrada nesta etapa. |
| `47889473078`, `47889386635`, `47155622764` | Diferenças de estado em UI e de privilégio/ambiente. O log de RC.22 mostra `ElevatedTarget` em lugar do resultado esperado `Blocked` no caso de processo descartável. O caso de desinstalação por máquina de RC.18 tem asserção divergente e causa aberta. |
| `47299864601`, `47299832309` | Timeout nos testes de apresentação do atualizador e divergência de tamanho de janela em RC.19. Os logs não vinculam esses timeouts à corrida de diálogo comprovada nesta etapa. |
| `47186069286` | Gate de recuperação corretamente vermelho: o executável de recuperação retornou 5 quando o smoke exigia 0. A origem do código 5 na revisão antiga não foi reaberta. |

A coleta registrou um timeout TLS ao ler logs e o run RC.24 inclui uma mensagem de acesso remoto, sem vínculo demonstrado entre rede e a asserção que falhou. A amostra não confirma falha por dependência indisponível. As correções ocorridas entre commits são histórico de desenvolvimento. A Stable oficial passou em `main` e na tag. O artefato de `main` confirma os dois testes elevados aprovados. [CI em main](https://github.com/rsehenth/WinCore-Manager/actions/runs/49171077411) · [CI da tag](https://github.com/rsehenth/WinCore-Manager/actions/runs/49175367510)

O job oficial de referência levou 20m40s. A restauração da solução consumiu 18 s, os builds do VisualHarness e verificador 7 s e 3 s, Nebula 52 s, empacotamento 165 s, ciclo do instalador 138 s e suíte padrão 694 s. A solução já separa restore e build com `--no-restore`. Os projetos de ferramentas e o publish com RID/AOT têm entradas e outputs distintos. Nenhuma medição sustentou cache ou consolidação adicionais. O xUnit roda em série no CI, os testes WPF compartilham STA e o runner descartável já contém os processos, o perfil padrão e as fixtures elevadas. Cancelamento global de execuções temporariamente concorrentes afetaria checks do SHA exato no fluxo de publicação. Os timeouts continuam inalterados. O workflow e os gates permanecem idênticos ao HEAD aprovado.

### Validação local e entrega

| Verificação | Resultado |
| --- | --- |
| Build Release da solução e build Release Nebula, `-warnaserror` | Aprovados, 0 avisos e 0 erros. |
| Regressões direcionadas | 34/34, incluindo desinstalador e atualização instalada. WPF 6/6 em três rodadas separadas. Nebula 54/54. |
| Amostra WinGet e proteções do Registro | 101 testes passaram na primeira rodada. A guarda de fonte falhou porque sua descoberta de raiz a partir de `AppContext.BaseDirectory` não encontra a solução com saída externa. As guardas foram repetidas no caminho ignorado interno e passaram 15/15. |
| WinGet, assinaturas e SBOM | A CLI aceitou o conjunto de referência 1.0.0 e recusou somente os campos de release ausentes no conjunto futuro. A assinatura e os hashes da 1.0.0 e o schema/reprodução do SBOM foram verificados. |
| Limites | A matriz 1.0.1, a suíte integral e os pacotes definitivos ficam na Etapa 06. UAC pelo WinGet, correlação do catálogo, avaliação do identificador e publicação dependem da versão e das autorizações posteriores. |

Os arquivos por bloco incluem os cinco manifestos, `CODE_SIGNING.md` e índice documental, `LICENSING.md` e avisos, SBOM e gerador, `UninstallerSelectionTests.cs`, roadmaps, backlog e este relatório. O diff completo, relação de commits, HEAD e verificação de limpeza constam em `arquivos-modificados.txt`, `commits-locais.txt`, `head.txt` e `limpeza.txt` nas evidências. O Graphify é mantido na pasta ignorada do worktree.

Próxima atividade: **Etapa 06 — Integração, suíte integral e validação dos pacotes**, com GPT 6.2 Sol — High.
