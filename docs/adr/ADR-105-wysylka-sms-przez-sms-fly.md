# ADR-105 — wysyłka SMS przez serwis SMS-fly

Status: **PRZYJĘTY** 2026-12-27, **WDROŻONY** 2026-12-30 (właściciel: „wdrażaj ADR-105”); stan w §9, instrukcja [docs/sms.md](../sms.md). Prawdziwego SMS-a jeszcze nie wysłano. Podstawa: polecenie właściciela 2026-12-27 („Napisz kolejną propozycję, tym razem
integracja przez API z tym serwisem”, ta sama funkcja co w ADR-104).
Źródła: dokumentacja REST API v2.5.1 (wydanie z 2026-11-25) i publiczne strony sms-fly.pl odczytane 2026-12-27.
Powiązane: [ADR-104](ADR-104-wysylka-sms-przez-iphone.md) (funkcja i zasady), ADR-055 i ADR-099 (klucz i wysyłka przez usługę Operations), ADR-100 (terminy podatkowe).

## 1. Propozycja w skrócie

SMS o podatkach do zapłaty wysyła serwer VATowca przez internetową bramkę SMS-fly, bez telefonu i bez Bluetooth. Ekran, treść, odbiorcy i zasady
są takie jak w ADR-104 §5. Zmienia się tylko sposób wysyłki.

| | iPhone przez Bluetooth (ADR-104) | SMS-fly |
|---|---|---|
| Skąd można wysłać | Tylko z komputera sparowanego z telefonem | Z każdego komputera z VATowcem |
| Warunki | Telefon w pobliżu, zamknięty Phone Link | Internet na serwerze, konto z doładowaniem |
| Nadawca | Prywatny numer | Zarejestrowana nazwa, np. biura rachunkowego |
| Odpowiedź na SMS | Możliwa | Niemożliwa przy nazwie nadawcy |
| Wynik | Telefon wysłał | Także: doręczono albo nie doręczono |
| Koszt | Według abonamentu | 0,069 zł netto za część SMS (cennik do 10 000 SMS miesięcznie) |
| Kto widzi treść | Operator telefonu | Dodatkowo SMS-fly i jego podwykonawcy |
| Zmiany w programie | Klient budowany pod Windows 10.0.19041, ok. 25 MB więcej | Klient bez zmiany platformy |

**Zalecenie: zacząć od SMS-fly, a Bluetooth odłożyć**, jeżeli przekazywanie danych tej firmie jest do przyjęcia (§6). Wysyłka jest wtedy prostsza dla
użytkownika, a program wie, czy SMS doręczono. Innych bramek SMS nie porównywano.

## 2. Funkcja dla użytkownika

Obowiązuje ADR-104 §5: operacja „Wyślij SMS do właściciela” na ekranie „Terminy podatkowe”, kwoty i terminy z `TaxCalendar`, osobna wiadomość dla każdego
wspólnika, bez numeru rachunku i odsyłaczy, bez wysyłki samoczynnej. Dochodzi:

1. **Podgląd** pokazuje nazwę nadawcy, liczbę części i przewidywany koszt. Po wysłaniu program zapisuje koszt podany przez serwis.
2. **Pisownia bez polskich liter** do wyboru w podglądzie. Przykład z ADR-104 ma 96 znaków: z „ł” to 2 części, bez polskich liter 1 część. Do liczenia
   części trzeba użyć zasad z dokumentacji, a w kwotach zwykłej spacji, bo twarda spacja też wymusza droższe kodowanie.
3. **Stan przy terminie:** „W kolejce”, „Przyjęty”, „Wysłany”, „Doręczony”, „Nie doręczono”, „Nie wysłano” z powodem albo „Wynik nieustalony”.

## 3. Jak to działa

1. **API** sprawdza prawo i włącznik firmy, samo odczytuje kwotę i termin, zapisuje zlecenie w `tax.TaxNotifications`. Z internetem się nie łączy.
2. **Usługa Operations** wysyła zlecenie i pyta o stan, we własnej pętli za `WorkerGuard`. Tak samo działa na jednym komputerze.
3. Adres `https://sms-fly.pl/api/v2/api.php` jest stały w programie. Tylko HTTPS ze zwykłą kontrolą certyfikatu, bez przekierowań.

