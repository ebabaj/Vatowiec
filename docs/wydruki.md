# Wydruki — jak dostosować wygląd (dla administratora instalacji)

Każdy wydruk VATowca (np. księga przychodów i rozchodów, arkusz spisu z natury) powstaje z **szablonu**.
Szablon można zmienić bez nowej wersji programu: **Ustawienia instalacji → Wydruki (szablony)**. Zmiana obowiązuje
od razu na wszystkich stanowiskach i we wszystkich firmach tej instalacji. Zmieniać szablony może tylko administrator
instalacji. Każda zmiana jest zapisywana w historii (kto, kiedy, treść przed i po).

Podstawa techniczna: [ADR-083](adr/ADR-083-szablony-wydrukow.md) i [ADR-111](adr/ADR-111-wydruki-w-pdf.md).

**Każdy wydruk zapisuje się od razu jako plik PDF** w `Dokumenty\[Firma]\Raporty`. Nic nie otwiera się samo: na dole okna program podaje, gdzie jest
plik, a obok jest przycisk **Otwórz**. Ponowny zapis tego samego wydruku zastępuje poprzedni plik. Jeżeli masz go otwartego w programie, który go blokuje,
VATowiec poprosi o zamknięcie.

PDF tworzy po cichu Microsoft Edge, który jest w Windows 10 i 11, a gdy go nie ma — Google Chrome. Dane nie wychodzą z komputera. Bez obu przeglądarek program
zapisze wydruk jako HTML i o tym powie. Tak samo zrobi, gdy przeglądarka się nie uruchomi albo nie utworzy pliku. Jeżeli w komunikacie jest, że VATowiec działa jako
administrator, zamknij go, otwórz zwykłym skrótem i zapisz wydruk jeszcze raz.

## 1. Ekran „Wydruki”

- Po lewej lista wydruków; napis „zmieniony w tej instalacji” oznacza, że obowiązuje Twój szablon, a nie domyślny.
- Pod listą jest **Stopka wszystkich wydruków** z dwoma niezależnymi polami: **Pokaż nazwę programu VATowiec** i **Pokaż datę i godzinę wydruku**. Dotyczą wszystkich wydruków instalacji,
  a numery stron zostają. Zapisują się od razu, bez „Zapisz szablon”, i działają także we własnych szablonach ze zdaniem „Wydruk z programu…”. Gdy piszesz stopkę własnymi słowami,
  użyj `{% if wydruk.stopka %}{{ wydruk.napis }}{% endif %}`.
- Zakładka **Szablon** — treść szablonu. Zakładka **Zmienne** — dane, które program podaje do wydruku. Zakładka
  **Jak zmienić wydruk** — skrót tej instrukcji.
- Operacje po prawej:
  - **Podgląd (dane przykładowe)** — wypełnia treść z pola (także niezapisaną) fikcyjnymi danymi i otwiera wynik
    w PDF. Szablonu nie zapisuje.
  - **Zapisz szablon** — program sprawdza składnię i próbne wypełnienie. Szablon z błędem nie zostanie zapisany,
    a komunikat wskaże miejsce błędu.
  - **Przywróć domyślny…** — wraca do szablonu dostarczonego z programem (Twoja treść zostaje w historii).
  - **Zapisz do pliku** — zapisuje treść z pola w `Dokumenty\VATowiec\Szablony wydruków\<kod>.liquid`, a obok opis
    zmiennych `<kod>.zmienne.txt`. Plik możesz edytować w dowolnym edytorze tekstu (np. Notatnik, Visual Studio Code).
  - **Wczytaj z pliku…** — wczytuje plik (UTF-8) do pola, bez zapisu. Potem podgląd i „Zapisz szablon”.
  - **Odśwież**, **Zamknij**.

Jeżeli inny administrator zmienił szablon w tym samym czasie, zapis zostanie odrzucony — zapisz swoją wersję do pliku,
odśwież ekran i przenieś zmiany.

