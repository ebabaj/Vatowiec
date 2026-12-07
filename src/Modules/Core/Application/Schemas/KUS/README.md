# Słownik kodów urzędów skarbowych MF (ADR-067)

Plik pobrany 2026-12-07 bez zmian (bajt w bajt) z crd.gov.pl:

| Plik | Źródło | SHA-256 |
|---|---|---|
| `KodyUrzedowSkarbowych_v8-0E.xsd` | https://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/01/05/eD/KodyUrzedowSkarbowych/KodyUrzedowSkarbowych_v8-0E.xsd (typ `TKodUS`, 400 kodów; importowany przez JPK_V7M(3)/JPK_V7K(3)) | `af27f583ea1ceb44ed37e0ec0d9bfdf2bfda74aadd5841ccbf0fc241175c2e91` |

Plik jest zasobem wbudowanym `Vatowiec.Core.Application` (`TaxOfficeCatalog`); z niego migracja System wypełnia
słownik `ref.TaxOffices`. Nowa wersja słownika MF = nowy plik obok (stary zostaje), nowa migracja System: kody
nieobecne w nowej wersji dostają `IsActive = 0` (nie usuwamy — dawne deklaracje i korekty).
