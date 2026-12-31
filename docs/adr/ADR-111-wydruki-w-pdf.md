# ADR-111: Wydruki od razu w pliku PDF

- **Status:** PRZYJĘTY — polecenie właściciela 2026-12-31: „Zapisuj wszystkie wydruki, które teraz są tworzone w html od razu w pliku .pdf — zamiast drukuj i otwierania
  przeglądarki albo parametrem instalacji/firmy; użyj gotowej biblioteki np. Microsoft.Playwright. Stwórz ADR, commit, wdrażaj, commit i push”.
- **Data:** 2026-12-31
- **Powiązane:** ADR-083 (szablony wydruków), ADR-074 §5 (wizualizacja UPO), ADR-091 (instalacja i wielkość wydania), ADR-079 (standard ekranu)

## 1. Problem

Wydruk powstaje dziś jako plik HTML i otwiera się w przeglądarce. Żeby mieć PDF, użytkownik musi sam wybrać „Drukuj”, „Zapisz jako PDF” i katalog. HTML trudno też wysłać klientowi
albo dołączyć do dokumentacji.

## 2. Decyzja

1. **Każdy wydruk programu zapisuje się od razu jako PDF** w tym samym katalogu i pod tą samą nazwą co dotąd HTML (`Dokumenty\[Firma]\Raporty\…`). Przeglądarka się nie otwiera.
   Program podaje ścieżkę, a obok komunikatu jest przycisk „Otwórz”.
2. **Bez parametru instalacji ani firmy.** Polecenie dopuszczało jedno albo drugie. PDF zastępuje HTML we wszystkich zastosowaniach, więc ustawienie nie miałoby czego wybierać.
3. **Szablony się nie zmieniają.** Serwer nadal wypełnia szablon HTML + Liquid (ADR-083), także własny szablon instalacji. Klient zamienia gotowy HTML na PDF na komputerze użytkownika.
4. **Zakres:** wszystkie rodzaje wydruków z `PrintKinds`, podgląd szablonu w Ustawieniach instalacji i wizualizacja UPO („Pokaż UPO” bez dołączonego PDF). „Podgląd” i „Pokaż UPO” otwierają
   gotowy PDF, bo do tego służą.
5. **Poza zakresem:** podgląd pliku JPK programem JpkViewer. To nie wydruk, tylko strona do przeglądania z wyszukiwaniem i przełącznikami, które w PDF by zniknęły.

## 3. Biblioteka

Rozważono dwie gotowe biblioteki, które sterują przeglądarką bez okna. Obie sprawdzono na Microsoft Edge zainstalowanym w systemie (pomiar 2026-12-31, publikacja win-x64):

| | Microsoft.Playwright 1.66.1 | PuppeteerSharp 26.3.0 |
|---|---|---|
| Wielkość w katalogu programu | 113 MB (własny Node.js) | 8 MB |
| Po spakowaniu | 43 MB | 3 MB |
| Mały wydruk | 0,7–1,5 s | 0,6 s |
| Licencja | MIT, a w niej Node.js z wieloma składnikami | MIT |

PDF tworzy w obu przypadkach ten sam silnik Edge. **Wybrano PuppeteerSharp**: Playwright powiększyłby instalator z 46 MB prawie dwukrotnie, a wydanie 0.1.5 właśnie z tego powodu przestało
zawierać .NET (ADR-091 §7).

Własnej przeglądarki program nie pobiera i nie dołącza. Używa Microsoft Edge, który jest częścią Windows 10 i 11, a gdy go nie ma — Google Chrome.

## 4. Zasady działania

1. **Brak przeglądarki albo jej błąd** (np. zasady firmy zabraniają trybu bez okna): wydruk nie ginie. Program zapisuje HTML jak dotąd i ostrzega, że PDF nie powstał i dlaczego.
2. **Dane nie wychodzą z komputera.** Przeglądarka działa bez sieci, z jednorazowym pustym profilem, i jest połączona z programem potokiem. Nie otwiera portu, przez który inny użytkownik
   tego samego serwera pulpitu zdalnego mógłby odczytać wydruk. Obrazu z internetu we własnym szablonie program nie pobierze i to powie; obraz trzeba wstawić jako `data:` (docs/wydruki.md).
3. **Plik powstaje w całości albo wcale:** zapis do pliku tymczasowego i zamiana. Gdy poprzedni PDF jest otwarty w programie, który go blokuje, program prosi o zamknięcie go.
4. **Duże wydruki.** PDF powstaje bez znaczników dostępności i spisu treści. Z nimi Edge odmówił wydruku 20 000 wierszy („Printing failed”) albo tworzył plik 116 MB. Bez nich 50 000 wierszy
   (granica wydruków VAT, ADR-083 §3.3) zapisało się w 30 s, w pliku 11 MB.
5. **Rozmiar i marginesy** podaje szablon (`@page`). Szablon bez nich dostaje A4 i marginesy 10 mm. Tła komórek są drukowane.

## 5. Konsekwencje

- Nowa zależność klienta z licencjami w `licenses/`. Serwer i usługa Operations się nie zmieniają. Bez migracji bazy.
- PDF zamienia wyłącznie `PdfPrinter`, a zapisuje `PrintFiles` — nowy wydruk nie uruchamia przeglądarki sam.
- Dawne pliki HTML zostają na dysku.

## 6. Stan wdrożenia (2026-12-31)

- Klient: `PdfPrinter` (HTML → PDF), `PrintFiles` (zapis), `MainViewModel.Prints.cs` (komunikat i „Otwórz”). Przyciski „Drukuj … (HTML)” nazywają się teraz „Zapisz … do PDF”.
- Testy: wszystkie rodzaje wydruków na danych przykładowych, UPO, rozmiar kartki według szablonu, brak sieci, duży wydruk, zablokowany plik, brak przeglądarki
  (`PrintPdfTests`) i zapis księgi w prawdziwym oknie (`PrintToPdf_InRealWindow`).
- **Znane ograniczenie, starsze od tej zmiany:** strona wydruku liczona przez program (np. 22 wpisy księgi) może zająć kilka kartek, gdy wiersze są wysokie. Na każdej z nich powtarza się wtedy
  ta sama „Suma strony”, a „Strona 1 z 2” nie zgadza się z liczbą kartek. Przy druku z przeglądarki było tak samo. Liczbę wpisów na stronie zmienia się w szablonie (docs/wydruki.md §3).
