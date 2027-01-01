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
- Podział na strony i stopka (§7 i §8): `PageLayout`, `PageSpace`, `PrintFooter`, 15 szablonów domyślnych. Test `PrintPagesTests` drukuje do PDF księgę, ewidencje VAT i ewidencję
  przychodów z krótkimi i bardzo długimi danymi i sprawdza, że liczba kartek równa się liczbie stron.

## 7. Strona wydruku to jedna kartka (polecenie właściciela 2026-12-31: „Popraw podział księgi na strony”)

**Problem.** Program dzielił księgę po 22 wpisy, bez względu na ich wysokość. Długa nazwa albo adres zajmuje kilka linii, więc jedna „strona” rozlewała się na dwie lub trzy kartki: numer strony
nie zgadzał się z kartką, a „Suma strony” powtarzała się na każdej z nich. Tak samo było w ewidencjach VAT i ewidencji przychodów.

**Decyzja.**

1. Szablon podaje w filtrze `strony` miejsce na wiersze (`wysokosc`, mm), wielkość pisma (`czcionka`, pt) i szerokości kolumn z długimi tekstami (`kolumny`, mm). Program szacuje wysokość każdego
   wiersza i zaczyna nową stronę, zanim zabraknie miejsca. Sumy stron i przeniesienia nadal liczy C#.
2. Liczba wpisów na stronie jest zmienna. Liczba w `strony:` zostaje jako górna granica.
3. Bez `wysokosc` filtr działa jak dawniej, więc **własne szablony instalacji się nie zmieniają**, a ich podział poprawia się dopiero po przeniesieniu tej linii (docs/wydruki.md §3).
4. Wiersz nie jest przecinany między kartkami, a suma strony drukuje się tylko raz. Wpis wyższy od całej kartki dostaje własną stronę i sam przechodzi na następną.
5. Wysokość jest szacowana z szerokości znaków Segoe UI, z zapasem, bo sumy muszą być znane przed wydrukiem, a przeglądarka działa u klienta. Pomiar: najwyższa strona 188,5 mm przy 194 mm miejsca.

## 8. Stopka „Wydruk z programu VATowiec…” (właściciel 2026-12-31: „Potrzebuję mieć możliwość wyłączenia stopki”)

1. **Jedno pole dla całej instalacji i wszystkich wydruków**: Ustawienia instalacji → Wydruki. Zapisuje się od razu, domyślnie stopka jest włączona. Znika napis z datą i godziną, a numery stron zostają.
2. Szablon czyta zmienną `wydruk.stopka`. Własny szablon sprzed tej zmiany, w którym zdanie zostało, też reaguje na ustawienie: `PrintFooter` dodaje warunek przy wydruku, a zapisanej treści nie rusza.
3. Ustawienie jest wierszem `print.PrintTemplates` o kodzie `wydruk-stopka` i ma tę samą niezmienną historię co szablony. **Bez migracji bazy.**
4. Wizualizacje faktur z KSeF i UPO nie są szablonami programu i tego ustawienia nie używają.

## 9. Stopka w dwóch częściach (polecenie właściciela 2027-01-01, po uwagach użytkowniczki 0.2.7)

Jedno pole z §8 zastępują dwa, niezależne od siebie: **„Pokaż nazwę programu VATowiec”** i **„Pokaż datę i godzinę wydruku”**. Numery stron nie zależą od żadnego.

| Nazwa programu | Data i godzina | Stopka |
|---|---|---|
| tak | tak | Wydruk z programu VATowiec, 31.12.2026 12:00 |
| tak | nie | Wydruk z programu VATowiec |
| nie | tak | Data wydruku: 31.12.2026 12:00 |
| nie | nie | (brak) |

1. **Bez migracji bazy.** Ustawienie zostaje w wierszu `wydruk-stopka`: `bez-programu`, `bez-daty` albo `nie`. Zapis `nie` z wersji 0.2.7 znaczy to samo co dotąd, czyli brak obu części.
2. Szablony programu drukują nową zmienną `wydruk.napis`. `wydruk.stopka` mówi teraz, czy w stopce jest cokolwiek; `wydruk.stopka_program` i `wydruk.stopka_data` podają każdą część osobno.
   Dawne zmienne (`wydruk.program`, `wydruk.data`, `wydruk.godzina`) mają zawsze wartość, bo szablon może ich używać w treści dokumentu.
3. **Własne szablony instalacji** mają zdanie wpisane wprost. Przy pełnej stopce drukuje się co do znaku tak jak dotąd, a przy częściowej zastępuje je `wydruk.napis`. Zapisanej treści program nie
   zmienia. Regułę ma wyłącznie `PrintFooter`. Zdania napisanego przez administratora własnymi słowami program nie rozpozna; wtedy trzeba użyć tych zmiennych.
4. Zapis zmienia tylko kliknięte pole, więc dwóch administratorów nie nadpisze sobie drugiego.

Testy: `PrintTemplateTests` (każdy szablon w każdym układzie, własne szablony), `PrintTemplateApiSqlTests`, `PrintTemplatesDesktopTests`, `PrintPagesTests` (PDF).

## 10. Zgłoszenie „PDF działa dopiero po ponownym uruchomieniu programu” (2027-01-01)

Użytkowniczka 0.2.7: PDF nie powstawał, dopóki nie zamknęła i nie uruchomiła programu jeszcze raz. Treści komunikatu nie podała.

**Problemu nie udało się odtworzyć.** PDF powstał od razu w każdej próbie:

| Próba | Wynik |
|---|---|
| biblioteki z wydania 0.2.7, pierwszy i drugi wydruk | 1,1 s i 0,5 s |
| cztery wydruki naraz | wszystkie powstały |
| katalog tymczasowy, którego nie ma | powstał |
| czysta instalacja 0.2.7 instalatorem, pierwsze uruchomienie: kreator, logowanie, wydruk | 1,2 s |
| instalacja 0.2.6, aktualizacja do 0.2.7 przy otwartym programie, pierwszy wydruk | 1,2 s |

Mechanizm nie ma osobnej inicjalizacji: każdy wydruk uruchamia nową przeglądarkę z nowym profilem, więc stan programu nie przechodzi między wydrukami.

**Znaleziony i poprawiony błąd.** Gdy przeglądarka w ogóle się nie uruchomi, PuppeteerSharp zgłasza `ProcessException`, który nie dziedziczy po `PuppeteerException`. Program go nie
przechwytywał: zamiast zapasowego HTML z powodem (§4 pkt 1) pokazywał „Wystąpił nieoczekiwany błąd programu” i nie zapisywał nic. Teraz zapisuje HTML, a komunikat mówi, na czym stanęło:
przeglądarka „nie uruchomiła się w tle” albo „nie utworzyła pliku PDF”. Gdy program działa jako administrator, podaje też to.

**Najbardziej prawdopodobna przyczyna, niepotwierdzona.** Instalator uruchomiony jako administrator otwiera na końcu program także jako administrator. Edge uruchomiony z takimi prawami potrafi
sam uruchomić się ponownie ze zwykłymi i wtedy program traci z nim połączenie. Po zamknięciu programu i otwarciu go skrótem przyczyna znika. Próba wymaga zgody Windows na uruchomienie jako
administrator, więc musi ją zrobić właściciel: prawy przycisk na skrócie VATowca → „Uruchom jako administrator” → dowolny wydruk. Do czasu tej próby sposobu uruchamiania przeglądarki
i instalatora nie zmieniamy.

Testy: `PrintPdfTests.BrowserThatDoesNotStart_IsAProblem_NotAnError`, `Failure_SaysWhatStopped`.
