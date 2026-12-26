# Plan zastąpienia starego VATowca — KPiR, ryczałt ewidencjonowany, środki trwałe

Data: 2026-12-14. Polecenie właściciela: opracować plan pracy, żeby nowym programem można było zastąpić stary
w podstawowej funkcjonalności — **KPiR, ryczałt ewidencjonowany, środki trwałe**; **rozrachunki, gospodarka
magazynowa, kadry i płace — na przyszłość**; pomyśleć o imporcie danych historycznych. Na razie tylko dokumentacja.

Powiązane: [analiza bazy starego programu](stary-vatowiec-baza-dbf.md),
[ADR-080 — import danych ze starego VATowca](adr/ADR-080-import-danych-ze-starego-vatowca.md) (przyjęty 2026-12-19),
SPECYFIKACJA §6.3 (PIT-001…008), §6.4 (RYC-001…006), §6.5 (VAT-007), §6.7 (AST-001…002), §13 (M2).

Zasada pracy bez zmian: każdy etap zaczyna się od ADR ze statusem PROPOZYCJA, omówionego z właścicielem pytanie po
pytaniu; reguły podatkowe ze źródłami, okresem obowiązywania i przykładami wzorcowymi (AGENTS §4); migracja dopiero
po akceptacji.

## 1. Co już jest, a czego brakuje

| Funkcja starego programu | Tabele starego | Nowy program dziś | Brakuje |
|---|---|---|---|
| Kartoteka kontrahentów | `DK`, `DKA`, `KNTBNK` | jest (ADR-018…062), z historią nazwy i adresu | import |
| Dokumenty (faktury, dowody) | `KD`, `RV`, `RVP`, `RVV`, `ND` | dokumenty FA(3) (ADR-049), KSeF, FakturaXL, import JPK | dowody wewnętrzne bez VAT jako typowy przypadek, import |
| Rejestry VAT, deklaracja, JPK_V7 | `RV`, `RVV`, `RVK`, `PVAT` | jest (ADR-069, 072–076) | import historii, przeniesienie nadwyżki |
| **Księga przychodów i rozchodów** | `KD`, `KP`, `KPK` | jest od 2026-12-14 (ADR-082: księga, spis z natury, wydruki) | import |
| **Rozliczenie PIT (zaliczki)** | `PD`, `PDR`, `STROK` | forma opodatkowania i składki ZUS (ADR-081); zaliczki na skali i liniowo (ADR-084) | etap 3 — wdrożony 2026-12-19 |
| **Ewidencja przychodów (ryczałt)** | `KD` (`RE`), `KP`, `KPK` (`RE`) | jest od 2026-12-19 (ADR-085: ewidencja, ryczałt, najem prywatny, wydruki) | import, plik PIT-28 |
| **Środki trwałe i WNiP** | `ST`, `STP`, `STZ`, `STG`, `ST_KL` | jest od 2026-12-19 (ADR-087: kartoteka, plan, odpisy w księdze, zdarzenia, wydruki) | import |
| Ewidencja wyposażenia | `WYPOSAZ` | jest od 2026-12-19 (ADR-087: ta sama kartoteka, inny status) | import, jeśli firma ją prowadziła |
| JPK_PKPIR / JPK_EWP / JPK_ST | — | jest od 2026-12-19 (ADR-088: plik roczny i na żądanie urzędu, także za lata przed 2026 r.) | próba na bramce TEST |
| Blokada okresów | `PD.BLKOKR`, `PVAT.BLKOKR` | jest od 2026-12-14 (ADR-081: zamknięte okresy VAT i PIT prowadzone przez użytkownika) | — |
| Ewidencja przebiegu pojazdów | `EP`, `EKP`, `EPP` | brak | poza planem (w badanych firmach nieużywana) |
| Rozrachunki, magazyn, kadry i płace, FK, cło | wiele | brak | **na przyszłość** (decyzja właściciela) |

## 2. Etapy

Kolejność wynika z zależności: bez profilu podatkowego i zamykania okresów nie ma księgi; bez księgi — zaliczek;
środki trwałe zasilają księgę odpisami. Import idzie równolegle, krokami dopasowanymi do gotowych modułów.

