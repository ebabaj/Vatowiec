# ADR-054: sesja przedłużana pracą, z górną granicą

Data: 2026-11-30. **Status: PRZYJĘTY przez właściciela i wdrożony 2026-11-30.**

Zmienia: ADR-015 (sesja i logowanie — „absolutne 30 minut, bez przesuwania
terminu”) i ADR-016 (timer klienta sprawdza absolutną datę sesji).

## 1. Problem

Sesja trwała 30 minut od zalogowania i nie przedłużała się przy pracy.
Właściciel podczas pobierania dokumentów z FakturaXL został wylogowany
16 sekund po zleceniu pobrania, w trakcie normalnej pracy. Ocena właściciela:
zabezpieczenie poszło za daleko — wylogowanie w trakcie pracy jest nie do
przyjęcia.

## 2. Decyzja

- **Bezczynność**: sesja wygasa po 30 minutach bez żadnego żądania do API.
  Każde uwierzytelnione żądanie liczy ten czas od nowa.
- **Górna granica**: sesja kończy się najpóźniej 12 godzin po zalogowaniu,
  także przy ciągłej pracy. Potem trzeba zalogować się ponownie.
- Bez zmian: unieważnienie sesji przy wylogowaniu, zmianie hasła lub stempla
  bezpieczeństwa, blokadzie, archiwizacji konta; kontrola sesji w bazie przy
  każdym żądaniu; cookie tylko w pamięci klienta.
- Odświeżanie postępu zadań w tle (import GUS, pobieranie z FakturaXL) liczy się
  jako praca — działa tylko, gdy zadanie trwa.

## 3. Rozwiązanie

- Konfiguracja: `Authentication:SessionMinutes` — bezczynność, 1–120 minut,
  domyślnie 30; `Authentication:SessionMaxHours` — górna granica, 1–24 godziny,
  domyślnie 12. Bezczynność nie przekracza górnej granicy.
- `security.UserSessions.ExpiresAtUtc` jest terminem bezczynności. Serwer przy
  każdym uwierzytelnionym żądaniu przesuwa go na `teraz + bezczynność`, najdalej
  do `CreatedAtUtc + górna granica`; zapis najwyżej raz na minutę na sesję,
  warunkowy (sesja nieunieważniona, termin tylko wydłużany). Bez migracji —
  kolumny już istnieją.
- Bilet cookie ma ważność górnej granicy; o bezczynności decyduje rekord sesji
  w bazie (jak dotąd sprawdzany przy każdym żądaniu).
- Odpowiedź każdego uwierzytelnionego żądania ma nagłówek
  `X-Vatowiec-Session-Expires` (UTC, ISO 8601). Klient przejmuje z niego termin,
  pasek stanu pokazuje „Sesja do: HH:mm” według ostatniej pracy, a timer
  klienta wylogowuje dopiero po bezczynności albo po górnej granicy.

## 4. Testy

- `SessionLifetimeTests`: wartości domyślne, ograniczenia konfiguracji,
  przesunięcie terminu z górną granicą.
- `AuthenticationIntegrationTests.SessionActivity_ExtendsIdleExpiryUpToMaximum`
  (SQL): praca co 25 minut utrzymuje sesję do 12 godzin, potem 401; nagłówek
  z terminem. Dotychczasowe testy wygaśnięcia po 31 minutach bezczynności
  i unieważnienia sesji przechodzą bez zmian.
- `DesktopTests.ServerExtendedExpiry_KeepsSessionWhileWorking`: klient przejmuje
  termin od serwera i wylogowuje dopiero po bezczynności.
