# RC.20 — Etapa 7 — Sensores: temperaturas e alertas

## Funcionalidades

- Na página Sensores, a cor do valor numérico de temperatura indica a condição atual: azul (muito baixa), cor normal do tema, âmbar (atenção) e vermelho (muito elevada). Frequência, utilização, potência, tensão e ventoinhas ficam como antes.
- A condição também aparece em texto ao lado do valor e no tooltip. A cor não é o único canal.
- Uma leitura muito elevada abre um alerta do componente, com ícone no valor, no resumo da CPU e na lista *Alertas de temperatura desta sessão*, com pico, horário do pico, temperatura atual, sensores afetados e orientação específica em PT-BR e EN-US.
- O alerta permanece até o aplicativo ser encerrado. Não há botão para limpar, persistência em disco nem ação automática no Windows ou no hardware.

Painel, Meu Computador, Benchmark e demais páginas não mudaram de aparência. A linha compacta de discos do Painel e de Meu Computador usa outro modelo visual.

## Arquitetura e reaproveitamento

| Peça | Papel |
| --- | --- |
| `Services/Hardware/ThermalPolicy.cs` (novo) | Política determinística (`ThermalPolicy`), descritor do sensor (`ThermalSensor`), estado por leitura (`ThermalState`), alerta por componente (`ThermalAlert`) e memória da sessão (`ThermalSession`). Sem dependência de WPF. |
| Provedores existentes | Anexam `ThermalSensor` à leitura que já produziam: LibreHardwareMonitor elevado, SensorHost, NVML, armazenamento e cartão de saúde dos discos. |
| `SensorPanelViewModel` | Anota cada amostra recebida do `SensorScheduler`. Os valores originais não são alterados. |
| `DiskHealthViewModel` | Classifica a amostra que o cartão já exibe, na mesma identidade de sensor. |
| `SensorPanel.xaml`, `DiskHealthCard.xaml` | Estilos locais com os pincéis de tema existentes (`AccentTextBrush`, `TextPrimaryBrush`, `WarningBrush`, `DangerTextBrush`). Nenhum token novo. |

Não há segunda coleta, driver novo, mudança no SensorHost nem no protocolo. A frequência de atualização, o cancelamento e o ciclo de vida dos provedores são os mesmos. Duas consultas somente leitura foram acrescentadas dentro das sessões existentes: `nvmlDeviceGetTemperatureThreshold` na abertura da sessão NVML e os parâmetros `TjMax` que o LibreHardwareMonitor já expõe. Os limites do disco vêm de bytes do descritor de temperatura que já era lido.

## Matriz de classificação

Em todas as linhas: *muito baixa* abaixo de 20 °C; *atenção* a partir de 10 °C abaixo do limite *muito elevada*; valores válidos de 0 (exclusive) a 125 °C.

| Sensor | Limite *muito elevada* | Sem o dado do hardware |
| --- | --- | --- |
| CPU Package, Core (Tctl/Tdie), Core (Tdie) | menor entre 90 °C e TjMax − 5 | 90 °C |
| Núcleos de CPU | menor entre 90 °C e TjMax − 5 | 90 °C |
| GPU NVIDIA (temperatura da GPU) | máximo de operação (NVML) − 3; ou *slowdown* − 5 | 90 °C |
| Disco, temperatura composta, NVMe e SATA SSD | aviso declarado pela unidade; ou crítico declarado − 5 | 70 °C |
| HDD | aviso declarado pela unidade; ou crítico declarado − 5 | 60 °C |
| Disco de tipo desconhecido | somente limite declarado | sem classificação |
| Sensores adicionais de disco (índice 1 em diante) | sem classificação | |
| Canais de placa-mãe | sem classificação | |
| Qualquer outra temperatura | sem classificação | |

