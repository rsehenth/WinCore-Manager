[English](../README.md) | Português (Brasil)

<p align="center">
  <img src="../src/WinCoreManager/Assets/logo.png" alt="Logotipo do WinCore Manager" width="140">
</p>

<h1 align="center">WinCore Manager</h1>

<p align="center">Manutenção e diagnóstico supervisionados para Windows 10 e 11, em um único aplicativo portátil.</p>

O WinCore Manager reúne em uma só janela atualizações de aplicativos e drivers, reparo do sistema, desinstalação, inicialização, limpeza, configurações do Windows e informações de hardware. Ele primeiro lê, mostra o que encontrou e pede confirmação antes de mudar qualquer coisa. É escrito em C# com WPF sobre o .NET 10.

**Situação: versão candidata, não uma versão estável.** O pré-lançamento publicado mais recente é a [v1.0.0-rc.14](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.0-rc.14). O código-fonte agora leva a versão 1.0.0-rc.16 — preparada, ainda não publicada — com mudanças que **não estão naquele download**: a nova identidade visual, o reforço do atualizador e a remoção mais segura de resíduos em ProgramData. Leia as [Limitações conhecidas](#limitações-conhecidas) antes de usar.

**Conteúdo:** [Capturas de tela](#capturas-de-tela), [Funcionalidades](#funcionalidades), [Instalação](#instalação-portátil), [Requisitos](#requisitos-de-sistema), [Segurança](#segurança-e-permissões), [Atualização do app](#atualização-do-wincore-manager), [Idiomas e temas](#idiomas-e-temas), [Limitações](#limitações-conhecidas), [Compilação](#compilação-a-partir-do-código-fonte), [Licença](#licença), [Autor](#autor)

## Capturas de tela

Capturas reais do aplicativo compilado a partir deste código-fonte (não do download publicado da rc.14), no Windows 11 sem privilégios de administrador, com a interface em inglês. Nomes de hardware, discos e aplicativos instalados estão cobertos por tarjas. Selecione uma imagem para vê-la em tamanho original.

![Painel com medidores de CPU, memória, GPU e disco, estado do Windows e atalhos (tema escuro)](assets/screenshots/dashboard-dark.png)

<table>
  <tr>
    <td width="50%" valign="top"><a href="assets/screenshots/dashboard-light.png"><img src="assets/screenshots/dashboard-light.png" alt="Painel no tema claro"></a><br><b>Painel (claro)</b></td>
    <td width="50%" valign="top"><a href="assets/screenshots/cleanup-light.png"><img src="assets/screenshots/cleanup-light.png" alt="Página de Limpeza com o uso do disco e o tamanho de cada categoria"></a><br><b>Limpeza</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="assets/screenshots/maintenance-dark.png"><img src="assets/screenshots/maintenance-dark.png" alt="Página de Manutenção com Reparo Completo, SFC, DISM, CHKDSK, DNS e saúde dos discos"></a><br><b>Manutenção</b></td>
    <td width="50%" valign="top"><a href="assets/screenshots/uninstaller-light.png"><img src="assets/screenshots/uninstaller-light.png" alt="Desinstalador com cartões de resumo e a tabela de aplicativos instalados"></a><br><b>Desinstalador</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="assets/screenshots/startup-light.png"><img src="assets/screenshots/startup-light.png" alt="Página Inicializar com contagem de entradas, origens e chaves de ativação"></a><br><b>Inicializar</b></td>
    <td width="50%" valign="top"><a href="assets/screenshots/updates-dark.png"><img src="assets/screenshots/updates-dark.png" alt="Página de Atualizações com a lista de atualizações do WinGet e o log"></a><br><b>Atualizações</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="assets/screenshots/app-center-dark.png"><img src="assets/screenshots/app-center-dark.png" alt="Central de Apps com aplicativos recomendados, categorias e painel de seleção"></a><br><b>Central de Apps</b></td>
    <td width="50%" valign="top"><a href="assets/screenshots/tweaks-light.png"><img src="assets/screenshots/tweaks-light.png" alt="Página Tweaks com configurações de energia e do Explorador de Arquivos"></a><br><b>Tweaks</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="assets/screenshots/computer-light.png"><img src="assets/screenshots/computer-light.png" alt="Meu Computador com cartões de resumo e categorias de hardware expansíveis"></a><br><b>Meu Computador</b></td>
    <td width="50%" valign="top"><a href="assets/screenshots/settings-dark.png"><img src="assets/screenshots/settings-dark.png" alt="Configurações com tema, idioma e atualizações do WinCore"></a><br><b>Configurações</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="assets/screenshots/about-light.png"><img src="assets/screenshots/about-light.png" alt="Página Sobre com a identidade do aplicativo e a lista de funções"></a><br><b>Sobre</b></td>
    <td width="50%" valign="top" align="center"><img src="assets/screenshots/splash-light.png" alt="Tela de abertura no tema claro" width="300"><br><img src="assets/screenshots/splash-dark.png" alt="Tela de abertura no tema escuro" width="300"><br><b>Tela de abertura</b></td>
  </tr>
</table>

## Funcionalidades

### Painel

Medidores em tempo real de CPU, memória, GPU e uso do disco do sistema, edição e ativação do Windows, resumo do hardware, saúde dos discos, atividade recente e atalhos para as áreas principais.

### Atualizações

- Procura atualizações de aplicativos pelo WinGet, com cartões de resumo, filtro e registro (log).
- Você revisa a fila selecionada antes do início e acompanha cada pacote, com a fase atual e diagnóstico em caso de falha.
- É possível ocultar atualizações, e operações interrompidas têm recuperação supervisionada.

### Atualizador de Drivers

- Lista os drivers instalados e os dispositivos conectados.
- Consulta o Windows Update somente quando você seleciona **Procurar atualizações**. O Windows Update é a única fonte; o WinCore não mantém catálogo próprio de drivers.
- Separa ofertas de atualizações instaláveis e explica por que uma oferta não pode ser selecionada.
- Exporta pacotes de drivers de terceiros (OEM) como backup.
- Instala as atualizações selecionadas após confirmação, com privilégios de administrador: exporta os pacotes OEM aplicáveis, solicita um ponto de restauração quando o Windows permite e confere a versão instalada.

### Manutenção

- SFC VerifyOnly e Scannow, DISM CheckHealth, ScanHealth e RestoreHealth, CHKDSK `/scan` e limpeza do cache DNS, cada um após confirmação e com privilégios de administrador.
- O **Reparo Completo** executa o DISM RestoreHealth e depois o SFC Scannow, se o DISM terminar com sucesso.
- O cancelamento é informado na hora, com um contador de espera. As verificações param; um reparo só é interrompido depois que você confirma um aviso explícito, e apenas o processo iniciado pelo WinCore é encerrado. Uma etapa que não pode ser interrompida com segurança termina, e nenhuma outra começa.
- Saúde dos discos com dados SMART ou NVMe quando o Windows os expõe.

### Desinstalador

- Lista os programas instalados, com os componentes técnicos separados, e executa os desinstaladores de cada um, um de cada vez.
- Confere o contexto no Registro e no Windows Installer. Para desinstaladores executáveis instalados para todos os usuários, verifica as permissões do Windows no arquivo e na pasta e vincula sua confirmação ao hash do arquivo. Entradas reprovadas nessas verificações continuam bloqueadas.
- Depois, procura resíduos. Arquivos elegíveis vão para a quarentena e chaves do Registro elegíveis recebem backup antes da remoção.
- Pastas residuais elegíveis em ProgramData podem ser enviadas à Lixeira, uma de cada vez e de forma supervisionada: o WinCore confere de novo caminho, proprietário e conteúdo, nunca recorre à exclusão permanente e pede nova confirmação depois da elevação. Veja a [limitação ao restaurar](#limitações-conhecidas).
- Tem uma visão separada para remover aplicativos opcionais do Windows elegíveis.

### Inicializar

Mostra entradas Run do Registro, atalhos da pasta Inicializar, tarefas agendadas e tarefas de inicialização de apps da Store. Entradas elegíveis podem ser desativadas e reativadas. As demais são somente leitura ou abrem no Windows. Entradas que afetam todos os usuários exigem privilégios de administrador.

### Limpeza e análise de espaço

- Mede arquivos temporários e caches por categoria (Windows, navegadores, aplicativos, ferramentas de desenvolvimento), mostra uma prévia e remove somente o que você seleciona e confirma.
- Trata a Lixeira e abre a Limpeza de Disco do Windows.
- A **Análise Avançada de Espaço** examina uma unidade ou pasta, classifica e mapeia o uso do espaço e pode confirmar arquivos duplicados por SHA-256 para sua revisão.

### Tweaks

Plano de energia, tempos para desligar a tela e suspender, opções do Explorador de Arquivos para extensões e itens ocultos, informações da Restauração do Sistema e um atalho para as opções de desempenho do Windows. As mudanças feitas ali podem ser desfeitas quando a página oferece essa opção.

### Privacidade e Segurança

- Sete políticas de privacidade do Windows: ID de publicidade, dados de diagnóstico opcionais, experiências personalizadas, dicas do Windows, solicitações de comentários, personalização de escrita e sincronização da área de transferência. Alterá-las exige privilégios de administrador, e cada mudança pode ser desfeita.
- Lê o estado do Microsoft Defender, SmartScreen, firewall e UAC sem alterá-los.

### Meu Computador

Inventário do Windows e do hardware: processador, vídeo, memória, armazenamento, placa-mãe e firmware, rede, telas e outros. Navegue por categoria ou pela **Lista completa**, expansível e mantida entre sessões.

### Sensores

- Uso e frequência do processador, uso de memória e saúde e temperatura dos discos.
- Temperatura, frequências, consumo, memória de vídeo e ventoinhas de placas NVIDIA, quando o driver informa, e uso da GPU pelo Windows.
- Temperatura da CPU em processadores Intel compatíveis somente quando o WinCore roda como administrador e o driver [PawnIO](https://pawnio.eu/) 2.2 ou superior já está instalado. Leituras indisponíveis aparecem como indisponíveis.

### Central de Apps

- 30 aplicativos recomendados por categoria. Muitos instalam direto pelo WinGet ou pela Microsoft Store; os demais levam à página do fabricante.
- Pesquisa nas fontes `winget` e `msstore` por nome ou ID exato.
- Verifica o que já está instalado somente quando você seleciona **Verificar instalados**.
- Seleção múltipla, kits salvos, fila de instalação e histórico. Você revisa a lista antes de qualquer instalação.
- Pode habilitar o .NET Framework 3.5 pelo serviço de manutenção do Windows em compilações compatíveis.

### Histórico, Configurações e Sobre

Registro local e pesquisável das operações e seus resultados, com retenção configurável. As Configurações reúnem tema, idioma, reinício como administrador, atualizações do WinCore e local dos dados. A página Sobre mostra a versão e uma descrição curta de cada área.

## Instalação portátil

O WinCore Manager é distribuído como um ZIP portátil autocontido para Windows x64. Não há instalador.

1. Na [página de releases](https://github.com/rsehenth/WinCore-Manager/releases), baixe `WinCoreManager-<versão>-win-x64-portable.zip` e `SHA256SUMS.txt`.
2. Compare o hash com a linha desse arquivo em `SHA256SUMS.txt`:

   ```powershell
   Get-FileHash .\WinCoreManager-*-win-x64-portable.zip -Algorithm SHA256
   ```

3. Extraia em uma **pasta nova na qual você possa gravar**, por exemplo `D:\Apps\WinCoreManager`. Não extraia em `%ProgramFiles%` nem sobre uma cópia antiga.
4. Abra `WinCoreManager\WinCoreManager.exe`. Iniciar o aplicativo não solicita privilégios de administrador.

Os binários não têm assinatura Authenticode, então o SmartScreen do Windows pode avisar sobre um editor desconhecido. Esse é um aviso de reputação, não uma detecção de malware: veja [SIGNING.md](SIGNING.md) para o que ele é exatamente, como os releases são assinados e como verificar o download você mesmo.

### Migração de uma versão anterior

Versões até `0.2.0-rc.5` exigem uma migração manual, feita uma única vez.

**De uma cópia portátil antiga:** feche o aplicativo, extraia o novo ZIP em uma pasta nova e copie `settings.json` e a pasta `Data\` inteira para a nova pasta `WinCoreManager\`. Não altere os novos binários nem os arquivos `WinCoreManager.package.sha256*`. Confira o histórico e as preferências antes de apagar a pasta antiga.

**Do antigo instalador da `0.2.0-rc.5`:**

1. Feche o aplicativo e extraia o novo ZIP em uma pasta nova, fora das pastas de instalação.
2. Copie `%LOCALAPPDATA%\WinCoreManager\settings.json` para junto do `WinCoreManager.exe` e defina `"PortableMode": true` nele.
3. Copie `history.db` (com `history.db-wal` e `history.db-shm`, se existirem), `Quarantine\`, `AppKits\` e `AppIconCache\` para `WinCoreManager\Data\`.
4. Deixe os outros backups onde estão; a versão portátil continua a usá-los. Depois de conferir a nova cópia, desinstale a entrada antiga e escolha **Não** se for perguntado se deseja apagar `%LOCALAPPDATA%\WinCoreManager`.

## Requisitos de sistema

- Windows 10 ou 11, 64 bits (x64).
- Não é preciso instalar o .NET: o runtime vai dentro do ZIP.
- [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (Instalador de Aplicativo da Microsoft) 1.12.470 ou superior para Atualizações e instalações pela Central de Apps.
- Privilégios de administrador para manutenção, políticas do computador, backup e instalação de drivers e entradas que afetam todos os usuários.

## Segurança e permissões

- O aplicativo inicia com as suas permissões atuais. Quando algo precisa de mais, ele avisa e o Windows pergunta pelo UAC. O Painel e as Configurações podem reiniciá-lo como administrador.
- Operações que alteram o sistema pedem confirmação. Políticas do Windows ainda podem bloqueá-las.
- Em uma sessão de administrador, o WinGet roda na sua conta padrão da área de trabalho quando o Windows consegue fornecê-la e, caso contrário, no contexto elevado.
- O serviço opcional **SensorHost**, destinado às temperaturas de CPU e placa-mãe sem elevar o aplicativo, não pode ser instalado nesta versão: a configuração exige uma assinatura Authenticode de produção.
- São duas assinaturas diferentes. A **P-256** é a assinatura do próprio WinCore, usada pelo aplicativo para autenticar os pacotes de atualização. A **Authenticode** é a assinatura de editor do Windows. Nenhuma das duas está nos binários publicados até agora.
- Não há conta nem telemetria. O aplicativo usa a rede para verificar a própria atualização (o que pode ser desativado), WinGet, buscas de drivers no Windows Update, ícones de aplicativos e os links que você abrir.

| Dados | Local |
| --- | --- |
| Preferências (`settings.json`) | Junto ao `WinCoreManager.exe` no modo portátil (padrão do ZIP); fora dele, `%LOCALAPPDATA%\WinCoreManager` |
| Histórico, quarentena, kits e cache de ícones | `Data\` junto ao executável, ou `%LOCALAPPDATA%\WinCoreManager` fora do modo portátil |
| Pastas residuais a caminho da Lixeira | `%ProgramFiles%\WinCoreManager.RecycleStaging` (elevado) ou `%LOCALAPPDATA%\WinCoreManager\RecycleStaging` |
| Preparação e recuperação de atualizações | `.wincore-update\` e `Recovery\` na pasta do aplicativo |
| Operações do WinGet interrompidas e backups de inicialização, privacidade, tweaks e sensores | `%LOCALAPPDATA%\WinCoreManager`, `%APPDATA%\WinCoreManager\StartupBackups` e, para mudanças no computador todo, `%ProgramFiles%` |

Relate vulnerabilidades conforme a [política de segurança](../SECURITY.md).

## Atualização do WinCore Manager

- O WinCore consulta as GitHub Releases oficiais ao abrir (opcional) ou quando você pede, no canal Estável ou Pré-release. Uma cópia com a chave do editor incorporada prefere uma oferta assinada compatível; caso contrário, oferece um ZIP portátil compatível para Windows x64. Nada é aplicado sem a sua confirmação.
- Para aplicar a atualização dentro do aplicativo, tudo isto é necessário: uma compilação que contenha a chave pública ECDSA P-256 do editor, um manifesto de pacote assinado na sua cópia, uma assinatura `.zip.sig` na release e uma sessão sem privilégios de administrador.
- Com os requisitos atendidos, o tamanho, o SHA-256, a assinatura e o manifesto do ZIP são verificados, os arquivos atuais recebem backup e são substituídos, e o aplicativo reinicia. Uma atualização que falha é revertida, inclusive quando a versão nova não abre a janela principal, e `Recovery\WinCoreManager.Recover.exe` trata as interrompidas ([guia de recuperação](../tasks/RECUPERACAO-RECOVERY.md)). Suas configurações e a pasta `Data\` são preservadas. Antes de ser usado, o recuperador é conferido com uma declaração assinada pelo editor.
- **A 1.0.0-rc.14 publicada não instala atualizações sozinha.** Ela detecta versões novas, e **Baixar ZIP**, nas Configurações, salva o pacote na pasta que você escolheu, com o progresso real do download e botão de cancelar. A instalação é feita por você, extraindo o arquivo. Em uma sessão de administrador, o botão de download não é oferecido.
- O tamanho e o SHA-256 desse download são conferidos com os metadados informados pelo GitHub. É uma verificação de integridade, não uma assinatura do editor: ela não prova quem compilou o arquivo.
- Ainda não existe release pública assinada com P-256. O gate de publicação aceita publicação assinada somente com versão coerente com a tag (`X.Y.Z` ou `X.Y.Z-rc.N`) e exige a identidade P-256 de produção e a impressão digital aprovada.
- As futuras versões autenticadas trarão a chave pública P-256 no aplicativo e ZIPs e manifestos assinados. Depois de uma primeira migração manual para uma dessas compilações, as versões seguintes poderão ser instaladas de dentro do aplicativo, mediante confirmação.

## Idiomas e temas

- Inglês (Estados Unidos) e português (Brasil), trocados na hora nas Configurações.
- Temas claro (padrão) e escuro. O aplicativo também acompanha o modo de alto contraste do Windows.
- Uma tela de abertura com o logotipo do WinCore mostra o progresso da inicialização, no seu tema e idioma, enquanto a janela principal carrega.

## Limitações conhecidas

- Versão candidata; os binários Windows publicados não possuem assinatura Authenticode.
- A instalação de atualizações pelo próprio aplicativo exige uma compilação autenticada e releases assinadas.
- A `0.2.0-rc.5` verifica apenas releases estáveis e não tem manifesto assinado; por isso, a migração a partir dela é manual.
- A configuração do SensorHost está bloqueada. Temperaturas da placa-mãe não são exibidas, e a temperatura da CPU depende das condições descritas em [Sensores](#sensores).
- A validação se apoia em testes automatizados e verificações em um PC real. Instalação de drivers, instalação de aplicativos, desinstalações reais, mudanças na inicialização e reparos não foram homologados em um conjunto de máquinas físicas. Mantenha um backup ou ponto de restauração.
- As pastas residuais vão para a Lixeira a partir de uma pasta intermediária protegida. Depois disso, o **Restaurar** do Explorador devolve a pasta para essa pasta intermediária, não para o local original em ProgramData. Se precisar dela lá, mova-a de volta manualmente.
- O ponto de restauração antes de um driver depende de o Windows aceitar o pedido.
- Leituras e ações disponíveis variam conforme o hardware, os drivers, a edição do Windows e as políticas.

## Compilação a partir do código-fonte

São necessários o Windows, a versão do SDK do .NET fixada em [global.json](../global.json) e, para o script de release, as ferramentas de compilação do Visual C++ (auxiliar em AOT nativo).

```powershell
dotnet restore WinCoreManager.sln
```

```powershell
dotnet build WinCoreManager.sln -c Release --no-restore
```

```powershell
dotnet test WinCoreManager.sln -c Release --no-build -- xUnit.ParallelizeTestCollections=false
```

Execute as coleções de testes em série: os testes de WPF e de localização compartilham estado do processo. Três testes de quarentena entre volumes precisam de `WINCORE_QUARANTINE_SECOND_VOLUME` apontando para um volume NTFS local diferente do usado por `TEMP`.

Gere o ZIP portátil, o ZIP do código-fonte correspondente e o `SHA256SUMS.txt`:

```powershell
.\tools\New-PortableRelease.ps1
```

Para uma release autenticada com um assinador P-256 externo (a chave privada fica fora do repositório):

```powershell
.\tools\New-PortableRelease.ps1 -PublishedBuild `
  -PortablePublicKeyFile $PublicKeySpkiBase64Path `
  -PortableSigner $ExternalP256SignerPath -ApprovedSpkiSha256 $ApprovedSpkiSha256
```

A publicação assinada está sujeita ao `tools/Assert-ReleaseGate.ps1` e às verificações de release. `-PublishedBuild` exige assinatura P-256 e a impressão digital SHA-256 do SPKI aprovado (`-ApprovedSpkiSha256`). Antes e depois do build, verifica o checkout limpo, a branch `main` oficial e a execução por push de `ci.yml` para o SHA exato. O publicador confere as fontes contra o commit, verifica a assinatura e os metadados Published do ZIP portátil e exige que as tags local e remota apontem para esse mesmo commit. Veja o [guia de publicação P-256](UPDATER-P256.md).

| Caminho | Conteúdo |
| --- | --- |
| `src/` | Aplicativo WPF, projetos do SensorHost e o auxiliar de atualização e recuperação |
| `tests/`, `tools/` | Testes automatizados, scripts de empacotamento e ferramentas de verificação |
| `distribution/Licencas/` | Textos de licença incluídos no ZIP portátil |
| `docs/` | README em português, documentação de licenciamento e design, capturas de tela |

Contribuições e relatos de problemas são bem-vindos. Consulte o [guia de contribuição](../CONTRIBUTING.md) e remova dados pessoais de logs e capturas antes de anexá-los a uma [issue](https://github.com/rsehenth/WinCore-Manager/issues).

## Licença

O aplicativo combinado WinCore Manager é distribuído sob a [GNU General Public License versão 3](../LICENSE). Cada release fornece o ZIP do código-fonte correspondente junto ao ZIP portátil. Os componentes mantêm seus próprios avisos e termos: consulte as [instruções de distribuição e código-fonte](LICENSING.md), os [avisos de terceiros](../THIRD-PARTY-NOTICES.md) e o [aviso MIT original](../LICENSE-WinCore-Original-MIT.txt) do código anterior do WinCore. As mudanças estão no [registro de alterações](../CHANGELOG.md).

## Autor

Criado por [Lucas Sehnem](https://github.com/rsehenth).
