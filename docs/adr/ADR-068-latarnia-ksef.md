# ADR-068: komunikaty Latarni KSeF na pasku stanu programu

Data: 2026-12-07. **Status: PRZYJĘTY** przez właściciela 2026-12-07 (polecenie „Wdrażaj”), wdrożony 2026-12-07.

Powiązane: ADR-048 (publiczne dane referencyjne w bazie systemowej, pobiera tylko usługa Operations), ADR-054 (sesja
przedłużana pracą), ADR-055 (KSeF — tylko Operations łączy się z MF), ADR-057 (bez odświeżania tabel w tle).

## 1. Polecenie właściciela (2026-12-07)

> Na pasku stanu w programie chciałbym dostać pływającą informację, że jutro od 14-tej KSeF nieczynny, albo o awarii.

Odpowiedzi właściciela:

1. Program **odpytuje API co jakiś czas** (wyjątek od zasady „bez odświeżania w tle” z ADR-057, która dotyczy tabel).
2. Zapowiedź przerwy pokazujemy **od razu** po jej ogłoszeniu przez MF.
3. Informacja o zakończonej awarii lub przerwie — **pierwszego dnia, w którym program jest włączony po jej końcu**
   („awaria była w piątek, otwieram program we wtorek — we wtorek widzę, że była awaria, a w środę już nie”).
   Program nie liczy terminów dosłania faktur (bez kalendarza dni roboczych).

## 2. Źródło (sprawdzone 2026-12-07)

Repozytorium MF `CIRFMF/ksef-latarnia` (commit `b3d8196`, `open-api.json` 1.0.0, `scenariusze.md`, `srodowiska.md`):

- Publiczne API bez autoryzacji; środowiska: PRD `https://api-latarnia.ksef.mf.gov.pl/`, TEST
  `https://api-latarnia-test.ksef.mf.gov.pl/`.
- `GET /status` — `AVAILABLE`, `MAINTENANCE`, `FAILURE`, `TOTAL_FAILURE` i komunikaty, z których status wynika.
- `GET /messages` — bieżące komunikaty (także zapowiedzi), zakończone jeszcze 30 dni; pola: `id` (≤ 24 znaki),
  `eventId` (wiąże początek i koniec awarii), `category` (`MAINTENANCE`, `FAILURE`, `TOTAL_FAILURE`), `type`
  (`MAINTENANCE_ANNOUNCEMENT`, `FAILURE_START`, `FAILURE_END`), `title` (≤ 80), `text` (≤ 3000), `start`, `end`
  (brak dla trwającej awarii), `published`, `version` (komunikat może być edytowany, np. przesunięty koniec przerwy).

## 3. Decyzje

1. **Pobiera wyłącznie usługa Operations** (jak kursy NBP i KSeF): co `KsefLighthouse:Minutes` minut (domyślnie 5,
   zakres 1–60) `/status` i `/messages` środowiska z `KsefLighthouse:Environment` (domyślnie `Production`; wyłącznie dwa adresy MF
   z dokumentacji, bez przekierowań, limit czasu 12 s, bez logowania treści). API i program nie łączą się z MF.
2. **Dane w bazie systemowej** (publiczne, wspólne dla wszystkich firm — ADR-048): `ref.KsefLighthouseMessages`
   (komunikat po `id` MF, aktualizowany przy nowej wersji) i `ops.KsefLighthouseSync` (status, czas ostatniej próby
   i ostatniego udanego pobrania, błąd bez treści odpowiedzi). Po udanym pobraniu komunikaty, których MF już nie
   podaje, są usuwane — baza odzwierciedla Latarnię, bez własnej historii.
3. **API:** `GET /api/v1/ksef-lighthouse` dla każdego zalogowanego (bez firmy i bez dodatkowego prawa). Żądanie jest
   **bierne**: nie przedłuża sesji (ADR-054) — odpytywanie w tle nie może trzymać zalogowanego, bezczynnego programu.
4. **Program:** co 5 minut pyta API, co 15 sekund przelicza komunikaty (zapowiedziana przerwa sama zmienia się w „trwa”).
   Pływający napis na pasku stanu (tym z użytkownikiem i firmą), kolor według wagi: awaria — czerwony, trwająca
   przerwa — pomarańczowy, zapowiedź — żółty, zakończone — szary. Dymek: pełne teksty MF i czas ostatniego pobrania.
   Brak odpowiedzi API — napis znika (bez komunikatów o błędzie).
5. **Co pokazujemy** (zdarzenie = `eventId` + `category`, liczy się najnowsza wersja komunikatów):
   - przerwa przed początkiem — „KSeF: planowana przerwa jutro 14:00–18:00”, w trakcie — „KSeF: trwa przerwa
     serwisowa do dziś 18:00”;
   - awaria bez komunikatu `FAILURE_END` i bez `end` w przeszłości — „KSeF: trwa awaria od dziś 10:00” (albo
     „trwa całkowita awaria”);
   - zakończona przerwa lub awaria — „KSeF: była awaria dziś 10:00–16:30” / „KSeF: była przerwa serwisowa …” tylko
     w dniu, w którym program pierwszy raz ją pokazał (data zapisywana lokalnie na komputerze użytkownika,
     `%LocalAppData%\Vatowiec\Desktop\ksef-notices.json`; wpisy starsze niż 60 dni są usuwane);
   - status inny niż `AVAILABLE` bez pasującego komunikatu — sam status („KSeF: trwa awaria”).
   Godziny w czasie lokalnym komputera; „dziś”/„jutro”/„wczoraj” zamiast daty, gdy pasuje. Kilka komunikatów —
   jeden pływający napis, najważniejsze pierwsze; najechanie myszą zatrzymuje napis.

## 4. Wdrożenie i ryzyko

- Migracja System `KsefLighthouseAdr068` (addytywna, bez zmiany istniejących danych). `VatowiecSchema` zostaje 2 — to samo,
  jeszcze niewydane wydanie co ADR-067 (numer rośnie raz na wydanie zmieniające bazę, ADR-056).
- Ryzyko: Latarnia niedostępna albo usługa Operations wyłączona — program nic nie pokazuje (stan „nie wiem” nie jest
  stanem „działa”); czas ostatniego pobrania jest w dymku. Zmiana API MF (nowe kody) — nieznane kategorie i typy są
  pomijane, bez awarii pobierania.
- Testy: odczyt przykładów z `open-api.json` (atrapa HTTP, bez sieci), dozwolone adresy, zapis i aktualizacja wersji,
  usuwanie komunikatów wycofanych, odpowiedź API, brak przedłużenia sesji, reguły napisów (zapowiedź, trwa, koniec
  awarii po `FAILURE_END`, zakończone tylko pierwszego dnia).
