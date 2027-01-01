# ADR-112: Naprawa NIP i numeru VAT UE kontrahenta z dokumentami

- **Status:** PRZYJĘTY i wdrożony 2027-01-01 — polecenie właściciela: „Dla istniejących kontrahentów przygotuj kontrolowaną operację naprawy błędnej klasyfikacji lub identyfikatora.
  […] Nie usuwaj po prostu zabezpieczenia z ADR-062. Rozróżnij naprawę danych tego samego podmiotu od zmiany tożsamości kontrahenta”.
- **Data:** 2027-01-01
- **Powiązane:** ADR-062 (blokada numerów tożsamości), ADR-063 (numer VAT UE polskiego kontrahenta), ADR-080 (import ze starego VATowca), ADR-069 i ADR-075 (ewidencja VAT i JPK_V7),
  ADR-096 (VAT-UE), ADR-081 (zamknięte okresy), ADR-099 (wysyłka do KSeF)

## 1. Problem

Stary VATowiec miał jedno pole na numer podatkowy, bez informacji, czym ten numer jest. Import przenosił numer do pola „VAT UE” tylko wtedy, gdy miał prefiks kraju. Numer kontrahenta z UE
zapisany bez prefiksu trafiał do pola „NIP / nr podatkowy”. Takiego kontrahenta nie obejmuje informacja VAT-UE i nie da się go sprawdzić w VIES, a poprawić numeru nie pozwala ADR-062,
bo kontrahent ma już dokumenty.

Numer jest tylko na karcie, a dokumenty czytają go na bieżąco. Zwykłe odblokowanie pola zmieniłoby więc po cichu wszystkie dokumenty, także z zamkniętych miesięcy i wysłanych plików.

## 2. Decyzja

1. **Blokada z ADR-062 zostaje** w tabeli, na karcie i w imporcie. Numer kontrahenta z dokumentami zmienia wyłącznie osobna operacja „Napraw numer…” na karcie (`ContractorNumberRepairService`).
2. **Dwa rodzaje naprawy** (`ContractorNumberRepair.Kind`):
   - **błędne miejsce zapisu** — znaki numeru są te same po odjęciu prefiksu kraju i znaków rozdzielających (np. `123456789` → `DE123456789`); to na pewno ten sam podmiot;
   - **błędny numer** — znaki są inne. Użytkownik potwierdza, że to ten sam podmiot, i pisze, skąd to wiadomo. Inny podmiot to nadal nowy kontrahent.
3. **Zakres** wybiera użytkownik: tylko kartoteka, wszystkie dokumenty, które wolno poprawić, albo dokumenty wystawione od wskazanej daty.
4. **Dokument, którego operacja nie zmienia, zachowuje dawny numer** w tabeli `doc.DocumentPartyNumbers` (dokument, kontrahent, oba numery). Wiersz powstaje tylko wtedy, gdy numer
   dokumentu różni się od karty. Numer strony dokumentu podaje wyłącznie `KeptPartyNumbers`; w SQL tę samą regułę mają `DocumentTableQuery` i `VatEntryTableQuery`.
5. **Najpierw podgląd.** Pokazuje stare i nowe wartości, liczbę dokumentów do zmiany i pozostawionych, listę dokumentów z powodem oraz skutki. Zapis przyjmuje tylko dane z podglądu
   (`PlanToken`); gdy w międzyczasie coś się zmieniło, program prosi o ponowny podgląd.

## 3. Czego operacja nie zmienia

| Dane | Co się dzieje |
| --- | --- |
| oryginał faktury z KSeF | bez zmian; przy sprzedaży program przypomina o fakturze korygującej |
| dokument wysłany z programu do KSeF | zachowuje dawny numer |
| dokument ujęty w zamkniętym miesiącu VAT albo PIT | zachowuje dawny numer |
| wytworzony i wysłany plik JPK, VAT-UE | bez zmian; program podaje miesiące do sprawdzenia korekty |
| kwoty, rejestry, kategorie, daty | bez zmian |
| numer wpisany ręcznie w księdze | bez zmian; zmienia się tylko kopia równa dawnemu numerowi |
| własna firma i IDWew | poza operacją |

Dokument z wysłanej ewidencji VAT, której miesiąc nie jest zamknięty, można zmienić — program nie blokuje korekt (ADR-092), tylko mówi, że plik ma dawny numer. Kalendarz terminów pokazuje
wtedy „Sprawdź korektę”.

## 4. Skutki pokazywane przed zapisem

- **JPK_V7** — czy zmieni się kraj albo numer w pliku, w których miesiącach i które pliki są już wysłane. Przy samym błędnym miejscu zapisu plik zwykle się nie zmienia.
- **VAT-UE** — miesiące, które obejmą nowy numer, i złożone informacje do sprawdzenia pod kątem VAT-UEK.
- **Księga i ewidencja przychodów** — liczba wpisów z kopią dawnego numeru i wysłane pliki roczne.
- **KSeF** — liczba dokumentów z numerem KSeF.
- **VIES** — ostatni wynik sprawdzenia nowego numeru albo przypomnienie, że go nie sprawdzano. Program sam niczego nie sprawdza; jest operacja „Sprawdź w VIES”.

## 5. Uprawnienia i historia

- Podgląd wymaga prawa do podglądu kontrahentów; listy dokumentów bez prawa do dokumentów nie ma, są same liczby. Zapis wymaga edycji kontrahentów, a zmiana dokumentów — także edycji dokumentów.
- Ostrzeżenia o numerze (zła suma, format, powtórzony numer) potwierdza użytkownik z prawem do zapisu mimo ostrzeżeń.
- Zapis jest jedną transakcją pod blokadami kontrahentów, dokumentów, ewidencji VAT i księgi, z kluczem operacji. W historii jest zmiana karty, opis naprawy (rodzaj, zakres, liczby, uzasadnienie)
  i osobny wpis przy każdym zmienionym dokumencie i wpisie księgi.

## 6. Kolejne importy ze starego VATowca

Numer bez prefiksu u kontrahenta z kraju UE, który po dodaniu prefiksu pasuje do wzoru numeru VAT UE tego kraju, jest teraz „do decyzji”. Program proponuje „numer VAT UE”, ale sam tego nie zakłada:
w części krajów krajowy numer podatkowy wygląda tak samo. Propozycję zatwierdza użytkownik, także dla wielu wierszy naraz. Numer niepasujący do wzoru i numer spoza UE trafia jak dotąd do pola
„NIP / nr podatkowy”. Decyzja jest w `legacy.ContractorDecisions.IsVatEu`.

Kontrahentów przeniesionych wcześniej import nie poprawia — robi to „Napraw numer…”.

## 7. Poza zakresem

- Naprawa wielu kontrahentów jedną operacją. Skutki podatkowe trzeba obejrzeć przy każdym osobno.
- Łączenie dwóch kart tego samego podmiotu.

## 8. Wdrożenie

Migracja bazy firmy `ContractorNumberRepairAdr112` tylko dodaje tabelę i kolumnę; istniejących danych nie zmienia. Przy wydaniu trzeba zwiększyć `VatowiecSchema`. Nowa ścieżka, która czyta numer
strony dokumentu, musi użyć `KeptPartyNumbers`. Testy: `ContractorNumberRepairTests`, `ContractorNumberRepairSqlTests`.
