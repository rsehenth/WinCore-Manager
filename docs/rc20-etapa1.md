# WinCore Manager 1.0.0-rc.20 — Etapa 1

## Arquivos temporários do usuário

A categoria existente `WinCore.UserTemp` continua na seção **Limpeza pelo WinCore Manager**. O Windows fornece a identidade pelo token do shell da sessão interativa. O serviço passa esse token a `SHGetKnownFolderPath(FOLDERID_LocalAppData)` e acrescenta `Temp` ao caminho retornado. A configuração de `TEMP` do processo e o perfil da conta que autorizou a elevação não determinam o destino. A leitura e a exclusão usam a identidade do desktop. Quando o token ou a localização ficam indisponíveis, a categoria não autoriza exclusões.

A categoria aceita uma localização redirecionada em caminho direto de volume fixo NTFS. Unidades de rede e caminhos que atravessam junções, links simbólicos, pontos de montagem ou outros pontos de nova análise são recusados pelas proteções de limpeza. O serviço exclui da análise os locais pessoais protegidos da sessão, inclusive os redirecionados. A raiz resolvida também tem precedência sobre regras de mesmo caminho ou de caminhos sobrepostos. O catálogo delegado do Windows continua sem estimativa ou seleção direta para essas categorias.

A análise executa em segundo plano e pode ser cancelada. Ela encontra arquivos elegíveis na raiz e em subpastas e conta separadamente as pastas que já estavam vazias na análise. Aplica a carência de sete dias à criação e à última alteração, preserva os filtros de nomes, diretórios e extensões protegidos e exclui arquivos em uso que não podem ser abertos exclusivamente. A prévia lista uma amostra dos caminhos. A estimativa soma os bytes alocados dos arquivos elegíveis. A travessia tem limites de profundidade, visitas e alvos. Se atingir um limite ou encontrar áreas inacessíveis, informa que a análise foi parcial.

A limpeza exige seleção e confirmação. Ela resolve novamente a identidade e o caminho, compara a identidade NTFS da raiz, fixa os diretórios ancestrais durante a travessia e verifica o caminho final e a identidade do objeto no mesmo handle usado para exclusão. A remoção de diretórios usa a verificação de que a pasta ainda está vazia pelo próprio Windows. A raiz de Temp é sempre preservada. O histórico registra remoções, itens ignorados, falhas e cancelamento. O tamanho exibido no resultado de Temp corresponde aos bytes alocados dos arquivos efetivamente removidos, sem inferir a diferença no espaço livre do volume.

## Unidades

A apresentação usa potências de 1.000. **1 MB equivale a 1.000.000 bytes e 1 GB equivale a 1.000.000.000 bytes.** `StorageSize` formata os valores pela cultura selecionada. A mudança abrange inventário, sensores, painel, limpeza, análise de espaço, desinstalador, estados de atualização e Benchmark. Inicializar, Central de Apps e Configurações reutilizam a apresentação compartilhada onde há medidas.

O progresso do WinGet continua interpretando a saída da ferramenta na unidade binária original. Os bytes interpretados alimentam a apresentação decimal da quantidade e da taxa. O Histórico converte medidas explicitamente binárias ao exibir registros antigos. Mantém os registros gravados e os valores de unidade legada sem informação suficiente para uma conversão confiável.

O Benchmark mantém as entradas, limites e fórmulas do motor, as referências WCS-1, a metodologia experimental WCS-2 e o índice de hardware v1. A interface converte os tamanhos binários dos arquivos e dos buffers para apresentação. As taxas do motor já eram decimais. No CSV, `disk_size_mb` passou a informar MB decimais com separador invariável. O histórico e a exportação JSON mantêm o contrato técnico de `sizeMb` em múltiplos de 1.048.576 bytes.

## Verificação

Os testes destrutivos de Temp usam diretórios descartáveis e verificam os arquivos preservados. A inspeção visual usa o VisualHarness com dados sintéticos. `--nebula --rc20-cleanup --pages 6` captura a categoria expandida, o diálogo de confirmação e o cancelamento em temas e idiomas selecionáveis. `--rc20-temp-probe` verifica somente a resolução pela API do Windows e o SID sob o qual a ação executaria.
