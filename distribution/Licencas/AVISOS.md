# Licenças de terceiros

| Componente | Versão | Licença e atribuição |
| --- | --- | --- |
| Runtime .NET e Windows Desktop/WPF | 10.0.16 | MIT. Microsoft, .NET Foundation e colaboradores. Textos e avisos em `NET-*` e `WPF-*`. |
| CommunityToolkit.Mvvm | 8.4.0 | MIT. .NET Foundation e colaboradores. Texto e avisos em `CommunityToolkit-MVVM-*`. |
| Microsoft.Data.Sqlite e Microsoft.Data.Sqlite.Core | 10.0.15 | MIT. Copyright Microsoft Corporation. Texto MIT em `NET-LICENSE.txt`. |
| Microsoft.Extensions.DependencyInjection e Abstractions | 10.0.0 | MIT. Copyright Microsoft Corporation. Texto MIT em `NET-LICENSE.txt` e avisos em `Microsoft-Extensions-DI-*`. |
| System.Management | 10.0.14 | MIT. Copyright Microsoft Corporation. Texto MIT em `NET-LICENSE.txt` e aviso em `System-Management-*`. |
| SQLitePCLRaw (bundle, config, core e provider) | 3.0.5 | Apache-2.0. Copyright 2014–2026 SourceGear, LLC, conforme os metadados dos pacotes. Texto em `SQLitePCLRaw-LICENSE.txt`. |
| SQLite (`e_sqlite3.dll`) | 3.53.4 | Domínio público. Texto do pacote em `SQLite-NuGet-LICENSE.txt`. |
| Microsoft.Web.WebView2 (SDK; o WebView2 Runtime faz parte do Windows e não é redistribuído) | 1.0.4370.26 | Licença do pacote no estilo BSD-3-Clause. Copyright Microsoft Corporation. Textos em `Microsoft-Web-WebView2-LICENSE.txt` e `Microsoft-Web-WebView2-NOTICE.txt`. |
| YamlDotNet | 18.1.0 | MIT. Copyright Antoine Aubry e colaboradores. Texto em `YamlDotNet.LICENSE.txt`. |
| Portes de inventário de drivers somente leitura, Central de Apps, ícones e módulo Benchmark (tag `v3.0.0`) do StellarHub | `b06b84b5a55f82d1e78fdf18640dd835d957fe30` | GPLv3. Esteban Arosemena e colaboradores. Texto em `StellarHub.LICENSE.txt`, adaptações em `NOTICE-StellarHub.md`. O produto combinado usa GPLv3. |
| Código adaptado do BCUninstaller | 6.3.0 de referência | Apache-2.0. Marcin Szeniak (Klocman). Licença e aviso de adaptações junto ao executável. |
| Regras e enumeração da Limpeza adaptadas do BitBroom | v1.2.6, `7117bc6cb4b031289dc5b0f01bf312b4c201ce7f` | MIT. Copyright (c) 2026 BitBroom Contributors. Texto em `BitBroom.LICENSE.txt`. |
| Diagnóstico de catálogos WinGet adaptado do UniGetUI | `ff61c877c4f8d6052b3910722b430cc10025efe4` | MIT. Copyright (c) 2025 Martí Climent. Texto em `UniGetUI.LICENSE.txt`. |
| Leitura SMART adaptada do DiskScope | `fc4ac0e15813071625d633969d12a438dc48592c` | MIT. Copyright (c) 2026 Syntaxo. Texto em `DiskScope.LICENSE.txt`. |
| Adaptações do DNS Hop (transporte, diagnóstico e recomendação DNS) | `v2.4.10`, `edc2ccd6bdf942e2fbddb64b6a1506b219db1e17` | GPLv3. center2055 e colaboradores. Adaptações em `NOTICE-DNSHop.md`; texto GPLv3 em `WinCoreManager-LICENSE.txt`. |
| DnsClient.NET e atribuição Heijden.Dns | 1.8.0 | Apache-2.0 (DnsClient.NET, Copyright 2024 Michael Conrad) e MIT (Heijden.Dns). Textos em `DnsClient.NET-LICENSE.txt` e `DnsClient.NET-THIRD-PARTY-NOTICES.txt`. |
| NETworkManager (conceitos de traceroute, latência e diagnóstico) | `7ce8a82032ee9106399d9c899d0a8113f9b332f0` | GPL-3.0. Código próprio adaptado; aviso em `NOTICE-NETworkManager.md`. |
| WirePeep (conceitos de monitoramento e agrupamento de interrupções) | `61ae14391151ca9f209223e62c98fae3df5482b8` | MIT, Copyright (c) 2020 Bill Menees. Texto em `WirePeep-LICENSE.txt`; adaptações em `NOTICE-WirePeep.md`. |
| Cloudflare Speedtest (referência histórica da metodologia do teste de velocidade; motor nativo removido da distribuição na Etapa 06D) | `564a2c113a0e2c014dc6377c13375524c252c3ee` | MIT, Copyright (c) 2023 Cloudflare. Texto em `CloudflareSpeedtest-LICENSE.txt`; adaptações históricas em `NOTICE-CloudflareSpeedtest.md`. |
| LibreSpeed (referência histórica do protocolo e da metodologia do teste de velocidade; motor nativo removido da distribuição na Etapa 06D) | `8ff85efeb8e290101ac9e6959ad09ba03e15b8fe` / `172e15bf45c3fd00b20825c1f084c44701fd7aa0` | LGPL-3.0 (compatível com GPL-3.0). Texto em `LibreSpeed-LICENSE.txt`; adaptações históricas em `NOTICE-LibreSpeed.md`. |

A integração nativa de teste de velocidade Cloudflare/LibreSpeed foi adiada até que existam autorização dos provedores e metodologia de medição suficientemente representativa; os avisos e textos de licença permanecem como referência histórica. No Diagnóstico de Rede, o painel de teste integrado não é exibido e o acionamento compartilhado permanece desabilitado enquanto a autorização estiver pendente; a situação é registrada em Benchmark → Rede. Os links externos abrem no navegador padrão por ação do usuário.

Integração opcional com NVML por meio do driver NVIDIA instalado no Windows. O pacote portátil distribui somente o código de chamadas à API. Os binários e termos do driver pertencem à instalação NVIDIA. [Documentação NVML](https://docs.nvidia.com/deploy/nvml-api/latest/index.html)


Arte local da Central de Apps: o logo do WinDirStat pertence à WinDirStat Team e é usado sob [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/), redimensionado para ícone do aplicativo. Os demais nomes, ícones e logos pertencem aos respectivos titulares; logos sem autorização de redistribuição documentada usam o ícone genérico da categoria.

[Bulk Crap Uninstaller](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller) fornece código adaptado de descoberta, desinstalação e resíduos. [BitBroom](https://github.com/pwnapplehat/BitBroom) fornece regras e técnicas adaptadas para analisar e proteger arquivos na Limpeza. [UniGetUI](https://github.com/Devolutions/UniGetUI) fornece a classificação de erros de catálogos WinGet adaptada e serviu de referência para apresentar fila e resultados. [DiskScope](https://github.com/UnstableNT/diskscope) fornece trechos adaptados para leitura SMART somente leitura de unidades ATA e NVMe. As ações de cópia de diagnóstico e log são código do WinCore Manager. As licenças acima se aplicam aos respectivos componentes.
