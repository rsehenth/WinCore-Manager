# Privacidade e serviços na RC.18

**Bloqueio de segurança:** enquanto a precedência efetiva de políticas locais, de domínio e MDM não for comprovada e testada, a plataforma de produção não permite gravar nem restaurar as sete opções de privacidade. Os backups existentes são preservados. O inventário permanece disponível e os serviços continuam somente leitura. A validação da precedência e da recuperação continua pendente; este rascunho não está pronto para integração.

O inventário consulta o Service Control Manager sem elevação, para os serviços aprovados. Serviços ausentes ou sem acesso aparecem como indisponíveis; o WinCore não tenta distingui-los quando a consulta falha. Cada serviço Xbox é consultado separadamente. Uma inicialização manual ou por gatilho pode ficar parada normalmente.

Todos os serviços são somente leitura nesta versão. Não há alteração, parada, início, restauração nem registro de alterações de serviços. A gravação exige um mecanismo seguro de identificação, detecção de gerenciamento externo, dependências, confirmação e recuperação que ainda não está implementado. O filtro de alterações do WinCore fica vazio porque esta versão não altera serviços.

As sete opções de privacidade mostram o estado observado como desconhecido: a leitura atual verifica valores administrativos, mas não comprova se as preferências de usuário, outras políticas, versão e aplicação do Windows resultam no comportamento efetivo. A ausência de política não significa que o recurso esteja ativado. As opções existentes alteram restrições administrativas e seus backups; não alteram serviços. Os dados de diagnóstico obrigatórios não são eliminados pela restrição de diagnóstico opcional.

Referência: https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-privacy

A atribuição a uma organização ainda não é detectada de forma confiável. A implementação anterior de alterações de política impede sobrescrever um valor de política já presente, mas não verifica todas as políticas de domínio ou MDM antes de gravar um valor ausente. Por isso, esta alteração não comprova a proteção exigida para dispositivos gerenciados e não deve ser considerada pronta para integração até que essa lacuna seja resolvida.


## Verifica??o de autoridade

Antes de gravar ou restaurar pol?ticas, a plataforma consulta ingresso em dom?nio, registro Entra da sess?o e registro MDM. Dom?nio, registro corporativo ou MDM bloqueiam a altera??o. Falha ou resposta diferente de S_OK tamb?m bloqueia; o valor ? verificado novamente ao gravar. Essas consultas n?o comprovam aus?ncia de todas as formas de gerenciamento externo ou conflitos de preced?ncia. A prote??o completa de pol?ticas organizacionais continua pendente e este PR permanece em rascunho.

A prefer?ncia local de frequ?ncia de feedback ? consultada em `HKCU\Software\Microsoft\Siuf\Rules`. Os dois valores ausentes indicam a configura??o autom?tica documentada; dois valores zero indicam a prefer?ncia ?nunca?. Valores incompletos ou diferentes s?o exibidos como frequ?ncia personalizada, sem afirmar o comportamento efetivo. Os demais recursos continuam com prefer?ncia n?o determinada.

| Op??o | Limite da leitura efetiva |
|---|---|
| ID de publicidade | O valor administrativo n?o confirma a prefer?ncia da conta nem o identificador efetivamente disponibilizado aos aplicativos. |
| Diagn?stico opcional | A pol?tica lida n?o comprova o n?vel efetivo diante de edi??o, prefer?ncias e outras fontes administrativas. |
| Experi?ncias personalizadas | A pol?tica lida n?o determina isoladamente a escolha do usu?rio ou aplica??o efetiva. |
| Dicas do Windows | A pol?tica depende da edi??o e n?o comprova a configura??o de sugest?es do usu?rio. |
| Solicita??es de feedback | A prefer?ncia local ? lida; pol?tica e aplica??o efetiva podem diferir. |
| Personaliza??o da escrita | A pol?tica de coleta n?o comprova o comportamento integral de personaliza??o. |
| Sincroniza??o da ?rea de transfer?ncia | A pol?tica n?o comprova que a sincroniza??o esteja ativada para a conta e dispositivos. |

Refer?ncias: https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetjoininformation ; https://learn.microsoft.com/en-us/windows/win32/api/lmjoin/nf-lmjoin-netgetaadjoininformation ; https://learn.microsoft.com/en-us/windows/win32/api/mdmregistration/nf-mdmregistration-isdeviceregisteredwithmanagement ; https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services
