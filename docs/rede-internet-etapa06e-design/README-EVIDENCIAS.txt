Etapa 06E - evidências visuais

antes/  : commit 37053a6, antes de qualquer alteração em src.
depois/ : mesma captura, sobre o código final da etapa. Arquivos com o mesmo nome são diretamente comparáveis.

Todas as imagens são renderizações do XAML real do WinCore Manager (WPF), com dados simulados.
Nenhuma varredura de rede, consulta DNS pública, teste de velocidade ou leitura de drivers do computador foi executada.

Para reproduzir:
  dotnet build tools/VisualHarness/VisualHarness.csproj -c Release
  VisualHarness.exe --etapa06e-design --out <pasta vazia>

01-04  Scanner de Rede
05-11  Benchmark DNS
12-17  Diagnóstico de Rede
18-20  Informações de Drivers
30     tema claro, PT-BR
31     tema escuro, EN-US
32     tema escuro, ES-ES
33     alto contraste, PT-BR
34     janela 900x640, sidebar recolhida, ES-ES
40     renderização em escala 150% (--scale 1.5)
