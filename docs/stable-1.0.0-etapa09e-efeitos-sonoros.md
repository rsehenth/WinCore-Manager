# Etapa 09E — Efeitos sonoros

Implementação validada em laboratório para a Etapa 10. Os candidatos são não assinados e não estão autorizados para publicação. Branch `feature/stable-1.0.0`; commit dos binários `4b46a34a5d20434ead27cd6f84529a0f38cfc7a7`. Evidências: `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09e`.

## Procedência

Os arquivos foram fornecidos pelo proprietário em `C:\Users\sehen\Downloads\MediaHuman\Music`; os originais foram preservados. As cópias em `src/WinCoreManager/Assets/Sounds` têm os mesmos hashes e foram decodificadas pelo FFmpeg sem erros.

| Arquivo | Bytes | Duração | SHA-256 |
| --- | ---: | ---: | --- |
| bootstart.mp3 | 80.071 | 1,683469 s | `3798e52c8614253f2ed417f8012722bb53643a20fa46c4fa9eb11c378b5c073c` |
| success.mp3 | 32.523 | 0,959342 s | `15cef67d212e4d521f916d644ec45e0f5e8bd2cc82a1657cb4f81d3148db1acf` |

**Antes da publicação, confirmar os direitos de redistribuição dos dois áudios.** Permanecem obrigatórias todas as condições da [Etapa 09D](stable-1.0.0-etapa09d-revisao-final.md), incluindo ciclo instalado, UAC, Administrator Protection, KTM, testes elevados, CI, AudioRouter físico e homologação do proprietário.

## Eventos integrados

O serviço central usa `MediaPlayer` do WPF, com MP3 incorporados ao assembly, preparação em segundo plano, reprodução serial e limpeza dos arquivos temporários. As preferências são independentes, habilitadas por padrão e persistidas. A abertura manual toca após a interface ficar pronta; logon, bandeja, instâncias duplicadas, processos auxiliares e atualização intermediária não tocam. A abertura manual transferida para administrador toca na instância final validada.

O efeito de conclusão é solicitado após os seguintes resultados:

- **Atualizações:** lote completo de atualizações de aplicativos.
- **Central de Apps:** lote completo de instalação com ao menos um aplicativo instalado e sem bloqueio ou revalidação falha.
- **Desinstalador e backups:** lote manual de desinstalação, limpeza integral de resíduos, restauração confirmada de quarentena e descarte integral dos backups selecionados.
- **Manutenção e limpeza:** ferramenta individual, reparo completo, limpeza direta e esvaziamento da lixeira, com resultado integralmente bem-sucedido.
- **Tweaks:** aplicação ou reversão dos ajustes, animação, hibernação e atraso de menus; alteração ou reversão do lote de aplicativos em segundo plano.
- **Privacidade e Inicializar:** aplicação ou reversão confirmada de política ou serviço; aplicação integral do lote de entradas de inicialização.
- **Drivers:** backup completo, download confirmado e instalação integral.
- **Benchmark e relatórios:** medição completa, estresse concluído e exportações de benchmark, hardware e eventos do Windows gravadas com sucesso.

O som de benchmark aguarda o término das medições; sons ativos são aguardados por até três segundos antes da medição e novos sons ficam em fila. Se a coordenação de áudio falhar, o benchmark prossegue; não foi demonstrada ausência de interferência nesse cenário excepcional. Sons em fila podem ser descartados se a preferência for desligada ou o aplicativo encerrar.

Não há som para falha, cancelamento, resultado parcial ou inconclusivo, navegação, consultas, sensores, abertura de janelas, desinstalação agendada automática ou etapas intermediárias de atualização e recuperação. A atualização do próprio WinCore permanece silenciosa: o protocolo existente não fornece ao processo original confirmação final confiável. Gravações de preferências, manutenção de kits e exclusão de histórico também permanecem silenciosas; elas não integram a notificação de tarefas implementada nesta etapa.

## Verificação