Os 90 °C da CPU são o alerta preventivo do WinCore pedido pelo proprietário. Não representam dano, falha nem o limite oficial de qualquer processador. Há processadores com TjMax de 100 °C e outros especificados até 95 °C (Ryzen 7 7700X); ambos aparecem em vermelho a 90 °C por política do aplicativo. Quando o TjMax lido deixa menos de 5 °C de folga, o alerta é antecipado.

GPU Hotspot e memória de vídeo: nenhum provedor atual fornece essas leituras (a NVML pública usada entrega a temperatura da GPU). Se uma temperatura sem descritor aparecer, fica neutra. Os canais de placa-mãe continuam em detalhes técnicos como não verificados. Temperaturas relativas (*Distance to TjMax*) e Tctl com *offset* já são descartados pelos provedores.

Os sensores adicionais de NVMe ficam neutros porque o limite composto não se aplica a eles.

### Estabilidade e leituras indisponíveis

- A faixa sobe na hora. Só desce quando o valor recua 2 °C abaixo do limite. O alerta é aberto apenas por um valor que atinge o limite, nunca pela histerese.
- Leitura ausente, com erro, restrita, zero, negativa, acima de 125 °C, não numérica ou com mais de 2 minutos não é classificada e não alerta. A leitura de disco é periódica (45 s), por isso a margem.
- Temperatura sem classificação mantém a cor normal e informa a indisponibilidade no tooltip.

## Alertas e sessão

- Um alerta por componente, com a lista dos sensores que atingiram o limite. O pico e o horário são os do sensor mais quente; a temperatura atual é a desse mesmo sensor.
- Identidade: CPU pelo identificador do LibreHardwareMonitor (igual nas duas fontes) e nome do sensor; GPU pelo identificador do adaptador; disco por um código em memória derivado do número de série (o número de série não é guardado), com o número da unidade como reserva.
- `ThermalSession` é um singleton do aplicativo, mantido só em memória. Sobrevive a navegação, atualização, troca de tema e idioma, pausa, recriação da página e do ViewModel e reinício da coleta. Um novo processo começa vazio.
- Com a temperatura normalizada, o valor volta à cor normal, o ícone fica âmbar e o texto diz que a temperatura elevada ocorreu antes. Pausa ou interrupção mostra *sem leitura* na temperatura atual e mantém o pico.
- A detecção acompanha o monitoramento existente: com a janela inativa ou minimizada ele pausa (salvo durante o Benchmark), e picos nesse intervalo não são vistos.
- O cartão de saúde dos discos é uma amostra sob demanda: a cor dele corresponde ao valor e ao horário de coleta que ele mostra, e o ícone é o do momento em que foi carregado.

## Segurança térmica preservada

`StressTest`, `BenchmarkTelemetry`, os limites de interrupção, a metodologia WCS-1 e os testes de estresse de CPU e GPU não foram alterados. A classificação da interface não participa de nenhuma decisão de segurança.

## Acessibilidade

- Ícones com nome e texto de ajuda acessíveis; o cursor não muda, pois não são clicáveis.
- O resumo da CPU, a lista de alertas e as linhas dos cartões de sensores são elementos estáveis, focáveis por teclado e com tooltip. A correção complementar da Etapa 8 mantém as linhas entre amostras e o foco onde estava.
- Contraste medido sobre o fundo do cartão: Dark de 7,64 a 15,94:1; Light de 6,39 a 16,54:1. Em alto contraste as cores seguem o sistema e o texto da condição permanece.
- O tooltip do valor de temperatura passou a mostrar a condição; a origem e o horário da amostra passaram para o tooltip do rótulo.

## Correção complementar da Etapa 8 — foco nas linhas dos cartões

As linhas dos cartões eram recriadas a cada amostra: `Groups` era uma lista imutável substituída a cada leitura, e cada `DataTemplate` (com o ícone focável) nascia e morria junto. Por isso o foco do teclado não se mantinha.

