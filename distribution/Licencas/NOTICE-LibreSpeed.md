# LibreSpeed

Referência histórica do desenvolvimento do motor de teste de velocidade LibreSpeed (Etapas 05E–06C). O motor nativo foi removido da distribuição na Etapa 06D e não está presente no produto; a integração foi adiada até que existam autorização dos provedores e metodologia de medição suficientemente representativa. O histórico do Git preserva a implementação nos commits `6c44306` e `b2a809e`.

Origens: [librespeed/speedtest-cli](https://github.com/librespeed/speedtest-cli), commit `8ff85efeb8e290101ac9e6959ad09ba03e15b8fe`, e [librespeed/speedtest](https://github.com/librespeed/speedtest), commit `172e15bf45c3fd00b20825c1f084c44701fd7aa0`, ambos sob LGPL-3.0 (texto em `LibreSpeed-LICENSE.txt`, também compatível com a GPL-3.0 do projeto combinado).

O WinCore Manager implementou o motor em C# próprio, sem incorporar aplicações, runtimes Go/Node.js, interfaces ou binários dos projetos de referência. Foram adaptados o protocolo e princípios de medição:

| Referência | Destino no desenvolvimento anterior (removido) | Adaptação |
| --- | --- | --- |
| `speedtest-cli` (`speedtest.go`, `defs/server.go`) | `LibreSpeedEngine.cs`, `SpeedTestSupport.cs` | Lista pública `https://librespeed.org/backend-servers/servers.php`, verificação de disponibilidade com resposta vazia, escolha de servidor por latência, download em blocos inteiros de 1 MiB via `garbage.php?ckSize=`, upload por `POST` em `empty.php` e medição de latência/jitter. |
| `speedtest_worker.js`, `backend/garbage.php`, `backend/empty.php` | `SpeedTestSupport.cs` | Streaming sem armazenar o corpo em memória, limite de dados por teste, percentil de banda e latência sob carga concorrente; telemetria do LibreSpeed não é enviada. |

Diferenças relevantes no desenvolvimento anterior: o WinCore usava validação TLS padrão, aceitava somente servidores HTTPS na lista pública (e HTTP apenas em loopback para testes), limitava o tamanho do catálogo e o número de servidores sondados, e marcava o resultado como limitado quando o teto conservador de dados era atingido. A lista e os servidores públicos do LibreSpeed são operados por terceiros e patrocinadores, com termos e políticas próprios; o WinCore só consultava a lista e realizava o teste após ação explícita do usuário, sem mecanismos de contorno. No produto distribuído após a Etapa 06D não há motor nativo nem consulta à lista; a seção de teste de velocidade oferece apenas um link externo para `https://librespeed.org/`, aberto no navegador padrão por ação explícita do usuário, sem telemetria própria.
