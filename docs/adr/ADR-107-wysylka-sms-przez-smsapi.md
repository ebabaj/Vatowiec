# ADR-107 — wysyłka SMS przez serwis SMSAPI

Status: **PRZYJĘTY** 2026-12-27, **wdrożenie wstrzymane do osobnego polecenia** (właściciel: „akceptuję ADR-107 bez wdrażania”). Niczego nie wysłano. Podstawa: polecenie właściciela 2026-12-27 („https://www.smsapi.pl/sms-api — może jeszcze tu opracuj
dokumentację, zasady te same”), ta sama funkcja co w ADR-104, ADR-105 i ADR-106.
Źródła odczytane 2026-12-27: dokumentacja SMS API i opis OpenAPI, cennik, pomoc, regulamin z 21.07.2026 z umową powierzenia, polityka prywatności oraz kod oficjalnych bibliotek SMSAPI
dla C# (3.0.0 z 20.10.2026) i Javy. Działanie API znamy tylko z tych źródeł, bez próby na koncie.
Powiązane: [ADR-104](ADR-104-wysylka-sms-przez-iphone.md) (funkcja i zasady), [ADR-105](ADR-105-wysylka-sms-przez-sms-fly.md) (budowa wspólna dla bramek), [ADR-106](ADR-106-wysylka-sms-przez-justsend.md), ADR-100 (terminy podatkowe).

## 1. Propozycja w skrócie

SMS o podatkach do zapłaty wysyła usługa Operations przez internetową bramkę SMSAPI. Ekran, treść, odbiorcy i zasady są takie jak w ADR-104 §5, a budowa taka jak w ADR-105.

| | SMS-fly (ADR-105) | JustSend (ADR-106) | SMSAPI |
|---|---|---|---|
| Cena netto za część SMS | 0,069 zł | 0,09 zł z własną nazwą | 0,17 zł (doładowanie 49–499,99 zł) |
| Na start | 10 SMS-ów | 50 SMS-ów | 50 SMS-ów: 12 po rejestracji, 38 po podaniu danych firmy |
| Najmniejsze doładowanie netto | Nie ustalono | 50 zł | 49 zł, **ważne 12 miesięcy od ostatniej płatności** |
| Umowa | Konto, dokumenty do nazwy, osobna umowa powierzenia | Regulamin podpisany elektronicznie, do 5 dni roboczych | Rejestracja w serwisie, pierwsza płatność przelewem z konta firmy |
| Po zerwaniu połączenia | Bezpieczne powtórzenie przez 3 minuty | Szukanie wiadomości w historii | **Bezpieczne powtórzenie przez 24 godziny**, opisane w dokumentacji (§3.1) |
| Stan doręczenia | Zapytanie z dokumentacji | Zapytanie z dokumentacji | Zapytanie znane tylko z oficjalnych bibliotek (§3.2) |
| Próba bez wysyłania | Nie opisano | Nie | Tak, parametr `test=1` |
| Brak środków | Odmowa | Wysyłka czeka „do opłacenia” | Odmowa, nic nie zostaje |

**Zalecenie: jeżeli cena jest do przyjęcia, z trzech bramek wybrać SMSAPI.** Najlepiej chroni przed podwójnym SMS-em, a to najtrudniejsza część tej funkcji. Da się ją też sprawdzić
bez wysyłania, a umowa jest prosta. Ceną jest prawie dwukrotnie droższy SMS niż w JustSend: przy 100 częściach miesięcznie 17 zł zamiast 9 zł netto. Przy kilku SMS-ach miesięcznie
rzeczywistym kosztem jest doładowanie 49 zł netto raz w roku, bo niewykorzystane środki przepadają.

## 2. Funkcja dla użytkownika

Obowiązuje ADR-104 §5 i ADR-105 §2: operacja „Wyślij SMS do właściciela” na ekranie „Terminy podatkowe”, podgląd z treścią, nadawcą, liczbą części i kosztem, pisownia bez polskich
liter do wyboru, bez wysyłki samoczynnej. Różnice:

