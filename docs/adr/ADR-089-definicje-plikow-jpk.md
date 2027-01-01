# ADR-089 — Definicje plików JPK zmieniane przez administratora

Status: **PRZYJĘTY** 2026-12-19 przez właściciela („Akceptuję ADR-089, wdrożenie po imporcie historii”). Wdrożony 2026-12-19 po zakończeniu importu
(„Wdrażaj ADR-089, rób commity i pushe”); stan w §11. Instrukcja: [definicje plików JPK](../definicje-plikow-jpk.md).  
Wymagania: VAT-007, SPECYFIKACJA §7.2–7.4 (rozszerzenia deklaratywne).  
Powiązane: [ADR-075](ADR-075-generator-jpk-v7.md) i [ADR-088](ADR-088-pliki-jpk-pkpir-ewp-st.md) (dzisiejsze generatory),
[ADR-083](ADR-083-szablony-wydrukow.md) (szablony wydruków), [ADR-086](ADR-086-konfigurowalne-reguly-podatku-dochodowego.md) (zestawy reguł i formuły),
[ADR-076](ADR-076-wysylka-jpk-przez-bramke-mf.md) (wysyłka).

## 1. Potrzeba

Właściciel 2026-12-19: „chciałbym, żeby było elastyczne, żeby administrator mógł wczytać nowy schemat i go skonfigurować, np. dodać nowe pole i regułę
obliczania. Fantazji urzędników nie przewidzimy, ale z grubsza chciałbym, żeby admin mógł sam dodać i zdefiniować nowy JPK”.

Przed wdrożeniem schematy były wbudowane w program, a to, co trafia do każdego pola, zapisano w kodzie. Nowy wzór wymagał nowej wersji programu.

## 2. W skrócie

1. Plik JPK opisuje **definicja**: schemat MF, okres obowiązywania i tabela „pole pliku → skąd wartość”. Program buduje plik z definicji.
2. Administrator wczytuje pliki XSD ze strony MF. Program sam odczytuje z nich listę pól z polskimi opisami, typami i wymagalnością.
3. Przy nowej wersji znanego pliku program przenosi dotychczasowe ustawienia i pokazuje tylko **różnice**. Zwykle zostaje kilka nowych pól.
4. Wartość pola to dana programu, stała, formuła albo **pole własne**, które wypełnia użytkownik.
5. Definicji nie da się zatwierdzić, dopóki próbny plik na danych firmy nie przejdzie kontroli schematem.
6. Pliki, które już mamy, dostają gotowe definicje. Administrator zaczyna od kopii, nie od pustej kartki.

## 3. Co administrator zrobi sam, a co nie

| Zmiana | Bez nowej wersji programu |
| --- | --- |
| Nowa wersja JPK_PKPIR, JPK_EWP, JPK_ST albo JPK_V7 z dodanym, usuniętym lub przemianowanym polem | tak |
| Nowe pole, które da się policzyć z danych programu | tak — formuła |
| Nowe pole z daną, której program nie ma | tak — pole własne |
| Nowa stawka ryczałtu w pliku | tak — lista stawek wynika ze schematu |
| Całkiem nowy JPK z danych, które program prowadzi | tak |
| Nowy JPK z danych, których program nie prowadzi (np. magazyn, kasa) | nie — najpierw potrzebny jest moduł z tymi danymi |
| Nowy sposób podpisu albo wysyłki, inna bramka (np. e-Deklaracje) | nie |
| Całkiem nowy podatek | częściowo: plik — tak; obliczenie — tylko jeśli da się zapisać krokami z ADR-086 |

## 4. Ekran: Ustawienia instalacji → Pliki JPK

Tylko administrator instalacji. Zasady jak w regułach podatkowych: szkic, zatwierdzenie, historia, zatwierdzonej definicji się nie zmienia.

