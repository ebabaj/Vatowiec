# Schematy JPK_V7M i JPK_V7K Ministerstwa Finansów — wzory (3) i (2) (ADR-075)

## Wzór (3) — okresy od lutego 2026

Pliki pobrane 2026-12-11 bez zmian (bajt w bajt) z crd.gov.pl; główne schematy zapisane pod nazwą wzoru:

| Plik | Źródło | SHA-256 |
|---|---|---|
| `JPK_V7M_3.xsd` | https://crd.gov.pl/wzor/2025/12/19/14090/schemat.xsd (JPK_V7M (3), wersja schematu 1-0E, deklaracja VAT-7 (23)) | `1870324001ba1318f0535841b963571e970b45ef32ba5ca3d433f0dc5da412df` |
| `JPK_V7K_3.xsd` | https://crd.gov.pl/wzor/2025/12/19/14089/schemat.xsd (JPK_V7K (3), wersja schematu 1-0E, deklaracja VAT-7K (17)) | `3e7b70f30debf7ffe35127ac694b465004a45c0786b3267a92d91c7c29595d34` |
| `StrukturyDanych_v12-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/09/13/eD/DefinicjeTypy/StrukturyDanych_v12-0E.xsd | `01c45f7515f46cfa9bec843feef1409c126af3bee4d4e25f0325ae6323a9d512` |
| `KodyKrajow_v13-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2023/09/06/eD/KodyKrajow/KodyKrajow_v13-0E.xsd | `447efc6e1a84de71d433666c60635856b8e01f090e5eedb3410b1afe545f8117` |

Trzeci import, `KodyUrzedowSkarbowych_v8-0E.xsd`, jest w `Schemas/KUS` (ADR-067).

## Wzór (2) — okresy od stycznia 2022 do stycznia 2026

Pliki pobrane 2026-12-31 bez zmian (bajt w bajt) z crd.gov.pl (ADR-075 §13):

| Plik | Źródło | SHA-256 |
|---|---|---|
| `JPK_V7M_2.xsd` | http://crd.gov.pl/wzor/2021/12/27/11148/schemat.xsd (JPK_V7M (2), deklaracja VAT-7 (22)) | `90cb53e1217449f3ebc671962922fd62f7a892cca26be46a6f5de3d0dc01b96b` |
| `JPK_V7K_2.xsd` | http://crd.gov.pl/wzor/2021/12/27/11149/schemat.xsd (JPK_V7K (2), deklaracja VAT-7K (16)) | `321d7f8e3c90065a40759d978087e952a73f9cdafec17281c27ba0ecda53e358` |
| `StrukturyDanych_v8-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2021/06/08/eD/DefinicjeTypy/StrukturyDanych_v8-0E.xsd | `ec0ee83d06b076c1ba4ad038f31aa0c35e3083fd19359fdb4c5cc20acaca4bba` |
| `ElementarneTypyDanych_v8-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2021/06/08/eD/DefinicjeTypy/ElementarneTypyDanych_v8-0E.xsd | `bf2a183d31da73dfb5605e919302083db0a813ee96f86d2b562c886ecc7b371c` |
| `KodyUrzedowSkarbowych_v7-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2021/06/08/eD/DefinicjeTypy/KodyUrzedowSkarbowych_v7-0E.xsd | `bb256afa9202c8db2fcdb01cb6d4f220011be5621e899a13e9125b82bd187ec9` |
| `KodyKrajow_v8-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2021/06/08/eD/DefinicjeTypy/KodyKrajow_v8-0E.xsd | `b7a3d01f05abdc7782e7fff6806859ed43d7883a12faf8c73ed69b817b7745ad` |

## Zasady

Pliki są zasobami wbudowanymi
`Vatowiec.Core.Application` (`JpkV7Schema`); importy rozwiązywane są wyłącznie z tych zasobów, nigdy z sieci.
Nowa wersja wzoru = nowe pliki obok, testy i wpis w ADR.