| Czynność | Akcja API | Uwagi |
|---|---|---|
| Wysłanie | `SENDMESSAGE` | Numer E.164 bez `+`, `flash` 0, `ttl` 1440 minut |
| Stan | `GETMESSAGESTATUS` | Po 30 s, 2 min i 10 min, potem co 30 min; bez wyniku po 48 h „brak potwierdzenia doręczenia” |
| „Sprawdź połączenie” | `GETBALANCE`, `GETSOURCES` | Saldo i lista nazw nadawcy. Nic nie wysyła |
| Cena w podglądzie | `GETPRICELIST` | Cena jednej części. Operatora odbiorcy program nie zna, więc koszt jest przybliżony |

**Czego nie używamy:**
- `SENDCAMPAIGN` — każdy właściciel dostaje inną treść.
- `startDateTime` — kwota może się zmienić przed wysłaniem, a API nie ma akcji odwołania wiadomości.
- Powiadomień na adres URL — serwer VATowca zwykle nie jest dostępny z internetu.

### 3.1. Bez podwójnej wysyłki

Serwis przez 5 minut pamięta odpowiedź na identyczne zapytanie (bajt w bajt) i nie wykonuje go drugi raz. Własnego numeru zlecenia nie da się podać ani
później wyszukać wiadomości po numerze lub treści. Stąd zasady:

1. Przed pierwszą próbą program zapisuje jej czas i skrót SHA-256 zapytania.
2. Po zerwaniu połączenia powtarza **dokładnie to samo zapytanie, najdłużej do 3 minut** od pierwszej próby. Zmiana klucza, nadawcy lub treści
   zmienia skrót i kończy powtarzanie. Zapas wynika z tego, że dokumentacja nie mówi, od kiedy liczy się 5 minut.
3. Potem stan to „Wynik nieustalony”. Program sam nie wysyła ponownie, a użytkownik może sprawdzić wiadomość w koncie SMS-fly.
4. Dwa różne zlecenia o tym samym numerze i treści w ciągu 5 minut dałyby jeden SMS i ten sam `messageID`. Program nie przyjmuje takiego drugiego
   zlecenia, a `messageID` jest w bazie niepowtarzalny.
5. Odpowiedzi z błędem też są pamiętane: po doładowaniu konta ponowna wysyłka uda się najwcześniej po 5 minutach. Program to mówi.

### 3.2. Odpowiedzi i stany

| Odpowiedź serwisu | Stan w programie |
|---|---|
| `ACCEPTD`, `NEW`, `PENDING`, `INPROGRESS`, `MODERATION`, `STOPFLAG` | Przyjęty, pytamy dalej |
| `SENT` | Wysłany, pytamy dalej |
| `DELIVRD` | Doręczony |
| `UNDELIV`, `EXPIRED`, `ERROR`, `STOPED`, `USERSTOPED`, `DELETED`, `INSUFFICIENTFUNDS`, `ALFANAMELIMITED` | Nie doręczono, z powodem |
| `INVRECIPIENT`, `ERRPHONES`, `INVROUTE`, `INVSOURCE`, `INVTEXT` | Nie wysłano, do poprawienia: numer, kraj, nadawca albo treść |
| `INSUFFICIENTFUNDS` jako błąd wysyłki | Nie wysłano: brak środków na koncie |
| `FORBIDDEN` | Nie wysłano: błędny klucz, wyłączone HTTP API albo zablokowane konto |
| Brak odpowiedzi, `SYSTEM`, HTTP 500 i 502 | Powtórzenie według §3.1, potem „Wynik nieustalony” |
| Nieznana wartość | Pokazana dosłownie, bez uznania za sukces ani błąd |

