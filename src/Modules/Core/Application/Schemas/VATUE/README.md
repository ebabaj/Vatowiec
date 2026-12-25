# Schematy VAT-UE i VAT-UEK Ministerstwa Finansów (ADR-096)

Pliki pobrane 2026-12-25 bez zmian (bajt w bajt); główne schematy zapisane pod nazwą wzoru:

| Plik | Źródło | SHA-256 |
|---|---|---|
| `VAT-UE_5.xsd` | http://crd.gov.pl/wzor/2021/01/12/10293/schemat.xsd — VAT-UE (5), wersja schematu 2-0E | `26ef2a26f17754f522531521d483a0a6644e6e97b58ab71a21d217ceaba5b2f7` |
| `VAT-UEK_5.xsd` | http://crd.gov.pl/wzor/2021/01/26/10316/schemat.xsd — VATUEK (5), wersja schematu 2-1E | `6461c8b764cb206d77e362986b98d5ef32493eff8a9af7258e2a6be48a5e5a39` |
| `KodyKrajowUE_v3-0E.xsd` | http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2021/01/04/eD/KodyUE/KodyKrajowUE_v3-0E.xsd | `443b082a889f9569beaef52219e8021366f86989b1b79ca57b5adc08a1d2fd25` |

Oba główne schematy porównano z CRD 2026-12-25 — zgodne co do bajta. Słownika krajów nie dało się pobrać z CRD (adres przekierowuje na ePUAP),
więc pochodzi z archiwum internetowego i **nie jest potwierdzony z CRD**. Pozostałe schematy typów (v6-0E) są wspólne z `Schemas/JPKPD`.

Wersję wzoru według miesiąca wybiera `EuSummaryForms`; importy rozwiązuje `MfSchemas`, wyłącznie z zasobów programu, nigdy z sieci.