A correção é só de apresentação. `SensorPanelViewModel` continua recebendo a mesma amostra do `SensorScheduler` e a mesma classificação de `ThermalSession`; em paralelo, publica `Rows`, uma coleção de `SensorGroupRow`/`SensorRow` que é **atualizada no lugar** (mesmo padrão já usado em `ThermalAlert`): a linha é localizada pela identidade do sensor (identificador do componente, rótulo e unidade, com a ocorrência para rótulos repetidos) e apenas `Reading` muda. Grupos e linhas que deixam de existir saem, os que chegam entram, e a ordem acompanha a amostra. O `ItemsControl` não recria os controles das linhas que continuam.

Preservados: identidade dos sensores, frequência de atualização, classificação térmica, alertas da sessão com pico e horário, tooltips, tema, idioma, responsividade, ciclo de vida do agendador e as proteções do `SensorHost`. A coleta não é pausada e nenhum foco do sistema operacional é forçado.

O ícone de alerta da linha passou a ser parada de Tab (`Focusable` e `KeyboardNavigation.IsTabStop`), o que só é seguro porque o controle não é mais recriado. Quando o sensor desaparece, o foco vai para o próximo ícone de alerta visível na mesma ordem do teclado e, sem nenhum, para o botão de pausa — sempre com a janela em primeiro plano; com a janela inativa, o foco não é movido.

Testes direcionados em `SensorFocusTests`: mesmo sensor mantém a mesma linha, o mesmo cartão e o mesmo ícone entre 94 °C, 96 °C e 55 °C, com o texto do tooltip acompanhando a condição; o foco permanece no ícone durante atualizações sucessivas; e, com o sensor removido, o foco vai para o alerta restante. As asserções de foco só rodam quando a janela de teste recebe o foco de teclado; a preservação estrutural é verificada sempre.

## Fontes técnicas

