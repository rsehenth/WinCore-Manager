# Cloudflare Speedtest

Referência histórica do desenvolvimento do motor de teste de velocidade Cloudflare (Etapas 05E–06C). O motor nativo foi removido da distribuição na Etapa 06D e não está presente no produto; a integração foi adiada até que existam autorização dos provedores e metodologia de medição suficientemente representativa. O histórico do Git preserva a implementação nos commits `6c44306` e `b2a809e`.

Origem: [cloudflare/speedtest](https://github.com/cloudflare/speedtest), commit `564a2c113a0e2c014dc6377c13375524c252c3ee`, Copyright (c) 2023 Cloudflare, licenciado sob MIT (texto em `CloudflareSpeedtest-LICENSE.txt`).

O WinCore Manager implementou o motor em C# próprio, sem incorporar JavaScript, Node.js, WebView ou binários do projeto de referência. Foram adaptados princípios metodológicos:

| Referência no ecosistema Cloudflare Speedtest | Destino no desenvolvimento anterior (removido) | Adaptação |
| --- | --- | --- |
| `defaultConfig.ts`, `BandwidthEngine.ts`, `MeasurementCalculations.ts` | `SpeedTestSupport.cs`, `CloudflareSpeedTestEngine.cs` | Requisições progressivas a `https://speed.cloudflare.com/__down` e `/__up`, latência sem carga e sob carga concorrente, percentil de banda, jitter pela diferença média entre amostras e descarte de amostras curtas. |
| Agregação de resultados | `SpeedTestModels.cs`, `SpeedTestSupport.cs` | Percentil 90 de banda, mediana de latência e bufferbloat calculado apenas com métricas efetivamente medidas; valores indisponíveis permanecem nulos. |

Diferenças relevantes em relação ao teste oficial no desenvolvimento anterior: o WinCore usava `HttpClient` com validação TLS padrão, sem WebRTC/TURN e sem envio de resultados ao endpoint `__results`; por isso a perda de pacotes via TURN não era medida e aparecia como não disponível. Havia um limite conservador de dados de payload por teste, exibido ao usuário; ao atingi-lo, o resultado era marcado como limitado. O endpoint público `speed.cloudflare.com` pertence à Cloudflare e está sujeito aos termos e políticas da Cloudflare, inclusive quanto ao processamento de dados da conexão. No produto distribuído após a Etapa 06D não há motor nativo nem contato automático; a seção de teste de velocidade oferece apenas um link externo para `https://speed.cloudflare.com/`, aberto no navegador padrão por ação explícita do usuário.
