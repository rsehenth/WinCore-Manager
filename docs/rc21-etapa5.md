# RC.21 — Etapa 5: Central de Apps

A base é `d73222ee5affdfd8b2410a3a1a43ab29d227dfa1`. O catálogo permanece com 72 aplicativos: saiu `vc-redist` e entrou Soulseek em Utilitários. A identidade histórica `winget:Microsoft.VCRedist.2015+.x64` permanece reconhecida na migração de kits e em recibos; ela não é convertida no pacote externo. Os históricos não são apagados.

Visual C++ Redistributable All-in-One é descrito como um pacote de múltiplos redistribuíveis organizado pela TechPowerUp. Ele e Soulseek são manuais: Baixar/Download abre, respectivamente, `https://www.techpowerup.com/download/visual-c-redistributable-runtime-package-all-in-one/` e `https://www.slsknet.org/news/node/1`. Nenhum dos dois é selecionável para instalação em lote. A abertura usa a lista de páginas autorizadas e, em sessão elevada, o token padrão da mesma conta e sessão de desktop; falhas são comunicadas. A homologação com UAC real permanece com o proprietário.

## Imagens

Os arquivos foram fornecidos pelo proprietário: `opera.png` (Opera), `VisualCPlus.png` (Visual C++ All-in-One), `uv.png` (uv), `klite.jpg` (K-Lite Mega), `net-framework-3-5.jpg` (.NET Framework 3.5) e `soulseek.png` (Soulseek). Os originais foram mantidos intactos; as cópias incorporadas em `Assets/AppLogos` foram convertidas para PNG e limitadas a 256 pixels preservando proporção e fundos. O proprietário escolheu a imagem do Visual Studio para o pacote All-in-One e a do Media Player Classic para K-Lite; essas imagens não são apresentadas aqui como marcas oficiais desses pacotes.

A origem anterior dos arquivos e as licenças não foram informadas. Fornecimento dos arquivos não comprova direitos de redistribuição; o proprietário deve verificá-los antes da publicação. Nenhuma autorização dos titulares é presumida. A documentação histórica de imagens continua em [logos locais](APPCENTER-ICONES-LOCAIS.md).

As áreas dos cartões recomendados passaram de 40 para 52 DIPs e as dos resultados de 36 para 52 DIPs, com proporção uniforme e sem fundo ou borda decorativa. As imagens mantêm seus próprios fundos. As seis escolhas locais têm precedência localizada; os demais aplicativos conservam a sequência instalação, arte local, cache e fallback vetorial. O tamanho de decodificação local continua limitado a 128 pixels, sem decodificação indiscriminada em resolução integral.

### Ajustes visuais posteriores

O Soulseek recebe um halo branco discreto na imagem apresentada, sem modificar o PNG original nem criar uma placa retangular. O tratamento é limitado ao cartão desse aplicativo; a escolha não constitui autorização dos titulares para redistribuição ou alteração da marca. Em janelas baixas, os filtros ficam em uma faixa com rolagem horizontal para recuperar espaço vertical. Os controles e as descrições continuam disponíveis e a janela padrão conserva a disposição anterior. A navegação por teclado e o DPI real elevado devem ser homologados pelo proprietário; a rolagem continua necessária na janela mínima.

O aviso de análise do Graphify em `MemoryBenchmark.cs` fica para verificação na Etapa 7, sem alteração desse arquivo nesta etapa. A homologação UAC real e a verificação dos direitos de redistribuição permanecem pendentes.

## Validação e limites

As evidências ficam em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.21-etapa5`. A suíte completa permanece reservada à Etapa 7. As ressalvas não impeditivas da [Etapa 4B](rc21-etapa4b.md) permanecem válidas. Não houve instalação ou desinstalação real. A homologação visual, de navegação por teclado, de DPI elevado e de UAC pertence ao proprietário quando não houver evidência automatizada correspondente.

As regressões direcionadas seriais registraram 74 aprovações, zero falhas e zero ignorados, incluindo Central de Apps, histórico sem reconstrução, concorrência de kits, ScrollBarFade, migração do kit legado e abertura simulada das URLs. Uma primeira execução identificou uma expectativa antiga de quantidade de logos, atualizada antes da execução aprovada.

### Comparação focada

Três pares intercalados em Release usaram o percurso focado da Etapa 4B (Tweaks, Sensores, Central e Painel), com processos novos. A única alteração na sonda foi aceitar mais de 40 logos; o percurso permaneceu igual. A primeira tentativa do candidato falhou na antiga exigência de exatamente 40 imagens e foi preservada como evidência. Os valores abaixo são medianas; CPU, memória e alocações são do processo durante o percurso completo, não exclusivamente da Central. A marca de visita mede a apresentação da página; não é uma medição independente de primeiro quadro útil.

| Medida | Base | Candidato |
| --- | ---: | ---: |
| Primeira visita à Central | 252,9 ms | 201,2 ms |
| Retornos à Central, seis visitas | 127,3 ms | 85,9 ms |
| Soma dos callbacks Render durante as visitas | 490,0 ms | 378,9 ms |
| Dispatcher p95 nas visitas, mediana por processo | 17,1 ms | 55,0 ms |
| CPU acumulada do processo no percurso | 13.296,9 ms | 12.453,1 ms |
| Pico amostral de Working Set privado | 124,6 MiB | 123,3 MiB |
| Pico amostral de Private Bytes | 187,3 MiB | 188,8 MiB |
| Alocações acumuladas no percurso | 181,9 MiB | 178,2 MiB |
| Pixels decodificados dos logos locais | 2.621.440 bytes, 40 imagens | 2.857.472 bytes, 44 imagens |

A Dispatcher teve ampla variação: p95 por processo de 0,5 a 153,7 ms na base e de 0,5 a 70,7 ms no candidato. O número pequeno de amostras por visita limita conclusões sobre caudas. A sonda não mede diretamente o número de reconstruções; nas visitas não observou notificações de `Groups` após a publicação de histórico em nenhum lado. Os dados individuais, sondas e saídas ficam no diretório de evidências. O candidato medido foi compilado antes do commit final; a validação do executável entregue deve ser considerada separadamente.
