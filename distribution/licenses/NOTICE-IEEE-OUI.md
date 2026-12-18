# IEEE MAC address assignments

The embedded `ieee-oui.tsv.br` database contains prefixes and organization names from the **IEEE Registration Authority**, which publishes its [MA-L, MA-M and MA-S listings](https://standards.ieee.org/products-programs/regauth/).

The Debian `ieee-data` copyright notice records that IEEE does not assert copyright in the OUI Public Listing or restrict redistribution of that listing. It records IEEE's preference that users obtain the data directly and keep it current. The IEEE page confirms the availability of the three public listings. WinCore Manager has not located a separate statement from IEEE expressly covering redistribution of all three datasets in the form embedded here. [Debian source archive and copyright notice](https://deb.debian.org/debian/pool/main/i/ieee-data/ieee-data_20260625.tar.xz)

The [generated Wireshark `manuf-data.c` file](https://www.wireshark.org/docs/wsar_html/manuf-data_8c_source.html) declares GPL-2.0-or-later and combines several sources. WinCore Manager converted its database exclusively from the three IEEE lists without incorporating the Wireshark compilation, code or abbreviations.

The CSV inputs came from `ieee-data_20260625.tar.xz`. A direct request to the IEEE server returned HTTP 418 in the extraction environment. The conversion retained `Assignment` and `Organization Name` as UTF-8 TSV sorted by prefix. It omitted postal addresses, private records, locally administered or multicast prefixes, and ambiguous assignments. Decompression and lookups take place locally.

| File | Retained records | Source file SHA-256 |
| --- | ---: | --- |
| `oui.csv` (MA-L) | 39,074 | `e861ad51d45f8ae3ad9d1173a113614817dff8521b88820663cd6d1174f3b413` |
| `mam.csv` (MA-M) | 6,376 | `dccd3319d7c750837a3480debf7d30035eb30189684a80a701200acd81485355` |
| `oui36.csv` (MA-S) | 7,030 | `66e633ec84c7043d88abaf0c4426976cfc9b70d794ee5629c996c95b57029b02` |

- Debian source archive SHA-256: `f466a4faf4eacba71340196d1ee7063c37b8ea574d5b9b75d247b8b4b1af8a35`.
- Embedded Brotli file SHA-256: `98e4e197e4527fce868eab7bb88717b010c04ae6ca392bc5ce8b70bf76d4d87d`.
- Decompressed TSV SHA-256: `ac33d120d4b57647b5458e0f0ed37c12ad74081091485d8c1e2c5d04524738e7`.

The organization shown is the registered prefix holder. The equipment brand may differ.
