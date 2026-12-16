# Atribuições MAC do IEEE

A base `ieee-oui.tsv.br` contém prefixos e nomes de organizações da **IEEE Registration Authority**. Os registros MA-L, MA-M e MA-S são publicados em [IEEE SA Registration Authority](https://standards.ieee.org/products-programs/regauth/).

O aviso de licença do pacote `ieee-data` registra que o IEEE não reivindica copyright nem restringe a redistribuição das listagens públicas de OUI. O IEEE incentiva a obtenção direta dos dados e atualizações regulares. A atribuição identifica o responsável pela listagem e a origem do snapshot. [Aviso de licença do Debian](https://sources.debian.org/src/ieee-data/20240722/debian/copyright).

O arquivo gerado `manuf-data.c` do Wireshark declara `GPL-2.0-or-later` e combina fontes. Esta base foi convertida exclusivamente das três listagens do IEEE. A compilação de dados, o código e as abreviações do Wireshark ficam fora do produto. [Cabeçalho do arquivo do Wireshark](https://www.wireshark.org/docs/wsar_html/manuf-data_8c_source.html).

Os CSVs foram obtidos no [arquivo-fonte `ieee-data_20260625.tar.xz`](https://deb.debian.org/debian/pool/main/i/ieee-data/ieee-data_20260625.tar.xz). A consulta direta ao servidor do IEEE retornou HTTP 418 neste ambiente. A conversão guardou `Assignment` e `Organization Name` em TSV UTF-8 ordenado por prefixo e omitiu endereços postais, registros privados, prefixos de administração local ou multicast e atribuições ambíguas. A descompressão e a consulta são locais.

| Arquivo | Registros aproveitados | SHA-256 do arquivo de origem |
| --- | ---: | --- |
| `oui.csv` (MA-L) | 39.074 | `e861ad51d45f8ae3ad9d1173a113614817dff8521b88820663cd6d1174f3b413` |
| `mam.csv` (MA-M) | 6.376 | `dccd3319d7c750837a3480debf7d30035eb30189684a80a701200acd81485355` |
| `oui36.csv` (MA-S) | 7.030 | `66e633ec84c7043d88abaf0c4426976cfc9b70d794ee5629c996c95b57029b02` |

SHA-256 do arquivo-fonte Debian `f466a4faf4eacba71340196d1ee7063c37b8ea574d5b9b75d247b8b4b1af8a35`. SHA-256 do recurso Brotli `98e4e197e4527fce868eab7bb88717b010c04ae6ca392bc5ce8b70bf76d4d87d`. SHA-256 do TSV descompactado `ac33d120d4b57647b5458e0f0ed37c12ad74081091485d8c1e2c5d04524738e7`.

A organização indicada é a titular do prefixo registrado. A marca do equipamento pode ser diferente.
