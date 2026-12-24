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

Kopię firmy zrobisz w menu **FIRMA → Kopie zapasowe**. Pliki powstają w
`%LOCALAPPDATA%\Vatowiec\Personal\Backups`. Skopiuj je co jakiś czas na inny dysk — awaria komputera niszczy też kopie.

## Nowsza wersja

Uruchom nowy instalator bez odinstalowywania programu. Przy pierwszym starcie VATowiec sam zrobi kopię wszystkich danych
(`Backups\_aktualizacja`) i dostosuje je do nowej wersji. Po aktualizacji z wersji 0.1.1 nowe uprawnienia, np.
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
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/release/build-personal-release.ps1 -Version 0.2.5-preview
```

Wynik: `artifacts/personal-releases/<wersja>/` — instalator, `SHA256SUMS.txt`, `payload-manifest.json`. Wydanie buduj
z zatwierdzonych zmian: inaczej zgłoszenia błędów mają oznaczenie `release-modified`. Próba w osobnym katalogu
i z osobnym AppId: `tools/release/Test-PersonalRelease.ps1` (steruje prawdziwym oknem — nie używaj wtedy komputera).
Decyzje: [ADR-091](adr/ADR-091-instalacja-na-jednym-komputerze.md).
