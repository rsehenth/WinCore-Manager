# Etapa 11B — Correção do MenuShowDelay e novos candidatos 1.0.0

Esta etapa corrigiu o achado bloqueante da Etapa 11, concluiu a verificação automatizada e gerou novos candidatos não assinados da versão 1.0.0 para a homologação direcionada pelo proprietário. Nenhuma homologação manual foi feita. Não houve push, PR, merge, tag, assinatura ou publicação. As condições obrigatórias das Etapas 09D e 09E continuam valendo.

Branch `feature/stable-1.0.0`, na worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`. Commit dos binários dos candidatos: `42edc3ea13590b114af9240dd5b8c161640dd30d`. Evidências: `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa11b`.

## Commits desta etapa

| Commit | Conteúdo |
| --- | --- |
| `e9f85e1` | Constantes do MenuShowDelay corrigidas: leitura com `0x006A` (`SPI_GETMENUSHOWDELAY`) e gravação com `0x006B` (`SPI_SETMENUSHOWDELAY`), conforme `WinUser.h`. Teste de regressão das constantes. |
| `cdb3478` | Relatório, roadmap e backlog com o estado do achado. |
| `3bb3608` | Teste live opt-in que confirma que a leitura não altera a rolagem da roda do mouse. |
| `e311bab` | Correção de localização do cartão (ver abaixo), com teste, e captura `tweaks-menu-delay` no VisualHarness. |
| `42edc3e` | Cartão restaurado nos dois READMEs e captura EN-US `menu-delay.webp`. Commit limpo usado para empacotar os candidatos. |

## Correções

**1. Constantes do MenuShowDelay.** O código lia com `0x0069`, que é `SPI_SETWHEELSCROLLLINES`, e isso zerava a rolagem da roda do mouse. A gravação usava `0x006A`, que é a leitura. Corrigido em `WindowsMenuShowDelayPlatform.cs`. O teste `Spi_constants_match_winuser_h_and_never_use_the_wheel_scroll_codes` compara as constantes com o SDK.

**2. Validação da leitura sem alterar a rolagem.** O teste `Reading_menu_delay_leaves_the_mouse_wheel_setting_unchanged` faz 20 leituras e compara `SPI_GETWHEELSCROLLLINES` antes e depois. Ele só roda com `WINCORE_LIVE_SPI_CHECK=1` e restaura o valor caso uma leitura o altere. Foi executado uma vez, em modo somente leitura, na sessão do proprietário, e passou. O valor da roda permaneceu `3`. Não foi feito teste negativo com o código antigo, porque isso alteraria a preferência por um instante. O ambiente não é isolado: o teste usa a sessão real, mas só lê.

**3. Localização do cartão (correção adicional).** Ao capturar o cartão em EN-US, ele apareceu com textos em português (`Registro: 400`, `Convencional (400 ms)`, mensagem de backup). A causa é que o catálogo de tradução `PresentationText` aceita apenas famílias de chaves listadas, e `MenuDelay.` não estava entre elas. A família foi incluída em `LocExtension.cs`. O teste `Menu_delay_card_text_is_translated_for_english_and_spanish` cobre o caso. Esta correção altera o binário; por isso os candidatos de `3bb3608` foram substituídos e não devem ser usados.

## Verificação

| Verificação | Resultado |
| --- | --- |
| Builds Release (solução, VisualHarness, verificador, Nebula) em `e311bab` | 4/4, 0 erros e 0 avisos: `etapa11b\builds-fix\` |
| Testes `StableEtapa09c` (MenuShowDelay) | 27 aprovados, 0 falhas |
| Família de localização (`Locali`, `PresentationText`, `LocExtension`) | 92 aprovados, 0 falhas |
| Testes de som | 18 aprovados, 0 falhas |
| Guardas de chamadas que derrubam o Windows (`Stage13B_…`, `RegistryRenameGuardTests`) | 15 aprovados, 0 falhas |
| Nebula | 54/54 |
| Teste live de rolagem | Aprovado; roda mantida em 3 |
| Procedência e manifesto de `42edc3e` | `Test-ReleaseChecksums.ps1` em `UnsignedCandidate`: verificado, sem importação de `RegRenameKey`/`NtRenameKey`/`ZwRenameKey` em 286 binários portáteis |
| Recuperação portátil (a partir do ZIP extraído) | 13/13 PASS |
| Smoke portátil, PT-BR → EN-US → ES → PT-BR | Navegação e persistência OK, saída código 0, 0 processos residuais, SQLite `integrity_check=ok`, `user_version=1` |
| Recursos de som | Ambos os MP3 aparecem no `WinCoreManager.dll` do pacote; testes de som passaram |
| Paridade EXE↔ZIP | **Não confirmada byte a byte** (ver limites) |
| Graphify | `graphify update .`: 22.147 nós e 71.923 arestas (`graphify-out` é ignorado pelo Git) |

**Smoke com sons desligados:** o roteiro foi executado a partir de uma cópia temporária que grava `StartupSoundEnabled` e `TaskCompletionSoundEnabled` como `false`. O script do repositório não foi alterado. A reprodução audível não foi validada.

**Recuperação:** a primeira tentativa recebeu o ZIP em vez da pasta e falhou por caminho inválido. O log foi preservado como `recovery-3bb3608-zip-path-error.log`. A repetição com a pasta extraída passou 13/13.

## Candidatos 1.0.0

Pasta: `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa11b\candidatos-42edc3e`. Empacotados por `tools\New-PortableRelease.ps1` sem `-PublishedBuild`, com Inno Setup 7.1.1 provisionado por `tools\Install-PinnedInnoCompiler.ps1` em `D:\Testes\WinCoreManager-Tools\inno-7.1.1`. O instalador verificou o hash fixado do bootstrap oficial.

| Arquivo | Bytes | SHA-256 |
| --- | ---: | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | 58.863.761 | `968cac6c6b5e44e6f35cc21cfeac24c2b6c1ed8838632b889c2970499c70ad93` |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | 88.322.807 | `3b97ee26050e78ac2411a31c305e3694e84c0c79249f86cc5cbd2a9b4c662f68` |
| `WinCoreManager-1.0.0-source.zip` | 11.236.092 | `a922a6fc496e2b02b49e7a0e47d39f2e9281f3066559dd82f318d17e372f7648` |
| `WinCoreManager-1.0.0-win-x64-distribution.txt` | 396 | `325e1565b037364a63a2f96ab658d291c0f913307d43877c2cadbc68e11a596a` |
| `SHA256SUMS.txt` | 427 | `1c665ea982e0d1641e4ffee915bfad423cac16ec4c52cfbe168191dcabce974f` |

O manifesto registra `version=1.0.0` e `commit=42edc3ea13590b114af9240dd5b8c161640dd30d`. Os hashes do `SHA256SUMS.txt` batem com os arquivos.

**Candidatos substituídos:** `candidatos-3bb3608` continha o cartão com texto em português e não deve ser usado. Foi mantido apenas como evidência.

## Capturas

- **Adicionada:** `docs/assets/screenshots/en/menu-delay.webp`, EN-US, tema escuro, 1280 × 820, capturada do código corrigido. O cartão mostra `Conventional (400 ms)`, `Registry: 400` e a mensagem de backup em inglês. A captura mostra o valor real da máquina do proprietário, 400 ms. Os demais valores do cartão também vêm do sistema real.
- **Total EN-US:** 32 arquivos. Nenhuma captura de PT-BR.
- **Não feitas nesta etapa:**
  - Captura do instalador: exige Windows descartável; o ensaio `Test-WinCoreInstaller.ps1 -DisposableWindows` não foi executado.
  - Janela de Disco e Saúde (modal): o modo `--rc22-disk-health` travou em etapa anterior e não foi retomado.
  - Cartão MarkText na Central de Apps: a captura não foi realizada porque o item fica fora da lista virtualizada do harness.
  - Análise de espaço sintética: a captura anterior usou o disco real e continua de fora; a imagem antiga permanece com a observação de versão anterior nos READMEs.

## READMEs

- `README.md` e `docs/README.pt-BR.md` voltaram a mostrar **Speed up menu opening** / **Acelerar abertura de menus**, com a captura EN-US e o texto de que o cartão altera de 400 ms para 50 ms com backup exato e reversão pelo WinCore.
- Nenhum README afirma que a homologação real foi concluída.
- Os dois READMEs continuam informando o site https://wincoremanager.pages.dev.

## Limites e pendências

1. **Paridade EXE↔ZIP não confirmada.** Reconstruir o instalador duas vezes a partir da pasta extraída do ZIP dá o mesmo hash (`d1379590…`), então a compilação é determinística. Esse hash difere do EXE do candidato (`968cac6c…`), que foi montado a partir da área de staging, já removida. A causa provável são metadados de arquivo no payload; não foi comprovada. O ZIP em si foi verificado pelo manifesto e pelos hashes.
2. **Instalação não validada.** Ciclo instalado, UAC, Administrator Protection, KTM (no host, a chamada retorna `6801`), AudioRouter físico e confirmação dos direitos de redistribuição dos MP3 continuam pendentes, como nas Etapas 09D e 09E.
3. **Suíte completa não executada.** Foram rodados os testes direcionados, a família de localização, as guardas e o Nebula. Os 2 testes dependentes de KTM da Etapa 09D continuam conhecidos.
4. **Graphify semântico pendente.** A atualização AST foi feita. A extração semântica de documentos (`/graphify --update`) exige sessão de assistente e não foi executada.
5. **Homologação manual.** Exclusiva do proprietário. Os candidatos estão prontos para a homologação direcionada, mas não aprovados.

## Próxima etapa

A Etapa 12 — Preparação e publicação — continua bloqueada até a homologação direcionada do proprietário sobre `42edc3e` e a conclusão das condições das Etapas 09D e 09E.
