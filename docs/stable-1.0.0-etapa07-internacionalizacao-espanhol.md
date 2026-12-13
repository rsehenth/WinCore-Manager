# Etapa 07 — Internacionalização em espanhol

**Estado: implementada e validada em laboratório.** A versão declarada permanece `1.0.0-rc.27`.

## Resultado

- Catálogo `Strings.es.resx` com **5.190 de 5.190 chaves traduzidas** para espanhol neutro, a mesma contagem de `Strings.resx` e `Strings.en-US.resx`.
- Paridade de chaves, ausência de valores vazios e igualdade de placeholders verificadas automaticamente para os três catálogos.
- 75 descrições de aplicativos da Central de Apps, categorias, origens e avisos traduzidos.
- Aplicativo, diálogos, diagnósticos, tooltips, mensagens, notificações, splash, bandeja, widget e Monitor de Processos usam o catálogo espanhol.
- Seletor de idiomas, janela de primeira execução trilíngue, detecção de culturas `es-*` do Windows, persistência e fallback existente implementados.
- Atualizador instalado, atualizador portátil e assistente de recuperação localizados. O guia `RECUPERACAO-RECOVERY.md` recebeu seção em espanhol.
- Instalador e desinstalador reutilizam a seleção de espanhol já existente no Inno Setup 7.1.1, com as mensagens personalizadas em `es`.
- Classificadores de saída do Windows, WinGet, DISM, SFC, CHKDSK e ipconfig reconhecem também as mensagens em espanhol.

## Integração

- `LocalizationService.Spanish = "es-ES"`; `Apply` aceita qualquer variante `es-*` e persiste `es-ES`. Configurações antigas com `es-ES`/`es-MX` passam a abrir em espanhol; valores não suportados mantêm o fallback para português.
- A janela inicial pré-seleciona o idioma correspondente à cultura de exibição do Windows quando ele é suportado.
- O catálogo neutro é publicado como satélite `es/WinCoreManager.resources.dll`; `SatelliteResourceLanguages` inclui `es` e `es-ES`.
- O atualizador portátil e o assistente de recuperação leem `Language` de `settings.json` e escolhem português, inglês ou espanhol. A recuperação mantém o inglês como segunda linha quando o idioma escolhido não é inglês.
- Formatos regionais usam `es-ES` (datas, números, medições e tamanhos).

## Validação executada

| Verificação | Resultado | Evidência |
|---|---|---|
| Paridade, valores vazios e placeholders PT/EN/ES | 5.190/5.190 | `localization-final.trx` |
| Testes direcionados de localização, idioma, navegação, catálogo, manutenção e WinGet | **429/429** | `final-targeted.trx`, `localization-es-final.trx` |
| Navegação e catálogo nos três idiomas | **7/7** | `navigation-es-2.trx` |
| Smoke de idioma (`pt-BR → en-US → es-ES → pt-BR`) | **3/3** | `smoke-languages.trx` |
| NebulaFeaturesHarness.Tests | **54/54** | `nebula-etapa07.trx` |
| Regressão do assistente de recuperação | **13/13 PASS** | `recovery-etapa07.log` |
| Quatro builds Release (`--no-incremental -warnaserror`) | **4/4, 0 erros, 0 avisos** | `final-build-*.log`, `final-build-exits.txt` |
| Smoke do pacote portátil nos três idiomas | **3/3** | `smoke-etapa07.log` |

O smoke do pacote abriu o aplicativo em cada idioma, navegou até Configurações e Histórico, trocou o idioma pela interface, confirmou a persistência em `settings.json`, encerrou com código 0, não deixou processos residuais e verificou `PRAGMA integrity_check = ok` com `user_version = 1` no SQLite. A formatação regional espanhola (data, temperatura e tamanho) e a tradução de mensagens dinâmicas também são verificadas pelos testes de localização.

## Candidatos de laboratório

- Portátil: `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa07\candidatos\WinCoreManager-1.0.0-rc.27-win-x64-portable.zip` (88.189.074 bytes)
  - SHA-256 `b935b44bb034ecc5b568632f094efd00d07f87f498519383cbe4a7998fe1ad69`
- Instalador: `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa07\candidatos\WinCoreManager-1.0.0-rc.27-win-x64-setup.exe` (58.769.827 bytes)
  - SHA-256 `3897eec86c5de3b7163613784922fcb875f9af824bdc4f01b77fd5a3bc51c708`
- Fontes: `WinCoreManager-1.0.0-rc.27-source.zip`, SHA-256 `6f28d23db486d376a44fe8682330d3be472f467690558be0fbd90e4905446649`
- Commit dos binários: `22345decb05f188c2bd0c3379d835b5bb2692b48`.
- Evidências: `D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa07`.

## Graphify

Grafo atualizado a partir da árvore aprovada: **21.626 nós, 70.494 arestas e 606 comunidades**. Log em `graphify-etapa07.log`.

## Limitações reais

- Não houve homologação manual, screenshots, push, PR, merge, tag, assinatura de produção ou publicação.
- O ciclo real do instalador EXE e do desinstalador em Windows descartável não foi executado nesta etapa; os pacotes de laboratório foram verificados pelo fluxo existente e o Inno Setup compilou com as três línguas.
- O fluxo completo de atualização instalada/portátil não foi executado nesta etapa; a seleção de idioma do atualizador e da recuperação foi implementada e compilada. O laboratório de atualização exige um candidato assinado e recusou o ZIP não assinado no teste de declaração de recuperação, como esperado; a Etapa 08 deve executá-lo com o candidato assinado.
- A suíte integral e a validação consolidada pertencem à Etapa 08.
- Os recursos de framework WPF em espanhol são publicados junto do aplicativo pelo catálogo satélite; o catálogo neutro do produto é `Strings.es.resx`.