1. **Koszt nie przekroczy pokazanego w podglądzie.** Program podaje serwisowi zatwierdzoną liczbę części (`max_parts`), a przy pisowni bez polskich liter także `nounicode`. Gdyby
   wiadomość wyszła dłuższa, SMSAPI ją odrzuci, zamiast policzyć więcej.
2. **SMS nie przyjdzie po czasie.** Jeżeli telefon jest wyłączony, serwis próbuje doręczyć wiadomość przez 24 godziny (`expiration_date`), potem podaje „Przedawniona”.
3. **Odwołania nie ma.** SMSAPI pozwala usunąć tylko wiadomość zaplanowaną, a program wysyła od razu.
4. **Tylko polskie numery**, tak jak w ADR-106. Zagraniczne kosztują 0,35 zł, a warunki zależą od kraju.

## 3. Jak to działa

API zapisuje zlecenie i nie łączy się z internetem. Wysyła i pyta o stan usługa Operations, we własnej pętli za `WorkerGuard`. Adres `https://api.smsapi.pl` jest stały w programie, tylko
HTTPS ze zwykłą kontrolą certyfikatu, bez przekierowań. Adres zapasowy `https://api2.smsapi.pl` jest używany tylko wtedy, gdy z głównym **w ogóle nie udało się połączyć**, więc żądanie na
pewno nie wyszło. Regulamin wymaga, żeby integracja uwzględniała oba adresy.

| Czynność | Metoda API | Uwagi |
|---|---|---|
| Wysłanie | `POST /sms.do` | Jeden odbiorca, `format=json`, `encoding=utf-8`, `idx` i `check_idx=1` (§3.1) |
| Stan | `POST /sms.do` z `status=<identyfikator>` | Po 30 s, 2 min i 10 min, potem co 30 min, do 48 h (§3.2) |
| „Sprawdź połączenie”, saldo | `GET /profile` | Niczego nie wysyła |
| Cena w podglądzie | `GET /profile/prices` | Rzeczywisty koszt zapisujemy z `points` w odpowiedzi (1 punkt = 1 zł netto) |

Dwie pułapki:

- Bez `encoding=utf-8` serwis przyjmuje kodowanie Windows-1250 i polskie litery przyszłyby zniekształcone.
- Przykłady w dokumentacji podają numer i treść w adresie żądania, a adresy trafiają do logów. Program przekazuje je wyłącznie w treści żądania.

Gotowej biblioteki SMSAPI dla C# nie używamy. Potrzebne są cztery proste żądania, a własny klient daje kontrolę nad powtarzaniem i nad tym, co trafia do logów. Powiadomień na adres URL też
nie używamy, bo serwer VATowca zwykle nie jest dostępny z internetu.

### 3.1. Bez podwójnej wysyłki

SMSAPI przyjmuje nasz identyfikator wiadomości (`idx`). Z `check_idx=1` nie wyśle drugi raz wiadomości o identyfikatorze użytym w ostatnich 24 godzinach i zwróci błąd 53.

1. Przed pierwszą próbą program zapisuje losowy identyfikator (32 znaki: cyfry i litery a–f), bez danych firmy ani odbiorcy.
2. Po zerwaniu połączenia, błędzie serwera albo nieczytelnej odpowiedzi powtarza żądanie **z tym samym identyfikatorem**: po 30 s, 2 min, 10 min i 30 min. Drugiego SMS-a nie będzie.
3. Błąd 53 przy powtórzeniu oznacza, że pierwsza próba się udała. Stan to „Przyjęty”, ale odpowiedź nie zawiera identyfikatora wiadomości, więc o doręczenie nie da się zapytać. Program
   to mówi i odsyła do panelu SMSAPI.
4. Gdy po ostatniej próbie nadal nic nie wiadomo, stan to „Wynik nieustalony”. Program sam już nie próbuje. Ponowna wysyłka przez użytkownika do 23 godzin od pierwszej
   próby używa **tego samego identyfikatora**. Później ochrona wygasa, więc jest to nowa wiadomość i wymaga potwierdzenia, że pierwsza nie dotarła.
