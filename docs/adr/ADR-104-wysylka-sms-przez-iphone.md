# ADR-104 — wysyłka SMS przez sparowany iPhone

Status: **PRZYJĘTY** 2026-12-27, **wdrożenie wstrzymane do osobnego polecenia** (właściciel: „Akceptuję ADR-104, nie wdrażaj jeszcze”). Podstawa: polecenie właściciela 2026-12-27 („Przeprowadź PoC programowego wysyłania
SMS-ów […] na razie ADR-propozycja”) i jego decyzje z tego dnia (§6). Zakres pierwszej wersji: powiadomienie właściciela firmy o podatkach (§5).
Powiązane: ADR-043 (telefony), ADR-078 (idempotencja), ADR-084 i ADR-085 (kwoty podatku), ADR-091 (wydanie), ADR-100 (terminy podatkowe).

## 1. Wynik próby

**Komputer z Windows może wysyłać SMS-y przez sparowany iPhone standardowym protokołem Bluetooth i publicznym API Windows**, bez bibliotek
Phone Link i bez dodatkowych pakietów. Główne ograniczenie: **Phone Link („Łącze z telefonem”) nie może w tym czasie działać**, także w tle.

Środowisko: Windows 11 (kompilacja 26300), adapter Bluetooth USB, Phone Link 1.26112.114.0, .NET 10. Telefon udostępnia usługę MAP 1.4 tylko
z typem wiadomości `SMS_GSM`. Próbę zrobiono na jednym komputerze i jednym telefonie.

| Test | Wynik |
|---|---|
| Wyszukanie telefonu | Działa. Windows podaje klasę „Miscellaneous”, więc telefon rozpoznaje się po usłudze MAP, nie po klasie ani nazwie |
| Połączenie | Działa, ok. 1 s przy telefonie w zasięgu |
| Wysłanie SMS | Działa. Telefon przyjmuje wiadomość po ok. 4,5 s, a potem zgłasza `SendingSuccess` |
| Polskie znaki, €, cudzysłowy | Działają. Treść odczytana z telefonu jest identyczna, odbiór potwierdził właściciel |
| Długa wiadomość (393 znaki) | Działa, także przesłana do telefonu w częściach. Odbiorca dostał jedną całą wiadomość |
| Telefon zablokowany | Telefon zgłosił `SendingSuccess`. Odbioru u adresata nie potwierdzono |
| Utrata łączności | Program wykrył zerwanie otwartej sesji i połączył się sam po włączeniu Bluetooth w telefonie |
| Phone Link działa pierwszy | Połączenie niemożliwe: 16 prób w 2,5 minuty, zawsze błąd 10048 (kanał zajęty) |
| Phone Link uruchomiony po nas | Nie przerywa naszej sesji. Po jej zamknięciu sam przejmuje kanał |
| Błędny numer | Odrzuca go nasz program przed wysłaniem |
| Uszkodzona wiadomość | Telefon odrzuca (0xD0) |
| Nieistniejący katalog docelowy | **Telefon i tak wysłał SMS.** Jego odpowiedzi nie zastępują sprawdzenia danych po naszej stronie |

**Nie sprawdzono:** zerwania w trakcie przesyłania wiadomości, `SendingFailure` (np. brak zasięgu sieci), potwierdzenia dostarczenia do adresata,
wyboru SMS albo iMessage dla odbiorcy z iPhone'em, dwóch kart SIM, telefonu sparowanego bez Phone Link, innych wersji iOS i innych adapterów.

## 2. Jak to działa

1. Windows podaje usługę MAP telefonu (`0x1132`), program otwiera szyfrowane połączenie RFCOMM (`StreamSocket`).
2. Po RFCOMM idzie protokół OBEX: `CONNECT`, przejście do `telecom/msg`, `PUT` wiadomości `bMessage` do `outbox` (operacja PushMessage).
3. Telefon odsyła uchwyt wiadomości. To znaczy tylko „przyjęte”.
4. Stan wysyłki telefon zgłasza osobnym połączeniem zwrotnym (MNS, `0x1133`): `SendingSuccess` albo `SendingFailure`.

Klient OBEX, budowa `bMessage` i odbiór stanów to ok. 290 wierszy C#. Źródła próby są w nieśledzonym katalogu `artifacts/sms-poc`.

## 3. Rozważone drogi