## 2. Z czego składa się szablon

Szablon to zwykła strona **HTML** (znaczniki i style CSS w części `<style>`) z miejscami na dane w języku **Liquid**.
Wszystko poza znacznikami `{{ … }}` i `{% … %}` trafia do wydruku bez zmian.

| Zapis | Znaczenie |
|---|---|
| `{{ firma.nazwa }}` | wstawia wartość zmiennej (lista zmiennych — zakładka „Zmienne”) |
| `{{ w.razem_przychod \| kwota }}` | kwota w formacie `1 234,56`; pusta kwota — pusty tekst |
| `{{ p.ilosc \| ilosc }}` | ilość, do 4 miejsc po przecinku |
| `{{ x \| liczba: 3 }}` | liczba z 3 miejscami po przecinku (bez parametru — do 2 miejsc) |
| `{{ firma.nip \| default: "—" }}` | wartość albo tekst zastępczy, gdy jej brak |
| `{% if firma.nip %} … {% endif %}` | fragment tylko wtedy, gdy wartość jest podana |
| `{% for w in ksiega.wpisy %} … {% endfor %}` | powtórzenie fragmentu dla każdego elementu listy |
| `{% assign strony = ksiega \| strony: 22 %}` | podział księgi na strony (niżej) |
| `{% comment %} … {% endcomment %}` | komentarz — nie trafia do wydruku |

Tekst danych (np. nazwa kontrahenta ze znakiem `<` albo `&`) program zawsze bezpiecznie koduje — nie zepsuje strony.
Szablon nie ma dostępu do bazy, plików ani innych danych niż te z zakładki „Zmienne”.

Pełny opis języka Liquid (filtry `upcase`, `date`, `replace`, pętle, warunki) jest w dokumentacji silnika Fluid:
<https://github.com/sebastienros/fluid> i w opisie języka Liquid: <https://shopify.github.io/liquid/>.

## 3. Księga przychodów i rozchodów (`kpir`)

Wydruk uruchamia się w księdze: DOKUMENTY → Księga przychodów i rozchodów → **Zapisz księgę do PDF**. Obejmuje
miesiące wybrane w filtrze okresu, w obrębie jednego roku. Plik trafia do
`Dokumenty\[Firma]\Raporty\KPiR\KPiR_RRRR-MM_RRRR-MM.pdf`.

Szablon domyślny odtwarza wzór z rozporządzenia: strona tytułowa, tabela kolumn wzoru roku (17 kolumn do 2025 r.,
19 od 2026 r.), na każdej stronie wiersze „Suma strony”, „Przeniesienie z poprzedniej strony” i „Razem od początku
roku”, a po każdym miesiącu podsumowanie miesiąca i sumy od początku roku.

**Podział na strony liczy program** (przeglądarka nie zna sum stron):

```liquid
{% assign strony = ksiega | strony: 22 %}          {% comment %} 22 wpisy na stronie {% endcomment %}
{% assign strony = ksiega | strony: 22, true %}    {% comment %} każdy miesiąc od nowej strony {% endcomment %}
{% for strona in strony %}
  Strona {{ strona.numer }} z {{ strona.liczba_stron }}
  {% for w in strona.wiersze %}
    {% if w.rodzaj_wiersza == "wpis" %} {{ w.lp }}. {{ w.nr_dowodu }} {{ w.razem_przychod | kwota }} {% endif %}
    {% if w.rodzaj_wiersza == "miesiac" %} Podsumowanie miesiąca: {{ w.nazwa }} {% endif %}
  {% endfor %}
  Suma strony: {{ strona.suma_strony.razem_przychod | kwota }}
  Przeniesienie z poprzedniej strony: {{ strona.przeniesienie.razem_przychod | kwota }}
  Razem od początku roku: {{ strona.razem_od_poczatku_roku.razem_przychod | kwota }}
{% endfor %}
```

