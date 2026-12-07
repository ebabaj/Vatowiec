# Schemat FA(3) Ministerstwa Finansów (ADR-065)

Pliki pobrane 2026-12-07 bez zmian (bajt w bajt) z crd.gov.pl:

| Plik | Źródło | SHA-256 |
|---|---|---|
| `schemat.xsd` | https://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd (FA (3), wersja schematu 1-0E) | `b646b6b525f51adf1bb2545f111fc8ca6e7aa6dd2f98948f1667d3695c06d958` |
| `StrukturyDanych_v10-0E.xsd` | https://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/01/05/eD/DefinicjeTypy/StrukturyDanych_v10-0E.xsd | `1137ce6e3c11c2b9ef3f05e4e72d6dcd6b4fa94908ea558f2ba15de0259bb2aa` |
| `ElementarneTypyDanych_v10-0E.xsd` | https://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/01/05/eD/DefinicjeTypy/ElementarneTypyDanych_v10-0E.xsd | `8a531cb181d3e298d11b28766655ae91fee2d7851440095932ffc82137ed2be1` |
| `KodyKrajow_v10-0E.xsd` | https://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/01/05/eD/DefinicjeTypy/KodyKrajow_v10-0E.xsd | `1d41a1b3184188f2d20a51d3afde26204dda182ec5dacf018204dcc9870dc644` |

Pliki są zasobami wbudowanymi `Vatowiec.Core.Application` (`KsefFaSchema`); importy rozwiązywane są
wyłącznie z tych zasobów, nigdy z sieci. Nowa wersja wzoru = nowe pliki, testy i wpis w ADR.
