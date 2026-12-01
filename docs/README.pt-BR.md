[English](../README.md) | Português (Brasil)

<p align="center">
  <img src="../src/WinCoreManager/Assets/logo.png" alt="Logotipo do WinCore Manager" width="112">
</p>

<h1 align="center">WinCore Manager</h1>

<p align="center">Manutenção e diagnóstico supervisionados para Windows 10 e 11, em um único aplicativo portátil.</p>

O WinCore Manager reúne em uma só janela atualizações de aplicativos e drivers, reparo do sistema, desinstalação, inicialização, limpeza, configurações do Windows e informações de hardware. Ele primeiro lê, mostra o que encontrou e pede confirmação antes de mudar qualquer coisa. É escrito em C# com WPF sobre o .NET 10.

**Versão deste repositório: 1.0.0-rc.14, uma versão candidata, não uma versão estável.** A [página de releases](https://github.com/rsehenth/WinCore-Manager/releases) lista as versões de fato publicadas. Leia as [Limitações conhecidas](#limitações-conhecidas) antes de usar.

**Conteúdo:** [Capturas de tela](#capturas-de-tela), [Funcionalidades](#funcionalidades), [Instalação](#instalação-portátil), [Requisitos](#requisitos-de-sistema), [Segurança](#segurança-e-permissões), [Atualização do app](#atualização-do-wincore-manager), [Idiomas e temas](#idiomas-e-temas), [Limitações](#limitações-conhecidas), [Compilação](#compilação-a-partir-do-código-fonte), [Licença](#licença), [Autor](#autor)

## Capturas de tela

Capturas reais da versão 1.0.0-rc.4 em execução no Windows 11, sem privilégios de administrador, com a interface em inglês. Nomes de hardware, dispositivos e aplicativos instalados estão cobertos por tarjas. Selecione uma imagem para vê-la em tamanho original.

![Painel com medidores de CPU, memória, GPU e disco, estado do Windows e atalhos](assets/screenshots/dashboard.webp)

<table>
  <tr>
    <td width="50%" valign="top"><img src="assets/screenshots/updates.webp" alt="Página de Atualizações com cartões de resumo e a lista de atualizações do WinGet"><br><b>Atualizações</b></td>
    <td width="50%" valign="top"><img src="assets/screenshots/drivers.webp" alt="Atualizador de Drivers com a contagem de drivers instalados e uma oferta do Windows Update"><br><b>Atualizador de Drivers</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><img src="assets/screenshots/maintenance.webp" alt="Página de Manutenção com Reparo Completo, SFC, DISM, CHKDSK, DNS e saúde dos discos"><br><b>Manutenção</b></td>
    <td width="50%" valign="top"><img src="assets/screenshots/uninstaller.webp" alt="Desinstalador com cartões de resumo e a tabela de aplicativos instalados"><br><b>Desinstalador</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><img src="assets/screenshots/startup.webp" alt="Página Inicializar com contagem de entradas, origens e chaves de ativação"><br><b>Inicializar</b></td>
    <td width="50%" valign="top"><img src="assets/screenshots/cleanup.webp" alt="Página de Limpeza com o uso do disco e o tamanho de cada categoria"><br><b>Limpeza</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><img src="assets/screenshots/my-computer.webp" alt="Meu Computador com cartões de resumo e categorias de hardware expansíveis"><br><b>Meu Computador</b></td>
    <td width="50%" valign="top"><img src="assets/screenshots/sensors.webp" alt="Página de Sensores com leituras de processador, memória, placa de vídeo e discos"><br><b>Sensores</b></td>
  </tr>
  <tr>
    <td width="50%" valign="top"><img src="assets/screenshots/app-center.webp" alt="Central de Apps com aplicativos recomendados, categorias e painel de seleção"><br><b>Central de Apps</b></td>
    <td width="50%" valign="top"><img src="assets/screenshots/dashboard-light.webp" alt="Painel no tema claro"><br><b>Tema claro</b></td>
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
- O cancelamento é informado na hora, com um contador de espera. Em uma sessão de administrador, as verificações somente leitura (SFC VerifyOnly, DISM CheckHealth e ScanHealth) são interrompidas. Reparos nunca são encerrados à força; nenhuma etapa seguinte é iniciada.
- Saúde dos discos com dados SMART ou NVMe quando o Windows os expõe.

### Desinstalador

- Lista os programas instalados, com os componentes técnicos separados, e executa os desinstaladores de cada um, um de cada vez.
- Confere o contexto no Registro e no Windows Installer. Para desinstaladores executáveis instalados para todos os usuários, verifica as permissões do Windows no arquivo e na pasta e vincula sua confirmação ao hash do arquivo. Entradas reprovadas nessas verificações continuam bloqueadas.
- Depois, procura resíduos. Arquivos elegíveis vão para a quarentena e chaves do Registro elegíveis recebem backup antes da remoção.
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

### Histórico e Configurações

Registro local e pesquisável das operações e seus resultados, com retenção configurável. As Configurações reúnem tema, idioma, reinício como administrador, atualizações do WinCore e local dos dados.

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
- Não há conta nem telemetria. O aplicativo usa a rede para verificar a própria atualização (o que pode ser desativado), WinGet, buscas de drivers no Windows Update, ícones de aplicativos e os links que você abrir.

| Dados | Local |
| --- | --- |
| Preferências (`settings.json`) | Junto ao `WinCoreManager.exe` no modo portátil (padrão do ZIP); fora dele, `%LOCALAPPDATA%\WinCoreManager` |
| Histórico, quarentena, kits e cache de ícones | `Data\` junto ao executável, ou `%LOCALAPPDATA%\WinCoreManager` fora do modo portátil |
| Preparação e recuperação de atualizações | `.wincore-update\` e `Recovery\` na pasta do aplicativo |
| Operações do WinGet interrompidas e backups de inicialização, privacidade, tweaks e sensores | `%LOCALAPPDATA%\WinCoreManager`, `%APPDATA%\WinCoreManager\StartupBackups` e, para mudanças no computador todo, `%ProgramFiles%` |

Relate vulnerabilidades conforme a [política de segurança](../SECURITY.md).

## Atualização do WinCore Manager

- O WinCore consulta as GitHub Releases oficiais ao abrir (opcional) ou quando você pede, no canal Estável ou Pré-release, e oferece a versão mais nova que tenha um ZIP portátil para Windows x64. Nada é aplicado sem a sua confirmação.
- Para aplicar a atualização dentro do aplicativo, tudo isto é necessário: uma compilação que contenha a chave pública ECDSA P-256 do editor, um manifesto de pacote assinado na sua cópia, uma assinatura `.zip.sig` na release e uma sessão sem privilégios de administrador.
- Com os requisitos atendidos, o tamanho, o SHA-256, a assinatura e o manifesto do ZIP são verificados, os arquivos atuais recebem backup e são substituídos, e o aplicativo reinicia. Uma atualização que falha é revertida, e `Recovery\WinCoreManager.Recover.exe` trata as interrompidas ([guia de recuperação](../tasks/RECUPERACAO-RECOVERY.md)). Suas configurações e a pasta `Data\` são preservadas.
- **A chave de produção ainda não foi provisionada; por isso, a 1.0.0-rc.14 não instala atualizações sozinha.** Ela detecta versões novas, e **Baixar ZIP**, nas Configurações, salva o pacote na pasta que você escolher, com o progresso real do download e botão de cancelar. A instalação é feita por você, extraindo o arquivo. Em uma sessão de administrador, o botão de download não é oferecido.
- O tamanho e o SHA-256 desse download são conferidos com os metadados informados pelo GitHub. É uma verificação de integridade, não uma assinatura do editor: ela não prova quem compilou o arquivo.
- As futuras versões autenticadas trarão a chave pública P-256 no aplicativo e ZIPs e manifestos assinados. Depois de uma primeira migração manual para uma dessas compilações, as versões seguintes poderão ser instaladas de dentro do aplicativo, mediante confirmação.

## Idiomas e temas

- Inglês (Estados Unidos) e português (Brasil), trocados na hora nas Configurações.
- Temas escuro (padrão) e claro. O aplicativo também acompanha o modo de alto contraste do Windows.
- Uma tela de abertura com o logotipo do WinCore mostra o progresso da inicialização, no seu tema e idioma, enquanto a janela principal carrega.

## Limitações conhecidas

- Versão candidata com binários não assinados.
- A instalação de atualizações pelo próprio aplicativo aguarda a chave P-256 de produção e releases assinadas.
- A `0.2.0-rc.5` verifica apenas releases estáveis e não tem manifesto assinado; por isso, a migração a partir dela é manual.
- A configuração do SensorHost está bloqueada. Temperaturas da placa-mãe não são exibidas, e a temperatura da CPU depende das condições descritas em [Sensores](#sensores).
- A validação se apoia em testes automatizados e verificações em um PC real. Instalação de drivers, instalação de aplicativos, desinstalações reais, mudanças na inicialização e reparos não foram homologados em um conjunto de máquinas físicas. Mantenha um backup ou ponto de restauração.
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
  -PortableSigner $ExternalP256SignerPath
```

`-PublishedBuild` executa `tools/Assert-ReleaseGate.ps1` antes e depois do build: checkout limpo (inclusive sem arquivos não rastreados), commit já presente em `origin` e execução `build-test` do CI verde para esse mesmo commit. Não há bypass. O ZIP de fontes contém só arquivos rastreados e `SOURCE-COMMIT.txt`. Depois de criar a tag nesse commit, publique com `.\tools\Publish-GitHubRelease.ps1 -ReleaseDirectory <pasta>`, que repete o gate, confere o `SHA256SUMS.txt` e exige que tag, commit empacotado e commit com CI verde sejam o mesmo.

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