### Żeby strona mieściła się na jednej kartce

Wpis z długą nazwą albo adresem jest wyższy, więc stała liczba wpisów nie wystarcza. Szablony domyślne księgi, ewidencji VAT i ewidencji przychodów podają programowi wymiary, a program
sam zaczyna nową stronę, zanim zabraknie miejsca:

```liquid
{% assign strony = ksiega | strony: 40, wysokosc: 135, czcionka: 7, kolumny: "nr_dowodu=19; kontrahent_nazwa=28; kolumna_wolna+opis_kolumny_wolnej:6=10" %}
```

- `strony: 40` — najwyżej tyle wpisów na stronie;
- `wysokosc` — miejsce na same wpisy w milimetrach, bez nagłówka tabeli, sum i stopki;
- `czcionka` — pismo tabeli w punktach, takie jak w `<style>`;
- `kolumny` — kolumny z długimi tekstami i ich szerokości w milimetrach, takie jak w tabeli. `+` łączy teksty jednej kolumny pisane od nowej linii, a `:6` oznacza mniejsze pismo.

Po zmianie szerokości kolumn albo pisma w `<style>` zmień też te liczby. Gdy strona wychodzi poza kartkę, zmniejsz `wysokosc`.

**Własny szablon zapisany przed tą zmianą** dzieli się nadal tylko według liczby wpisów. Żeby to poprawić, zapisz swój szablon do pliku, przywróć domyślny i przenieś swoje zmiany.

### Przykłady zmian

**Rodzaj działalności na stronie tytułowej** — program go nie zna; wpisz go w szablonie. Znajdź:

```html
<div class="pole"></div>
<div class="opis">Rodzaj działalności</div>
```

i wpisz tekst w pierwszym wierszu, np. `<div class="pole">usługi informatyczne</div>`. Jeżeli instalacja obsługuje
kilka firm o różnej działalności, użyj warunku: `{% if firma.nip == "0000000000" %}usługi{% else %}handel{% endif %}`.

**Większa czcionka tabeli** — w części `<style>` zmień `font-size` w regule `body`, a w podziale na strony tak samo `czcionka`.

**Logo albo nagłówek biura** — dopisz na początku `<body>` dowolny HTML, np.
`<div style="text-align:right">Biuro Rachunkowe Przykład</div>`. Obrazek można wstawić jako adres `data:` (obraz
zakodowany w tekście). Obrazu podanego adresem z internetu program nie pobierze i o tym powie.

**Bez strony tytułowej** — usuń blok `<div class="tytul"> … </div>`.

## 4. Rejestr VAT (`vat-register`)

Wydruk z ekranu DOKUMENTY → Rejestry VAT → **Zapisz rejestr do PDF**. Zapisuje dokładnie to, co widać w tabeli:
wybrany rejestr (albo wszystkie rejestry sprzedaży lub zakupu), miesiące, „tylko do JPK”, filtry i kolejność.
Bez sortowania wiersze idą w kolejności pliku JPK, z jego Lp. Plik:
`Dokumenty\[Firma]\Raporty\Rejestry VAT\Rejestr_VAT_sprzedaz_RRRR-MM.pdf` (albo `…_zakup_…`, z nazwą rejestru).

Szablon domyślny ma kolumny kwot tylko dla pól ewidencji użytych w drukowanych wierszach — w pętli:

```liquid
{% for c in ewidencja.kolumny %}<th>{{ c.nazwa }}</th>{% endfor %}          {% comment %} nagłówki, np. „Netto 23%” {% endcomment %}
{% for c in ewidencja.kolumny %}<td>{{ w.kwoty[c.pole] | kwota }}</td>{% endfor %}   {% comment %} kwoty wiersza {% endcomment %}
```

