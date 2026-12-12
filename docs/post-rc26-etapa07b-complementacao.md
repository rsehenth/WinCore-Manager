# Complementação 07B — execução e recuperação de máquina

A complementação implementa quarentena local de chaves folha de configuração quando a hive rejeita KTM e uma nova investigação elevada para aplicativos já desinstalados. A qualificação de máquina com UAC real permanece aberta. O código do candidato vem de `e4c13ddc51349206ee5e7996b5cceb9bbc660f4d`, mantém a versão declarada `1.0.0-rc.26` e não altera a publicação da RC.26.

## Revisão da arquitetura

A instância elevada existente preserva a separação entre o diário do perfil e o diário de máquina. O processo elevado refaz a investigação de propriedade e verifica a evidência no armazenamento protegido. O atestado exige snapshot de máquina, SID da sessão, versão e prazo válidos e igualdade do digest registrado. A interface verifica o atestado uma vez por revisão. O executor volta a validá-lo antes de gravar e imediatamente antes de mutar.

A origem do código é uma condição adicional da 07B. O executor elevado exige a mesma conta do desktop e uma cópia do portátil com apphost, DLLs, configuração de dependências e diretórios de código sob controle de Administradores ou SYSTEM, com ACL e caminhos verificados. O diretório de dados portátil permanece separado dos caminhos de dependência. Isso reduz a exposição a troca de código ao lado do apphost. A verificação gerenciada ocorre após a inicialização do processo. O lançamento elevado ainda depende da origem previamente verificada do portátil, de uma sessão confiável e do ambiente de carregamento. O pacote de laboratório é sem assinatura. A verificação da 07B não transforma o UAC genérico em um mecanismo de autenticidade para todas as rotas existentes.

A solução conserva o formato portátil e reaproveita o armazenamento elevado da 07B. Um serviço, broker ou instalador traria outra fronteira de IPC para um caso que pode usar consentimento local e revalidação no processo existente. Administrator Protection usa um perfil e SID administrativo isolados. A recusa por SID continua necessária para o material de outra conta. A qualificação da continuidade de sessão nesse modo cabe à matriz de privilégio da Etapa 10. [Documentação do Administrator Protection](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/administrator-protection)

## Registro com e sem KTM

