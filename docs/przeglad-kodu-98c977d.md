# Przegląd kodu VATowiec — zmiana 98c977d (2026-12-24)

Drugi przegląd z tego dnia, na stanie commita `98c977d`: 33 ustalenia (R01–R33). Raport przygotował Codex, a każde
ustalenie sprawdzono w kodzie przed poprawką. Poprzedni przegląd: [2026-12-24](przeglad-kodu-2026-12-24.md).

Właściciel zlecił poprawki w trzech etapach, z commitem i pushem po każdym („tak, wdrażaj etap 1, rób commity i pushe,
następnie etap 2 i 3”, 2026-12-24).

## Etap 1 — kwoty w ewidencjach i rozpoznawanie faktur (wdrożony 2026-12-24)

| | Co było źle | Co robi program teraz | Opis reguły |
|---|---|---|---|
| R03 | Pozycja bez kwoty netto wchodziła do księgi jako 0 zł albo w kwocie brutto. | Wstrzymuje propozycję i podaje nazwę pozycji. | ADR-082 §4 |
| R06 | Suma ulg na złe długi mogła przekroczyć fakturę. | Proponuje resztę, a serwer odrzuca nadmiar. | ADR-069 §7.11 |
| R07 | JPK_FA rozpoznawał fakturę po samym numerze. | Porównuje też datę i kwotę. | ADR-052 §6.2 |
| R09 | Korekta z JPK_FA wskazywała przypadkową z faktur o tym samym numerze. | Zostawia sam numer i prosi o wskazanie dokumentu. | ADR-052 §6.2 |
| R10 | Uzgodnienie VAT pomijało miesiące obecne tylko w Vatowcu. | Pokazuje je jako różnicę. | ADR-080 §4.8 |
| R19 | Prosty formularz pokazywał poprzedniego kontrahenta po zmianie na zakładce „Strony”. | Pokazuje kontrahenta z dokumentu. | ADR-092 §11.18 |
| R21 | Faktura wpisana bez wystawcy dostawała z importu drugi dokument. | Rozpoznaje ją po sprzedawcy i prosi o wystawcę. | ADR-055 §12 |
| R25 | Zmiana ujętego dokumentu mogła po cichu użyć stawki podstawowej ryczałtu. | Pyta o zgodę. | ADR-085 §3.2 |

Testy: `Review98c977dSqlTests` (na kodzie sprzed poprawek nie przechodzi żaden) oraz przypadki w testach kalkulatorów,
importu ze starego programu i formularza.

## Etap 2 — zgodność zapisu z tym, co widział użytkownik, kopie i pliki (wdrożony 2026-12-24)

| | Co było źle | Co robi program teraz | Opis reguły |
|---|---|---|---|
| R01 | CI pomijało testy instalacji na jednym komputerze, które nie potrzebują LocalDB. | Uruchamia je. | `CONTRIBUTING.md` |
| R05 | Podział groszy odliczenia mógł dać stawce kwotę ujemną. | Dzieli tylko to, co zostało. | ADR-085 §9 |
| R11 | Do deklaracji dało się dołączyć UPO innej deklaracji. | Porównuje numer i skrót pliku. | ADR-074 §6 |
| R12 | Koszt trafiał do księgi z kwotą VAT sprzed zmiany ewidencji. | Odrzuca zapis i prosi o nową propozycję. | ADR-082 §10 |
| R15 | Wznowiona kopia dostawała nowy skrót, także gdy plik się zmienił. | Sprawdza plik z zapisanym manifestem. | ADR-044, ADR-045 |
| R18 | Aktualizacja mogła zmienić bazę programu, zanim znalazła niezgodną bazę firmy. | Najpierw sprawdza wszystkie bazy. | ADR-091 |
| R20 | Prosty formularz nie wymieniał wszystkich niewidocznych danych. | Wymienia je. | ADR-092 §11.18 |
| R22 | Program mógł otworzyć albo nadpisać cudzy plik o tej samej nazwie. | Porównuje SHA-256 i zapisuje obok. | ADR-072 |
| R24 | Arkusz mógł mieć powtórzone albo brakujące wiersze. | Wykrywa zmianę listy i nie zapisuje arkusza. | ADR-057, ADR-094 |
| R26 | Zmiana daty pozycji przenosiła uwagi do innego wpisu przychodu. | Dopasowuje wpis po dacie i kwotach. | ADR-085 §9 |
| R27 | Wpis zbiorczy zapisywał dokument zmieniony po wczytaniu listy. | Pomija go z opisem. | ADR-082 §10, ADR-085 §9 |
| R28 | „Odznacz” zostawiało zaznaczone wiersze ukryte przez filtr. | Odznacza wszystkie. | ADR-082 §10 |

Testy: `Review98c977dSqlTests`, `CompanyBackupSqlTests`, `CompanyDeletionSqlTests`, `DeclarationSqlTests`, `PersonalSetupTests` oraz
testy kalkulatorów i ekranów.
