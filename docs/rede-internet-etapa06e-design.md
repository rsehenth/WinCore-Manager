# Etapa 06E — Refinamento de design, UI/UX e usabilidade

Worktree: `D:\Testes\Worktrees\WinCoreManager\network-internet`, branch `feature/network-internet`, base `37053a6`. Versão estável preservada: `v1.0.2`. Data: 2026-12-16.

## 1. Diagnóstico visual inicial

Feito sobre capturas do código em `37053a6`, com dados simulados, antes de editar `src`.

| Tela | Problema observado | Gravidade |
| --- | --- | --- |
| Scanner | A 1160×760 só o cabeçalho da tabela aparecia; nenhuma linha de resultado. A 900×640 a tabela ficava inteira fora da janela, sem rolagem para alcançá-la. | Alta |
| Scanner | Dois cartões de configuração repetindo dados que o seletor de adaptador já mostra (tipo, estado, IPv4). | Média |
| Scanner | Contadores diferenciados só por cor e rótulo; sem explicação de "inconclusivo". | Média |
| Scanner | O endereço MAC vinha antes de fabricante e latência, empurrando as duas colunas para fora. | Baixa |
| DNS | O detalhe da linha selecionada ficava cortado abaixo da tabela. | Alta |
| DNS | Modo, protocolos e famílias quebravam em linhas sem alinhamento; DoH, DoT, P95, jitter e DNSSEC sem explicação. | Média |
| DNS | Cartões dentro de cartão nas recomendações; "sem recomendação" não indicava o próximo passo. | Baixa |
| Diagnóstico | O resumo interpretativo era a penúltima seção, depois do traceroute e dos links de velocidade. | Alta |
| Diagnóstico | Dados técnicos (descrição, fabricante, erros, DHCP) competiam com os essenciais no topo. | Média |
| Diagnóstico | Três botões primários, sete cartões e notas de método em cor de alerta. | Média |
| Diagnóstico | Antes da primeira execução, uma grade de travessões ocupava o lugar dos resultados. | Baixa |
| Drivers | Situação e assinatura, as duas informações principais, ficavam fora da área visível da tabela. | Alta |
| Drivers | Linhas de ~16 px, texto cortado sem dica, filtro de categoria em branco e sem rótulo, nenhum estado vazio. | Média |
| Drivers | "Sem driver:" e "Com problemas:" apareciam com dois-pontos dentro das células e do filtro. | Baixa |

## 2. Skills utilizadas

- `no-slop-ui`: contenção visual (menos cartões, uma ação primária por tela, cor de alerta só para alerta).
- `ui-ux-pro-max`: prioridades de UX, estados vazios e consulta às diretrizes da stack WPF.
- `design:design-critique`: estrutura do diagnóstico inicial (hierarquia, usabilidade, consistência).
- `design:accessibility-review`: conferência de estado sem depender de cor, rótulos, teclado e textos de ajuda.
- `design:ux-copy`: textos dos estados vazios, próximos passos e glossário.

Limitação: os conectores opcionais dessas skills (Figma e similares) não estão autorizados neste ambiente. A avaliação foi feita sobre o XAML e as capturas WPF.

## 3. Decisões de design

- Identidade, tokens de tema, tipografia e componentes existentes foram mantidos. Nenhum estilo global, cor, dependência ou biblioteca nova.
- Conteúdo que não cabe na janela rola com a página. As tabelas devolvem a roda do mouse à página ao chegar ao fim do próprio curso.
- Ordem de leitura do diagnóstico: conexão, verificações, resumo, monitoramento, traceroute, informações técnicas, serviços externos, histórico.
- Uma ação primária por aba. Monitoramento e traceroute usam botão padrão.
- Barras de progresso aparecem só durante a execução.
- Explicações essenciais ficam visíveis; tooltips repetem ou complementam. O glossário de DNS é um expansor, acessível por teclado.
- Nenhuma alteração em ViewModels, motores, serviços, ranking ou estatísticas.

## 4. Melhorias por módulo

**Scanner de Rede**
- Adaptador, faixa de IP e "Iniciar varredura" na mesma linha, em um único cartão.
- Contadores com ícone, rótulo e número; explicação de inconclusivo e sem resposta quando há esses resultados.
- Fabricante e latência antes do MAC.
- Estado vazio distinto para "ainda não houve varredura" e "nada corresponde à pesquisa ou ao filtro".

