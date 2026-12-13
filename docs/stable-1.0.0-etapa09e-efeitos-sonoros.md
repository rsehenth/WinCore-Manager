# Etapa 09E — Efeitos sonoros: trabalho em andamento

A etapa ainda não está concluída e os candidatos da Etapa 09D não contêm esta funcionalidade. Não use os resultados anteriores como validação dos binários com sons.

## Origem dos recursos

Os arquivos `bootstart.mp3` e `success.mp3` foram fornecidos pelo proprietário em `C:\Users\sehen\Downloads\MediaHuman\Music`. Os originais foram preservados. As cópias em `src/WinCoreManager/Assets/Sounds` têm hashes iguais aos originais e foram decodificadas sem erros pelo FFmpeg:

| Arquivo | Bytes | Duração | SHA-256 |
| --- | ---: | ---: | --- |
| bootstart.mp3 | 80.071 | 1,683469 s | `3798e52c8614253f2ed417f8012722bb53643a20fa46c4fa9eb11c378b5c073c` |
| success.mp3 | 32.523 | 0,959342 s | `15cef67d212e4d521f916d644ec45e0f5e8bd2cc82a1657cb4f81d3148db1acf` |

**Condição adicional de publicação:** confirmar com o proprietário a procedência e os direitos de redistribuição dos dois áudios. Permanecem todas as condições da Etapa 09D.

## Estado

O commit `3ea8062` contém o trabalho iniciado pelo Freebuff. Ele inclui serviço de áudio, preferências, traduções, recursos incorporados, integrações parciais e testes. As evidências existentes em `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09e` registram quatro builds, Nebula 54/54, 140 testes direcionados e 569 testes de regressão aprovados antes das alterações posteriores; duas tentativas de suíte integral ficaram incompletas. Os registros não comprovam candidatos desta etapa ou smoke.

Uma revisão posterior ajustou a transferência administrativa na abertura e os critérios de lotes de Atualizações, Central de Apps e drivers. A restauração de resíduos e o descarte completo de backups foram integrados. Os testes comportamentais cobrem backup de drivers completo, parcial e recusado, além da restauração com conflito e confirmação. A regressão direcionada teve 150 aprovados (`regressao-final.trx`), os quatro builds Release passaram sem avisos (`builds-finais`) e o Nebula teve 54 aprovados (`nebula-final.trx`). Ainda faltam testes dos caminhos reais de outros lotes e a validação dos candidatos.

## Pendências

- Concluir o mapeamento dos resultados definitivos em todos os módulos, inclusive backups e restauração, e testar os caminhos reais de sucesso, erro, cancelamento e resultado parcial.
- Verificar o ciclo de vida do áudio, concorrência, materialização dos recursos e comportamento sem dispositivo, sem comprometer os limites de segurança da elevação.
- Reexecutar as verificações pertinentes sobre o conteúdo final: testes direcionados, regressões, quatro builds Release, Nebula e Graphify.
- Gerar EXE e ZIP do mesmo commit limpo; validar procedência, hashes, recursos, paridade, smoke nos três idiomas, encerramento e SQLite. Registrar o commit exato dos binários e as evidências.
- Atualizar este relatório e o roadmap e backlog após a validação. A homologação manual permanece exclusiva do proprietário na Etapa 10.

Não foram realizados homologação manual, screenshots, push, PR, merge, tag, assinatura ou publicação nesta revisão.
