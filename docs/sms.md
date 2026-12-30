# SMS do właściciela o podatkach

Program może wysłać właścicielowi firmy SMS z kwotą podatku i terminem zapłaty. Wysyłka jest dobrowolna i na początku wyłączona.
SMS zleca zawsze użytkownik — program nigdy nie robi tego sam.

SMS-y idą przez płatny serwis [sms-fly.pl](https://sms-fly.pl). Trafia do niego numer telefonu właściciela i treść SMS-a.

## Przygotowanie konta

1. Załóż konto w SMS-fly na własną firmę. Jedno konto obsługuje wszystkie firmy w programie.
2. Zawrzyj z serwisem umowę powierzenia danych i zbierz zgody właścicieli na SMS-y.
3. Zarejestruj **nazwę swojej firmy** jako nadawcę: od 3 do 11 znaków, bez polskich liter. Serwis może poprosić o dokumenty firmy.
   Nie używaj nazwy ogólnej, np. „Info”: serwis ją przyjmuje, ale telefon odbiorcy może pokazać inną, np. „Wiadomosc”.
4. W ustawieniach interfejsu API włącz protokół HTTP i skopiuj klucz API.
5. Doładuj konto.

## Ustawienia w programie

1. **Ustawienia instalacji → Integracje zewnętrzne**, część „SMS-y do właścicieli firm”. Administrator wkleja klucz, wpisuje nazwę nadawcy
   i zapisuje. Program sprawdza połączenie i po chwili pokazuje saldo oraz nazwy nadawcy z konta. To sprawdzenie nie wysyła SMS-a.
2. **Ustawienia firmy → Integracje zewnętrzne → SMS.** Włącz wysyłkę w każdej firmie, która ma z niej korzystać. Możesz podać inną nazwę nadawcy.
3. **Użytkownicy.** Nadaj prawo firmy „Wysyłka SMS” osobom, które mają wysyłać. Nikt nie dostaje go automatycznie.
4. **Karta Twojej firmy → Kontakty.** W kontakcie „Właściciel” wpisz numer telefonu.

## Szablony treści

Ustawienia są w **Ustawienia firmy → Integracje zewnętrzne → SMS**. Na początku działa „Szablon programu”. Żeby mieć własną treść:

1. Wybierz **Nowy szablon**, nadaj mu nazwę i popraw treść. Przyciski pod treścią wstawiają kwoty, terminy i nazwy w miejscu kursora.
2. **Podgląd** pokaże SMS z przykładowymi kwotami i liczbę jego części.
3. Zaznacz **Domyślny**, jeśli ten szablon ma się otwierać od razu, i wybierz **Zapisz ustawienia SMS**. Szablonu z błędem program nie zapisze i napisze, co poprawić.

| W szablonie | Co wpisze program |
|---|---|
| `{{ firma }}`, `{{ wlasciciel }}` | Nazwę firmy i osobę, która dostanie SMS |
| `{{ okres }}`, `{{ termin }}` | Okres, gdy jest jeden dla wszystkich kwot, i najbliższy termin zapłaty |
| `{{ pit.kwota }}`, `{{ ryczalt.kwota }}`, `{{ vat.kwota }}` | Kwotę podatku. Zamiast `kwota` może być też `nazwa`, `okres` albo `termin` |
| `{% if vat %}…{% endif %}` | Fragment tylko wtedy, gdy SMS dotyczy VAT |
| `{% for n in naleznosci %}{{ n.nazwa }} {{ n.kwota }} {% endfor %}` | Wszystkie zaznaczone kwoty po kolei |
| `{{ pit_4 }}` | Własną zmienną, tutaj PIT-4 |

**Nazwy i zapis kwot.** Przy każdym podatku możesz zmienić nazwę, np. „PPE” zamiast „Ryczałt”, i wygląd kwoty: znak między tysiącami, liczbę miejsc po przecinku i znak przed groszami.
Dla wszystkich dat wybierasz jeden zapis. To zmienia tylko wygląd SMS-a. Kwoty program nie zaokrągla: jeśli ma grosze, pokaże je także przy ustawieniu „bez groszy”.

**Własne zmienne.** Dodaj np. „PIT-4” albo „ZUS pracowników” i wstaw je do szablonu. Ich wartości wpisujesz sam przed każdym wysłaniem, bo program ich nie zna. Dopóki jakiejś brakuje,
w treści jest napis „[PIT-4: brak]”, a SMS-a nie da się wysłać.

## Wysłanie SMS-a

1. Otwórz **RAPORTY → Terminy podatkowe** i zaznacz jeden lub kilka terminów. Kilka zaznaczysz z klawiszem Ctrl albo Shift.
2. Wybierz **SMS do właściciela…**. Program pokaże odbiorców, treść, liczbę części i przybliżony koszt.
   Możesz wybrać inny szablon, wpisać wartości własnych zmiennych i poprawić treść. Zmiana szablonu albo wartości wpisuje treść od nowa, więc ręczne poprawki rób na końcu.
3. Wybierz, kiedy SMS ma wyjść (niżej).
4. Wybierz **Zaplanuj** albo **Wyślij** i potwierdź. Wysłanego SMS-a nie można cofnąć.

- Każdy wspólnik dostaje osobny SMS ze swoim podatkiem. VAT firmy dodajesz ptaszkiem „Dodaj VAT firmy”; przy jednym właścicielu jest dodany od razu.
- „Bez polskich liter” często zmniejsza koszt: taki SMS mieści 160 znaków zamiast 70.
- Do właściciela, który dostał już SMS o tym terminie, program wyśle kolejny dopiero, gdy go zaznaczysz i potwierdzisz.
- W SMS-ie nie ma numeru rachunku ani odsyłaczy.

## Kiedy SMS wyjdzie

| Wybór | Co się stanie |
|---|---|
| **Wyślij X dni przed terminem płatności** | Program liczy dni robocze wstecz od najwcześniejszego terminu w SMS-ie. Proponuje 2 dni i godzinę 9:00 |
| **Wyślij w wybranym dniu i o wybranej godzinie** | Sam wybierasz dzień i godzinę |
| **Wyślij teraz** | SMS wychodzi od razu |

Własną liczbę dni i godzinę ustawisz w **Ustawienia firmy → Integracje zewnętrzne → SMS**. Godziny są polskie.

- Zaplanowany SMS program od razu przekazuje do SMS-fly. Gdy zobaczysz stan „Zaplanowany”, możesz wyłączyć komputer.
- **Zaplanowanego SMS-a nie da się zmienić w programie.** Zatrzymasz go tylko w koncie SMS-fly. Przycisk **Odwołaj** działa, dopóki SMS czeka w kolejce.
- Jeśli kwota podatku się zmieni, zaplanowany SMS i tak poda starą. Zatrzymaj go w koncie SMS-fly i zaplanuj nowy.
- Jeśli programu nie uda się połączyć z SMS-fly przed wybraną godziną, SMS dostanie stan „Nie wysłano”. Program nie wysyła spóźnionych SMS-ów.
- Wyłączenie SMS-ów w ustawieniach firmy nie zatrzymuje tych, które są już zaplanowane.

## Stan SMS-a

Stan jest w panelu, w szczegółach terminu i w kolumnie „SMS”.

| Stan | Co znaczy |
|---|---|
| W kolejce | Program jeszcze go nie przekazał albo czeka na odpowiedź serwisu |
| Zaplanowany na… | Serwis przyjął SMS i wyśle go o podanej godzinie |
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
- **SMS długo jest w kolejce** — na serwerze musi działać internet i usługa VATowiec Operations. Po godzinie program kończy próby stanem „Nie wysłano”; przy zaplanowanym SMS-ie próbuje do wybranej godziny.