**Benchmark DNS**
- Modo, protocolos e famílias IP em linhas rotuladas e alinhadas.
- Recomendação logo após o seletor de grupo, com o primário destacado; aviso de escopo em seguida.
- "Sem recomendação" acompanha o que fazer para obter uma.
- Glossário "Entenda os termos" (latência, mediana, P95, jitter, perda de consultas, DNSSEC, DoH, DoT, filtragem) e dicas nos cabeçalhos da tabela.
- Detalhe da linha selecionada alcançável; contador de candidatos rotulado.

**Diagnóstico de Rede**
- Resumo interpretativo logo após as verificações.
- Topo com os essenciais (estado, IPv4, IPv6, gateway, DNS, velocidade negociada); o restante em "Informações técnicas do adaptador".
- Métricas e gráfico aparecem quando há dados; tabela de saltos aparece quando há saltos.
- Exemplo de destino no campo do traceroute.
- Serviços externos de velocidade e histórico como seções discretas, sem cartão. Os quatro links e a abertura no navegador padrão não mudaram.

**Informações de Drivers**
- Ordem das colunas: dispositivo, situação (com ícone), versão, provedor, assinatura e depois as secundárias.
- Linhas de 36 px, texto cortado com dica completa, filtro de categoria com rótulo, estado vazio.
- Ações agrupadas; "Copiar selecionado" junto aos detalhes; instrução quando nada está selecionado.
- Nota visível: uma data antiga não significa que o driver esteja desatualizado.
- Situações sem dois-pontos (vale também para o valor de situação nos arquivos exportados).

## 5. Antes e depois

Imagens com o mesmo nome nas duas pastas vêm da mesma captura simulada.

| Tela | Antes | Depois |
| --- | --- | --- |
| Scanner com resultados | ![antes](rede-internet-etapa06e-design/antes/02-scanner-resultados.png) | ![depois](rede-internet-etapa06e-design/depois/02-scanner-resultados.png) |
| Scanner sem correspondência | ![antes](rede-internet-etapa06e-design/antes/04-scanner-sem-correspondencia.png) | ![depois](rede-internet-etapa06e-design/depois/04-scanner-sem-correspondencia.png) |
| DNS, configuração | ![antes](rede-internet-etapa06e-design/antes/05-dns-inicial.png) | ![depois](rede-internet-etapa06e-design/depois/05-dns-inicial.png) |
| DNS, recomendações | ![antes](rede-internet-etapa06e-design/antes/07-dns-recomendacoes.png) | ![depois](rede-internet-etapa06e-design/depois/07-dns-recomendacoes.png) |
| DNS, tabela | ![antes](rede-internet-etapa06e-design/antes/09-dns-tabela-detalhe.png) | ![depois](rede-internet-etapa06e-design/depois/09-dns-tabela-detalhe.png) |
| DNS, inconclusivo | ![antes](rede-internet-etapa06e-design/antes/10-dns-inconclusivo.png) | ![depois](rede-internet-etapa06e-design/depois/10-dns-inconclusivo.png) |
| Diagnóstico, antes de executar | ![antes](rede-internet-etapa06e-design/antes/12-diagnostico-inicial.png) | ![depois](rede-internet-etapa06e-design/depois/12-diagnostico-inicial.png) |
| Diagnóstico, topo | ![antes](rede-internet-etapa06e-design/antes/13-diagnostico-topo.png) | ![depois](rede-internet-etapa06e-design/depois/13-diagnostico-topo.png) |
| Diagnóstico, verificações e resumo | ![antes](rede-internet-etapa06e-design/antes/14-diagnostico-conectividade.png) | ![depois](rede-internet-etapa06e-design/depois/14-diagnostico-conectividade.png) |
| Diagnóstico, final da página | ![antes](rede-internet-etapa06e-design/antes/17-diagnostico-final.png) | ![depois](rede-internet-etapa06e-design/depois/17-diagnostico-final.png) |
| Drivers, inventário | ![antes](rede-internet-etapa06e-design/antes/18-drivers-inventario.png) | ![depois](rede-internet-etapa06e-design/depois/18-drivers-inventario.png) |
| Drivers, detalhes | ![antes](rede-internet-etapa06e-design/antes/19-drivers-detalhes.png) | ![depois](rede-internet-etapa06e-design/depois/19-drivers-detalhes.png) |
| Drivers, sem correspondência | ![antes](rede-internet-etapa06e-design/antes/20-drivers-sem-correspondencia.png) | ![depois](rede-internet-etapa06e-design/depois/20-drivers-sem-correspondencia.png) |
| Scanner, 900×640, ES-ES | ![antes](rede-internet-etapa06e-design/antes/34-compacto-es-scanner.png) | ![depois](rede-internet-etapa06e-design/depois/34-compacto-es-scanner.png) |

## 6. Arquivos modificados

