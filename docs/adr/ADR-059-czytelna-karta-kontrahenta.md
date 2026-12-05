# ADR-059: karta kontrahenta — czytelny układ, działania po prawej, rejestry bez zapisu, klawiatura

Data: 2026-12-05. **Status: PRZYJĘTY przez właściciela i wdrożony 2026-12-05** (decyzje w pkt 1;
układ zaproponował agent, właściciel go poprawił).

Źródło: uwagi właściciela do karty kontrahenta. Zmienia: ADR-021/029 (import z GUS tylko po wyborze
pól), ADR-058 pkt 4 („znaleziony — tylko porównanie”), wcześniejsze zachowanie zapisu (zapis zamykał
kartę). Nie zmienia praw, audytu ani zasady, że rejestr nigdy sam nie zapisuje danych.

## 1. Decyzje właściciela (2026-12-05)

1. **Przyciski działań w kolumnie po prawej** (panel operacji z ADR-057) — także na karcie
   kontrahenta, w podglądzie i w edycji. Przyciski są zawsze widoczne.
2. **Sprawdzić można zawsze** — w podglądzie i w edycji, bez zapisywania rekordu.
3. **W edycji wszystkie pola, które zwróci rejestr, uzupełniają się automatycznie**; o zapisie
   decyduje użytkownik.
4. Wartości z wyniku sprawdzenia (np. REGON) muszą dać się zaznaczyć i skopiować.
5. **Klawiatura ma działać logicznie** — strzałka w dół na liście przechodzi do następnego wiersza,
   a nie otwiera menu.

## 2. Wygląd karty

- **Nagłówek:** nazwa kontrahenta, pod nią jedna linia faktów — kod albo „Poza kartoteką (bez
  kodu)”, NIP / nr podatkowy, VAT UE, kraj, aktywny/nieaktywny, Id — i plakietka „Podgląd — dane
  tylko do odczytu”. Nazwa firmy jest w tytule okna i na pasku stanu, nie na karcie.
- **Zakładki** w zwykłym rozmiarze pisma.
- **Dane główne:** wiersze „etykieta po lewej — wartość po prawej” w sekcjach Dane podstawowe,
  Identyfikatory, Rejestry publiczne (środowisko MF/GUS/VIES i data stanu wykazu MF) i Grupa.
  Polskie etykiety (NIP / nr podatkowy, Numer VAT UE, IDWew (KSeF)), objaśnienia w dymkach. Błędy
  i wyniki kontroli tylko wtedy, gdy są; wynik kontroli identyfikatora dopiero po jej uruchomieniu.
- **Podgląd:** pola bez ramek, wartości jak tekst (da się je zaznaczyć i skopiować), pusta wartość
  jako „—”; bez wyszukiwania kontrahenta nadrzędnego; lista podmiotów grupy tylko, gdy są.
- **Weryfikacje:** po lewej historia sprawdzeń, po prawej wynik jako pary etykieta—wartość (puste
  pominięte; wartości do zaznaczenia i skopiowania). Wybór podmiotu (kilka z GUS) i ręczne
  przeniesienie pól (nazwa, REGON, pola adresu) — pod wynikiem.
- Style w `CardStyles.axaml` (klasy `card*`, `operation`), dołączonym do okna.

## 3. Działania po prawej

Panel operacji karty (`ContractorCardOperations`):

- podgląd: **Edytuj**; edycja: **Zapisz (Ctrl+S)** (Dane główne), **Zapisz pozycję** / **Anuluj
  pozycję** (adres, kontakt, rachunek w edycji), **Sprawdź numery** (lokalna kontrola identyfikatorów);
- zawsze: **Pobierz z GUS**, **Sprawdź VAT UE**, **Podatnik VAT (MF)**, **Status VAT (WL2)**,
  **DataPort (GUS)** — dostępne z prawem `VerifyRegistries` dla zapisanego kontrahenta;
- **Zamknij (Esc)**.

Przyciski zapisu i rejestrów zniknęły z treści formularza. Identyfikatory automatyzacji bez zmian
(`SaveContractor`, `VerifyGus`, `CancelContractor` …).

## 4. Rejestry bez zapisu i automatyczne uzupełnianie