| Droga | Ocena |
|---|---|
| **Własny klient MAP na publicznym API Windows** | **Zalecana.** Sprawdzona, bez nowych zależności poza składnikami Windows SDK dla .NET (ok. 25 MB) |
| 32feet.NET (MIT, rozwijana) | Niepotrzebna. Wyszukiwanie i połączenie daje samo Windows, a jej OBEX nie obsłuży MAP: nowy klient to puste metody, a starszy ma na stałe wpisane parametry. Oceniono kod, nie uruchamiano |
| Projekt adit (MIT) | Odrzucony. Nie ma własnego protokołu, korzysta z wewnętrznych bibliotek Phone Link i domyślnie zamyka jego proces |
| Wewnętrzne biblioteki Phone Link | Odrzucona. W badanej wersji nie ma ich już jako osobnych plików, program jest skompilowany do kodu natywnego. Ich użycie i tak nie miałoby wsparcia ani jasnej licencji |
| Sterowanie oknem Phone Link | Nie badano. Zależałoby od wyglądu cudzego programu i nie dawałoby pewnego stanu wysyłki |
| Połączenie L2CAP zamiast RFCOMM | Telefon je udostępnia, ale Windows nie ma do niego publicznego API dla zwykłych programów |

**Bezpieczeństwo adit** (przegląd głównie kodu C#, nic nie uruchamiano): nie znaleziono w nim wysyłania danych poza komputer. Program wystawia jednak lokalne API
z dostępem do wiadomości i kontaktów, domyślnie bez hasła, i zapisuje ich kopię w bazie SQLite. Jego kodu nie przejęto.

## 4. Rozwiązanie w VATowcu

### 4.1. Interfejs

```csharp
public interface ISmsProvider
{
    string Name { get; }
    Task<SmsAvailability> CheckAsync(CancellationToken ct);
    Task<SmsSendResult> SendAsync(SmsMessage message, CancellationToken ct);
}

public sealed record SmsMessage(Guid OperationId, string PhoneNumberE164, string Text);

public sealed record SmsAvailability(SmsReadiness Readiness, string? DeviceName);
public enum SmsReadiness { Ready, NoDevice, Unreachable, ChannelBusy, NotPermitted }

public sealed record SmsSendResult(SmsSendState State, string? ProviderMessageId, string? ErrorCode);
public enum SmsSendState { Rejected, NotSent, Sent, Failed, Unknown }
```

| Stan | Kiedy | Ponowienie |
|---|---|---|
| `Rejected` | Zły numer albo treść, nic nie wysłano | Po poprawieniu |
| `NotSent` | Brak telefonu, zasięgu Bluetooth albo zajęty kanał, przed przesłaniem wiadomości | Bezpieczne |
| `Sent` | Telefon zgłosił `SendingSuccess`. Nie znaczy, że adresat odebrał | — |
| `Failed` | Telefon odrzucił wiadomość albo zgłosił `SendingFailure` | Decyzja użytkownika |
| `Unknown` | Zerwanie w trakcie przesyłania albo brak stanu po przyjęciu | **Nigdy samoczynnie**, bo SMS mógł wyjść |

Interfejs nie zna Bluetooth, więc później można dodać dostawcę w postaci bramki SMS bez zmian w pozostałej części programu.

### 4.2. Gdzie to działa

1. **Wysyła klient (Desktop)** na komputerze sparowanym z telefonem. API i usługa Operations mogą działać na innym komputerze i bez sesji użytkownika.
2. **API decyduje i zapisuje.** Klient zleca wysyłkę, API sprawdza prawo i zapisuje zlecenie w bazie firmy, dopiero potem klient wysyła i odsyła
   stan. Zlecenie przerwane w trakcie ma stan `Unknown`.
3. Klient jest dziś budowany dla `net10.0`, a API Bluetooth wymaga `net10.0-windows10.0.19041.0`. **Sprawdzono 2026-12-27 w osobnej kopii:** całe
   rozwiązanie buduje się bez ostrzeżeń, 2079 testów przeszło (313 pominiętych, głównie SQL i okien), a publikacja klienta wymaga nadal
   tylko .NET Runtime. Dochodzą dwie biblioteki, ok. 25 MB. Pełnego skryptu wydania i instalatora nie uruchamiano.

### 4.3. Zasady

- **Program nie zamyka Phone Link sam.** Przy zajętym kanale mówi: „Telefon jest używany przez Łącze z telefonem. Zamknij je i spróbuj ponownie”.
- Połączenie trwa tylko na czas wysyłki, potem kanał jest wolny. Wysyłki z jednego komputera idą po kolei.
- Numer sprawdza istniejący `PhoneNumberService` (ADR-043). Treść nie może zakończyć sekcji wiadomości `bMessage`: próba ma na to test.
- Przed wysłaniem użytkownik widzi treść, odbiorcę i liczbę części. Polskie litery skracają część ze 160 do 70 znaków (w długiej wiadomości
  do 67), więc 393 znaki z próby to 6 części według zasad SMS. Koszt zależy od abonamentu.
- Program **tylko wysyła**. Bluetooth daje też dostęp do odebranych wiadomości i kontaktów: program ich nie czyta ani nie zapisuje.
- Numery i treść nie trafiają do logów ani zgłoszeń błędów. Wysyłki zapisuje się w historii firmy z autorem.
- Wysyłka jest domyślnie wyłączona i wymaga osobnego prawa firmy. Nic nie wysyła się samo, bez polecenia użytkownika.
- Testy automatyczne wyłącznie na atrapie telefonu, prawdziwe wysyłki robi właściciel.

## 5. Pierwsze zastosowanie: podatki do zapłaty

SMS do właściciela firmy: jaki podatek, za jaki okres, jaka kwota i do kiedy. Przykład:

> Firma ABC: podatki za 11.2026. Ryczałt 1 234,00 zł do 21.12.2026, VAT 2 500,00 zł do 28.12.2026.

1. **Miejsce:** RAPORTY → „Terminy podatkowe”, operacja „Wyślij SMS do właściciela” dla zaznaczonych terminów.
2. **Skąd dane:** termin, kwotę i stan podaje wyłącznie istniejący kalendarz (`TaxCalendar`). Osobnego liczenia nie ma.
3. **Których podatków dotyczy:** zaliczka na podatek dochodowy, ryczałt i wpłata VAT, jeszcze niezapłacone. Bez kwoty (trwający miesiąc, brak
   wytworzonego pliku JPK_VAT, wstrzymane obliczenie) SMS-a nie da się wysłać, a program podaje powód. Podatku 0 zł nie zgłasza.
4. **Odbiorca:** telefon z kontaktu „Właściciel” na karcie Twojej firmy. Bez poprawnego numeru program prowadzi do tego kontaktu.
5. **Kilku właścicieli:** każdy dostaje własną wiadomość tylko ze swoim podatkiem dochodowym. VAT płaci firma, więc odbiorców tej informacji
   wybiera użytkownik.
6. **Podgląd przed wysłaniem:** odbiorca, treść do poprawienia i liczba części. Przykład powyżej to 2 części.
7. **Bez numeru rachunku i odsyłaczy.** SMS z rachunkiem do wpłaty wygląda jak oszustwo. Rachunek, tytuł i kod QR są w programie (ADR-101).
8. **Po wysłaniu** przy terminie widać datę i stan SMS-a. Ponowna wysyłka wymaga potwierdzenia, a gdy kwota zmieniła się po wysłaniu, program to pokazuje.
   SMS nie oznacza terminu jako zrobionego.
9. **Zapis:** nowa tabela `tax.TaxNotifications` w bazie firmy: termin, kwota, odbiorca, numer, treść, stan, autor i czas. Wysłanych wpisów
   nie zmienia się.

Poza pierwszą wersją: składki ZUS (kalendarz ich kwoty nie zna, dopóki nie są zapłacone), wysyłka samoczynna, przypomnienia o fakturach i SMS-y
do kontrahentów.

Dla takich pojedynczych wiadomości Bluetooth wystarcza. Nadawcą jest numer sparowanego telefonu, który musi być w pobliżu. Do wysyłki masowej,
automatycznej albo z serwera lepsza będzie bramka SMS jako drugi dostawca tego samego interfejsu.

## 6. Decyzje właściciela (2026-12-27)

1. Zamknięcie Phone Link na czas wysyłki jest do przyjęcia. Zamyka je użytkownik, nie program.
2. SMS służy do poinformowania właściciela o konieczności zapłaty podatków, z kwotą i terminem.
3. Zaczynamy od Bluetooth. Bramka SMS najwyżej później. **Później tego samego dnia kolejność znów otwarta, a 2026-12-30 wdrożono SMS-fly** — [ADR-105](ADR-105-wysylka-sms-przez-sms-fly.md) §7 i §9. Bluetooth nadal czeka na polecenie.

## 7. Kolejność wdrożenia

1. Klient dla Windows 10.0.19041 razem ze skryptem wydania i licencjami, bez nowych funkcji.
2. `ISmsProvider`, dostawca Bluetooth i testy na atrapie. Z telefonem: zerwanie w trakcie przesyłania i brak zasięgu sieci.
3. Migracja firmy, prawo „Wysyłka SMS”, włącznik w ustawieniach firmy i API zleceń. Przy wydaniu trzeba zwiększyć `VatowiecSchema`.
4. Operacja i podgląd na ekranie „Terminy podatkowe”, instrukcja dla użytkownika.

**Kryteria akceptacji:** kwota i termin w SMS-ie są takie same jak na ekranie; wspólnik nie dostaje kwoty podatku drugiego wspólnika; bez kwoty albo
numeru nic nie wychodzi; przerwana wysyłka ma stan „nieustalony” i nie powtarza się sama; bez prawa albo przy wyłączonej wysyłce serwer odmawia.
