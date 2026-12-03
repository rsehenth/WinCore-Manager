# Privacidade e serviços na RC.18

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

O inventário dos 16 serviços consulta o Service Control Manager. Os serviços Xbox continuam individualizados, e o estado de execução é mostrado separado do tipo de inicialização (automática, automática atrasada, manual, desabilitada).

| Classificação | Serviços |
|---|---|
| Gerenciável (quando comprovado) | RetailDemo, MapsBroker |
| Protegido | RemoteRegistry, WbioSrvc |
| Dependência crítica | dmwappushservice, Spooler, WSearch |
| Segurança não comprovada | DiagTrack, WerSvc, SysMain, XboxGipSvc, XblAuthManager, XblGameSave, XboxNetApiSvc, lfsvc, PhoneSvc |

RetailDemo e MapsBroker só ficam gerenciáveis quando todas estas condições são confirmadas na leitura:

- o serviço existe;
- é um serviço Win32 hospedado em `%SystemRoot%\System32\svchost.exe -k …`;
- não tem dependentes (falha em `EnumDependentServices` → dependência crítica);
- o tipo de inicialização é automático, manual ou desabilitado;
- a autoridade é local (organização → gerenciado externamente; desconhecida → segurança não comprovada);
- o modelo de segurança da GPO local (`%SystemRoot%\System32\GroupPolicy\Machine\Microsoft\Windows NT\SecEdit\GptTmpl.inf`, seção `[Service General Setting]`) não configura o serviço (configura → gerenciado externamente; arquivo ilegível ou linha não interpretável → segurança não comprovada);
- o direito `SERVICE_CHANGE_CONFIG` é concedido (negado → requer administrador).

O alvo pode ser **Manual** ou **Desabilitada**. A alteração usa `ChangeServiceConfigW` com `SERVICE_NO_CHANGE` em todos os campos, exceto o tipo de inicialização. O serviço não é parado nem iniciado, e o sinalizador de início atrasado é preservado.

Fluxo: leitura → confirmação humana → bloqueio interno + releitura (configuração e backup idênticos aos confirmados) → backup (tipo, binário, inicialização e atraso anteriores) → gravação condicional → releitura → resultado. O registro vai ao histórico como `service-<nome>`.

A política local de serviços é verificada na leitura, de novo na revalidação logo antes da gravação e também antes da restauração. Se ela surgir depois da alteração, a restauração é bloqueada e o backup é preservado.

A restauração exige identidade igual à do backup (tipo e binário) e o tipo de inicialização ainda igual ao gravado pelo WinCore. Ela recupera inicialização e atraso exatamente. Se o serviço tiver sido removido, substituído ou reconfigurado, o resultado é conflito e o backup é preservado. Se o serviço já estiver no estado original, o backup apenas é descartado.

## Limites conhecidos

- Nem o Registro nem o SCM oferecem comparar-e-trocar atômico. O WinCore relê imediatamente antes de gravar e verifica depois, mas um processo externo ainda pode agir entre a releitura e a gravação. Nesse caso o resultado aparece como não confirmado ou conflito, nunca como sucesso.
- O bloqueio interno do WinCore não impede alterações de outros processos.
- A GPO local é verificada (ver acima). Já um modelo de segurança aplicado manualmente com `secedit /configure` fica gravado apenas no banco `secedit.sdb`, que exige elevação e exportação para ser lido, e não é detectado. Esse caso continua coberto pela verificação posterior e pela restauração condicional.
- As preferências de usuário (exceto a frequência de feedback) não são lidas. Com isso, o estado efetivo sem política aparece como “vale a preferência do usuário”.

Referências: https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetjoininformation ; https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetaadjoininformation ; https://learn.microsoft.com/en-us/windows/win32/api/mdmregistration/nf-mdmregistration-isdeviceregisteredwithmanagement ; https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-controlpolicyconflict ; https://learn.microsoft.com/en-us/windows/win32/api/winsvc/nf-winsvc-changeserviceconfigw

## Homologação obrigatória antes da publicação

Nesta entrega, as gravações e restaurações reais **não foram executadas em nenhum Windows real**. Por decisão do proprietário, nenhum serviço, política ou permissão foi alterado durante o desenvolvimento. Os fluxos foram validados com provedores simulados, e a plataforma real foi consultada apenas em leitura.

Antes de publicar qualquer pacote com estas funções, é obrigatório homologá-las em ambiente isolado e descartável (VM com snapshot, sem dados do proprietário), elevado, em pelo menos Windows 10 22H2 e Windows 11 Pro e Enterprise:

1. Aplicar e restaurar cada uma das sete opções de privacidade. Conferir o valor no Registro, o backup em `%ProgramFiles%\WinCoreManager.PrivacyBackups` e o resultado na interface.
2. Aplicar Manual e Desabilitada em RetailDemo e MapsBroker e restaurar. Conferir com `sc qc` que a inicialização e o início atrasado (MapsBroker, `AUTO_START (DELAYED)`) voltam exatamente, e com `sc query` que o serviço não foi parado nem iniciado.
3. Conflitos: alterar a opção ou o serviço por fora (`reg add`, `sc config`) entre a aplicação e a restauração e confirmar que o resultado é conflito, sem sobrescrita e com o backup preservado.
4. Gerenciamento: repetir em VM com GPO local de serviços (`gpedit` → Configurações de segurança → Serviços do sistema), em VM com política MDM simulada em `PolicyManager\current\device` e, se possível, em VM ingressada em domínio. Confirmar o bloqueio com o motivo correto.
5. Registrar as evidências (capturas, saídas de `reg query` e `sc qc`, backups e histórico) junto com o pacote candidato.

Sem essa homologação, o pacote não deve ser publicado, mesmo com o CI aprovado.
