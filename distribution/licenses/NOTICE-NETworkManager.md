# NETworkManager

[NETworkManager](https://github.com/BornToBeRoot/NETworkManager), commit `7ce8a82032ee9106399d9c899d0a8113f9b332f0`, informed the network diagnostics and traceroute in WinCore Manager. NETworkManager is distributed under GPL-3.0. The WinCore Manager distribution includes the GPL-3.0 text as `WinCoreManager-LICENSE.txt`.

WinCore Manager implements the adapted concepts and decision rules in C# without incorporating NETworkManager's interface, resources or binaries.

| NETworkManager reference | WinCore Manager destination | Adaptation |
| --- | --- | --- |
| `TracerouteHop.cs` (`GetAddress`, `IsDestinationReached`, `GetUnreachableStatus`) | `TracerouteEngine.cs` | Hop address selection by response priority, stopping when the destination is reached or unreachable, and treating missing replies as inconclusive. Geolocation and reverse lookups are omitted. |
| `LatencyStatistics.cs`, `LatencyAccumulator.cs` | `DiagnosticInfrastructure.cs`, `StabilityMonitorEngine.cs` | Latency statistics that keep missing samples distinct from zero, loss and jitter metrics, and WinCore Manager sampling limits. |
| ICMP monitoring and connectivity diagnostics | `ConnectivityDiagnosticEngine.cs`, `StabilityMonitorEngine.cs` | Independent probes, multiple observations, and WinCore Manager duration and frequency limits. Monitoring is temporary. |

The adapted files identify their origin in their headers. The UI uses the WinCore Manager design.
