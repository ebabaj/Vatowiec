VATowiec @VERSION@ - wersja próbna (preview)

Pełny VATowiec na jeden komputer z Windows 10 lub 11 (64-bit).
Nie prowadź w wersji próbnej jedynej ewidencji firmy.

URUCHOMIENIE
Menu Start -> VATowiec. Przy pierwszym uruchomieniu podaj login, hasło i nazwę
firmy. Hasła nie da się odczytać - zapisz je w bezpiecznym miejscu.

TWOJE DANE
%LOCALAPPDATA%\Vatowiec\Personal - bazy firm, klucze i kopie zapasowe
(podkatalog Backups). Nie zmieniaj i nie przenoś plików w tym katalogu.

KOPIA ZAPASOWA
FIRMA -> Kopie zapasowe -> Utwórz lokalną kopię zapasową. Kopia zostaje na tym
komputerze, program nigdzie jej nie wysyła. Co jakiś czas skopiuj ją na inny
dysk: "Otwórz folder kopii" i wszystkie pliki o tym samym początku nazwy
(NAZWA.bak, NAZWA.manifest.json i NAZWA_Pliki_ROK.bak).

ODTWORZENIE DANYCH
FIRMA -> Kopie zapasowe -> Odtwórz dane z kopii. Na nowym komputerze załóż
najpierw firmę o tymczasowej nazwie, a pliki kopii wgraj do folderu, który
otwiera "Otwórz folder na przeniesione kopie". Dokładna instrukcja:
https://github.com/ebabaj/Vatowiec/blob/main/docs/personal-windows-installation.md

NOWSZA WERSJA
Uruchom nowy instalator bez odinstalowywania. Program sam zrobi kopię danych
i dostosuje je do nowej wersji.

ODINSTALOWANIE
Ustawienia Windows -> Aplikacje -> VATowiec. Dane i kopie pozostają na dysku.
Składniki Microsoftu (.NET 10, SQL Server LocalDB, Visual C++) też zostają -
mogą z nich korzystać inne programy.

PROBLEMY
W programie wybierz POMOC -> Zgłoś błąd. Zgłoszenia są publiczne: nie wpisuj
w nich nazw firm, numerów NIP ani kwot.

Kod źródłowy i instrukcje: https://github.com/ebabaj/Vatowiec (licencja MIT).
Licencje użytych bibliotek są w podkatalogach licenses.
