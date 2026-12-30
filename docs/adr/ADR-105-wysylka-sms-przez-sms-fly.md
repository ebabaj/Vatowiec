# ADR-105 — wysyłka SMS przez serwis SMS-fly

Status: **PRZYJĘTY** 2026-12-27, **WDROŻONY** 2026-12-30 (właściciel: „wdrażaj ADR-105”); stan w §9, instrukcja [docs/sms.md](../sms.md). Pierwszego prawdziwego SMS-a wysłał właściciel 2026-12-30: doszedł, ale z inną nazwą nadawcy (§9.1). Rozbudowa z 2026-12-30: szablony treści (§10) i planowanie wysyłki (§11). Podstawa: polecenie właściciela 2026-12-27 („Napisz kolejną propozycję, tym razem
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

Testy automatyczne używają wyłącznie atrapy serwisu i danych fikcyjnych. **Zostaje właścicielowi:** umowa powierzenia i własna nazwa nadawcy. Przy wydaniu trzeba
zwiększyć `VatowiecSchema`. Pytania do operatora z §6 są nadal bez odpowiedzi.

### 9.1. Nazwa „Wiadomosc” zamiast „Info”

Właściciel wysłał pierwszego prawdziwego SMS-a z nadawcą „Info”, a telefon pokazał „Wiadomosc”.

**Co wiadomo.** Program wysłał nazwę „Info” (jest zapisana przy wiadomości), „Info” jest jedyną aktywną nazwą w koncie, a serwis wiadomość przyjął i zgłosił doręczenie. Nazwę
zmieniono więc poza programem. Dokumentacja API nie mówi o zamianie nazw i nie zwraca nazwy, którą widzi odbiorca.

**Czego nie wiadomo.** Kto ją zamienił: SMS-fly czy operator odbiorcy. Najbardziej prawdopodobna przyczyna to nazwa ogólna, niezwiązana z firmą. To wniosek, nie potwierdzona informacja.
Pytanie do obsługi SMS-fly: dlaczego „Info” dochodzi jako „Wiadomosc” i czy własna nazwa firmy dojdzie bez zmian.

**Co robi program.** Przy nazwie ogólnej („Info”, „SMS”, „Alert” i podobne, `SmsSender.Warning`) ostrzega w ustawieniach instalacji i firmy oraz przed wysłaniem. Wysyłki nie blokuje.
Zaleca zarejestrowanie w SMS-fly nazwy swojej firmy.

## 10. Szablony treści (właściciel 2026-12-30)

1. **Firma ma wiele szablonów i jeden domyślny.** Dopóki żadnego nie wybierze, działa „Szablon programu” z dotychczasową treścią; nie da się go zmienić, można od niego zacząć nowy.
2. **Język i silnik są te same co w wydrukach** ([ADR-083](ADR-083-szablony-wydrukow.md), Liquid/Fluid). Treść jest zwykłym tekstem, z małymi limitami. Wypełnia ją wyłącznie serwer:
   `SmsTemplateEngine` z danymi z `TaxSmsComposer.Data`.
3. **Zmienne:** `firma`, `wlasciciel`, `okres` (gdy wspólny), `termin` (najwcześniejszy), lista `naleznosci` oraz skróty `pit`, `ryczalt`, `vat`. Każda należność ma `nazwa`, `kwota`, `okres`, `termin`.
   Te nazwy są kontraktem z szablonami firm: dodaje się nowe, istniejących się nie zmienia.
4. **Własne zmienne** (np. PIT-4, ZUS pracowników) to kwota, tekst albo data. Wartość wpisuje operator przy przygotowaniu SMS-a; program jej nie zna i nie podpowiada. Nazwa zmiennej
   w szablonie (`pit_4`) powstaje raz i nie zmienia się z nazwą widoczną w SMS-ie.
5. **Zapis kwot** wybiera się osobno dla każdej należności i zmiennej: separator tysięcy, miejsca po przecinku (0–2) i separator groszy. **Kwota nigdy nie jest zaokrąglana**: „bez groszy”
   skraca tylko pełne złote, a kwota z groszami pokaże grosze. Zapisana kwota podatku się nie zmienia. Nazwę należności można zmienić (np. PPE), a zapis daty wybiera się z listy.
6. **Brak wartości jest widoczny**: w treści zostaje „[PIT-4: brak]”, a takiego SMS-a nie wyśle ani program, ani serwer. Szablon może pominąć fragment warunkiem `{% if pit_4 %}`.
7. **Błąd szablonu zatrzymuje zapis ustawień**: składnia, nieznana nazwa zmiennej albo filtru. Serwer próbuje każdy szablon na dwóch zestawach przykładowych kwot, z wszystkimi podatkami i z jednym.
8. **Treść po wypełnieniu nadal można poprawić ręcznie.** Gdy nie podaje kwoty zaznaczonego terminu, panel o tym mówi, ale nie blokuje. Zmiana szablonu albo wartości wpisuje treść od nowa,
   a do tego czasu nie da się wysłać.

Zapis jest w bazie firmy: `core.SmsTemplates`, `core.SmsItems` i dwie kolumny w `core.SmsSettings` (migracja `SmsTemplatesAdr105`). Odczyt i zapis ma wyłącznie `SmsSettingsStore`: całość pod jedną wersją,
z historią zmian firmy i prawem do integracji firmy.

## 11. Planowanie wysyłki (właściciel 2026-12-30)

Polecenie właściciela: „Zaplanuj wiadomości trwale w bazie SQL Server, ale wyślij natychmiast z parametr startDateTime SMS-fly”. Zastępuje to pierwotne odrzucenie `startDateTime` w §3.

### 11.1. Dla użytkownika

1. Panel ma trzy tryby: „Wyślij teraz”, „Wyślij X dni przed terminem płatności” (domyślny) i „Wyślij w wybranym dniu i o wybranej godzinie”.
2. Propozycja to 2 **dni robocze** przed terminem, o 9:00. Obie wartości zmienia się w ustawieniach SMS firmy, a w panelu — dla danej wysyłki.
3. Termin jest już przesunięty z soboty, niedzieli i święta (ADR-100). Dzień liczy się osobno dla każdej wiadomości, od najwcześniejszego terminu, który ona podaje.
4. Gdy proponowana chwila już minęła, program tego nie poprawia sam: wysyłkę wstrzymuje i prosi o wybranie innej albo „Wyślij teraz”.
5. Przed potwierdzeniem program pisze, o której SMS wyjdzie i że po przekazaniu nie odwoła go w programie.

### 11.2. Jak to działa

| Zasada | Miejsce |
|---|---|
| Dni robocze, godzina, granice (najbliżej 5 minut, najdalej rok) | `SmsSchedule` — wspólne dla panelu i serwera |
| Zaplanowana chwila | `tax.TaxNotifications.ScheduledAtUtc`, w UTC, niezmienna jak treść (wyzwalacz); puste — wysyłka od razu |
| Przekazanie | Usługa Operations od razu po zleceniu, z `startDateTime` |
| Zapis czasu w zapytaniu | Czas polski z przesunięciem, np. `2026-12-17 09:00:00 +0100`, więc zmiana czasu niczego nie przestawia |

Godziny, której przy zmianie czasu nie ma albo która jest dwa razy, nie da się wybrać. Po przekazaniu komputer i internet nie są już potrzebne.

### 11.3. Spóźnione wiadomości i podwójna wysyłka

Serwis nie odrzuca chwili z przeszłości, tylko wysyła SMS od razu. Dlatego:

1. Zlecenie, którego nie udało się przekazać przed zaplanowaną chwilą (brak internetu, wyłączony komputer), kończy się stanem „Nie wysłano”. Program nie wysyła go sam po uruchomieniu.
2. Do tej chwili przekazanie jest ponawiane; granica jednej godziny (§3.1) dotyczy tylko „Wyślij teraz”.
3. Po zerwaniu połączenia obowiązuje §3.1, a gdy zaplanowana chwila już minęła, zapytania się nie powtarza: wynik jest „nieustalony”.
4. Drugi SMS o tym samym terminie wymaga potwierdzenia także wtedy, gdy pierwszy dopiero czeka na swoją chwilę.

### 11.4. Ograniczenia

- API serwisu nie ma akcji odwołania ani zmiany. „Odwołaj” w programie działa tylko przed przekazaniem; potem zostaje zatrzymanie w koncie SMS-fly. Taki stan program zauważy przy następnym pytaniu (przed zaplanowaną chwilą pyta co 6 godzin).
- Kwota jest z dnia zlecenia. Gdy podatek się zmieni, przy terminie jest „inna kwota” i wskazówka o zatrzymaniu SMS-a w koncie. Program niczego nie zmienia ani nie wysyła sam.
- Odtworzenie starszej kopii firmy nie zatrzymuje SMS-ów przekazanych po jej zrobieniu, a program o nich wtedy nie wie. Zaplanowane SMS-y trzeba po odtworzeniu sprawdzić w koncie SMS-fly.
- Serwis pobiera opłatę przy przyjęciu. Czy zwraca ją po zatrzymaniu, dokumentacja nie mówi.
- Zaplanowanego SMS-a do prawdziwego odbiorcy jeszcze nie wysłano. Sprawdzono atrapą serwisu z przesuwanym zegarem; pierwszą próbę robi właściciel na własny numer.

Baza firmy ma nowe kolumny — przy wydaniu zwiększ `VatowiecSchema`.