```
Etap 1  Profil podatkowy, reguły, okresy ─┬─► Etap 2  KPiR ─► Etap 3  Zaliczki PIT ─┐
                                          ├─► Etap 4  Ryczałt ───────────────────────┼─► Etap 6  JPK_PKPIR/EWP/ST
                                          └─► Etap 5  Środki trwałe (odpisy → KPiR) ─┘
Import (ADR-080):  krok 1–3 od razu ─────► krok 4 po etapach 2–4 ─► krok 5 po etapie 5 ─► Etap 7  Przejście firm
```

### Etap 1 — profil podatkowy firmy, reguły okresowe, zamknięte okresy

Fundament dla wszystkich kolejnych etapów (SPECYFIKACJA §8: `TaxProfile`, `TaxRuleVersion`).
**Zatwierdzony przez właściciela 2026-12-14 — [ADR-081](adr/ADR-081-profil-podatkowy-okresy-i-skladki.md).**

- **Profil podatkowy w czasie** (baza firmy): forma opodatkowania od daty (skala, liniowy, ryczałt; stary program
  zapisuje ją per miesiąc i zmienia w trakcie lat — firma B: KPiR → ryczałt w 2018), zaliczki miesięczne/kwartalne,
  właściciele i ich udziały (spółka cywilna), status VAT, metoda kasowa. Dziś w Ustawieniach firmy → Podatki są tylko
  urzędy skarbowe i forma JPK (ADR-067) — profil je rozszerza.
- **Wersjonowane reguły podatkowe** — dane publiczne, wspólne dla firm, więc w bazie systemowej (reguła ADR-048):
  progi i stawki skali, stawka liniowa, kwota zmniejszająca, stawki ryczałtu, zasady składki zdrowotnej, limity
  (np. samochody, jednorazowa amortyzacja), z okresem, źródłem prawnym i testami wzorcowymi. Tabeli `STROK` starego
  programu nie przenosimy — nie jest aktualna (dla 2026 r. pięć dawnych stawek ryczałtu). Reguły podatku dochodowego — wdrożone
  w [ADR-086](adr/ADR-086-konfigurowalne-reguly-podatku-dochodowego.md).
- **Zamknięte okresy** — tabela prowadzona przez użytkownika (miesiące/lata, osobno VAT i PIT, jak `PVAT.BLKOKR`
  i `PD.BLKOKR`); zapis do zamkniętego okresu odrzucany z jasnym komunikatem, otwarcie świadome i audytowane.
  Program sam okresu nie zamyka (decyzja właściciela 2026-12-11).
- **Ewidencja zapłaconych składek ZUS** (społecznych i zdrowotnych) z datą zapłaty i okresem — do odliczeń
  (PIT-005, RYC-003). Pełny moduł ZUS pozostaje poza zakresem (SPECYFIKACJA §2.3).

Kryteria: profil i reguły mają historię i audyt; zmiana reguły nie zmienia zapisanych obliczeń (§8 „zamrożone dane
wejściowe”); testy reguł na przykładach ze źródeł.

### Etap 2 — Podatkowa księga przychodów i rozchodów

**Zatwierdzony przez właściciela 2026-12-14 — [ADR-082](adr/ADR-082-podatkowa-ksiega-przychodow-i-rozchodow.md)**
(od 2026 r. wzór księgi ma 19 kolumn — Dz.U. 2025 poz. 1299).

- **Zapis księgi** — osobna tabela zapisów (projekcja dokumentu, SPECYFIKACJA §5.1, `IncomeEntry`), tak jak wiersz
  ewidencji VAT w ADR-069: dokument, miesiąc PIT (niezależny od miesiąca VAT — w starych danych różnią się w części
  dokumentów), kwoty w kolumnach, opis zdarzenia, Lp. Kilka zapisów jednego dokumentu (np. korekty, udział %).
- **Kategorie księgowe z mapą kolumn KPiR w czasie** — rozszerzenie `ref.AccountingCategories` (dziś: kod, nazwa,
  konto) o rodzaj (przychód, koszt, odliczenie, remanent, bez skutku) i kolumnę KPiR z okresem ważności, na wzór
  `ref.VatFaMappings` i starego `KPK.RM`. Wzór KPiR obowiązujący w danym roku i jego kolumny — ze źródeł
  (rozporządzenie w sprawie KPiR) w ADR etapu.
