# LibreSpeed

Referência metodológica para o provedor LibreSpeed. Origens: [librespeed/speedtest-cli](https://github.com/librespeed/speedtest-cli), commit `8ff85efeb8e290101ac9e6959ad09ba03e15b8fe`, e [librespeed/speedtest](https://github.com/librespeed/speedtest), commit `172e15bf45c3fd00b20825c1f084c44701fd7aa0`, ambos sob LGPL-3.0 (texto em `LibreSpeed-LICENSE.txt`, também compatível com a GPL-3.0 do projeto combinado).

O WinCore Manager implementa o motor em C# próprio, sem incorporar aplicações, runtimes Go/Node.js, interfaces ou binários dos projetos de referência. Foram adaptados o protocolo e princípios de medição:

| Referência | Destino no WinCore Manager | Adaptação |
| --- | --- | --- |
| `speedtest-cli` (`speedtest.go`, `defs/server.go`) | `LibreSpeedEngine.cs`, `SpeedTestSupport.cs` | Lista pública `https://librespeed.org/backend-servers/servers.php`, verificação de disponibilidade com resposta vazia, escolha de servidor por latência, download em blocos inteiros de 1 MiB via `garbage.php?ckSize=`, upload por `POST` em `empty.php` e medição de latência/jitter. |
| `speedtest_worker.js`, `backend/garbage.php`, `backend/empty.php` | `SpeedTestSupport.cs` | Streaming sem armazenar o corpo em memória, limite de dados por teste, percentil de banda e latência sob carga concorrente; telemetria do LibreSpeed não é enviada. |

Diferenças relevantes: o WinCore usa validação TLS padrão, aceita somente servidores HTTPS na lista pública (e HTTP apenas em loopback para testes), limita o tamanho do catálogo e o número de servidores sondados, e marca o resultado como limitado quando o teto conservador de dados é atingido. A lista e os servidores públicos do LibreSpeed são operados por terceiros e patrocinadores, com termos e políticas próprios; o WinCore só consulta a lista e realiza o teste após ação explícita do usuário, sem mecanismos de contorno. Os provedores externos podem processar dados da conexão conforme suas políticas; o WinCore não envia telemetria própria.
