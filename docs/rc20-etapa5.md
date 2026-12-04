# WinCore Manager 1.0.0-rc.20 — Etapa 5

## Desinstalador e Serviços

O Desinstalador mantém o botão Aplicativos do Windows e a entrada normal de Microsoft OneDrive no catálogo, sujeita aos mesmos mecanismos de inventário e classificação. O atalho exclusivo saiu da barra de ações. O filtro de apresentação de Serviços exclui `WbioSrvc` antes da busca, do agrupamento e das contagens exibidas. O catálogo técnico, a política de proteção e os controles de Windows Hello e Biometria do sistema foram preservados.

O diálogo de confirmação mantém Cancelar como ação padrão e por Escape. A área principal mostra o ícone do aplicativo, nome e versão disponíveis, fabricante, tipo de instalação, disponibilidade conhecida, efeitos e avisos. Detalhes técnicos começa recolhido e exibe o método, a linha de comando para MSI e executáveis, argumentos, GUID MSI, visão do Registro, chave, caminhos, identidade AppX e informação de elevação quando aplicáveis. Para AppX, exibe o cmdlet aplicável ao escopo e os pacotes aprovados. O script existente conserva as verificações de identidade e a resolução de bundles. O lote continua usando os mesmos planos aprovados, com informações de cada aplicativo e avisos em comum.

## Verificação de resíduos

1. Após o consentimento e antes de executar o desinstalador, o modelo conserva `InstalledProgram`, o local de instalação conhecido e, no escopo elegível, as identidades da pasta e do executável registrado. O Windows Installer pode fornecer um local de instalação ausente na entrada do Registro, quando o contexto exato do produto é conhecido.
2. O desinstalador oficial e o supervisor existentes decidem o resultado. Falha e cancelamento não disparam análise. Término incerto ou reinício necessário aparecem como verificação incompleta. Na presença de um delegado conhecido ativo, o recibo continua bloqueando mudanças de pacote até a reconciliação, mesmo com código zero do processo principal e desaparecimento da entrada ARP.
3. Após término confirmado, a verificação é somente leitura e admite cancelamento. Cada preparação ou verificação tem orçamento de cinco segundos. A leitura estrita do inventário de Registro e MSI tem limite de trabalho. A análise não enumera o disco. Examina o local declarado, um executável explicitamente registrado e até duas chaves exatas em `HKCU\Software`. Uma operação pendente de renomear ou apagar caminhos da instalação no próximo boot suspende a oferta de revisão.
4. A limpeza pós-desinstalação admite uma pasta de instalação por usuário registrada e vazia, um executável correspondente a um `DisplayIcon` explícito no local dedicado, ou uma folha do Registro que tenha apenas metadados de instalação. A folha requer código MSI exato ou referência ao local registrado do produto. Cada valor lido tem limite de 4 KiB e a folha tem limite de 16 valores. Chaves em ramos compartilhados, subchaves, dados pessoais, arquivos avulsos e coincidências de nome ficam fora da seleção automática. Caminhos relacionados a outro aplicativo e nomes semelhantes também impedem a oferta. A comparação considera o inventário anterior ao lote e o atual. A verificação de diretórios recusa pontos de nova análise e qualquer pasta com conteúdo como alvo recursivo.
5. O resultado sem candidatos elegíveis informa a conclusão e o escopo verificado. Acesso negado, metadados insuficientes, cancelamento, limite e estado incerto informam a limitação. Uma verificação parcial pode oferecer revisão de itens que tenham sido verificados independentemente. Se o inventário ou a ausência da instalação falhar, a lista fica indisponível.
6. Ao clicar em Revisar resíduos, o WinCore mantém só os itens ainda existentes e compatíveis com a identidade, a impressão digital ou a marca de escrita observadas. A revisão é aberta com itens desmarcados. Após confirmação explícita, a limpeza adquire atomicamente a mesma reserva de pacotes da Etapa 3, reconsulta o inventário e revalida a seleção. O executor existente usa quarentena, manifesto persistente, backup do Registro, mutação supervisionada e histórico SQLite. Uma pasta validada como vazia é conferida após o movimento e a operação tenta desfazer o movimento caso tenha aparecido conteúdo.

A revisão automática usa escopo mais restrito que a pesquisa avançada manual existente. A quarentena de máquina e as proteções de ProgramData seguem as políticas anteriores. Os avisos distinguem o que foi conferido de um resultado que ainda requer verificação. O bloqueio entre instâncias do WinCore usa a mesma autoridade do fluxo anterior. Instaladores iniciados por terceiros continuam sujeitos à arbitragem do Windows e às revalidações de inventário, caminhos e mudanças observáveis. O trabalho reaproveita o motor e as proteções já presentes, inclusive os componentes com atribuição ao BCUninstaller no repositório. Esta etapa não incorpora código externo. [Atribuições existentes](../NOTICE-BCUninstaller.md) · [Metadados nativos do Registro](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regqueryinfokeyw) · [Operações pendentes de arquivos](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-movefileexw)

## Localização