- **„Do księgi”** — propozycja z pozycji i stopki dokumentu (kategoria pozycji → kolumna; koszt netto albo brutto
  zależnie od prawa do odliczenia VAT — jak `RVK.NBZ`), zapis po zatwierdzeniu, wpis zbiorczy dla setek dokumentów
  (wzór ADR-069 krok 2–3). Bez automatycznego wpisu przy zapisie dokumentu.
- **Dowody wewnętrzne i zapisy ręczne** — ZUS, wynagrodzenia, odpisy amortyzacyjne, polecenia księgowania, różnice
  kursowe; w badanych firmach od 0 do ok. 70% wpisów księgi.
- **Korekty i remanenty** — korekta zapisu jako nowy zapis z powiązaniem; spis z natury na początek i koniec roku
  oraz przy zmianie formy opodatkowania (PIT-006).
- **Ekran „Księga przychodów i rozchodów”** według standardu ADR-079 (`WorkScreen`, `ConfigurableTable`, edycja
  komórek w granicach reguł), podsumowania miesiąca i narastające, podgląd/wydruk księgi w układzie wzoru,
  numeracja Lp. jednym mechanizmem (jak `VatJpkOrder`).

Kryteria: przykłady referencyjne księgi z danych właściciela (porównanie miesięcy z wydrukami starego programu);
dokument z dwiema kategoriami i korektą w innym miesiącu; zapis do zamkniętego okresu odrzucony.

### Etap 3 — rozliczenie podatku dochodowego (zaliczki)

**[ADR-084](adr/ADR-084-zaliczki-na-podatek-dochodowy.md) — przyjęty i wdrożony 2026-12-19** (stan w §11 ADR).

- Zaliczki miesięczne i kwartalne na skali i liniowo, narastająco od początku roku, z uwzględnieniem straty
  z lat ubiegłych, składek i odliczeń, udziału właściciela (PIT-003, PIT-004).
- Obliczenie jako zapis `TaxCalculation` z zamrożonymi danymi wejściowymi i wersją reguł; ponowne przeliczenie
  tworzy nową wersję, nie nadpisuje.
- Zapłaty zaliczek (kwota, data) wpisuje użytkownik — rozrachunków nie budujemy.
- Ekran „Rozliczenie PIT” — miesiące roku jak `PD` w starym programie: przychód, koszt, dochód, strata, składki,
  podstawa, podatek, zaliczka, zapłata.
- Roczne PIT-36/36L — wdrożone 2026-12-26 ([ADR-103](adr/ADR-103-zeznania-roczne.md)).

### Etap 4 — ryczałt od przychodów ewidencjonowanych

**[ADR-085](adr/ADR-085-ryczalt-od-przychodow-ewidencjonowanych.md) — przyjęty i wdrożony 2026-12-19** (stan w §9 ADR).
Zamiast pliku PIT-28 jest zestawienie roczne do przepisania (decyzja właściciela).

- **Ewidencja przychodów** — zapis z dokumentów sprzedaży według stawek ryczałtu (kategoria pozycji → stawka
  z okresem); jeden dokument może mieć kilka stawek (RYC-001, T-004); korekty w okresie właściwym według przepisów.
- Ryczałt miesięczny/kwartalny narastająco, odliczenia składek, składka zdrowotna zależna od przychodu (reguły
  z etapu 1), ekran „Ewidencja przychodów” i „Rozliczenie ryczałtu”.
- Zmiana formy w trakcie historii firmy (KPiR ↔ ryczałt) — profil z etapu 1 decyduje, która ewidencja przyjmuje
  zapisy danego okresu.
- PIT-28 — wdrożony 2026-12-26 ([ADR-103](adr/ADR-103-zeznania-roczne.md)).

### Etap 5 — środki trwałe i wartości niematerialne

**[ADR-087](adr/ADR-087-srodki-trwale-i-amortyzacja.md) — przyjęty i wdrożony 2026-12-19** (stan w §15 ADR).