1. **Wczytaj schemat…** — plik XSD i schematy, do których się odwołuje. Gdy któregoś brakuje, program podaje jego nazwę i adres; sam niczego z sieci
   nie pobiera.
2. **Z czego zacząć** — z poprzedniej wersji tego pliku albo od zera.
3. **Dane ogólne** — nazwa, miesiące obowiązywania, tryby (roczny, miesięczny, na żądanie), korekty, czy bramka przyjmuje dane autoryzujące.
   Kod formularza, wersję i przestrzeń nazw program odczytuje ze schematu.
4. **Pola** — tabela edytowana w komórkach:

| Kolumna | Przykład |
| --- | --- |
| Pole | `K_15` |
| Opis z MF | Wydatki (koszty) — pole wolne w PLN |
| Wymagane | nie |
| Wartość | `wpis.wolna_kwota` |
| Gdy pusto | pomiń pole / wpisz stałą / wstrzymaj plik / przypomnij |
| Stan | bez zmian, nowe, zmienione, do uzupełnienia |

5. **Próbny plik** — firma i okres; program pokazuje uwagi, plik i różnice od pliku z poprzedniej definicji. Niczego nie zapisuje.
6. **Zatwierdź** — dopiero gdy nie ma pól do uzupełnienia, a próbny plik jest zgodny ze schematem.

Definicję można zapisać do pliku i wczytać w innej instalacji, więc wystarczy, że przygotuje ją jedna osoba.

## 5. Skąd wartości

**Powtarzane wiersze** mają wskazane źródło: wpisy księgi, wpisy ewidencji przychodów, środki trwałe, spisy z natury, sprzedaż i zakup z ewidencji VAT.
Można dodać warunek, np. tylko wpisy z kwotą.

**Dane pojedyncze:** firma, właściciel, urząd, okres, cel złożenia, wyniki obliczeń programu (np. dochód roku).

**Formuły** działają jak w regułach podatkowych (`TaxFormula`), rozszerzone o:

- teksty i daty: `TEKST`, `ZŁĄCZ`, `ROK`, `CZY.PUSTE`;
- sumy po wierszach: `SUMA(wpisy; kwota)`, `LICZBA(wpisy)`, z warunkiem;
- słowniczek zamiany, np. metoda amortyzacji „liniowa” → `L`.

Nie ma w nich SQL, C# ani dostępu do plików i sieci. Nazwy danych są stałe, tak jak zmienne wydruków: przybywają nowe, istniejące się nie zmieniają.

**Pola własne** obsługują dane, których program nie zna. Administrator podaje nazwę, rodzaj (kwota, tekst, data, wybór z listy) i miejsce:

- **plik** — jedna wartość wpisywana przy wytwarzaniu;
- **wpis księgi, wpis ewidencji przychodów, środek trwały, kontrahent** — pole pojawia się w formularzu i jako kolumna tabeli.

Pola własne to nie to samo co „Własne dane” z reguł podatkowych (`core.TaxOwnValues`, ADR-086). Tamte są kwotami właściciela na rok albo miesiąc, używanymi
przy liczeniu podatku. Nie da się ich przypisać do wpisu, środka trwałego ani kontrahenta.

Brak wymaganej wartości wstrzymuje plik i wskazuje wiersz. Program nie wstawia zera ani domyślnego tekstu, jeśli definicja tego nie mówi.

## 6. Co zostaje w programie

- Wybór wpisów do okresu, kolejność Lp., dochód roku, odpisy, deklaracja VAT i oznaczenia. Definicja korzysta z gotowych wyników; nie liczy ich na nowo.
- Zapis pliku, tabela deklaracji, baza plików, korekty z porównaniem, podpis, wysyłka, status i UPO — wspólne dla wszystkich definicji.
- Sprawdzenie schematem jest obowiązkowe i nie da się go wyłączyć.

Nowa rola pola, np. nowa pozycja deklaracji VAT wpływająca na kwotę do zapłaty, też da się policzyć formułą. Program nie ma jednak dla niej własnej
kontroli, więc poprawność ocenia ten, kto zatwierdza definicję.

