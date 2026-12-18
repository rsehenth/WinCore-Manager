# Cloudflare Speedtest

This notice records the historical Cloudflare speed-test engine developed in Stages 05E–06C. Stage 06D removed that engine from the distribution. Integration was postponed pending provider authorization and a sufficiently representative measurement methodology. Git history retains the implementation in commits `6c44306` and `b2a809e`.

Source: [cloudflare/speedtest](https://github.com/cloudflare/speedtest), commit `564a2c113a0e2c014dc6377c13375524c252c3ee`, Copyright (c) 2023 Cloudflare, MIT. See `CloudflareSpeedtest-LICENSE.txt`.

WinCore Manager implemented the engine in C#. It adapted measurement principles and did not incorporate upstream JavaScript, Node.js, WebView or binaries.

| Cloudflare Speedtest reference | Former WinCore Manager implementation | Adaptation |
| --- | --- | --- |
| `defaultConfig.ts`, `BandwidthEngine.ts`, `MeasurementCalculations.ts` | `SpeedTestSupport.cs`, `CloudflareSpeedTestEngine.cs` | Progressive requests to `https://speed.cloudflare.com/__down` and `/__up`, unloaded and concurrent loaded latency, bandwidth percentile, jitter based on the mean difference between samples, and rejection of short samples. |
| Result aggregation | `SpeedTestModels.cs`, `SpeedTestSupport.cs` | 90th-percentile bandwidth, median latency and bufferbloat calculated only from measured metrics. Unavailable values stayed null. |

The former engine used `HttpClient` with standard TLS validation. It omitted WebRTC/TURN and did not submit results to `__results`. TURN packet loss was reported as unavailable. The engine displayed a conservative payload cap and flagged results when it reached the cap. Cloudflare operates `speed.cloudflare.com` subject to its terms and policies, including processing of connection data. After Stage 06D, the Network Diagnostics speed-test section opens `https://speed.cloudflare.com/` in the default browser on request. Separately, the StellarHub-derived Benchmark module retains its user-initiated network test using Cloudflare's endpoint. See `NOTICE-StellarHub.md`.