- **Kartoteka** — numer inwentarzowy, nazwa, symbol KŚT (słownik publiczny w bazie systemowej, pełny — stary `ST_KL`
  ma tylko 67 pozycji), data nabycia i przyjęcia, dokument zakupu, wartość początkowa, miejsce, osoba.
- **Metody** — liniowa, degresywna, stawka indywidualna, jednorazowa; ograniczenia (np. samochody osobowe) z reguł
  etapu 1. Zakres metod do potwierdzenia w ADR etapu.
- **Zdarzenia** — ulepszenie (zmiana wartości jak `STZ`), zmiana stawki, częściowa/całkowita likwidacja, sprzedaż,
  przekazanie na cele prywatne; historia nie jest nadpisywana.
- **Plan i odpisy** — miesięczne/kwartalne/roczne; zapis odpisów w KPiR (kolumna kosztów z kategorii środka) w jednej
  transakcji, na podstawie zestawienia odpisów — nie dowodu wewnętrznego (ADR-087 §2); ryczałtowiec prowadzi ewidencję bez kosztów.
- **Ewidencja wyposażenia** — ta sama kartoteka, różni ją tylko status (decyzja właściciela 2026-12-19, ADR-087 §3.3).
- Tabela amortyzacyjna i ewidencja ŚT jako raport.

### Etap 6 — JPK_PKPIR, JPK_EWP, JPK_ST

**[ADR-088](adr/ADR-088-pliki-jpk-pkpir-ewp-st.md) — wdrożony 2026-12-19, została próba na bramce TEST.** Pierwszy termin: 30 kwietnia 2027 r. za 2026 r. dla firm z JPK_V7M.
Wszystkie trzy pliki także na żądanie urzędu i za lata wcześniejsze. JPK_ST za lata 2026–2028 nie składa się co roku (Dz.U. 2026 poz. 1695 i 1697),
ale urząd może go zażądać — robimy go teraz (decyzja właściciela 2026-12-19).

Generatory według oficjalnych XSD MF wbudowanych w program (wzór ADR-075: walidacja XSD, plik do tabeli deklaracji
ADR-072, bazy plików ADR-073, wysyłka bramką ADR-076). Obowiązek, terminy i wersje schematów dla PIT sprawdzono
w źródłach 2026-12-19 (ADR-088 §2).

### Etap 7 — przejście firm ze starego programu

Procedura dla każdej firmy (instrukcja użytkownika powstaje razem z krokiem 3 importu):

1. Rozpoznanie bazy (ADR-080 §4.1) — formy opodatkowania, lata, użyte funkcje; czy firma mieści się w zakresie
   nowego programu (np. firma z pełną rachunkowością — nie).
2. Mapowania słowników, kontrahenci, dokumenty i VAT, księga, ewidencja przychodów, środki trwałe.
3. Uzgodnienie wszystkich miesięcy z wartościami starego programu; wyjaśnienie różnic.
4. Dane otwarcia: zapłacone zaliczki roku, strata z lat ubiegłych, nadwyżka VAT do przeniesienia, remanent,
   stan środków trwałych.
5. **Praca równoległa przez co najmniej jeden okres rozliczeniowy** — porównanie księgi, zaliczki i JPK z obu
   programów.
6. Zamknięcie zaimportowanych okresów (decyzja użytkownika) i przejście.

**Termin przejścia:** zalecany początek roku podatkowego — rok w nowym programie zaczyna się od zera, a historia
służy do wglądu i korekt. Przejście w trakcie roku jest możliwe, ale wymaga zaimportowania wszystkich zapisów księgi
i zapłaconych zaliczek od stycznia (zaliczki liczone narastająco).

## 3. Import danych historycznych — skrót

Pełny opis: [ADR-080](adr/ADR-080-import-danych-ze-starego-vatowca.md). Najważniejsze:

- Klient wybiera katalog firmy starego programu i wysyła **tylko pliki z zakresu** (bez kadr i płac); API zapisuje
  oryginał w bazie plików firmy jako dowód i czyta DBF (CP852) własnym czytnikiem.
- Rekordy trafiają do **strefy przejściowej** (`legacy.*`), skąd przenoszone są moduł po module — kontrahenci,
  dokumenty i VAT od razu, KPiR/ryczałt/ŚT po wdrożeniu tych modułów.