Stały układ kolumn (np. zawsze netto i VAT 23% i 8%) uzyskasz, wpisując pola wprost: `{{ w.kwoty.K_19 | kwota }}`,
`{{ w.kwoty.K_20 | kwota }}` — kody pól i ich opisy są w zakładce „Zmienne”. Sumy stron, przeniesienia, podsumowania
miesięcy i zestawienie pól liczy program, **bez wierszy FP** (faktura do paragonu — tak jak w JPK); wiersz FP jest na
wydruku z dopiskiem „poza sumami”. Podział na strony działa jak w księdze (§3).

Miesiące sprzed października 2020 r. (z importu historii) nie mają pól JPK. Gdy są na wydruku, `ewidencja.wedlug_stawek` jest prawdą, a szablon domyślny
dodaje kolumny netto i VAT według stawek: `{{ w.netto_wedlug_stawek | kwota }}` i `{{ w.vat_wedlug_stawek | kwota }}`.

## 5. Ewidencja VAT w całości (`vat-records`)

Wydruk z ekranu DOKUMENTY → Rejestry VAT → **Zapisz ewidencję VAT do PDF**. Zapisuje miesiące wybrane na ekranie, ale
**całą ewidencję** — sprzedaż i zakup ze wszystkich rejestrów, w kolejności pliku JPK, bez filtrów tabeli. Plik:
`Dokumenty\[Firma]\Raporty\Rejestry VAT\Ewidencja_VAT_RRRR-MM.pdf`.

Szablon drukuje po kolei części z listy `ewidencje` (najpierw sprzedaż, potem zakup); każda część ma te same zmienne
co `ewidencja` w wydruku rejestru (rozdział 4), także `kolumny`, `suma`, `miesiace`. Strony każdej części:

```liquid
{% for e in ewidencje %}
  {% assign strony = e | strony: 24 %}
  ...
{% endfor %}
```

Części są też osobno jako `sprzedaz` i `zakup` (np. tylko zakup: `{% assign strony = zakup | strony: 24 %}`).
Na końcu podsumowanie pól deklaracji JPK_V7 — `deklaracja.pola` (pole, nazwa, kwota w pełnych złotych) albo wprost
`deklaracja.kwoty.P_38`, oraz `deklaracja.nalezny`, `deklaracja.naliczony`, `deklaracja.roznica`. Kwoty liczy program
tak jak przy tworzeniu pliku JPK (bez FP, bez rejestrów poza JPK). Nadwyżki z poprzedniej deklaracji (P_39), ulg kas
i zwrotów wydruk nie zna, dlatego nie pokazuje kwoty do zapłaty.

## 6. Spis z natury (`kpir-inventory`)

Wydruk z formularza spisu: DOKUMENTY → Księga przychodów i rozchodów → Spisy z natury → spis → **Zapisz spis do PDF**.
Zapisuje stan formularza, także niezapisany. Plik: `Dokumenty\[Firma]\Raporty\Spisy z natury\Spis_z_natury_RRRR-MM-DD.pdf`.
Zmienne: zakładka „Zmienne” (`spis.*`, lista `pozycje`, `firma.*`, `wydruk.*`).

## 7. Zaliczki na podatek dochodowy (`income-tax`)

Wydruk z ekranu DOKUMENTY → Zaliczki na podatek dochodowy → **Zapisz do PDF**: cały rok wybranego właściciela. Okres
zapisany drukuje się z kwotami zapisanej wersji, niezapisany — z bieżącego obliczenia, z dopiskiem „niezapisane”. Plik:
`Dokumenty\[Firma]\Raporty\Podatek dochodowy\Zaliczki_PIT_RRRR_<właściciel>.pdf`.

Okresy drukuje pętla `{% for o in rozliczenie.okresy %}`; tylko okresy zapisane: `{% if o.zapisano %}…{% endif %}`.
Kwoty od przychodów do podatku są liczone od początku roku; `zaliczka_nalezna`, `do_wplaty` i `wplacono` dotyczą samego
okresu. Poza tym są listy `wplaty` i `korekty` oraz `podatnik.*`.

