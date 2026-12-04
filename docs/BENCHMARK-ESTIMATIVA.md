# Índice de hardware v1

O Benchmark usa um índice de hardware na primeira abertura. O cálculo é local, usa o inventário do Windows e não executa testes, acessa a rede ou grava resultados. O índice tem sua própria escala. [WCS-1](BENCHMARK.md) continua sendo a metodologia das medições. [WCS-2](BENCHMARK-CALIBRACAO.md) continua experimental.

## Evidências e cobertura

| Componente | Evidência | Referência de 1.000 pontos |
| --- | --- | --- |
| CPU | Mediana de renderização Cycles no Blender 4.5.0 para Windows, pelo modelo identificado. Núcleos e threads precisam estar presentes e coerentes. Para modelos com a contagem de núcleos no nome, o inventário precisa confirmar esse número. | Ryzen 5 5600, 149,03 amostras/min |
| GPU | Mediana de renderização Cycles do adaptador de hardware com mais memória dedicada no DXGI. O índice resolve o modelo exato, com normalização de espaços e marcas registradas. Modelos desktop, Laptop GPU, Ti e SUPER continuam distintos. | GeForce RTX 3060, 2.140,76 amostras/min |
| RAM | Menor taxa configurada entre módulos DDR4 ou DDR5 de tipo uniforme, com taxas informadas e soma das capacidades igual à memória instalada. A taxa representa a largura de banda teórica por barramento de 64 bits. | DDR4-3200, 25.600 MB/s por barramento |
| Disco | Leitura sequencial publicada pelo fabricante para o modelo e a tecnologia identificados no volume selecionado. A capacidade do volume não entra na fórmula. | Samsung 970 EVO Plus, até 3.500 MB/s |