- `src/WinCoreManager/Views/NetworkPage.xaml`: as três abas de Rede e Internet.
- `src/WinCoreManager/Views/NetworkPage.xaml.cs`: devolução da roda do mouse à página.
- `src/WinCoreManager/Views/HardwarePage.xaml`: somente o bloco de Informações de Drivers.
- `src/WinCoreManager/Localization/Strings*.resx`: 20 chaves novas em PT-BR, EN-US e ES-ES; dois-pontos removidos de `DriverInfo.Problems` e `DriverInfo.Missing`.
- `tests/WinCoreManager.Tests/Network/Etapa06EDesignTests.cs`: ordem das seções, tabelas em página rolável, ordem das colunas de drivers, situações sem dois-pontos (7 casos).
- `tools/VisualHarness/Etapa06EDesignCapture.cs` e `Program.cs`: modo `--etapa06e-design`.
- `docs/rede-internet-etapa06e-design.md` e `docs/rede-internet-etapa06e-design/`.

## 7. Resultados dos testes

SDK `10.0.405`, conforme o `global.json`.

| Verificação | Resultado |
| --- | --- |
| `dotnet build WinCoreManager.sln -c Release --no-incremental -warnaserror` | 0 erros, 0 avisos |
| Testes direcionados (rede, drivers, hardware, localização, temas, acessibilidade, navegação) | **473 aprovados, 0 falhas** |
| Suíte integral, serial, pelo script com log à prova de queda | **4.069 resultados: 4.037 aprovados, 30 ignorados, 2 falhas ambientais** |
| `VisualHarness`: modos `--etapa06e-design`, `--etapa04-dns`, `--etapa05e-diagnostics` | Concluídos sem erro |
| Build de `NebulaFeaturesHarness` e `PortableReleaseVerifier` | 0 erros, 0 avisos |
| `git diff --check` | Sem problemas |

Sobre as 2 falhas e os ignorados:

- As duas falhas são os dois casos de `Rc27Stage10IntegrationTests.NativeFixtureFlowsFromInventoryThroughHistoryAndExplicitDiscard`, que dependem das transações do Registro (KTM), indisponíveis nesta máquina no momento da execução. **A mesma classe foi executada sobre uma cópia limpa de `37053a6` e falhou nos mesmos dois casos, na mesma linha.** Não foram causadas por esta etapa e não foram ocultadas.
- Dos 30 ignorados, 21 registram `KTM unavailable on HKCU now (RegOpenKeyTransactedW 6801)` e 9 são os condicionais já conhecidos (E/S real de disco, volumes distintos, elevação). Nenhum foi forçado. É a diferença para os 4.053/9 da Etapa 06D, somada aos 7 testes novos.
- A suíte rodou por uma cópia de `Run-VerifiedTests.ps1` com o caminho do `dotnet` apontado para o SDK 10.0.405; o script original não foi alterado. Log: `D:\Testes\WinCoreManager-TestRuns\runs\20261216-092504\verified.log`.

## 8. Responsividade e acessibilidade

- Temas claro, escuro e alto contraste: capturas `30`, `31` e `33`. Só foram usados recursos dinâmicos de tema existentes.
- PT-BR, EN-US e ES-ES: capturas `30`, `31` e `32`.
- Janela de 900×640 com sidebar recolhida e textos em espanhol (os mais longos): capturas `34-*`. As ações quebram de linha e o excedente rola.
- Sidebar expandida: capturas `01` a `33`.
- Escala de 150%: captura `40`.
- Os `AutomationProperties` existentes foram preservados; DoH e DoT ganharam `HelpText`, e a barra do traceroute ganhou nome acessível.
- Estados de dispositivos, verificações e drivers combinam ícone e texto.

## 9. Limitações

Não foram verificados nesta etapa e ficam para a homologação:

- Leitor de tela real (Narrador ou NVDA) e percurso completo por teclado feito à mão.
- Hover, abertura de tooltips e roda do mouse sobre as tabelas em uso interativo. O tratamento da roda está implementado e ligado às tabelas, mas as capturas não o exercitam.
- Mudança real de DPI entre monitores. A escala de 150% foi renderizada pelo harness.
- Razões de contraste não foram medidas numericamente; a conferência foi visual, sobre os tokens de tema já existentes.
- Rede física, Wi-Fi real e drivers reais (fora do escopo por restrição da etapa).

## 10. Estado final do Git

Um commit exclusivamente local em `feature/network-internet`, sobre `37053a6`. Sem push, tag, release ou alteração de versão. `main`, `v1.0.2`, site oficial, PR do WinGet e demais worktrees não foram tocados. A Etapa 07 não foi iniciada.
