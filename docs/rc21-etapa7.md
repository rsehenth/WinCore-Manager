# RC.21 — Etapa 7 de validação integrada

**Decisão posterior do proprietário:** a homologação manual foi informada como realizada, incluindo o atualizador em modo administrador. Não foram fornecidos resultados individuais dos cenários UAC. O proprietário decidiu manter os recursos gráficos; isso não comprova verificação independente de licenças ou direitos. Autorizou também o acesso à página `https://sergeistrelec.name/` pelo navegador padrão. Os 2.647 testes e as medições desta etapa pertencem ao SHA `1896308ac5e828cfe1de19df92142cbf70cd41a7`, anterior à inclusão do link. As condições e o roteiro abaixo registram o estado histórico da etapa.

A base é a RC.20 oficial, `ef817d17ff228d847b1006c7a82527ad0307784e`. A entrega recebida foi `4b4618f85bc7bdce3c26191f301b9afd39e599bb`, com versão informacional correspondente e SHA-256 `400E3C0ADAFF8A91882E8FFB1B0256B7444AE4FB20836E5ED2C7C9CE8C8D2100`. A modificação local preexistente de `AGENTS.md` fica fora da entrega Git.

O [relatório de execução](<D:/Testes/WinCoreManager-Evidence/1.0.0-rc.21-etapa7/relatorio-final.md>) acompanha o manifesto dos binários, TRX, capturas e amostras individuais. Os resultados definitivos e o parecer são registrados nesse diretório depois do build deste commit, para que a versão informacional auditada corresponda ao HEAD entregue.

## Revisão e correções

- O teste de recursos WPF contava 42 entradas da Central. O catálogo atual fornece 44 logos locais e o recurso anterior do Stirling PDF, além dos 53 recursos de tela. O teste usa a lista de logos já validada e verifica os dois formatos retangulares sem exigir distorção para 128 × 128 pixels.
- A busca localizada por runtimes verifica os dez resultados atuais, incluindo o All-in-One e excluindo o Visual C++ individual. O nome próprio do WinPE passou a vir do recurso bilíngue exigido pela auditoria de literais em XAML.
- Os resultados do lançamento nativo usam referências explícitas às chaves de tradução. As exportações de hardware são verificadas contra a versão real do assembly. O teste de opacidade isola o estímulo do ponteiro e observa o pulso, a espera e o repouso pelo relógio de quadros do WPF, evitando depender do instante de retomada de atrasos assíncronos.
- A captura intermitente de Sensores podia aceitar qualquer avanço de timestamp e o monitoramento podia parar na perda de primeiro plano. O VisualHarness mantém seu provedor sintético ativo durante a captura e espera a fase solicitada com o mesmo limite de tentativas. O ciclo de vida do aplicativo continua coberto por verificações independentes.
- O aviso do Diagnóstico de Memória informa, nos dois idiomas, que a janela do Windows pode sobreviver às reservas e que o operador deve aguardar o fim das operações críticas antes de reiniciar.

O lançamento de MRT e Diagnóstico de Memória usa o diretório Windows e a visão de sistema apropriada, sem PATH, argumentos silenciosos ou inclusão no Reparo Completo. A proteção disponível combina o gate de servicing para Memória, a reserva de pacotes com `FileShare.None`, a checagem sob o lock de recibos pendentes e a rechecagem do atualizador e das operações locais antes do lançamento. No aplicativo, a transição até o lançamento é síncrona na Dispatcher. O atualizador tem guardas antes do preparo e antes de autorizar o helper. O encerramento coordenado aguarda a tarefa de observação quando solicitado.

As reservas vigoram enquanto a observação está ativa, até dois minutos, saída do processo observado ou encerramento autorizado do WinCore. O processo inicial pode delegar a interface. A liberação permite operações posteriores e algumas gravações locais independentes usam seus próprios controles. Reinicializações solicitadas fora do WinCore pertencem ao Windows. O histórico registra apenas abertura inconclusiva, cancelamento ou falha. A revisão e os ensaios dirigidos usam processos simulados.

## ScrollBarFade e Graphify

- O Git local e as referências anunciadas por `origin` confirmam a RC.19 oficial em `3d4dc6e2882c67e9dcc50c0c605a3bd41e40a4ad`. O commit `8d871e4a9c8b73cf1fcaa6f637567ae2205bff92` introduziu o componente e a chamada de carregamento que aciona 500 ms de espera mais 600 ms de fade. O mesmo blob está nas versões oficiais verificadas RC.16, RC.17, RC.18, RC.19 e RC.20. O arquivo está ausente na tag RC.14 examinada.
- A RC.19 portanto já tinha o código capaz de provocar o comportamento. A reprodução experimental veio da Etapa 4B em outras revisões. O commit `6a4dd8f78168c40e27624ed55adc898a1beb006b` corrigiu a inicialização, preservou animações por interação e limpou os relógios. As Etapas 5 e 6 preservaram a implementação e seus testes.
- A região sinalizada pelo Graphify em `MemoryBenchmark.cs` coincide com o desreferenciamento de ponteiro em C# `unsafe` na linha 173. A extração é parcial e a validação de compilação usa Roslyn. A rotina permanece preservada.

