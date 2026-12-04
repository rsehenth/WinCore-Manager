# RC.20 — Etapa 8B — Complementação visual da Central de Apps

Complemento da Etapa 8; não cria uma décima etapa principal.

## Escopo entregue

- 40 logos locais normalizados em `src/WinCoreManager/Assets/AppLogos/`, registrados como
  `Art.app.<id>` e incorporados ao executável. Fora de `Assets/Icons`, para o `AppIcon` manter a
  moldura e o recuo.
- Cadeia de resolução sem mudança: ícone da instalação, `Art.app.<id>`, cache remoto, fallback vetorial.
- `EssentialApp.cs`, `AppCenterIcons.cs`, `AppIcon.xaml(.cs)` e o catálogo não foram alterados.

## Cobertura

| Medida | Aplicativos |
| --- | --- |
| Alguma fonte de arte definida | 69/72 |
| Arte incorporada, disponível offline | 43/72 |
| Dependentes exclusivamente de fonte remota | 26/72 |
| Sem nenhuma fonte de arte definida | 3/72 |

Foram recebidas 43 imagens. As de `vc-redist` (símbolo do VS Code), `vc-aio` (símbolo do Visual
Studio) e `klite` (ícone do Media Player Classic) são de outro produto e não foram incorporadas.

Os 26 remotos continuam no fallback vetorial numa instalação limpa sem internet e sem cache.
A sonda de serviço segue medindo 61/72. Detalhes em [APPCENTER-EXPANSAO.md](APPCENTER-EXPANSAO.md).

## Imagens

Normalização, procedência, SHA-256 e restrições: [APPCENTER-ICONES-LOCAIS.md](APPCENTER-ICONES-LOCAIS.md).

- 40 arquivos, 1.020.217 bytes; nenhum acima de 200 KB.
- Placa neutra clara em `7zip`, `github-cli` e `inkscape`.
- `uv`: o arquivo recebido tem fundo escuro e marca rosa, diferente da especificação (fundo branco);
  o mesmo flood fill foi aplicado sobre o fundo real e as bordas antialiasadas foram preservadas
  como transparência parcial.
- Única ampliação: `virtualbox` (1,12×).
- Para revisão visual do proprietário: `7zip` (recorte no arquivo de origem) e `xna` (pouco legível).

## Validação

| Verificação | Resultado |
| --- | --- |
| `dotnet build -c Release -warnaserror` | 0 erros, 0 avisos |
| Suíte completa em série | 2457 testes: 2445 aprovados, 9 falhas, 3 ignorados |
| Reexecução das áreas afetadas (Nebula, AppCenter, resíduos) | 211/211 |
| Linha de base no `HEAD` 48a36c1, em worktree limpo | as 5 falhas restantes se repetem |
| Após retirar as três imagens (Nebula e AppCenter) | 63/63, com build `-warnaserror` limpo |
| `VisualHarness --rc20-applogos`, Claro e Escuro | 40 logos locais, 2 artes anteriores, 1 VSCodium, 29 fallbacks |

As 9 falhas da suíte completa:

- 2 de `NebulaPresentationTests`, causadas pela etapa: o contrato esperava 59 artes de 128 px.
  Passou a exigir 95, com 256 px apenas para os logos locais. Corrigidas.
- 2 de resíduos (`ResidueSupervisedRemovalTests`, `ResidueHardeningTests`), causadas pelo `TEMP`
  da execução apontado para o D:. Passam com o `TEMP` padrão.
- 5 anteriores à etapa e preservadas: os 2 casos de `HomologacaoTests` do rótulo Temp,
  `Queue_tail_survives_an_abrupt_exit_between_two_attempts_and_resumes_after_review` e 2 casos
  en-US de `Rc19_recovery_warning_renders_evidence_and_respects_package_blocks`, que esperam
  "Outcome inconclusive" e recebem "Inconclusive result".

A suíte completa não foi repetida depois da correção das duas falhas da etapa; só as áreas afetadas.

Evidências: `1.0.0-rc.20-etapa8b/capturas` (folhas de contato e Central de Apps) e
`1.0.0-rc.20-etapa8b/validacao` (TRX, logs, manifesto e script de normalização).

## Pendências para a Etapa 9

- Conferência visual da Central de Apps pelo proprietário no executável Release.
- Imagens corretas de `vc-redist`, `vc-aio` e `klite`; revisão visual de `7zip` e `xna`.
- Decisão sobre as restrições registradas, antes de publicar.
- Os dois casos en-US de `Rc19_recovery_warning…`, que não estavam registrados antes.
- Quatro PNGs substituídos continuam em `Assets/Icons` e no executável, sem nenhuma referência
  (`amd_drivers`, `freebuff`, `mister_download_manager`, `tracedraw`).
