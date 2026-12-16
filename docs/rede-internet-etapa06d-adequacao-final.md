# Etapa 06D — Adequação final do módulo Rede e Internet

Worktree: `D:\Testes\Worktrees\WinCoreManager\network-internet`, branch `feature/network-internet`, base `b2a809e`. Versão estável preservada: `v1.0.2`. Data: 2026-12-16.

## 1. Resumo executivo

As integrações nativas de teste de velocidade Cloudflare e LibreSpeed foram efetivamente retiradas do produto distribuído, sem reescrita de histórico e sem remover os demais recursos do Diagnóstico de Rede. A aba Diagnóstico de Rede passou a exibir uma seção compacta **Teste de velocidade da Internet** com quatro links externos fixos, abertos exclusivamente no navegador padrão por ação voluntária.

Os achados A-05, A-10 e A-11 foram encerrados; A-06 a A-09 deixaram de ser aplicáveis ao produto após a retirada dos motores. A conferência direcionada do Wi-Fi confirmou estruturas nativas, permissões e descarte de recursos e corrigiu a derivação de frequência para usar a banda apenas quando inequívoca pelo PHY.

Build Release sem incremental, testes direcionados, suíte integral única, empacotamento e verificação de licenças concluíram sem erros. Não houve push, tag, release ou alteração de versão.

## 2. Arquivos removidos e preservados

### Removidos do produto

- `src/WinCoreManager/Models/Network/SpeedTestModels.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/SpeedTest/SpeedTestSupport.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/SpeedTest/CloudflareSpeedTestEngine.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/SpeedTest/LibreSpeedEngine.cs`
- `src/WinCoreManager/Services/Network/Diagnostics/SpeedTest/NetworkSpeedTestService.cs`
- Testes exclusivos dos motores: `tests/.../Network/Diagnostics/SpeedTestTests.cs` e `SpeedTestAuditTests.cs`
- Referências, comandos, propriedades, registro de DI, classes de exportação/histórico e recursos de localização exclusivos dos motores de velocidade.

O código anterior permanece recuperável no histórico do Git, em especial nos commits `6c44306` e `b2a809e`; o histórico não foi reescrito.

### Preservados

- Todo o restante do Diagnóstico de Rede: adaptadores, velocidade negociada, Ethernet/Wi-Fi, conectividade, latência/jitter/perda, gateway/DNS/IPv4/IPv6/HTTPS, monitoramento de 30 s/60 s/5 min, gráficos, traceroute, resumo, histórico e CSV/TXT.
- Correção A-01: endpoint HTTPS `https://www.google.com/generate_204`.
- Scanner de Rede, Benchmark DNS, Benchmark de Rede, Informações de Drivers e demais módulos.
- Correções P-01, P-04 e P-05 (validadas pelos testes direcionados).
- Teste de Rede existente (`Services/Benchmark/NetworkBenchmark.cs`), mantido sem alteração. Ele ainda utiliza `speed.cloudflare.com` para o benchmark próprio do módulo Benchmark; a situação fica registrada separadamente, fora do escopo desta retirada.
- GPL-3.0 do WinCore Manager, avisos do NETworkManager e WirePeep, licenças e atribuições dos demais componentes, e referências históricas dos motores de velocidade.

### Movidos/atualizados

- Capturas da Etapa 05E regeneradas em `docs/rede-internet-etapa05e/`: `05-testes-velocidade-externos-simulado.png` substitui `05-teste-velocidade-simulado.png`; `07-parcial-monitoramento-simulado.png` substitui `07-parcial-limite-dados-simulado.png`.
- `docs/rede-internet-etapa05e-diagnostico.md`: apenas os links/captions das duas imagens renomeadas foram ajustados; o relatório histórico permanece preservado.
- Avisos atualizados: `THIRD-PARTY-NOTICES.md`, `distribution/Licencas/AVISOS.md`, `NOTICE-CloudflareSpeedtest.md`, `NOTICE-LibreSpeed.md` e `docs/LICENSING.md`.

