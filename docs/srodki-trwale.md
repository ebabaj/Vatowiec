# Środki trwałe i wyposażenie — instrukcja

Ekran: **DOKUMENTY → Środki trwałe i wyposażenie**. W jednej kartotece są środki trwałe, wartości niematerialne (np. licencje) i wyposażenie.
Różni je tylko **status** na karcie. Do oglądania wystarcza prawo odczytu dokumentów, do zmian potrzebne jest prawo ich edycji.

## 1. Nowa karta

**Z faktury zakupu (najwygodniej).** Otwórz zapisany dokument, przejdź do pozycji i wybierz **Załóż środek trwały**. Program przeniesie nazwę,
datę, numer dokumentu i wartość. Po zamknięciu karty wrócisz do dokumentu.

**Ręcznie.** Na liście środków wybierz **Nowa karta**.

Na karcie uzupełnij:

1. **Status** — środek trwały, wartość niematerialna albo wyposażenie.
2. **Symbol KŚT** — zacznij pisać numer albo nazwę. Obok pojawią się stawki z ustawowego wykazu; kliknięcie wpisuje stawkę.
3. **Przyjęcie do używania** i **Wpis do ewidencji**. Daty przyjęcia program nie zgaduje z faktury. Odpisy liczą się od następnego miesiąca
   po wpisie do ewidencji.
4. **Metodę** — liniowa, stawka indywidualna, degresywna, jednorazowa albo bez odpisów.

Wybierz **Zapisz (Ctrl+S)**. Zakładka **Plan odpisów** pokaże wszystkie przyszłe odpisy. Braki i przeszkody program opisuje na dole karty.

Kilka wydatków na jeden środek (np. maszyna, transport, montaż) wpisz w zakładce **Składniki wartości**. Ich suma jest wartością początkową.

**Środek, który był już amortyzowany** w innym programie: w zakładce **Dotychczasowe odpisy** wpisz, ile odpisano — najprościej jedną sumę za każdy
rok. Plan obejmie tylko resztę.

## 2. Wyposażenie

Wybierz status **Wyposażenie**. Karta jest ta sama, ale bez metody i odpisów. Wyposażenie ma osobny wydruk i nie wchodzi do ewidencji środków
trwałych.

Faktura za wyposażenie trafia do kosztów zwykłą kategorią w księdze. Karta sama kosztu nie tworzy.

## 3. Odpisy miesiąca

1. Na liście środków wybierz **Odpisy miesiąca**. Program otwiera najwcześniejszy miesiąc, który nie jest zatwierdzony.
2. Sprawdź kwoty. Kolumna „Koszt” może być niższa od odpisu, np. przy drogim samochodzie osobowym albo częściowym używaniu prywatnym.
3. Nad tabelą sprawdź rodzaj dokumentu i kategorię księgową.
4. Wybierz **Zatwierdź odpisy**.

Powstaje jeden dokument z odpisami wszystkich środków i jeden wpis w księdze, z datą ostatniego dnia miesiąca. Program sam niczego nie księguje.

Gdy miesiąc jest zamknięty, brakuje formy opodatkowania albo reguł roku, program wyjaśnia pod tabelą, co trzeba uzupełnić.

**Ryczałt.** Odpisy zatwierdza się tak samo, ale bez dokumentu i bez kosztu. Dzięki temu po powrocie do księgi wiadomo, ile zostało do
zamortyzowania.

**Faktura zakupu już w kosztach.** Jeżeli faktura środka ma wpis w księdze, program wstrzyma odpisy, żeby nie policzyć kosztu dwa razy. Wycofaj wpis
faktury albo, jeśli dotyczy on innych pozycji, zaznacz to na karcie.

## 4. Ulepszenie, sprzedaż, likwidacja

Na karcie wybierz **Dodaj zdarzenie**, wskaż, co się stało, podaj datę i ewentualnie kwotę.

| Zdarzenie | Co robi program |
| --- | --- |
| Ulepszenie | podnosi wartość, gdy wydatki roku przekroczą próg (10 000 zł); wyższy odpis od następnego miesiąca |
| Odłączenie, przyłączenie, zmiana wartości | zmienia wartość początkową |
| Wstrzymanie odpisów | pomija wskazane miesiące, np. przy zawieszeniu działalności |
| Sprzedaż, likwidacja, kradzież, niedobór | ostatni odpis w miesiącu zdarzenia; reszta wartości staje się kosztem tego miesiąca |
| Cele prywatne, darowizna, aport | ostatni odpis w miesiącu zdarzenia; reszta wartości nie jest kosztem |

Reszta wartości trafia do księgi razem z odpisami tego miesiąca — po ich zatwierdzeniu. Przychód ze sprzedaży wpisuje się osobno, fakturą.

Jeśli reszta wartości przy likwidacji albo kradzieży nie może być kosztem, zaznacz **Niezamortyzowana część nie jest kosztem**.

## 5. Pomyłki

- **Zły odpis w ostatnim miesiącu:** Zestawienia odpisów → **Wycofaj…**. Program usunie odpisy, dokument i wpis w księdze. Wycofuje się od ostatniego
  miesiąca i tylko w otwartym okresie.
- **Błąd w starszych miesiącach:** popraw dane zdarzeniem albo nowymi zasadami odpisów, potem wybierz **Koryguj odpisy**. Program policzy różnicę.
  Ty podajesz miesiąc i przyczynę.
- **Złe zdarzenie:** **Cofnij zdarzenie…**. Cofnięte zdarzenie zostaje w historii.
- **Niepotrzebna karta:** **Usuń kartę…**, dopóki nie ma zatwierdzonych odpisów.

Zestawienia odpisów nie da się zmienić ani usunąć z listy dokumentów — tylko z tego ekranu.

## 6. Wydruki

Z listy: ewidencja środków trwałych, tabela odpisów roku i ewidencja wyposażenia. Rok ustawia pole **Rok wydruków** nad tabelą. Z karty: OT (przyjęcie),
LT (likwidacja albo inne zakończenie używania) i plan odpisów. Z zestawień: odpisy miesiąca.

Pliki zapisują się w `Dokumenty\[Firma]\Raporty\Środki trwałe`. Wygląd zmienia administrator instalacji: [wydruki](wydruki.md).

## 7. Limity i stawki

Progi, limity samochodów i wykaz stawek są w **Ustawieniach instalacji → Reguły podatkowe**, w zestawach „Środki trwałe”. Nowy rok dodaje się tam bez nowej
wersji programu: [reguły podatkowe](reguly-podatkowe.md).

Zestaw programu na lata 2019–2025 zawiera tylko limity i progi. Wykazu stawek z tych lat nie ma, więc stawkę starszego środka wpisz na karcie.

## 8. Na co uważać

- Roczny limit odpisów jednorazowych dotyczy przedsiębiorcy, nie jednej firmy w programie. Jeżeli część limitu wykorzystano gdzie indziej, wpisz na
  karcie niższą **Kwotę jednorazową**.
- Dwie zasady program przyjmuje, choć przepisy nie mówią o nich wprost: wyższy odpis po ulepszeniu od następnego miesiąca oraz brak kosztu przy
  darowiźnie, aporcie i przekazaniu na cele prywatne. W razie wątpliwości zapytaj doradcę podatkowego.
