# RC.20 — Etapa 6 — Meu Computador

## Alterações

A ordem do inventário passou a ser Sistema Operacional, Processador, Placa-mãe e firmware, Placa de vídeo, Memória RAM, Armazenamento, Rede, Monitores, Áudio e Bateria. A lista completa desdobra Placa-mãe e BIOS/UEFI na mesma posição. A exportação usa essa projeção sobre o snapshot da página. Os cartões de resumo mantêm a seleção de seções já existente.

Foram reaproveitados o inventário assíncrono, os modelos e estados de leitura, os rótulos localizados da página, o formatador decimal StorageSize, o estilo dos botões e o padrão de diálogo nativo usado pelo Benchmark e pelos Eventos do Windows. O Painel mantém o resumo de ativação. Sensores e Benchmark continuam usando seus provedores e fluxos existentes. A identificação acrescenta uma consulta PnP por atualização e lê a tabela SMBIOS por API nativa quando faltam campos de placa ou firmware.

## Investigação do StellarHub

Foi examinada a fonte oficial StellarHub 3.0.0 Orion, tag v3.0.0, commit b06b84b5a55f82d1e78fdf18640dd835d957fe30. Em engine/system.py, *\_query\_wmi* lê o primeiro Win32_BaseBoard para fabricante e produto e consulta Win32_BIOS para versão e data. *\_query* usa System.Management por pythonnet e recorre ao Get-CimInstance via PowerShell se falhar. *\_build* aproveita o fabricante e modelo da placa quando os do computador são genéricos. Exibe o produto da placa e a versão da BIOS no cartão Sistema. Valores vazios recebem a indicação de ausência. As rotinas de inventário e apresentação examinadas não leem revisão física, chipset ou tabelas de PCI para esse fim. [system.py](https://github.com/estebanarosemena/StellarHub/blob/b06b84b5a55f82d1e78fdf18640dd835d957fe30/stellarhub/engine/system.py)

engine/wmi.py define o acesso local WMI e propaga falhas para o fallback. requirements.txt declara pywebview, psutil, pystray e Pillow. engine/sensors.py também pode consultar sensores de LibreHardwareMonitor/OpenHardwareMonitor via WMI quando presentes. Esse caminho está separado da identificação da placa, que usa CIM/WMI em modo de usuário. A enumeração para drivers pertence a outro fluxo. [wmi.py](https://github.com/estebanarosemena/StellarHub/blob/b06b84b5a55f82d1e78fdf18640dd835d957fe30/stellarhub/engine/wmi.py) · [sensors.py](https://github.com/estebanarosemena/StellarHub/blob/b06b84b5a55f82d1e78fdf18640dd835d957fe30/stellarhub/engine/sensors.py) · [requirements.txt](https://github.com/estebanarosemena/StellarHub/blob/b06b84b5a55f82d1e78fdf18640dd835d957fe30/requirements.txt)

A comparação local reproduziu a projeção CIM do fallback do StellarHub para placa e BIOS. O ambiente tinha pastas auxiliares do StellarHub, sem executável nos locais pesquisados. A comparação corresponde à consulta examinada, sem homologação da interface do StellarHub. A licença upstream é GPLv3. A Etapa 6 usa código próprio e referências técnicas, sem incorporar código, biblioteca, driver, banco de dados ou dependências transitivas do StellarHub. As atribuições anteriores do WinCore continuam aplicáveis aos componentes preexistentes. [Licença upstream](https://github.com/estebanarosemena/StellarHub/blob/b06b84b5a55f82d1e78fdf18640dd835d957fe30/LICENSE) · [Atribuições existentes](../NOTICE-StellarHub.md)

## Fontes e precedência

| Campo | Fonte principal | Fallback e limite |
| --- | --- | --- |
| Fabricante, modelo e versão da placa | WMI Win32_BaseBoard, derivado do SMBIOS | GetSystemFirmwareTable com RSMB, SMBIOS tipo 2, para preencher lacunas em uma associação compatível. Preferência por registro marcado como placa-mãe. Um único tipo 2 sem classificação específica pode servir em firmwares antigos. |
| Fabricante, versão e data do firmware | WMI Win32_BIOS | SMBIOS tipo 0 para campos faltantes. A data preserva o dia do firmware, inclusive quando o valor CIM usa meia-noite UTC. |
| Modo de inicialização e Secure Boot | GetFirmwareType e estado Secure Boot do Windows, exibidos no Sistema Operacional | O TXT inclui esses campos conforme os estados existentes. |
| Chipset | Win32_PnPEntity para dispositivos PCI presentes | Vendor ID, device ID e classe de funções corroborantes. Ausência e conflitos resultam em *Sem leitura*. Falhas técnicas preservam o estado disponível do provedor. |

WMI válido tem precedência. Os campos de identidade disponíveis precisam concordar com o registro SMBIOS para combinar fontes. A leitura filtra preenchimentos OEM, espaços excedentes e valores vazios. O texto válido conserva a grafia do fabricante. A revisão vem somente da versão do registro de placa. O campo pode representar uma revisão declarada pelo OEM e exige inspeção física quando o fabricante não a publica de forma inequívoca. A versão de firmware, o modelo comercial e a revisão PCI têm significados próprios. Número de série, UUID e etiqueta patrimonial ficam fora da projeção. [Win32_BaseBoard](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-baseboard) · [Win32_BIOS](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-bios) · [DMTF DSP0134](https://www.dmtf.org/standards/smbios) · [Windows GetSystemFirmwareTable](https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-getsystemfirmwaretable) · [Windows GetFirmwareType](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-getfirmwaretype)

### Chipsets

- Intel. O controlador PCH eSPI da classe PCI 0601 distingue os SKUs cobertos. É necessário encontrar o SMBus da classe 0C05 indicado pelo mesmo datasheet. A variante móvel integrada ao encapsulamento recebe o nome da família. A tabela contém fatos selecionados dos datasheets Intel 648364, 743835 e 691222. [Intel 600 desktop](https://edc.intel.com/output/DownloadPdfDocument?id=11798#page=22) · [Intel 700](https://cdrdv2-public.intel.com/743835/743835-004.pdf#page=23) · [Intel 600 on-package](https://edc.intel.com/content/www/us/en/design/ipla/software-development-platforms/client/platforms/alder-lake-mobile-p/intel-600-series-chipset-family-on-package-platform-controller-hub-pch-datash/device-and-revision-id/)
- AMD. As assinaturas exigem ponte PCIe 0604 e USB xHCI 0C0330. A combinação 1022:43F4 com 43F7, 43F9 ou 43FA identifica a família Promontory 21. 1022:43B4 com 43B9 identifica a família da série 300. Os fatos foram conferidos na fonte pci.ids de 2026-12-04, sob licença dupla GPL-2.0-or-later ou BSD-3-Clause. A confirmação de Promontory 21 inclui evidência da discussão upstream no kernel para os IDs USB. O WinCore usa assinaturas próprias e os valores factuais selecionados, sem distribuir o banco nem código Linux. Uma família comum a vários SKUs tem granularidade insuficiente para anunciar um SKU de varejo. [Projeto PCI IDs](https://pci-ids.ucw.cz/) · [Cabeçalho e dados pci.ids](https://github.com/pciutils/pciids/blob/master/pci.ids) · [Discussão upstream Linux](https://lkml.indiana.edu/hypermail/linux/kernel/2608.2/08225.html)

A seleção depende das funções enumeradas. Duplicatas de uma assinatura convergem para o mesmo resultado. Conflitos, resultados truncados, IDs desconhecidos, hardware virtualizado com funções genéricas e plataformas integradas sem uma assinatura prevista mantêm indicação localizada de leitura indisponível. A identidade de um convidado continua sendo a que seu firmware fornece. A associação PCI confirma as funções expostas ao Windows. Quando uma placa de expansão expõe a mesma família AMD e nenhuma assinatura conflitante aparece, o resultado continua limitado à família de silício encontrada. Para atualizar o mapeamento, conferir classe e IDs das funções em documentação rastreável, testar o par, o ID isolado, a divergência e a ausência em fixtures, e confirmar em máquina física quando acessível. O aplicativo consulta fontes locais e não atualiza a tabela em tempo de execução. [Formato dos IDs PCI](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/identifiers-for-pci-devices) · [Win32_PnPEntity](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-pnpentity)

A enumeração ocorre fora da interface e reaproveita o timeout por etapa do WMI. A infraestrutura cancela entre consultas e linhas. O timeout de enumeração limita a espera por resultados do provedor, sem garantir um prazo absoluto para abertura de uma conexão WMI nativa que deixou de responder. Uma falha ou restrição deixa os dados independentes disponíveis. A implementação usa as APIs do Windows com as permissões existentes. [Timeout no System.Management](https://learn.microsoft.com/en-us/dotnet/api/system.management.managementoptions.timeout?view=net-10.0-pp)

## Exportação

O botão fica imediatamente antes de Sensores e usa SaveFileDialog com WinCoreManager-Hardware.txt, filtro TXT e confirmação de sobrescrita. O botão fica indisponível durante o carregamento e a gravação. O snapshot e a cultura são fixados ao iniciar a ação. O texto é gerado em segundo plano e gravado em UTF-8 sem BOM. A gravação temporária fica no diretório de destino e o arquivo aparece no caminho escolhido somente após a escrita. O aplicativo informa sucesso após mover o arquivo, diferencia acesso negado de falha de gravação e preserva o destino anterior se a escrita ou substituição falhar. Cancelar fecha o diálogo sem gravação. [SaveFileDialog do WPF](https://learn.microsoft.com/en-us/dotnet/api/microsoft.win32.savefiledialog)

| Seção | Campos permitidos |
| --- | --- |
| Sistema Operacional | Nome do produto, edição, versão, build, arquiteturas, modo de inicialização e Secure Boot |
| Processador | Fabricante, modelo, arquitetura, núcleos, processadores lógicos, frequência base reportada e caches L2/L3 |
| Placa-mãe e BIOS/UEFI | Fabricante, modelo, versão da placa, chipset, fabricante da BIOS, versão e data |
| Placa de vídeo | Fabricante, modelo, memória dedicada, memória reportada pela NVIDIA e versão de driver |
| Memória | Totais instalado e utilizável, contagem e tipos, fabricante, part number comercial, capacidade, tipo e velocidade configurada por módulo |
| Armazenamento | Fabricante, modelo, capacidade, tipo, interface e firmware por unidade |
| Monitores | Código de fabricante, resolução da área de trabalho e taxa de atualização |

O TXT usa cabeçalhos e estados do idioma atual, com valores em bytes formatados pelo StorageSize decimal. A nota de unidades diferencia a capacidade calculada da nominal. Números de série e de licença, ativação, identidades internas, nomes de usuário e máquina, caminhos, volumes, rótulos de partição, endereços e metadados de origem ficam fora da lista permitida. Uma proteção adicional remove valores textuais com forma de caminho, UUID, endereço ou credencial rotulada. O destino é escolhido pelo usuário e a aplicação apenas grava o arquivo, sem compartilhamento, abertura automática ou telemetria.

## Máquina de referência

Coleta somente leitura no Intel Core i7-12700KF, GeForce RTX 3080 Ti e ASRock Z690 Pro RS. O TXT mostra 34,36 GB instalados em unidades decimais a partir dos bytes retornados pelo Windows. A capacidade nominal informada foi 32 GB. A coluna anterior foi reproduzida com as fontes e regras da Etapa 5, sem executar a versão antiga.

| Campo | Anterior | Etapa 6 | Fonte e confirmação | Limite |
| --- | --- | --- | --- | --- |
| Fabricante da placa | ASRock | ASRock | WMI/SMBIOS e projeção CIM do StellarHub | Informação publicada pelo firmware. |
| Modelo | Z690 Pro RS | Z690 Pro RS | WMI/SMBIOS e projeção CIM do StellarHub | Identificação comercial. |
| Revisão física | Sem leitura | Sem leitura | WMI e dados SMBIOS de fallback sem valor válido | Requer informação do fabricante ou inspeção física. |
| Chipset | Não suportado | Intel Z690 | 8086:7A84 eSPI e 8086:7AA3 SMBus presentes, com classes e par de funções especificados pela Intel | O caminho do StellarHub consultado não identifica esse campo. |
| Fabricante da BIOS | American Megatrends International, LLC. | American Megatrends International, LLC. | WMI/SMBIOS | A projeção consultada do StellarHub não lê o fabricante do firmware. |
| Versão da BIOS | 20.01 | 20.01 | WMI/SMBIOS, projeção CIM do StellarHub e catálogo ASRock | Versão instalada observada. |
| Data da BIOS | 30/09/2024 | 01/10/2024 | O calendário CIM/SMBIOS e o registro do Windows confirmam 01/10. A Etapa 5 convertia meia-noite UTC para 21h do dia anterior. | A data de publicação no catálogo ASRock é 04/10/2024. |

[Especificações oficiais da placa](https://www.asrock.com/mb/Intel/Z690%20Pro%20RS/) · [Histórico oficial da BIOS](https://www.asrock.com/mb/intel/Z690%20Pro%20RS/bios.html)

## Evidências

As capturas ficam em D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa6\capturas. Logs, TRX e relatórios TXT ficam em D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa6\validacao. A coleta de referência está em inventario-real-pt-BR.txt, com fontes em inventario-real-fontes.log e comparação em baseline-hardware.log e stellarhub-cim-comparacao.log. O TXT obtido pela interface portátil, inventario-real-portatil-ui.txt, ficou byte a byte igual ao da coleta somente leitura. Os arquivos com final *-inventario-sintetico.txt* foram produzidos pelo fluxo de exportação a partir de fixtures. As capturas usam dados sintéticos.

### Verificações e correções

| Verificação | Resultado |
| --- | --- |
| Testes direcionados, Release | 74 aprovados, zero falhas. etapa6-direcionados.trx. |
| Regressões relacionadas, Release | 392 aprovados, zero falhas. O total inclui os direcionados. etapa6-regressoes.trx. |
| Builds do aplicativo e do VisualHarness, Release com -warnaserror | Zero avisos e zero erros em ambos. build-app.log e build-harness.log. |
| VisualHarness | Oito combinações de idioma, tema e tamanho, 80 capturas finais e uma captura da apresentação inicial. Contraste do texto do botão de 14,05 a 14,85:1. Tab levou o foco de Exportar para Sensores. visual-matriz-final.log e logs por combinação. |
| Cópia portátil | Abertura e encerramento normal com código 0. Cancelamento, recusa e confirmação de sobrescrita validados no diálogo nativo. portatil-dialogo.log. |
| Evidências TXT e TRX | Arquivos TXT conferidos em UTF-8 sem BOM. Os TRX tiveram o nome da máquina anonimizado. verificacao-evidencias.log. |
| Graphify | Grafo local atualizado e consultado para os componentes da Etapa 6. graphify-etapa6.log e graphify-consulta-final.log. |

Executável Release em src/WinCoreManager/bin/Release/net10.0-windows/WinCoreManager.exe. A evidência binarios-release.sha256.txt registra os hashes do executável, da DLL e dos recursos EN-US. Nenhum pacote ou driver foi adicionado.

- Os testes da Etapa 6 cobrem ordem nos dois modos, normalização, fontes conflitantes, revisão, data, identificadores PCI e estados de falha. Fixtures distinguem desktop, notebook, OEM, AMD, VM e hardware sem PCH convencional. No TXT, verificam os dois idiomas, unidades decimais, várias instâncias, privacidade, cancelamento, destino bloqueado, acesso negado, snapshot e ausência de nova coleta. A primeira execução revelou um preenchimento OEM com ponto final e a normalização da extensão pelo diálogo WPF. Os dois casos foram corrigidos.
- As regressões incluem Meu Computador, Painel, Sensores, Benchmark, StorageSize, localização, temas e exportações existentes. A primeira execução sinalizou que a lista de consultas nativas aprovadas pelo teste precisava incluir GetSystemFirmwareTable. A lista passou a cobrir a API somente leitura especificada no escopo. O teste WPF de ordenação passou a aguardar o processamento do vínculo após a troca de modo para evitar uma leitura prematura.
- O VisualHarness exercita categoria, lista, placa completa e parcial, inventário carregando, múltiplas GPUs e unidades, navegação para Sensores e retorno, sucesso e falha de exportação. A inspeção inicial detectou uma quebra no título em janela mínima e textos em português na lista completa e no retorno da exportação em EN-US. O cabeçalho estreito passou a usar uma linha para as ações. A lista, o tooltip do chipset e as mensagens foram verificados pelos recursos do idioma atual.
- A cópia portátil foi aberta com settings.json e pasta Data próprios. O diálogo nativo preservou o arquivo Unicode descartável ao cancelar e ao recusar sobrescrita. Ao aceitar, gravou o TXT UTF-8 e a saída do processo foi 0. As tentativas iniciais selecionaram a janela de abertura ou o elemento de texto da navegação e não encontraram a janela de arquivo pelo método de automação inicial. Uma tentativa de encerramento antes de concluir a tela de abertura registrou uma exceção de WPF em App.RevealMainWindow. A verificação final esperou pela janela principal, acionou o rádio da navegação e usou os controles do diálogo nativo. O caminho de encerramento antecipado fica fora deste escopo. [Fluxo existente de abertura e saída](../src/WinCoreManager/App.xaml.cs)

A homologação em outras máquinas físicas fica na Etapa 9. As regressões desta etapa incluem o Benchmark sem executar medições ou estresse na máquina de referência. A suíte completa integra a auditoria da Etapa 9.
