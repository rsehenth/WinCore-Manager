# WirePeep

[WirePeep](https://github.com/menees/WirePeep), commit `61ae14391151ca9f209223e62c98fae3df5482b8`, informed gateway identification, temporary connectivity monitoring and interruption grouping. Copyright (c) 2020 Bill Menees. MIT. See `WirePeep-LICENSE.txt`.

WinCore Manager monitoring is started manually and lasts 30 seconds, 60 seconds or 5 minutes. It does not incorporate the WirePeep interface, binaries or resident services.

| WirePeep concept | WinCore Manager destination | Adaptation |
| --- | --- | --- |
| `PeerGroupState.cs`, `LocationState.cs` | `StabilityMonitorEngine.cs` | Probe multiple destinations per cycle, classify an interruption only after all fail for consecutive cycles, and keep partial samples on cancellation. |
| Gateway and peer identification | `StabilityMonitorEngine.cs`, `DiagnosticSummaryBuilder.cs` | Derive targets from the selected adapter (external reference and gateway), with at most three destinations and no background execution. |

The adapted files identify their origin in their headers.
