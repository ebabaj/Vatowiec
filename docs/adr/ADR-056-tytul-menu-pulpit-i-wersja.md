# ADR-056: tytuł okna, menu IMPORTY i POMOC, pulpit oraz numer wersji

Data: 2026-12-05. **Status: PRZYJĘTY przez właściciela i wdrożony 2026-12-05.**

Źródło: dyktowane poprawki interfejsu [docs/ui-poprawki-2026-12.md](../ui-poprawki-2026-12.md),
punkty 1–3. Zmienia: ADR-042 (menu KARTOTEKI / SŁOWNIKI / FIRMA / KONTO, kartoteka
kontrahentów jako ekran startowy firmy).

## 1. Decyzje właściciela

- **Tytuł okna:** `VATowiec — <nazwa otwartej firmy>`; nazwa z listy wyboru firm (katalog
  firm w `Vatowiec_System`), nie nazwa kontrahenta 0. Bez otwartej firmy — samo `VATowiec`.
- **Menu:** KARTOTEKI, DOKUMENTY, IMPORTY, SŁOWNIKI, FIRMA, POMOC, KONTO.
  - IMPORTY (nowe): „Import z JPK (rejestr VAT, faktury)” i „FakturaXL — pobieranie
    dokumentów”, przeniesione z DOKUMENTÓW bez zmiany działania.
  - DOKUMENTY: Dokumenty, Faktury z KSeF.
  - POMOC (nowe): „O programie” i „Licencje”. Właściwa pomoc (instrukcja) powstanie później.
- **Pulpit:** po otwarciu firmy program pokazuje pulpit, a nie kartotekę kontrahentów.
  Na razie pusty: nazwa firmy i „Wybierz pozycję z menu.”; przypomnienie o kopii zapasowej
  widać na pulpicie. Zawartość i konfiguracja pulpitu przez użytkownika — osobny etap.
- **Numer wersji:** `wydanie.poprawka.wersja bazy`, obok data kompilacji. Wersja bazy to
  jeden wspólny numer schematu bazy systemowej i baz firm, zwiększany o 1 w każdym wydaniu,
  które zmienia którąkolwiek z nich. Nie było jeszcze żadnego wydania; pierwsze: `0.1.1`.

## 2. Rozwiązanie

- `Directory.Build.props`: `VatowiecRelease`, `VatowiecFix`, `VatowiecSchema` →
  `Version` wszystkich projektów (wcześniej tylko Desktop miał `0.1.0-preview`).
  `ProductVersionInfo` (SharedContracts) odczytuje numer z zestawu; datą kompilacji jest
  czas zapisu pliku zestawu — bez znacznika czasu w kodzie, żeby zwykłe budowanie nie
  kompilowało wszystkich projektów od nowa.
- API: `GET /api/v1/about` (zalogowany) — wersja serwera, numer schematu, data kompilacji,
  ostatnia wykonana migracja `Vatowiec_System`; `GET /api/v1/companies/{id}/about` — ostatnia
  wykonana migracja bazy firmy, przez `CompanyDatabaseResolver` z prawem `ViewProfile`
  (te same kontrole firmy, profilu i historii migracji co przy innych odczytach).
- Klient: „O programie” pokazuje wersję klienta i serwera, numer wersji bazy, ostatnią
  migrację bazy systemowej i bazy otwartej firmy (niedostępne dane jako „niedostępne”).
  „Licencje” pokazuje licencję VATowca (MIT), `THIRD-PARTY-NOTICES.md` i pliki licencji
  kopiowane przy budowaniu do `licenses/` obok programu (dla klienta dodatkowo LICENSE
  VATowca, Avalonia, MicroCom, Tmds.DBus) oraz informację o licencji MIT bibliotek .NET.
- Pulpit: flaga `contractorsScreen` w `MainViewModel` — kartotekę kontrahentów otwiera
  wyłącznie KARTOTEKI → Kontrahenci; zamknięcie innych ekranów wraca na pulpit.
  `IsDashboard` gdy otwarta firma i żaden ekran. Przypomnienie o kopii — na pulpicie
  i w kartotece.

## 3. Znane braki

- `THIRD-PARTY-NOTICES.md` opisuje dziś tylko IbanNet i libphonenumber-csharp. Pakiety
  klienta SkiaSharp, HarfBuzzSharp i natywne ANGLE (zależności Avalonia) nie mają jeszcze
  opisu ani plików licencji w `licenses/`. Uzupełnienie — przed pierwszym wydaniem, na
  podstawie licencji z konkretnych wersji pakietów (bez zgadywania).

## 4. Testy

- `DesktopTests.OpeningCompany_ShowsDashboard_TitleHasCompanyName_ContractorsOnlyFromMenu`,
  `ProductVersion_UsesReleaseFixAndSchemaNumber`, `Licenses_ListVatowiecFirst_…`,
  `About_WithoutServer_…`.
- Testy klienta, które sprawdzały kartotekę zaraz po otwarciu firmy, otwierają ją jawnie
  (`NavigateContractors`), jak użytkownik z menu. Zamknięcie kopii zapasowych wraca na pulpit.
