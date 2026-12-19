# Schematy JPK_PKPIR, JPK_EWP i JPK_ST Ministerstwa Finansów (ADR-088)

Pliki pobrane 2026-12-19 bez zmian (bajt w bajt); główne schematy zapisane pod nazwą wzoru:

| Plik | Źródło | SHA-256 |
|---|---|---|
| `JPK_PKPIR_3.xsd` | gov.pl/web/kas/struktury-jpk-w-podatkach-dochodowych — JPK_PKPIR (3), wersja schematu 1-0 | `a09c8f5f0812fa78fb103366d77fd8e31b45e9f9cfdb0bdb33a3950e578a4498` |
| `JPK_EWP_4.xsd` | jw. — JPK_EWP (4), wersja schematu 1-0 | `0061478a2af63894bf2ea6293eaf6ebd3da18a26ab43076899a20d3c3f32a79b` |
| `JPK_ST_1.xsd` | jw. — JPK_ST (1), wersja schematu 1-2 | `e2f063617fb2c4ec5e477be992f9818a7f270939cb8d35915157d0a15f6fbe0d` |
| `JPK_PKPIR_2.xsd` | gov.pl/web/kas/struktury-jpk — JPK_PKPIR (2), wersja schematu 1-0 | `74f25166b471ea4aa3716f96f8e98f8ed588f82fbb546300bf4f3d89e86b65ba` |
| `JPK_EWP_3.xsd` | jw. — JPK_EWP (3), wersja schematu 1-1 | `1a69488beea8b34cc57c28eeeecb06b6ddc931821bc069b7c2288379de6bdd66` |
| `JPK_EWP_2.xsd` | jw. — JPK_EWP (2), wersja schematu 1-1 | `4e9a21f265c7867436f4cfabef34b72ec562ad139d3147fd5b784add8978a9fe` |
| `JPK_EWP_1.xsd` | jw. — JPK_EWP (1), wersja schematu 1-0 | `99609a92c676e99d17df192a059bc427633638a3d83365d802e61ae9d9be8a39` |
| `ElementarneTypyDanych_v4-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2016/01/25/eD/DefinicjeTypy/ElementarneTypyDanych_v4-0E.xsd | `f755041536245044d113306a7611c1a44a7f6a1024a00cf11ec05973b11bf039` |
| `ElementarneTypyDanych_v6-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2020/03/11/eD/DefinicjeTypy/ElementarneTypyDanych_v6-0E.xsd | `6dde449a89e2515d622ae23c0804d08d5e1c1fcd2b51ef5c342314744e7e9886` |
| `KodyCechKrajow_v3-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2013/05/23/eD/KodyCECHKRAJOW/KodyCechKrajow_v3-0E.xsd | `4087f29027b69099397d34b276f9e26c7d6c1d835d988105b0f96df754ab321c` |
| `KodyKrajow_v4-1E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2016/01/25/eD/DefinicjeTypy/KodyKrajow_v4-1E.xsd | `02275945cbdbca7b3f92e6d6ef034987ccd029b73a2c0d015294a2872e141d28` |
| `KodyKrajow_v6-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2020/03/11/eD/DefinicjeTypy/KodyKrajow_v6-0E.xsd | `ab0be78e7874d819e42ce2c28ac8c46f6eef68110dff3644bb0d8c3fae7d85f8` |
| `KodyUrzedowSkarbowych_v4-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2016/01/25/eD/DefinicjeTypy/KodyUrzedowSkarbowych_v4-0E.xsd | `f12b96a080f32cf1b07e42764680c3c3983433e516342c50060b9738d671bc0a` |
| `KodyUrzedowSkarbowych_v6-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2020/03/11/eD/DefinicjeTypy/KodyUrzedowSkarbowych_v6-0E.xsd | `e6c8f205620ae9f84a468f5f61bd78c332e0a37f8af462d2bab6cf6eb06b8e48` |
| `StrukturyDanych_v4-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2016/01/25/eD/DefinicjeTypy/StrukturyDanych_v4-0E.xsd | `a552ffb48be94a6825e4633f32fbed49e0b9f7684a987798ea80f19dbb640dbc` |
| `StrukturyDanych_v6-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2020/03/11/eD/DefinicjeTypy/StrukturyDanych_v6-0E.xsd | `9102df97681d999091dcc2ae523497de9b65a6933078552192e92fd8d5ab2a08` |

Wzory z 2026 r. korzystają też z typów v10-0E z `Schemas/FA3` i słownika urzędów z `Schemas/KUS`. Pliki są zasobami wbudowanymi
`Vatowiec.Core.Application` (`MfSchemas`, `JpkLedgerSchema`); importy rozwiązywane są wyłącznie z tych zasobów, nigdy z sieci.
Wersję wzoru według okresu wybiera definicja pliku (`JpkDefinitionDefaults`, ADR-089), a za okresy do 2025 r. — `JpkLedgerForms`. Nową wersję wzoru może dodać administrator
instalacji (Ustawienia instalacji → Pliki JPK) albo program: nowe pliki obok, definicja i testy.
