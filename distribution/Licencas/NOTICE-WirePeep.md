# WirePeep

Referência para os conceitos de identificação de gateway, monitoramento temporário de conectividade e agrupamento de interrupções. Origem: [menees/WirePeep](https://github.com/menees/WirePeep), commit `61ae14391151ca9f209223e62c98fae3df5482b8`, Copyright (c) 2020 Bill Menees, licenciado sob MIT (texto em `WirePeep-LICENSE.txt`).

O WinCore Manager não incorpora interface, binários ou serviços residentes do WirePeep. O monitoramento é temporário, iniciado manualmente e limitado a 30 segundos, 60 segundos ou 5 minutos. Foram adaptados conceitos de:

| Conceito no WirePeep | Destino no WinCore Manager | Adaptação |
| --- | --- | --- |
| `PeerGroupState.cs`, `LocationState.cs` | `StabilityMonitorEngine.cs` | Verificação de múltiplos destinos por ciclo, classificação de interrupção apenas quando todos falham por ciclos consecutivos e manutenção de amostras parciais ao cancelar. |
| Identificação de gateway e peers | `StabilityMonitorEngine.cs`, `DiagnosticSummaryBuilder.cs` | Alvos derivados do adaptador selecionado (âncora externa e gateway), com limite de três destinos e sem execução em segundo plano. |

Os arquivos adaptados identificam a origem nos cabeçalhos.