## 8. Ewidencja przychodów (`revenue-records`)

Wydruk z ekranu DOKUMENTY → Ewidencja przychodów (ryczałt) → **Zapisz ewidencję do PDF**: miesiące jednego roku, w kolumnach
wzoru ewidencji. Plik: `Dokumenty\[Firma]\Raporty\Ewidencja przychodów\Ewidencja_przychodow_RRRR-MM_RRRR-MM.pdf`.

Podział na strony działa jak w księdze (§3). Każdy miesiąc zaczyna nową
stronę. Kolumny stawek drukuje pętla `{% for k in ewidencja.kolumny %}`; sumy stron i przeniesienia liczy program.

## 9. Ryczałt (`lump-sum`)

Wydruk z ekranu DOKUMENTY → Ryczałt → **Zapisz do PDF**: cały rok wybranego właściciela — okresy, zestawienie roczne do
przepisania do PIT-28, najem prywatny, korekty i wpłaty. Okres niezapisany ma dopisek „niezapisane”. Plik:
`Dokumenty\[Firma]\Raporty\Podatek dochodowy\Ryczalt_RRRR_<właściciel>.pdf`.

## 10. Środki trwałe i wyposażenie (`asset-*`)

Siedem wydruków z ekranu DOKUMENTY → Środki trwałe i wyposażenie. Pliki: `Dokumenty\[Firma]\Raporty\Środki trwałe\….pdf`.

| Kod | Wydruk | Skąd |
| --- | --- | --- |
| `asset-register` | ewidencja środków trwałych i wartości niematerialnych z odpisami roku | lista |
| `asset-equipment` | ewidencja wyposażenia | lista |
| `asset-year` | odpisy roku, miesiąc po miesiącu | lista |
| `asset-plan` | plan odpisów jednego środka | karta |
| `asset-statement` | zestawienie odpisów miesiąca albo korekta | zestawienia odpisów |
| `asset-acceptance` | OT — przyjęcie środka | karta |
| `asset-disposal` | LT — likwidacja albo inne zakończenie używania | karta |

Dane środka mają we wszystkich siedmiu te same nazwy, więc fragment szablonu można przenieść między wydrukami.

## 11. Podsumowanie pliku JPK (`jpk-ledger`)

Wydruk z ekranu RAPORTY → Pliki JPK: księga, ryczałt, środki trwałe → **Zapisz podsumowanie do PDF**: okres, sumy, obliczenie dochodu (księga),
uwagi i różnice korekty od złożonego pliku. Plik: `Dokumenty\[Firma]\Raporty\JPK\Podsumowanie_<rodzaj>_<od>-<do>.pdf`.

To wydruk dla firmy, nie wizualizacja całego pliku. Wiersze księgi, ewidencji i środków trwałych drukują wydruki z §6–§10.

## 12. Gdy coś pójdzie nie tak

- **Szablon nie daje się zapisać** — komunikat podaje błąd składni (np. brak `{% endif %}` albo `{% endfor %}`).
  Popraw go albo użyj „Przywróć domyślny…”.
- **Wydruk kończy się komunikatem o błędzie szablonu** — szablon odwołuje się do danych w sposób, którego program nie
  może wykonać (np. zbyt długa pętla). Popraw szablon w Ustawieniach instalacji → Wydruki albo przywróć domyślny.
- **Nowa wersja programu** może poprawić szablon domyślny. Szablonu zmienionego w instalacji program nie zmienia sam.
  Żeby przejąć poprawki: zapisz swój szablon do pliku, przywróć domyślny, porównaj oba i przenieś swoje zmiany.
- Zmienne opisane w zakładce „Zmienne” są stałe — kolejne wersje programu mogą dodawać nowe, ale nie zmieniają
  nazw istniejących bez zapowiedzi.