## 7. Bezpieczeństwo danych podatkowych

- Schemat wczytany przez administratora to obcy plik: bez DTD, bez pobierania z sieci, z limitem rozmiaru. Program zapisuje jego SHA-256 i źródło.
- „Zgodny ze schematem” nie znaczy „poprawny podatkowo”. Ekran mówi to wprost przy zatwierdzaniu.
- Wytworzony plik pamięta definicję, według której powstał. Późniejsza zmiana go nie rusza.
- Definicja własna ma pierwszeństwo przed definicją programu dla swoich miesięcy. Gdy aktualizacja przyniesie oficjalną obsługę tego wzoru, program pokaże obie
  i nie zamieni ich sam.

## 8. Budowa

- `JpkDefinition` (SharedContracts) — format definicji, walidator i katalog nazw danych; `JpkSchemaReader` — lista pól ze schematu i porównanie wersji;
  `JpkDefinitionWriter` (Core.Application) — budowa pliku, jedyne miejsce.
- System: `tax.JpkDefinitions`, `tax.JpkSchemas` i niezmienna historia. Firma: `core.OwnFields` i `core.OwnFieldValues`, w deklaracji kopia definicji.
- Bieżące wzory (JPK_V7M(3), JPK_V7K(3), JPK_PKPIR(3), JPK_EWP(4), JPK_ST(1)) przepisujemy na definicje. Dzisiejsze generatory zostają do czasu, aż testy
  potwierdzą **identyczne pliki** z obu dróg; potem je usuwamy. Wzory sprzed 2026 r. zostają w kodzie, bo się już nie zmienią.

**Kroki:**

1. Odczyt schematu, format definicji, budowa pliku; JPK_ST(1) i JPK_EWP(4) z definicji, porównanie z generatorami.
2. JPK_PKPIR(3) i JPK_V7(3) z definicji.
3. Ekran, wczytanie schematu, różnice, próbny plik, zatwierdzanie, zapis do pliku i odczyt.
4. Pola własne w formularzach i tabelach.
5. Instrukcja i próba: fikcyjny wzór „JPK_PKPIR(4)” z nowym polem i fikcyjny całkiem nowy plik, oba dodane wyłącznie z ekranu.

Krok 5 jest kryterium odbioru: **żadnej zmiany w kodzie**.

## 9. Czego ten projekt nie obejmuje

- Zeznań i deklaracji wysyłanych inną drogą niż bramka JPK (PIT-28, PIT-36, VAT-UE). Ten sam format definicji może je później opisać, ale potrzebna jest
  osobna wysyłka.
- Układu urzędowej księgi na ekranie. Wydruk księgi już dziś zmienia się szablonem, lecz nowa kolumna o skutkach podatkowych wymaga zmiany programu;
  samą informację można dodać polem własnym.
- Pobierania nowych schematów ze strony MF.

## 10. Decyzje właściciela (2026-12-19)

1. Projekt przyjęty.
2. Wdrożenie **po imporcie historii ze starego programu**. Wzory na rozliczenie 2026 r. są już w programie, a import jest potrzebny do przejścia pierwszych firm.

## 11. Stan wdrożenia

**Kroki 1 i 2 (2026-12-19) — pliki od 2026 r. powstają z definicji.**

- JPK_PKPIR(3), JPK_EWP(4), JPK_ST(1), JPK_V7M(3) i JPK_V7K(3) buduje wyłącznie `JpkDefinitionWriter`. Definicje programu są w `JpkDefinitionDefaults`, w tym samym
  formacie co definicje administratora. Dawne generatory tych wzorów usunięto.
- Dowodem zgodności jest 14 plików wzorcowych (`tests/Vatowiec.Tests/Golden`), zapisanych dawnymi generatorami. Definicje dają pliki **identyczne co do bajta**.
  Porównanie zostaje w testach na stałe.
