# Instalacja VATowca na jednym komputerze

To pełny VATowiec dla jednej osoby na jednym komputerze. **Wersja próbna (preview)** — służy do poznania programu;
nie prowadź w niej jedynej ewidencji firmy.

## Czego potrzebujesz

- Windows 10 albo 11 (64-bitowy, nie ARM),
- około 2 GB wolnego miejsca,
- internetu przy pierwszej instalacji (i przy aktualizacji, gdy brakuje składników Microsoftu),
- możliwości zatwierdzenia zmian jako administrator, gdy instalator doinstalowuje składniki Microsoftu.

## Instalacja krok po kroku

1. Pobierz plik `VATowiec-…-Setup.exe` ze strony [wydań programu](https://github.com/ebabaj/Vatowiec/releases).
2. Uruchom go dwukrotnym kliknięciem. Windows może pokazać niebieskie okno „System Windows ochronił ten komputer”, bo
   program nie ma płatnego podpisu cyfrowego. Wybierz **Więcej informacji**, potem **Uruchom mimo to**.
3. Klikaj **Dalej**. Jeśli na komputerze brakuje bezpłatnych składników Microsoftu — środowiska **.NET 10**, w którym działa
   program, bibliotek Visual C++ albo bazy danych **SQL Server LocalDB** — instalator pokaże stronę „Składniki Microsoftu”,
   pobierze je z serwera Microsoftu i zainstaluje:
   - gdy Windows zapyta o zgodę na zmiany, wybierz **Tak** (przy każdym składniku),
   - .NET i Visual C++ instalują się same, w okienku z paskiem postępu,
   - w angielskim oknie „Microsoft SQL Server 2025 LocalDB” wybierz **Next**, przeczytaj warunki, zaznacz
     **I accept…**, potem **Next**, **Install** i **Finish**.
4. Na końcu zostaw zaznaczone „Uruchom program VATowiec” i kliknij **Zakończ**.

## Pierwsze uruchomienie

Wymyśl login i hasło, wpisz nazwę firmy i — jeśli chcesz — NIP. Kliknij **Rozpocznij** i poczekaj minutę.
Potem zaloguj się tym loginem i hasłem. Hasła nie da się odczytać, więc zapisz je w bezpiecznym miejscu.

Kolejne firmy dodasz w menu **KONTO → Ustawienia instalacji**. Tam też włączysz tryb produkcyjny GUS i bramki JPK;
na początku oba działają testowo, więc deklaracje **nie** trafiają do urzędu.

## Kopie zapasowe

Otwórz firmę i wybierz **FIRMA → Kopie zapasowe → Utwórz lokalną kopię zapasową**. Kopia zostaje na Twoim komputerze: program
nie wysyła jej do internetu ani do autora programu. Każdą firmę kopiuje się osobno.

Awaria dysku zniszczy też kopie, dlatego co jakiś czas skopiuj je na inny dysk, np. pendrive:

1. Na tym samym ekranie kliknij **Otwórz folder kopii**. Pliki firmy są w
   `%LOCALAPPDATA%\Vatowiec\Personal\Backups`, w podfolderze z jej nazwą.
2. Skopiuj **wszystkie** pliki, których nazwa zaczyna się tak samo. Kompletna kopia to:

   | Plik | Co zawiera |
   |---|---|
   | `NAZWA.bak` | dane firmy: dokumenty, kontrahenci, ewidencje, ustawienia |
   | `NAZWA.manifest.json` | opis kopii; bez niego program jej nie odtworzy |
   | `NAZWA_Pliki_ROK.bak` | pliki zapisane w programie, np. JPK i UPO, osobno za każdy rok; jest tylko wtedy, gdy firma ma takie pliki |

3. Nie zmieniaj nazw plików i nie otwieraj ich w innych programach.

Kopia **nie zawiera** loginów i haseł do programu, uprawnień użytkowników, klucza GUS ani plików z folderu
`Dokumenty\[Firma]\Raporty`. Ten folder skopiuj osobno. Zapisane w firmie klucze i tokeny (KSeF, FakturaXL, DataPort) działają
tylko na tym komputerze — na nowym wpiszesz je jeszcze raz.

Na tym samym ekranie ustawisz przypomnienie o kopii albo kopię automatyczną. Automatyczna powstaje tylko wtedy, gdy program jest uruchomiony.

## Odtwarzanie danych z kopii

Dane odtwarza administrator, czyli osoba z loginem założonym przy pierwszym uruchomieniu.

### Na tym samym komputerze

Na przykład po pomyłce, gdy chcesz wrócić do stanu sprzed kilku dni.

1. Wybierz **FIRMA → Kopie zapasowe → Odtwórz dane z kopii…**.
2. Wybierz kopię z listy, kliknij **Odtwórz…** i potwierdź. Wszystko, co wpisano do tej firmy po dniu kopii, zniknie z programu.
   Przed zmianą program sam zachowa obecny stan: pojawi się na liście z dopiskiem „stan sprzed odtworzenia”.
3. Kliknij **Odśwież** pod listą „Zlecenia” na górze ekranu. Gdy przy odtworzeniu jest „Zakończone”, dane są gotowe.

Kopię, której nie ma już na liście, bo leży na innym dysku, wgraj tak jak na nowym komputerze (kroki 3–6 poniżej).

### Na nowym komputerze albo po wymianie dysku

1. Zainstaluj VATowca i uruchom go.
2. Przy pierwszym uruchomieniu wpisz login, hasło i **tymczasową nazwę firmy**, np. „Tymczasowa”. Nie wpisuj nazwy firmy z kopii,
   bo program odpowie, że nazwa jest zajęta.
3. Zaloguj się, otwórz firmę i wybierz **FIRMA → Kopie zapasowe → Odtwórz dane z kopii…**.
4. Kliknij **Otwórz folder na przeniesione kopie** i wgraj do niego komplet plików kopii: `NAZWA.bak`, `NAZWA.manifest.json`
   i wszystkie `NAZWA_Pliki_ROK.bak`. Wgraj je wprost do tego folderu, bez podfolderów. Możesz wgrać kopie kilku firm naraz.
5. Poczekaj do 5 minut i kliknij **Odśwież listę kopii**. Jeśli nie chcesz czekać, zamknij program i uruchom go ponownie.
6. Wybierz firmę z listy, kliknij **Odtwórz…** i potwierdź. Powtórz to dla każdej firmy.
7. Gdy przy zleceniu jest „Zakończone”, wybierz **FIRMA → Zmień firmę** i otwórz odtworzoną firmę. Sprawdź kilka ostatnich dokumentów.
8. Wpisz ponownie klucze i tokeny (KSeF, FakturaXL, DataPort, GUS) i załóż pozostałych użytkowników.
9. Firmę tymczasową usuniesz w **KONTO → Ustawienia instalacji → Firmy → Usuwanie firmy**, a pliki z folderu na przeniesione kopie
   możesz skasować. Kopie na pendrivie zachowaj.

### Gdy kopii nie ma na liście albo się nie odtwarza

- Sprawdź, czy obok `NAZWA.bak` leży `NAZWA.manifest.json` i czy nazwy plików są niezmienione.
- „W kopii brakuje bazy plików jednego z lat” — wgraj brakujący plik `NAZWA_Pliki_ROK.bak`.
- „Suma kontrolna… nie zgadza się” — plik jest uszkodzony. Skopiuj go jeszcze raz albo użyj innej kopii.
- „Kopia pochodzi z nowszej wersji programu” — zainstaluj tę samą albo nowszą wersję VATowca. Kopie ze starszych wersji program dostosowuje sam.
- Program sprawdza kopię, zanim zmieni dane. Gdy kopia jest zła, dane w programie zostają bez zmian.

Po samej ponownej instalacji programu na tym samym koncie Windows niczego nie odtwarzaj — dane zostały na dysku i program ich użyje.

## Nowsza wersja

Uruchom nowy instalator bez odinstalowywania programu. Przy pierwszym starcie VATowiec sam zrobi kopię wszystkich danych
(`Backups\_aktualizacja`) i dostosuje je do nowej wersji. Tych kopii nie ma na liście odtwarzania, dlatego przed
aktualizacją zrób też zwykłą kopię każdej firmy. Po aktualizacji z wersji 0.1.1 nowe uprawnienia, np.
„Wysyłka deklaracji”, zaznacz sobie w użytkownikach. Przy aktualizacji z wersji 0.1.4 albo starszej instalator jeden raz doinstaluje .NET 10
(wcześniejsze wersje miały własną kopię w katalogu programu, którą aktualizacja usuwa).

## Gdy coś nie działa

- Program już działa — sprawdź pasek zadań na dole ekranu.
- Uruchom komputer ponownie i spróbuj jeszcze raz; zapisane dane pozostają.
- Wybierz **Zgłoś błąd** (na ekranie logowania albo w menu POMOC). Przed wysłaniem zobaczysz całą treść zgłoszenia.
  Zgłoszenia są publiczne, więc nie wpisuj w nich nazw firm, NIP-ów ani kwot.

## Odinstalowanie

Ustawienia Windows → Aplikacje → VATowiec → Odinstaluj. Dane i kopie zostają w
`%LOCALAPPDATA%\Vatowiec\Personal`; po ponownej instalacji na tym samym koncie Windows program ich użyje.
Składniki Microsoftu (.NET, LocalDB, Visual C++) też zostają — mogą z nich korzystać inne programy.

---

## Dla osób budujących wydanie

Wymagane: .NET SDK 10, Inno Setup 6.3+, `artifacts/ksef-pdf` (z `tools/ksef-pdf/Build-KsefPdf.ps1`). Wydanie nie zawiera .NET:
wymaganą poprawkę .NET 10 oraz adresy i skróty instalatorów Microsoftu przypina `Vatowiec-Personal.iss` (kontrola:
`tools/release/Get-InstallerDependencies.ps1`, [ADR-091 §7](adr/ADR-091-instalacja-na-jednym-komputerze.md)).

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/release/build-personal-release.ps1 -Version 0.2.6-preview
```

Wynik: `artifacts/personal-releases/<wersja>/` — instalator, `SHA256SUMS.txt`, `payload-manifest.json`. Wydanie buduj
z zatwierdzonych zmian: inaczej zgłoszenia błędów mają oznaczenie `release-modified`. Próba w osobnym katalogu
i z osobnym AppId: `tools/release/Test-PersonalRelease.ps1` (steruje prawdziwym oknem — nie używaj wtedy komputera).
Decyzje: [ADR-091](adr/ADR-091-instalacja-na-jednym-komputerze.md).