- `VerificationRequest` ma opcjonalne `TaxId`, `VatEuId`, `CountryCode` — numery z formularza
  (także niezapisane). Serwer usuwa z nich spacje, myślniki i kropki, zamienia litery na wielkie
  i sprawdza **te** numery; brak pola (`null`) = numery zapisane, pusty tekst = brak numeru.
  `audit.ExternalVerifications` zapisuje faktycznie sprawdzone numery (jak dotąd: snapshot
  wejścia), więc z historii zawsze wiadomo, czego dotyczył wynik. Wersja wiersza kontrahenta nadal
  wiąże sprawdzenie z zapisanym kontrahentem; nowy, jeszcze niezapisany kontrahent nie ma
  historii — „Nowy” od NIP (ADR-058) zapisuje go przed sprawdzeniem.
- Klient wysyła numery z formularza w edycji; w podglądzie — bez nich (numery zapisane).
  Dotychczasowa blokada „Najpierw zapisz lub porzuć zmiany” została usunięta (zostaje tylko dla
  sprawdzenia rachunku w wykazie MF — sprawdzany jest zapisany rachunek).
- **Edycja:** wynik zakończony powodzeniem (bez kilku podmiotów do wyboru) od razu trafia do
  szkicu: nazwa i REGON, gdy różnią się od karty; adres — jako szkic **nowego** adresu (rodzaj
  „Adres rejestrowy”, domyślny, gdy kontrahent nie ma domyślnego), tylko gdy kontrahent nie ma
  już takiego aktywnego adresu. Dotychczasowe adresy się nie zmieniają (ADR-050). Komunikat
  wymienia uzupełnione pola; nic nie jest zapisywane. Na karcie widać „Nowy adres z rejestru”
  z przyciskiem „Odrzuć adres”.
- **Podgląd** (albo błąd usługi, albo kilka podmiotów z GUS): wynik na zakładce Weryfikacje, karta
  bez zmian.
- **Zapisz** zapisuje dane główne, a potem — jeśli czeka — adres z rejestru (dwa zwykłe zapisy
  z audytem, jak przy ręcznym dodaniu adresu).

## 5. Zapis nie zamyka karty

Po zapisie karta zostaje otwarta (w edycji) z zapisanymi danymi; nowy kontrahent od razu ma
dostępne zakładki adresów, kontaktów itd. Kartę zamyka Esc / „Zamknij”; lista odświeża się
i wraca na ten sam wiersz.

## 6. Klawiatura

- Po zamknięciu menu (wybór pozycji albo Esc) i po zmianie ekranu kursor trafia do treści: na
  zaznaczony wiersz tabeli (pierwszy, gdy nic nie zaznaczono), do pola Kod karty w edycji albo do
  zakładek karty w podglądzie (`MainWindow.FocusContent`). Strzałki chodzą więc po wierszach.
- Program nie zabiera kursora z pola, w którym użytkownik pisze (wyszukiwanie, edycja komórki,
  filtr), chyba że właśnie zamknięto menu.
- Esc zamyka kartę i wraca na ten sam wiersz listy; Esc zamyka też panel „Nowy”.

## 7. Testy

- `VerificationDesktopTests.Gus_InEditFillsDraftAutomatically_InPreviewOnlyShowsResult` —
  podgląd: wynik bez zmian karty i bez numerów w żądaniu; edycja: niezapisany NIP w żądaniu,
  nazwa i REGON w szkicu, bez zapisu.
- `DataPortDesktopTests.DataPort_InEditFillsDraftAndAddressIsSavedWithMainData` — adres z rejestru
  zapisuje się razem z danymi głównymi.
- `IdentifierRegistryIntegrationTests.Registries_CheckUnsavedNumbersFromFormAndRecordWhatWasChecked`
  (SQL) — serwer sprawdza i zapisuje w historii numer z formularza, kontrahent bez zmian; pusty
  numer nie oznacza zapisanego.
- Testy zapisu (`ContractorDesktopTests`, `ContractorModelV2IntegrationTests` …) — karta zostaje
  otwarta po zapisie.
- `WorkspaceUiTests` (natywne okno) — działania w kolumnie po prawej w podglądzie, kursor na
  wierszu listy po zamknięciu karty i po zamknięciu menu, sprawdzenie w podglądzie (zakładka
  Weryfikacje) i w edycji (uzupełnienie formularza); zrzuty `contractor-card-preview.png`,
  `contractor-verification.png`, `contractor-card-edit.png`, `contractor-card-edit-gus.png`.
