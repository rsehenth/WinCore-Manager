# Cloudflare Speedtest

Referência metodológica para o motor de teste de velocidade Cloudflare. Origem: [cloudflare/speedtest](https://github.com/cloudflare/speedtest), commit `564a2c113a0e2c014dc6377c13375524c252c3ee`, Copyright (c) 2023 Cloudflare, licenciado sob MIT (texto em `CloudflareSpeedtest-LICENSE.txt`).

O WinCore Manager implementa o motor em C# próprio, sem incorporar JavaScript, Node.js, WebView ou binários do projeto de referência. Foram adaptados princípios metodológicos:

| Referência no ecosistema Cloudflare Speedtest | Destino no WinCore Manager | Adaptação |
| --- | --- | --- |
| `defaultConfig.ts`, `BandwidthEngine.ts`, `MeasurementCalculations.ts` | `SpeedTestSupport.cs`, `CloudflareSpeedTestEngine.cs` | Requisições progressivas a `https://speed.cloudflare.com/__down` e `/__up`, latência sem carga e sob carga concorrente, percentil de banda, jitter pela diferença média entre amostras e descarte de amostras curtas. |
| Agregação de resultados | `SpeedTestModels.cs`, `SpeedTestSupport.cs` | Percentil 90 de banda, mediana de latência e bufferbloat calculado apenas com métricas efetivamente medidas; valores indisponíveis permanecem nulos. |

Diferenças relevantes em relação ao teste oficial: o WinCore usa `HttpClient` com validação TLS padrão, sem WebRTC/TURN e sem envio de resultados ao endpoint `__results`; por isso a perda de pacotes via TURN não é medida e aparece como não disponível. Há um limite conservador de dados de payload por teste, exibido ao usuário; ao atingi-lo, o resultado é marcado como limitado. O endpoint público `speed.cloudflare.com` pertence à Cloudflare e está sujeito aos termos e políticas da Cloudflare, inclusive quanto ao processamento de dados da conexão. O WinCore não envia telemetria própria e só inicia o teste por ação explícita do usuário.
