# Ampliação da Central de Apps

1. Confirmar identidades, fontes oficiais, editoras e opções manuais; preservar IDs existentes e limitar detecção a evidências confiáveis.
2. Acrescentar aplicativos, categorias e descrições PT-BR/EN-US, mantendo o fluxo supervisionado, kits e histórico.
3. Usar ícones oficiais ou o fallback existente e registrar fontes e limitações; preservar compatibilidade com o PR #11 de categorias expansíveis.
4. Verificar integridade do catálogo, localização, detecção, fila, falhas e interface por testes direcionados; executar um build.
5. Revisar alterações, registrar resultados e preparar commit e PR sem merge ou release.

## Revisão offline do PR #14

- [x] Consultar as identidades disponíveis e verificar unicidade, categorias e recursos de localização dos 72 itens.
- [x] Incorporar somente os assets com licença confirmada; registrar individualmente os fallbacks restantes.
- [x] Impedir downloads de ícones durante a navegação da Central, mantendo ícones de instalações e cache como fallback.
- [x] Executar build, testes direcionados e revisão visual dos temas e tamanhos disponíveis.
- [ ] Atualizar o PR e verificar o CI.
- [ ] Após a integração do PR #11 na main, atualizar a branch e validar as categorias recolhíveis.
