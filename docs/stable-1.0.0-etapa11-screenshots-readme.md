# WinCore Manager 1.0.0 Stable · Etapa 11 · Screenshots oficiais e READMEs

Etapa documental e visual. Não altera o código funcional do aplicativo nem os binários homologados. Registra a aprovação da homologação manual informada pelo proprietário, sem presumir aprovadas as verificações técnicas pendentes das Etapas 09D e 09E.

**Achado bloqueante encontrado nesta etapa:** o `MenuShowDelay` usa constantes erradas do `SystemParametersInfo` e altera a rolagem da roda do mouse ao ser lido. Veja [MenuShowDelay: achado bloqueante](#menushowdelay-achado-bloqueante). Ele precisa ser corrigido e homologado antes da Etapa 12. **Atualização:** a correção está no commit `e9f85e1` (constantes GET `0x006A` e SET `0x006B`, com teste de regressão); a homologação em VM descartável ainda está pendente. **Etapa 11B:** o cartão também foi traduzido (`e311bab`), a captura EN-US foi adicionada e os candidatos foram gerados em `42edc3e`; ver [Etapa 11B](stable-1.0.0-etapa11b-menu-delay-candidatos.md).

## Ambiente

- Branch `feature/stable-1.0.0`, worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`.
- HEAD aprovado antes desta etapa: `5dc243853cfe18a67fe4add3d1bcff6d33217f50`. Ele altera apenas documentação em relação aos binários.
- Commit dos binários: `4b46a34a5d20434ead27cd6f84529a0f38cfc7a7`. A diferença entre `4b46a34` e o HEAD aprovado são três arquivos de documentação das Etapas 09E e backlog.
- Versão: `1.0.0`.
- Candidatos homologados em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09e\candidatos-4b46a34`. Os SHA-256 foram conferidos contra a tabela da [Etapa 09E](stable-1.0.0-etapa09e-efeitos-sonoros.md):

| Arquivo | SHA-256 | Conferido |
| --- | --- | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | `e723075887faa26e2f589f2ee6217147548695aa91ebf9ee29f9bf51a1a0bd9e` | sim |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | `430963dd6ea1e3069cecdf20a6f9c6d1eaf549c3c36789bd11e51102e234f4e5` | sim |
| `WinCoreManager-1.0.0-source.zip` | `e621db67801afabfc7b9ce4ef95b637fa587f202425773d5be30451e9714a6d0` | sim |
| `SHA256SUMS.txt` | `ee93580b620fc36ca27304ac5874a2f53f9ca0bbeb72430309a4662072740ebd` | sim |

## Método de captura

- **Aplicativo:** as capturas vêm do `VisualHarness` (`tools\VisualHarness`), que renderiza as páginas reais do WinCore Manager com dados sintéticos. É o método já usado nas capturas públicas desde a RC.22. O harness foi compilado em Release a partir do HEAD, cujo código do produto é o mesmo dos binários de `4b46a34`. Os binários homologados não foram alterados. O build do harness recompilou as bibliotecas referenciadas dentro das pastas `bin\` e `obj\`, que o Git ignora.
- **Idioma:** `en-US` em todas as capturas do aplicativo. A janela de primeira abertura lista os três idiomas por definição.
- **Temas:** escuro em todos os módulos. Claro em duas capturas de referência (Painel e Central de Apps).
- **Resolução:** 1280×820, com o Painel em 1280×1060 para acomodar os cartões de estado.
- **Formato:** WebP, qualidade 88, com 1280×820 ou dimensões nativas do componente (Splash, Widget, Painel).
- **Dados:** demonstração. Hardware, aplicativos, processos e leituras são fixtures (`Example NVMe 1 TB`, `Fixture.App1`, `Atlas Notes` etc.).
- **Alterações de tooling:** `tools\VisualHarness\ReadmeCapture.cs` teve três mudanças: a tela de abertura passou a mostrar `1.0.0` (antes `1.0.0-rc.26`), e foram adicionadas capturas do menu lateral recolhido, da tela de Configurações com preferências e sons, e da janela de primeira abertura. Uma captura do cartão de MenuShowDelay e uma captura do cartão do MarkText na Central de Apps foram tentadas e descartadas, pelos motivos abaixo.

## Inventário

| Conjunto | Antes | Agora |
| --- | ---: | ---: |
| Capturas EN-US (`docs/assets/screenshots/en/`) | 27 | 31 |
| Capturas PT-BR (`docs/assets/screenshots/pt-BR/`) | 27 | 0 (pasta removida) |

Capturas EN-US:

- **Atualizadas (26):** `about`, `app-center`, `benchmark`, `cleanup`, `dashboard`, `dashboard-light`, `disk-health`, `drivers`, `first-run-language`, `maintenance`, `my-computer`, `privacy`, `process-list`, `process-overview`, `process-recommendations`, `sensors`, `services`, `settings`, `splash`, `startup`, `tweaks`, `tweaks-settings`, `uninstaller`, `updates`, `updates-progress`, `widget`.
- **Novas (4):** `app-center-light`, `settings-preferences`, `settings-sounds`, `sidebar-collapsed`.
- **Não atualizada (1):** `space-analysis`. A captura desta etapa usaria o disco real deste computador (cabeçalho "Quick scan · C:" e nomes de pastas reais), então não foi publicada. O arquivo anterior foi mantido e está sinalizado nos READMEs como versão anterior.
- **Removidas:** a pasta `docs/assets/screenshots/pt-BR/` inteira (27 arquivos). Com a regra de capturas exclusivamente EN-US, os READMEs PT-BR e EN-US usam o mesmo conjunto em inglês, com legendas em português no README PT-BR.

## Cobertura das funcionalidades pedidas

| Funcionalidade | Situação | Captura |
| --- | --- | --- |
| Desinstalador Avançado | Coberta pela página `uninstaller`, que tem o título **Advanced Uninstaller** | `uninstaller.webp` |
| Modal de Saúde dos Discos | **Não capturada.** O modo `--rc22-disk-health` parou na lista de sensores e foi interrompido. A janela e a sua captura ficam pendentes | Cartão de saúde em Manutenção (`disk-health.webp`) |
| Menu lateral recolhido | Coberta | `sidebar-collapsed.webp` |
| Aviso de Corrigir Explorer e MarkText na Central de Apps | **Não capturada.** O cartão do MarkText não é renderizado na lista virtualizada da Central de Apps no harness | Central de Apps geral (`app-center.webp`) |
| Preferência permanente de administrador | Coberta, tela de Configurações | `settings-preferences.webp` |
| MenuShowDelay em Tweaks | **Não publicada.** O cartão mostra um valor errado por causa do achado bloqueante | Nenhuma |
| Configurações dos efeitos sonoros | Coberta | `settings-sounds.webp` |
| Seleção dos três idiomas | Coberta pela janela de primeira abertura (com os três idiomas) e pela seção de idioma em Configurações | `first-run-language.webp`, `settings-sounds.webp` |
| Instalador próprio em ambiente descartável | **Não capturada.** Não há ambiente descartável autorizado. O roteiro da Etapa 09D proíbe testar o EXE na máquina principal | Nenhuma |

## READMEs

- **README.md (EN-US) e docs/README.pt-BR.md (PT-BR)** foram reescritos integralmente, mantendo a estrutura e as seções de créditos, licença, marcas e avisos de terceiros.
- Destaques: primeira versão estável 1.0.0, ainda **não publicada** (com a pré-versão mais recente 1.0.0-rc.27 citada como referência); instalador EXE e ZIP portátil gerados a partir do mesmo commit; três idiomas (English, Português e Español); Central de Apps com 75 aplicativos recomendados; novidades do ciclo (menu lateral recolhível, preferência de administrador, efeitos sonoros configuráveis, janela de Saúde dos Discos em Sensores, aviso na Central de Apps); capturas EN-US atualizadas; recuperação de dados e quarentena; assinatura ECDSA P-256 dos pacotes de atualização; transparência sobre a ausência de Authenticode.
- Site oficial **https://wincoremanager.pages.dev** citado no topo e em "Links oficiais" de ambos os READMEs.
- MenuShowDelay não aparece nos destaques dos READMEs enquanto o achado bloqueante não for resolvido.
- Não foi criado README adicional em espanhol.

## Validação

| Verificação | Resultado |
| --- | --- |
| Links e caminhos relativos dos READMEs | 47 de 47 em cada README resolvidos; âncoras internas sem quebras |
| Imagens referenciadas | 31 arquivos, todos referenciados, nenhum órfão; nenhuma referência a `pt-BR/` restante |
| Versão nas capturas | `1.0.0` visível na barra lateral, em Configurações (Versão atual: 1.0.0) e na tela de abertura |
| Interface EN-US | Conferida visualmente em folha de contato das 31 capturas, em miniatura; janela de idioma com os três idiomas por definição |
| Dados pessoais | Revisão visual das capturas. Os dados são fixtures; a captura de Espaço não foi publicada por usar o disco real |
| Binários homologados | SHA-256 do setup, do ZIP, do ZIP de código-fonte e do `SHA256SUMS.txt` conferidos contra a Etapa 09E (tabela acima). Nenhum arquivo de `src\` foi alterado |
| Suíte integral e builds | Não executados, conforme o pedido. Foi compilado apenas o `VisualHarness`, necessário para as capturas |
| Graphify | Não reconstruído: não houve alteração de código do produto |

## MenuShowDelay: achado bloqueante

**Defeito confirmado por leitura do código e do SDK instalado.**

- `src\WinCoreManager\Services\WindowsFeatures\WindowsMenuShowDelayPlatform.cs` define `SpiGetMenuShowDelay = 0x0069` e `SpiSetMenuShowDelay = 0x006A`.
- No `WinUser.h` do SDK 10.0.26100.0 (`um\WinUser.h`), `0x0069` é `SPI_SETWHEELSCROLLLINES`. `SPI_GETMENUSHOWDELAY` é `0x006A`, e `SPI_SETMENUSHOWDELAY` é `0x006B`.
- Consequências:
  1. **Leitura:** `Read()` chama `SystemParametersInfo(0x0069, 0, …)`, que define o número de linhas da roda do mouse como `0` e não preenche o valor de saída. O cartão mostra "0 ms" enquanto o Registro tem `400`.
  2. **Efeito colateral:** toda abertura da página Tweaks, e toda leitura do cartão, altera a rolagem da roda do mouse no computador do usuário. Confirmado nesta etapa: após uma execução do harness que abriu a página Tweaks, `SPI_GETWHEELSCROLLLINES` retornou `0`, enquanto o Registro (`HKCU\Control Panel\Desktop\WheelScrollLines`) continha `3`.
  3. **Aplicação:** `Apply` chama `SystemParametersInfo(0x006A, valor, …)`, que é a leitura de MenuShowDelay e ignora o valor. O Registro é gravado, mas o atraso efetivo não muda.

**Reversão feita nesta etapa:** o valor ativo de rolagem da roda foi restaurado para `3`, o mesmo valor do Registro (`SPI_SETWHEELSCROLLLINES` com `fWinIni=SPIF_SENDCHANGE`). Verificado depois: `SPI_GETWHEELSCROLLLINES = 3`. As execuções posteriores usaram `--only` e não abriram a página Tweaks; o valor foi conferido em `3` após cada uma.

**Verificação:** em `WindowsTweakPlatform.cs`, as constantes de animação (`0x0048`/`0x0049`) e a leitura de arrastar janela completa (`0x0026`) conferem com o SDK. As demais constantes desse arquivo não foram conferidas nesta etapa.

**Ação recomendada, fora desta etapa:** corrigir as constantes (GET `0x006A`, SET `0x006B`) e adicionar um teste que as compare com o `WinUser.h` ou com valores fixos documentados; revalidar a página Tweaks e o cartão de MenuShowDelay numa VM descartável; gerar novos candidatos. Enquanto isso, a Etapa 12 não deve prosseguir com esse binário.

## Limitações reais

- Capturas do instalador e do modal de Saúde dos Discos não foram feitas.
- O cartão do MarkText e o cartão de MenuShowDelay não foram publicados.
- Espaço de disco mantém a captura anterior.
- As capturas usam fixtures e não substituem a validação do aplicativo em hardware real.
- A página Sensores das capturas mostra a temperatura da CPU como indisponível. Esse estado vem da fonte de demonstração do harness e não foi verificado como comportamento do produto.
- O ciclo instalado do EXE, a atualização com UAC real e a validação em Windows descartável continuam pendentes, conforme a [Etapa 09D](stable-1.0.0-etapa09d-revisao-final.md).
- A confirmação dos direitos de redistribuição dos dois áudios da [Etapa 09E](stable-1.0.0-etapa09e-efeitos-sonoros.md) continua pendente.
- O AudioRouter físico e os testes que exigem KTM e elevação, listados na Etapa 09D, continuam pendentes.

## Arquivos de evidência

- Capturas brutas do harness, logs e a lista de tentativas desta etapa: `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa11\`.
- Os diretórios temporários de trabalho em `D:\Testes\Temp\WinCoreManager\etapa11-491956411636` foram removidos depois da cópia para a evidência.

## Próxima atividade

**Corrigir o MenuShowDelay e homologar de novo** antes da **Etapa 12 — Preparação e publicação do WinCore Manager 1.0.0 Stable**. A Etapa 12 exige autorização explícita.
