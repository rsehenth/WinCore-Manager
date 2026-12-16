# Etapa 07A — Correções pós-homologação de Rede e Internet

A branch `feature/network-internet` partiu de `fdfe683`. A candidata local destina-se à nova homologação do proprietário. A publicação de 1.1.0 continua suspensa.

## Scanner de Rede

- O scanner exibia endereços vazios ao lado dos dispositivos e destacava a quantidade sem resposta. A visão inicial mostra dispositivos confirmados e vizinhos com evidência de cache. A quantidade de endereços testados aparece separadamente. Os filtros dão acesso à lista completa e aos endereços sem resposta.
- O Scanner repetia ARP via API legada após uma tentativa nativa sem resposta. A segunda chamada ficou restrita à indisponibilidade da API moderna e exige origem IPv4 explícita. Uma confirmação ICMP pode aproveitar o MAC já alcançável na tabela inicial. O endereço próprio usa o adaptador. Entradas antigas, permanentes ou pendentes ficam inconclusivas quando não há confirmação atual. [ResolveIpNetEntry2](https://learn.microsoft.com/en-us/windows/win32/api/netioapi/nf-netioapi-resolveipnetentry2).
- A comparação IPv4 aplicava a máscara de sub-rede a bytes interpretados em ordem invertida. O teste confirmou que o código descartava 192.168.1.10 como origem para alcançar 192.168.1.50 em uma rede /24. A comparação agora usa a ordem de bytes da rede. O catálogo também guardava um único índice de interface, preferindo o IPv4. Descoberta, cache e escopo link-local agora usam o índice da família. TCP usa uma origem do adaptador. O ICMP gerenciado é aceito quando a rota consultada usa a origem selecionada e continua sujeito à seleção de rota do Windows.
- A resolução de nomes usava `hosts` e duas sondagens IPv4 em série. O scanner acrescenta PTR no cache do Windows com `DNS_QUERY_NO_WIRE_QUERY` e mDNS IPv6 no adaptador. As sondagens IPv4 mDNS e NetBIOS compartilham a janela nominal de 250 ms. NetBIOS valida origem e transação aleatória. mDNS valida porta, IP e PTR. A atribuição do nome continua sendo uma observação local, sujeita a registros obsoletos e nomes anunciados pelos dispositivos. [Opções de consulta DNS do Windows](https://learn.microsoft.com/en-us/windows/win32/dns/dns-constants).
- O cancelamento impede novas sondagens e os trabalhadores continuam limitados. Uma chamada ARP/NDP nativa já iniciada pode ultrapassar a janela de cancelamento por ser síncrona. Isolamento de clientes Wi-Fi, firewall, cache indisponível e dispositivos que não divulgam nome ainda limitam a identificação. IPv6 usa vizinhos conhecidos, endereços do adaptador, gateways e alvos locais individuais aprovados pelo planejador.

## Base local de fabricantes

`CreateDefault()` retornava uma base vazia. O recurso incorporado traz 52.480 prefixos e ocupa 549.883 bytes. A busca aplica o prefixo mais longo, na ordem MA-S, MA-M e MA-L. MACs localmente administrados ou multicast ficam sem fabricante. O resultado é a organização titular do prefixo e a marca do equipamento pode ser diferente.

O cabeçalho GPL-2.0-or-later cobre o arquivo combinado do Wireshark. A documentação do pacote Debian registra a declaração do IEEE de ausência de reivindicação de copyright e de restrição à redistribuição das listagens públicas. Foram convertidos os três CSVs do IEEE do snapshot de 25/06/2026 no pacote `ieee-data`. O aviso preserva a atribuição, os hashes e as decisões de limpeza. A busca é local. Wireshark, Npcap e executáveis externos ficam fora da candidata. [Aviso IEEE OUI](../distribution/Licencas/NOTICE-IEEE-OUI.md).

## Benchmark DNS

- Em `fdfe683`, três das dez consultas de desempenho do modo Rápido exigiam NXDOMAIN para subdomínios aleatórios de `example.com`. A fixture reproduz 70% quando o resolvedor responde `NOERROR` sem registro nessas três rodadas. As respostas exatas na rede do proprietário ainda dependem de amostras da nova homologação.
- O desempenho agora usa consultas positivas aquecidas, nomes positivos variados e NS de `.com`. Cada rodada usa a mesma pergunta para todos os candidatos. O cache remoto permanece desconhecido. NXDOMAIN esperado é sucesso diagnóstico. Respostas negativas a consultas positivas ficam fora da latência de resolução bem-sucedida. A fixture passa a medir 100% e mantém o diagnóstico das negativas inconclusivo.
- A confiabilidade passou a usar o mesmo denominador da taxa exibida, incluindo suspeitas de filtragem. Permanecem o mínimo de 90%, a quantidade mínima de amostras e a cobertura das categorias. Uma taxa real de 70% fica inelegível. A classificação numérica é restrita ao grupo selecionado com política conhecida e pelo menos dois candidatos elegíveis.
- O resumo mede a resposta do DNS atual e apresenta pares oficiais para configurar manualmente em IPv4 e IPv6. O par exige os dois endereços elegíveis em UDP/53. Dentro da mesma política, a escolha compara a pior confiabilidade do par e a mediana do preferencial. A política sem filtro tem prioridade para uso geral. Um parceiro oficial sem medição é identificado como documentado e fica sem botão de copiar. [Cloudflare](https://developers.cloudflare.com/1.1.1.1/ip-addresses/), [Google](https://developers.google.com/speed/public-dns/docs/using), [Quad9](https://quad9.net/service/service-addresses-and-features/).
- O Rápido inclui Cloudflare padrão, Google Public DNS e Quad9 Secure. Os 39 pontos de catálogo com todos os protocolos habilitados somam-se ao DNS atual quando incluído. A interface distingue provedores planejados dos que tiveram medições. O limite é de 100 candidatos. A recomendação manual se restringe aos pares dessas três configurações verificadas.
- Grupos, protocolos, DNSSEC, P95, jitter, gráficos e resultados individuais ficam nos detalhes avançados. A tabela usa largura ponderada, altura limitada à janela, virtualização e rolagem própria. A seleção avançada prioriza grupos com par testado.

## Diagnóstico e traceroute

- O código lia `PingReply.RoundtripTime` com `TtlExpired`. O contrato do .NET restringe o campo a `Success`. Para respostas TTL de roteadores identificados, o aplicativo usa um relógio monotônico e exibe o símbolo de aproximação. Valores antigos de TTL, sem origem de medição confiável, ficam indisponíveis. O tempo é associado ao endereço e ao estado da linha. O teste confirma que um salto sem resposta pode anteceder a resposta do destino. [Contrato de PingReply](https://learn.microsoft.com/en-us/dotnet/api/system.net.networkinformation.pingreply).
- A primeira visão da conexão mostra tipo, estado, IPv4 principal, gateway, velocidade e configuração IPv6. DNS é agrupado por família com deduplicação visual. Prefixos, DHCP, dados Wi-Fi, erros e todas as sondagens ficam acessíveis nos expansores.

## Interface e validação

A revisão com `frontend-design`, `design-taste-frontend`, `impeccable` e `accessibility` orientou ordem de leitura, rótulos, ações primárias, nomes de automação e apresentação textual de estados. A interface usa os componentes WPF e tokens existentes, com textos em pt-BR, en-US e es. As capturas carregaram o XAML e a DLL da candidata, com dados simulados e verificação da área das tabelas e dos botões de cópia.

As regressões incluem uma rede de 254 endereços com poucos dispositivos, MAC administrado localmente, seleção de interface IPv6, o padrão repetido de 70%, pares oficiais nas duas famílias, salto TTL e uma conexão com vários IPv6 e DNS duplicados. As verificações de rede usaram fixtures e, onde pertinente, loopback. A rede do proprietário permanece para homologação.

### Evidências WPF

| Fluxo | Janela maximizada | Janela compacta |
| --- | --- | --- |
| Scanner e contagens | [Ver captura](rede-internet-etapa07a/maximizada-scanner.png) | [Visão inicial](rede-internet-etapa07a/compacta-scanner.png) · [tabela após rolar](rede-internet-etapa07a/compacta-scanner-tabela.png) |
| DNS e pares por família | [Ver captura](rede-internet-etapa07a/maximizada-dns.png) | [Ver captura](rede-internet-etapa07a/compacta-dns.png) |
| Tabela DNS avançada | [Ver captura](rede-internet-etapa07a/maximizada-dns-tabela.png) | [Ver captura](rede-internet-etapa07a/compacta-dns-tabela.png) |
| Informações da conexão | [Ver captura](rede-internet-etapa07a/maximizada-conexao.png) | [Ver captura](rede-internet-etapa07a/compacta-conexao.png) |
| Traceroute | [Ver captura](rede-internet-etapa07a/maximizada-traceroute.png) | [Ver captura](rede-internet-etapa07a/compacta-traceroute.png) |

Capturas do conteúdo WPF a 2560×1369 na janela maximizada e 884×601 na janela compacta solicitada a 900×640. O harness verificou seis dispositivos visíveis no filtro padrão, os quatro botões ligados à cópia e a área da tabela DNS com mais de 30 linhas. A revisão de acessibilidade desta etapa combinou inspeção de XAML, estados textuais e validação dos controles. A validação com leitor de tela ficou pendente.

### Candidata de homologação

Executável `D:\Testes\Builds\WinCoreManager\1.1.0-etapa07a.2\WinCoreManager.exe`. Build Release win-x64 dependente do .NET Desktop Runtime 10 instalado e dos demais arquivos na mesma pasta. A versão informativa contém a base `fdfe683`, pois a compilação usou a árvore de trabalho preparada para o commit local.

- SHA-256 do executável `B4CA3805CF210FF7CB3351A3C3E467B5E74A9E0B5AA13EEA532675A6761829E1`.
- SHA-256 da DLL do aplicativo `4769BD49700E4B7C4A59701A6A905C11C625C23CACCC65ACCC08055762F7F6B7`.

### Resultados de build e testes

- `WinCoreManager.sln` em Release e o VisualHarness compilaram com zero avisos e erros. O `dotnet publish` gerou a pasta candidata sem erros. O aviso IEEE presente na pasta corresponde ao arquivo da worktree.
- Passaram 215 testes direcionados, incluindo as verificações WPF de idioma, tema e acessibilidade, com a DLL publicada. A suíte integral usa essa DLL no processo principal dos testes e no auxiliar WinGet, com o mesmo SHA-256 em ambos. Os dois testes de paridade entre processos passaram na rechecagem.
- O verificador original selecionava o SDK 10.0.404 do perfil e a solução exige 10.0.405. A execução válida usou uma cópia do script com o SDK exigido, o log durável e TRX. Uma execução intermediária que misturou a DLL publicada com a DLL de desenvolvimento no auxiliar WinGet foi descartada após comprovar a diferença entre os hashes.
- Evidência externa `D:\Testes\WinCoreManager-TestRuns\runs-etapa07a\20261216-104836`. O diretório contém o log durável, o TRX direcionado, a rechecagem de paridade e os registros de build e captura.

| Verificação final | Resultado |
| --- | --- |
| Release da solução, executável candidato e VisualHarness | 0 erros e 0 avisos |
| Testes direcionados do módulo e da apresentação | 215 aprovados de 215 |
| Suíte integral na DLL candidata | 4.076 casos, 4.066 aprovados, 9 ignorados e 1 falha na execução integral |
| Rechecagem do único caso com falha | 1 aprovado de 1 com a mesma DLL candidata |

A falha integral ocorreu em `SelfUpdateGapRegressionTests.PruneFinalized_removes_abandoned_pre_pending_jobs_without_touching_pending_or_backup_evidence`, fora de Rede e Internet. O diretório sintético abandonado permaneceu na primeira tentativa. O teste passou isoladamente com a mesma DLL e o código desse fluxo permaneceu igual à base. A causa da intermitência segue indeterminada. O TRX original e `recheck-selfupdate.trx` registram os dois resultados. As nove exclusões correspondem aos testes condicionais de disco, quarentena entre volumes e cenários de execução seletiva e elevação.

O caso de inventário e descarte do Streamlabs que havia falhado numa rodada de validação anterior passou na rodada definitiva. A validação de rede permaneceu simulada, com loopback para transportes.


### Preservação local

`main` e o commit apontado por `v1.0.2` continuam em `eeb2c440b378e5947fbf837e784885cbe1bdfc2f`. A tag anotada continua em `ac4f4fd68faf040c409508c97a9f565fcf96d23b`. O trabalho e a candidata ficaram locais.

A build intermediária em `D:\Testes\Builds\WinCoreManager\1.1.0-etapa07a-fdfe683` foi arquivada como `D:\Testes\Builds\WinCoreManager\intermediaria-07a-substituida` após o bloqueio da remoção recursiva pelo ambiente. A área temporária de verificação em `D:\Testes\Temp\WinCoreManager\etapa07a-fdfe683` foi arquivada em `D:\Testes\Temp\WinCoreManager\etapa07a-fdfe683-arquivado`. Os logs finais continuam no caminho de evidências acima.
