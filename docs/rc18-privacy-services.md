# Privacidade e serviços na RC.18

O inventário consulta o Service Control Manager sem elevação, para os serviços aprovados. Serviços ausentes ou sem acesso aparecem como indisponíveis; o WinCore não tenta distingui-los quando a consulta falha. Cada serviço Xbox é consultado separadamente. Uma inicialização manual ou por gatilho pode ficar parada normalmente.

Todos os serviços são somente leitura nesta versão. Não há alteração, parada, início, restauração nem registro de alterações de serviços. A gravação exige um mecanismo seguro de identificação, detecção de gerenciamento externo, dependências, confirmação e recuperação que ainda não está implementado. O filtro de alterações do WinCore fica vazio porque esta versão não altera serviços.

As sete opções de privacidade mostram o estado observado como desconhecido: a leitura atual verifica valores administrativos, mas não comprova se as preferências de usuário, outras políticas, versão e aplicação do Windows resultam no comportamento efetivo. A ausência de política não significa que o recurso esteja ativado. As opções existentes alteram restrições administrativas e seus backups; não alteram serviços. Os dados de diagnóstico obrigatórios não são eliminados pela restrição de diagnóstico opcional.

Referência: https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-privacy

A atribuição a uma organização ainda não é detectada de forma confiável. A implementação anterior de alterações de política impede sobrescrever um valor de política já presente, mas não verifica todas as políticas de domínio ou MDM antes de gravar um valor ausente. Por isso, esta alteração não comprova a proteção exigida para dispositivos gerenciados e não deve ser considerada pronta para integração até que essa lacuna seja resolvida.