Kody porównuje się dokładnie w pisowni serwisu. Czas stanu w `GETMESSAGESTATUS` nie ma strefy, to czas warszawski (`PolishTime`). Koszt jest tekstem
z kropką i zapisuje się jako `decimal`.

### 3.3. Zmiany względem ADR-104

- `ISmsProvider` zostaje. `SmsSendState` dostaje stany `Accepted` i `Delivered`, a dostawca, który zna doręczenie, dodatkowe `GetStatusAsync`.
- Dostawca SMS-fly działa w usłudze Operations. Przyszły dostawca Bluetooth nadal w kliencie.
- `tax.TaxNotifications` dostaje kolumny: dostawca, nazwa nadawcy, `messageID`, liczba części, koszt, kod stanu, skrót zapytania i czas następnej próby.

## 4. Klucz i ustawienia

1. **Ustawienia instalacji → Integracje zewnętrzne** (administrator): klucz API, domyślna nazwa nadawcy, „Sprawdź połączenie”, saldo. Jedno konto SMS-fly
   obsługuje wszystkie firmy.
2. **Ustawienia firmy:** włącznik wysyłki, domyślnie wyłączony, i opcjonalnie inna nazwa nadawcy. Wysyłkę wykonuje osoba z prawem „Wysyłka SMS”.
3. Klucz API szyfruje się jak token KSeF: zapisuje go API, odczytuje tylko usługa Operations. Nie wraca do klienta, a zmiana zostawia wpis w historii bez
   jego treści.
4. **Klucz jest w treści każdego zapytania**, razem z numerem i tekstem. Treści zapytań i odpowiedzi nie wolno więc zapisywać w logach ani zgłoszeniach błędów.

## 5. Co trzeba przygotować w SMS-fly

1. Założyć konto, włączyć protokół HTTP w „Ustawieniach interfejsu API” i skopiować klucz. Klucz wpisuje się w programie, nie w rozmowie z agentem.
2. Zarejestrować nazwę nadawcy: 3–11 znaków, bez polskich liter, związana z firmą. Rejestracja jest bezpłatna, ale serwis prosi o dokumenty firmy. Czas podaje
   różnie: od godziny do 10 dni.
3. Doładować konto. Serwis podaje, że na start daje 10 bezpłatnych SMS-ów. Dokumentacja API nie opisuje środowiska testowego.

## 6. Dane osobowe

Do serwisu trafia numer właściciela, nazwa firmy, rodzaj podatku, kwota i termin. Operatorem jest PROMOHUB sp. z o.o. z Warszawy.

- Regulamin przewiduje umowę powierzenia danych. **Trzeba ją zawrzeć przed włączeniem wysyłki.**
- Polityka prywatności dopuszcza przekazywanie danych poza Europejski Obszar Gospodarczy.
- Regulamin wymaga zgody odbiorcy na otrzymywanie wiadomości. Biuro rachunkowe powinno mieć ją od każdego klienta.
- W treści można pominąć nazwę firmy albo kwotę: pole tekstu w podglądzie da się poprawić.

**Pytania do operatora, na które nie znaleziono odpowiedzi:** jak długo przechowuje treść SMS i w jakich krajach; od kiedy liczy się 5 minut ochrony przed
powtórzeniem i co się dzieje, gdy drugie zapytanie przyjdzie w trakcie pierwszego; czy pojedyncze SMS-y z API są wstrzymywane w nocy tak jak masowe
(8:00–20:00, w weekendy i święta 11:00–18:00).

## 7. Decyzje właściciela (2026-12-27)

1. **Dane:** przekazywanie numerów telefonów i kwot podatku do SMS-fly jest do przyjęcia. Decyduje użytkownik („Nikt nie będzie zmuszał do tej
   funkcjonalności”), dlatego wysyłka jest domyślnie wyłączona i program działa bez niej tak samo.
2. **Kolejność:** 2026-12-27 otwarta („na razie się zastanawiamy, nic nie kodujemy”), 2026-12-30 rozstrzygnięta poleceniem wdrożenia SMS-fly. Pozostałe drogi (ADR-104, 106, 107) czekają.
3. **Konto:** jedno konto SMS-fly na instalację.

