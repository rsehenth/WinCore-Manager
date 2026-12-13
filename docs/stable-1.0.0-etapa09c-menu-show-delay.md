# WinCore Manager 1.0.0 Stable · Etapa 09C · Acelerar abertura de menus

Última implementação autorizada antes da revisão técnica final direcionada da Etapa 09D e da homologação manual da Etapa 10.

- Branch `feature/stable-1.0.0`, worktree `D:\Testes\Worktrees\WinCoreManager\stable-1.0.0`.
- Base aprovada `ac8a5eb`.
- Implementação em `413cebd`. Correção do erro de inicialização em `64befbb`. Cobertura WPF em `ec736c9`, que é o commit dos binários.
- Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09c`.

## Escopo

Foi adicionado somente o ajuste **Acelerar abertura de menus**:

- Registro `HKEY_CURRENT_USER\Control Panel\Desktop`, valor `MenuShowDelay`.
- Tipo convencional `REG_SZ`, padrão de 400 ms.
- Valor otimizado de 50 ms.
- API oficial `SystemParametersInfoW` com `SPI_GETMENUSHOWDELAY` (`0x0069`) e `SPI_SETMENUSHOWDELAY` (`0x006A`), usando `SPIF_UPDATEINIFILE | SPIF_SENDCHANGE` para persistir e notificar o Windows.
- Escopo exclusivo do usuário interativo, sem elevação e sem tocar no perfil de outra conta.
- Nenhum outro Tweak, otimização, instalador, atualizador ou correção de segurança foi alterado.

## Interface

O cartão segue o padrão visual dos cartões existentes em Tweaks e fica na área direta da página, ao lado de Desempenho e Opções de Pasta. É um ajuste reversível de escopo de usuário, com aplicação e restauração próprias; por isso não entra na lista de atalhos para telas nativas da seção avançada "Ajustes do Windows".

O cartão mostra:

- nome e descrição localizados;
- valor atual em milissegundos quando válido;
- estado atual em texto e selo: convencional, otimizado, personalizado, ausente, inválido ou indisponível;
- conteúdo bruto do Registro, quando existir;
- condição do backup original ou aviso de que não há backup válido;
- restrição, quando houver;
- botões Aplicar e Reverter, com habilitação condicionada ao estado e ao backup.

## Persistência e reversão

Antes da primeira alteração, o serviço lê a condição exata e grava um backup por conta em `%LOCALAPPDATA%\WinCoreManager\Tweaks\menu-show-delay-<SID>.json`, no mesmo diretório e com o mesmo mecanismo seguro do journal dos Tweaks (`StartupJournalFile`, pinos de diretório e trava exclusiva). O backup contém:

- identidade do usuário (SID);
- existência ou ausência do valor;
- tipo original (`REG_SZ`, `REG_DWORD` ou outro);
- conteúdo original literal;
- valor efetivo devolvido por `SPI_GETMENUSHOWDELAY` no momento da captura;
- data da captura e versão do registro.

Regras implementadas:

1. Aplicações consecutivas não substituem o backup original. Alterações externas entre aplicações também não o substituem.
2. Um backup de outro SID não é apresentado como reversível nem usado para restauração.
3. Sem backup válido, Reverter fica desabilitado e o serviço devolve uma mensagem explícita; ele não presume 400 ms.
4. A reversão chama primeiro `SPI_SETMENUSHOWDELAY` com o valor efetivo original e só depois grava o conteúdo e o tipo exatos no Registro. Assim, um valor originalmente ausente continua ausente, e um `REG_DWORD` personalizado volta como `REG_DWORD`.
5. Aplicar e Reverter releem o estado depois da escrita e só declaram sucesso quando o valor efetivo e a condição do Registro conferem.
6. Falha da API, falha ao gravar o backup, falha de restauração e falha de verificação são reportadas separadamente. O backup é preservado para nova tentativa, exceto quando o estado original já está exatamente restaurado.
7. O valor é confirmado como convencional (400), otimizado (50), personalizado, ausente ou inválido. Um conteúdo não numérico é tratado como inválido e não é apagado.

### Erro encontrado no primeiro smoke

O primeiro candidato abriu com `InvalidOperationException (0x80131509)`: o contêiner de injeção de dependência não aceita o construtor interno de `MenuShowDelayService`. A correção registra o serviço por fábrica em `App.xaml.cs`. Um teste de regressão lê essa composição, e um teste WPF monta o cartão com 400 ms, confere o estado localizado e a visibilidade. O smoke seguinte abriu normalmente.

## Testes

`StableEtapa09cTests` cobre 22 casos:

- 400 ms convencional, 50 ms otimizado, valor personalizado, valor ausente e valor inválido;
- aplicação de 50 ms com backup exato;
- aplicações consecutivas e alteração externa sem sobrescrever o backup;
- reversão exata de `REG_SZ` 400, de `REG_DWORD` 350 e de valor inválido;
- restauração de valor ausente;
- reabertura do serviço e do backup em arquivo;
- separação entre contas;
- falha da API, falha de persistência e falha de verificação;
- confirmação recusada sem leitura, escrita ou backup;
- apresentação do cartão por estado e idioma nos três idiomas;
- composição do serviço na injeção de dependência e montagem WPF do cartão.

Nenhum teste automatizado altera o `MenuShowDelay` real desta conta. O serviço usa uma plataforma falsa e o backup em arquivo usa um diretório temporário descartável.

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Regressão direcionada | 151 aprovados, zero falhas, zero ignorados. Inclui 22 casos novos, Tweaks, responsividade, otimizações, localização, sessão e configurações | `regressao-direcionada.trx` |
| Quatro builds Release com `-warnaserror --no-incremental` | Solução, VisualHarness, verificador e Nebula: 4/4 com zero avisos e zero erros | `build-solution.log`, `build-visual.log`, `build-verifier.log`, `build-nebula.log` |
| Nebula | 54 de 54 aprovados | `nebula.trx` |
| Smoke do ZIP em PT-BR, EN-US e ES | 3 de 3 com navegação, troca e persistência de idioma, saída com código 0, nenhum processo residual e SQLite `ok` com `user_version=1` | `smoke.log` e `smoke\` |
| Empacotamento | ZIP, EXE, fontes e distribuição gerados do mesmo commit, com hashes conferidos | `candidatos\SHA256SUMS.txt` |
| Graphify | 22.109 nós, 71.313 arestas e 614 comunidades | `graphify.log` |

## Candidatos

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09c\candidatos`, gerado do commit `ec736c918a1f7962e122a9bf4d4b2b29d8151073`. Os artefatos não têm assinatura de produção.