O Win32 6801 é `ERROR_RM_NOT_ACTIVE`. O gerenciador de recursos da hive não oferece apoio à transação naquele momento. A sonda anterior retornou 6801 em HKCU e HKLM. A sessão atual obteve 0 em leituras transacionadas nas duas hives reais e confirmou commit de fixtures de HKCU nos testes seletivos existentes. A hive de aplicação descartável que representa HKLM continuou retornando 6801. A causa da transição de estado nas hives reais não foi determinada. As configurações do Windows permaneceram intactas. [Códigos Win32 6000–8199](https://learn.microsoft.com/en-us/windows/win32/debug/system-error-codes--6000-8199-)

- **KTM ativo.** A remoção seletiva preserva a transação. O verificador mantém hive física, visão, SID, carimbo e impressão do objeto. A rota HKLM verifica também se a cadeia de chaves está sob controle administrativo.
- **KTM indisponível.** Uma chave folha exclusiva e verificada de configuração sob SOFTWARE pode ser renomeada pelo handle da própria chave para `WinCoreQuarantine-<ID>` sob o mesmo pai. O diário registra primeiro o modo, o SID, a identidade física e o SHA-256 do backup persistente. O backup contém os valores nativos aceitos pela revisão, incluindo valor padrão e REG_EXPAND_SZ, e o descritor de segurança. O movimento preserva a própria chave. A verificação posterior confirma a identidade física do handle, os bytes, os tipos, a ACL e a ausência do nome anterior. [RegRenameKey](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regrenamekey)
- **Concorrência e interrupção.** Alterações observadas depois do backup e antes da renomeação impedem o movimento. Se houver alteração depois do movimento, a operação fica inconclusiva e preserva a chave quarentenada e o backup. O Windows impede a renomeação sobre um destino existente. Na retomada, o executor reconhece um recibo durável anterior à renomeação e só recupera a chave quando a cópia quarentenada corresponde ao backup e o destino permanece ausente. Se houver alteração, substituição do destino ou prova insuficiente, o executor conserva os dados e informa o conflito ou a falha.
- **Valor avulso.** A leitura e exclusão são operações separadas. `RegDeleteValue` e `RegSetValueEx` não fazem troca condicional, e uma notificação não fecha a janela da corrida. O fallback do módulo Inicializar ajudou a identificar os limites, mas sua estratégia direta não foi usada para valores de resíduos. Esses valores exigem KTM para remoção e recuperação transacionadas. [Funções do Registro](https://learn.microsoft.com/en-us/windows/win32/sysinfo/registry-functions)
- **Árvores e outras classes.** A rota alternativa recusa chaves com filhos, classes, associações e outras fontes fora da configuração do produto. O nome quarentenado permanece no pai, portanto aplicações que enumeram as chaves ainda podem vê-lo. O backup integral ou a importação por `.reg` não fornece restauração condicional e poderia sobrescrever dados mais recentes. A rota alternativa também não recria chaves removidas anteriormente pela rota transacional enquanto KTM estiver indisponível.
- **Limite da prova.** A renomeação é individual e sem substituição. Outras operações do Registro não participam de uma transação. Um escritor com handle aberto pode alterar a chave. Comparações de bytes, tipos, ACL, carimbos e identidade detectam as divergências observáveis. O programa relata o estado observado ao terminar a verificação.

## Aplicativo já desinstalado

A partir do Histórico, abra o snapshot disponível na sessão elevada e confirme a nova análise. O caminho manual do Histórico também aceita um nome e uma pasta de instalação, inclusive sem snapshot. O snapshot anterior fornece pistas para o nome, a versão, o editor e os locais. O processo elevado exige um executável assinado remanescente em pasta dedicada de Program Files ou Program Files (x86), informações verificáveis de produto e editor e referência correspondente em App Paths protegido de HKLM. A leitura considera as duas visões e recusa referências conflitantes. O inventário atual, o registro conhecido nas duas visões, as raízes e as referências a componentes compartilhados participam da análise.

O processo gera um snapshot novo a partir dos objetos lidos agora. A revisão só aceita o executável ancorado e as referências exclusivas de software em HKLM que apontem a ele. O atestado passa pelo armazenamento protegido. A janela exige confirmação de remoção após a autorização para investigar. A revalidação pode bloquear outros itens do mesmo lote se o executável que sustentava a prova já tiver sido removido. Os itens sem âncora suficiente continuam protegidos. Esta modalidade ainda é limitada a vínculos Win32 comprováveis e não garante recuperar casos sem binário assinado, sem App Paths correspondente ou de produtos MSI históricos. Nenhum resíduo real de vMix foi manipulado.

## Pendências e responsáveis

| Tema | Estado |
| --- | --- |
| Máquina em outros volumes | A interface indica incompatibilidade quando a quarentena e o arquivo estão em volumes distintos. Mover por handle no mesmo volume preserva identidade, streams e ACL. A 07C deve definir estratégia equivalente para arquivos em outro volume e diretórios não vazios. |
| ARP órfã em HKLM | Protegida. A Etapa 08 deve comprová-la por produto e visão em cenário de inventário incompleto. Usar a própria entrada como prova de que ela é órfã seria circular. |
| Administrator Protection | A recusa de SID divergente continua ativa. Qualificação nativa e método de continuidade entre contas fazem parte da Etapa 10. |
| Backups de máquina | Os atestados têm sete dias. Backups e recibos são preservados para recuperação. O descarte explícito e a gestão de capacidade ficam na Etapa 09. A limpeza deverá distinguir recibos recuperados, pendentes e inconclusivos. |
| Cache | Uma validação do atestado por revisão, sem cache persistente. Nova validação ao executar e logo antes da mutação. |

Use o [protocolo de homologação](post-rc26-etapa07b-homologacao.md) em uma VM descartável. O Hyper-V deste host negou autorização para enumerar VMs. A aprovação final ainda precisa de aceite e recusa de UAC real, escrita e recuperação em HKLM e Program Files reais, criação elevada do armazenamento, e commit de HKLM. A modalidade histórica nativa também requer um aplicativo descartável com assinatura verificável. A fixture histórica injeta o resultado de Authenticode e da leitura protegida de App Paths, executa a investigação e usa arquivos reais descartáveis para quarentena e recuperação. Isso comprova o encadeamento e os bloqueios, com essas duas verificações de origem ainda pendentes no ambiente elevado real.


## Qualificação automatizada

| Verificação | Aprovados / total | Reprovados | Ignorados | Evidência |
| --- | ---: | ---: | ---: | --- |
| Casos novos, incluindo KTM indisponível e análise histórica | 8 / 8 | 0 | 0 | `focused.trx` |
| 07A, 07B e localização | 76 / 78 | 2 | 0 | `directed-qualified.trx` |
| Regressão principal, incluindo Etapas 02 a 06, quarentena e volumes C: e D: em NTFS | 660 / 662 | 2 | 0 | `regression-serial.trx` |
| Controles direcionados de commit e conflito em HKCU | 2 / 2 | 0 | 0 | `ktm-available.trx` |
| WPF | 15 / 15 | 0 | 0 | `wpf-qualified.trx` |
| NebulaFeaturesHarness.Tests | 54 / 54 | 0 | 0 | `nebula-tests.trx` |

As duas reprovações finais são `MachineRegistryValueAndLeafUseThePhysicalRedirectedKeyAndRestoreWithoutOverwriting` e `MachineRegistryInterruptionAfterCommitKeepsBackupWithoutAuthorizingRestore`. Ambos exigem transacionar um valor avulso na hive de aplicação. Essa hive retorna 6801. O primeiro caso confirma a quarentena da folha e a preservação do valor, e continua reprovado por exigir sucesso da transação do valor. O segundo não chega à interrupção pós-commit porque a transação não inicia. Os testes originais continuaram na matriz, com as mesmas expectativas. `baseline-directed.trx` comprova as duas falhas antes da complementação.

As rodadas intermediárias também registraram falhas de descoberta da raiz de fontes para localização com artefatos fora do repositório, diferença de caixa no caminho TEMP e falhas WPF sob carga. O caminho dos artefatos foi ajustado, usou-se a grafia física do TEMP e a execução serial sem build concorrente eliminou essas reprovações. Os logs e TRX intermediários permanecem na pasta de evidências.

As quatro builds Release independentes rodaram com `-warnaserror --no-incremental`, sem avisos ou erros. A rodada cobriu a solução, VisualHarness, PortableReleaseVerifier e NebulaFeaturesHarness.Tests. O Graphify foi atualizado para 20.105 nós e 64.636 arestas. O extrator apontou uma região preexistente em `MemoryBenchmark.cs`.

## Portátil de laboratório

- Evidências em `D:\Testes\WinCoreManager-Evidence\post-rc26\07b-complementacao`.
- ZIP em `package-final/WinCoreManager-1.0.0-rc.26-win-x64-portable.zip` e cópia extraída em `portable-win-x64-final`.
- Procedência validada por `Test-ReleaseChecksums.ps1` no modo `UnsignedCandidate`. Manifesto interno com 311 entradas verificadas.
- Smoke automatizado em PT-BR e EN-US. Abertura a 1280 × 820 e navegação localizada, fechamento por WM_CLOSE com código 0, SQLite `quick_check = ok` e zero processos residuais.
- SHA-256 do EXE `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E`.
- SHA-256 da DLL `918F93AD09A15FBF2B90657C2F54EE477B46F0FA949FA3766F155F4828A161C9`.

## Parecer

A complementação pode seguir para qualificação nativa em ambiente isolado. A 07B permanece aberta para aprovação final. A rodada nativa deve fechar os cenários de privilégio e o commit transacional de HKLM. Depois, retomar a 07C com o escopo de diretórios e volumes acima. GPT 6.2 Sol, Extra High, é o modelo recomendado para a rodada técnica e a revisão da 07C.
