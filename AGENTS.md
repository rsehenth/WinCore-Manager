# Instruções para agentes

## Investigação eficiente de defeitos

- Antes de investigar, defina hipóteses verificáveis, testes direcionados e critérios de parada proporcionais à gravidade e ao impacto.
- Priorize erros reproduzíveis, regressões confirmadas e riscos de segurança. Evite repetir testes ou suítes sem novas evidências ou justificativa técnica.
- Arquive defeitos históricos não reproduzidos sem declará-los corrigidos. Registre as evidências, as hipóteses e os riscos residuais; reabra a investigação quando surgirem evidências técnicas relevantes.
- Não use o arquivamento para ignorar indícios de problemas críticos de segurança, integridade ou perda de dados. Avalie o risco e tome as medidas proporcionais.
- Preserve diagnósticos úteis e seguros: limite a coleta, proteja dados sensíveis e não masque exceções originais. Documente limitações e riscos residuais.

## DFC-02

**ARQUIVADO — NÃO REPRODUZIDO RECENTEMENTE.** O erro histórico de arquivo ausente na primeira execução não foi reproduzido nas verificações recentes; sua causa raiz permanece desconhecida. Preserve a instrumentação e o histórico existentes. Reabra a investigação somente com evidências técnicas relevantes, como uma ocorrência real, log, stack trace ou reprodução confiável.
