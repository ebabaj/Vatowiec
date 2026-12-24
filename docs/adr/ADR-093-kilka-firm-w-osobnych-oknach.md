# ADR-093: Praca na kilku firmach w osobnych oknach

Status: **PRZYJĘTY** (polecenie właściciela 2026-12-24), wdrożony 2026-12-24.
Powiązane: ADR-016 i ADR-032 (sesja i zapamiętane logowanie), ADR-054 (ważność sesji), ADR-091 (instalacja na jednym komputerze),
ADR-092 §11.9 (wybór firmy w menu), ADR-042/057 (układ tabel), ADR-064 (pliki PDF w katalogu tymczasowym).

## 1. Polecenie

> Jednoczesna praca na kilku firmach. Nadal nie można otworzyć każdej firmy w osobnym oknie. MainViewModel przechowuje kontekst
> tylko jednej firmy, a wersja jednostanowiskowa dodatkowo blokuje uruchomienie drugiej instancji programu.

## 2. Decyzja

1. **Jeden program, wiele okien.** Każde okno (`MainWindow`) ma własny `MainViewModel`, czyli własną firmę, ekran, szkice
   i zaznaczenia. Model jednej firmy zostaje — nie mieszamy danych dwóch firm w jednym modelu.
2. **Jedno logowanie.** Nowe okno korzysta z trwającej sesji (`SharedConnection`): bez pytania o hasło, a sesja i cookie nadal
   są tylko w pamięci programu. Dostęp do firmy sprawdza serwer przy każdym żądaniu, jak dotąd.
3. **Jak otworzyć:** lista firm w menu — ikona okna przy firmie albo Ctrl+Enter; ekran wyboru firmy — „Otwórz w nowym oknie”.
   Zwykły wybór firmy przełącza bieżące okno, jak dotąd. Firma otwarta już w innym oknie nie otwiera się drugi raz: program
   pokazuje tamto okno.
4. **Ponowne uruchomienie programu na jednym komputerze** nie kończy się komunikatem: działający program otwiera okno z listą firm
   (a przed zalogowaniem pokazuje swoje okno). Nadal działa jeden program, jeden silnik bazy i jedna część serwerowa.
   Sygnał idzie nazwanym zdarzeniem Windows w sesji użytkownika (`PersonalSingleInstance.Awaken`), bez portu i bez danych.
5. **Zamykanie.** Zamknięcie jednego okna nie kończy programu. Część serwerową zatrzymuje dopiero ostatnie okno.
6. **Wylogowanie i zmiana własnego hasła** dotyczą wszystkich okien, bo sesja jest jedna. Gdy w innym oknie są niezapisane zmiany
   albo trwa operacja, program nie wylogowuje, tylko pokazuje to okno; w przeciwnym razie zamyka pozostałe okna.
7. **Wygaśnięcie sesji** (instalacja sieciowa): wystarczy zalogować się w jednym oknie — pozostałe okna tego samego użytkownika
   wracają do swoich firm. Szkiców wygasła sesja nie zachowuje, jak dotąd.

## 3. Rzeczy wspólne dla okien

- **Ustawienia lokalne** (pinezka, powiększenie, firma domyślna…) zapisujemy w jednym pliku w całości, więc przed zmianą program
  czyta go na nowo — jedno okno nie cofa ustawień drugiego.
- **Układ tabel** jest ustawieniem użytkownika na serwerze: zapisany w jednym oknie od razu obowiązuje w pozostałych, bez pytania
  o konflikt.
- **Pliki PDF w katalogu tymczasowym** są podzielone według firm; zmiana firmy w jednym oknie nie usuwa plików drugiej.
- **Nieoczekiwany błąd interfejsu** pokazuje tylko to okno, w którym użytkownik pracuje.

## 4. Czego nie robimy

- Kart (zakładek) firm w jednym oknie: osobne okna można ułożyć obok siebie i przełączać z paska zadań.
- Osobnych procesów dla firm: wymagałyby drugiego logowania albo zapisania sesji na dysku (zakaz z ADR-016).

## 5. Dla autorów kolejnych zmian

Nie zakładaj, że w programie jest jedno okno: stan statyczny i pliki lokalne muszą działać przy kilku modelach naraz. Listę okien ma
wyłącznie `ProgramWindows`, a połączenie zwalnia `SharedConnection` — nie wywołuj `api.Dispose()` z ekranu.
Testy: `ProgramWindowsTests` (model) i `SideMenuUiTests` (prawdziwe okno).
