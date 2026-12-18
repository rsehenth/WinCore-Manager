# Privacidade e serviços — matriz de homologação

> Documento técnico vigente consolidado na limpeza documental da 1.1.3 a partir do registro original da RC.18. A página histórica em `docs/rc18-privacy-services.md` permanece como redirecionamento curto para preservar links e âncoras de notas de release e do changelog. O conteúdo histórico integral original está preservado no arquivo externo da limpeza.

## Causa raiz dos bloqueios

1. `WindowsPrivacyPlatform.PolicyWritesValidated` era fixo em `false` e bloqueava aplicar e restaurar nas sete opções, em qualquer computador. Foi removido. A decisão agora é tomada por opção (`WindowsPrivacyPlatform.Authorize`).
2. `ManagementEvidence` tratava qualquer retorno diferente de zero de `NetGetAadJoinInformation` como falha. Em um computador sem Entra ID, a função devolve `S_FALSE` (1), que é um código de sucesso, com ponteiro nulo. Por isso a autoridade ficava `Unknown` em computadores pessoais. Isso bloqueava a privacidade e também o controle de apps em segundo plano do PR #19, que usa a mesma sonda. Agora somente HRESULT negativo (`FAILED`) conta como falha.
3. Uma conta corporativa apenas registrada no Windows (workplace join, `DSREG_JOIN_TYPE = 2`) era tratada como dispositivo gerenciado. Ela não dá à organização autoridade de política sobre o dispositivo. Ingresso no Entra (`1`), domínio e MDM continuam indicando gerenciamento organizacional, e um tipo de ingresso desconhecido resulta em autoridade desconhecida.

## Decisão por opção (privacidade)

Antes de oferecer a alteração e outra vez imediatamente antes da gravação (`CompareExchange` → `CanWrite`), o WinCore verifica:

| Condição | Resultado |
|---|---|
| Domínio, Entra ID (dispositivo) ou MDM detectado | Gerenciado externamente: somente leitura |
| Sonda de domínio, Entra ou MDM falhou | Bloqueado por evidência insuficiente |
| Política MDM da própria opção em `PolicyManager\current\{device,SID}\<Área>` (valor ou `_ProviderSet`) | Gerenciado externamente para essa opção |
| Falha ao ler o PolicyManager | Bloqueado por evidência insuficiente |
| Valor já presente na chave de políticas, sem backup do WinCore | Política externa (local ou de domínio): somente leitura |
| Edição sem suporte à política | Indisponível nesta versão do Windows |
| Sessão sem elevação ou conta diferente da área de trabalho | Requer administrador ou a mesma conta |

Nenhuma precedência entre GPO e MDM é presumida: qualquer fonte administrativa da opção bloqueia a gravação. O WinCore só cria um valor de política ausente e só o remove se ele ainda tiver o valor gravado pelo WinCore.

### Matriz das sete opções

Fonte: Policy CSP (learn.microsoft.com/windows/client-management/mdm/policy-csp-privacy, -experience, -system, -textinput).

| Opção | Configuração controlada | Chave de política (valor restritivo) | Policy CSP (MDM) | Escopo | Requisitos | Limitações conhecidas |
|---|---|---|---|---|---|---|
| advertising-id | Desliga o ID de publicidade | `HKLM\SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo\DisabledByGroupPolicy` (1) | Privacy/DisableAdvertisingId | Dispositivo | Win10 1607+, Pro/Enterprise/Education | A preferência do usuário não é lida |
| optional-diagnostics | Limita o diagnóstico ao obrigatório | `HKLM\…\DataCollection\AllowTelemetry` (1) | System/AllowTelemetry | Dispositivo | Win10 2004+, Pro/Enterprise/Education | O diagnóstico obrigatório continua; o valor 0 só vale nas edições Enterprise e Education |
| tailored-experiences | Desliga experiências personalizadas com dados de diagnóstico | `HKCU\SOFTWARE\Policies\Microsoft\Windows\CloudContent\DisableTailoredExperiencesWithDiagnosticData` (1) | Experience/AllowTailoredExperiencesWithDiagnosticData | Usuário | Win10 1703+; mesma conta da área de trabalho | A preferência do usuário não é lida |
| windows-tips | Desliga as dicas do Windows | `HKLM\…\CloudContent\DisableSoftLanding` (1) | Experience/AllowWindowsTips | Dispositivo | Somente Enterprise/Education | Não vale na edição Pro (documentado) |
| feedback-requests | Oculta solicitações de feedback | `HKLM\…\DataCollection\DoNotShowFeedbackNotifications` (1) | Experience/DoNotShowFeedbackNotifications | Dispositivo | Win10 1607+, Pro/Enterprise/Education | A preferência local (`HKCU\Software\Microsoft\Siuf\Rules`) é lida apenas nas combinações documentadas |
| writing-personalization | Desliga a coleta para melhorar a escrita | `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\TextInput\AllowLinguisticDataCollection` (0) | TextInput/AllowLinguisticDataCollection | Dispositivo | Win10 1607+, Pro/Enterprise/Education | Não comprova todo o comportamento de personalização |
| clipboard-sync | Desliga a sincronização da área de transferência entre dispositivos | `HKLM\…\System\AllowCrossDeviceClipboard` (0) | Privacy/AllowCrossDeviceClipboard | Dispositivo | Win10 1809+, Pro/Enterprise/Education | A preferência da conta não é lida |

