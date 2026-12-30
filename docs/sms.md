# SMS do właściciela o podatkach

Program może wysłać właścicielowi firmy SMS z kwotą podatku i terminem zapłaty. Wysyłka jest dobrowolna i na początku wyłączona.
SMS wysyła zawsze użytkownik — program nigdy nie robi tego sam.

SMS-y idą przez płatny serwis [sms-fly.pl](https://sms-fly.pl). Trafia do niego numer telefonu właściciela i treść SMS-a.

## Przygotowanie konta

1. Załóż konto w SMS-fly na własną firmę. Jedno konto obsługuje wszystkie firmy w programie.
2. Zawrzyj z serwisem umowę powierzenia danych i zbierz zgody właścicieli na SMS-y.
3. Zarejestruj nazwę nadawcy: od 3 do 11 znaków, bez polskich liter. Serwis może poprosić o dokumenty firmy.
4. W ustawieniach interfejsu API włącz protokół HTTP i skopiuj klucz API.
5. Doładuj konto.

## Ustawienia w programie

1. **Ustawienia instalacji → Integracje zewnętrzne**, część „SMS-y do właścicieli firm”. Administrator wkleja klucz, wpisuje nazwę nadawcy
   i zapisuje. Program sprawdza połączenie i po chwili pokazuje saldo oraz nazwy nadawcy z konta. To sprawdzenie nie wysyła SMS-a.
2. **Ustawienia firmy → Integracje zewnętrzne → SMS.** Włącz wysyłkę w każdej firmie, która ma z niej korzystać. Możesz podać inną nazwę nadawcy.
3. **Użytkownicy.** Nadaj prawo firmy „Wysyłka SMS” osobom, które mają wysyłać. Nikt nie dostaje go automatycznie.
4. **Karta Twojej firmy → Kontakty.** W kontakcie „Właściciel” wpisz numer telefonu.

## Wysłanie SMS-a

1. Otwórz **RAPORTY → Terminy podatkowe** i zaznacz jeden lub kilka terminów. Kilka zaznaczysz z klawiszem Ctrl albo Shift.
2. Wybierz **SMS do właściciela…**. Program pokaże odbiorców, treść, liczbę części i przybliżony koszt. Treść możesz poprawić.
3. Wybierz **Wyślij** i potwierdź. Wysłanego SMS-a nie można cofnąć.

- Każdy wspólnik dostaje osobny SMS ze swoim podatkiem. VAT firmy dodajesz ptaszkiem „Dodaj VAT firmy”; przy jednym właścicielu jest dodany od razu.
- „Bez polskich liter” często zmniejsza koszt: taki SMS mieści 160 znaków zamiast 70.
- Do właściciela, który dostał już SMS o tym terminie, program wyśle kolejny dopiero, gdy go zaznaczysz i potwierdzisz.
- W SMS-ie nie ma numeru rachunku ani odsyłaczy.

## Stan SMS-a

Stan jest w panelu, w szczegółach terminu i w kolumnie „SMS”.

| Stan | Co znaczy |
|---|---|
| W kolejce | Program jeszcze go nie przekazał albo czeka na odpowiedź serwisu |
| Przyjęty | Serwis przyjął SMS |
| Wysłany | SMS wyszedł do operatora; doręczenia jeszcze nie potwierdzono |
| Doręczony | Telefon odebrał SMS |
| Nie doręczono | Serwis nie doręczył SMS-a; powód jest obok |
| Nie wysłano | SMS nie wyszedł; popraw to, co podaje powód, i wyślij ponownie |
| Wynik nieustalony | Połączenie się zerwało. Sprawdź SMS w koncie SMS-fly, zanim wyślesz go drugi raz |

Dopisek „inna kwota” w kolumnie „SMS” znaczy, że podatek zmienił się po wysłaniu.

## Gdy SMS nie wychodzi

- **„Brakuje środków”** — doładuj konto i odczekaj 5 minut. Wcześniej serwis powtórzy poprzednią odmowę.
- **„SMS-fly odrzucił klucz API”** — sprawdź klucz i to, czy w koncie jest włączony protokół HTTP.
- **„SMS-fly nie zna tej nazwy nadawcy”** — wpisz nazwę dokładnie tak jak w koncie.
- **SMS długo jest w kolejce** — na serwerze musi działać internet i usługa VATowiec Operations. Po godzinie program kończy próby stanem „Nie wysłano”.
