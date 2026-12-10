# Gera Strings.resx / Strings.en-US.resx a partir da tabela abaixo (chave|pt-BR|en-US).
# Uso: python -I gen-strings.py
import pathlib
from xml.sax.saxutils import escape

T = """
Common.Retry|Tentar novamente|Try again
Common.Cancel|Cancelar|Cancel
Common.Close|Fechar|Close
Common.Refresh|Atualizar|Refresh
Common.Undo|Desfazer|Undo
Common.When|Quando|When
Common.App|Aplicativo|App
Common.VersionColumn|Versão|Version
Common.Result|Resultado|Result
Common.Detail|Detalhe|Detail
Common.Source|Origem|Source
Common.Status|Situação|Status
Common.Control|Controle|Control
AppHub.Title|Central de Apps|App Hub
AppHub.Subtitle|Escolha os aplicativos e instale pelo WinGet, um de cada vez.|Pick apps and install them with WinGet, one at a time.
AppHub.Check|Verificar instalados|Check installed
AppHub.TabCatalog|Catálogo|Catalog
AppHub.TabKits|Kits|Kits
AppHub.TabQueue|Fila|Queue
AppHub.TabHistory|Histórico|History
AppHub.Search|Pesquisar aplicativos|Search apps
AppHub.FilterLabel|Filtrar por situação|Filter by status
AppHub.CategoryLabel|Categoria|Category
AppHub.AllApps|Todos os apps|All apps
AppHub.FilterAll|Todos|All
AppHub.FilterNotInstalled|Não instalados|Not installed
AppHub.FilterInstalled|Instalados|Installed
AppHub.FilterSelected|Selecionados|Selected
AppHub.Installed|Instalado|Installed
AppHub.InstalledVersion|Instalado · {0}|Installed · {0}
AppHub.NotInstalled|Não instalado|Not installed
AppHub.Manual|Instalação manual|Manual install
AppHub.OfficialPage|Página oficial|Official page
AppHub.SelectedCount|Selecionados: {0}|Selected: {0}
AppHub.Install|Instalar selecionados|Install selected
AppHub.InstallCount|Instalar ({0})|Install ({0})
AppHub.InstalledSummary|{0} de {1} já instalados|{0} of {1} already installed
AppHub.Clear|Limpar|Clear
AppHub.RemoveFromSelection|Remover da seleção|Remove from selection
AppHub.SelectionEmpty|Marque os cartões para montar a lista de instalação.|Check cards to build your install list.
AppHub.InstallNote|Você revisa a lista antes de começar. Instalados são ignorados.|You review the list before anything starts. Installed apps are skipped.
AppHub.SaveKit|Salvar kit|Save kit
AppHub.KitName|Nome do novo kit|New kit name
AppHub.CustomKit|Kit salvo por você.|Kit saved by you.
AppHub.DeleteKit|Excluir kit|Delete kit
AppHub.Loading|Verificando o que já está instalado…|Checking what is already installed…
AppHub.EmptyTitle|Nenhum aplicativo encontrado|No apps found
AppHub.EmptyBody|Mude a pesquisa, a categoria ou o filtro de situação.|Change the search, category or status filter.
AppHub.KitsNote|Um kit só marca os aplicativos que faltam. Nada é instalado antes da sua revisão.|A kit only selects the missing apps. Nothing installs before you review it.
AppHub.KitCount|{0} de {1} já instalados|{0} of {1} already installed
AppHub.SelectMissing|Selecionar os que faltam|Select missing apps
AppHub.Restart|Um instalador pediu reinicialização. Salve seu trabalho e reinicie quando puder.|An installer asked for a restart. Save your work and restart when you can.
AppHub.CancelPending|Cancelar pendentes|Cancel pending
AppHub.QueueSummary|{0} de {1} concluídos|{0} of {1} completed
AppHub.QueueEmptyTitle|Fila vazia|The queue is empty
AppHub.QueueEmptyBody|Selecione aplicativos no catálogo e escolha Instalar.|Select apps in the catalog and choose Install.
AppHub.HistoryEmpty|Nenhuma instalação registrada|No installs recorded
AppHub.Waiting|Aguardando|Waiting
AppHub.SampleOnly|Protótipo: nada é instalado.|Prototype: nothing is installed.
Startup.Title|Inicializar|Startup
Startup.Subtitle|Veja o que abre com o Windows e desative o que puder ser alterado com segurança.|See what starts with Windows and turn off what can be changed safely.
Startup.CardTotal|Entradas encontradas|Entries found
Startup.CardEnabled|Ativadas|Enabled
Startup.CardDisabled|Desativadas|Disabled
Startup.Search|Pesquisar nome, fabricante ou caminho|Search name, publisher or path
Startup.FilterStatus|Filtrar por situação|Filter by status
Startup.FilterSource|Filtrar por origem|Filter by source
Startup.Reading|Lendo a inicialização|Reading startup entries
Startup.Entries|Entradas de inicialização|Startup entries
Startup.Impact|Impacto|Impact
Startup.ImpactUnknown|Não medido|Not measured
Startup.ManageInWindows|Abrir no Windows|Open in Windows
Startup.Protected|Protegido|Protected
Startup.EmptyTitle|Nenhuma entrada com esses filtros|No entries match these filters
Startup.EmptyBody|Limpe a pesquisa ou escolha outra origem.|Clear the search or pick another source.
Startup.OpenLocation|Abrir local do arquivo|Open file location
Startup.Location|Origem: |Source:
Startup.File|Arquivo: |File:
Startup.Arguments|Argumentos: |Arguments:
Startup.Shown|{0} de {1} entradas|{0} of {1} entries
Startup.SampleChanged|Protótipo: {0} mudou só nesta tela.|Prototype: {0} changed on this screen only.
Startup.Apply|Aplicar|Apply
Startup.Discard|Descartar pendentes|Discard pending
Startup.PendingCount|Alterações pendentes: {0}|Pending changes: {0}
Startup.PendingEnable|Pendente: ativar|Pending: enable
Startup.PendingDisable|Pendente: desativar|Pending: disable
Privacy.Title|Privacidade e Segurança|Privacy & Security
Privacy.Subtitle|O que o Windows compartilha, quem usa seus dispositivos e como está a proteção.|What Windows shares, who uses your devices and how you are protected.
Privacy.CheckAgain|Verificar novamente|Check again
Privacy.TabOverview|Visão geral|Overview
Privacy.TabTracking|Rastreamento e diagnóstico|Tracking & diagnostics
Privacy.TabPermissions|Permissões|Permissions
Privacy.TabSecurity|Segurança do Windows|Windows Security
Privacy.TabHistory|Histórico de alterações|Change history
Privacy.Reading|Lendo as configurações|Reading settings
Privacy.CardReview|Itens para revisar|Items to review
Privacy.CardProtections|Proteções ativas|Protections on
Privacy.CardChanges|Alterações registradas|Recorded changes
Privacy.ProtectionsOn|{0} de {1}|{0} of {1}
Privacy.Findings|O que revisar|What to review
Privacy.NoSettings|Nenhum ajuste disponível aqui|No settings available here
Privacy.NoSettingsBody|Esta versão do WinCore não altera itens desta seção. Use as Configurações do Windows.|This WinCore version does not change anything in this section. Use Windows Settings.
Privacy.NoFindings|Nada para revisar na última verificação.|Nothing to review in the last check.
Privacy.RequiresAdmin|Requer administrador|Requires administrator
Privacy.SecurityReadOnly|Estas proteções são críticas. O WinCore mostra o estado e leva à página oficial; ele não as desliga.|These protections are critical. WinCore shows their state and takes you to the official page; it does not turn them off.
Privacy.HistoryEmpty|Nenhuma alteração feita pelo WinCore|WinCore has not changed anything
Privacy.Setting|Configuração|Setting
Privacy.From|Antes|Before
Privacy.To|Depois|After
Privacy.ChangedByYou|Alterado por você|Changed by you
Privacy.Restored|Valor anterior restaurado|Previous value restored
Privacy.Sample|Simulado|Simulated
Privacy.SampleChanged|Protótipo: {0} mudou só nesta tela.|Prototype: {0} changed on this screen only.
Optional.Title|Aplicativos opcionais do Windows|Optional Windows apps
Optional.Description|Remova o que você não usa. Itens protegidos continuam visíveis, com o motivo.|Remove what you do not use. Protected items stay visible, with the reason.
Optional.Search|Pesquisar aplicativo|Search apps
Optional.CategoryFilter|Filtrar por categoria|Filter by category
Optional.AllCategories|Todas as categorias|All categories
Optional.Suggested|Sugeridos para revisão|Suggested for review
Optional.Others|Outros aplicativos|Other apps
Optional.ShowAbsent|Mostrar não instalados|Show not installed
Optional.SelectSuggested|Selecionar sugeridos|Select suggested
Optional.SelectEligible|Selecionar elegíveis|Select eligible
Optional.Clear|Limpar seleção|Clear selection
Optional.Details|Impacto, dependências e recuperação|Impact, dependencies and recovery
Optional.Reinstall|Reinstalar pela Microsoft Store|Reinstall from Microsoft Store
Optional.ConfirmNote|Nada é removido sem você confirmar a lista.|Nothing is removed until you confirm the list.
Optional.Remove|Remover selecionados|Remove selected
Optional.RemoveCount|Remover ({0})|Remove ({0})
Optional.Empty|Nenhum aplicativo com esses filtros.|No apps match these filters.
Optional.SampleOnly|Protótipo: o link não é aberto.|Prototype: the link is not opened.
Drivers.Title|Atualizador de Drivers|Driver Updater
Drivers.Subtitle|Seus drivers, novas versões do Windows Update e cópias de segurança.|Your drivers, new versions from Windows Update and backups.
Drivers.Search|Procurar atualizações|Check for updates
Drivers.CardInstalled|Drivers instalados|Installed drivers
Drivers.CardUpdates|Atualizações disponíveis|Available updates
Drivers.CardProblems|Dispositivos com problema|Devices with problems
Drivers.CardLastSearch|Última busca|Last check
Drivers.RestartBanner|Reinicie o computador para concluir a instalação. O WinCore não reinicia sozinho.|Restart the computer to finish installing. WinCore never restarts on its own.
Drivers.Searching|Consultando o Windows Update. Isso pode levar alguns minutos.|Querying Windows Update. This can take a few minutes.
Drivers.TabUpdates|Atualizações|Updates
Drivers.TabDevices|Dispositivos|Devices
Drivers.TabBackup|Backup|Backup
Drivers.TabHistory|Histórico|History
Drivers.SourceNote|Origem: somente Windows Update, a mesma das Configurações do Windows. O WinCore não mantém catálogo próprio de drivers.|Source: Windows Update only, the same as Windows Settings. WinCore keeps no driver catalog of its own.
Drivers.SelectAll|Selecionar todas as atualizações|Select all updates
Drivers.Device|Dispositivo|Device
Drivers.Versions|Versão|Version
Drivers.Current|Atual: |Current:
Drivers.New|Nova: |New:
Drivers.Signature|Assinatura|Signature
Drivers.SizeRestart|Tamanho e reinício|Size & restart
Drivers.NeedsRestart|Pede reinicialização|Needs restart
Drivers.NoRestart|Sem reinicialização|No restart
Drivers.MayRestart|Pode pedir reinício|May need restart
Drivers.InstallLocked|A instalação por aqui ainda não está disponível. Instale pelas Configurações do Windows, em Windows Update.|Installing from here is not available yet. Install from Windows Settings, under Windows Update.
Drivers.NothingSelected|Nenhuma atualização selecionada|No updates selected
Drivers.SelectionSize|Selecionadas: {0} · {1} MiB|Selected: {0} · {1} MiB
Drivers.SelectionUnknownSize|Selecionadas: {0} · tamanho não informado|Selected: {0} · size not reported
Drivers.BackupFirst|Fazer backup dos drivers atuais antes de instalar|Back up current drivers before installing
Drivers.Install|Instalar selecionadas|Install selected
Drivers.UpToDate|Nenhuma atualização no Windows Update|No updates on Windows Update
Drivers.UpToDateBody|Isso não garante que o fabricante não tenha uma versão mais nova no próprio site.|This does not mean the manufacturer has no newer version on its own site.
Drivers.SearchDevices|Pesquisar dispositivo ou fabricante|Search device or manufacturer
Drivers.Manufacturer|Fabricante|Manufacturer
Drivers.Version|Versão|Version
Drivers.Date|Data|Date
Drivers.BackupNote|O backup copia os pacotes de driver de terceiros instalados para uma pasta que você escolhe.|The backup copies installed third-party driver packages to a folder you choose.
Drivers.BackupNow|Fazer backup agora|Back up now
Drivers.BackupEmpty|Nenhum backup feito ainda.|No backups yet.
Drivers.OpenFolder|Abrir pasta|Open folder
Drivers.Restore|Restaurar…|Restore…
Drivers.HistoryEmpty|Nenhuma instalação de driver registrada|No driver installs recorded
Drivers.SampleInstall|Protótipo: nada é instalado.|Prototype: nothing is installed.
Drivers.SampleOnly|Protótipo: ação não executada.|Prototype: action not executed.
Harness.Banner|Protótipo visual com dados sintéticos — nada é lido nem alterado no Windows|Visual prototype with synthetic data — nothing is read from or changed in Windows
"""

rows = [line.split("|") for line in T.split("\n") if line]
assert all(len(r) == 3 for r in rows), [r for r in rows if len(r) != 3]
assert len({r[0] for r in rows}) == len(rows), "chave repetida"
head = """<?xml version="1.0" encoding="utf-8"?>
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
"""
for name, column in (("Strings.resx", 1), ("Strings.en-US.resx", 2)):
    body = "".join(f'  <data name="{r[0]}" xml:space="preserve"><value>{escape(r[column])}</value></data>\n' for r in rows)
    pathlib.Path(__file__).with_name(name).write_text(head + body + "</root>\n", encoding="utf-8")
print(len(rows), "chaves")