5. Błąd 53 przy pierwszej próbie nie powinien się zdarzyć. Program traktuje go jako „Wynik nieustalony”.

### 3.2. Sprawdzanie stanu

Dokumentacja opisuje tylko powiadomienia na adres URL. Strona SMSAPI mówi jednak, że stan można sprawdzić przez API, a oficjalne biblioteki dla C# i Javy robią to żądaniem `status` do
`sms.do`. Ponieważ dokumentacja tego nie opisuje, przed wdrożeniem trzeba uzyskać potwierdzenie operatora.

Jeżeli zapytanie nie zadziała, wysyłka nadal jest możliwa, ale program pokaże tylko „Przyjęty”, bez „Doręczony”.

### 3.3. Odpowiedzi i stany

| Odpowiedź serwisu | Stan w programie |
|---|---|
| `QUEUE`, `ACCEPTED`, `RENEWAL` | Przyjęty, pytamy dalej |
| `SENT` | Wysłany, pytamy dalej; po 48 h „brak potwierdzenia doręczenia” |
| `DELIVERED` | Doręczony |
| `UNDELIVERED`, `EXPIRED`, `REJECTED`, `FAILED` | Nie doręczono, z powodem |
| `UNKNOWN`, `NOT_FOUND`, `STOP` | Brak potwierdzenia doręczenia, bez uznania za sukces ani błąd |
| Błędy 11, 12, 13, 14, 57, 59, 74, 76 i 94 | Nie wysłano: treść, liczba części, numer, nadawca, lista zablokowanych, godziny ustawione na koncie albo link |
| Błąd 98 | Nie wysłano: konto próbne wysyła tylko na numer podany przy rejestracji |
| Błąd 103 | Nie wysłano: brak środków |
| Błędy 101, 105, 110 i 401 | Nie wysłano: błędny token, niedozwolony adres IP, wyłączona usługa albo brak uprawnień tokenu |
| Błędy 8, 200, 201, 202 i 999, HTTP 5xx, brak odpowiedzi | Powtórzenie według §3.1 |
| Nieznana wartość | Pokazana dosłownie, bez uznania za sukces ani błąd |

Kod 401 znaczy co innego w stanach (`NOT_FOUND`) i w błędach (brak uprawnień), dlatego stany rozpoznajemy po nazwie, a nie po numerze.

### 3.4. Zmiany względem ADR-105

Wspólne zostają: `ISmsProvider`, `GetStatusAsync`, `tax.TaxNotifications`, prawo „Wysyłka SMS”, włącznik firmy i ekran. W tabeli zamiast skrótu zapytania jest identyfikator `idx`.
Stan `OnHold` i czynność `CancelAsync` z ADR-106 nie są tu potrzebne.

## 4. Klucz i ustawienia

1. **Ustawienia instalacji → Integracje zewnętrzne** (administrator): token API, nazwa nadawcy, „Sprawdź połączenie”, saldo. Jedno konto na instalację, jak przy pozostałych bramkach.
2. **Ustawienia firmy:** włącznik wysyłki, domyślnie wyłączony.
3. Token tworzy się w panelu SMSAPI z uprawnieniami **tylko do wysyłki SMS i profilu** (`sms`, `profile`). Wyciek takiego tokenu pozwala wysyłać SMS-y na koszt konta, ale
   nie daje dostępu do kontaktów, podkont ani nazw nadawcy.
   Przy stałym adresie IP serwera warto włączyć w panelu filtr adresów.
4. Token szyfruje się jak token KSeF: zapisuje go API, odczytuje tylko usługa Operations. Nie wraca do klienta, a zmiana zostawia wpis w historii bez jego treści.
5. Token jest w nagłówku `Authorization`. Treści zapytań i odpowiedzi nadal nie wolno zapisywać w logach: jest w nich numer i tekst SMS-a, a `profile` zwraca e-mail i telefon konta.
6. **Nazwę nadawcy** dodaje się w panelu: najwyżej 11 znaków bez polskich liter, bezpłatnie, weryfikacja do jednego dnia roboczego. Program zawsze podaje nazwę wprost, bo bez niej
   serwis użyłby domyślnej, np. „Test”.

