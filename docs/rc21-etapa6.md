# RC.21 — Etapa 6: ampliação da Manutenção

A Manutenção apresenta, após Flush DNS, Remoção de Software Mal-Intencionado e Diagnóstico de Memória do Windows. Os dois cartões usam os arquivos `mrt.png` e `mem.png` fornecidos pelo proprietário, incorporados como recursos locais sem modificar os originais. A origem anterior e os direitos de redistribuição não foram informados; o fornecimento não comprova autorização dos titulares. A indicação informativa do WinPE permanece abaixo dos cartões. As ferramentas anteriores e o Reparo Completo conservam seus comandos.

## Lançamento e privilégios

Os únicos nomes aceitos são `mrt.exe` e `mdsched.exe`. O diretório Windows é obtido do sistema; a resolução usa `System32` para processo nativo e `Sysnative` em processo de 32 bits sobre Windows de 64 bits. Não usa PATH nem diretório portátil para escolher o executável. O shell do Windows abre a interface gráfica sem argumentos, com a identidade da sessão corrente; se o executável solicitar elevação, o UAC decide. Não há download, análise silenciosa, reinicialização automática ou alteração do BCD. Arquivo ausente, acesso negado, cancelamento do UAC e falha de abertura recebem mensagens específicas.

## Concorrência e reinicialização

Antes do lançamento são verificadas alterações de pacotes e o atualizador; para memória também são verificados o gate de manutenção e operações locais críticas. O gate de servicing é adquirido primeiro para o diagnóstico de memória; ambas as ferramentas adquirem o `BatchLease` existente, que verifica o recibo e exclui alterações de pacotes concorrentes. Sem armazenamento de recibos, a abertura é recusada. O estado do atualizador e operações locais é verificado novamente após a reserva, antes do lançamento. Enquanto a observação permanece ativa, o estado de Manutenção ocupada impede o atualizador de prosseguir e as reservas impedem alterações conflitantes que usam os mesmos mecanismos.

O processo iniciado é observado por até dois minutos, ou até sua saída ou encerramento autorizado do WinCore. Encerrar a observação não encerra a ferramenta nativa. O processo inicial pode não representar toda a vida da interface ou de processos delegados; o limite temporal evita uma reserva indefinida. Depois da liberação, operações novas podem iniciar mesmo que uma interface externa ainda esteja aberta. Operações locais que não participam dos mecanismos compartilhados também não ficam todas bloqueadas após o lançamento. O Windows e outros processos podem reiniciar o computador fora do controle do WinCore. Essas proteções reduzem conflitos, mas não garantem impedir reinicializações externas; o usuário deve salvar seu trabalho e aguardar operações críticas antes de escolher reiniciar.

## Registro e Resumo

O histórico registra a abertura como resultado de diagnóstico desconhecido, usando o estado existente de observação interrompida, sem código de saída. Cancelamento e falhas recebem estados distintos. O Resumo diz que a ferramenta foi aberta e que o resultado não foi recebido; encerramento do processo não prova saúde da memória nem ausência de malware. A falha de gravação do histórico é comunicada no Registro.

## Indicação externa

WinPE 11-10-8 Sergei Strelec é apresentado como ferramenta externa de terceiros, não integrada, não oficial da Microsoft e sem vínculo declarado, que requer mídia inicializável. Nenhum link ou download é ativado. A página registrada no planejamento é https://sergeistrelec.name/ e o endereço solicitado pelo proprietário é https://filecr.com/windows/winpe-sergei-strelec/?id=656318016000. A página apresentada como pessoal pelo autor afirma que os direitos pertencem aos respectivos titulares; isso não comprova direitos de redistribuição nem segurança da distribuição. A autenticidade independente do domínio não foi estabelecida e o endereço FileCR não pôde ser inspecionado pela pesquisa anterior. A decisão sobre link público permanece com o proprietário. Nenhuma ISO é incorporada ou executada.

## Verificação e limites

As regressões direcionadas usam processos e falhas simulados; não executam MRT nem Diagnóstico de Memória. As capturas do VisualHarness abrangem PT-BR e EN-US, Dark e Light, 840 × 420 e 1280 × 820. Evidências em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.21-etapa6`. A homologação com UAC real, navegação real por teclado e DPI elevado pertence ao proprietário. A suíte completa permanece na Etapa 7.

A execução direcionada registrou 94 aprovações, nenhuma falha e nenhum teste ignorado, incluindo cancelamento e acesso negado simulados, gate, reserva, recibo e rechecagem do atualizador. Solução, VisualHarness e PortableReleaseVerifier compilaram em Release com `-warnaserror`, sem avisos nem erros. Uma primeira execução da nova fixture de recibos identificou a aceitação sem armazenamento; foi corrigida para recusar a abertura e a regressão passou. O Graphify atualizou o grafo de código e manteve o aviso anterior de extração em `MemoryBenchmark.cs`.
