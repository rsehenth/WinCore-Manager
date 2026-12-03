# Privacidade e serviços na RC.18

**Bloqueio de segurança:** enquanto a precedência efetiva de políticas locais, de domínio e MDM não for comprovada e testada, a plataforma de produção não permite gravar nem restaurar as sete opções de privacidade. Os backups existentes são preservados. O inventário permanece disponível e os serviços continuam somente leitura. A validação da precedência e da recuperação continua pendente; este rascunho não está pronto para integração.

O inventário consulta o Service Control Manager sem elevação, para os serviços aprovados. Serviços ausentes ou sem acesso aparecem como indisponíveis; o WinCore não tenta distingui-los quando a consulta falha. Cada serviço Xbox é consultado separadamente. Uma inicialização manual ou por gatilho pode ficar parada normalmente.

Todos os serviços são somente leitura nesta versão. Não há alteração, parada, início, restauração nem registro de alterações de serviços. A gravação exige um mecanismo seguro de identificação, detecção de gerenciamento externo, dependências, confirmação e recuperação que ainda não está implementado. O filtro de alterações do WinCore fica vazio porque esta versão não altera serviços.

As sete opções de privacidade mostram o estado observado como desconhecido: a leitura atual verifica valores administrativos, mas não comprova se as preferências de usuário, outras políticas, versão e aplicação do Windows resultam no comportamento efetivo. A ausência de política não significa que o recurso esteja ativado. O mecanismo existente foi concebido para alterar restrições administrativas com backup; está bloqueado até a validação e não altera serviços. Os dados de diagnóstico obrigatórios não são eliminados pela restrição de diagnóstico opcional.

Referência: https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-privacy

As consultas de domínio, Entra e MDM fornecem evidência de gerenciamento, mas não detectam todas as políticas aplicáveis nem comprovam sua precedência. A implementação anterior impede sobrescrever um valor de política já presente, mas não verifica todas as políticas locais, de domínio ou MDM antes de gravar um valor ausente. Por isso, esta alteração não comprova a proteção exigida e não deve ser considerada pronta para integração até que essa lacuna seja resolvida.


## Verificação de autoridade

Antes de gravar ou restaurar políticas, a plataforma consulta ingresso em domínio, associação Entra e registro MDM. Domínio, associação corporativa, MDM ou resultados inconclusivos bloqueiam alterações. Essas consultas não comprovam a ausência de todas as formas de gerenciamento externo ou conflitos de precedência. A proteção completa de políticas organizacionais continua pendente e este PR permanece em rascunho.

A preferência local de frequência de feedback é consultada em `HKCU\Software\Microsoft\Siuf\Rules`. Dois valores ausentes indicam a configuração automática documentada; dois valores zero indicam a preferência “nunca”. Valores incompletos ou diferentes são apresentados como frequência personalizada, sem afirmar o comportamento efetivo. Os demais recursos continuam com preferência não determinada.

As preferências de feedback “sempre”, “uma vez por dia” e “uma vez por semana” também são identificadas apenas pelas combinações documentadas. A leitura descreve a preferência local, não o efeito de uma política administrativa. Fonte: https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services

| Opção | Limite da leitura efetiva |
|---|---|
| ID de publicidade | O valor administrativo não confirma a preferência da conta nem o identificador efetivamente disponibilizado aos aplicativos. |
| Diagnóstico opcional | A política lida não comprova o nível efetivo diante de edição, preferências e outras fontes administrativas. |
| Experiências personalizadas | A política lida não determina isoladamente a escolha do usuário ou aplicação efetiva. |
| Dicas do Windows | A política depende da edição e não comprova a configuração de sugestões do usuário. |
| Solicitações de feedback | A preferência local é lida; política e aplicação efetiva podem diferir. |
| Personalização da escrita | A política de coleta não comprova o comportamento integral de personalização. |
| Sincronização da área de transferência | A política não comprova que a sincronização esteja ativada para a conta e dispositivos. |

Referências: https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetjoininformation ; https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetaadjoininformation ; https://learn.microsoft.com/en-us/windows/win32/api/mdmregistration/nf-mdmregistration-isdeviceregisteredwithmanagement ; https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services