### Estado e origem apresentados

- **Estado observado**: restringido por política; política presente com outro valor; definido por MDM; sem política (vale a preferência do usuário, que não é lida); desconhecido quando a leitura falha. Valor ausente nunca é apresentado como ativado ou desativado.
- **Origem**: nenhuma política; WinCore (com backup); política local ou de domínio; MDM; desconhecida.
- **Disponibilidade**: disponível; requer administrador; mesma conta; gerenciado externamente (organização ou MDM da opção); política externa; bloqueado por evidência insuficiente; indisponível nesta edição.

### Backup e restauração (privacidade)

O formato de backup v1 foi mantido e é compatível com backups existentes. Ele registra o identificador, a ausência original do valor (`Before = null`) e o valor gravado (`After`, DWORD). O backup é salvo antes da gravação. Se a gravação não for confirmada pela releitura, o backup é preservado e o resultado aparece como não confirmado. A restauração revalida autoridade e permissões e só remove o valor se ele ainda for o gravado pelo WinCore. Se outra origem tiver alterado o valor, o resultado é conflito e o backup é preservado.

## Serviços

O catálogo consulta **16 serviços** no Service Control Manager (SCM). **15 são potencialmente gerenciáveis**, conforme as condições abaixo. O estado de execução (em execução, parado, em transição ou indisponível) aparece separado do tipo de inicialização (Automática, Automática atrasada, Manual ou Desabilitada). A lista compacta tem busca, filtros e detalhes por serviço.

| Serviço | Tipos de inicialização possíveis | Restrições específicas |
|---|---|---|
| DiagTrack, dmwappushservice, RetailDemo, MapsBroker, SysMain, XboxGipSvc, XblAuthManager, XblGameSave, XboxNetApiSvc, lfsvc, PhoneSvc | Automática, Automática atrasada, Manual, Desabilitada | Serviços Win32 hospedados pelo `svchost.exe` do System32, com grupo `-k`. Os quatro serviços Xbox são tratados individualmente. |
| RemoteRegistry | Manual, Desabilitada | O WinCore pode parar o serviço quando permitido. Iniciar e reiniciar ficam indisponíveis. |
| WerSvc | Automática, Automática atrasada, Manual | Desabilitar fica indisponível. |
| Spooler | Automática, Automática atrasada, Manual, Desabilitada | Executável esperado `spoolsv.exe`. Com uso por impressora física ou de rede, ou quando o uso é incerto, Manual, Desabilitada e Parar ficam indisponíveis. Reiniciar pode ser oferecido se as demais condições permitirem. |
| WSearch | Automática, Automática atrasada, Manual, Desabilitada | Executável esperado `SearchIndexer.exe`. As restrições gerais de dependência se aplicam. |
| WbioSrvc | Somente leitura | Serviço de biometria protegido para preservar a entrada por rosto ou digital. |

O WinCore verifica a existência, a identidade Win32, a imagem esperada em System32, o tipo de inicialização e os dependentes no SCM. Tipos fora do conjunto suportado ficam protegidos. Sem evidência sobre dependentes, a gestão é bloqueada. Dependentes conhecidos impedem Desabilitar, Parar e Reiniciar. O modo já em uso é omitido das opções. Domínio, Entra ID, MDM ou a configuração do serviço na GPO local bloqueiam a operação. Autoridade desconhecida, modelo de segurança ilegível ou linha de serviço não interpretável também bloqueiam. O acesso ao SCM e os direitos da ação são verificados pelo Windows. A interface oferece solicitar elevação quando necessário.