- Wzory sprzed 2026 r. zostały w kodzie (`JpkKpirWriter`, `JpkRevenueWriter`, wybór: `JpkLedgerForms`).
- Formuły pól to `JpkFormula`: zapis jak w regułach podatkowych, wspólny czytnik `FormulaLexer`. Nazwy danych są w `JpkDataCatalog`. Brak danej daje wynik pusty, nigdy zero.
- Ekran „Pliki JPK” bierze listę plików z serwera, więc plik dodany przez administratora pojawia się sam. Ekran pokazuje, według której definicji powstaje plik, i ma
  tryb miesięczny oraz pola własne pliku.

**Krok 3 (2026-12-19) — ekran Ustawienia instalacji → Pliki JPK.**

- Dwie listy: „Pliki” i „Pola własne”. Otwarta definicja ma części: Dane ogólne, Pola, Sprawdzenia, Słowniczki, Zmiany wzoru, Próbny plik, Schemat.
- Po wczytaniu nowego wzoru tabela „Pola” pokazuje tylko pola nowe, zmienione i do uzupełnienia. Brakujący schemat typów program podaje z nazwą i adresem.
- Próbny plik można zapisać w `Raporty\JPK` firmy z przedrostkiem `PROBA`. Do tabeli deklaracji nie trafia.
- Kryterium przyjęcia sprawdza `JpkDefinitionApiSqlTests`: wymyślona księga w wersji 4 z nowym polem i całkiem nowy plik ze środków trwałych powstają tylko z tego,
  co administrator wpisuje na ekranie.

**Krok 4 (2026-12-19) — pola własne w formularzach i tabelach.**

- Pole własne jest polem formularza i kolumną tabeli: we wpisie księgi i ewidencji przychodów, na karcie środka trwałego i na karcie kontrahenta.
- Kolumnę można edytować w komórce, sortować, filtrować i ukryć jak każdą inną. Definicje tabel są w kodzie, a kolumny własne dokłada do nich `OwnColumns`
  — tak samo na serwerze i w programie. W tabeli kontrahentów liczy to serwer.
- Zapis pola własnego jest osobny i dotyczy tylko zmienionych pól. Wpis, środek ani kontrahent nie dostają przez to nowej wersji. Gdy ktoś zmienił w tym czasie
  to samo pole, zapis się wstrzymuje, a program pokazuje wartość z serwera.

**Krok 5 (2026-12-19) — instrukcja i próba.** Instrukcja dla administratora: [docs/definicje-plikow-jpk.md](../definicje-plikow-jpk.md). Próbę z fikcyjnym
JPK_PKPIR(4) i całkiem nowym plikiem powtarza przy każdym przebiegu `JpkDefinitionApiSqlTests`, bez zmian w kodzie programu.

**Rozstrzygnięcia przy wdrożeniu:**

1. **Lista pól własnych jest wspólna dla instalacji** (`tax.OwnFields` w bazie systemowej), a wartości są w bazie firmy (`core.OwnFieldValues`). §8 mówił o liście
   w bazie firmy, ale definicja pliku jest wspólna dla wszystkich firm, więc pola, do których się odwołuje, też muszą być.
2. Miejsca, nazwy w formułach i rodzaju pola własnego się nie zmienia. Niepotrzebne pole ukrywa się, a nie usuwa — zapisane wartości zostają.
3. Próbny plik może dotyczyć dowolnego okresu, także przed pierwszym miesiącem obowiązywania: wzór na przyszły rok sprawdza się na danych z bieżącego.
   JPK_V7 sprawdza się na firmie, która składa tę formę.
4. Zatwierdzenie wymaga udanej próby **tej samej treści**. Każda zmiana definicji po próbie unieważnia próbę.
5. Gdy jest kilka własnych definicji jednego pliku, obowiązuje ta z późniejszym miesiącem początkowym. Dwie nie mogą zaczynać się w tym samym miesiącu.
6. Nowy wzór tego samego pliku przejmuje wszystkie ustawienia. Wzór innego pliku — tylko pola o tych samych nazwach (nagłówek, dane firmy). Miesiąca, od którego
   nowy wzór obowiązuje, program nie podpowiada.
