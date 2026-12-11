# Schematy JPK_V7M(3) i JPK_V7K(3) Ministerstwa Finansów (ADR-075)

Pliki pobrane 2026-12-11 bez zmian (bajt w bajt) z crd.gov.pl; główne schematy zapisane pod nazwą wzoru:

| Plik | Źródło | SHA-256 |
|---|---|---|
| `JPK_V7M_3.xsd` | https://crd.gov.pl/wzor/2025/12/19/14090/schemat.xsd (JPK_V7M (3), wersja schematu 1-0E, deklaracja VAT-7 (23)) | `1870324001ba1318f0535841b963571e970b45ef32ba5ca3d433f0dc5da412df` |
| `JPK_V7K_3.xsd` | https://crd.gov.pl/wzor/2025/12/19/14089/schemat.xsd (JPK_V7K (3), wersja schematu 1-0E, deklaracja VAT-7K (17)) | `3e7b70f30debf7ffe35127ac694b465004a45c0786b3267a92d91c7c29595d34` |
| `StrukturyDanych_v12-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/09/13/eD/DefinicjeTypy/StrukturyDanych_v12-0E.xsd | `01c45f7515f46cfa9bec843feef1409c126af3bee4d4e25f0325ae6323a9d512` |
| `KodyKrajow_v13-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2023/09/06/eD/KodyKrajow/KodyKrajow_v13-0E.xsd | `447efc6e1a84de71d433666c60635856b8e01f090e5eedb3410b1afe545f8117` |

Trzeci import, `KodyUrzedowSkarbowych_v8-0E.xsd`, jest w `Schemas/KUS` (ADR-067). Pliki są zasobami wbudowanymi
`Vatowiec.Core.Application` (`JpkV7Schema`); importy rozwiązywane są wyłącznie z tych zasobów, nigdy z sieci.
Nowa wersja wzoru = nowe pliki obok, testy i wpis w ADR.
