# NETworkManager

Referência para os conceitos de diagnóstico de rede e traceroute do WinCore Manager. Origem: [BornToBeRoot/NETworkManager](https://github.com/BornToBeRoot/NETworkManager), commit `7ce8a82032ee9106399d9c899d0a8113f9b332f0`, distribuído sob GPL-3.0. O texto da GPL-3.0 acompanha o WinCore Manager como `WinCoreManager-LICENSE.txt` na distribuição.

A implementação do WinCore Manager é código próprio em C#, sem incorporar a interface, os recursos ou os binários do NETworkManager. Foram adaptados conceitos e regras de decisão:

| Referência no NETworkManager | Destino no WinCore Manager | Adaptação |
| --- | --- | --- |
| `TracerouteHop.cs` (`GetAddress`, `IsDestinationReached`, `GetUnreachableStatus`) | `TracerouteEngine.cs` | Escolha do endereço do salto por prioridade de resposta, encerramento por destino alcançado ou inalcançável e tratamento de salto sem resposta como inconclusivo, sem geolocalização ou resolução reversa. |
| `LatencyStatistics.cs`, `LatencyAccumulator.cs` | `DiagnosticInfrastructure.cs`, `StabilityMonitorEngine.cs` | Estatísticas de amostras de latência com valores ausentes não convertidos em zero, perda e jitter; limites de amostragem próprios. |
| Conceitos de monitoramento ICMP e diagnóstico de conectividade | `ConnectivityDiagnosticEngine.cs`, `StabilityMonitorEngine.cs` | Sondagens independentes, evidência múltipla e limites de duração/frequência próprios, sem monitoramento permanente. |

Os arquivos adaptados identificam a origem nos cabeçalhos. A interface visual segue integralmente a identidade do WinCore Manager.