| Arquivo | Bytes | SHA-256 |
| --- | --- | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | 58.760.470 | `66d2c78ef897caee9aa472bd007a5de35a7aebb2a1548a9f10120a4a7862e0c6` |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | 88.212.951 | `f8a2c7e21cb93a0b0972d4a09e0862bf1ee8dd6611d7f226b90cdae528dc1c97` |
| `WinCoreManager-1.0.0-source.zip` | 12.401.673 | `24fd261b574d12625b1e92df8575f6121a39bd96425e79ab42f15e7eca815970` |
| `WinCoreManager-1.0.0-win-x64-distribution.txt` | 396 | `bf450356ae88c7d6b455428a49fcb874fe1b3f4a6a36cd287d18da1ff77b186e` |

`SHA256SUMS.txt` tem SHA-256 `0fb69822d75bb2e7ec1a8810217f9a09557afdeea24bc642fd575b27ee3d13aa`.

## Limites e riscos residuais

- A escrita real em `HKCU\Control Panel\Desktop` e a chamada real de `SPI_SETMENUSHOWDELAY` não foram exercitadas nesta estação, para não alterar a configuração pessoal do proprietário. A lógica foi validada com plataforma falsa; a API real segue coberta por revisão de código e deve ser exercitada na homologação manual.
- A restauração de um valor originalmente ausente depende da ordem implementada: API primeiro, exclusão do valor depois. O efeito em memória até o próximo logon não foi medido neste host.
- O smoke dos três idiomas não navega até Tweaks; a montagem do cartão é coberta pelo teste WPF, sem screenshot e sem homologação visual.
- As condições obrigatórias de validação das etapas anteriores continuam pendentes: ciclo instalado em Windows descartável, UAC real, Administrator Protection, testes com KTM, duração do CI e ciclo físico do AudioRouter.
- Não houve homologação manual, screenshot, push, PR, merge, tag, assinatura ou publicação.

Próxima atividade: Etapa 09D, revisão técnica final direcionada às últimas alterações, seguida da Etapa 10, homologação manual pelo proprietário.