O rótulo composto era produzido pelo WinCore em `UninstallBatchRunner` com o valor-fonte `Falha`. A composição usa o recurso do idioma ativo e exibe `Falha` em PT-BR e `Failed` em EN-US. O resultado da verificação de resíduos também usa esse idioma para a frase e para a limitação. Linhas técnicas de stdout e stderr que chegam do executor são exibidas no texto original, inclusive espaços e linhas vazias. O histórico persistido mantém o esquema e a origem das mensagens.

## Verificação

O caso WinDirStat 2.9.3 é reproduzido com metadados equivalentes, diretórios descartáveis e Registro em memória. Também são usados executores simulados e processos de teste para cancelamento, concorrência, recibos e conclusão. A homologação com desinstaladores de terceiros, reinstalações iniciadas fora do WinCore e comportamento de serviços e UAC em máquinas reais continua na Etapa 9.

| Verificação | Evidência |
| --- | --- |
| Regressão direcionada em Release | 697 aprovados. Abrange Desinstalador, Serviços, resíduos, histórico, concorrência e recuperação. Inclui as três integrações de quarentena entre volumes. `etapa5-direcionados-final.trx`. |
| Reciclagem de pasta descartável | 1 aprovado em sessão de teste com área temporária no mesmo volume do staging. `etapa5-lixeira-final.trx`. |
| Reexecução da apresentação | 51 aprovados após os ajustes finais de confirmação, localização da cobertura e apresentação de AppX. `etapa5-apresentacao-entrega.trx`. |
| WinDirStat 2.9.3 | A entrada e o local de instalação desaparecem após a execução simulada. A análise retorna zero candidatos elegíveis nos locais verificados. O fluxo WPF valida que a revisão só abre se ainda houver item. |
| Builds | Aplicativo, VisualHarness e projeto de testes em Release com `-warnaserror`, com zero avisos e zero erros. `build-app-release.log`, `build-harness-release.log` e `build-testes-release.log`. |
| Inspeção visual | 96 capturas com `--rc20-uninstaller` em Dark/Light, PT-BR/EN-US e 840 × 420/1280 × 820 DIPs. Os 12 cenários por combinação cobrem confirmação, expansão, rolagem, nome longo, análise ativa ou incompleta, conclusão com e sem resíduos, revisão, log e Serviços. `visual-localizacao-entrega.log` e logs por combinação. |
| Cópia portátil | Janela aberta em 1280 × 820 pixels, diretório portátil de dados criado e encerramento normal com código 0. Os hashes do executável, DLL e recurso EN-US correspondem à saída Release. `smoke-portatil.log`. |

O build piloto detectou um `using` ausente. A primeira rodada de regressão encontrou uma expectativa em inglês divergente do recurso `Failed`, uma comparação sensível a maiúsculas no caminho temporário e a necessidade de usar o mesmo volume para o teste real da Lixeira. A reexecução usou a grafia nativa da pasta temporária em D, uma área descartável em C como segundo volume e o teste da Lixeira em C. O piloto visual expôs que o inventário simulado continuava mostrando o aplicativo removido. A fixture passou a retirar e repor o aplicativo entre os cenários. A inspeção em EN-US detectou tradução parcial da justificativa de cobertura. A matriz de entrega verifica a frase inteira no idioma ativo.

Os testes do Desinstalador e as capturas não alteram OneDrive, `WbioSrvc` ou instalações reais. A automação cobre foco, expansão, seleção, confirmação e cancelamento em WPF. A inspeção incluiu os estados da matriz em tema claro e escuro, quebra de linhas, dicas da ação de revisão e acesso aos detalhes por rolagem. A suíte integral permanece na Etapa 9.

O executável fica em `src/WinCoreManager/bin/Release/net10.0-windows/WinCoreManager.exe`. Evidências visuais em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa5\capturas` e logs e TRX em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa5\validacao`.

O Graphify atualizou o grafo local de código e confirmou os nós de análise, confirmação e apresentação de Serviços. O extrator indicou análise parcial de um trecho preexistente de `MemoryBenchmark.cs`. Essa limitação é do grafo. O build Release do aplicativo compilou o código com zero avisos e erros. `graphify-update-entrega.log` e `graphify-query-entrega.log`.

A política do ambiente rejeitou a remoção recursiva das áreas descartáveis da etapa. As áreas em `D:\Testes\temp\WinCoreManager\rc20-etapa5-8ae19f` e `C:\Users\sehen\AppData\Local\Temp\WinCoreManager-etapa5-8ae19f` foram preservadas. Os arquivos de evidência foram copiados para os caminhos acima. `limpeza-temporarios.log`.

## Componentes reaproveitados

- Inventário Win32 e MSI, classificação do catálogo, planejadores MSI/EXE/AppX e serviço compartilhado de ícones.
- Supervisor de processos, aquisição atômica do `WinGetInterruptionStore`, recibos, cancelamento e recuperação em Atualizações.
- Regras de segurança de caminhos e do Registro, diálogo de revisão, confirmação de remoção, quarentena com manifesto, backup e mutação protegida do Registro e histórico SQLite.
- Catálogo técnico de Serviços, recursos PT-BR/EN-US, temas WPF e VisualHarness.