## 5. Co trzeba przygotować w SMSAPI

1. Założyć konto firmy (tylko przedsiębiorcy), uzupełnić dane, dodać nazwę nadawcy i utworzyć token. Token wpisuje się w programie, nie w rozmowie z agentem.
2. Wybrać **prepaid**. Postpaid to umowa na 24 miesiące z opłatą 49 zł netto miesięcznie i opłatą za wcześniejsze rozwiązanie.
3. Pierwszą płatność zrobić przelewem z konta firmowego. Odblokowuje ona pozostałe formy płatności.
4. Pamiętać o płatności raz na 12 miesięcy. Bez niej środki tracą ważność, a nieużywane konto może zostać usunięte. Pomoc serwisu zapowiada powiadomienie e-mailem, a regulamin pozwala
   usunąć konto bez zawiadomienia. Niewykorzystanych punktów co do zasady nie zwracają.

## 6. Dane osobowe i pytania do operatora

Operatorem jest LINK Mobility Poland Sp. z o.o. z Gliwic (certyfikat ISO 27001). Do serwisu trafia numer właściciela, nazwa firmy, rodzaj podatku, kwota i termin.

- Umowa powierzenia jest załącznikiem do regulaminu, więc nie trzeba osobnego dokumentu. Biuro rachunkowe powinno sprawdzić, czy umowy z klientami pozwalają na dalsze powierzenie.
- Według serwisu wszystkie dane są w Europejskim Obszarze Gospodarczym. Umowa dopuszcza jednak podwykonawców spoza EOG ze standardowymi klauzulami, z trzymiesięcznym uprzedzeniem o zmianie.
- Treść wiadomości jest przechowywana do 3 miesięcy, a numer, data i stan doręczenia do 12 miesięcy.
- Zasady wstrzymywania podejrzanych treści nie są opisane. Regulamin zakazuje podszywania się, więc treść musi mówić, kto ją wysyła.

**Pytania do operatora:**

1. Czy zapytanie `status` do `sms.do` jest wspierane i jak długo stan jest dostępny?
2. Czy `check_idx` działa wspólnie dla obu adresów API i także wtedy, gdy drugie żądanie przyjdzie w trakcie pierwszego?
3. Czy błąd 53 może zwrócić identyfikator pierwszej wiadomości?
4. Czy powiadomienia z kwotą i terminem podatku mogą zostać zatrzymane jako podejrzane i czy wzór treści można uzgodnić wcześniej?

## 7. Decyzje właściciela (2026-12-27)

1. **Dane:** numery telefonów i kwoty podatku mogą trafiać do LINK Mobility Poland, tak jak przy SMS-fly i JustSend.
2. **Która droga** — SMSAPI, JustSend, SMS-fly czy Bluetooth — nadal otwarte. Zalecenie z §1 nie jest decyzją.

## 8. Kolejność wdrożenia (dopiero na osobne polecenie)

1. **Próba na koncie właściciela.** Najpierw z `test=1`, bez wysyłania. Potem w ramach darmowych SMS-ów na jego numer: polskie litery, dwie części, to samo `idx` dwa razy, zapytanie o stan.
2. Klient API i dostawca SMSAPI z testami na atrapie: wszystkie stany i błędy, zerwanie połączenia, błąd 53 przy powtórzeniu, adres zapasowy, nieznana odpowiedź.
3. Pozostałe kroki jak w ADR-105 §8 pkt 2–4. Przy wydaniu trzeba zwiększyć `VatowiecSchema`.

**Kryteria akceptacji:** wszystkie z ADR-104 oraz: każde powtórzenie ma ten sam `idx` i `check_idx=1`; zerwanie połączenia nigdy nie daje dwóch SMS-ów; liczba naliczonych części nie
przekracza pokazanej w podglądzie; „Doręczony” pojawia się tylko po `DELIVERED`; token, numer i treść nie występują w logach; awaria SMSAPI nie zatrzymuje pozostałych zadań usługi Operations.