## 3. Evidências da retirada efetiva dos motores

- Nenhum tipo do namespace `WinCoreManager.Services.Network.Diagnostics.SpeedTest` existe no assembly compilado.
- Não existem no assembly os tipos/estados `CloudflareSpeedTestEngine`, `LibreSpeedEngine`, `NetworkSpeedTestService`, `SpeedTestSupport`, `SpeedTestResult`, `SpeedTestProvider`, `SpeedTestLimits`, `SpeedTestProgress`, `SpeedTestStatus` ou `SpeedTestPhase`.
- O `NetworkDiagnosticViewModel` não possui `StartSpeedTestCommand`, `SelectedProvider`, `IsCloudflareSelected`, `IsLibreSpeedSelected`, `SpeedStatusText`, `SpeedProgress`, `SpeedDownloadText`, `SpeedUploadText`, `HasSpeedResult`, `SpeedLimitedByCap`, `SpeedDataCapText`, `SpeedPrivacyText` nem campo `_speedTest`.
- A árvore de código não contém implementação nem endpoints internos dos motores: `speed.cloudflare.com/__down`, `librespeed.org/backend-servers/servers.php`, `garbage.php`, `empty.php`, `SpeedTestRunner`, `SpeedTestHttp`.
- A UI não possui `DiagnosticsSpeedSection`, `SpeedTestStartButton`, `SpeedTestCancelButton`, `ProviderCloudflareRadio`, `ProviderLibreSpeedRadio`, `SpeedStatusText` ou `SpeedProgressBar`.
- O DI de `App.xaml.cs` não registra mais os motores nem o serviço de velocidade; o ViewModel não recebe mais `NetworkSpeedTestService`.
- O histórico salvo não grava nem saneia resultados de velocidade; arquivos antigos com a propriedade extra continuam compatíveis com a desserialização padrão.
- Testes de ausência: `SpeedTestRemovalTests.Assembly_has_no_integrated_speed_test_engine_types`, `View_model_has_no_integrated_speed_test_commands_or_state` e `Source_tree_has_no_integrated_speed_test_implementation_or_endpoints`.

## 4. Seção de serviços externos e links confirmados

Na aba Diagnóstico de Rede, a seção **Teste de velocidade da Internet** exibe o texto “Escolha um serviço externo para medir a velocidade e a qualidade da sua conexão.” e os quatro botões:

| Opção | URL validada |
| --- | --- |
| Cloudflare | `https://speed.cloudflare.com/` |
| LibreSpeed | `https://librespeed.org/` |
| Fast.com | `https://fast.com/` |
| Speedtest by Ookla | `https://www.speedtest.net/pt` em PT-BR; `https://www.speedtest.net/` em EN-US e ES-ES |

- Validação estrita: HTTPS, host fixo, caminho `/` (ou `/pt` apenas no Speedtest), porta padrão, sem userinfo, query ou fragmento.
- Abertura exclusiva pelo navegador padrão (`LaunchUri`) em clique voluntário; sem WebView, scraping, captura de resultados, APIs particulares, automação ou comunicação prévia.
- Informação discreta: “Os testes são realizados no navegador e estão sujeitos às políticas de privacidade dos respectivos serviços.”
- Testes: `External_measurement_links_allow_only_the_four_authorized_https_urls`, `Speedtest_link_uses_the_official_localized_path_only_for_portuguese` e `Diagnostic_history_load_export_localization_and_external_links_work_in_view_model`.

## 5. Achados da auditoria e pendências

| ID | Estado | Evidência |
| --- | --- | --- |
| A-05 | Encerrado | Motores nativos removidos; produto não contata endpoints de velocidade. O Benchmark de Rede existente é separado e permanece inalterado. |
| A-06 | Não aplicável | Limite/metodologia removidos com o motor nativo. |
| A-07 | Não aplicável | Descoberta/seleção de servidores LibreSpeed removida. |
| A-08 | Não aplicável | `ShortSamples`/limitação do motor removidos. |
| A-09 | Não aplicável | Textos e estado simulado de limite de dados removidos; captura 07 agora mostra cancelamento parcial do monitoramento. |
| A-10 | Encerrado | Subtítulo atualizado nos três idiomas para Scanner, Benchmark DNS e Diagnóstico de Rede. |
| A-11 | Encerrado | Speedtest usa `/pt` apenas em português; EN-US/ES-ES usam a URL oficial sem idioma fixo. |
| A-12 | Registrado | Build e testes executados com o SDK fixado `10.0.405` (`global.json`). O script externo `Run-VerifiedTests.ps1` não foi alterado. |