| Verificação | Resultado e evidência |
| --- | --- |
| Testes direcionados de som, integração e benchmark | 160 aprovados, zero falhas: `medicao-robusta.trx`. Cobrem resultados completos e parciais, recusa, cancelamento, fila, preferências, localização, liberação, falhas simuladas e medição com áudio concorrente. |
| Regressão dos módulos | 353 aprovados, zero falhas: `modulos-4b46a34.trx`. |
| Builds Release | Solução, VisualHarness, verificador e Nebula: 4/4, zero avisos e erros: `builds-4b46a34/`. |
| Nebula | 54/54: `nebula-4b46a34.trx`. |
| Recuperação portátil | 13/13: `recovery-4b46a34.log`. |
| Procedência e recursos | `UnsignedCandidate`, versão e commit verificados; 286 binários sem importação proibida; MP3 íntegros no assembly do ZIP: `empacotamento-4b46a34.log`, `recursos-4b46a34.log`. |
| Paridade EXE ↔ ZIP | EXE recompilado a partir do ZIP com SHA-256 idêntico: `paridade-4b46a34.log`. |
| Smoke portátil | PT-BR → EN-US → ES → PT-BR, navegação e persistência, saída zero, nenhum processo residual, SQLite `integrity_check=ok`, `user_version=1`: `smoke-4b46a34.log`. Sons desativados no roteiro automatizado. |
| Graphify | Atualizado: 22.063 nós e 71.899 arestas. O extrator registra limitação preexistente em `MemoryBenchmark.cs`. |

Uma tentativa anterior de recuperação, em paralelo ao smoke, esgotou o tempo de 30 segundos no cenário de trava. Log e fixture foram preservados em `recovery-96b8350.log` e `recovery-timeout-fixture/`. A causa não foi comprovada. A repetição isolada passou 13/13 no candidato intermediário e no final. A suíte integral iniciada pelo Freebuff ficou incompleta e não é declarada aprovada nesta etapa; não foi repetida uma auditoria geral.

## Candidatos de laboratório

Diretório `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa09e\candidatos-4b46a34`. O manifesto registra o commit limpo dos binários. Estes candidatos substituem os da 09D para a Etapa 10.

| Arquivo | Bytes | SHA-256 |
| --- | ---: | --- |
| `WinCoreManager-1.0.0-win-x64-setup.exe` | 58.860.931 | `e723075887faa26e2f589f2ee6217147548695aa91ebf9ee29f9bf51a1a0bd9e` |
| `WinCoreManager-1.0.0-win-x64-portable.zip` | 88.322.825 | `430963dd6ea1e3069cecdf20a6f9c6d1eaf549c3c36789bd11e51102e234f4e5` |
| `WinCoreManager-1.0.0-source.zip` | 12.531.918 | `e621db67801afabfc7b9ce4ef95b637fa587f202425773d5be30451e9714a6d0` |
| `WinCoreManager-1.0.0-win-x64-distribution.txt` | 396 | `040fb885fbb17c010dc6dbf37b7fd865538bbd94031f2ba846ddab8c5c31989c` |
| `SHA256SUMS.txt` | 427 | `ee93580b620fc36ca27304ac5874a2f53f9ca0bbeb72430309a4662072740ebd` |

## Limites e próxima etapa

A reprodução audível, dispositivo físico, operação instalada e UAC real exigem validação pelo proprietário ou em Windows descartável; os testes automatizados usam reprodução simulada e o smoke desativa os sons. A sonda executável do SensorSetup exige token elevado e não rodou; os hashes foram conferidos. O teste de injeção resolve um contêiner com o mesmo registro, e o smoke abre o aplicativo real, mas não equivale à validação real da instalação.

O `.gitignore` passou a ignorar `/.freebuff/`; o recurso rastreado `freebuff.png` permanece no projeto. O banco e as configurações do smoke foram copiados da extração temporária para `smoke-4b46a34/`; o fixture do timeout foi copiado de `etapa09e-recovery-96b8350` para `recovery-timeout-fixture/`. Os diretórios temporários `etapa09e-*` foram preservados por conterem binários assinados, fixtures e evidências de tentativas anteriores; sua limpeza permanece pendente de revisão individual.

Não houve homologação manual, screenshots, push, PR, merge, tag, assinatura ou publicação. Próxima atividade: **Etapa 10 — homologação manual pelo proprietário**.