O [catálogo incorporado](../src/WinCoreManager/Assets/Benchmark/blender-4.5.0-windows.tsv) contém 245 entradas de CPU e 146 de GPU da consulta de 3 de dezembro de 2026. A extração usa linhas do Windows com mediana positiva e pelo menos dez resultados. A consulta de GPU parte dos dados de todos os backends e exclui os nomes presentes na consulta de CPU, mantendo NVIDIA, AMD e Intel. Quando nomes normalizados coincidem dentro da mesma categoria, vale a mediana da entrada com mais resultados. A fonte descreve as amostras como resultados do Blender Benchmark e distribui o conjunto sob **CC0 1.0**. [Metodologia do Blender](https://opendata.blender.org/about/) · [Licença e dados](https://opendata.blender.org/download/) · [Consulta CPU](https://opendata.blender.org/benchmarks/query/?blender_version=4.5.0&compute_type=CPU&operating_system=Windows&group_by=device_name) · [Consulta Windows](https://opendata.blender.org/benchmarks/query/?blender_version=4.5.0&operating_system=Windows&group_by=device_name)

Para verificar os dados de origem da extração, acrescente `&response_type=datatables` às duas consultas. As respostas usadas tinham SHA-256 `407C4E09C3E974499DFB46CAB79463198C44097DF3020AE9BE860BF070A9C663` (CPU) e `EA1C7285B6695EBB002B470ABFE382046BD795AA9CAAE25B1E125775BBBE9933` (Windows). As consultas públicas continuam recebendo resultados. O catálogo incorpora as medianas da extração, arredondadas para duas casas decimais.

As taxas de RAM seguem a relação `MT/s × 8 bytes` para 64 bits. O índice usa a taxa configurada por módulo e omite a contribuição da RAM quando falta uma leitura ou quando os tipos divergem. Capacidade valida o inventário de módulos. Latência e canais ativos exigem outras evidências. [Tabela de largura de banda da Kingston](https://www.kingston.com/en/memory/memory-population-rules) · [Barramento DDR4/DDR5](https://www.kingston.com/en/blog/pc-performance/ddr-memory-generation-differences)

| Armazenamento | Tecnologia | Leitura sequencial de referência | Fonte |
| --- | --- | ---: | --- |
| Samsung 970 EVO Plus | NVMe | 3.500 MB/s | [Samsung](https://download.semiconductor.samsung.com/resources/brochure/SSD_970_PRO_EVO_Plus_Brochure_210712_10129514071798.pdf#page=1) |
| Samsung 990 PRO | NVMe | 7.450 MB/s | [Samsung](https://www.samsung.com/us/memory-storage/nvme-ssd/990-pro-1tb-nvme-pcie-gen-4-mz-v9p1t0b-am/) |
| WD_BLACK SN850X 1/2/4 TB e 8 TB | NVMe | 7.300 e 7.200 MB/s, respectivamente | [SanDisk](https://documents.sandisk.com/content/dam/asset-library/en_us/assets/public/sandisk/product/internal-drives/wd-black-ssd/data-sheet-wd-black-sn850x-nvme-ssd.pdf#page=2) |
| Samsung 870 EVO | SSD SATA | 560 MB/s | [Samsung](https://download.semiconductor.samsung.com/resources/data-sheet/Samsung_SSD_870_EVO_Data_Sheet_Rev1.1_230509_10129500071091.pdf#page=3) |
| Seagate BarraCuda ST2000DM008 | HDD | 220 MB/s | [Seagate](https://www.seagate.com/www-content/datasheets/pdfs/3-5-barracudaDS1900-11-1806US-en_US.pdf#page=3) |

As taxas de armazenamento são valores factuais das fichas técnicas. A distribuição incorpora apenas nomes e valores numéricos. A leitura sequencial publicada indica o potencial do modelo. Latência, IOPS, escrita, estado do disco, cache e largura efetiva do enlace ficam fora do índice.

## Cálculo e classificação

1. Dividir cada sinal pela respectiva referência. CPU e GPU precisam ter referências para calcular um total.
2. Calcular a média geométrica ponderada das razões disponíveis. Os pesos são 35% para CPU, 35% para GPU, 15% para RAM e 15% para disco. Redistribuir os pesos proporcionalmente quando faltar RAM ou disco.
3. Multiplicar por 1.000 e arredondar para o inteiro mais próximo. As faixas são Básico abaixo de 650, Intermediário de 650 a 1.399, Alto desempenho de 1.400 a 2.299 e Entusiasta a partir de 2.300.

Confiança moderada indica quatro referências disponíveis. Confiança limitada indica duas ou três. As categorias descrevem a cobertura das referências. O modelo não calcula um intervalo estatístico. Potência, refrigeração, drivers e seleção de GPU pelo WebView2 podem mudar o desempenho medido. O índice representa as cargas das fontes e não prevê pontos WCS-1, desempenho em jogos ou gargalos.

## Seleção na visão geral

1. Exibir a pontuação original da sessão completa compatível mais recente.
2. Quando houver quatro testes individuais compatíveis, exibir a composição WCS-1. Ela usa a medição válida mais recente de cada componente e preserva a indicação provisória da CPU.
3. Exibir o índice de hardware quando houver referências para a CPU e a GPU principal.
4. Informar a indisponibilidade da pontuação geral quando faltar evidência.

Para a visão geral, a compatibilidade exige WCS-1 e a versão ativa do motor, conclusão válida, CPU e topologia, RAM e conjunto de adaptadores correspondentes. O perfil da RAM também é comparado quando registrado. O resultado gráfico precisa usar um adaptador presente no inventário, renderização de hardware e a resolução da metodologia. O disco precisa corresponder ao volume selecionado e usar um tamanho aceito pelo motor. A identidade guardada combina o GUID do volume, o sistema de arquivos e, quando o inventário confirma a associação, a identidade e as características do disco. Só a impressão SHA-256 é persistida. A letra pode mudar se o volume continuar sendo o mesmo. O processo confirma o GUID antes e depois da medição do disco. O inventário é atualizado ao abrir a página e a atualização de unidades permite conferir alterações de armazenamento. [Identificação de volumes no Windows](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getvolumenameforvolumemountpointw)

Registros antigos guardavam apenas a letra da unidade. A visão geral não consegue verificar a identidade do disco nesses registros. Eles seguem no histórico, com os detalhes, comparações e exportações existentes. Sessões parciais seguem disponíveis no histórico. A composição e o índice existem apenas na visão geral, sem linhas sintéticas ou alteração das pontuações armazenadas.