7. Uwagi do odpisów amortyzacyjnych wstrzymują tylko plik, który podaje kwoty odpisów. W innym pliku ze środkami trwałymi zostają przypomnieniem.
8. Kopia definicji jest zapisana przy każdej wytworzonej deklaracji (`tax.DeclarationDefinitions`).
9. Nowy wpis ewidencji i nowy kontrahent dostają pola własne po pierwszym zapisie, bo wartości są przypisane do numeru rekordu. Nowa karta środka ma je od razu.
10. Pole dodane przez administratora jest widoczne w tabeli także wtedy, gdy użytkownik ma już zapisany układ kolumn. Po ukryciu nie wraca.

## 12. Pola własne we wszystkich kartotekach i dokumentach — wdrożone 2026-12-30

Polecenie właściciela 2026-12-30: „Rozbuduj istniejący mechanizm pól własnych z ADR-089, aby administrator mógł definiować dowolną liczbę dodatkowych pól we wszystkich
kartotekach i dokumentach VATowca […] Nie twórz równoległego mechanizmu pól własnych”. Instrukcja: [pola własne](../pola-wlasne.md).

**To ten sam mechanizm**, rozszerzony o nowe miejsca: definicje w `tax.OwnFields` (System), wartości w `core.OwnFieldValues` (firma), zapis wyłącznie przez `OwnFieldService`,
kolumny przez `OwnColumns`.

| Miejsce (`OwnFieldPlaces`) | Tabela i formularz |
| --- | --- |
| `Document`, `DocumentLine` | lista dokumentów, pozycje pod listą, formularz |
| `Contractor`, `Address`, `Contact`, `BankAccount` | tabela kontrahentów i karta (prawa kartoteki kontrahentów) |
| `Product`, `ProductGroup` | kartoteka towarów i usług |
| `Asset` | środki trwałe i wyposażenie |
| `Kpir`, `Revenue`, `VatEntry`, `Inventory` | księga, ewidencja przychodów, rejestry VAT, spisy z natury |
| `File` | plik JPK (jak dotąd) |

1. **Osobna sekcja ustawień.** Ustawienia instalacji → „Pola własne”, trasa `/api/v1/installation/own-fields`. Ekran „Pliki JPK” ma już tylko definicje plików. Nazwę
   używaną w formułach program pokazuje tylko przy miejscach, z których korzysta plik JPK (`OwnFieldPlaces.IsInJpk`); nowe miejsca do plików JPK nie wchodzą, więc
   kontrakt `JpkDataCatalog` się nie zmienia.
2. **Rodzaje pól** zostają cztery: tekst, kwota, data, wybór z listy. Liczba pól nie jest ograniczona.
3. **Tabele liczone na serwerze** (kontrahenci, dokumenty, towary i grupy, rejestry VAT) sortują, filtrują i szukają w polach własnych w SQL, a wartości filtrów są
   parametrami. Wartości pól czyta się tylko dla pokazywanej porcji. Pozostałe tabele liczą to w programie, jak wcześniej. Arkusz XLSX bierze kolumny z tabeli.
4. **Zapis jest osobny** i nie zmienia treści ani wersji rekordu, wyliczeń VAT, księgi ani plików. Konflikt dotyczy tylko tego samego pola. Pole własne można więc uzupełnić
   także w dokumencie z KSeF. „Cofnij” na liście dokumentów nie obejmuje pól własnych; poprzednia wartość jest w historii zmian.
