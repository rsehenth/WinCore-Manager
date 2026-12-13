# WinCore Manager 1.0.0 Stable · Etapa 06

## Distribuições

A release Stable usa `WinCoreManager-1.0.0-win-x64-setup.exe` e
`WinCoreManager-1.0.0-win-x64-portable.zip`. O empacotador publica a carga principal uma vez
e usa os mesmos executáveis e dependências nas duas distribuições. Os candidatos desta etapa
levam a versão declarada `1.0.0-rc.27`.

O instalador x64 usa Inno Setup 7.1.1, versão estável publicada em 28 de outubro de 2026.
O provisionamento confere o SHA-256 do pacote oficial. A compilação confere os hashes do
compilador, da biblioteca de compilação e dos executáveis-base x64. A licença do Inno permite
usar o compilador e distribuir o instalador gerado para este projeto de código aberto.
[Versão oficial](https://jrsoftware.org/inno-setup/downloads) ·
[Licença do Inno Setup](https://jrsoftware.org/files/is/license.txt)

O assistente exibe **English**, **Español** e **Português (Brasil)** ao iniciar. Usa o logo
do WinCore Manager nos painéis em múltiplos DPIs e o ícone do aplicativo no executável.
Inclui a licença do projeto, progresso de cópia, cancelamento antes da cópia e opções de criar atalho na área de trabalho e de abrir
o aplicativo ao concluir. A instalação é offline. Registra o produto em Aplicativos Instalados
e cria o atalho do Menu Iniciar e o desinstalador. O aplicativo está disponível em PT-BR e EN-US.
[Script do instalador](../installer/WinCoreManager.iss)

## Instalação, dados e recuperação

- O padrão é `%ProgramFiles%\WinCore Manager`. Uma instalação nova aceita uma pasta dedicada
  diretamente abaixo de Arquivos de Programas de 64 bits. O instalador valida o destino também no
  modo silencioso, rejeita redirecionamentos, nomes de dispositivo e diretórios de terceiros.
  Reinstalações e atualizações usam a pasta registrada. O instalador nega downgrade.
- O Windows solicita elevação para instalar. A opção de abertura pede ao Inno o token do usuário
  original. A entrada específica de conclusão encerra imediatamente caso receba um token
  privilegiado. A abertura normal continua usando a política de UAC e a preferência por conta da
  Etapa 05. [Execução no token original](https://jrsoftware.org/inno-setup/documentation/topic_runsection.htm)
- O marcador e o registro de implantação identificam a cópia instalada. Configurações, histórico,
  diagnóstico de falhas e dados vinculados ao perfil ficam em `%LOCALAPPDATA%\WinCoreManager\Installed`.
  A cópia portátil continua usando seu marcador, seu `settings.json` e sua pasta `Data`. As duas
  usam a identidade de instância e bandeja por caminho. Cada distribuição tem sua entrada de logon.
  Reservas de operações WinGet e recursos de escopo do Windows continuam coordenados pelos
  mecanismos existentes. Backups de operações de máquina e o endpoint de sensores continuam com
  seus controles de escopo, integridade e consentimento existentes.
- O aplicativo instalado restringe a pesquisa de DLLs à pasta protegida do aplicativo, ao diretório
  do sistema e a diretórios registrados explicitamente. A abertura segura usa um arquivo de
  coordenação que impede o instalador de substituir os binários enquanto uma cópia instalada
  estiver ativa. O assistente recusa a operação e pede o encerramento, inclusive da bandeja. [Ordem de busca de DLLs](https://learn.microsoft.com/en-us/windows/win32/api/libloaderapi/nf-libloaderapi-setdefaultdlldirectories)
- Se a cópia de arquivos for interrompida, o marcador de manutenção impede abrir a instalação
  incompleta. Execute novamente o instalador oficial da mesma versão ou de uma mais recente para
  reparar os binários. Os dados de cada conta ficam fora do destino de cópia. O reparo instalado
  depende de uma nova execução do instalador. Já o portátil usa sua transação assinada e
  recuperador existentes.
- A desinstalação usa o inventário do Inno, remove atalhos e registros de instalação e preserva
  arquivos alheios, configurações, histórico, backups, quarentena e recuperação. Uma preferência
  de logon criada pelo próprio aplicativo pode permanecer no perfil e ser removida pelo mecanismo
  existente de limpeza de entrada obsoleta.

### Instalação silenciosa

Abra o terminal com um token elevado autorizado. Substitua `1.0.0` por `1.0.0-rc.27` ao usar
o candidato de laboratório.

```powershell
$log = Join-Path $env:TEMP 'wincore-setup.log'
& .\WinCoreManager-1.0.0-win-x64-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LANG=ptbr "/LOG=$log"
```

Use `/LANG=en` para inglês e `/LANG=es` para espanhol. O parâmetro `/TASKS=desktopicon` solicita
o atalho opcional. `/DIR` aceita um destino protegido nas condições acima. O código de saída
`0` confirma a conclusão. Para desinstalação automatizada, obtenha o executável no registro
de Aplicativos Instalados e execute-o com `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`.

## Atualização e release

O aplicativo instalado oferece o EXE x64 da versão escolhida. A confirmação ocorre após verificar
tamanho, SHA-256, assinatura do EXE e assinatura do manifesto de distribuição. O manifesto liga
a versão e o commit ao EXE, ao ZIP portátil e ao ZIP de fontes. A preparação fixa o arquivo e seus
diretórios durante o handoff. O instalador aguarda a liberação da cópia instalada após o
encerramento regular. O cancelamento antes da confirmação deixa a sessão aberta.

O portátil seleciona exclusivamente o ZIP, preserva o formato das assinaturas antigas e usa a
transação que verifica a prontidão da versão atualizada e permite rollback. A seleção SemVer
trata `1.0.0` como mais recente que `1.0.0-rc.27`.
[Seleção de artefatos](../src/WinCoreManager/Services/SelfUpdate/GitHubReleases.cs) ·
[Atualização instalada](../src/WinCoreManager/Services/SelfUpdate/InstalledUpdate.cs)

`Release-WinCore.cmd` delega ao fluxo existente, agora exigindo o conjunto dual antes de oferecer
publicação. O assinador externo do proprietário produz assinaturas ECDSA P-256 de 64 bytes no
formato IEEE P1363. O fluxo autentica o EXE, o ZIP e o manifesto de distribuição e preserva as
assinaturas internas do portátil. `SHA256SUMS.txt` cobre artefatos e assinaturas.
O controle de chave, aprovação da tag e publicação continuam com o proprietário.
A assinatura ECDSA do release é verificada pelo aplicativo. O Windows avalia Authenticode
separadamente e os candidatos desta etapa não têm Authenticode de produção.
[Empacotador](../tools/New-PortableRelease.ps1) ·
[Verificador](../tools/Test-ReleaseChecksums.ps1) ·
[Fluxo de release](../Release-WinCore.ps1)

## Evidências de laboratório

Evidências em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa06`.

- **Procedência.** Branch `feature/stable-1.0.0`, base aprovada
  `ac14176e6dc417062ccac0f1174afd562b33e0f9` e commit dos dois binários
  `d1319fecf766c20424dd0e62f4b521b17378c847`. Checkout limpo no empacotamento.
- **Instalador EXE.** `candidatos/WinCoreManager-1.0.0-rc.27-win-x64-setup.exe`, 58.506.147 bytes.
  SHA-256 `13f7b12ea8ca5a912b97b386f21bd81c0ce1a8491835a6e135f1a8b9e9ba0721`.
- **Portátil ZIP.** `candidatos/WinCoreManager-1.0.0-rc.27-win-x64-portable.zip`, 87.357.708 bytes.
  SHA-256 `96b068a6c3434f475b318784f4c3546b66edbe9473ea99830fad91e9bc57f4da`.
- **Demais artefatos.** ZIP de fontes, manifesto de distribuição e `SHA256SUMS.txt` no mesmo diretório.
  Candidatos de laboratório sem assinatura de produção. O ZIP passou pela análise de 273 binários,
  com 316 entradas e hashes conferidos para os 311 registros do manifesto interno.
- **Compilação.** Quatro builds Release independentes com `-warnaserror --no-incremental` e zero
  avisos ou erros. Build do verificador e do projeto de testes também aprovados. Duas compilações
  da amostra Stable pelo Inno 7.1.1 produziram o mesmo SHA-256.
- **Paridade e adulteração.** A recompilação do instalador a partir do ZIP reproduziu exatamente
  o SHA-256 do EXE entregue. Para igualar a entrada do compilador, foi restaurada a pasta vazia
  do carregador WebView2 duplicado que o publish remove. O verificador também recusou o manifesto
  com commit adulterado depois que o checksum externo foi recalculado.
- **Testes.** 695 regressões direcionadas, sem falhas ou ignorados, incluindo os sete testes de
  distribuição dupla. Os sete passaram novamente com o código dos binários finais. Nebula 54/54.
  A validação da publicação e o menu de release passaram com fixtures, incluindo 20 cenários do menu.
- **Smoke portátil.** UI Automation em PT-BR e EN-US confirmou persistência da preferência
  administrativa, saída para bandeja, ativação da mesma instância por abertura manual e
  comportamento de logon. As três sessões encerraram com código zero e sem processos residuais.
  SQLite retornou `integrity_check=ok` e `user_version=1`.
- **Graphify.** Atualizado em `graphify-out/` com 21.588 nós, 70.418 arestas e 594 comunidades.
  O extrator registrou análise parcial no arquivo preexistente `MemoryBenchmark.cs`.
- **Logs.** `empacotamento-final.log`, `verificacao-pacotes-final.log`, quatro `build-*.log`,
  `dual-final.trx`, `regressao.trx`, `nebula.trx`, `smoke-portable.log`, `release-menu-final.log`,
  `release-gates.log`, `graphify-etapa06.log` e `ambiente-descartavel.log`.

## Limites

O Windows Sandbox estava desabilitado e a sessão padrão não tinha acesso ao Hyper-V. O ensaio
real de instalação, atualização e desinstalação fica pendente de um Windows descartável.
O CI inclui o roteiro que instala, valida arquivos contra o ZIP, recusa destino inseguro e
cópia aberta, simula a interrupção, reinstala em três idiomas e verifica a preservação de
dados na desinstalação. A validação local inspecionou o pacote e exercitou o bloqueio, o
cancelamento e as assinaturas em fixtures. A seleção interativa de idiomas, o consentimento
real do UAC, a execução instalada com Administrator Protection e o cancelamento do assistente
precisam de validação no ambiente descartável.
[Ensaio descartável](../tools/Test-WinCoreInstaller.ps1) · [CI](../.github/workflows/ci.yml)

Instalações antigas do Inno que já ocupem o destino sem o registro de implantação desta
etapa são recusadas para atualização no lugar. A desinstalação antiga e os dados do perfil
permanecem disponíveis para migração explícita. Uma falha durante a implantação nova exige
reexecutar o instalador para reparo. O fluxo portátil tem rollback automático.
