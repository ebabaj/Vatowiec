# ADR-025 — walidacja rachunków przez IbanNet

Data: 2026-10-23. Status: przyjęty i wdrożony na zlecenie użytkownika.
Wymagania: ORG-003/004/005/008, kartoteka kontrahentów; rozwinięcie ADR-018/020.

## Decyzja

Zastępujemy uproszczoną regułę `bank-text-v1` z ADR-020 adapterem oficjalnego
pakietu IbanNet 6.2.0 w Infrastructure. Wersja jest ustalona centralnie
w Directory.Packages.props. Application definiuje IBankAccountValidator i wynik
niezależny od biblioteki. Domain, Avalonia i kontrakty nie zależą od IbanNet.
Nie zmieniamy schematu SQL ani innych integracji.

Usuwamy separatory białych znaków, stosujemy wielkie litery. Dokładnie 26 cyfr
traktujemy jako polski NRB: tylko kopia do walidacji otrzymuje PL. Zapis zachowuje
26 cyfr. Zapis IBAN rozpoznajemy po dwóch literach kraju i przynajmniej jednej
cyfrze w dwuznakowym polu kontrolnym; rozpoznany krótki prefiks (np. PL) także
przekazujemy do walidacji. Sam początek DE w DEMO-LOCAL nie oznacza IBAN.
Tak rozpoznany numer podlega
regułom kraju, struktury i sumy kontrolnej biblioteki. Pozostałe formaty są
oznaczone jako spoza IBAN i niezweryfikowane. Nie ustalamy kraju z waluty ani
z danych kontrahenta. Błędny lub nieobjęty standardem numer wymaga ostrzeżenia,
a nie bezwarunkowej blokady. Ograniczenia długości kolumn i uprawnienia pozostają.
Poprawny wynik nie potwierdza istnienia rachunku, właściciela, banku ani BIC.

Zapis ponownie waliduje po stronie serwera. WarningHash wiąże wynik, wersję
reguł, binaria biblioteki (wersja informacyjna i MVID), dane, firmę, wykonawcę,
klucz operacji i rowversion. Zmiana reguł wymusza nowe świadome potwierdzenie.
AcceptWarnings nadal jest wymagane; zaakceptowane odstępstwo i wersja reguł
trafiają atomowo do istniejącego audytu. Skuteczne ponowienie już zapisanego POST
nadal zwraca jego trwały wynik, bez nowego rekordu i audytu. To nie jest nowy zapis.

API zwraca wynik również z odczytem rachunku. POST bank-accounts/validate
sprawdza firmę, kontrahenta, ViewContractors i CSRF; nie zapisuje danych.
Avalonia pokazuje wynik serwera obok numeru; zmiana numeru usuwa stary wynik
i potwierdzenie. Istniejące konflikty, izolacja i idempotencja pozostają.

## Aktualizacje i dystrybucja

Dependabot sprawdza co tydzień tylko IbanNet, najwyżej jeden PR (od 2026-12-12 także poprawki
`Microsoft.Data.SqlClient` 7.1.x — ADR-077; łącznie najwyżej dwa PR, po jednym na pakiet). Brak
automatycznego zatwierdzania/scalania. Aktualizacja pakietu i reguł krajowych
wymaga testów i publikacji nowej wersji VATowca; brak pobierania reguł w runtime.
Licencja Apache-2.0 i informacja o autorze są kopiowane do build/publish programów
przez Directory.Build.targets. Sprawdzono nuspec, archiwum i oficjalny tag 6.2.0:
brak dodatkowego NOTICE. Nie zmieniamy licencji własnego kodu.

Aktualizacja 2026-11-22: IbanNet 6.2.1 (PR Dependabota, wydanie z 2026-11-04,
commit 845cf64e9280facceedd7ebd4be2640edf0e7d5d). Jedyna zmiana reguł: przywrócony
identyfikator oddziału dla PT (regresja 6.2.0); struktura BBAN i sumy kontrolne
bez zmian. Licencja Apache-2.0 i LICENSE.md bez zmian, brak NOTICE w paczce i tagu.
Zmiana wersji/MVID biblioteki zmienia RuleVersion, więc niezapisane potwierdzenia
ostrzeżeń sprzed aktualizacji wymagają ponownego potwierdzenia (zgodnie z decyzją).

Aktualizacja 2026-12-21: IbanNet 6.3.1 (PR Dependabota #3, wydanie z 2026-12-19,
commit c89b02a75fd097a5fe9d5e6c5c94b36dcbc89f48). Rejestr SWIFT r103 (wrzesień 2026)
zamiast r102 — porównanie obu plików rejestru: jedyna zmiana reguł to Brazylia
(identyfikator banku `8!c` zamiast `8!n`, przedostatni znak BBAN `1!c`), poza tym tylko
dane kontaktowe rejestrów BR i BH; PL i pozostałe kraje bez zmian. Poprawka 6.3.1 dotyczy
generatora IBAN, którego VATowiec nie używa. Dla net10.0 pakiet nie ma zależności.
Licencja Apache-2.0 i LICENSE.md bez zmian (ten sam SHA-256), brak NOTICE w paczce i tagu.
RuleVersion zmienia się jak przy 6.2.1.

Aktualizacja 2026-12-30: IbanNet 6.4.0 (PR Dependabota #7, commit wydania
8e56484856902d9fa0e88d28cfe57f29b09c6369). Zmiany dotyczą rejestracji usług, parsera rejestru
i kolejności wyliczania krajów; stare sposoby tworzenia walidatora mają zniknąć w 7.0.
Porównanie 6.3.1 i 6.4.0: te same struktury IBAN, BBAN, banku i oddziału dla 88 krajów
oraz te same wyniki `IBankAccountValidator` dla przykładu każdego kraju i jego przekształceń
(zmiana jednego znaku, długości). Użycie `IbanValidator` w VATowcu kompiluje się bez ostrzeżeń.
Dla net10.0 pakiet nie ma zależności. Licencja Apache-2.0 i LICENSE.md bez zmian
(ten sam SHA-256), brak pliku NOTICE w paczce. RuleVersion zmienia się jak przy 6.2.1.

## Kryteria akceptacji

NRB/PL, DE/GB/FR, checksum, długość, kraj, znaki, non-IBAN i normalizacja;
SQL/API: potwierdzenie, zmiana reguł/danych, uprawnienia, audyt, retry, konflikty
i firmy A/B. Build, pełny runner oraz rzeczywista zakładka Avalonia. Wyników
formatu nie utożsamiamy z urzędową weryfikacją MF.

Źródła: [NuGet 6.2.0](https://www.nuget.org/packages/IbanNet/6.2.0),
[wydanie i licencja](https://github.com/skwasjer/IbanNet/tree/v6.2.0),
[Dependabot](https://docs.github.com/en/code-security/reference/supply-chain-security/dependabot-options-reference).