| Assunto | Fonte |
| --- | --- |
| Limites de temperatura declarados pelo disco | [STORAGE_TEMPERATURE_DATA_DESCRIPTOR](https://learn.microsoft.com/en-us/windows/win32/api/winioctl/ns-winioctl-storage_temperature_data_descriptor) · [STORAGE_TEMPERATURE_INFO](https://learn.microsoft.com/en-us/windows/win32/api/winioctl/ns-winioctl-storage_temperature_info) |
| Limites da GPU | [NVML Device Queries](https://docs.nvidia.com/deploy/nvml-api/group__nvmlDeviceQueries.html) · [enum, arquivo R515](https://docs.nvidia.com/deploy/archive/R515/nvml-api/group__nvmlDeviceEnumvs.html) (SLOWDOWN = 1, GPU_MAX = 3). Em Ada e posteriores a NVIDIA recomenda outra API para esses limites; sem resposta, vale o padrão de 90 °C. |
| GPU da máquina de referência | `nvidia-smi -q -d TEMPERATURE`: máximo de operação 93 °C, *slowdown* 95 °C, desligamento 98 °C, alvo 83 °C. A página de especificações da NVIDIA para a placa traz o mesmo máximo. |
| CPU | Ficha oficial Intel do processador de referência (TjMax 100 °C). [AMD Ryzen 7 7700X](https://www.amd.com/en/products/processors/desktops/ryzen/7000-series/amd-ryzen-7-7700x.html): 95 °C. Intel e AMD conferidos pelo resultado de busca, sem leitura direta da página. |
| SSD (padrão 70 °C) | [Samsung 990 PRO, folha de dados](https://download.semiconductor.samsung.com/resources/data-sheet/Samsung_NVMe_SSD_990_PRO_with_Heatsink_Datasheet_Rev_2.0_10129695053410.pdf): operação de 0 a 70 °C por SMART. |
| HDD (padrão 60 °C) | Manuais Seagate BarraCuda citam operação de 0 a 60 °C; confirmado apenas por espelhos de terceiros, pois a página oficial não abriu. |

Os limiares de 20 °C, a folga de 10 °C para *atenção*, os recuos de 3 e 5 °C e a histerese de 2 °C são escolhas do WinCore, sem origem em fabricante. Os padrões de disco e GPU são reservas conservadoras, não limites do modelo instalado.

## Coleta real na máquina de referência

Somente leitura, processo sem elevação, uso normal (`coleta-real-sensores.log`).

| Leitura | Valor | Atenção / muito elevada | Condição |
| --- | --- | --- | --- |
| CPU Package | acesso restrito | | sem classificação |
| GPU (NVML) | 57 °C (`nvidia-smi`: 57 °C) | 80 / 90 | normal |
| Disco, descritor com aviso 60 | 39 °C | 50 / 60 | normal |
| Disco, ATA SCT | 37 °C | 60 / 70 | normal |
| Disco, ATA SCT | 32 °C | 60 / 70 | normal |
| Disco, aviso 84 e crítico 89 | 48 °C | 74 / 84 | normal |

Nenhum alerta. A temperatura real da CPU e a leitura de TjMax exigem sessão elevada e não foram verificadas no hardware; a política foi testada com provedores simulados.

## Testes e evidências

Evidências em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa7` (`capturas` e `validacao`). Todas as temperaturas críticas vieram de fixtures; nada aqueceu o hardware.

| Verificação | Resultado |
| --- | --- |
| Direcionados, Release | 64 aprovados. `etapa7-direcionados.trx`. |
| Correção complementar do foco, Release (Etapa 8) | `SensorFocusTests`: 3 aprovados. |
| Regressões relacionadas, Release, em série | 596 aprovados e 1 falha em 597. `etapa7-regressoes.trx`; classes em `classes-regressao.txt`. |
| Falha restante | `Queue_tail_survives_an_abrupt_exit_between_two_attempts_and_resumes_after_review` (fila do WinGet). Reproduzida de forma idêntica no commit da Etapa 6, e43ac4: `baseline-e443ac4-fila.log`. Fora do escopo, pendente para a Etapa 9. |
| Builds do aplicativo, VisualHarness e testes, `-warnaserror` | Zero avisos e zero erros. |
| VisualHarness | Oito combinações de idioma, tema e tamanho (1280×820 e 840×420), com código 0: nova sessão, faixas, CPU a 94 °C, alertas múltiplos, normalização, sensor indisponível, Painel, retorno, troca de idioma e tema e saúde dos discos. `visual-matriz.log`. |
| Tooltips por teclado | Abertos e capturados em Dark PT-BR (padrão e mínima), Dark EN-US (padrão) e Light PT-BR (mínima). Nas demais combinações o harness não obteve o primeiro plano e registrou *não verificado*. |
| Cópia portátil | Abertura e encerramento normal com código 0. `portatil.log`. |
| Graphify | Grafo local atualizado. |

Falhas intermediárias, corrigidas e repetidas: campo do `HardwareViewModel` sem atribuição e nome errado do método de idioma no teste (erros de build); tooltip por teclado que não abria com tecla simulada (o harness passou a enviar um Shift real com a própria janela em primeiro plano) e que depois falhava sem primeiro plano (passou a registrar como não verificado). O comando `ctx_execute` do context-mode falhou por versão de esquema do banco; os testes rodaram pelo terminal.

O tooltip com o mouse usa o comportamento padrão do WPF e não foi automatizado.

## Pendências para a Etapa 9

- Coleta elevada na máquina de referência (CPU Package, núcleos e TjMax) e conferência visual no aplicativo real, incluindo tooltip com o mouse.
- Outras plataformas: AMD, notebooks, várias GPUs físicas, GPUs Ada ou posteriores.
- GPUs AMD e Intel, Hotspot e VRAM seguem sem provedor de temperatura.
- Falha preexistente do teste da fila do WinGet.
- Exceção de encerramento durante a tela de abertura registrada na Etapa 6: não tratada.