5. **Pozycje dokumentu.** Zapis dokumentu zakłada pozycje od nowa, więc wartości przenosi wyłącznie `OwnLineValues`. Formularz i tabela wskazują pozycję źródłową (`LineSources`);
   ponowny import dopasowuje tylko jednoznacznie — po UUID pozycji, a bez niego po tym samym numerze i tej samej nazwie. Wartość bez pary nigdy nie trafia do innej pozycji:
   przy imporcie jest wypisana w „Wymaga uwagi”, a zawsze zostaje w historii. Cofnięcie usunięcia pozycji nie przywraca jej pól własnych.
6. Nowy dokument i nowy wpis kartoteki zapisują pola własne zaraz po rekordzie. Gdy to się nie uda, rekord jest zapisany, a wpisane wartości zostają w formularzu.
   Kopia dokumentu nie przejmuje pól własnych.
7. Wiersz ewidencji VAT z polem własnym import JPK_V7 traktuje jak wiersz poprawiony w VATowcu (ADR-069 §14.5), a „Wycofaj import” zostawia rekord z wartością wpisaną przez użytkownika.
8. **Istniejące definicje i wartości zostają bez zmian.** Migracje `OwnFieldPlacesAdr089` (System) i `OwnFieldsEverywhereAdr089` (firma) tylko dodają kolumny, klucze obce z indeksami
   i rozszerzają ograniczenia. Każda wartość należy do dokładnie jednego rekordu i usuwa się razem z nim. Przy wydaniu trzeba zwiększyć `VatowiecSchema`.
9. Po zmianie definicji kolumny odświeża okno, w którym ją zrobiono. Pozostałe okna i stanowiska — przy ponownym otwarciu firmy albo ekranu.
10. **Cel i miejsce ze starego VATowca** import przenosi do pól wskazanych przez użytkownika: ADR-080 §10.15.

**Poza zakresem:** skrzynka faktur z KSeF, deklaracje, zaliczki i składki, bo ich wiersze są kopią cudzego pliku albo wynikiem obliczeń; słowniki konfiguracyjne (rodzaje dokumentów,
stawki, kategorie, rejestry), waluty i użytkownicy, bo to ustawienia, a nie kartoteki; pozycje spisu z natury i wiersze podsumowania VAT, bo nie mają stałego numeru między zapisami.

## 13. Definicje JPK_V7M (2) i JPK_V7K (2) (2026-12-31)

Program ma też definicje wzoru JPK_V7(2) za okresy 01.2022–01.2026 — pierwsze definicje programu z ostatnim miesiącem obowiązywania. Definicje (3) się nie zmieniły. Do katalogu danych doszła
jedna nazwa: `deklaracja.p_57` (zwrot w terminie 60 dni). Zasady i sprawdzenie: ADR-075 §13.

## 14. Skrót z tabeli do pól własnych (2027-01-01)

Uwaga użytkowniczki 0.2.7: pola własne działają, ale trudno znaleźć miejsce, w którym się je definiuje. Mechanizm z §12 zostaje bez zmian, dochodzi tylko droga do niego.

1. W menu nagłówka tabeli (prawy przycisk), zaraz pod „Kolumny”, jest „Zarządzaj polami własnymi…”. Mają je wszystkie tabele z polami własnymi, czyli te, dla których
   `OwnColumns.PlaceOf` podaje miejsce. Nowy ekran niczego nie dodaje.
2. Pozycję widzi tylko administrator instalacji, tak jak dotąd sam ekran. Uprawnienia sprawdza nadal serwer.
3. Ekran „Pola własne” pokazuje wtedy pola jednego miejsca, np. „towar lub usługa”, a „Dodaj pole…” ma to miejsce już wybrane. Przycisk „Miejsce: … ✕” pokazuje pola wszystkich miejsc.
4. „Zamknij” wraca do tabeli, z której otwarto ekran: do tej samej listy dokumentów, tego samego towaru albo kontrahenta. O niezapisane zmiany program pyta przed wyjściem. Ekran otwarty
   z Ustawień instalacji wraca do listy działów, jak wcześniej.
