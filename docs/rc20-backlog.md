# Backlog de versões futuras

## Homologação da RC.20

A Etapa 9 reúne as pendências de homologação em máquinas reais. A Etapa 5 registra as verificações do Desinstalador e de Serviços com fixtures, os limites da verificação de resíduos e a correção do log em EN-US. [Etapa 5](rc20-etapa5.md) · [Roadmap](rc20-roadmap.md) · [Etapa 9](rc20-etapa9.md)

Para Meu Computador, ampliar a amostragem em notebooks, AMD, máquinas virtuais e plataformas integradas. A Etapa 6 registra a coleta na ASRock Z690 Pro RS e os testes com fixtures. Revisões físicas dependem do valor que o fabricante publica no SMBIOS. [Etapa 6](rc20-etapa6.md)

Para Sensores, homologar com sessão elevada a temperatura da CPU e o TjMax, ampliar a amostragem (AMD, notebooks, várias GPUs) e conferir o tooltip com mouse. Hotspot, VRAM e GPUs AMD e Intel não têm provedor de temperatura. O foco das linhas dos cartões foi corrigido na Etapa 8 e ainda precisa de conferência no aplicativo real. [Etapa 8](rc20-etapa8.md) · [Etapa 7](rc20-etapa7.md) · [Etapa 6](rc20-etapa6.md)

Para o Benchmark, homologar os quatro tooltips em outras máquinas, com Shift+Tab e leitor de tela. [Etapa 8](rc20-etapa8.md)

Da Etapa 8B ficam a decisão do proprietário, antes da publicação, sobre as restrições registradas de `signal`, `zen`, `telegram`, `inkscape`, `peazip` e `tor-browser`, o fornecimento das imagens corretas de `vc-redist`, `vc-aio` e `klite`, a revisão visual de `7zip` e `xna` e a conferência visual da Central de Apps pelo proprietário. [Etapa 8B](rc20-etapa8b.md) · [Logos](APPCENTER-ICONES-LOCAIS.md)

Para a correção de concorrência, homologar SFC VerifyOnly com uma desinstalação real compatível nas duas ordens. Confirmar também a recusa do .NET 3.5 e dos apps do Windows durante diagnósticos SFC/DISM, e CHKDSK /scan com instaladores ativos. [Correção de concorrência](rc20-correcao-concorrencia.md)

## Observações técnicas da Etapa 9

- Avaliar o custo de decodificação dos logos após a conferência da densidade nos tamanhos de tela suportados (INFO-001).
- Localizar na visualização em EN-US os rótulos de Temp gravados antes de “(Temp)”, preservando os registros de origem (INFO-002).
- Medir o prazo da conexão WMI inicial nas plataformas de homologação. O limite já aplicado à enumeração atua depois da conexão (INFO-003).

## Benchmark — estresse de memória RAM e discos

**Arquivado temporariamente.** Destino em uma versão posterior, ainda sem versão ou data definida. O item fica fora dos critérios de publicação da RC.20. Durante a RC.20, preservar os modos existentes de estresse de CPU e GPU, a metodologia WCS-1 e as proteções vigentes.

O item arquivado é a implementação de testes de **estresse** para RAM e discos, com escopo próprio de carga sustentada e verificação de estabilidade. As medições de desempenho de memória e de disco já existentes continuam regidas pelo contrato documentado do Benchmark. [Contrato existente](BENCHMARK.md)

### Requisitos para retomar

- **RAM:** alocação com limites explícitos, margem de memória para preservar a responsividade do Windows e validação do conteúdo gravado e relido. Registrar erros de consistência, memória testada, duração e motivo de parada.
- **Discos:** seleção explícita de unidade, arquivo descartável próprio em volume elegível, limite de espaço e de escrita, reserva de espaço livre e verificação de integridade das leituras. Proteger arquivos do usuário e impedir acesso destrutivo ao dispositivo bruto. Excluir a área de teste com segurança após conclusão, falha ou cancelamento e tratar resíduos de interrupção.
- **Ciclo de vida:** execução iniciada pelo usuário, parâmetros e estimativa de impacto visíveis, tempo máximo, progresso, cancelamento, liberação de recursos, registro de falhas e resultado próprio no histórico. A política de sensores deve falhar de forma segura quando as leituras exigidas pela modalidade ficarem indisponíveis.
- **Compatibilidade:** preservar WCS-1, os resultados históricos e os modos de CPU/GPU. Delimitar quais cargas podem coexistir pelas dependências de memória, disco, alimentação e temperatura.
- **Validação futura:** usar fixtures limitadas para erros, cancelamento e recuperação e reservar a validação física para hardware autorizado. A versão de implementação deve recuperar e confirmar a especificação técnica original antes de fixar limites numéricos, métricas e critérios de aceite.