## 8. Kolejność wdrożenia

1. Klient API i dostawca SMS-fly z testami na atrapie: wszystkie kody, zerwanie połączenia, granica 3 minut, ta sama treść dwa razy.
2. Klucz, ustawienia instalacji i „Sprawdź połączenie”.
3. Migracje bazy systemowej i firm, prawo „Wysyłka SMS”, włącznik, API zleceń i proces w usłudze Operations. Przy wydaniu trzeba zwiększyć `VatowiecSchema`.
4. Operacja, podgląd i stany na ekranie „Terminy podatkowe”, instrukcja. Prawdziwego SMS-a wysyła właściciel, najpierw na własny numer.

Punkty 3 i 4 są wspólne z ADR-104, więc późniejsze dodanie Bluetooth ich nie powtórzy. Zmiana platformy klienta z ADR-104 §7 pkt 1 nie jest tu potrzebna.

**Kryteria akceptacji:** wszystkie z ADR-104 oraz: zerwanie połączenia nigdy nie daje dwóch SMS-ów; „Doręczony” pojawia się tylko po `DELIVRD`; klucz, numer
i treść nie występują w logach; awaria SMS-fly nie zatrzymuje pozostałych zadań usługi Operations.

## 9. Stan wdrożenia (2026-12-30)

| Co | Gdzie |
|---|---|
| Liczba części, pisownia bez polskich liter, czyszczenie treści | `SmsText` (SharedContracts) — wspólne dla podglądu i zapisu |
| Treść i odbiorcy | `TaxSmsComposer` (Core.Application) |
| Podgląd, zlecenie, blokady i historia | `TaxNotificationService` (Core.Infrastructure) |
| Kody i zapytania SMS-fly | `SmsFlyCodes`, `SmsFlyClient`, `SmsFlyProvider` |
| Wysyłka, powtarzanie, odczyt stanu, „Sprawdź połączenie” | `SmsNotificationService` (Operations, pętla „SMS notifications”) |
| Ekrany | `TaxSmsViewModel` (Terminy podatkowe), `SmsInstallationViewModel`, `CompanySmsSettingsViewModel` |

**Baza.** Migracje `SmsAdr105` dodają same nowe tabele. System: klucz i nadawca oraz ostatni wynik „Sprawdź połączenie”. Firma: włącznik, `tax.TaxNotifications`
(jeden wiersz na SMS) i tabela jego terminów z kwotą podaną w SMS-ie. Numeru, treści, terminów i kwot zapisanego SMS-a nie da się zmienić ani usunąć (wyzwalacz).

**Uściślenia przy wdrożeniu:**
1. Prawo firmy „Wysyłka SMS” (`SendSms`) nie jest nadawane istniejącym kontom.
2. SMS można wysłać o kilku zaznaczonych terminach naraz, najwyżej 24. Do właściciela idzie jedna wiadomość.
3. VAT jest podatkiem firmy, nie wspólnika: przy jednym właścicielu jest dodany od razu, przy kilku dodaje go użytkownik.
4. Kolejny SMS o tym samym terminie do tej samej osoby wymaga zaznaczenia odbiorcy i potwierdzenia.
5. Zlecenie, którego przez godzinę nie udało się rozpocząć, kończy się stanem „Nie wysłano”, żeby kwota nie wyszła nieaktualna.
6. Gdy połączenia z serwisem w ogóle nie nawiązano, wiadomość wraca do kolejki, bo na pewno nie wyszła.
7. Kwota zmieniona po wysłaniu jest pokazana przy terminie („inna kwota”). Program sam nie wysyła sprostowania.

**Sprawdzone** wyłącznie na atrapie serwisu, z danymi fikcyjnymi. **Zostaje właścicielowi:** konto, umowa powierzenia, klucz, nazwa nadawcy i pierwszy prawdziwy SMS na
własny numer. Przy wydaniu trzeba zwiększyć `VatowiecSchema`. Pytania do operatora z §6 są nadal bez odpowiedzi.