**Conferência direcionada do Wi-Fi:**

- Estruturas nativas revisadas: tamanho/offsets de `WLAN_INTERFACE_INFO` (532 bytes, cabeçalho de lista 8 bytes), `WLAN_CONNECTION_ATTRIBUTES` (604 bytes, PHY em 568, qualidade de sinal em 576) e `MIB_IF_ROW2` (1352 bytes, velocidades em 1192/1200).
- Permissões: sem elevação e sem solicitação de localização; falhas de abertura/consulta (`WlanOpenHandle`/`WlanEnumInterfaces`/`WlanQueryInterface`) retornam indisponibilidade sem interromper o adaptador.
- Descarte: `WlanFreeMemory` para lista e buffers de consulta e `WlanCloseHandle` no `finally`, inclusive em retornos antecipados.
- Dados indisponíveis: estado desconectado, sinal fora de 0–100, canal ausente/fora da faixa e banda ambígua resultam em indisponível/nulo. Corrigida a derivação de frequência para respeitar o PHY (por exemplo, 802.11g não gera 5 GHz e 802.11a/ac não geram 2,4 GHz) e protegido o cast de velocidade nativa contra estouro de `long`.
- Teste atualizado: `Wifi_frequency_is_only_derived_when_band_is_unambiguous`.

**Pendências reais:**

- Homologação prática em rede física, Wi-Fi real, VPN e navegador padrão permanece com o proprietário.
- Integração nativa de velocidade adiada até autorização dos provedores e metodologia de medição suficientemente representativa.
- A-12/script externo incompatível com o SDK fixado permanece sem alteração por estar fora do worktree.
- KTM 6801 e a falha histórica de limpeza do DualDistribution não se reproduziram nesta execução; o risco ambiental documentado permanece.

## 6. Resultados dos testes e validação

| Verificação | Resultado |
| --- | --- |
| Build Release sem incremental (`dotnet build WinCoreManager.sln -c Release --no-incremental -warnaserror`) | 0 erros, 0 avisos; 10 projetos |
| Testes direcionados iniciais (Diagnostics, NetworkAuditCorrections, SpeedTestRemoval, Localization) | 82 aprovados, 0 falhas |
| Testes direcionados finais (rede, auditoria, remoção, localização) | **237 aprovados, 0 falhas** (`targeted-final.trx`) |
| Suíte integral única sobre binários finais | **4.062 total, 4.053 aprovados, 9 ignorados, 0 falhas** em 16 min 33 s (`full/suite-integral.trx`) |
| Build `tools/VisualHarness` | 0 erros, 0 avisos |
| Build `tools/PortableReleaseVerifier` | 0 erros, 0 avisos |
| `dotnet publish` Release win-x64 (self-contained false) | 0 erros/avisos; pasta `Licencas` com 45 arquivos |
| `git diff --check` | Sem problemas de whitespace |

Os 9 ignorados da suíte são os condicionais já conhecidos (3 de E/S real de disco, 3 de quarentena entre volumes, 2 de `Stage07C` e 1 de `Stage13A`). Nenhum foi forçado. Não houve falhas KTM nem DualDistribution. Não foi feita alteração no Registro. Os arquivos não foram editados durante a suíte.

