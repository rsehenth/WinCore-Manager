[English](../README.md) | Português (Brasil)

# WinCore Manager

<img src="../src/WinCoreManager/Assets/logo.png" alt="" width="96">

Utilitário para Windows voltado à manutenção supervisionada: atualização de aplicativos, desinstalação, inicialização, limpeza, políticas de privacidade, drivers e informações de hardware em um só lugar. Toda alteração passa pela sua revisão antes de ser executada. Feito em C#, WPF e .NET 10 para Windows 10 e 11 x64.

**Versão 0.2.0-rc.5, uma pré-release.** Não tem assinatura digital, e alguns recursos ainda não estão disponíveis ou não foram validados. Leia as [limitações conhecidas](#limitações-conhecidas) antes de instalar.

**Download:** [Instalador](https://github.com/rsehenth/WinCore-Manager/releases/download/v0.2.0-rc.5/WinCoreManager-0.2.0-rc.5-win-x64-setup.exe) · [ZIP portátil](https://github.com/rsehenth/WinCore-Manager/releases/download/v0.2.0-rc.5/WinCoreManager-0.2.0-rc.5-win-x64-portable.zip) · [SHA256SUMS](https://github.com/rsehenth/WinCore-Manager/releases/download/v0.2.0-rc.5/SHA256SUMS.txt) · [Todas as versões](https://github.com/rsehenth/WinCore-Manager/releases)

[Documentação](#funcionalidades) · [Histórico de mudanças](../CHANGELOG.md) · [Relatar um problema](https://github.com/rsehenth/WinCore-Manager/issues) · [Licença](../LICENSE)

## Capturas de tela

As imagens mostram esta versão em inglês com dados de demonstração. Hardware, drivers, aplicativos e leituras são fictícios, não medições de um computador real.

![Painel com medidores de uso, estado do Windows, saúde dos discos e atividade recente](assets/screenshots/dashboard.png)

| Central de Apps | Atualizador de Drivers |
| --- | --- |
| ![Central de Apps com resultados da busca no WinGet e dois aplicativos selecionados](assets/screenshots/app-center.png) | ![Atualizador de Drivers listando os dispositivos instalados](assets/screenshots/drivers.png) |
| **Privacidade e Segurança** | **Meu Computador** |
| ![Políticas de privacidade e o estado de cada uma](assets/screenshots/privacy-security.png) | ![Resumo do hardware e seções do inventário](assets/screenshots/my-computer.png) |
| **Sensores** | **Configurações, recursos avançados** |
| ![Cartões de sensores do processador, memória, placa de vídeo e discos](assets/screenshots/sensors.png) | ![Cartão de recursos avançados indicando monitoramento padrão](assets/screenshots/advanced-features.png) |

## Funcionalidades

| Área | O que faz |
| --- | --- |
| Painel | Estado do sistema e da manutenção, medidores de uso, saúde dos discos e atividade recente. |
| Atualizações (WinGet) | Encontra atualizações, mostra a fila selecionada para revisão, acompanha cada pacote com diagnósticos e oferece recuperação supervisionada de operações interrompidas. |
| Manutenção | Executa SFC, DISM (CheckHealth, ScanHealth, RestoreHealth), CHKDSK `/scan` e limpeza do cache DNS, após confirmação. |
| Desinstalador | Lista os programas instalados e executa os desinstaladores um de cada vez. Procura resíduos: arquivos elegíveis vão para a quarentena e chaves do Registro elegíveis passam por backup antes. |
| Aplicativos do Windows | Remove, para o usuário atual, os aplicativos opcionais elegíveis. Pacotes protegidos continuam bloqueados. |
| Inicializar | Mostra entradas Run, atalhos da pasta Inicializar, tarefas agendadas e tarefas de apps da Store. As elegíveis podem ser desativadas e restauradas; as demais são somente leitura. |
| Limpeza | Mostra uma prévia de temporários e caches por grupo e remove o que você confirmar. |
| Análise avançada de disco | Examina unidades ou uma pasta, classifica e mapeia o uso de espaço e confirma arquivos duplicados por SHA-256. |
| Tweaks | Um conjunto pequeno de ajustes de energia e do Explorador de Arquivos, com desfazer quando possível. |
| Meu Computador | Inventário do Windows e do hardware. |
| Monitoramento de hardware | Atividade de CPU, memória e discos, leituras de GPU que o driver disponibiliza e saúde de discos SATA/NVMe. |
| Central de Apps 2.0 | Aplicativos recomendados e busca dinâmica no WinGet (`winget` e `msstore`) por nome ou ID exato, seleção múltipla, kits salvos, fila e histórico. |
| Privacidade e Segurança | Mostra e aplica oito políticas de privacidade do Windows, com desfazer, e lê o estado do Defender, SmartScreen, firewall e UAC sem alterá-los. |
| Atualizador de Drivers | Lista os drivers instalados, busca versões mais novas no Windows Update e exporta pacotes de drivers de terceiros como backup. Não instala drivers nesta versão. |
| Histórico | Registro local pesquisável de operações e resultados, com retenção configurável. |
| Configuração avançada | Escolha na primeira execução e um cartão em Configurações para o componente opcional de monitoramento. A instalação desse componente está bloqueada nesta versão. |
| Interface | Temas escuro (padrão), claro e de alto contraste. Português (Brasil) e inglês (Estados Unidos). |

## Instalação

Baixe na [página de versões](https://github.com/rsehenth/WinCore-Manager/releases) e compare o SHA-256 com o arquivo `SHA256SUMS.txt`:

```powershell
Get-FileHash .\WinCoreManager-0.2.0-rc.5-win-x64-setup.exe -Algorithm SHA256
```

Os arquivos não têm assinatura de código; por isso o SmartScreen e o Controle de Conta de Usuário mostram fornecedor desconhecido.

**Instalador.** Escolha *só para mim* (pasta padrão `%LOCALAPPDATA%\Programs\WinCore Manager`, sem pedir administrador) ou *todos os usuários* (padrão `%ProgramFiles%\WinCore Manager`, pede autorização de administrador). Dá para escolher outra pasta; numa instalação para todos fora de Arquivos de Programas, o instalador avisa que usuários comuns podem conseguir alterar o programa. Os atalhos no menu Iniciar e na área de trabalho são opcionais. Executar um instalador mais novo atualiza a instalação existente.

A desinstalação remove os arquivos do programa e mantém configurações, histórico e backups. Na instalação por usuário, o desinstalador pergunta se também deve apagar `%LOCALAPPDATA%\WinCoreManager`; a resposta padrão é não.

**Portátil.** Extraia o ZIP em uma pasta nova em que você possa gravar e abra `WinCoreManager\WinCoreManager.exe`.

### Instalador ou portátil

| | Instalador | ZIP portátil |
| --- | --- | --- |
| Onde ficam preferências e histórico | `%LOCALAPPDATA%\WinCoreManager` | `settings.json` e `Data\` ao lado do executável |
| Atalhos e entrada para desinstalar | Sim | Não |
| Como atualizar | Executar o instalador mais novo | Extrair o ZIP novo em outra pasta e levar os dados ([guia de recuperação](../tasks/RECUPERACAO-RECOVERY.md)) |
| Ferramentas de atualização e recuperação | Não incluídas | Incluídas |

Nos dois casos, parte dos dados fica no seu perfil do Windows; veja [Privacidade e segurança](#privacidade-e-segurança).

## Recursos avançados e permissões

O WinCore Manager abre como usuário comum e nunca eleva a própria interface. As ações que precisam de administrador pedem a autorização ou orientam a reabrir o programa como administrador (é o caso das políticas de privacidade e da exportação de drivers).

O componente opcional **SensorHost** foi feito para acrescentar temperaturas de CPU e placa-mãe por meio de um serviço do Windows iniciado sob demanda. **Ele não pode ser instalado nesta versão:** os binários auxiliares não têm assinatura Authenticode de produção, e o bloqueio administrativo fica fechado na compilação. O instalador e a primeira execução permitem escolher, deixam isso claro e não instalam serviço nem driver. A opção continua disponível em Configurações.

Quando uma versão assinada o liberar, ele também vai exigir o .NET 10 Runtime x64 instalado na máquina e o driver [PawnIO](https://pawnio.eu/), ambos instalados por você. O WinCore Manager não instala nenhum dos dois.

## Requisitos de sistema

- Windows 10 ou 11, x64.
- O aplicativo já inclui o runtime .NET que usa.
- [WinGet](https://learn.microsoft.com/windows/package-manager/winget/) (Instalador de Aplicativo da Microsoft) para Atualizações e Central de Apps. Instalar pela Central de Apps exige WinGet 1.12.470 ou mais novo.

## Limitações conhecidas

- Pré-release sem assinatura.
- O SensorHost não pode ser instalado, então **a temperatura do pacote da CPU não aparece**. A versão 0.2.0-rc.4 conseguia mostrá-la em sessão elevada com o PawnIO. As leituras de temperatura do novo serviço ainda não foram validadas em hardware físico.
- A instalação de drivers está desativada.
- A instalação de aplicativos pela Central de Apps, incluindo cancelamento e recuperação, não foi validada de ponta a ponta.
- O instalador é novo nesta versão. Instalação, atualização e desinstalação ainda não foram testadas em um sistema limpo.
- Sem validação: reparos com SFC, DISM ScanHealth/RestoreHealth e CHKDSK pelo aplicativo, Lixeira e remoção de resíduos, escalas de DPI, leitores de tela e o efeito prático das políticas de privacidade (só os valores gravados foram conferidos).
- A atualização automática procura apenas versões estáveis, portanto não oferece pré-releases. Atualize manualmente.

## Privacidade e segurança

O WinCore Manager não tem conta de usuário e não envia telemetria. Ele acessa a internet para consultar no GitHub se há versão nova e quando você usa recursos que dependem do WinGet, do Windows Update ou de um link que você abrir.

| Dado | Local |
| --- | --- |
| Preferências e histórico SQLite | `%LOCALAPPDATA%\WinCoreManager` (instalado) ou ao lado do executável (portátil) |
| Recibos e pontos de controle da fila do WinGet | `%LOCALAPPDATA%\WinCoreManager` |
| Quarentena | `Quarantine` na pasta de dados ativa |
| Backups de inicialização e diário de tweaks | `%APPDATA%\WinCoreManager\StartupBackups`, `%LOCALAPPDATA%\WinCoreManager\StartupRunBackups` e `Tweaks`; backups da máquina em `%ProgramFiles%` |

Para relatar vulnerabilidades, siga a [política de segurança](../SECURITY.md).

## Como compilar

É preciso o SDK do .NET fixado em [global.json](../global.json). Na raiz do repositório:

```powershell
dotnet restore WinCoreManager.sln
```

```powershell
dotnet build WinCoreManager.sln -c Release --no-restore
```

```powershell
dotnet test WinCoreManager.sln -c Release --no-build -- xUnit.ParallelizeTestCollections=false
```

Os testes do Windows compartilham o estado do WPF e do idioma; execute-os em série. Três casos entre volumes exigem `WINCORE_QUARANTINE_SECOND_VOLUME` apontando para um volume NTFS local diferente do que contém `TEMP`.

O script de release gera o ZIP portátil, o instalador e o `SHA256SUMS.txt` a partir dos mesmos binários. Ele também precisa das ferramentas de compilação do Visual C++ e do [Inno Setup](https://jrsoftware.org/isinfo.php) 6.7 ou mais novo:

```powershell
.\tools\New-PortableRelease.ps1
```

| Caminho | Conteúdo |
| --- | --- |
| `src/` | Aplicativo WPF, projetos do SensorHost e auxiliar de atualização |
| `tests/`, `tools/` | Testes automatizados, scripts de empacotamento e ferramentas de desenvolvimento |
| `installer/` | Script do Inno Setup e arte do instalador |
| `distribution/Licencas/` | Textos de licença dos componentes |
| `docs/` | README em português, notas de design e capturas |

## Licenças

O código original está sob a [Licença MIT](../LICENSE). Os componentes mantêm as próprias licenças: veja os [avisos de terceiros](../THIRD-PARTY-NOTICES.md), [LICENSE-BCUninstaller.txt](../LICENSE-BCUninstaller.txt) e [NOTICE-BCUninstaller.md](../NOTICE-BCUninstaller.md).

## Contribuições

Veja o [guia de contribuição](../CONTRIBUTING.md). [Issues](https://github.com/rsehenth/WinCore-Manager/issues) com a versão do programa, a versão do Windows e os passos para reproduzir são bem-vindas. Remova dados pessoais de logs e capturas.

## Créditos

Criado por [Lucas Sehnem](https://github.com/rsehenth).

- [Bulk Crap Uninstaller](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller), de Marcin Szeniak, Apache-2.0.
- [BitBroom](https://github.com/pwnapplehat/BitBroom), MIT.
- [UniGetUI](https://github.com/Devolutions/UniGetUI), MIT.
- [DiskScope](https://github.com/UnstableNT/diskscope), MIT.
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), MPL-2.0.
- [Inno Setup](https://jrsoftware.org/isinfo.php), de Jordan Russell e Martijn Laan, usado para gerar o instalador.