**Iniciar** aparece para um serviço parado cuja política admite Automática e cujo tipo atual permite execução. **Parar** exige serviço em execução, ausência comprovada de dependentes e ausência de uso detectado pelo módulo. **Reiniciar** exige as condições de partida e ausência comprovada de dependentes. O SCM ainda pode recusar qualquer ação. O WinCore pede confirmação, relê o estado e a configuração e verifica o estado final. Reiniciar só tenta a partida após confirmar a parada. O histórico registra o resultado, inclusive quando a ação fica sem confirmação. Esses controles alteram apenas o estado de execução e são transitórios.

Na troca de inicialização, o WinCore confirma com o usuário, adquire o bloqueio do repositório de backups e relê a configuração e o backup. Registra tipo, binário, modo e sinalizador de atraso antes de gravar. A alteração só abrange a inicialização. Em Manual ou Desabilitada o sinalizador de atraso é preservado. O resultado é confirmado por releitura e vai ao histórico como `service-<nome>`.

A restauração revalida a identidade, o modo gravado e, quando aplicável, o sinalizador de atraso. Também revalida a autoridade local, a GPO e as permissões antes de escrever. Ela repõe o modo original e seu atraso quando aplicável. Remoção, substituição ou reconfiguração externa geram conflito e preservam o backup. Se a identidade e a configuração já corresponderem ao estado original, só o backup é descartado. Os backups anteriores continuam legíveis.

## Limites conhecidos

- Nem o Registro nem o SCM oferecem comparar-e-trocar atômico. O WinCore relê imediatamente antes de gravar e verifica depois, mas um processo externo ainda pode agir entre a releitura e a gravação. O WinCore informa conflito ou estado não confirmado quando detecta divergência. A janela entre leitura e gravação não é eliminada.
- O bloqueio interno do WinCore não impede alterações de outros processos.
- A GPO local é verificada (ver acima). Já um modelo de segurança aplicado manualmente com `secedit /configure` fica gravado apenas no banco `secedit.sdb`, que exige elevação e exportação para ser lido, e não é detectado. A verificação posterior e a restauração condicional conferem os valores observados e não identificam sua origem nesse cenário.
- As preferências de usuário (exceto a frequência de feedback) não são lidas. Com isso, o estado efetivo sem política aparece como “vale a preferência do usuário”.

Referências: https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetjoininformation ; https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetaadjoininformation ; https://learn.microsoft.com/en-us/windows/win32/api/mdmregistration/nf-mdmregistration-isdeviceregisteredwithmanagement ; https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-controlpolicyconflict ; https://learn.microsoft.com/en-us/windows/win32/api/winsvc/nf-winsvc-changeserviceconfigw

## Homologação obrigatória antes da publicação

A auditoria de desenvolvimento validou os fluxos com provedores simulados e usou a plataforma real para consultas em leitura. Gravações em políticas, mudanças e restaurações de inicialização e controles de execução ainda precisam de homologação real.

Use VMs descartáveis com snapshot, sem dados do proprietário, em Windows 10 22H2 e Windows 11, com edições Pro e Enterprise conforme a opção:

1. Aplicar e restaurar as sete opções de privacidade elegíveis. Conferir o Registro, o backup em `%ProgramFiles%\WinCoreManager.PrivacyBackups` e o histórico.
2. Cobrir os 15 serviços elegíveis que existirem na matriz. Validar os modos permitidos, a restauração, inclusive de Automática atrasada, e a ausência de efeito imediato no estado de execução. Conferir com `sc qc` e `sc query`.
3. Validar Iniciar, Parar e Reiniciar onde estiverem disponíveis, inclusive recusa pelo SCM e resultado sem confirmação. Conferir as restrições de RemoteRegistry, WerSvc, Spooler e dependentes, e a proteção de WbioSrvc.
4. Confirmar a recusa sem direitos, com GPO local e sob gerenciamento externo. Validar conflitos quando outra origem modifica o Registro ou o SCM após o backup. Confirmar que a restauração preserva o backup em conflito.
5. Registrar as evidências do Windows, os backups e o histórico junto ao candidato.

A publicação depende dessa homologação, mesmo com o CI aprovado.