Evidências: `D:\Testes\Temp\WinCoreManager\etapa06d-20261216\` (`targeted\targeted-final.trx`, `full\suite-integral.trx`, `captures2\`, `publish\`).

## 7. Capturas atualizadas

Capturas WPF reais com dados simulados (sem medições públicas), nos temas claro, escuro e alto contraste e nos três idiomas, em `docs/rede-internet-etapa05e/`:

- **02-conectividade-simulado.png**: endpoint HTTPS/DNS simulado agora em `www.google.com`; subtítulo atualizado.
- **05-testes-velocidade-externos-simulado.png**: seção compacta “Teste de velocidade da Internet”, quatro links externos, texto de privacidade e ausência dos controles internos.
- **07-parcial-monitoramento-simulado.png**: estado parcial possível de cancelamento do monitoramento (“Cancelado — cancelado pelo usuário”, 01:24 de 05:00); removido o estado impossível de limite de dados.
- **10-en-us-dark-simulado.png** e **12-pt-br-alto-contraste-simulado.png**: links externos localizados, contraste e acessibilidade conferidos.
- **01, 03, 04, 06, 08, 09, 11 e 13**: regeneradas para refletir o subtítulo, o aviso de velocidade do link e a ausência dos resultados de velocidade no histórico.
- `README-EVIDENCIAS.txt` atualizado.

## 8. Estado do empacotamento e licenciamento

- `dotnet publish` Release `win-x64 --self-contained false` concluiu sem erros/avisos.
- `Licencas` publicada com **45 arquivos**, preservando `THIRD-PARTY-NOTICES.md`, `AVISOS.md`, avisos e licenças do NETworkManager e WirePeep, demais componentes e os arquivos históricos do Cloudflare Speedtest e LibreSpeed (marcados como referência histórica; nenhum código dos motores está presente).
- `THIRD-PARTY-NOTICES.md`, `AVISOS.md`, `NOTICE-CloudflareSpeedtest.md`, `NOTICE-LibreSpeed.md` e `docs/LICENSING.md` documentam a remoção dos motores, a adjacência de autorização dos provedores e a integração externa apenas por links.

## 9. Checklist de homologação manual

- [ ] Abrir a aba Diagnóstico de Rede e confirmar a seção **Teste de velocidade da Internet** com os quatro botões: Cloudflare, LibreSpeed, Fast.com e Speedtest by Ookla.
- [ ] Confirmar que nenhum dos quatro botões faz requisição interna antes do clique e que cada um abre apenas o navegador padrão, na URL esperada, por ação voluntária.
- [ ] Em PT-BR, confirmar Speedtest em `https://www.speedtest.net/pt`; em EN-US e ES-ES, confirmar `https://www.speedtest.net/`.
- [ ] Confirmar o texto de privacidade da seção e a ausência de WebView, captura de resultados ou controles internos de velocidade.
- [ ] Confirmar **HTTPS Aprovado** com `www.google.com` (A-01) e os cenários de ICMP bloqueado com HTTPS funcional e falha de DNS.
- [ ] Conferir adaptadores Ethernet, Wi-Fi, VPN e virtuais; velocidade negociada; DHCP/estático; IPv4/IPv6; gateway/DNS; erros/descartes; sinal, frequência, canal e padrão Wi-Fi; indisponibilidade graciosa sem elevação nem solicitação de localização.
- [ ] Monitoramento 30 s, 60 s e 5 min; cancelar e fechar o aplicativo durante a execução; confirmar estado parcial e encerramento seguro.
- [ ] Traceroute alcançável, inalcançável e com saltos sem resposta.
- [ ] Exclusão mútua com Scanner, Benchmark DNS e Benchmark de Rede; liberação após sucesso, falha, cancelamento e encerramento.
- [ ] Salvar, abrir e limpar histórico; exportar CSV/TXT e conferir neutralização de fórmulas, UTF-8 e ausência de seção de velocidade.
- [ ] PT-BR, EN-US e ES-ES; temas claro, escuro e alto contraste; teclado e leitor de tela.
- [ ] Revisar o Benchmark de Rede existente separadamente: ele continua usando `speed.cloudflare.com` e não foi alterado nesta etapa.
- [ ] Verificar o pacote portátil/instalador e a pasta `Licencas` publicada.