- **Mapowania słowników** (rodzaje dokumentów, kategorie księgi z okresami, kategorie VAT, metody ŚT) proponuje
  program, zatwierdza operator.
- Import **przenosi zapisy jak w starym programie**, nie przelicza historii; wyniki obliczeń starego programu
  (`PD`, `PVAT`) są zapisem archiwalnym i punktem odniesienia raportu uzgodnienia.
- Idempotencja po kluczu źródłowym (`NR_DOK`), ponowny import dociąga zmiany, konflikty rozstrzyga operator,
  nic nie jest usuwane.

## 4. Kolejność prac i szacunek kolejnych ADR

| Kolejność | Praca | Dokument |
|---|---|---|
| 1 | Omówienie ADR-080, decyzje §9 | ADR-080 — przyjęty 2026-12-19 |
| 2 | Import krok 1–3 (rozpoznanie, kontrahenci, dokumenty, VAT) | ADR-080 §7 — wdrożone 2026-12-19 |
| 3 | Profil podatkowy, reguły okresowe, zamknięte okresy, składki | ADR-081 — wdrożone 2026-12-14 |
| 4 | KPiR | ADR-082 — wdrożone 2026-12-14 |
| 5 | Zaliczki PIT | ADR-084 — wdrożone 2026-12-19 |
| 6 | Ryczałt | ADR-085 — wdrożone 2026-12-19 |
| 6a | Konfigurowalne reguły podatku dochodowego, lata od 2018 r. | ADR-086 — wdrożone 2026-12-19 |
| 7 | Import krok 4 (księga, ewidencja przychodów, `PD`) | ADR-080 §7 — wdrożony 2026-12-19 |
| 8 | Środki trwałe + import krok 5 | ADR-087 i ADR-080 §10.6 — wdrożone 2026-12-19 |
| 9 | JPK_PKPIR/EWP/ST — przed importem historii (decyzja właściciela 2026-12-19) | ADR-088 — wdrożone 2026-12-19; próba na bramce TEST po stronie właściciela |
| 9a | Pliki JPK definiowane przez administratora, pola własne — po imporcie historii (decyzja właściciela 2026-12-19) | ADR-089 — wdrożone 2026-12-19, [instrukcja](definicje-plikow-jpk.md) |
| 10 | Przejście pierwszej firmy (KPiR) i pierwszej firmy na ryczałcie | instrukcja, raport z uzgodnienia |

Import kroków 1–3 może iść przed etapem 1, bo nie wymaga nowych modułów i od razu daje historię VAT do korekt JPK.
Etapy 2 i 4 mogą iść równolegle po etapie 1.

## 5. Ryzyka

- **Reguły podatkowe zmieniają się często** (składka zdrowotna, stawki ryczałtu, progi) — **w większości usunięte** 2026-12-19 (ADR-086):
  stawki, progi, odliczenia i terminy są w zestawach na wskazane miesiące, które administrator instalacji zmienia bez nowej wersji programu;
  miesiąc bez zestawu nie ma wyniku. Zostaje: ktoś musi w porę wpisać zmianę i ją sprawdzić (przykłady kontrolne, próbne przeliczenie),
  a nowy układ urzędowej ewidencji i całkiem nowy podatek nadal wymagają nowej wersji programu. Nowy wzór JPK od ADR-089 wczytuje administrator
  ([instrukcja](definicje-plikow-jpk.md)); poprawność podatkową wypełnienia ocenia ten, kto zatwierdza definicję.
- **Dane starego programu mają niespójności** (suma kategorii ≠ kwota dokumentu, wyniki `PD` nieuzgadniające się
  z kategoriami). Ograniczenie: raport uzgodnienia zamiast automatycznych poprawek.
- **Słowniki firmowe różnią się między firmami** — mapowanie wymaga decyzji operatora dla każdej firmy; trzeba to
  uwzględnić w czasie przejścia.
- **Duplikaty dokumentów** z KSeF/FakturaXL i ze starego programu w 2026 r. — dopasowanie tylko po NIP, numerze
  i dacie, bo stary program nie zapisał numerów KSeF.
- **Rozrost zakresu** — rozrachunki, magazyn, kadry i płace celowo poza planem; nie dodajemy ich „przy okazji”
  importu.
