# Etapa 05 do Stable · Preferência permanente de modo administrador

A preferência **Sempre iniciar como administrador** está em Configurações, junto às opções de inicialização.
O botão **Reiniciar como administrador** do Painel apresenta uma confirmação com a opção permanente
inicialmente desmarcada e indica onde desativá-la. A versão permanece `1.0.0-rc.27`.

## Comportamento

- Confirmar com a opção desmarcada pede elevação pontual. Marcar e confirmar grava a preferência antes do UAC.
  Cancelar o modal descarta a escolha. Recusar o UAC preserva a preferência já consentida e abre o aplicativo
  em modo padrão. Uma falha de gravação mantém o valor anterior e é indicada na interface.
- O `settings.json` guarda as contas habilitadas em `AdministratorStartupAccounts`, com identificadores
  derivados do SID do token. Contas diferentes podem compartilhar um portátil com escolhas independentes.
  Arquivos antigos e valores inválidos deixam a opção desativada. O modo local e o portátil usam a gravação
  atômica existente.
- A solicitação automática pertence à nova instância primária, em abertura manual sem argumentos e com
  token padrão. O logon e os protocolos com argumentos de atualização, recuperação, verificação e processos
  auxiliares mantêm seus fluxos. Uma instância já elevada segue para a interface.
- Uma abertura duplicada usa a ativação existente. Isso restaura a janela em segundo plano e permite que
  a instância corrente continue suas operações.
- O processo padrão mantém os bloqueios enquanto o UAC é exibido. O aplicativo usa `runas` e reaproveita
  as verificações de executável, PID, sessão, canal e SID. O handoff automático aceita apenas PID e token,
  com o Painel como destino. A instância padrão encerra após a confirmação do processo elevado. Recusa,
  falha anterior à transferência e resposta inválida seguem para a abertura padrão, sem repetir a solicitação.
- Credenciais de outra conta e o perfil separado do Administrator Protection levam à abertura padrão quando
  o SID muda. O aplicativo mantém o manifesto existente e guarda apenas a preferência.
  [ShellExecute e UAC](https://learn.microsoft.com/en-us/windows/desktop/shell/launch),
  [Administrator Protection](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/administrator-protection/)

## Verificação

- **Testes focados.** 25 aprovados em Release. Cobrem configuração local e portátil, arquivos antigos, valores
  inválidos, escolha por conta, rótulos PT-BR e EN-US, consentimento, argumentos, cancelamento, falha de
  lançamento, processo sem confirmação e prova de SID diferente. Os fixtures usam processos e pipes reais
  para o protocolo e simulam a resposta do UAC.
- **Regressão direcionada.** 688 casos verificados, zero falhas pendentes e zero ignorados. A primeira execução
  aprovou 684. Quatro verificações de fontes dependiam de localizar a solução acima do binário de testes.
  A mesma DLL, com hash conferido, passou nos quatro casos após ser copiada para uma pasta ignorada dentro da
  worktree. Cobertura de configurações, inicialização, WPF, localização, bandeja, instância única, privilégios
  e atualização portátil. A suíte consolidada fica para a Etapa 07.
- **Builds.** `WinCoreManager`, `WinCoreManager.Update`, `WinCore.SensorHost`, `WinCore.SensorClient` e o projeto
  de testes em Release, com `-warnaserror --no-incremental`. Os cinco builds passaram com zero avisos e erros.
- **Smoke do portátil.** UI Automation abriu o ZIP extraído em PT-BR e EN-US e navegou até Configurações.
  O roteiro marcou a opção no modal, cancelou e verificou que a escolha não foi gravada. Em Configurações,
  habilitou a opção, reabriu pelo argumento de logon em modo padrão, conferiu a persistência e desabilitou
  a opção.

### Verificação complementar da Etapa 04

- O menu expandiu, recolheu e gravou os dois estados sem perder a página atual. O estado recolhido
  reapareceu em novas sessões após a saída oficial.
- A janela publicada foi redimensionada para **420 DIP** de altura e a automação confirmou os limites
  horizontais das linhas de navegação. Os testes WPF da Etapa 04 conferiram as placas dos ícones, o viewport
  e o alinhamento, inclusive com rolagem.
- **Executar em segundo plano** ocultou a janela e preservou o processo. Uma abertura de logon duplicada
  saiu com código zero sem restaurar a janela. A abertura manual duplicada, com a preferência ligada,
  saiu com código zero e restaurou o mesmo PID. A cópia continuou com um único processo principal.
- **Fechar completamente** / **Exit completely** encerrou as três sessões com código zero e zero processos
  residuais da cópia. Em cada saída, `PRAGMA integrity_check` retornou `ok` para o histórico SQLite,
  com `user_version=1`.

## Candidato portátil e procedência

- Branch `feature/stable-1.0.0`. Baseline aprovada `c8b3e0e6f0f786db01dd441947172605a2464fbc`.
- Commit dos binários `b5a08ea8ed3fc06833448d0163f1fe1475e49b1a`. A árvore estava limpa no empacotamento.
- ZIP `WinCoreManager-1.0.0-rc.27-etapa05-lab-portable.zip`, autocontido `win-x64` de laboratório, sem
  assinatura. Tamanho de 87.351.834 bytes, 316 entradas, 311 registros de manifesto com zero divergências,
  pasta `Data/` e zero `.pdb`. A validação analisou 273 binários quanto às chamadas proibidas de renomeação
  de chaves do Registro.
- SHA-256 `496a01c8bc84cb739920ff321c87e5332b8e9a84d88186aaa8eb69e9225220e0`.
- Portátil extraído em `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0\staging\stable-etapa05\portable`.
  ZIP e `SHA256SUMS.txt` estão em `staging\stable-etapa05` e no subdiretório `etapa05-candidato` das evidências.
- `package-lab.ps1` reutiliza o empacotador em uma cópia temporária e suprime a execução de
  `WinCore.SensorSetup.exe`. O binário está presente no pacote e teve o hash conferido.

## Graphify e evidências

`uv tool run --from graphifyy graphify update .` atualizou o grafo de código com 21.523 nós, 70.203 arestas
e 580 comunidades. A consulta apontou para a decisão de inicialização, o handoff, a confirmação e a
persistência. O extrator registrou análise parcial em `MemoryBenchmark.cs`, arquivo fora desta alteração.

Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa05`.

- `etapa05-preferencia.trx`, `etapa05-regressao.trx`, `etapa05-regressao-layout.trx`, filtro e logs de testes.
- Cinco logs `build-*.log`, `package-lab.ps1`, `portable-validation.log`, ZIP e arquivo de checksum.
- `smoke-portable.ps1`, `smoke-portable.log`, `graphify-etapa05.log` e `delivery.txt`.

## Limites da validação

Os fixtures cobrem aprovação e recusa no protocolo, falha de lançamento e a divergência de SID esperada
com credenciais de outra conta ou com o perfil do Administrator Protection. O smoke do executável usou
o modo padrão e exercitou a bandeja, a ativação e a saída. A geometria foi verificada na escala da sessão
de laboratório e em unidades independentes de dispositivo. A homologação manual fica para a etapa prevista
no roadmap.

Próxima atividade após autorização do proprietário · Etapa 06 — Instalador próprio EXE e distribuição portátil ZIP.
