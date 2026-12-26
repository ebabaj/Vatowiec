# Zgłaszanie błędów

Dla użytkowników VATowca. Projekt techniczny: [ADR-090](adr/ADR-090-zglaszanie-bledow.md).

Program przygotowuje treść zgłoszenia, a Ty ją sprawdzasz i wysyłasz. Nie potrzebujesz konta na GitHubie. Program nigdy nie wysyła zgłoszenia sam.

Jeśli w formularzu nie ma przycisku **Wyślij zgłoszenie**, ta wersja programu nie obsługuje wysyłania. Użyj **Kopiuj zgłoszenie**.

## Skąd otworzyć formularz

- **POMOC → Zgłoś błąd.**
- **Zgłoś błąd** na ekranie logowania, także gdy serwer nie odpowiada.
- **Zgłoś błąd** obok czerwonego komunikatu na dole okna. Ten przycisk dołącza opis właśnie tego błędu, więc użyj go przede wszystkim. Pojawia się tylko przy błędach programu lub serwera,
  a nie przy brakujących danych, braku uprawnień czy braku połączenia. Znika po następnej operacji.

## Jak przygotować zgłoszenie

1. Wpisz tytuł i opis problemu. Kroki program wpisuje sam: ostatnie ekrany, zakładki i przyciski oraz chwile, w których pokazał błąd. Możesz je poprawić, uzupełnić albo
   usunąć. Nie ma w nich nazw firm, kontrahentów ani numerów dokumentów. Oczekiwane działanie bardzo pomaga, ale nie jest wymagane.
2. Sprawdź podgląd po prawej stronie. Dokładnie ta treść będzie publiczna.
3. Zaznacz, że podgląd jest w porządku. Każda zmiana treści wymaga ponownego zaznaczenia.
4. Wybierz **Wyślij zgłoszenie**. Program poda numer i adres, pod którym zobaczysz odpowiedzi.

Zamiast tego możesz wybrać **Kopiuj zgłoszenie** i wkleić je na <https://github.com/ebabaj/Vatowiec/issues/new> (wymaga konta GitHub) albo przekazać autorowi. Pierwszy wiersz to tytuł, reszta to treść.

## Gdy wysłanie się nie uda

| Komunikat | Co zrobić |
| --- | --- |
| „Nie wysłano…” | Zgłoszenie na pewno nie powstało. Komunikat podaje przyczynę. Wyślij ponownie albo skopiuj |
| „Wynik nieustalony…” | Zgłoszenie mogło powstać. Wybierz **Sprawdź ponownie**. To nie utworzy drugiego zgłoszenia |

Dopóki wynik jest nieustalony, treści nie da się zmienić. Po zamknięciu formularza nie sprawdzisz już tego zgłoszenia z programu.

**Wyślij jako nowe…** przygotowuje drugie zgłoszenie z tą samą treścią. Użyj go tylko, gdy sprawdzanie długo nic nie daje, bo w internecie mogą się wtedy pojawić dwa takie same.

## Zgłoszenia są publiczne

Każdy zobaczy zgłoszenie w internecie i nie da się go w pełni wycofać. **Nie wpisuj nazw firm, nazwisk, numerów faktur ani kwot.**

Program sam zastępuje oznaczeniami m.in. NIP, PESEL, numery rachunków i telefonów, numery KSeF, adresy e-mail, adresy serwerów, ścieżki plików i hasła oraz nazwy firm z Twojej listy.
Kwoty i numery dokumentów pokazuje jako podejrzane. Zamienisz je przyciskiem **Zamień podejrzane fragmenty**.

**Program nie rozpozna wszystkiego**, na przykład nazwiska albo nazwy kontrahenta. Dlatego zawsze przeczytaj podgląd.

## Co zawierają informacje diagnostyczne

Wersję programu, serwera i bazy, wersję Windows, miejsce w programie (ekran i zakładkę), sposób otwarcia formularza, kod i czas błędu oraz miejsce w kodzie programu, w którym powstał. Formularz pokazuje pełną listę. Możesz ją wyłączyć,
ale bez niej błąd dużo trudniej znaleźć.

Nie ma w nich nazwy firmy, loginu, nazwy komputera, adresu serwera ani danych z dokumentów.

Treść komunikatu błędu albo ostrzeżenia widocznego na dole okna jest osobno i domyślnie **niezaznaczona**, bo może zawierać nazwę kontrahenta albo numer faktury. Przed dołączeniem możesz ją poprawić.

## Luki bezpieczeństwa

Nie zgłaszaj ich w ten sposób. Użyj prywatnego zgłoszenia opisanego w [SECURITY.md](../SECURITY.md).