## Homologação do proprietário

1. Use uma cópia portátil descartável e uma conta de teste. Abra, navegue entre Painel, Sensores, Limpeza, Tweaks, Central, Kits e Manutenção, depois encerre. Confira idioma, tema, persistência do histórico e das configurações após reabrir.
2. Execute os cenários `normal`, `same-user-uac` e `other-user-uac` usando [Homologacao-UAC.md](<D:/Testes/WinCoreManager-Evidence/1.0.0-rc.21-etapa2/Homologacao-UAC.md>) e os hashes da fixture da Etapa 2. Em modo padrão e após consentimento da mesma conta, confira handoff F2, substituição na fixture e reabertura padrão. Com outra conta, confira recusa por identidade e preservação dos arquivos. Confira também o cancelamento do consentimento. Use o pacote efêmero e a simulação HTTP fornecidos pelo laboratório.
3. Na Limpeza, observe carregamento, volume independente, cancelamento e renovação da seleção sem confirmar exclusão. Em Tweaks, alterne categorias, volte à página e use atualização manual sem aplicar mudanças. Nos Kits, use apenas leitura e uma fila de teste sem iniciar instalações.
4. Confira Soulseek em Utilitários e Visual C++ All-in-One, os botões Baixar/Download, a indicação de instalação manual e a exclusão da fila. Verifique a abertura das páginas exatas no navegador padrão em sessão administrativa e o retorno sem entrada de instalação concluída no histórico. Termine antes de baixar ou executar qualquer instalador.
5. Observe as barras em repouso, hover, rolagem e arraste. Em Sensores, abra os detalhes, navegue para outra página e volte. Em Manutenção, confira os cartões, o aviso de reinicialização e a indicação WinPE sem link. Caso homologue MRT ou Diagnóstico de Memória, abra somente a interface em VM isolada e feche sem iniciar varredura ou agendar reinício. Verifique concorrência com fixtures e aguarde a conclusão de operações críticas antes de escolher qualquer ação externa.
6. Repita em PT-BR, EN-US, Dark e Light, incluindo 840 × 420 e DPI de 125% ou 150% na VM. Use Tab, Shift+Tab, Espaço/Enter e rolagem. Confira foco visível, nomes no leitor de tela, alcance de botões e preservação do foco em Sensores. Registre build, DPI, idioma, tema e evidências para cada falha.

## Recursos gráficos e indicação externa

| Etapa | Recursos | Procedência e alternativas |
| --- | --- | --- |
| 5 | `opera.png`, `vc-aio.png`, `uv.png`, `klite.png`, `framework35.png`, `soulseek.png` | Material entregue pelo proprietário e incorporado à Central. Direitos de redistribuição sem confirmação. A Central tem fallback vetorial. O relatório da Etapa 5 registra as alternativas específicas. |
| 6 | `mrt.png`, `mem.png` | Material fornecido pelo proprietário. Autor original e licença sem confirmação. Em caso de substituição aprovada, os cartões podem usar a iconografia vetorial interna. |

A publicação depende da verificação de direitos ou substituição autorizada. O WinPE Sergei Strelec permanece como indicação de terceiros. A decisão sobre o link público é do proprietário. Nenhum link FileCR está ativo e a ISO fica fora da distribuição.

## Resumo para futuro changelog

- Funcionalidades. Acesso explícito às interfaces nativas MRT e Diagnóstico de Memória. Soulseek e Visual C++ All-in-One com navegação para instalação manual.
- Interface. Carregamento localizado da Limpeza, controles de Tweaks por categoria, logos de 52 DIPs, filtros compactos e contraste do Soulseek.
- Correções. Seleções antigas descartadas na Limpeza, acesso concorrente aos Kits serializado e fade de carregamento removido das barras.
- Desempenho. Consulta única de histórico ao retornar ao Painel, decodificação limitada dos logos, menos alocações na análise da Limpeza, consulta de Tweaks em segundo plano e detalhes de Sensores criados sob demanda.
- Segurança. Atualizador com verificação de identidade do desktop e helper padrão no fluxo elevado, com P-256, SPKI, F2, S4 e rollback autenticado preservados. Ferramentas nativas abertas por caminho absoluto.
- Compatibilidade. Preservação do identificador histórico `Microsoft.VCRedist.2015+.x64`, kits anteriores, histórico, configuração portátil e SQLite.
- Limites. UAC real e abertura real do navegador elevado dependem da homologação do proprietário. As reservas de reinicialização têm alcance temporal e as autorizações de redistribuição seguem pendentes.
