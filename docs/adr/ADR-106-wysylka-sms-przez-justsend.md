# ADR-106 — wysyłka SMS przez serwis JustSend

Status: **PRZYJĘTY** 2026-12-27, **wdrożenie wstrzymane do osobnego polecenia** (właściciel: „akceptuję adr bez wdrażania”). Niczego nie wysłano. Podstawa: polecenie właściciela 2026-12-27 („Kolejna propozycja: https://justsend.io/api/swagger-ui/…”), ta sama
funkcja co w ADR-104 i ADR-105.
Źródła odczytane 2026-12-27: opis API JustSend (Swagger, grupa „partner”), dokumentacja API v3 (ostatni wpis zmian 26.11.2026), regulamin, klauzula RODO i cennik z justsend.pl.
Działanie API znamy tylko z dokumentacji, bez próby na koncie.
Powiązane: [ADR-104](ADR-104-wysylka-sms-przez-iphone.md) (funkcja i zasady), [ADR-105](ADR-105-wysylka-sms-przez-sms-fly.md) (druga bramka i wspólna budowa), ADR-100 (terminy podatkowe).

## 1. Propozycja w skrócie

SMS o podatkach do zapłaty wysyła usługa Operations przez internetową bramkę JustSend. Ekran, treść, odbiorcy i zasady są takie jak w ADR-104 §5, a budowa taka jak w ADR-105.
Zmienia się serwis i sposób sprawdzania, czy wiadomość na pewno poszła.

| | iPhone (ADR-104) | SMS-fly (ADR-105) | JustSend |
|---|---|---|---|
| Skąd można wysłać | Komputer sparowany z telefonem | Każdy komputer z VATowcem | Każdy komputer z VATowcem |
| Nadawca | Prywatny numer | Własna nazwa | Własna nazwa, gotowa nazwa (np. INFORMACJA) albo numer 4777 |
| Cena netto za SMS | Według abonamentu | 0,069 zł | 0,09 zł z własną nazwą, 0,08 zł z gotową, 0,07 zł z numeru 4777 |
| Na start | — | 10 SMS-ów | 50 SMS-ów, najmniejsze doładowanie 50 zł |
| Umowa | — | Konto, dokumenty do nazwy nadawcy | Regulamin podpisany profilem zaufanym albo podpisem kwalifikowanym, weryfikacja do 5 dni roboczych |
| Dane poza EOG | Nie dotyczy bramki | Dopuszczone polityką prywatności | Tylko na pisemne polecenie klienta albo gdy wymaga tego prawo |
| Po zerwaniu połączenia | Wynik nieustalony | Bezpieczne powtórzenie przez 3 minuty, potem wynik nieustalony | Wiadomość można odszukać w historii po naszej nazwie (§3.1) |
| Odwołanie wiadomości | Nie | Nie | Tak, dopóki nie została wysłana |

**Zalecenie: jeżeli wybieramy bramkę internetową, to JustSend przed SMS-fly.** Dane mają zostać w EOG, umowa powierzenia jest częścią regulaminu, a po zerwaniu połączenia
można sprawdzić, co się stało. Różnica w cenie to ok. 2 zł netto na 100 SMS-ach. Wadami są bardziej formalna umowa i niespójna dokumentacja (§6), dlatego przed
wdrożeniem potrzebna jest krótka próba na koncie właściciela.

## 2. Funkcja dla użytkownika

Obowiązuje ADR-104 §5 i ADR-105 §2: operacja „Wyślij SMS do właściciela” na ekranie „Terminy podatkowe”, podgląd z treścią, nadawcą, liczbą części i kosztem, pisownia bez polskich
liter do wyboru, bez wysyłki samoczynnej. Dochodzi:

1. **Stan „Wstrzymany przez serwis”.** JustSend filtruje treść i nazwę nadawcy. SMS o zapłacie podatku może przypominać oszustwo, więc zatrzymanie jest realne. Regulamin mówi, że
   zablokowane wysyłki są sprawdzane w dni robocze od 9:00 do 16:00.
2. **Operacja „Odwołaj SMS”** dla wiadomości czekającej albo wstrzymanej, żeby nie dotarła po terminie płatności.
3. **Tylko polskie numery.** Zagraniczne wymagają osobnego wariantu (0,35 zł, lista krajów Europy). Na początek program mówi, że takiego numeru nie obsługuje.

## 3. Jak to działa

API zapisuje zlecenie i nie łączy się z internetem. Wysyła i pyta o stan usługa Operations, we własnej pętli za `WorkerGuard`. Adres `https://justsend.io/api` jest stały w programie,
tylko HTTPS ze zwykłą kontrolą certyfikatu, bez przekierowań. Używamy obecnej wersji API („partner”). Grupa „legacy” dotyczy integracji sprzed 1 kwietnia 2025 r.

| Czynność | Metoda API | Uwagi |
|---|---|---|
| Wysłanie | `POST /sender/bulk/send` | Wysyłka „masowa” z **jednym** odbiorcą: `STANDARD`, wariant `PRO` (własna nazwa), `FULL` albo `ECO`; numer bez `+` |
| Stan | `GET /overview/bulks/{uuid}` | Po 30 s, 2 min i 10 min, potem co 30 min, do 48 h |
| Odszukanie po zerwaniu | `GET /overview/bulks` z `searchPhrase` i datami | Po nazwie nadanej przez program |
| Odwołanie | `DELETE /sender/bulk/{uuid}` | Nie cofa wiadomości już wysłanej |
| „Sprawdź połączenie”, saldo, cena | `GET /payment/account/summary` | Niczego nie wysyła |

**Dlaczego nie metoda dla pojedynczego SMS-a** (`POST /sender/singlemessage/send`): jest prostsza, ale nie przyjmuje żadnego naszego oznaczenia, a historia pojedynczych wiadomości
pokazuje tylko sumy, bez numerów i identyfikatorów. Gdyby połączenie zerwało się przed odpowiedzią, nie dałoby się ustalić, czy SMS poszedł. Dokumentacja nie opisuje też ochrony
przed powtórzeniem żądania.

Powiadomień na adres URL nie używamy, bo serwer VATowca zwykle nie jest dostępny z internetu.

### 3.1. Bez podwójnej wysyłki

1. Przed wysłaniem program zapisuje niepowtarzalną nazwę zlecenia, np. `VATowiec-` i losowy identyfikator. Nazwa nie zawiera danych firmy ani odbiorcy.
2. Żądanie wysyła **tylko raz**. Po zerwaniu połączenia, błędzie 5xx albo odpowiedzi bez identyfikatora szuka tej nazwy w historii: od razu, po 30 s, 2 min i 10 min.
3. Znaleziona dokładnie jedna wysyłka o tej nazwie: program zapisuje jej `uuid` i dalej pyta o stan.
4. Nieznaleziona: „Wynik nieustalony” z informacją, że JustSend jej nie pokazuje. Program sam nie wysyła ponownie, decyduje użytkownik.
5. Wyjątkiem jest HTTP 429 (`SMS_RATE_LIMIT_EXCEEDED`): serwis odmówił przyjęcia, więc program ponawia po czasie podanym w `retryAfterSeconds`, a bez niego po 5 minutach.

### 3.2. Brak środków

Przy braku środków JustSend nie odrzuca wysyłki, tylko **zapisuje ją jako „do opłacenia”** (`TO_PAY`). Opłacona później w panelu poszłaby ze starą kwotą albo po terminie. Dlatego:

- przed wysłaniem program sprawdza saldo i cenę, a przy braku środków nie wysyła;
- gdy mimo to wróci `TO_PAY` z brakującymi punktami (`bulkInsufficientPoints` większe od zera), program odwołuje wysyłkę i podaje „Nie wysłano: brak środków”;
- gdy odwołania nie da się potwierdzić, stan to „Wynik nieustalony” z prośbą o sprawdzenie w panelu.

### 3.3. Odpowiedzi i stany

| Odpowiedź serwisu | Stan w programie |
|---|---|
| `IMPORT_PENDING`, `PAID`, `TO_SEND`, `WAITING_TO_SEND`, `IN_PROGRESS`, `TO_PAY` bez brakujących punktów | Przyjęty, pytamy dalej |
| `HOLD`, `HOLD_SMISHING`, `HOLD_QUARANTINE`, `HOLD_DICTIONARY` | Wstrzymany przez serwis, pytamy dalej |
| `FINISHED` i `deliveredCount` większe od zera, bez niedoręczonych i niewysłanych | Doręczony |
| `FINISHED` i `sentCount` większe od zera, bez potwierdzenia | Wysłany, pytamy dalej; po 48 h „brak potwierdzenia doręczenia” |
| `FINISHED` i `undeliveredCount` większe od zera | Nie doręczono |
| `CANCELED`, `CANCELED_NO_RECIPIENTS`, `CANCELLED_TIME_RESTRICTED`, `REJECTED`, `DELETED` | Nie wysłano, z powodem |
| HTTP 400 | Nie wysłano, z powodem według `errorCode` (numer, nadawca, treść, czarna lista) |
| HTTP 401 i 403 | Nie wysłano: błędny klucz, brak uprawnień albo niedozwolony adres IP |
| Nieznana wartość | Pokazana dosłownie, bez uznania za sukces ani błąd |

Pole `sentUnconfirmedCount` nie dowodzi wysłania: w przykładzie z dokumentacji jest wypełnione już przy `TO_PAY`. Koszt zapisujemy z `chargedPoints` (1 punkt = 1 grosz netto),
bo `cost` w tym przykładzie odpowiada kwocie z VAT.

### 3.4. Zmiany względem ADR-105

- Wspólne zostają: `ISmsProvider`, `GetStatusAsync`, `tax.TaxNotifications`, prawo „Wysyłka SMS”, włącznik firmy i ekran.
- Dochodzą: stan `OnHold`, czynność `CancelAsync` i kolumna z nazwą zlecenia. Skrót zapytania z ADR-105 §3.1 nie jest tu potrzebny.

## 4. Klucz i ustawienia

1. **Ustawienia instalacji → Integracje zewnętrzne** (administrator): klucz `App-Key`, nadawca do wyboru (własna nazwa, gotowa nazwa z listy albo numer 4777) z ceną przy każdym, „Sprawdź połączenie”, saldo. Jedno konto na instalację, jak ustalono dla SMS-fly.
2. **Ustawienia firmy:** włącznik wysyłki, domyślnie wyłączony.
3. Klucz szyfruje się jak token KSeF: zapisuje go API, odczytuje tylko usługa Operations. Nie wraca do klienta, a zmiana zostawia wpis w historii bez jego treści.
4. Klucz jest w nagłówku, a nie w treści zapytania jak w SMS-fly. Treści zapytań i odpowiedzi nadal nie wolno zapisywać w logach: historia JustSend zwraca tekst SMS-a i e-mail konta.
5. **Nazwa nadawcy** ma najwyżej 11 znaków, bez polskich liter. Regulamin zabrania cudzych nazw zastrzeżonych bez prawa do nich i może żądać dokumentów. Przy jednym koncie biura
   nadawcą powinno być biuro, a nie każda obsługiwana firma.

## 5. Co trzeba przygotować w JustSend

1. Zarejestrować konto firmy (umowę zawierają tylko przedsiębiorcy), odesłać regulamin podpisany profilem zaufanym albo podpisem kwalifikowanym i poczekać na weryfikację.
2. Skopiować klucz `App-Key` z panelu. Klucz wpisuje się w programie, nie w rozmowie z agentem.
3. Strona Swagger **nie jest środowiskiem testowym**: wskazuje adres produkcyjny, więc przycisk „Execute” z prawdziwym kluczem wysyła prawdziwy SMS.
4. Po 24 miesiącach bez żadnej wysyłki operator może, po uprzedzeniu i kolejnych 60 dniach, pobierać z konta 123 zł brutto miesięcznie. Poza tym abonamentu nie ma. Przy rezygnacji
   niewykorzystane, kupione punkty podlegają zwrotowi na żądanie w ciągu 90 dni.

## 6. Dane osobowe i niejasności

Operatorem jest Digital Virgo Polska Sp. z o.o. z Warszawy. Do serwisu trafia numer właściciela, nazwa firmy, rodzaj podatku, kwota i termin.

- Umową powierzenia jest § 15 regulaminu, więc nie trzeba osobnego dokumentu. Biuro rachunkowe powinno sprawdzić, czy umowy z klientami pozwalają na dalsze powierzenie.
- Przekazanie danych poza EOG wymaga pisemnego polecenia klienta, chyba że nakazuje je prawo. Regulamin pozwala na podwykonawców, m.in. usług chmurowych.
- Treść wiadomości zablokowanych jako podejrzane jest przechowywana 12 miesięcy. Dla pozostałych regulamin mówi tylko o okresie niezbędnym do realizacji umowy i reklamacji.
- Zgody odbiorcy regulamin wymaga przy informacjach handlowych. Przypomnienie o podatku nią nie jest, ale zgoda klienta biura nadal jest rozsądna.

**Niespójności w źródłach:**

- Swagger podaje, że własną nazwę („DYNAMIC”) wysyła wariant `FULL`, a dokumentacja PDF, że `PRO`. Przykład w PDF (`PRO`, 9 punktów za SMS) zgadza się z ceną własnej nazwy, więc przyjęto `PRO`.
- Wyszukiwanie po nazwie (`searchPhrase`) opisuje tylko Swagger. Cała ochrona z §3.1 na nim polega.
- Strona główna podaje limit 469 znaków z polskimi literami, a regulamin 1071. Nasze wiadomości mieszczą się w obu.

**Pytania do operatora:**

1. Czy wysyłka jest widoczna w historii pod swoją nazwą od razu po przyjęciu i czy wyszukiwanie po nazwie będzie utrzymane?
2. Czy cena dotyczy każdej części SMS-a? Źródła nie mówią tego wprost, w podglądzie liczymy ostrożnie za każdą część.
3. Czy powiadomienia o terminie i kwocie podatku nie będą wstrzymywane przez filtry i czy wzór treści można uzgodnić wcześniej?
4. Czy można dostać dostęp do środowiska testowego? Dokumentacja wspomina o nim tylko przy adresach powiadomień.
5. Jak długo przechowywana jest treść wysłanych SMS-ów i ile zapytań o stan wolno wykonać?

## 7. Decyzje właściciela (2026-12-27)

1. **Dane:** numery telefonów i kwoty podatku mogą trafiać do Digital Virgo Polska („tak, mogą”).
2. **Nadawca** jest ustawieniem programu (§4 pkt 1), wybiera go administrator. Przy gotowej nazwie i numerze 4777 odbiorca nie widzi, od kogo jest SMS, więc program przypomina w podglądzie
   o podpisie w treści.
3. **Która droga** — JustSend, SMS-fly czy Bluetooth — nadal otwarte. Zalecenie z §1 nie jest decyzją.

## 8. Kolejność wdrożenia (dopiero na osobne polecenie)

1. **Próba na koncie właściciela**, na jego numer i w ramach darmowych SMS-ów: własna nazwa, filtr treści, wyszukiwanie po nazwie, odwołanie, SMS dwuczęściowy, liczniki po doręczeniu.
   Jeżeli wyszukiwanie po nazwie nie działa, wracamy do wyboru serwisu.
2. Klient API i dostawca JustSend z testami na atrapie: wszystkie stany, zerwanie połączenia, `TO_PAY`, nieznana odpowiedź.
3. Pozostałe kroki jak w ADR-105 §8 pkt 2–4. Przy wydaniu trzeba zwiększyć `VatowiecSchema`.

**Kryteria akceptacji:** wszystkie z ADR-104 oraz: żądanie wysłania nigdy nie jest powtarzane bez decyzji użytkownika, z wyjątkiem odmowy 429; wysyłka bez środków nie zostaje w JustSend
jako „do opłacenia” bez informacji dla użytkownika; „Doręczony” pojawia się tylko po potwierdzeniu doręczenia; klucz, numer i treść nie występują w logach; awaria JustSend nie zatrzymuje
pozostałych zadań usługi Operations.
