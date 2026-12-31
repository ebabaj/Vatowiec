# ADR-069: ewidencja VAT sprzedaży i zakupu z dokumentów oraz rejestry VAT

Data: 2026-12-08. **Status: PRZYJĘTY, wdrażany krokami** — polecenie właściciela „wdrażamy ADR-069” (2026-12-11).
Kroki wdrożenia — §14. Wcześniej PROPOZYCJA; poprawiony 2026-12-08 po przeglądzie Codexa ([ADR-069-raport-analizy.md](ADR-069-raport-analizy.md)); co zmieniono
i dlaczego — §13. Poprawiony ponownie 2026-12-08 po raporcie uzupełniającym
([ADR-069-raport-analizy-uzupelnienie-1.md](ADR-069-raport-analizy-uzupelnienie-1.md)) — §13.2.

Powiązane: ADR-049 (tabele dokumentów, stopka VAT, pozycje z `LineSaleDate`), ADR-051 (tabele `doc.VatRegister*`
i import rejestru z JPK), ADR-057 (wspólne tabele, podział na miesiące), ADR-067 §5 (krok 2: ewidencja VAT
z dokumentów), SPECYFIKACJA §5.1 (dokument jako źródło, rejestr VAT jako osobny zapis), wymagania VAT-001, VAT-002,
VAT-005.

## 1. Skąd ten ADR

Ustalenia z rozmowy z właścicielem 2026-12-08 (skrót):

> Ewidencja VAT sprzedaży i zakupu — oddzielna tabela i pozycja w menu. Wystarczy sam miesiąc. Miesiąc VAT nie musi
> wynikać z dokumentu: otrzymany dokument zakupu mogę umieścić w ewidencji, ale nie muszę; mogę też w następnym
> miesiącu lub kwartale.
>
> Ze sprzedażą jest gorzej: jedna faktura może mieć wiele dat sprzedaży. Faktura zbiorcza z 10 grudnia za 3 usługi
> z listopada i 13 z grudnia — musimy ją w odpowiednich częściach umieścić w dwóch miesiącach. Data wystawienia nie
> ma nic do tego. Program grupuje pozycje według miesiąca. Dokument bez pozycji — do jednego miesiąca, z daty
> sprzedaży z nagłówka. Przy ewidencji prowadzonej w sposób uproszczony można ręcznie podzielić kwotę na kilka
> miesięcy.
>
> Potrzebujemy pola słownikowego „Rejestr VAT” — księgowi prowadzą ewidencję w różnych rejestrach. Rodzaj dokumentu
> ma domyślny rejestr. W konfiguracji rejestru chcę od razu ustalić zachowanie programu: paliwo i samochody (50%),
> rejestr bez prawa do odliczenia. Kategorie księgowe powiążę później z rejestrami VAT.
>
> Rozszerzmy ADR o współczynnik sprzedaży zwolnionej do opodatkowanej (art. 90). Dodajmy od razu pole do
> wprowadzenia tego współczynnika, w dodatkowej tabeli. Na razie współczynnik na dany rok wprowadzamy tylko ręcznie.
> Jak go wyliczyć z danych historycznych — do sprawdzenia.

Ustalenia zapisano na bieżąco w AGENTS.md (2026-12-08). Ten ADR zbiera je w jedną propozycję.

## 2. Wzór ewidencji

- Od października 2020 r. nie ma dowolnego wzoru papierowego rejestru. Obowiązek ewidencji wynika z art. 109 ust. 3
  ustawy o VAT (tekst jednolity Dz.U. 2026 poz. 1263), a zakres danych z rozporządzenia w sprawie szczegółowego
  zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie VAT (Dz.U. 2019 poz. 1988 — bez tekstu
  jednolitego; dla okresów od lutego 2026 czytany z Dz.U. 2024 poz. 13 w brzmieniu Dz.U. 2025 poz. 1800; §11 pkt 1).
- Praktycznym wzorem jest **część ewidencyjna JPK_V7M(3) / JPK_V7K(3)**: `SprzedazWiersz` i `ZakupWiersz`. Ich
  zawartość opisuje ADR-051 §2 (sprawdzone na oficjalnym XSD). Ewidencja w Vatowcu to te wiersze pokazane w tabeli.
- Przy wdrożeniu do repozytorium trafią oficjalne XSD JPK_V7M(3)/V7K(3) i broszura MF, jak XSD FA(3) w ADR-065
  (bajtowo jak u MF, bez pobierania z sieci w czasie działania).
- Ewidencja jest **jedna dla sprzedaży i jedna dla zakupu**. Rejestry VAT (§4) to podział organizacyjny; w JPK
  wszystkie rejestry łączą się w jedną listę `SprzedazWiersz` i jedną `ZakupWiersz`.

## 3. Wiersz ewidencji

### 3.1. Zasada

**Wiersz ewidencji = dokument + rejestr VAT + miesiąc (okres VAT) + data sprzedaży części + rodzaj zdarzenia, z
własnymi kwotami pól K i oznaczeniami.** Zwykle wiersz to cały dokument w jednym miesiącu. Daty wiersza
są **zawsze zapisane** przy wpisie — data sprzedaży części (§9 pkt 3), data wystawienia i data wpływu (§9 pkt 13;
poprawka po przeglądzie N-11) — więc późniejsza zmiana dat w dokumencie nie zmienia ewidencji ani jej kolejności; ekran pokazuje
wtedy „ewidencja różni się od dokumentu” z przyciskiem „Pobierz z dokumentu” (jak przy oznaczeniach, §7.10). Rodzaj zdarzenia: zwykłe ujęcie, faktura korygująca (§7.12), ulga na złe długi (§7.11).

- Wiersz zapisujemy w istniejących tabelach ADR-051: `doc.VatRegisterEntries` (wiersz),
  `doc.VatRegisterAmounts` (kwoty jako kody pól `K_10`…`K_47`, `SprzedazVAT_Marza`, `ZakupVAT_Marza`),
  `doc.VatRegisterMarkers` (oznaczenia `GTU_*`, `TP`…). Import JPK i ewidencja z dokumentów piszą do tych samych
  tabel.
- Wiersz zapamiętuje także **jak został policzony** (rejestr, procent odliczenia, rok i wartość proporcji, kurs,
  rodzaj zdarzenia, przyczyna wyłączenia z JPK — §9 pkt 13), żeby zmiana rejestru, słownika albo dokumentu nie
  zmieniła znaczenia zapisanego wiersza.
- **Tylko miesiąc**, bez osobnej daty VAT (decyzja właściciela). Kolumna `Period` w postaci `RRRRMM` już jest.
  Miesiąc nie musi wynikać z dat dokumentu.
- **Kwoty są własne**, nie odwołanie do wiersza stopki VAT. Stopka VAT (`doc.DocumentVatSummaries`) to faktura tak,
  jak ją wystawiono — jedna, zgodna z FA(3), także z błędami wystawcy. Ewidencja to rozliczenie podatku i może mieć
  inne liczby: kwoty w złotych, odliczenie 50%, podział na miesiące, środki trwałe.
- Kilka wierszy stopki tworzy **jeden** wiersz ewidencji: każda stawka trafia do swoich pól (23% → `K_19`/`K_20`,
  8% → `K_17`/`K_18` itd.).

Przykład — faktura zbiorcza z 10.12, usługi po 100,00 zł netto, 23%:

| | Netto 23% | VAT 23% |
|---|---|---|
| Stopka dokumentu (jedna) | 1 600,00 | 368,00 |
| Wiersze ewidencji 2026-11 — po jednym na każdą datę z listopada (np. 05.11, 18.11, 27.11) | `K_19` = 100,00 w każdym | `K_20` = 23,00 w każdym |
| Wiersze ewidencji 2026-12 — po jednym na każdą datę z grudnia | razem `K_19` = 1 300,00 | razem `K_20` = 299,00 |

Gdy kilka pozycji ma tę samą datę, tworzą jeden wiersz.

### 3.2. Kiedy jeden dokument ma kilka wierszy

1. **Kilka dat sprzedaży** — sprzedaż z pozycjami o różnych datach: **osobny wiersz dla każdej daty**, także kilka
   wierszy w jednym miesiącu, np. faktura miesięczna z 30 datami = 30 wierszy (decyzja właściciela 2026-12-08, §7.2).
   Albo ręczny podział (§7.4).
2. **Oba rejestry** — import usług, WNT, odwrotne obciążenie: wiersz w rejestrze sprzedaży (VAT należny) i wiersz
   w rejestrze zakupu (VAT naliczony). Tak jest już w imporcie ADR-051. To **dwa niezależne wiersze z własnymi
   miesiącami i kwotami** (§7.3a): przesunięcie odliczenia nie przesuwa VAT należnego, a rejestr zakupu 0% nie
   zwalnia z VAT należnego.
3. **Korekty w późniejszych okresach** — faktura korygująca (§7.12), ulga na złe długi (§7.11) — osobny wiersz
   w swoim miesiącu. Korekty odliczenia z art. 90a–91 nie należą do tego ADR (§10).

Liczba miesięcy nie jest ograniczona przez program.

## 4. Rejestry VAT — słownik `ref.VatRegisters`

Otwarty słownik w bazie firmy, edytowalny przez użytkownika (jak pozostałe słowniki dokumentów, ADR-049), bez
usuwania (wyłącza się `IsActive`). Liczba rejestrów dowolna.

| Kolumna | Typ | Wymagana | Znaczenie |
|---|---|---|---|
| `Id` | `int IDENTITY` | tak | klucz |
| `Code` | `nvarchar(32)` | tak | kod, unikalny |
| `Name` | `nvarchar(256)` | nie | nazwa, np. „Paliwo i samochody” |
| `Kind` | `varchar(16)` | tak | `Sale` albo `Purchase` — do której listy JPK trafia wiersz |
| `DeductionPercent` | `decimal(5,2)` | nie | tylko zakup: procent odliczenia VAT; pusty = 100 |
| `FixedAssets` | `bit` | tak (domyślnie 0) | tylko zakup: kwoty do `K_40`/`K_41` zamiast `K_42`/`K_43` |
| `ApplyProportion` | `bit` | tak (domyślnie 0) | tylko zakup: odliczenie według współczynnika z art. 90 (§6) |
| `ReduceNetAmount` | `bit` | tak (domyślnie 1) | tylko zakup, przy odliczeniu częściowym: netto pomniejszone tak jak VAT (1) albo pełne netto z faktury (0) |
| `MarginPurchases` | `bit` | tak (domyślnie 0) | tylko zakup: zakupy do procedury marży — brutto w `ZakupVAT_Marza`, bez `K_40`–`K_43` (§7.7) |
| `IsActive` | `bit` | tak (domyślnie 1) | widoczność w wyborze |
| kolumny techniczne | | | `CreatedAtUtc`, `UpdatedAtUtc`, `RowVersion` |

Zasady:

- **Dane startowe** (decyzja właściciela 2026-12-08) — cztery rejestry:

  | `Code` | `Name` | `Kind` | `DeductionPercent` |
  |---|---|---|---|
  | `SPRZEDAZ` | Sprzedaż | `Sale` | — |
  | `ZAKUP` | Zakup | `Purchase` | 100 |
  | `SAMOCHOD` | Samochód | `Purchase` | 50 |
  | `BEZ_ODLICZENIA` | Bez prawa do odliczenia | `Purchase` | 0 |

  Wszystkie edytowalne jak każda pozycja słownika. Przykłady, które użytkownik może dopisać: sprzedaż detaliczna
  (RO), WDT i eksport, import usług — należny, import usług — naliczony, środki trwałe, zakupy mieszane (art. 90).
- **Zachowanie programu ustawia rejestr.** Wybór rejestru „Samochód” z `DeductionPercent` = 50 sam liczy VAT do
  odliczenia (`K_43`) jako połowę VAT dokumentu (art. 86a ust. 1).
- **Netto przy odliczeniu częściowym — ustawiane w rejestrze** (decyzja właściciela 2026-12-08: „jedna księgowa tak,
  druga tak — najlepiej, żeby dało się konfigurować; jeśli nie, 50% netto”). `ReduceNetAmount` = 1 (domyślnie):
  netto pomniejszone tym samym mnożnikiem co VAT — paliwo 400,00 / 92,00 → `K_42` = 200,00, `K_43` = 46,00 (tak liczy
  FakturaXL; zgodne z zasadą, że ewidencja obejmuje dane „tylko w takim zakresie, w jakim przysługuje prawo do
  odliczenia”, §11 pkt 4). `ReduceNetAmount` = 0: pełne netto z faktury — `K_42` = 400,00, `K_43` = 46,00. Dotyczy
  każdego odliczenia częściowego: procentu rejestru i współczynnika z art. 90. Źródła nie są równorzędne: dla
  **odliczenia 50% z art. 86a** MF w „Głosie podatnika” nr 114970 (2020) wskazał „należy wprowadzić połowę kwoty netto,
  VAT i brutto” — to wspiera wartość domyślną; dla **proporcji z art. 90** wprost nie znaleziono. Ustawienie zostaje
  (decyzja właściciela), ale wariant 0 nie ma takiego oparcia jak domyślny — przypadki wzorcowe obu wariantów
  i ocena eksperta przed wdrożeniem (§11 pkt 4).
- **Rejestr 0%** (decyzja właściciela, wariant A): wiersz jest zapisany i widoczny w ewidencji, dokument nie jest
  „poza ewidencją”, ale wiersz **nie trafia do JPK** — potwierdzone: zakupów bez prawa do odliczenia nie wykazuje
  się w `ZakupWiersz` (§11 pkt 5). Dotyczy tylko wiersza zakupu: przy WNT, imporcie usług i odwrotnym obciążeniu
  wiersz VAT należnego powstaje niezależnie od rejestru zakupu (§7.3a).
- **Wiersz zapisuje wyliczone kwoty i sposób ich wyliczenia** (§9 pkt 13): użyty procent, rok i wartość proporcji,
  netto pełne albo pomniejszone, wyłączenie z JPK z przyczyną. Zmiana procentu lub znacznika w rejestrze nie
  przelicza zapisanych wierszy (jak kopia kursu w dokumencie) i nie zmienia ich znaczenia — po zmianie rejestru 50%
  na 0% dawny wiersz nadal trafia do JPK. Kwoty wiersza użytkownik może poprawić ręcznie. **Zmiana rejestru wiersza**
  (np. w komórce) pyta: „zachować kwoty” albo „przeliczyć według nowego rejestru” — przeliczenie to jawna operacja
  z audytem.
- **Rodzaju (`Kind`) nie można zmienić**, gdy rejestr ma wiersze — inaczej zapisane wiersze przeszłyby do drugiej
  listy JPK.
- Słownik wchodzi do ogólnego API słowników (`DocumentDictionaries.All`) i ekranu słowników dokumentów.

**KUP/NKUP to inna oś.** Rejestr decyduje o VAT, kategoria księgowa o podatku dochodowym. Przykłady (podatku
dochodowego nie sprawdzano): nocleg i gastronomia — zwykle koszt, bez odliczenia VAT (art. 88 ust. 1 pkt 4); część
wydatków NKUP może mieć odliczony VAT. Powiązanie kategorii księgowej z rejestrem VAT (kategoria podpowiada
rejestr) — później, przy kategoriach. Współczynnik z art. 90 (sprzedaż mieszana) jest wartością firmy na rok (§6);
rejestr ustala tylko, czy jego zakupy się nim rozlicza (`ApplyProportion`).

## 5. Domyślny rejestr dla rodzaju dokumentu

Rodzaj dokumentu (`ref.DocumentKinds`) dostaje dwie opcjonalne kolumny, jak przypisanie serii numeracji (ADR-049
pkt 3.2a):

- `DefaultSaleVatRegisterId` — rejestr sprzedaży podpowiadany przy „Do ewidencji”;
- `DefaultPurchaseVatRegisterId` — rejestr zakupu.

Dwie kolumny, bo dokument odwrotnego obciążenia trafia do obu rejestrów. Przykłady: „Raport fiskalny” → sprzedaż:
„Sprzedaż detaliczna”; „Faktura zakupu” → zakup: „Zakup”; „Import usług” → sprzedaż: „Import usług — należny”
i zakup: „Import usług — naliczony”. Podpowiedź można zmienić przy wpisie. Rejestr wskazany w kolumnie musi mieć
zgodny rodzaj (`Sale`/`Purchase`).

## 6. Współczynnik odliczenia — proporcja z art. 90

### 6.1. Po co

Firma, która ma sprzedaż opodatkowaną i zwolnioną, odlicza VAT od zakupów służących obu rodzajom sprzedaży (zakupy
„mieszane”) tylko w części — według współczynnika (proporcji) z art. 90 ustawy o VAT. Zakupy związane wyłącznie
ze sprzedażą opodatkowaną mają pełne odliczenie (rejestr 100%), wyłącznie ze zwolnioną — żadnego (rejestr 0%).

Zgodnie z poleceniem właściciela: współczynnik na rok **wpisuje się ręcznie**; wyliczanie z danych historycznych —
później. Zasady wyliczania są już sprawdzone (§11 pkt 7) i posłużą temu krokowi.

### 6.2. Tabela `core.VatDeductionProportions`

Współczynnik należy do parametrów podatkowych firmy (jak urzędy skarbowe i forma JPK w ADR-067), dlatego jest
w schemacie `core`, nie w słownikach `ref`. Jeden wiersz na rok:

| Kolumna | Typ | Wymagana | Znaczenie |
|---|---|---|---|
| `Id` | `int IDENTITY` | tak | klucz |
| `Year` | `smallint` | tak | rok, unikalny |
| `PreliminaryPercent` | `decimal(5,2)` | nie | współczynnik wstępny — stosowany w ciągu roku |
| `FinalPercent` | `decimal(5,2)` | nie | współczynnik ostateczny — wpisywany po zakończeniu roku, do korekty rocznej |
| `Notes` | `nvarchar(2000)` | nie | uwagi, np. „proporcja szacunkowa (art. 90 ust. 8), US zawiadomiony 25.02” |
| kolumny techniczne | | | `CreatedAtUtc`, `UpdatedAtUtc`, `RowVersion` |

- Dwie wartości na rok — potwierdzone (§11 pkt 7): w ciągu roku stosuje się proporcję **wstępną** (z obrotu roku
  poprzedniego albo szacunkową), a po zakończeniu roku **ostateczną** (z obrotu tego roku) do korekty rocznej
  z art. 91. Samej korekty rocznej ten ADR nie obejmuje (§10).
- Wartość 0–100 (CHECK zakresu jako ochrona techniczna, bez reguł podatkowych — mieszczenie się w zakresie nie
  oznacza, że proporcja jest prawidłowa). Zaokrąglenie w górę do pełnego procentu (art. 90 ust. 4) i progi z art. 90
  ust. 10 (powyżej 98% → 100%, **gdy kwota podatku nieodliczonego** w skali roku **jest mniejsza niż 10 000 zł** — równe 10 000 zł nie wystarcza; do 2%
  → 0% — prawo, nie obowiązek podatnika) wpisujący stosuje sam; program ich na razie nie liczy i nie poprawia
  wpisanej wartości.
- Ekran: **Ustawienia firmy → Podatki** (ADR-067), tabela lat z edycją w komórkach. Zapis z prawem
  `ManageCompanyTaxSettings` albo przez administratora instalacji, z CSRF, `RowVersion` i historią zmian
  w `audit.CompanyProfileChanges` (jak pozostałe parametry podatkowe).

### 6.3. Zastosowanie w ewidencji

- Rejestr zakupu z `ApplyProportion` = 1 (np. „Zakupy mieszane”) liczy VAT do odliczenia jako VAT dokumentu ×
  współczynnik wstępny **roku, w którym powstało prawo do odliczenia** — także gdy dokument trafia do ewidencji
  w późniejszym miesiącu, np. w następnym roku (art. 86 ust. 14: proporcja „właściwa dla roku podatkowego, w którym
  powstało prawo do obniżenia […] niezależnie od terminu obniżenia”). Rok prawa = rok najwcześniejszego miesiąca
  odliczenia (§7.3); program go podpowiada, użytkownik może zmienić. Netto według `ReduceNetAmount` rejestru (§4).
- Razem z `DeductionPercent` mnożniki się łączą: paliwo do samochodu w działalności mieszanej = VAT × 50% ×
  współczynnik, np. 92,00 × 50% × 60% = 27,60 zł. Potwierdza to interpretacja KIS 0114-KDIP4-1.4012.666.2025.2.SK
  z 21.01.2026 (stanowisko prawidłowe: najpierw ograniczenie z art. 86a, potem proporcja z art. 90; §11 pkt 7).
  Zaokrąglenie: wynik iloczynu raz, do grosza (połówki w górę), bez zaokrąglania kroków pośrednich. Wiersz zapisuje
  rok i wartość użytego współczynnika (§9 pkt 13).
- Brak współczynnika na rok prawa do odliczenia → program nie wylicza kwoty odliczenia, pokazuje ostrzeżenie
  „brak współczynnika z art. 90 na rok …”; kwotę może wpisać użytkownik.
- Jak przy innych ustawieniach: wiersz zapisuje wyliczoną kwotę; późniejsza zmiana współczynnika nie przelicza
  zapisanych wierszy.

## 7. Wpis do ewidencji

### 7.1. Nic nie wchodzi samo

**Zmiana 2026-12-23 ([ADR-092](ADR-092-uklad-lista-i-szczegoly.md) §4.2):** wybór rejestru VAT w komórce tabeli dokumentów od razu wpisuje dokument
do ewidencji. To nadal działanie użytkownika; zapis dokumentu ani import niczego nie wpisują.

Wiersz ewidencji **nie powstaje przy zapisie dokumentu** — ani przy zakupie (o tym, czy i kiedy odliczyć, decyduje
użytkownik), ani przy sprzedaży (miesiąc nie wynika z daty wystawienia). Ta sama zasada dla dokumentów z KSeF,
FakturaXL i JPK_FA. Wyjątek: import rejestru z JPK (ADR-051), który przenosi gotową ewidencję z innego programu.

- **„Do ewidencji”** — przy dokumencie i dla wielu zaznaczonych na liście. Program proponuje wiersze (rejestr,
  miesiąc, kwoty), użytkownik je przyjmuje albo poprawia.
- **Zmiana miesiąca** wiersza — przesunięcie, np. odliczenie w późniejszym okresie.
- **„Wycofaj z ewidencji”** — usuwa wiersz, dokument zostaje; historia zostaje w audycie. Wiersza zmniejszającego
  z ulgi na złe długi nie można wycofać, dopóki są powiązane z nim zwiększenia (§7.11).
- **Listy pomocnicze:** dokumenty **poza ewidencją** (bez wiersza) i **ujęte częściowo**, osobno sprzedaż i zakup.
  Dzięki nim nic nie przepada, skoro nic nie wchodzi samo.
- **„Ujęte częściowo” nie oznacza „suma wierszy różna od stopki”** — ewidencja z zasady ma inne kwoty (odliczenie
  50%, proporcja, kurs, marża, OSS, `K_12` zawarte w `K_11`). Kompletność mierzymy **podstawą przed ograniczeniem
  odliczenia, osobno dla każdej grupy stopki** (kategoria i stawka): każdy zwykły wiersz zapisuje, ile netto i VAT
  każdej grupy stopki obejmuje, w walucie dokumentu (`doc.VatRegisterEntryBases`, §9 pkt 13). Dokument jest ujęty
  w całości, gdy dla każdej grupy stopki (z pominięciem kategorii z `OutsideJpk` po tej stronie) wiersze obejmują
  całą jej kwotę — także wtedy, gdy odliczono 0 zł. Jedna suma brutto nie wystarcza (poprawka po przeglądzie N-06:
  100 zł przy 23% i 100 zł przy 8% = 231 zł brutto; wiersz obejmujący omyłkowo tylko jedną grupę, ale z podstawą
  231 zł, ukryłby brak drugiej). Podstawy objętej program **nie odtwarza z pól K** (np. z `K_42`/`K_43` po
  ograniczeniu 50%).
  - Wiersz z pozycji — podstawa z przypisanych pozycji; wiersz z ręcznego podziału albo dokumentu bez pozycji —
    z kwot wpisanych dla grup w oknie podziału (§7.4).
  - **Ręczna zmiana pól K** wiersza nie zmienia sama objętej podstawy: okno edycji pokazuje obie wartości i pyta,
    czy zmienić także objętą część stopki; bez tego wiersz dostaje znacznik ręcznej zmiany (`ManualChangedAtUtc`),
    a lista pokazuje dokument jako „do sprawdzenia”, a nie jako ujęty w całości. Historii program sam nie przelicza.
  - **Wiersze z importu JPK** nie mają wiarygodnej podstawy stopki — stan **„nie ustalono”** (bez wpisów
    w `VatRegisterEntryBases`), nie pozornie pewna podstawa.
  - **Decyzja użytkownika „rozpatrzono w całości”** dla dokumentu i strony (sprzedaż albo zakup) zamyka sprawę
    na listach pomocniczych mimo różnicy, z uwagą i audytem (§9 pkt 16) — np. dokument z importu albo świadomie
    nieujęta część stopki.
  - Przy WNT, imporcie usług i odwrotnym obciążeniu oba skutki (należny i naliczony) sprawdza się osobno.
  - Wiersze faktury korygującej nie liczą się do kompletności **faktury pierwotnej**, ale sama faktura korygująca
    jest dokumentem i jej kompletność liczy się tak samo — z jej stopki i jej wierszy (różnic, §7.12). Wiersze ulgi na
    złe długi nie liczą się do kompletności żadnego dokumentu.

Każda zmiana wiersza z audytem (`audit.DocumentChanges`, nowy `RecordType` `VatRegisterEntry`), wersją wiersza
(`RowVersion`) i CSRF. Zmiana kwoty, oznaczenia albo przypisania pozycji zmienia wersję wiersza (zapis dotyka
`UpdatedAtUtc` wiersza), nawet gdy sam wiersz `VatRegisterEntries` się nie zmienia. **Ochrona przed podwójnym
wpisem** (dwa równoczesne „Do ewidencji” albo ponowienie po utracie odpowiedzi): klucz idempotencji operacji jak
przy kontrahentach (`core.ContractorCreateOperations`, `OperationKind` `VatEntry`) i blokada zapisu ewidencji
dokumentu w transakcji (`sp_getapplock` na dokument); kontrola „pozycja najwyżej raz w rejestrze” wykonywana pod tą
blokadą. Wiersz, kwoty, oznaczenia, przypisania pozycji i audyt zapisują się atomowo. Zamykanie okresów i blokada
po wysłaniu JPK — osobny etap (§10).

Logika ewidencji (wyliczenia, podział, kontrola) jest w usługach `Application`/`Infrastructure`, endpointy
obsługują tylko HTTP (ADR-046).

**Prawa** (decyzja właściciela 2026-12-08): odczyt ewidencji — `ViewDocuments`; wpis, zmiana i wycofanie wiersza —
`EditDocuments`. Bez nowego prawa firmy.

### 7.2. Podpowiedź miesiąca i podziału — sprzedaż

- **Dokument z pozycjami** (decyzja właściciela 2026-12-08: „pokrójmy fakturę nawet na 30 części, każda data
  osobno”): program grupuje pozycje **według daty** z `LineSaleDate` (pole `P_6A`). Pozycja bez daty — data
  sprzedaży z nagłówka, a bez niej — data wystawienia. Tyle dat, tyle proponowanych wierszy; miesiąc każdego wiersza
  to miesiąc jego daty. Gdy wszystkie pozycje mają tę samą datę — jeden wiersz jak dla dokumentu bez pozycji.
- **Dokument bez pozycji:** cały dokument do jednego miesiąca — z daty sprzedaży w nagłówku, a bez niej z daty
  wystawienia (FA(3) podaje `P_6` tylko, gdy różni się od `P_1`).
- **Grosze:** gdy VAT jest podany tylko w stopce, VAT każdej części liczy się od jej netto według stawki, a różnicę
  zaokrąglenia dostaje ostatnia część (najpóźniejsza data) — **osobno dla każdej kategorii i stawki**. Jeśli różnica
  przekracza zaokrąglenie (np. błąd wystawcy w stopce), program jej nie rozkłada: pokazuje rozbieżność, a kwoty
  części wpisuje albo zatwierdza użytkownik (faktura zostaje bez zmian, ADR-049).
- **Waluta:** kurs części — kurs przypisany do pozycji (`DocumentExchangeRates.DocumentLineId`), a bez niego kurs
  dokumentu (ADR-049 pkt 3.10). Przykład: dwie części po 100 EUR z kursami 4,30 i 4,40 → 430 + 440 = 870 zł
  podstawy, nie 880 zł. **VAT w złotych liczy się dla każdej części jej własnym kursem** (VAT części w walucie × kurs
  części, osobno dla każdej kategorii i stawki), a nie przez rozdzielenie `VatAmountPLN` stopki według netto
  w walucie — przy różnych kursach takie rozdzielenie przesuwa podatek między miesiącami (poprawka po przeglądzie
  N-01: w przykładzie listopad 98,90 zł i grudzień 101,20 zł, a nie po 100,05 zł). Dopiero potem porównanie z
  `VatAmountPLN` stopki: różnica nie większa niż zaokrąglenia części (po groszu na część) trafia do ostatniej części;
  większa to rozbieżność merytoryczna — program ją pokazuje, a kwoty części zatwierdza albo wpisuje użytkownik
  (faktura zostaje bez zmian). Kursy zapisują się przy przypisanych pozycjach (§9 pkt 8); kurs wiersza (§9 pkt 13)
  tylko wtedy, gdy jest jeden dla całej części — przy kilku kursach w jednej części (np. „stan przed” i „stan po”
  korekty) kolumna wiersza zostaje pusta, a historia kursów jest przy pozycjach; kursu uśrednionego program nie
  wylicza. Wiersz bez pozycji (dokument bez pozycji, ręczny podział) z różnymi kursami — tylko ręczna kalkulacja
  z opisem w uwagach wiersza. Brak kursu → program nie wylicza złotych, użytkownik wpisuje kwoty. Ustalenie właściwego kursu według art. 31a–31b (moment obowiązku,
  faktura przed dostawą, zaliczka) należy do wystawcy dokumentu albo do użytkownika — program go nie wybiera.
- Podstawa: podatnicy ujmują w ewidencji faktury „według daty powstania obowiązku podatkowego” i wykazują czynności
  dokonane w danym okresie (rozporządzenie, załącznik cz. II pkt 3 i 13; §11 pkt 6).
- **To podpowiedź dla zasad ogólnych** (obowiązek z chwilą dostawy albo wykonania usługi, art. 19a ust. 1), nie
  pełny algorytm obowiązku podatkowego. Program **nie podpowiada** miesiąca według reguł szczególnych — zaliczki
  (art. 19a ust. 8), usługi rozliczane okresowo i ciągłe (ust. 3–4), usługi z obowiązkiem z chwilą wystawienia
  faktury (ust. 5 pkt 4), WDT i WNT (art. 20), metoda kasowa (art. 21). Dla nich miesiąc wybiera użytkownik
  (zakupy ze znacznikiem kontrahenta i z metodą kasową sprzedawcy — §7.3);
  „Do ewidencji” pokazuje podpowiedź z dat z dopiskiem „według zasad ogólnych”.
- **Data sprzedaży wiersza części** (`DataSprzedazy` w JPK — jedna na wiersz): przy podziale według dat każdy
  wiersz ma dokładnie jedną datę, więc pytanie, którą datę wpisać, znika. Data jest **zawsze zapisana** w kolumnie
  `SaleDate` wiersza ewidencji (§9 pkt 3); dopiero przy budowie pliku JPK element `DataSprzedazy` się pomija, gdy
  data równa się dacie wystawienia (zasada XSD).
- **Faktury korygujące** — pozycje „stan przed” (`DocumentLines.IsBeforeCorrection`) liczą się na minus; okres
  podpowiada §7.12, nie daty pozycji.
- Kilka wierszy jednego dokumentu (ten sam numer i numer KSeF) w jednym pliku JPK: XSD nie ma ograniczeń
  unikalności, a MF nie wymaga kolejności wierszy (§11 pkt 8); wypowiedzi MF o kilku wierszach jednej faktury
  w jednym miesiącu nie znaleziono — dlatego łączenie w pliku JPK jest ustawieniem (§7.6).

**Przykład właściciela (2026-12-08)** — faktura sprzedaży z danych właściciela (nazwę kontrahenta i numer pominięto — AGENTS.md §3 pkt 8): wystawiona 07.12.2026, data
sprzedaży w nagłówku (`P_6`) 01.12.2026, 55 pozycji transportu, wszystkie 23%, **żadna pozycja nie ma `P_6A`**;
daty wykonania usług są tylko w opisie pozycji („Data rozładunku: …”). Właściciel chce w ewidencji **7 wierszy
w listopadzie i 1 w grudniu**:

| Data | Pozycji | Netto | VAT |
|---|---|---|---|
| 19.11 | 1 | 663,00 | 152,49 |
| 23.11 | 2 | 3 085,00 | 709,55 |
| 24.11 | 9 | 21 115,08 | 4 856,48 |
| 25.11 | 11 | 23 039,95 | 5 299,19 |
| 26.11 | 8 | 18 276,11 | 4 203,51 |
| 27.11 | 11 | 25 021,66 | 5 755,00 |
| 30.11 | 7 | 13 427,34 | 3 088,29 |
| 01.12 | 6 | 13 485,90 | 3 101,76 |
| **Razem** | **55** | **118 114,04** | **27 166,27** (= stopka) |

Z samych pól FA(3) program tego nie wyliczy: bez `P_6A` wszystkie pozycje dostają datę z nagłówka (01.12), czyli
jeden wiersz w grudniu. Import takiej faktury daje datę sprzedaży 01.12 — tak jak ją wystawiono (właściciel: faktura
celowo nieprawidłowa, tylko przykład).

**Data pozycji do ewidencji** (decyzja właściciela 2026-12-08):

- Okno „Do ewidencji” pokazuje listę pozycji z kolumną **„Data do ewidencji”**, wypełnioną datą pozycji
  (`LineSaleDate`), a bez niej datą sprzedaży z nagłówka, a bez niej datą wystawienia.
- Użytkownik zmienia daty na liście, także dla wielu zaznaczonych pozycji naraz. Program na bieżąco pokazuje
  wynikowe wiersze ewidencji (data, miesiąc, kwoty).
- **Dokument się nie zmienia** — faktura zostaje taka, jak ją wystawiono (także dokumenty z KSeF). Przypisanie
  pozycji do wiersza ewidencji zapamiętuje ewidencja (`doc.VatRegisterEntryLines`, §9 pkt 8), więc ponowne otwarcie
  pokazuje te same daty.
- Program **nie odczytuje dat z opisu pozycji**. Opis analizuje człowiek — albo w przyszłości asystent AI, który
  podpowie daty do zatwierdzenia przez użytkownika (osobna decyzja, poza tym ADR, §10).

### 7.3. Podpowiedź miesiąca — zakup krajowy

Dotyczy zwykłego zakupu krajowego udokumentowanego fakturą z VAT (art. 86 ust. 2 pkt 1 lit. a, ust. 10b pkt 1).
Program podpowiada **najwcześniejszy miesiąc odliczenia** (§11 pkt 2–3): późniejszy z dwóch miesięcy —

- obowiązku podatkowego u sprzedawcy (art. 86 ust. 10) — przybliżany datą sprzedaży, a bez niej datą wystawienia
  (przybliżenie według zasad ogólnych, jak §7.2);
- otrzymania faktury (art. 86 ust. 10b pkt 1) — dla faktury z KSeF dzień **nadania numeru KSeF** (art. 106na ust. 3;
  w dokumencie `KsefAssignedAt` — przeliczony na **datę polską** (Europe/Warsaw), np. 30.11 23:30 UTC = 1.12), dla
  pozostałych data wpływu (`ReceivedDate`). Wyjątki (nabywca z art. 106gb ust. 4 obsłużony poza KSeF, awarie,
  faktury poza KSeF) — faktyczne otrzymanie, czyli data wpływu wpisana przez użytkownika.

**Dostawca „VAT według daty otrzymania faktury”** (właściciel 2026-12-26: „tak, dodaj to pole na karcie kontrahenta”). Dla telekomunikacji,
mediów, najmu, leasingu, ochrony i stałej obsługi prawnej albo biurowej obowiązek powstaje z chwilą wystawienia faktury (art. 19a
ust. 5 pkt 4), a data na fakturze bywa końcem okresu rozliczeniowego. Usługi program nie rozpoznaje po nazwie — użytkownik zaznacza pole raz,
na karcie kontrahenta albo w tabeli (`Contractors.VatByReceipt`). Miesiąc zakupu jest wtedy późniejszy z wystawienia i otrzymania (KSeF: dzień
numeru); data operacji się nie liczy. Korekt zmniejszających i nabyć z VAT należnym znacznik nie dotyczy.

**Metoda kasowa sprzedawcy** (art. 21 ust. 1, art. 86 ust. 10 i 10b pkt 1; adnotacja `P_16`, opis dokumentu `CASH`): miesiąc zapłaty, nie
wcześniej niż otrzymanie faktury; ma pierwszeństwo przed znacznikiem kontrahenta. Datę podają płatności dokumentu (`PAID`, przy zaliczce
`ADVANCE`), a użytkownik wpisuje ją w kolumnie „Data zapłaty” listy dokumentów — także przy fakturze z KSeF, bo zapłata nie jest treścią
faktury. Bez daty, przy zapłacie części albo zapłatach z różnych miesięcy program nie wybiera miesiąca i nie dzieli kwot: podaje powód, a wpis zbiorczy
pomija dokument. Użytkownik może wtedy wskazać miesiąc na zakładce „Rejestr VAT”. Rejestr bez prawa do odliczenia i rejestr zakupów do marży nie czekają na
zapłatę. Miesiąc liczy wyłącznie `VatEntryCalculator.DeductionPeriod`. Dokumentów ujętych wcześniej żadna z tych zasad sama nie zmienia.

Program nie podpowiada miesiąca, gdy prawo do odliczenia zależy od metody kasowej **nabywcy** (naszej firmy, art. 86
ust. 10e), zaliczki (ust. 10c) albo dokumentu celnego i decyzji (ust. 10d) — miesiąc wybiera użytkownik.

Użytkownik może wybrać miesiąc późniejszy albo nie wpisywać dokumentu. **Okno bieżącego odliczenia** (art. 86
ust. 11): miesiąc prawa i trzy następne okresy (rozliczenie miesięczne) albo kwartał prawa i dwa następne kwartały
(kwartalne, art. 99 ust. 2 i 3) — np. koszt ze stycznia przy rozliczeniu kwartalnym: do września. Później już
tylko korekta deklaracji (art. 86 ust. 13) w ciągu 5 lat. Ostrzeżenia rozróżniają dwie sytuacje, **bez blokady**:

- **miesiąc bieżący po oknie** — „termin bieżącego odliczenia minął; odliczenie wymaga korekty JPK za miesiąc
  w oknie”;
- **miesiąc przeszły (korekta wstecz)** — wpis do okresu już rozliczonego; informacja, że plik JPK za ten okres
  trzeba skorygować.

### 7.3a. Nabycia z VAT należnym po stronie nabywcy (WNT, import usług, odwrotne obciążenie, import art. 33a)

Dokument zakupu tworzy dwa wiersze (§3.2 pkt 2), każdy ze swoim miesiącem:

- **wiersz sprzedaży — VAT należny**: obowiązkowy, w miesiącu obowiązku podatkowego (WNT — art. 20 ust. 5; import
  usług i odwrotne obciążenie — zasady ogólne art. 19a). Program podpowiada miesiąc tylko według zasad ogólnych
  (data wykonania z dokumentu); dla WNT miesiąc wybiera użytkownik (art. 20: wystawienie faktury, najpóźniej 15. dzień
  następnego miesiąca);
- **wiersz zakupu — VAT naliczony**: prawo do odliczenia powstaje zgodnie z art. 86 ust. 10, pod warunkiem ujęcia VAT
  należnego w deklaracji, w której trzeba go rozliczyć (ust. 10b pkt 2 lit. b i pkt 3). Program podpowiada miesiąc
  wiersza należnego. Przesunięcie odliczenia na później **nie przesuwa** wiersza należnego.

**Kwoty:** faktura zagraniczna zwykle nie ma polskiego VAT ani `VatAmountPLN`. Program liczy VAT należny od
podstawy w złotych według stawki pozycji, a przy jej braku według **polskiej stawki wybranej przez użytkownika**
w oknie „Do ewidencji” (doprecyzowanie z 12 grudnia 2026), np. podstawa 1 000 zł × 23% = 230 zł należnego; odliczenie według rejestru zakupu (np. 100% →
230 zł, 50% → 115 zł, 0% → wiersz zakupu poza JPK, należny zostaje). Brak podstawy w złotych albo stawki → program
nie podpowiada zera, tylko prosi o wpis ręczny.

**Import towarów — zapłacony w urzędzie celnym i rozliczany w deklaracji (art. 33a)** (poprawka po przeglądzie
N-03): podstawa importu wynika z przepisów celnych — wartość celna powiększona o należne cło, przy towarach akcyzowych także o akcyzę, oraz o koszty dodatkowe
(art. 30b ust. 1 i 4),
więc nie musi równać się netto faktury handlowej (np. faktura 1 000 zł, podstawa celna 1 200 zł → VAT 23% = 276 zł,
nie 230 zł). Kwoty obu rodzajów importu pochodzą **wyłącznie z dokumentu celnego** (osobny dokument zakupu rodzaju
„dokument celny”, odliczenie według art. 86 ust. 2 pkt 2), także wiersz należny przy art. 33a. Faktura handlowa
importu nie tworzy wierszy ewidencji VAT — „Do ewidencji” jej nie proponuje (rodzaj dokumentu bez rejestru),
żeby import nie wszedł dwa razy. Przy art. 33a program nie stosuje reguł WNT ani odwrotnego obciążenia; miesiąc obu
wierszy wybiera użytkownik (§7.3).

### 7.4. Ręczny podział

Dla ewidencji prowadzonej w sposób uproszczony (także dla dokumentu bez pozycji) użytkownik dzieli kwoty dokumentu
na dowolną liczbę miesięcy: wybiera miesiąc i wpisuje kwoty dla każdej stawki. Program pokazuje na bieżąco kwotę
stopki jeszcze nieujętą. Podział działa dla sprzedaży i zakupu. Przepisy nie ograniczają liczby miesięcy: zasada
„według daty obowiązku podatkowego” wymaga ujęcia każdej części w jej miesiącu, a MF dopuszcza proporcjonalny podział
zakupu na różne okresy (marża turystyczna, Q&A JPK_VAT pyt. 32; §11 pkt 6). Program podziału nie ogranicza.

### 7.5. Kwoty pól K

Kwoty wiersza program wylicza ze stopki (albo z pozycji danej części, §7.2) według **mapy „kategoria VAT + stawka →
pola JPK”**, a pola zakupu (`K_40`–`K_43`) — według rejestru (`DeductionPercent`, `FixedAssets`, `ApplyProportion`,
`ReduceNetAmount`). Kwoty w złotych: VAT z kolumny „VAT w złotych” stopki (`VatAmountPLN`), netto przeliczone
kursem pozycji albo dokumentu (§7.2 „Waluta”); VAT należny po stronie nabywcy — §7.3a.

**Miejsce mapy** (decyzja właściciela 2026-12-08, wariant A): ten sam słownik co mapa FA(3) — `ref.VatFaMappings`,
wiersze z wersją wzoru (`SchemaVersion`) `JPK_V7(3)`. Unikalność (kategoria, stawka, wersja wzoru) zostaje.
`VatPlnField` i `LineRateCode` w wierszach JPK zostają puste. `AnnotationField` w wierszu JPK to **oznaczenie
procedury**, które program sam dopisuje do **głównego wiersza dokumentu** — wiersza sprzedaży dokumentu sprzedaży
albo wiersza zakupu dokumentu zakupu, nigdy do dodatkowego wiersza sprzedaży ze strony nabywcy (marża: `MR_T`,
`MR_UZ`, §7.7; import towarów: `IMP`; użytkownik może w ten sposób oznaczać własne kategorie, np. `WSTO_EE`, §7.8;
pozostałe oznaczenia — §7.10). Nowa kolumna `OutsideJpk` (`bit`, domyślnie 0): kwoty tej kategorii **na dokumencie
sprzedaży** nie trafiają do ewidencji JPK_V7 (OSS, ryczałt taksówkowy — §7.8, §7.9). **Na dokumencie zakupu
znacznik nie działa** — zakup z taką kategorią przechodzi zwykłą kwalifikację zakupową (rejestr), np. faktura za
przejazd taksówką 100 zł + 4 zł VAT daje 4 zł do odliczenia (§7.9). „Brak wiersza mapy” i `OutsideJpk` to różne
rzeczy: brak mapy = program nie umie wyliczyć kwot i ostrzega; `OutsideJpk` = sprzedaż świadomie poza JPK_V7.

**Zakres wersji mapy** (zasada wersjonowania reguł, AGENTS §3 pkt 7): wiersze `JPK_V7(3)` stosuje się do okresów
**od lutego 2026** (JPK_V7M(3)/V7K(3)); okresy od stycznia 2022 do stycznia 2026 to wzór (2), a wcześniejsze — jeszcze starsze wzory (MF, „Struktury JPK”). Dla okresów sprzed lutego 2026 „Do
ewidencji” nie wylicza kwot — wiersze pochodzą z importu JPK albo z ręcznego wpisu. Słownik pilnuje poprawności mapy:
pola netto, VAT i „w tym” przyjmują tylko kody pól kwotowych danej strony z XSD wersji (np. `K_29` tylko w polu
netto strony nabywcy), `AnnotationField` — tylko kody oznaczeń.

**Zmiana 2026-12-13 (decyzja właściciela, §14.6):** mapa pól K obowiązuje dla okresów **od października 2020** —
pola K_10–K_47 i kwoty marży znaczą to samo we wzorach JPK_V7(1), (2) i (3) (porównanie XSD MF); powyższe zdanie o okresach
sprzed lutego 2026 zastępuje §14.6.

Ta sama kategoria daje różne pola po stronie sprzedawcy i nabywcy — MF (Q&A JPK_VAT z deklaracją, pyt. 20)
o odwrotnym obciążeniu z uchylonego art. 17 ust. 1 pkt 7 i 8: „sprzedawca wykorzystuje pola K_10 i P_10, nabywca
wykorzystuje pola K_31, P_31 i odpowiednio kwoty podatku pola K_32 i P_32”. Dlatego wiersz mapy JPK ma dwie pary
pól:

- **strona sprzedawcy** — `NetField`, `VatField` (istniejące kolumny): używane, gdy dokument jest **sprzedażą**;
- **strona nabywcy** — nowe kolumny `BuyerNetField`, `BuyerVatField` (`varchar(32)`, opcjonalne): używane, gdy
  dokument jest **zakupem**, a VAT należny rozliczamy my (WNT, import usług, odwrotne obciążenie). Wypełnione =
  dokument zakupu tworzy **także wiersz sprzedaży** z VAT należnym w tych polach, obok zwykłego wiersza zakupu.
  Puste = dokument zakupu daje tylko wiersz zakupu (np. KR 23%).
- `NetSubsetField` (`varchar(32)`, opcjonalna) — pole „w tym”, do którego trafia ta sama kwota netto co do
  `NetField` (EU_SERV: `K_11` i `K_12`).

Kategoria bez pól po danej stronie (np. sprzedaż z kategorią WNT) — program nie wylicza kwot i ostrzega; kwoty
można wpisać ręcznie. Sam fakt, że podatnikiem jest nabywca, nie wyznacza pola JPK — liczy się też miejsce
opodatkowania i rodzaj transakcji; inne przypadki odwrotnego obciążenia użytkownik opisuje **osobnymi kategoriami**
ze swoimi polami (słownik jest otwarty).

Ekran słowników: zakładka „Mapa FA(3)” zmienia nazwę na „Mapa pól FA i JPK”.

Proponowane wiersze startowe (opisy pól z XSD JPK_V7M(3) i broszury MF 01.2026):

| Kategoria + stawka | Sprzedawca: netto / VAT | Nabywca (my): netto / VAT należny | Uwagi |
|---|---|---|---|
| KR 23% / 22% | `K_19` / `K_20` | — | |
| KR 8% / 7% | `K_17` / `K_18` | — | |
| KR 5% | `K_15` / `K_16` | — | |
| KR 0% | `K_13` / — | — | |
| KR zw | `K_10` / — | — | |
| WDT 0% | `K_21` / — | — | |
| EX 0% | `K_22` / — | — | |
| OUTSIDE np | `K_11` / — | — | |
| EU_SERV np | `K_11` / — | — | `NetSubsetField` = `K_12` |
| WNT (stawka krajowa) | — | `K_23` / `K_24` | |
| IM_SERV — import usług (pozostały, w tym art. 28b od usługodawcy spoza UE) | — | `K_27` / `K_28` | XSD: „z wyłączeniem usług nabywanych od podatników podatku od wartości dodanej, do których stosuje się art. 28b” |
| IM_SERV_EU — import usług od podatnika VAT z UE, art. 28b (nowa kategoria) | — | `K_29` / `K_30` | XSD: „nabywanych od podatników podatku od wartości dodanej, do których stosuje się art. 28b”; podpowiadana, gdy usługodawca ma numer VAT UE |
| IM_33A — import towarów rozliczany w deklaracji, art. 33a (nowa kategoria) | — | `K_25` / `K_26` | oznaczenie `IMP` (wiersz zakupu) |
| IM — zwykły import towarów (VAT zapłacony w urzędzie celnym) | — | — | tylko wiersz zakupu, oznaczenie `IMP` |
| RC (OO) — krajowe odwrotne obciążenie | `K_10` / — | `K_31` / `K_32` | potwierdzone przez MF dla uchylonego art. 17 ust. 1 pkt 7 i 8 (pyt. 20); `K_31`/`K_32` obejmuje też art. 17 ust. 1 pkt 5 i art. 145e (broszura) |
| MARGIN_TOUR — marża, usługi turystyki (bez stawki) | `SprzedazVAT_Marza` (brutto) / — | — | oznaczenie `MR_T`; marża i jej VAT w polach stawki — §7.7 |
| MARGIN_USED, MARGIN_ART, MARGIN_ANTIQ — marża, towary używane, dzieła sztuki, antyki (bez stawki) | `SprzedazVAT_Marza` (brutto) / — | — | oznaczenie `MR_UZ`; jak wyżej — §7.7 |
| OSS (bez stawki) | — | — | `OutsideJpk` = 1 — poza JPK_V7, §7.8 |
| TAXI 4% | — | — | `OutsideJpk` = 1 — poza JPK_V7, §7.9 |

Bez wiersza mapy: `K_14`, `K_33`–`K_36`, `K_360`, `K_44`–`K_47` — dowody wewnętrzne i korekty, wpisywane ręcznie
w wierszu.

Oznaczenia wiersza (`GTU_*`, procedury, `TP`, `TypDokumentu`, `DokumentZakupu`, `NrKSeF`/`OFF`/`BFK`/`DI`) — §7.10.

### 7.6. Łączenie części dokumentu w pliku JPK — ustawienie firmy

Decyzja właściciela 2026-12-08: przepisy nie mówią, czy jedna faktura może mieć w jednym pliku JPK kilka wierszy
(§11 pkt 6), więc o tym decyduje **ustawienie**, a nie program. Ewidencja w Vatowcu zawsze ma wiersz na każdą datę
(przykład z §7.2: 8 wierszy); ustawienie dotyczy tylko budowy pliku JPK.

- **Łącz części dokumentu w miesiącu** (włączone): **zwykłe** wiersze ewidencji tego samego dokumentu i rodzaju
  (sprzedaż/zakup) w jednym miesiącu, o zgodnych oznaczeniach dowodu (`TypDokumentu`/`DokumentZakupu`, `NrKSeF`/
  `OFF`/`BFK`/`DI`), tworzą w pliku **jeden** `SprzedazWiersz`/`ZakupWiersz` — kwoty pól K zsumowane, oznaczenia
  zebrane (GTU — suma kodów części). **Nigdy nie łączy się** wierszy faktury korygującej (§7.12) ani ulgi na złe
  długi (§7.11) — mają własne daty i znaczniki. Wiersze o niezgodnych oznaczeniach dowodu zostają osobno.
  `DataSprzedazy` takiego wiersza: najpóźniejsza data części (analogia do załącznika cz. II pkt 13 zd. 2: zdarzenia
  ze zbiorczych dowodów „według daty ostatniego zdarzenia”) — **to analogia, nie rozstrzygnięcie MF**; brak
  unikalności w XSD potwierdza tylko techniczną możliwość kilku wierszy. Do oceny eksperta na przykładach (§11).
  Przykład: 2 wiersze w plikach — listopadowy (suma 7 dat, data 30.11) i grudniowy (01.12).
- **Wyłączone:** każdy wiersz ewidencji jest osobnym wierszem w pliku z własną `DataSprzedazy` — przykład: 7 wierszy
  w pliku za listopad i 1 za grudzień.
- Miejsce: **Ustawienia firmy → Podatki** (obok formy JPK, ADR-067), kolumna `core.CompanyProfile.JpkMergeEntryParts`
  (`bit`), prawo `ManageCompanyTaxSettings` albo administrator instalacji, historia w `audit.CompanyProfileChanges`.
  Proponowana wartość domyślna: **włączone** (jedna faktura = jeden wiersz w miesiącu, jak w większości programów
  i w porównaniach MF z KSeF) — do potwierdzenia przy czytaniu ADR.
- **Lp. JPK** (§8) liczy wiersze pliku: przy łączeniu kilka wierszy ewidencji ma tę samą Lp. JPK.

### 7.7. Procedura marży (art. 119 i 120)

**Na czym polega.** Biuro podróży (art. 119) albo handlarz towarami używanymi, dziełami sztuki i antykami
(art. 120) płaci VAT nie od ceny, tylko od swojego zarobku: marża = cena sprzedaży brutto − cena zakupu, a VAT jest
„w środku” marży. Faktura nie pokazuje VAT — tylko kwotę brutto (FA(3): `P_13_11` z adnotacją `P_PMarzy_*`;
stopka dokumentu ma wtedy brutto w `NetAmount`, ADR-049). Przykład: komis kupił rower od osoby prywatnej za
1 000 zł, sprzedał za 1 230 zł → marża 230 zł, w tym VAT 23% = 43,01 zł, podstawa 186,99 zł.

**Sprzedaż — wiersz dokumentu** (broszura MF 01.2026, s. 37 i przykłady 11–12):

- `SprzedazVAT_Marza` = brutto ze stopki — zawsze, wprost z mapy (§7.5);
- oznaczenie `MR_T` (turystyka) albo `MR_UZ` (towary używane, dzieła sztuki, antyki) — z mapy;
- w polach stawki (np. `K_19`/`K_20`) — **podstawa = marża pomniejszona o VAT** i **VAT od marży**. Marża ujemna:
  podstawa ujemna, VAT „0.00” (broszura s. 37: „w tym również marże ujemne […] przy marży ujemnej podatek wynosi
  0.00”).

Marży nie da się wyliczyć z faktury (nie ma na niej ceny zakupu). Dlatego okno „Do ewidencji” dla dokumentu
z kategorią marży ma pole **„Wartość nabycia (brutto)”** i **stawkę** (wybór operatora — stawka właściwa
dla towaru albo usługi). Program liczy: marża = brutto − wartość nabycia; VAT = marża × stawka / (100 + stawka),
zaokrąglony do grosza (przy marży ujemnej 0,00); podstawa = marża − VAT. Pola stawki bierze z wiersza mapy KR dla
wybranej stawki.

**Wartość nabycia jest zapisywana** w wierszu (§9 pkt 14) razem z opisem kalkulacji (tekst, np. „rower — umowa
kupna 12/2026”) i opcjonalnie wskazaniem dokumentów zakupu, z których pochodzi — art. 119 ust. 3a i art. 120 ust. 15
wymagają danych pozwalających ustalić marżę; sam zbiór dokumentów w rejestrze zakupów do marży nie mówi, który zakup
dotyczy której sprzedaży. Stopka faktury się nie zmienia. **Zakres automatu:** jeden dokument — jedna marża i jedna
stawka. Dokument z kilkoma rozliczeniami marży (różne stawki, turystyka z usługami własnymi, zaliczkami albo
częściami poza UE) — kwoty wpisuje użytkownik ręcznie; program tego nie liczy.

**Dwa sposoby liczenia** (broszura, przykłady 11–12):

1. **marża jednostkowa** — jak wyżej: marża i jej VAT w wierszu dokumentu sprzedaży;
2. **suma marż za okres** (turystyka, art. 119; przedmioty kolekcjonerskie za zgodą US, art. 120 ust. 5) — wiersze
   dokumentów sprzedaży mają tylko `SprzedazVAT_Marza` i oznaczenie, pola stawki puste (użytkownik zostawia pustą
   „Wartość nabycia”). Podstawę i VAT od sumy marż za miesiąc wpisuje się ręcznie w wierszu **dowodu wewnętrznego**
   (dokument rodzaju „dowód wewnętrzny”, oznaczenie `WEW` i `MR_T`/`MR_UZ`); suma ujemna — VAT 0,00. Program na
   razie tej sumy nie wylicza.

Pominięcie ujemnej podstawy z marży w **deklaracji** (broszura s. 78–79: „w deklaracji nie uwzględnia się wartości
ujemnej podstawy opodatkowania […] MR_T / MR_UZ”) dotyczy części deklaracyjnej JPK (ADR-067 §5) — zapisane na tamten
krok; ewidencja pokazuje marże ujemne.

**Zakup do marży — ustawienie rejestru** `MarginPurchases` (`bit`, domyślnie 0; §4, §9 pkt 11). Rejestr zakupów
z tym znacznikiem:

- zapisuje w wierszu **brutto dokumentu w `ZakupVAT_Marza`** i nic w `K_40`–`K_43` — od zakupów do marży VAT się
  nie odlicza (art. 119 ust. 4, art. 120 ust. 17 i 19); broszura s. 78–80: „wpisując wartość brutto w polu
  ZakupVAT_Marza”;
- **trafia do JPK** (w odróżnieniu od rejestru 0%); `DeductionPercent`, `ApplyProportion` i `ReduceNetAmount` go nie
  dotyczą;
- miesiąc: zakup ujmuje się „co do zasady w okresie, w którym powstaje obowiązek podatkowy” ze sprzedaży w marży
  (broszura s. 46, z zastrzeżeniem art. 120 ust. 5), a nie w okresie odliczenia — program nie stosuje ostrzeżeń
  z §7.3 o terminie odliczenia; miesiąc wybiera użytkownik, podział zakupu na kilka miesięcy — §7.4 (MF Q&A pyt. 32).

Rejestru zakupów do marży nie ma wśród startowych — użytkownik dodaje go w słowniku, gdy go potrzebuje (np.
„Zakup do marży”).

### 7.8. OSS i IOSS — sprzedaż rozliczana w procedurach unijnych

**Na czym polega.** Firma sprzedaje na odległość konsumentom w innych krajach UE (np. sklep internetowy wysyła
towar do Niemiec) albo świadczy im usługi elektroniczne. Powyżej 10 000 euro (42 000 zł) rocznie łącznie
(art. 22a ust. 1 pkt 3) — albo z wyboru (ust. 3) — VAT jest należny w kraju klienta, według jego stawki. Zamiast
rejestrować się w każdym kraju, firma rozlicza ten VAT w Polsce **osobną kwartalną deklaracją OSS** (art. 130c)
i prowadzi **osobną ewidencję** (art. 130d, art. 63c rozporządzenia 282/2011). IOSS — to samo dla przesyłek
importowanych do 150 euro, deklaracja miesięczna (art. 138g, 138h).

**W JPK_V7 sprzedaży w OSS i IOSS się nie wykazuje** — ani w `K_11`, ani jako wiersz z zerami (objaśnienia MF
e-commerce z 1.09.2021, s. 13: „W pliku JPK_VAT z deklaracją nie uwzględnia się wartości dostaw towarów
dokonywanych w ramach WSTO, rozliczanych w procedurze OSS”; s. 26 — to samo dla IOSS; broszura s. 27 o `K_11`).

W programie:

- wiersz mapy JPK dla kategorii OSS ma `OutsideJpk` = 1 — „Do ewidencji” pomija kwoty stopki tej kategorii;
- dokument wyłącznie z takimi kwotami **nie jest na liście „poza ewidencją”** (nie ma czego ujmować);
  dokument mieszany — ujmuje się pozostałe kwoty;
- IOSS — kategorii startowej nie ma; użytkownik może dodać własną z `OutsideJpk` = 1;
- ewidencji i deklaracji OSS/IOSS Vatowiec nie prowadzi (§10).

**Sprzedaż na odległość poza OSS** trafia do JPK_V7 z oznaczeniem **`WSTO_EE`** (broszura s. 23; objaśnienia s. 12–13):
opodatkowana w Polsce (poniżej progu) — w polach krajowych według stawki; opodatkowana w kraju klienta, gdy firma
rozlicza się tam bez OSS — w `K_11`. Kategorii startowych na to nie dodajemy; użytkownik może założyć własne
kategorie z mapą JPK i oznaczeniem `WSTO_EE` w `AnnotationField`.

**Wyjątek — brak dowodu dostarczenia** (art. 22a ust. 7, 10 i 11; objaśnienia s. 8). Warunkiem opodatkowania
w kraju klienta jest dowód dostarczenia otrzymany przed terminem deklaracji za dany okres (ust. 7). Bez niego
dostawy **nie wykazuje się w tym okresie, tylko w następnym** (ust. 10 zd. 1); jeśli i przed terminem deklaracji za
następny okres dowodu nie ma — wykazuje się ją **jako dostawę krajową** (ust. 10 zd. 2), „niezależnie od tego, czy
podatnik korzysta z procedury unijnej”. Dowód otrzymany później uprawnia do korekty podatku należnego w okresie
otrzymania (ust. 11). Faktura ma wtedy kwoty według stawki kraju klienta — wiersz krajowy z polską stawką i późniejszą
korektę użytkownik wpisuje ręcznie; program ich nie wylicza. Trzy sytuacje trzeba odróżniać: sprzedaż OSS poza
JPK_V7 (znacznik mapy), WSTO czekająca na dowód (użytkownik pilnuje terminu) i dokument pominięty przez użytkownika
(lista „poza ewidencją” go nie pokazuje tylko w pierwszym przypadku).

### 7.9. Ryczałt dla taksówek osobowych

**Na czym polega.** Taksówkarz może zamiast zwykłego VAT wybrać ryczałt (art. 114 ust. 1): płaci stały procent od
sprzedaży — **4%** (art. 114 ust. 1 mówi o 3%, ale art. 146ef ust. 1 pkt 4 podnosi go do 4% od 2024 r. do końca roku,
w którym spełni się warunek wydatków obronnych, ogłaszanego obwieszczeniem MF) — i **nie odlicza VAT z zakupów**
(ust. 2). Rozlicza się **skróconą deklaracją VAT-12** (ust. 3), w terminie z art. 99 ust. 1. **JPK_V7 nie składa**:
MF, Q&A JPK_VAT z deklaracją, „Obowiązek…” pyt. 1 — JPK_V7 „nie będzie natomiast odnosić się do skróconej deklaracji
VAT w zakresie usług taksówek osobowych opodatkowanych ryczałtem (VAT-12)”. Ewidencję z art. 109 ust. 3 prowadzić
musi (przepis go nie zwalnia), ale jej nie wysyła. W XSD JPK_V7M(3) nie ma pola na ryczałt. FA(3) ma pola
`P_13_4`/`P_14_4`, bo taksówkarz wystawia faktury z kwotą ryczałtu.

W programie: wiersz mapy JPK dla TAXI 4% ma `OutsideJpk` = 1 — kwoty ryczałtu **na fakturach sprzedaży**
taksówkarza nie trafiają do ewidencji JPK_V7, a dokument wyłącznie z nimi nie jest na liście „poza ewidencją”.
**Zakup przejazdu** to co innego: firma, która dostała fakturę z 4% VAT, odlicza go na zasadach ogólnych (brak
odliczenia dotyczy taksówkarza na ryczałcie, nie jego klienta) — znacznik `OutsideJpk` nie działa na dokumentach
zakupu (§7.5), wiersz zakupu powstaje według rejestru. Ewidencji ryczałtu i deklaracji VAT-12 Vatowiec nie
prowadzi (§10). Przypadku mieszanego — taksówka na ryczałcie i inna działalność rozliczana w JPK_V7 — materiały MF
nie opisują; do eksperta (§11).

### 7.10. Oznaczenia JPK w wierszu

Lista oznaczeń wiersza według XSD JPK_V7M(3) (`SprzedazWiersz`, `ZakupWiersz`) i broszury MF 01.2026 (s. 16–24,
41–43). Znacznika `MPP` we wzorze JPK_V7(3) nie ma — adnotacja „mechanizm podzielonej płatności” zostaje na fakturze,
do JPK nie trafia.

**Zapis w wierszu** (decyzja właściciela 2026-12-08): oznaczenia program wylicza z dokumentu przy „Do ewidencji”
i **zapisuje w wierszu** — w istniejącej tabeli `doc.VatRegisterMarkers` (ta sama co przy imporcie JPK, ADR-051),
tak jak kwoty (§4: wiersz zapisuje wyliczone wartości). Późniejsza zmiana dokumentu nie zmienia ewidencji sama.
Użytkownik może w wierszu dodać albo usunąć każde oznaczenie (np. `TT_WNT`, `OFF`). Gdy oznaczenia wyliczone
z bieżącego dokumentu różnią się od zapisanych, ekran pokazuje **„oznaczenia różnią się od dokumentu”** z przyciskiem
**„Pobierz z dokumentu”** — zastępuje on oznaczenia wyliczane z dokumentu, a dodane ręcznie oznaczenia, których
program nie wylicza (`TT_WNT`, `OFF`/`BFK`/`DI`), zostawia. Zmiana oznaczeń — z audytem jak każda zmiana wiersza (§7.1).

**Wyjątek — `NrKSeF` / `OFF` / `BFK` / `DI`** — pole w XSD obowiązkowe, dotyczy **każdego** wiersza, także korekt
i ulgi na złe długi (§7.11). Liczy się stan w dniu złożenia ewidencji (broszura s. 17–18: `NrKSeF` „uzupełnia się,
gdy na dzień złożenia JPK_VAT faktura ma nadany nr KSeF”; faktura offline24 z `DI` po nadaniu numeru — „podatnik
powinien skorygować zastosowane oznaczenie”; `OFF` — „nie ma obowiązku dokonania korekty ewidencji JPK_VAT po
uzyskaniu numeru KSeF”). Liczy się też **dowód, na podstawie którego ujęto wiersz**: KIS
0111-KDIB3-3.4012.181.2026.1.MAZ (13.07.2026) — gdy odliczenie nastąpiło z faktury **wystawionej poza KSeF**
(dostawca wystawił ją w PDF), a później wystawca przesłał ją do KSeF, wiersz zachowuje `BFK` także w późniejszych
korektach JPK. Interpretacja nie dotyczy PDF będącego tylko **wizualizacją faktury wystawionej w KSeF** — wtedy
fakturą jest dokument z KSeF i oznaczeniem jest jego numer, niezależnie od tego, jak nabywca go otrzymał (poprawka
po przeglądzie N-05).

Reguła:

1. **Do złożenia ewidencji z tym wierszem** (każdy plik roboczy, podgląd i eksport próbny) oznaczenie się **liczy**,
   nie zapisuje: numer KSeF z nagłówka dokumentu, jeśli jest; inaczej oznaczenie zapisane ręcznie w wierszu; inaczej
   domyślne oznaczenie rodzaju dokumentu (`JpkNoKsefMarker`, §9 pkt 12); brak wszystkich — plik nie powstaje,
   program pokazuje listę wierszy bez oznaczenia. Użytkownik może w wierszu wskazać `BFK` mimo numeru KSeF
   w nagłówku tylko dla faktury **wystawionej poza KSeF** i później przesłanej przez wystawcę (przypadek z KIS j.w.);
   program o to nie pyta i nie podpowiada `BFK` dla dokumentów z numerem KSeF.
2. **Złożenie ewidencji utrwala użyte oznaczenie w wierszu** (§9 pkt 13) — MF odnosi oznaczenia do stanu „na dzień
   złożenia” (broszura s. 17–18), a nie do dowolnego eksportu: plik próbny z `OFF`, po którym faktura dostała numer
   KSeF przed złożeniem, nie utrwala `OFF`. W kolejnych złożeniach (korekty JPK): utrwalone `DI` zmienia się na numer
   KSeF, gdy dokument go dostał; utrwalone `BFK`, `OFF` i numer KSeF zostają. Moment „złożenia” wyznaczy etap
   generatora i wysyłki (pakiet JPK, §10) — ten ADR określa tylko granicę: plik roboczy niczego nie utrwala.
3. Korekty z ulgi na złe długi (§7.11) i faktury korygujące (§7.12) dostają oznaczenie **swojej faktury** (ulga —
   faktury pierwotnej) według tej samej reguły (KIS j.w.: „zobowiązana jest podawać każdorazowo numer KSeF nadany
   fakturze objętej ulgą na złe długi”).

**Oznaczenia całego dokumentu a części** (decyzja właściciela 2026-12-08): GTU jest zapisane przy pozycjach
(`DocumentLines.GtuCodeId`, jak w FA(3)), więc **wiersz części dostaje GTU tylko ze swoich pozycji**. Oznaczenia
całego dokumentu — `TP`, `TypDokumentu`, `DokumentZakupu`, procedury z opisów dokumentu (`TT_D` z `TRIANGULAR`) i z
mapy kategorii (`MR_T`, `MR_UZ`, `IMP`, `WSTO_EE`) — trafiają do **każdego** wiersza tej faktury. Procedury z pozycji
(`ProcedureCodeId`) — jak GTU, z pozycji części. Przy łączeniu części w pliku (§7.6) — suma oznaczeń części.

| Oznaczenie | Wiersz | Skąd program je bierze | Reguły MF |
|---|---|---|---|
| `NrKSeF` / `OFF` / `BFK` / `DI` | oba | jak wyżej; `OFF` (awaria KSeF, art. 106nf) tylko ręcznie | BFK — faktura poza KSeF (papierowa, dla konsumenta, sprzed obowiązku KSeF, awaria całkowita, także faktura zagraniczna przy WNT i imporcie usług — KIS j.w.); DI — dowód inny niż faktura oraz offline24 i niedostępność bez numeru |
| `GTU_01`–`GTU_13` | sprzedaż | kody GTU pozycji (`DocumentLines.GtuCodeId`); przy podziale według dat (§7.2) — tylko pozycje danej części (decyzja właściciela); dokument bez pozycji — brak, użytkownik dopisuje | „1” w wierszu, gdy wystąpi choć jedna pozycja (s. 19). **Nie stosuje się** przy `RO` i `WEW`, przy wierszu sprzedaży ze strony nabywcy (WNT, import towarów i usług, odwrotne obciążenie; s. 21) ani przy ulgi na złe długi (Q&A) — program ich tam nie dopisuje |
| `WSTO_EE`, `IED`, `TT_D`, `I_42`, `I_63`, `B_SPV`, `B_SPV_DOSTAWA`, `B_MPV_PROWIZJA` | sprzedaż | kody procedur pozycji (`DocumentLines.ProcedureCodeId`); `TT_D` także z opisu dokumentu `TRIANGULAR` (FA(3) `P_23`); `WSTO_EE` także z mapy kategorii (§7.8) | „1” dla całego dokumentu (s. 22) |
| `TT_WNT` | sprzedaż | tylko ręcznie — faktura od pierwszego dostawcy tego nie wskazuje | |
| `TP` | sprzedaż | opis `TP` dokumentu (dopisuje go `RelatedPartyMarker`, ADR-067) | nie przy powiązaniach wyłącznie ze Skarbem Państwa lub JST (s. 23) |
| `MR_T`, `MR_UZ` | sprzedaż | mapa kategorii (§7.5, §7.7) | |
| `TypDokumentu`: `RO`, `WEW` | sprzedaż | ustawienie rodzaju dokumentu `JpkProofCode` (§9 pkt 12) | RO — zbiorczy dowód z kas; WEW — dowód wewnętrzny |
| `TypDokumentu`: `FP` | sprzedaż | opis `FP` dokumentu (FA(3) `FP`) | niżej |
| `DokumentZakupu`: `VAT_RR`, `WEW` | zakup | ustawienie rodzaju dokumentu `JpkProofCode` | VAT_RR — faktura VAT RR i jej korekta |
| `DokumentZakupu`: `MK` | zakup | opis `CASH` dokumentu (FA(3) `P_16`, metoda kasowa dostawcy) | |
| `IMP` | zakup | mapa kategorii IM i IM_33A (§7.5) | także import rozliczany wg art. 33a (s. 42–43) |

**Faktura do paragonu (`FP`)** (art. 109 ust. 3d; broszura s. 18–19): wiersz ujmuje się w miesiącu **wystawienia**
faktury, niezależnie od daty sprzedaży — „Do ewidencji” podpowiada ten miesiąc zamiast reguły z §7.2. Kwoty wiersza
są w ewidencji, ale **nie wchodzą do sum kontrolnych ewidencji ani do deklaracji** (sprzedaż jest już w raporcie
z kasy). Na ekranie Rejestrów VAT taki wiersz ma wyróżnienie i nie liczy się w podsumowaniu kwot — ale **liczy się
w liczbie wierszy** (`LiczbaWierszySprzedazy` w pliku liczy wszystkie wiersze). W okresie 1.02–31.12.2026
`FP` obejmuje też faktury elektroniczne i papierowe wystawione przy użyciu kas (broszura s. 18).

Jedno oznaczenie `TypDokumentu` / `DokumentZakupu` na wiersz (XSD); gdy rodzaj dokumentu ma `JpkProofCode`, a dokument
ma opis `FP` albo `CASH`, pierwszeństwo ma opis dokumentu, a program ostrzega.

### 7.11. Ulga na złe długi (art. 89a i 89b)

**Prawo czy obowiązek** (ustawa t.j. Dz.U. 2026 poz. 1263):

| | Sprzedawca (wierzyciel), art. 89a | Kupujący (dłużnik), art. 89b |
|---|---|---|
| Brak zapłaty 90 dni od terminu płatności | **prawo** — „podatnik może skorygować podstawę opodatkowania oraz podatek należny” (ust. 1, 1a) | **obowiązek** — „dłużnik jest obowiązany do korekty odliczonej kwoty podatku” w okresie, w którym upłynął 90. dzień (ust. 1); nie, jeśli zapłacił do końca tego okresu (ust. 1a); przy zapłacie częściowej — od niezapłaconej części (ust. 2) |
| Zapłata (albo zbycie) po korekcie | **obowiązek** zwiększenia w okresie zapłaty (ust. 4) | **prawo** zwiększenia w okresie zapłaty (ust. 4) |

Warunki wierzyciela: w dniu poprzedzającym złożenie JPK jest czynnym podatnikiem VAT (ust. 2 pkt 3 lit. a); od końca
roku wystawienia faktury nie minęły 3 lata (ust. 2 pkt 5); do dnia złożenia JPK należność nie została uregulowana ani
zbyta (ust. 3). **Okres korekty wierzyciela jest jeden** — miesiąc (kwartał), w którym minął 90. dzień: KIS
0112-KDIL1-1.4012.147.2025.2.AR (5.06.2025) — „wierzyciel może dokonać korekty […] wyłącznie w rozliczeniu za okres,
w którym nieściągalność wierzytelności uznaje się za uprawdopodobnioną”, a prawo „(czy to »na bieżąco«, czy też
poprzez złożenie deklaracji korygującej) wygasa po trzech latach”. Spóźniona ulga = **korekta JPK za miesiąc
90. dnia**, nie wpis w bieżącym miesiącu. Sprzedaż na rzecz podmiotu innego niż czynny podatnik VAT (np. konsumenta) — tylko przy wyroku
skierowanym do egzekucji, wpisie do krajowego rejestru długów albo upadłości konsumenckiej (ust. 2a). Informacja
dla US — w deklaracji (ust. 5; `P_68`/`P_69`, część deklaracyjna — ADR-067 §5).

**Bez dokumentu wewnętrznego.** MF (Q&A JPK_VAT z deklaracją): do korekty z ulgi na złe długi „po stronie wierzyciela
i dłużnika nie stosuje się oznaczenia WEW”; „do ewidencji sprzedaży wprowadza się dane z faktury i kwoty ujemne lub
dodatnie w odpowiednich dla stawek pozycjach”; „nie stosuje się oznaczeń procedur i oznaczeń dokumentów”, ani GTU.
**Oznaczenie KSeF (`NrKSeF`/`BFK`/…) faktury pierwotnej jest natomiast obowiązkowe** (§7.10 pkt 3). Korekta to
**kolejny wiersz ewidencji tej samej faktury** w późniejszym miesiącu (§3.2 pkt 3), z rodzajem zdarzenia i
powiązaniem z wierszem zmniejszenia (§9 pkt 13):

| Korekta | Wiersz | Kwoty | Oznaczenia i daty |
|---|---|---|---|
| art. 89a ust. 1 — ulga | sprzedaży, ten sam rejestr co pierwotny | pola stawek `K_15`–`K_20` **na minus**, według stawek dokumentu | `KorektaPodstawyOpodt` (w `doc.VatRegisterMarkers`), `TerminPlatnosci` = `PaymentDueDate` — obowiązkowo (broszura s. 26, przykład 9) |
| art. 89a ust. 4 — zapłata po uldze | sprzedaży | te same pola **na plus** (zapłacona część) | `KorektaPodstawyOpodt`, `DataZaplaty` = `PaidDate` — obowiązkowo (przykład 10) |
| art. 89b ust. 1 — korekta dłużnika | zakupu, ten sam rejestr co pierwotny | `K_46` = odliczony VAT **na minus** | bez oznaczeń (broszura s. 45–46) |
| art. 89b ust. 4 — zapłata po korekcie | zakupu | `K_47` = VAT **na plus** (zapłacona część) | bez oznaczeń |

Działania w programie (prawo `EditDocuments`, audyt jak każdy wiersz, §7.1):

- przy fakturze sprzedaży: **„Ulga na złe długi”** i **„Zapłata po uldze”**; przy fakturze zakupu: **„Korekta
  niezapłaconego zakupu”** i **„Zapłata po korekcie”**;
- okno pyta o miesiąc, termin płatności (podpowiedź z dokumentu), datę zapłaty (przy zwiększeniu) i **kwotę
  niezapłaconą albo zapłaconą** — domyślnie całe brutto; program rozkłada ją na stawki proporcjonalnie do brutto
  stopki, zaokrąglenie do grosza, różnica groszowa w ostatniej stawce (jak §7.2); kwoty do poprawienia ręcznie;
- miesiąc podpowiadany: zmniejszenie wierzyciela i korekta dłużnika — miesiąc 90. dnia (dla wierzyciela jedyny
  właściwy; wcześniejszy niż bieżący oznacza korektę JPK za tamten miesiąc); zwiększenie — miesiąc zapłaty;
- rozkład kwoty na stawki to **podpowiedź**; gdy wiadomo, której części transakcji dotyczy zapłata, użytkownik
  wpisuje kwoty stawek sam;
- podstawą wyliczenia są wiersze ewidencji dokumentu (to, co faktycznie ujęto i odliczono), nie sama stopka — przy
  zakupie z odliczeniem 50% korekta dotyczy odliczonej połowy;
- kolejna ulga tej samej faktury obejmuje najwyżej kwotę, której nie objęły wcześniejsze (przegląd `98c977d`, R06,
  2026-12-24). Bez podanej kwoty program proponuje resztę. Zapłata po uldze nie odnawia limitu, bo zapłaconej części nie
  zalicza się do ulgi drugi raz. Limit sprawdza też serwer przy zapisie i przy poprawce wiersza (409
  `vat_bad_debt_exceeded`), regułę ma wyłącznie `VatBadDebtCalculator.Exceeded`;
- wierszy, z których wynika podstawa ulgi, nie zmienia się ani nie wycofuje tak, żeby ujęta ulga przekroczyła kwotę faktury
  (409 `vat_bad_debt_basis`, `VatBadDebtCalculator.BasisProblem`) — najpierw trzeba poprawić albo wycofać ulgę;
  import pliku JPK_V7 przestrzega tej samej reguły (`KeepRelief`, §14.5);
- **zwiększenie jest powiązane z wierszem zmniejszenia** (`RelatedEntryId`, §9 pkt 13) i ograniczone **pozostałą**
  kwotą: zmniejszenie 100 zł, zwiększenia 60 zł i 60 zł → drugie zwiększenie najwyżej 40 zł (program pokazuje
  przekroczenie 20 zł). Saldo liczy się według stawek;
- **kilka terminów płatności (raty)** — każda rata ma własny 90. dzień i własne zmniejszenie; faktura nie znika
  z listy po pierwszej częściowej korekcie, dopóki zostały raty bez korekty;
- **korekta dłużnika (`K_46`) tylko dla faktur krajowych** z VAT odliczonym od sprzedawcy (art. 89b ust. 1: „dostawę
  towarów lub świadczenie usług na terytorium kraju”) — nie dla WNT, importu usług ani odwrotnego obciążenia, gdzie
  podatek rozlicza nabywca; lista ich nie pokazuje;
- wiersze korekt **nie wpływają na listę „ujęte częściowo”** (§7.1), nie dostają GTU, procedur ani oznaczeń dowodu,
  dostają oznaczenie KSeF faktury pierwotnej (§7.10); w pliku JPK nigdy nie łączą się z innymi wierszami (§7.6).

**Lista podpowiedzi** (decyzja właściciela 2026-12-08: „lista wystarczy, rozrachunki dodamy niebawem, ale nie każdy
musi z tego modułu korzystać”): na ekranie Rejestrów VAT, dla wybranego miesiąca — faktury, którym w tym miesiącu
mija 90. dzień od terminu płatności (termin z płatności dokumentu, ADR-049), bez wiersza korekty:

- **zakup** — lista **obowiązkowych** korekt (przypomnienie), z pominięciem dokumentów spoza ewidencji i z rejestrów
  bez odliczenia;
- **sprzedaż** — lista **możliwych** ulg; także faktury, którym 90. dzień minął wcześniej, dopóki nie minęły 3 lata
  od końca roku wystawienia — z podpowiedzią **korekty JPK za miesiąc 90. dnia** (KIS j.w.; §11 pkt 14), nie wpisu
  w wybranym miesiącu;
- program **nie wie, czy faktura została zapłacona** — na liście są też faktury zapłacone; użytkownik zaznacza
  niezapłacone i z listy tworzy korekty (także dla wielu naraz). Faktura bez terminu płatności na listę nie trafia —
  korektę można zrobić ręcznie z dokumentu.

Gdy powstanie moduł rozrachunków, lista **może** korzystać z jego danych o zapłatach, ale **musi działać także bez
niego** — firma nie musi prowadzić rozrachunków w Vatowcu.

### 7.12. Faktury korygujące

Zwykła faktura korygująca (FA(3) `RodzajFaktury` KOR i pochodne, ADR-049) trafia do ewidencji jako **kolejny wiersz**
— korekty, nie poprawka wiersza faktury pierwotnej. Dokument korygujący ma własne „Do ewidencji”.

**Kwoty** — skutek korekty, nie suma pozycji:

- pozycje (MF, Podręcznik KSeF 2.0 cz. II, §2.13.4): FA(3) dopuszcza trzy sposoby — wiersze „stan przed” i „stan po”
  (`StanPrzed`, w Vatowcu `DocumentLines.IsBeforeCorrection`: „wartość wiersza oznaczonego znacznikiem StanPrzed
  przyjmuje znak przeciwny”), wiersz z samą różnicą i wiersz pierwotny ze znakiem ujemnym. Program sumuje pozycje,
  biorąc „stan przed” ze znakiem przeciwnym: „przed” 100 zł i „po” 80 zł → −20 zł, nie 180 zł;
- stopka (§2.13.2): pola `P_13_x`/`P_14_x` faktury korygującej „wypełniane są przez różnicę w stosunku do kwoty
  zawartej w fakturze pierwotnej” — dokument bez pozycji bierze różnice wprost ze stopki;
- kwoty mogą być ujemne; kategoria i stawka jak w mapie (§7.5); waluta według kursu korekty (§7.2), a wybór kursu
  właściwego dla korekty (art. 31a) należy do wystawcy albo użytkownika.

**Podpowiedź miesiąca** (ustawa t.j. Dz.U. 2026 poz. 1263):

| Korekta | Miesiąc | Przepis |
|---|---|---|
| sprzedaż, zmniejszenie | miesiąc **wystawienia korekty w KSeF** (faktura ustrukturyzowana); korekta poza KSeF — miesiąc, w którym **sprzedawca otrzymał potwierdzenie**, że nabywca otrzymał korektę (podaje użytkownik; np. nabywca otrzymał 30.11, sprzedawca potwierdzenie 2.12 → grudzień), z wyłączeniami z ust. 15 (m.in. eksport, WDT, sprzedaż opodatkowana poza krajem, media i telekomunikacja — bez warunku potwierdzenia); offline24, awaria i niedostępność udostępnione nabywcy w KSeF — miesiąc przesłania do KSeF (ust. 13c); udostępnione inaczej (ust. 13b) — przypadek rozstrzyga **ręcznie** użytkownik | art. 29a ust. 13, 13a–13c, 15 |
| sprzedaż, zwiększenie | miesiąc, w którym **zaistniała przyczyna** — gdy przyczyna istniała przy sprzedaży (np. błąd ceny), **okres VAT korygowanej sprzedaży** (okres obowiązku podatkowego, nie miesiąc wystawienia faktury pierwotnej — N-02; korekta JPK za tamten okres); gdy powstała później — jej miesiąc. Program nie zna przyczyny: pyta użytkownika; podpowiedź niżej | art. 29a ust. 17 |
| zakup krajowy, zmniejszenie | **obowiązkowo** miesiąc **otrzymania** korekty (KSeF — nadanie numeru, data polska, jak §7.3); jeśli odliczenie z faktury pierwotnej było później — miesiąc tego odliczenia | art. 86 ust. 19a |
| zakup, zwiększenie | jak zwykłe odliczenie (§7.3) | art. 86 ust. 10, 10b, 11 |
| WNT, zmniejszenie | **oba skutki** (należny i naliczony) w miesiącu, w którym **zaistniała przyczyna obniżenia** (podaje użytkownik) — nie w miesiącu otrzymania korekty; reguła ma pierwszeństwo przed wierszem „zakup krajowy, zmniejszenie” | art. 30a ust. 1a, art. 86 ust. 19c |
| import usług i nabycie z art. 17 ust. 1 pkt 5, zmniejszenie | **oba skutki** w miesiącu, w którym zaistniała przyczyna obniżenia (podaje użytkownik) | art. 29a ust. 15a, art. 86 ust. 19c |

Poprawki po przeglądzie (N-02–N-04): zmniejszenie podatku naliczonego przy WNT, imporcie usług i nabyciach z art. 17
ust. 1 pkt 5 następuje w okresie korekty podstawy (art. 86 ust. 19c: „w rozliczeniu za okres rozliczeniowy,
w którym dokonał korekty podstawy opodatkowania”), więc krajowa reguła otrzymania korekty (ust. 19a) do nich nie
pasuje. Reguły nie obejmują automatycznie importu towarów — jego korekty wynikają z dokumentów celnych (decyzja,
korekta zgłoszenia) i miesiąc wybiera użytkownik.

**Podpowiedź okresu korekty zwiększającej z przyczyną pierwotną** — z powiązania dokumentów (`doc.DocumentRelations`,
ADR-049): skutek korekty wskazany przez wystawcę w FA(3) (`TypKorekty`, w Vatowcu `CorrectionEffect`: 1 — „w dacie
ujęcia faktury pierwotnej”, 2 — „w dacie wystawienia faktury korygującej”, 3 — „w dacie innej”) i — przy korekcie zbiorczej — okres
opustu albo obniżki (`OkresFaKorygowanej`, `CorrectedPeriod`; tekst, program pokazuje go do wglądu). Przy skutku 1 program podpowiada **okresy wierszy ewidencji
faktury pierwotnej** (gdy jest w Vatowcu i ma wiersze), a nie miesiąc jej wystawienia; gdy faktura pierwotna była
podzielona na kilka okresów albo korekta obejmuje kilka faktur (zbiorcza) — **kilka wierszy korekty**, po jednym na
okres, z kwotami przypisanymi według pozycji (jak §7.2). Okres zapisany w ewidencji to też tylko podpowiedź — jeśli
pierwotny wpis był błędny, użytkownik wybiera właściwy okres. Bez powiązania z fakturą pierwotną — wybór ręczny,
bez podpowiedzi „miesiąca wystawienia” jako właściwego okresu VAT.

Zmniejszenie odliczenia u nabywcy **nie jest dobrowolnym późniejszym odliczeniem** — program nie stosuje do niego
okna z §7.3 i ostrzega, gdy użytkownik wybiera inny miesiąc niż podpowiedziany. Oznaczenia: GTU i procedury z pozycji
korekty jak dla faktury (§7.10), oznaczenie KSeF — samej korekty. Wiersze korekt nie liczą się do kompletności
faktury pierwotnej (§7.1) i nie łączą się w pliku z innymi wierszami (§7.6). Korekty z art. 89a/89b — §7.11.

### 7.13. Źródłem kwot jest stopka VAT (właściciel 2026-12-23)

„Dane do ewidencji mają pochodzić ze stopki VAT, dane z pozycji jeżeli trzeba rozbić, ale suma pozycji nie może być różna od stopki.”

Zgłoszony przypadek: faktura „od brutto” — pozycja ma tylko kwotę brutto (FA(3) `P_9B`/`P_11A`), a stopka netto i VAT. Program sumował
pozycje, brak netto liczył jako 0 zł i wstrzymywał wpis. Zasady:

| Sytuacja | Kwoty wiersza ewidencji |
|---|---|
| cały dokument w jednym wpisie (zakup, korekta, sprzedaż z jedną datą) | ze stopki, każda grupa (kategoria i stawka) osobno; różnica pozycji większa niż zaokrąglenia jest tylko informacją |
| podział na daty | z pozycji; różnicę zaokrągleń (netto i VAT) dostaje ostatnia data, więc suma części równa się stopce; większa różnica wstrzymuje wpis |
| grupa stopki, której nie ma w pozycjach | jeden wpis — wchodzi ze stopki; podział na daty — wpis wstrzymany |
| grupa pozycji, której nie ma w stopce | z pozycji (jak dotąd); gdy stopka ma zarazem kwoty w innej grupie — sprzeczność, wpis wstrzymany |

Kwoty, których pozycja nie podaje, liczy wyłącznie `DocumentLineAmounts`: od brutto VAT = brutto × stawka / (100 + stawka), od netto
VAT = netto × stawka. Bez stawki podatku nie zgaduje. Dokument się nie zmienia. Z tych samych kwot korzystają księga i ewidencja
przychodów (`LedgerLines`): wcześniej koszt z pozycji „od brutto” obejmował także odliczony VAT, a pozycja z samym netto pomijała
VAT nieodliczony. Koszt z VAT wchodzi więc do księgi po ujęciu dokumentu w ewidencji VAT, jak przy pozycjach z podanym VAT.

## 8. Ekrany

- **Jedna pozycja menu: DOKUMENTY → „Rejestry VAT”** (decyzja właściciela 2026-12-08, zamiast dwóch pozycji „Ewidencja VAT
  sprzedaży” i „Ewidencja VAT zakupu”). Na ekranie wybór rejestru ze słownika `ref.VatRegisters`. Propozycja: na
  liście wyboru także „Cała sprzedaż” i „Cały zakup” (wszystkie rejestry danego rodzaju — to, co trafi do JPK);
  rejestry sprzedaży i zakupu nie mieszają się w jednym widoku, bo ich pola K są różne. Wybór zapamiętany lokalnie.
- Wspólna tabela (ADR-057) z podziałem na miesiące (`TablePeriod`), sortowaniem i autofiltrem po stronie serwera.
  Kolumny: dokument (numer, daty, kontrahent na dzień dokumentu), rejestr, miesiąc, kwoty pól K, oznaczenia.
- Pod tabelą sumy pól K **całego wyniku filtrowania** (liczone przez serwer, nie z doczytanej porcji 100 wierszy);
  z nich powstanie później część deklaracyjna JPK. Widok „Cały zakup” / „Cała sprzedaż” ma przełącznik: wszystkie
  wiersze albo tylko te, które trafią do pliku (bez rejestrów 0%, `OutsideJpk`, FP w sumach).
- **Liczba porządkowa (Lp.)** — uwaga właściciela 2026-12-08: pozycja 1458 na ekranie ma być pozycją 1458 w pliku
  JPK, a kolejność w ramach jednego dnia nie może się zmieniać. Po przeglądzie (S-03) trzy różne numery:
  **numer w widoku** (zależy od filtra i sortowania użytkownika — to nie jest Lp.), **Lp. JPK robocza** (kolumna
  „Lp. JPK”, liczona stałym kluczem dla całej sprzedaży/zakupu miesiąca — przy łączeniu części kilka wierszy ma tę
  samą) i **Lp. w konkretnej wersji pliku** (zapisana przy pliku, niżej). Obietnica „1458 = 1458” dotyczy kolumny
  „Lp. JPK” i pliku z tej samej wersji danych.
  - **Kolejność jest jednoznaczna:** program sortuje zawsze według tego samego klucza zakończonego `Id` wiersza
    ewidencji (niezmienny, nadawany przy wpisie). Te same dane dają zawsze tę samą kolejność, także w ramach dnia.
  - **Lp. JPK** liczy się w całej sprzedaży albo całym zakupie miesiąca (wszystkie rejestry danego rodzaju, bez
    rejestrów 0%), tak jak `LpSprzedazy` / `LpZakupu` w pliku. W widoku „Cała sprzedaż” / „Cały zakup” jest to
    zwykłe Lp.; w widoku jednego rejestru kolumna „Lp. JPK” pokazuje miejsce wiersza w pliku (obok Lp. w rejestrze).
  - **Do wytworzenia pliku Lp. jest liczona**, więc dopisanie dokumentu z wcześniejszą datą przesuwa numery
    kolejnych wierszy — przed wysłaniem to pożądane.
  - **Przy wytworzeniu pliku JPK Lp. jest zapisywana przy pliku**, nie w jednej kolumnie wiersza: plik może mieć
    korekty, a jeden wiersz pliku może powstać z kilku wierszy ewidencji (§7.6). Docelowo pakiet JPK z wierszami
    pakietu (wiele wierszy ewidencji → jeden wiersz pliku z jego Lp.), zgodnie z SPECYFIKACJA §8 o zamrożeniu danych
    `JpkPackage` — projekt przy etapie generatora (§10). Kolumna `LineNumber` zostaje dla importu ADR-051 (numer
    `LpSprzedazy`/`LpZakupu` z importowanego pliku); ekran pokazuje ją dla miesięcy z importu. Do czasu generatora
    obowiązuje Lp. JPK robocza.
  - **Klucz sortowania** (decyzja właściciela 2026-12-08): sprzedaż — data sprzedaży, bez niej data wystawienia;
    zakup — data wpływu, bez niej data wystawienia; na końcu zawsze `Id` wiersza ewidencji. Daty klucza to **daty
    zapisane w wierszu** (`SaleDate`, `IssueDate`, `ReceivedDate`, §9 pkt 13), nie bieżące daty dokumentu — zmiana daty
    wpływu w dokumencie nie przesuwa Lp. JPK, dopóki użytkownik nie pobierze dat z dokumentu (N-11). Numer dowodu
    i dane kontrahenta do pliku pochodzą z bieżącego dokumentu (z kartoteki na dzień dokumentu, ADR-050) aż do
    zamrożenia w pakiecie JPK (§10).
  - Zgodność z MF (§11 pkt 8): Lp. to kolejne liczby naturalne od 1 w pliku; plik JPK_V7K zawiera ewidencję
    **jednego miesiąca** (deklaracja w pliku za trzeci miesiąc obejmuje kwartał), więc Lp. JPK liczy się od 1
    w każdym miesiącu — dla V7M i V7K tak samo. MF nie wymaga żadnej kolejności wierszy; nasza jest wyborem
    właściciela.
- Formularz dokumentu: istniejąca zakładka „Rejestr VAT” (dziś tylko do odczytu) dostaje działania z §7.1.
- Edycja w komórkach tabeli ewidencji (zasada właściciela z 2026-12-05) — miesiąc, rejestr, kwoty. Zmiana rejestru
  w komórce pyta „zachować kwoty” albo „przeliczyć” (§4).

## 9. Baza (propozycja migracji firmy)

1. Nowa tabela `ref.VatRegisters` (§4) z czterema rejestrami startowymi.
2. `doc.VatRegisterEntries`: nowa kolumna `VatRegisterId` (FK do `ref.VatRegisters`, bez kaskad). Istniejące
   wiersze z importów dostają według kolumny `Register` rejestr `SPRZEDAZ` albo `ZAKUP`; potem kolumna wymagana. Kolumna `Register`
   (`Sale`/`Purchase`) zostaje — API pilnuje zgodności z rodzajem rejestru.
3. `doc.VatRegisterEntries`: kolumna `SaleDate` (`date`, opcjonalna w schemacie) — data sprzedaży wiersza,
   **zapisywana zawsze przy wpisie** (data części albo data z dokumentu w chwili wpisu; §3.1, §7.2); trafia do
   `DataSprzedazy` w JPK (pomijana w XML tylko przy budowie pliku, gdy równa dacie wystawienia). Wiersze z importu
   dostają datę z importowanego pliku.
4. `ref.DocumentKinds`: `DefaultSaleVatRegisterId`, `DefaultPurchaseVatRegisterId` (FK, opcjonalne).
5. Bez CHECK zgodności kwot wiersza ze stopką (dokument jak wystawiony, ADR-049).
6. Nowa tabela `core.VatDeductionProportions` (§6.2), pusta; kolumny `ApplyProportion` i `ReduceNetAmount`
   w `ref.VatRegisters`.
7. `core.CompanyProfile.JpkMergeEntryParts` (`bit`, domyślnie 1) — łączenie części dokumentu w pliku JPK (§7.6).
   Odczyty profilu w usłudze Operations wybierają tylko znane kolumny (AGENTS.md, ADR-067) — nowa kolumna ich nie
   dotyczy.
8. Nowa tabela `doc.VatRegisterEntryLines` — które pozycje dokumentu tworzą wiersz ewidencji (§7.2): `Id`,
   `EntryId` (FK do `doc.VatRegisterEntries`), `LineNumber` (`int`, opcjonalny — numer pozycji w dokumencie,
   `NrWierszaFa`), `Ordinal` (`int`, miejsce pozycji w dokumencie w chwili wpisu)
   i **kopia pozycji z chwili wpisu**: `LineUid`, `Name` (skrót), `NetAmount`, `VatAmount`, `VatCategoryId`,
   `VatRateId`, `IsBeforeCorrection`, a także **użyty kurs** — `ExchangeRate` (`decimal(18,6)`), `ExchangeRateSource`
   (`varchar(16)`: `Line` — kurs pozycji, `Document` — kurs dokumentu, `Manual`) — i wyliczone `NetAmountPln`,
   `VatAmountPln` (`DocumentLines` nie ma kwot w złotych; N-01). **Bez FK do `doc.DocumentLines`**: zapis dokumentu i importy
   aktualizujące (KSeF, FakturaXL) usuwają i tworzą pozycje od nowa z nowymi `Id` (`DocumentEndpoints.DeleteChildren`),
   więc FK zablokowałby każdą edycję dokumentu z ewidencją, a kaskada skasowałaby przypisania.
   **Dopasowanie do bieżącej pozycji** (poprawka po przeglądzie N-10: `LineNumber` i `LineUid` są w dokumencie
   opcjonalne i nieunikalne, API przyjmuje pozycje bez nich): przypisanie zapisuje dodatkowo `Ordinal` (`int`,
   kolejne miejsce pozycji w dokumencie w chwili wpisu, liczone od 1 według kolejności zapisu). Program dopasowuje
   pozycję kolejno po `LineUid`, po `LineNumber`, po `Ordinal` — **każdym kluczem tylko wtedy, gdy w obu wersjach
   jest jednoznaczny** (występuje dokładnie raz), i potwierdza dopasowanie zgodnością kopii (kategoria, stawka,
   kwoty). Gdy żaden klucz nie daje jednoznacznej i zgodnej pozycji — przypisanie ma stan **„nie dopasowano”**:
   ekran pokazuje **„ewidencja różni się od dokumentu”**, przypisanie i kwoty wiersza zostają, a użytkownik
   wskazuje pozycję albo przelicza wiersz. Zapis dokumentu nigdy nie kończy się błędem z tego powodu; numeracji
   oryginalnej faktury program nie poprawia. Kontrola „pozycja najwyżej raz w danym rodzaju rejestru” (pod blokadą
   dokumentu, §7.1) obejmuje tylko przypisania dopasowane; pozycja, której żadne przypisanie nie wskazuje
   jednoznacznie, liczy się jako nieujęta. Wiersze bez
   przypisanych pozycji (dokument bez pozycji, ręczny podział, import) — bez wpisów w tej tabeli. Usunięcie dokumentu
   z wierszami ewidencji — odmowa z komunikatem (najpierw „Wycofaj z ewidencji”).
9. `ref.VatFaMappings`: kolumny `NetSubsetField`, `BuyerNetField` i `BuyerVatField` (`varchar(32)`, opcjonalne),
   `OutsideJpk` (`bit`, domyślnie 0) oraz wiersze startowe z wersją wzoru `JPK_V7(3)` (§7.5), w tym marża
   z oznaczeniami `MR_T`/`MR_UZ` w `AnnotationField` oraz OSS i TAXI z `OutsideJpk` = 1. Istniejące wiersze FA(3)
   bez zmian.
10. `ref.VatCategories`: dwie nowe pozycje startowe — `IM_SERV_EU` „Import usług od podatnika VAT z UE (art. 28b)”
    (`K_29`/`K_30`; poprawione po przeglądzie P-01 — wcześniej `IM_SERV_OTHER` „poza art. 28b”, błędnie) i `IM_33A`
    „Import towarów rozliczany w deklaracji (art. 33a)” (decyzja właściciela 2026-12-08); istniejąca `IM_SERV` dostaje
    nazwę „Import usług (pozostały)” i mapę `K_27`/`K_28`. Bez wierszy mapy FA(3) (jak WNT, IM — to zakupy
    dokumentowane fakturą zagraniczną albo dokumentem celnym). **Migracja nie przyjmuje znaczenia po samym kodzie**:
    nową kategorię dodaje tylko, gdy kodu nie ma; wiersze mapy `JPK_V7(3)` dopina tylko do kategorii startowych
    (po `Id` z danych startowych ADR-049, z niezmienionym kodem). Kategorie użytkownika i ich mapy zostają bez zmian
    — bez mapy JPK program ostrzega przy „Do ewidencji” (§7.5).
11. `ref.VatRegisters.MarginPurchases` (`bit`, domyślnie 0) — rejestr zakupów do procedury marży (§7.7); bez
    rejestru startowego.
12. `ref.DocumentKinds`: `JpkProofCode` (`varchar(8)`, opcjonalna — `RO`, `WEW` dla sprzedaży; `VAT_RR`, `WEW` dla
    zakupu) i `JpkNoKsefMarker` (`varchar(8)`, opcjonalna — `BFK` albo `DI`), §7.10. Dane startowe: rodzaje faktur —
    `BFK`, pozostałe — puste (do uzupełnienia przez użytkownika). Oznaczenia wiersza — istniejąca
    `doc.VatRegisterMarkers`, bez zmian schematu.
13. `doc.VatRegisterEntries` — **sposób wyliczenia wiersza** (T-03; zmiana rejestru, słownika ani dokumentu nie
    zmienia znaczenia zapisanego wiersza): `EventKind` (`varchar(16)`: `Regular`, `Correction`, `BadDebt`,
    `BadDebtPaid`, `DebtorCorr`, `DebtorPaid`, `Imported` — wiersz z importu, którego rodzaju nie da się
    ustalić, §9 „klasyfikacja”), `RelatedEntryId` (`int`, FK do wiersza ewidencji, bez kaskad —
    zwiększenie wskazuje zmniejszenie z §7.11), `ExportToJpk` (`bit`) i `ExclusionReason` (`varchar(16)`:
    `NoDeduction`, `OutsideJpk`, `Manual`), `DeductionPercent` (`decimal(5,2)`), `ProportionYear` (`smallint`),
    `ProportionPercent` (`decimal(5,2)`), `ReduceNetAmount` (`bit`), `ExchangeRate` (`decimal(18,6)`, tylko gdy
    jeden kurs dla całego wiersza — §7.2), `KsefMarker` (`varchar(64)`, oznaczenie KSeF zapisane przy złożeniu
    ewidencji, §7.10), `IssueDate` i `ReceivedDate` (`date`, daty dokumentu z chwili wpisu — `DataWystawienia`/
    `DataZakupu` i `DataWplywu` w JPK oraz klucz kolejności, §8), `ManualChangedAtUtc`
    (`datetimeoffset`, kiedy wiersz poprawiono ręcznie — także wiersz z importu, §9 „konflikt”). Bez kopiowania
    całego dokumentu do wiersza. Przeliczenie wiersza to jawna operacja z audytem. Objęta część stopki (§7.1) —
    nowa tabela `doc.VatRegisterEntryBases` (`EntryId`, `VatCategoryId`, `VatRateId`, `NetAmount`, `VatAmount`
    w walucie dokumentu, przed ograniczeniem odliczenia), zamiast jednej kolumny `BaseGross` z pierwszej wersji
    propozycji (N-06); brak wpisów = „nie ustalono”.
14. `doc.VatRegisterEntries`: `MarginPurchaseValue` (`decimal(18,2)`) i `MarginNote` (`nvarchar(500)`) — wartość
    nabycia i opis kalkulacji marży (§7.7); powiązanie z dokumentami zakupu — tabela `doc.VatRegisterEntryMarginSources`
    (`EntryId`, `DocumentId`, `Amount`), bez kaskad, opcjonalnie.
15. `doc.VatRegisterAmounts.Field`: **`varchar(16)` → `varchar(32)`** (T-02) — `SprzedazVAT_Marza` ma 17 znaków
    i dziś się nie mieści; kontrakty API i walidacja bez obcinania kodów. Ograniczenie istnieje już w imporcie
    ADR-051 — test importu i odczytu marży na SQL.
16. Nowa tabela `doc.VatRegisterCoverage` — decyzja „rozpatrzono w całości” (§7.1): `DocumentId` (FK do
    `doc.Documents`, bez kaskad), `Register` (`Sale`/`Purchase`), `Note` (`nvarchar(500)`), kolumny techniczne
    i `RowVersion`; unikalność (`DocumentId`, `Register`); zapis i wycofanie decyzji z audytem jak wiersz ewidencji.

**Import JPK (ADR-051)** zapisuje wiersze do rejestrów `SPRZEDAZ` i `ZAKUP` — plik JPK nie mówi, który zakup był
samochodowy; kwoty z pliku przyjmuje bez przeliczania. Ponowny import okresu nadal zastępuje tylko
wiersze poprzedniego importu (`ImportId`), a wierszy wpisanych ręcznie nie rusza.

**Konflikt przy ponownym imporcie** (decyzja właściciela 2026-12-08: „zgłosić konflikt użytkownikowi — niech
zdecyduje”). Konfliktem jest dokument, który w importowanym okresie i rejestrze tego samego rodzaju ma wiersz
wpisany ręcznie, a plik też zawiera dla niego wiersz. Za wpisany ręcznie uznajemy także wiersz z importu poprawiony
później ręcznie (jak zasada „poprawiony ręcznie” przy FakturaXL i KSeF, ADR-053/055). Podgląd importu pokazuje listę
konfliktów, a użytkownik przy każdym (albo zbiorczo) wybiera: **zostaw wiersz z Vatowca** (wiersz z pliku pominięty)
albo **zastąp wierszem z pliku**. Bez decyzji import się nie wykonuje.

Mechanika (T-04 — dziś `VatRegisterImporter` usuwa **wszystkie** wiersze poprzedniego `ImportId`, więc sam podgląd
konfliktu nie chroni wiersza):

- „ręczny” = `ImportId` puste albo `ManualChangedAtUtc` wypełnione (§9 pkt 13; ustawiane przy każdej ręcznej zmianie
  kwoty, oznaczenia, miesiąca albo rejestru wiersza z importu);
- „zostaw wiersz z Vatowca” **odłącza** wiersz od importu (`ImportId` = NULL) przed usunięciem wierszy poprzedniego
  importu, więc nie trafia do usuwanego zbioru;
- decyzje z podglądu niosą wersje (`RowVersion`) wierszy; transakcja importu sprawdza je ponownie i przy zmianie
  w międzyczasie odrzuca import z prośbą o nowy podgląd — nie stosuje decyzji z nieaktualnego podglądu;
- **konflikt rozpatruje się według grupy**, nie pojedynczego wiersza (poprawka po przeglądzie N-08): grupa = dokument
  + okres + strona (sprzedaż albo zakup) + rodzaj zdarzenia. Wszystkie zwykłe wiersze (części) dokumentu w okresie
  to jedna grupa, bo plik — z Vatowca (łączenie części, §7.6) albo z innego programu — może mieć inny podział niż
  ewidencja: np. części 100 zł i 200 zł w Vatowcu, jeden wiersz 300 zł w pliku. Decyzja „zostaw” albo „zastąp”
  obejmuje całą grupę po obu stronach, a podgląd pokazuje sumy pól K obu wersji grupy i dokładnie, które wiersze
  zostaną usunięte, a które dodane — bez dublowania (400 zł) i bez pomijania kwot. Zgodność dat nie jest dowodem, że
  wiersze sobie odpowiadają. Korekty, ulgi i inne odrębne zdarzenia są osobnymi grupami — nie znikają przy
  zastąpieniu zwykłych wierszy;
- **powiązania z innych okresów** (N-09; zasada przyjęta przez właściciela 2026-12-08 — bez automatycznego
  przepinania): przed zatwierdzeniem planu program sprawdza w całej bazie firmy, czy
  usuwany wiersz nie jest wskazywany przez `RelatedEntryId` (np. zwiększenie po zapłacie w grudniu do zmniejszenia
  z listopada, który obejmuje ponowny import). Taki wiersz **nie jest zastępowany**: grupa zostaje w wersji z Vatowca
  (odłączona od importu), wiersz z pliku pominięty, a podgląd podaje powód i powiązany wiersz. Program nie usuwa ani
  nie przepina powiązanych wierszy z innych okresów; żeby przyjąć wersję z pliku, użytkownik najpierw wycofuje
  powiązane zwiększenie i ponawia import;
- **współbieżność**: transakcja importu zakłada blokadę ewidencji firmy (`sp_getapplock`, ten sam zasób co blokady
  wpisów dokumentu, §7.1) i pod nią sprawdza ponownie wersje wierszy z podglądu **oraz** brak nowych powiązań
  `RelatedEntryId` i nowych wierszy ręcznych w importowanym okresie dodanych po podglądzie — każda zmiana odrzuca
  import z prośbą o nowy podgląd.

Wdrożenie: migracja addytywna, istniejące wiersze zachowane. Ryzyka niezgodności danych: przypisanie rejestru
startowego wierszom importu (jednoznaczne po kolumnie `Register`); poszerzenie `Field` (bez utraty danych);
istniejące wiersze z importu dostają `EventKind` według klasyfikacji niżej (nie wszystkie `Regular` — N-07),
`ExportToJpk` = 1 i `SaleDate` = data sprzedaży
dokumentu w chwili migracji (najlepsze dostępne przybliżenie — dotychczasowy import nie zapisywał daty w wierszu);
kolejne importy zapisują `DataSprzedazy` każdego wiersza pliku w jego `SaleDate`, a `DataWystawienia`/`DataZakupu`
i `DataWplywu` w `IssueDate`/`ReceivedDate` (istniejące wiersze — daty dokumentu w chwili migracji); dopięcie map
tylko do kategorii startowych (pkt 10).

**Klasyfikacja wierszy z importu** (N-07) — przy migracji i przy każdym nowym imporcie, tylko z danych, które plik
JPK naprawdę zawiera (kwoty pól, oznaczenie `KorektaPodstawyOpodt`, `TerminPlatnosci`, `DataZaplaty`), bez zgadywania
po znaku kwoty albo rodzaju dokumentu:

| Wiersz pliku | `EventKind` |
|---|---|
| sprzedaż z `KorektaPodstawyOpodt` i `TerminPlatnosci`, bez `DataZaplaty` | `BadDebt` |
| sprzedaż z `KorektaPodstawyOpodt` i `DataZaplaty`, bez `TerminPlatnosci` | `BadDebtPaid` |
| zakup tylko z `K_46` | `DebtorCorr` |
| zakup tylko z `K_47` | `DebtorPaid` |
| bez `KorektaPodstawyOpodt` i bez `K_44`–`K_47` | `Regular` |
| pozostałe (np. `K_44`/`K_45` — korekty odliczenia, `K_46` razem z innymi kwotami, `KorektaPodstawyOpodt` z obiema datami albo bez dat) | `Imported` |

Wiersze `Imported` zostają osobnymi wierszami: nie łączą się z innymi (§7.6), nie liczą się do kompletności (§7.1)
i przy ponownym imporcie są osobną grupą (§9 „konflikt”). Wiersze `BadDebt`/`DebtorCorr` z importu nie mają
automatycznie powiązań `RelatedEntryId` — powiązanie (np. przy późniejszym zwiększeniu po zapłacie) wskazuje
użytkownik. Import nadal przenosi kwoty pliku bez zmian; klasyfikacja nie zmienia kwot ani oznaczeń.

## 10. Czego ten ADR nie obejmuje

- wyliczania podstawy i VAT od sumy marż za okres (§7.7 sposób 2) — na razie wpis ręczny na dowodzie wewnętrznym;
- ewidencji i deklaracji OSS/IOSS (art. 130c–130d, 138g–138h) oraz ewidencji ryczałtu taksówkowego i deklaracji
  VAT-12 (art. 114) — §7.8, §7.9;
- **korekt odliczenia — następny ADR** (decyzja właściciela 2026-12-08): korekta roczna proporcji (art. 91 ust. 1–6
  — dotyczy także zwykłych zakupów, nie tylko środków trwałych) oraz zmiana przeznaczenia (art. 90a — nieruchomość
  częściowo prywatna, 120 miesięcy; art. 90b — samochód 50%/100%, 60 miesięcy, a przy wartości początkowej do
  15 000 zł — 12 miesięcy (ust. 6); art. 91 ust. 7–7d — zmiana prawa do odliczenia: środki trwałe powyżej 15 000 zł
  5 lat, nieruchomości 10 lat, pozostałe towary i usługi według ust. 7b–7d, m.in. jednorazowo w okresie zmiany,
  z granicą 12 miesięcy z ust. 7c). Część scenariuszy potrzebuje ewidencji środków trwałych (VAT odliczony przy
  nabyciu, data oddania do użytkowania, okres korekty), ale nie wszystkie — następny ADR nie powinien sprowadzać ich
  do jednego modelu środków trwałych. Do tego czasu kwoty wpisuje się ręcznie w `K_44`/`K_45` na dowodzie `WEW`.
  Ulga na złe długi jest w §7.11, faktury korygujące w §7.12;
- automatycznej podpowiedzi miesiąca dla reguł szczególnych obowiązku podatkowego i odliczenia (zaliczki, usługi
  okresowe, WDT/WNT, własna metoda kasowa, dokumenty celne — §7.2, §7.3, §7.3a) — miesiąc wybiera użytkownik;
- modułu rozrachunków (zapłaty faktur) — lista z §7.11 działa bez niego;
- zatwierdzania dokumentów, zamykania okresów i blokady po wysłaniu JPK;
- części deklaracyjnej, generatora XML JPK, pakietów i rewizji plików z zapisaną Lp. (§8), podpisu i wysyłki
  (ADR-067 §5, kroki 3–4). Bez generatora etap ewidencji nie jest jeszcze kompletnym scenariuszem VAT/JPK
  w rozumieniu SPECYFIKACJA §2.2;
- wyliczania współczynnika z art. 90 z danych (na razie tylko ręczny wpis, §6) i korekty rocznej z art. 91
  (w JPK: zbiorczo w `K_44`/`K_45` jako dowód `WEW`, w pliku za pierwszy okres następnego roku; §11 pkt 7);
- prewspółczynnika z art. 86 ust. 2a (działalność gospodarcza i poza nią) — w razie potrzeby osobno;
- powiązania kategorii księgowych z rejestrami;
- podpowiadania dat pozycji przez asystenta AI na podstawie opisów pozycji (§7.2);
- KUP/NKUP (podatek dochodowy).

## 11. Sprawdzenie źródeł (2026-12-08)

Zgodnie z AGENTS.md §4 (nie zgadujemy przepisów). Źródła:

- **ustawa o VAT** — tekst jednolity Dz.U. 2026 poz. 1263 (stan na 26.08.2026, z ustawami KSeF 2023/1598,
  2024/1721, 2025/1203), https://eli.gov.pl/eli/DU/2026/1263/ogl/pol/pdf; późniejsze zmiany (Dz.U. 2026 poz. 1270
  i 1446) nie dotyczą art. 86, 86a, 90, 91 ani 106na–106nh;
- **rozporządzenie** Dz.U. 2019 poz. 1988 (API ELI Sejmu) z nowelizacjami, w tym Dz.U. 2024 poz. 13 (od 1.02.2026)
  w brzmieniu Dz.U. 2025 poz. 1800;
- **XSD** JPK_V7M(3) `crd.gov.pl/wzor/2025/12/19/14090` i JPK_V7K(3) `…/14089` (opisy elementów);
- **broszura MF** „Broszura informacyjna dot. struktury JPK_VAT z deklaracją [JPK_V7M(3), JPK_V7K(3)]”, styczeń 2026;
- **MF Q&A** „Pytania i odpowiedzi – JPK_VAT z deklaracją” (aktualizacja 2.12.2026) i dawne Q&A JPK_VAT;
- **MF** „Podręcznik KSeF 2.0 cz. II” (06.08.2026);
- **MF** „Objaśnienia podatkowe z 1 września 2021 r. — pakiet VAT e-commerce”
  (https://www.podatki.gov.pl/media/b0mptv5d/objasnienia-podatkowe-vat-e-commerce.pdf);
- **interpretacje KIS** (treść z publicznego API Eureki, `eureka.mf.gov.pl/api/public/v1/informacje/{id}`, odczyt
  2026-12-08): 0112-KDIL1-1.4012.147.2025.2.AR z 5.06.2025 (id 642982 — okres ulgi na złe długi),
  0114-KDIP4-1.4012.666.2025.2.SK z 21.01.2026 (id 677317 — 50% i proporcja), 0111-KDIB3-3.4012.181.2026.1.MAZ
  z 13.07.2026 (id 700467 — oznaczenia BFK/NrKSeF, także przy uldze). Interpretacje dotyczą stanów faktycznych
  wnioskodawców — tu jako potwierdzenie kierunku, nie ogólna reguła;
- **MF „Głos podatnika”** nr 114970 (28.12.2020, „Wyjaśnione”) — wpis połowy netto przy odliczeniu 50%;
- **przegląd Codexa** [ADR-069-raport-analizy.md](ADR-069-raport-analizy.md) (2026-12-08) — uwagi P-01…T-07, §13.

| Pkt | Pytanie | Wynik | Skutek w ADR |
|---|---|---|---|
| 1 | Aktualny tekst rozporządzenia | Obowiązuje, **bez tekstu jednolitego**; od lutego 2026 czytany razem z Dz.U. 2024 poz. 13 w brzmieniu Dz.U. 2025 poz. 1800 (oznaczenia OFF/BFK/DI itd.) | §2 |
| 2 | Terminy odliczenia | **Potwierdzone.** Najwcześniej: okres obowiązku podatkowego u sprzedawcy, nie wcześniej niż okres otrzymania faktury (art. 86 ust. 10, 10b pkt 1). Bieżąco: jeden z trzech następnych okresów, a przy rozliczeniu kwartalnym (art. 99 ust. 2 i 3) — jeden z dwóch następnych (ust. 11). Później tylko korekta deklaracji w ciągu 5 lat od początku roku powstania prawa (ust. 13; dla WNT i odwrotnego obciążenia — od końca roku, ust. 13a) | §7.3 |
| 3 | Data otrzymania faktury z KSeF | **Dzień przydzielenia numeru KSeF** (art. 106na ust. 3; tak samo offline24 — art. 106nda ust. 11). Wyjątki: nabywca z art. 106gb ust. 4 obsłużony poza KSeF i faktury poza KSeF — faktyczne otrzymanie; awaria z art. 106nf — faktyczne otrzymanie, nie później niż nadanie numeru | §7.3 |
| 4 | Netto `K_42` przy 50% | `K_43` — **tylko VAT do odliczenia** (XSD, § 11 ust. 1 pkt 1). Netto: ewidencja obejmuje dane „tylko w takim zakresie, w jakim przysługuje […] prawo do odliczenia” (załącznik cz. II pkt 6), co wskazuje na netto pomniejszone. Dla 50% z art. 86a: MF, Głos podatnika 114970 — „należy wprowadzić połowę kwoty netto, VAT i brutto” (odpowiedź do aplikacji e-mikrofirma, nie ogólna wykładnia). Dla proporcji z art. 90 — **brak wprost** | §4, §12 pkt 5 |
| 5 | Zakupy bez prawa do odliczenia w `ZakupWiersz` | **Nie wykazuje się ich** (załącznik cz. II pkt 6; MF: „nie podlegają również wykazaniu w JPK_VAT w części dotyczącej zakupów”) | §4 — rejestr 0% poza JPK potwierdzony |
| 6 | Faktura z obowiązkiem w kilku miesiącach | Ujęcie **według daty obowiązku podatkowego** (załącznik cz. II pkt 3 i 13) — każda część w swoim miesiącu. `DataSprzedazy` — jedna na wiersz; **jak ją wypełnić przy podziale — MF nie mówi**. Limitu liczby okresów brak; MF dopuszcza podział zakupu na okresy (marża turystyczna, Q&A pyt. 32) | §7.2, §7.4, §9 pkt 3, §12 pkt 6 |
| 7 | Współczynnik z art. 90 | Obrót z prawem do odliczenia / obrót całkowity, bez VAT, bez sprzedaży środków trwałych i transakcji pomocniczych (ust. 3, 5, 6, 9a); **wstępny z obrotu roku poprzedniego, zaokrąglony w górę** do pełnego procentu (ust. 4); obrót poprzedniego roku brak albo < 30 000 zł albo niereprezentatywny → **szacunkowy z zawiadomieniem US** (nie uzgodnieniem) do 25. dnia miesiąca następującego po miesiącu pierwszego zastosowania, nie później niż w dniu przesłania ewidencji (ust. 8, 9); powyżej 98% (nieodliczony VAT < 10 000 zł) → prawo przyjąć 100%, do 2% → prawo przyjąć 0% (ust. 10). **Proporcja roku powstania prawa do odliczenia**, niezależnie od terminu odliczenia (art. 86 ust. 14). Korekta roczna według ostatecznej — w deklaracji za pierwszy okres następnego roku (art. 91 ust. 1, 3), można jej nie robić przy różnicy ≤ 2 p.p. (ust. 1a, z warunkiem ust. 1b); w JPK zbiorczo `K_44`/`K_45`, dowód `WEW`. Łączenie z 50%: przepisu wprost brak, ale KIS 0114-KDIP4-1.4012.666.2025.2.SK (21.01.2026) uznała za prawidłowe stosowanie kolejno art. 86a ust. 1 i proporcji z art. 90 ust. 3; art. 90b ust. 5 też zakłada proporcję przy pojazdach | §6 |
| 8 | Lp. w JPK_V7K | Plik V7K zawiera ewidencję **jednego miesiąca**, Lp. od 1 w pliku; **kolejność wierszy nie ma znaczenia** („kwestia numeracji należy do decyzji podatnika”) | §8 |
| 9 | Marża — sprzedaż | `SprzedazVAT_Marza` = brutto; w polach stawki podstawa (marża − VAT, także ujemna) i VAT (przy ujemnej 0.00); oznaczenia `MR_T`/`MR_UZ`; marża jednostkowa w wierszu dokumentu albo suma marż za okres na dowodzie `WEW` (broszura s. 37, przykłady 11–12, s. 77–79). W deklaracji ujemnej podstawy nie uwzględnia się | §7.7 |
| 10 | Marża — zakup | Brutto w `ZakupVAT_Marza`, z danymi kontrahenta i numerem dowodu, w okresie obowiązku podatkowego sprzedaży (broszura s. 46, 78–80); bez odliczenia (art. 119 ust. 4, art. 120 ust. 17 i 19), więc bez `K_42`/`K_43` — wynika z przepisów i opisu pól; tabele przykładów w broszurze są obrazami, dosłownego zdania „K_42 puste” nie odczytano | §7.7 |
| 11 | OSS i IOSS | **Poza JPK_V7** (objaśnienia e-commerce s. 13, 26, 46; broszura s. 27; Q&A pyt. 10 o MOSS); osobna deklaracja i ewidencja (art. 130c, 130d, 138g, 138h). `WSTO_EE` — tylko sprzedaż na odległość rozliczana poza OSS (broszura s. 23–24). Wyjątek: brak dowodu dostarczenia → najpierw przesunięcie do następnego okresu, potem dostawa krajowa w JPK, później dowód → korekta (art. 22a ust. 7, 10, 11; objaśnienia s. 8) | §7.8 |
| 12 | Ryczałt taksówkowy | 4% (art. 146ef ust. 1 pkt 4 zamiast 3% z art. 114 ust. 1), bez odliczenia (art. 114 ust. 2), deklaracja VAT-12 (ust. 3); **JPK_V7 nie składa** (Q&A „Obowiązek JPK_VAT z deklaracją”, pyt. 1); brak pola w XSD JPK_V7M(3); stare Q&A JPK_VAT(3) z polami `K_17`/`K_18` nieaktualne. Przypadku mieszanego MF nie opisuje | §7.9 |
| 13 | Oznaczenia wiersza | Lista z XSD JPK_V7M(3); `GTU` i procedury „dla całego dokumentu”, GTU nie przy RO/WEW ani przy nabyciach z VAT należnym (broszura s. 19–22); `NrKSeF`/`OFF`/`BFK`/`DI` według stanu w dniu złożenia (s. 17–18, 42–43); `FP` w okresie wystawienia, poza sumami kontrolnymi (art. 109 ust. 3d, s. 18–19); `MPP` nie ma we wzorze (3) | §7.10 |
| 14 | Ulga na złe długi | Wierzyciel — **prawo** (art. 89a ust. 1), po zapłacie **obowiązek** zwiększenia (ust. 4); dłużnik — **obowiązek** korekty w okresie 90. dnia (art. 89b ust. 1, 1a), po zapłacie prawo (ust. 4). Ewidencja: dane faktury, kwoty na minus/plus według stawek, `KorektaPodstawyOpodt` z `TerminPlatnosci` albo `DataZaplaty`; dłużnik `K_46`/`K_47`; bez `WEW`, GTU i oznaczeń (broszura s. 26, 45–46, przykłady 9–10; Q&A JPK_VAT z deklaracją). Korekta wierzyciela „może nastąpić w rozliczeniu za okres”, w którym minęło 90 dni (ust. 3); po przegapieniu — **tylko korekta JPK za tamten okres** (KIS 0112-KDIL1-1.4012.147.2025.2.AR: „wyłącznie w rozliczeniu za okres, w którym nieściągalność wierzytelności uznaje się za uprawdopodobnioną”). Oznaczenie KSeF faktury pierwotnej obowiązkowe także w wierszach ulgi (KIS 0111-KDIB3-3.4012.181.2026.1.MAZ) | §7.11 |
| 15 | Import usług — `K_27` czy `K_29` | XSD JPK_V7M(3): `K_29` — import usług „nabywanych od podatników podatku od wartości dodanej, do których stosuje się art. 28b”; `K_27` — „z wyłączeniem” takich usług, czyli także art. 28b od usługodawcy spoza UE | §7.5, §9 pkt 10 |
| 16 | Faktury korygujące — okres | Sprzedaż: zmniejszenie w okresie wystawienia korekty ustrukturyzowanej (art. 29a ust. 13; poza KSeF ust. 13a — potwierdzenie otrzymuje **sprzedawca**, z wyłączeniami ust. 15; offline/awaria w KSeF ust. 13c, inaczej ust. 13b), zwiększenie w okresie zaistnienia przyczyny (ust. 17); import usług i art. 17 ust. 1 pkt 5 — okres przyczyny obniżenia (ust. 15a). WNT — okres przyczyny obniżenia (art. 30a ust. 1a); nabywca zmniejsza VAT naliczony w okresie korekty podstawy (art. 86 ust. 19c), nie według ust. 19a. Zakup: zmniejszenie **obowiązkowo** w okresie otrzymania korekty (art. 86 ust. 19a). Kwoty: stopka korekty zawiera różnice, `StanPrzed` ze znakiem przeciwnym (Podręcznik KSeF 2.0 cz. II §2.13.2, §2.13.4) | §7.12 |
| 17 | Odliczenie przy nabyciach z VAT należnym | Prawo zgodnie z art. 86 ust. 10, pod warunkiem ujęcia VAT należnego w deklaracji, w której trzeba go rozliczyć (ust. 10b pkt 2 lit. b, pkt 3); WNT — obowiązek z chwilą wystawienia faktury, najpóźniej 15. dnia następnego miesiąca (art. 20 ust. 5); metoda kasowa nabywcy — prawo po zapłacie (ust. 10e); import z uproszczeniem i decyzje — ust. 10d | §7.3, §7.3a |
| 18 | Oznaczenia KSeF a dowód odliczenia | Faktura zagraniczna przy WNT/imporcie usług — `BFK`; odliczenie z faktury wystawionej poza KSeF (PDF), którą wystawca później przesłał do KSeF — `BFK` zostaje w korektach JPK; nie dotyczy wizualizacji faktury wystawionej w KSeF (KIS 0111-KDIB3-3.4012.181.2026.1.MAZ, pyt. 1–2, stanowisko prawidłowe) | §7.10 |

Do potwierdzenia u eksperta podatkowego przed wdrożeniem (SPECYFIKACJA: gotowość produkcyjna wymaga weryfikacji
z ekspertem podatkowym): netto przy odliczeniu częściowym — oba warianty, zwłaszcza przy proporcji z art. 90
(pkt 4; ustawiane w rejestrze), kilka wierszy jednej faktury w jednym miesiącu — po jednym na datę sprzedaży, oraz
`DataSprzedazy` przy łączeniu części w pliku (pkt 6, §7.6; decyzje właściciela), GTU tylko z pozycji części przy
podziale faktury (§7.10, decyzja właściciela), taksówka na ryczałcie razem z inną działalnością rozliczaną w JPK_V7
(pkt 12). Z listy zdjęto po sprawdzeniu źródeł: łączenie 50% z proporcją (pkt 7) i spóźnioną ulgę na złe długi
(pkt 14).

## 12. Pytania otwarte do właściciela (pojedynczo)

1. ~~Menu~~ — **DOKUMENTY → Rejestry VAT** (2026-12-08, §8).
2. ~~Prawa~~ — **prawo edycji dokumentów** (`EditDocuments`), odczyt `ViewDocuments` (2026-12-08, §7.1).
3. ~~Import a wiersz ręczny~~ — **konflikt zgłaszany użytkownikowi, decyduje on** (2026-12-08, §9).
4. ~~Kolejność wierszy~~ — **rozstrzygnięte 2026-12-08** (§8): data sprzedaży / data wpływu, bez nich data
   wystawienia, na końcu `Id`.
5. ~~Netto przy odliczeniu częściowym~~ — **rozstrzygnięte 2026-12-08** (§4): ustawiane w rejestrze
   (`ReduceNetAmount`), domyślnie netto pomniejszone.
6. ~~`DataSprzedazy` części faktury~~ — **rozstrzygnięte 2026-12-08** (§7.2): osobny wiersz dla każdej daty
   sprzedaży, także w jednym miesiącu; łączenie w pliku JPK — ustawienie firmy (§7.6).
7. ~~Pozycje bez `P_6A`~~ — **rozstrzygnięte 2026-12-08** (§7.2): kolumna „Data do ewidencji” w oknie „Do
   ewidencji”, dokument bez zmian, przypisanie pozycji zapamiętuje ewidencja.
8. ~~Miejsce mapy pól K~~ — **rozstrzygnięte 2026-12-08** (§7.5): ten sam słownik `ref.VatFaMappings`, wersja
   wzoru `JPK_V7(3)`.
9. ~~Nowe kategorie VAT~~ — **rozstrzygnięte 2026-12-08** (§7.5, §9 pkt 10): dodać kategorię importu usług
   z drugą parą pól i `IM_33A` (`K_25`/`K_26`). **Poprawione po przeglądzie (P-01):** podział był odwrotny —
   `IM_SERV` (pozostały import usług) → `K_27`/`K_28`, nowa `IM_SERV_EU` (od podatnika VAT z UE, art. 28b) →
   `K_29`/`K_30`; `IM_SERV_OTHER` nie powstaje.
10. ~~RC~~ — **rozstrzygnięte 2026-12-08** (§7.5): sprzedawca `K_10`, nabywca `K_31`/`K_32` (MF, Q&A pyt. 20); mapa ma
    osobne pola strony sprzedawcy i nabywcy; inne przypadki odwrotnego obciążenia — osobne kategorie.
11. ~~Marża, OSS, ryczałt taksówkowy~~ — **opracowane według źródeł 2026-12-08** na polecenie właściciela („obsłuż
    je jak należy”; §7.7–§7.9, §11 pkt 9–12): marża w mapie z oznaczeniami i wyliczeniem z wartości nabycia,
    rejestr zakupów do marży; OSS i TAXI poza JPK_V7.
12. ~~Oznaczenia JPK~~ — **rozstrzygnięte 2026-12-08** (§7.10): zapisywane w wierszu przy „Do ewidencji”, jak kwoty,
    z informacją o różnicy i przyciskiem „Pobierz z dokumentu”; `NrKSeF`/`OFF`/`BFK`/`DI` liczone przy wytwarzaniu
    pliku, utrwalane dopiero przy złożeniu ewidencji (N-05).
13. ~~Ulga na złe długi~~ — **rozstrzygnięte 2026-12-08** (§7.11): kolejny wiersz tej samej faktury, bez dokumentu
    wewnętrznego; lista podpowiedzi z terminów płatności wystarczy — rozrachunki dodamy, ale nie każdy musi z nich
    korzystać.
14. ~~GTU przy podziale faktury~~ — **rozstrzygnięte 2026-12-08** (§7.10): GTU jest zapisane przy pozycjach, więc
    wiersz części dostaje GTU tylko ze swoich pozycji; `TP` i pozostałe oznaczenia całego dokumentu — w każdym
    wierszu tej faktury.

## 13. Poprawki po przeglądzie Codexa (2026-12-08)

### 13.1. Pierwszy przegląd

Przegląd: [ADR-069-raport-analizy.md](ADR-069-raport-analizy.md). Każdą uwagę sprawdzono w źródle (ustawa t.j.
Dz.U. 2026 poz. 1263, XSD JPK_V7M(3), Podręcznik KSeF 2.0 cz. II, interpretacje KIS z API Eureki) albo w kodzie.

| Uwaga | Ocena po sprawdzeniu | Gdzie poprawiono |
|---|---|---|
| P-01 import usług `K_27`/`K_29` | **trafna** — podział w ADR był odwrotny (XSD) | §7.5, §9 pkt 10, §11 pkt 15, §12 pkt 9 |
| P-02 data sprzedaży ≠ obowiązek | trafna — podział według dat to podpowiedź dla zasad ogólnych; reguły szczególne bez podpowiedzi | §7.2, §10 |
| P-03 nabycia z VAT należnym | trafna — dwa wiersze z własnymi miesiącami, VAT należny z polskiej stawki, rejestr 0% nie zwalnia z należnego | §3.2, §4, nowy §7.3a, §11 pkt 17 |
| P-04 TAXI w zakupach | **trafna** — `OutsideJpk` tylko na dokumentach sprzedaży | §7.5, §7.9 |
| P-05 faktury korygujące | **trafna, istotny brak** — nowy punkt | nowy §7.12, §7.2, §11 pkt 16 |
| P-06 waluty w częściach | trafna — kurs pozycji przed kursem dokumentu, VAT w złotych osobno dla stawek | §7.2 |
| P-07 ulga na złe długi | **trafna** (KIS 0112-KDIL1-1.4012.147.2025.2.AR) — spóźniona ulga tylko korektą JPK za okres 90. dnia; saldo zwiększeń, raty, K_46 tylko dla faktur krajowych | §7.11, §11 pkt 14, §9 pkt 13 |
| P-08 oznaczenia KSeF przy uldze i BFK | **trafna** (KIS 0111-KDIB3-3.4012.181.2026.1.MAZ) | §7.10, §7.11, §11 pkt 18 |
| P-09 netto przy 50% | częściowo — potwierdzony wpis MF (Głos podatnika 114970) dla 50%; interpretacji z INFORLEX nie sprawdzono; ustawienie zostaje | §4, §11 pkt 4 |
| P-10 50% × proporcja | **trafna** (KIS 0114-KDIP4-1.4012.666.2025.2.SK) — zdjęte z listy do eksperta; dopisane zaokrąglenie i warunek 10 000 zł | §6.2, §6.3, §11 pkt 7 |
| P-11 marża — zapis kalkulacji | trafna — wartość nabycia i opis zapisywane, zakres automatu ograniczony | §7.7, §9 pkt 14 |
| P-12 WSTO bez dowodu | **trafna** — art. 22a ust. 10–11 | §7.8, §11 pkt 11 |
| P-13 zakres następnego ADR | trafna — 12 miesięcy dla aut do 15 000 zł, korekta roczna także zwykłych zakupów | §10 |
| S-01 „ujęte częściowo” | trafna — kompletność według podstawy przed ograniczeniem odliczenia | §7.1, §9 pkt 13 |
| S-02 łączenie wierszy | trafna — łączą się tylko zwykłe części o zgodnych oznaczeniach dowodu | §7.6 |
| S-03 Lp. | trafna — rozróżnione: numer widoku, Lp. JPK robocza, Lp. wersji pliku (przy pakiecie, etap generatora) | §8, §10 |
| S-04 GTU części / FP | rozstrzygnięte przez właściciela (GTU z pozycji części, TP w każdym wierszu); FP w liczbie wierszy | §7.10, §12 pkt 14 |
| S-05 stabilność dat | trafna — `SaleDate` zawsze zapisana, data KSeF według czasu polskiego | §3.1, §7.2, §7.3, §9 pkt 3 |
| T-01 FK do pozycji | **potwierdzona w kodzie** (`DocumentEndpoints.DeleteChildren`) — bez FK, numer pozycji + kopia | §9 pkt 8 |
| T-02 `Field varchar(16)` | **potwierdzona w kodzie** (`VatRegisterConfigurations`) — poszerzenie do 32 | §9 pkt 15 |
| T-03 zamrożenie decyzji | trafna — kolumny sposobu wyliczenia | §3.1, §4, §9 pkt 13 |
| T-04 import usuwa ręczne wiersze | **potwierdzona w kodzie** (`VatRegisterImporter`) — znacznik ręcznej zmiany, odłączenie od importu, ponowna kontrola wersji | §9 „konflikt” |
| T-05 ochrona tworzenia | trafna — idempotencja i blokada dokumentu, wersja wiersza przy zmianach tabel zależnych | §7.1 |
| T-06 wersje mapy, migracja kategorii | trafna — mapa `JPK_V7(3)` od lutego 2026, walidacja pól mapy, migracja bez zgadywania po kodzie | §7.5, §9 pkt 10 |
| T-07 architektura i ekran | trafna — logika poza endpointami (ADR-046), sumy całego wyniku, zmiana rejestru z wyborem | §7.1, §8, §4 |

### 13.2. Poprawki po raporcie uzupełniającym (2026-12-08)

Raport [ADR-069-raport-analizy-uzupelnienie-1.md](ADR-069-raport-analizy-uzupelnienie-1.md) — wszystkie uwagi
sprawdzone w ustawie (t.j. Dz.U. 2026 poz. 1263), XSD FA(3) i JPK_V7M(3), interpretacji KIS 700467 i kodzie.

| Uwaga | Ocena | Gdzie poprawione |
|---|---|---|
| N-01 VAT w złotych części | **trafna** — rozdzielanie `VatAmountPLN` według netto w walucie przesuwało podatek między miesiącami (98,90/101,20 zamiast 100,05/100,05); VAT części liczony jej kursem, kurs przy pozycji, bez kursu uśrednionego | §7.2, §9 pkt 8, pkt 13 |
| N-02 korekta z przyczyną pierwotną | **trafna** — okres VAT korygowanej sprzedaży, nie miesiąc wystawienia; podpowiedź z `TypKorekty` FA(3) i okresów wierszy faktury pierwotnej, kilka wierszy przy kilku okresach | §7.12 |
| N-03 korekty WNT i importu usług, import art. 33a | **trafna** (art. 30a ust. 1a, art. 86 ust. 19c, art. 30b) — osobne wiersze tabeli z pierwszeństwem; import towarów (także art. 33a) wyłącznie z dokumentu celnego, faktura handlowa bez wierszy VAT | §7.12, §7.3a, §11 pkt 16 |
| N-04 potwierdzenie korekty | **trafna** (art. 29a ust. 13a–15) — potwierdzenie otrzymuje sprzedawca; wyłączenia ust. 15; ust. 13b ręcznie | §7.12, §11 pkt 16 |
| N-05 utrwalenie oznaczenia KSeF | **trafna** — utrwala złożenie ewidencji, nie plik roboczy; `BFK` mimo numeru KSeF tylko dla faktury wystawionej poza KSeF (sprawdzone w treści KIS 700467) | §7.10, §11 pkt 18, §12 pkt 12 |
| N-06 kompletność | **trafna** — podstawa objęta według grup stopki (`doc.VatRegisterEntryBases`), „nie ustalono” dla importu, decyzja „rozpatrzono w całości”, kompletność samej faktury korygującej, ręczna zmiana pól K | §7.1, §9 pkt 13, pkt 16 |
| N-07 migracja `EventKind` | **trafna** — klasyfikacja z danych pliku (`KorektaPodstawyOpodt`, daty, `K_44`–`K_47`), niejednoznaczne → `Imported` | §9 „klasyfikacja”, pkt 13 |
| N-08 konflikt importu przy innym podziale | **trafna** — decyzja dla grupy (dokument, okres, strona, rodzaj zdarzenia) z sumami obu wersji | §9 „konflikt” |
| N-09 powiązania z innych okresów | **trafna** — wiersz wskazywany przez `RelatedEntryId` nie jest zastępowany; decyzja właściciela: bez automatycznego przepinania; blokada ewidencji firmy i ponowna kontrola nowych powiązań | §9 „konflikt” |
| N-10 identyfikacja pozycji | **potwierdzona w kodzie** (`DocumentLine.LineNumber`/`LineUid` opcjonalne, bez unikalności) — dopasowanie tylko jednoznacznymi kluczami (`LineUid`, `LineNumber`, `Ordinal`) ze zgodną kopią, inaczej „nie dopasowano” | §9 pkt 8 |
| N-11 daty kolejności zakupów | **trafna** — `IssueDate` i `ReceivedDate` zapisane w wierszu (to też pola JPK), klucz Lp. z dat wiersza | §3.1, §8, §9 pkt 13 |
| §3 pkt 1 art. 90 ust. 8 i 10 | **trafna** — „mniejsza niż 10 000 zł”; termin zawiadomienia dokładnie | §6.2, §11 pkt 7 |
| §3 pkt 2 starsze wzory JPK | **trafna** — wzór (2) od stycznia 2022 do stycznia 2026 | §7.5 |
| §3 pkt 3 ręczna zmiana pól K | trafna — część N-06 | §7.1 |

## 14. Wdrożenie (od 2026-12-11)

Kolejność kroków (jak ADR-044): (1) baza i słowniki, (2) silnik „Do ewidencji” i API wierszy, (3) ekran
DOKUMENTY → „Rejestry VAT” i działania w zakładce „Rejestr VAT” dokumentu, (4) korekty (§7.12), ulga na złe długi
(§7.11) i marża (§7.7), (5) konflikty ponownego importu (§9 „konflikt”).

### 14.1. Krok 1 — baza i słowniki (wdrożony 2026-12-11)

- Migracja firmy `VatRegisterAdr069` — cały §9 (pkt 1–16), wykonana jawnie na developerskich bazach firm.
  Wiersze z importów: rejestr `SPRZEDAZ`/`ZAKUP` według `Register`, `SaleDate` = data sprzedaży dokumentu (bez niej
  — data wystawienia), daty wystawienia i wpływu z dokumentu, `EventKind` według klasyfikacji N-07 (§9).
- Dane startowe tylko tam, gdzie pozycja startowa ma niezmieniony `Id` i kod (słowniki są edytowalne): domyślne
  rejestry rodzajów faktur (sprzedaż → `SPRZEDAZ`, zakup → `ZAKUP`; rodzaje z dwiema stronami, np. FZ, SAD — oba),
  `JpkProofCode` (RF → `RO`, DW → `WEW`, FRR/FKRR → `VAT_RR`), `JpkNoKsefMarker` = `BFK` dla rodzajów faktur.
- Mapa `JPK_V7(3)`: wiersz mapy **bez stawki** dotyczy każdej stawki kategorii, która nie ma własnego wiersza
  (WNT, IM_SERV, IM_SERV_EU, IM_33A, IM, RC, marża, OSS) — decyzja wdrożeniowa, bo stawka polska przy nabyciu jest
  wybierana dopiero w oknie „Do ewidencji” (§7.3a). Słownik sprawdza kody pól po stronie sprzedawcy i nabywcy
  według XSD (`JpkV7Fields` w SharedContracts); pola mapy JPK są niedostępne w wierszach FA(3) i odwrotnie.
- Słownik „Rejestry VAT” w ogólnym API słowników: zmiana rodzaju rejestru z wierszami — 409
  `vat_register_kind_locked`; domyślny rejestr rodzaju dokumentu musi mieć zgodny rodzaj.
- Ustawienia firmy → Podatki: sekcja „Faktura z kilkoma datami sprzedaży” — „W pliku JPK pokazuj taką fakturę
  jednym wierszem w miesiącu (z sumą kwot)” (domyślnie tak, z przykładem pod polem) i sekcja „Częściowe odliczenie
  VAT — współczynnik z art. 90” z latami współczynnika (`PUT …/tax-settings/proportions/{rok}`, wersja wiersza, audyt `CompanyProfileChanges`).
- Usunięcie dokumentu z wierszami ewidencji albo wskazanego jako źródło marży — 409 `document_in_vat_register`
  („najpierw wycofaj z ewidencji”); wcześniejsze kaskadowe usuwanie wierszy importu (ADR-051) usunięto. **Od 2026-12-26**
  dokument usuwa się razem z wierszami po zgodzie użytkownika, a z wysłanego JPK i KSeF — według ADR-092 §11.24.
- Import JPK (ADR-051) zapisuje nowe kolumny wiersza (rejestr, daty, rodzaj zdarzenia).

### 14.2. Krok 2 — silnik „Do ewidencji” i API wierszy (wdrożony 2026-12-11)

- Wyliczenia bez bazy (ADR-046): `VatEntryCalculator` i `VatEntryRules` w `Core.Application` (projekt korzysta
  z `SharedContracts`, żeby kody pól JPK były w jednym miejscu — `JpkV7Fields`). Zapis: `VatEntryService`
  (Infrastructure), endpointy HTTP: `VatEntryEndpoints`.
- API (odczyt `ViewDocuments`, zapis `EditDocuments`, CSRF): `GET …/documents/{id}/vat-register/state` (wiersze
  i kompletność), `POST …/documents/{id}/vat-register/proposal` (propozycja, nic nie zapisuje),
  `POST …/documents/{id}/vat-register` (wpis; klucz operacji `VatEntry`, wersja dokumentu z chwili propozycji),
  `PUT|DELETE …/vat-register/entries/{id}` (zmiana z wersją wiersza, wycofanie),
  `PUT|DELETE …/documents/{id}/vat-register/coverage/{Sale|Purchase}` („rozpatrzono w całości”).
- Blokada: jeden zasób `sp_getapplock` „VatRegister” dla całej ewidencji firmy (ten sam posłuży importowi w kroku 5);
  pod nią kontrola „pozycja najwyżej raz po danej stronie” (tylko przypisania dopasowane, §9 pkt 8).
- Propozycja: sprzedaż — wiersz na każdą datę (data do ewidencji pozycji → `LineSaleDate` → data sprzedaży →
  data wystawienia); jedna część obejmująca całą grupę stopki bierze kwoty ze stopki; przy kilku częściach różnica
  zaokrąglenia (do 1 gr na część) trafia do najpóźniejszej części, większa — ostrzeżenie. Zakup — jeden wiersz,
  miesiąc §7.3 (KSeF: data nadania numeru według czasu polskiego), odliczenie: procent rejestru × współczynnik roku
  prawa, jedno zaokrąglenie; okno bieżącego odliczenia — tylko ostrzeżenie. (Ostrzeżenie „okres już rozliczony”
  liczone z terminu złożenia JPK usunięto 2026-12-11 — decyzja właściciela: o zamknięciu okresu decyduje użytkownik;
  wróci z tabelą zamkniętych okresów, osobny temat poza tym ADR.) Nabycia
  z polami nabywcy — dodatkowy wiersz sprzedaży; zastosowanie ma stawka grupy lub jawny wybór
  dla grup bez ustalonej stawki. Bez stawki nie ma propozycji po żadnej stronie. Dla okresów przed lutym 2026 kwoty nie są wyliczane. FP — miesiąc wystawienia.
- Strona z wierszem bez przypisanych pozycji (np. import JPK) — propozycja nie obejmuje jej pozycji (ochrona przed
  podwójnym ujęciem); użytkownik najpierw wycofuje tamte wiersze albo dopisuje kwoty ręcznie.
- Ręczna zmiana kwot wiersza z objętą częścią stopki bez nowej podstawy — znacznik `ManualChangedAtUtc` i stan
  „do sprawdzenia”; każda ręczna zmiana wiersza z importu też go ustawia (§9 „konflikt”).

### 14.3. Krok 3 — ekrany (wdrożony 2026-12-11)

- Zakładka „Rejestr VAT” dokumentu (`DocumentVatRegisterViewModel`): wiersze z rejestrem, datą i stanem, kompletność
  stron, „Zmień miesiąc”, „Wycofaj z ewidencji”, „Rozpatrzono w całości” z uwagą, okno „Do ewidencji” z wyborem
  rejestrów i miesięcy oraz kolumną „Data do ewidencji” pozycji („Przelicz”, „Zapisz w ewidencji”). Ponowienie zapisu
  po utracie odpowiedzi używa tego samego klucza operacji.
- Ekran DOKUMENTY → „Rejestry VAT” (`VatRegistersView`/`VatRegistersViewModel`, `MainViewModel.VatRegisters.cs`):
  wybór „Cała sprzedaż” / „Cały zakup” albo jednego rejestru ze słownika (zapamiętany lokalnie dla API/loginu),
  zakres miesięcy (`TablePeriods.VatPeriod`, najwyżej 120 miesięcy; na start poprzedni miesiąc), „Tylko wiersze do
  pliku JPK”. Dwie wspólne tabele ADR-057 (`VatSaleEntries`, `VatPurchaseEntries` — inne pola K po każdej stronie),
  porcje po 100, sortowanie i autofiltr na serwerze (także po kwocie pola K, podzapytaniem po kodzie pola), sumy
  całego wyniku z serwera pod tabelą (bez wierszy FP). API (odczyt `ViewDocuments`, CSRF):
  `POST …/vat-register/entries/search|totals|column-values`, `POST …/vat-register/pending`; zapytania
  `VatEntryTableQuery`.
- Lp. JPK (§8) liczy `VatJpkOrder` (Core.Application, bez bazy): w każdym miesiącu osobno dla strony, tylko wiersze
  do pliku, klucz: data sprzedaży / wpływu (bez nich — wystawienia), potem `Id`. Przy ustawieniu łączenia części
  (§7.6) zwykłe wiersze jednego dokumentu w miesiącu z tym samym oznaczeniem dowodu (sprzedaż RO/WEW/FP, zakup
  MK/VAT_RR/WEW) i tym samym oznaczeniem KSeF mają wspólną Lp., a miejsce według najpóźniejszej daty części. Lp. jest
  robocza (liczona przy odczycie); zapis w `LineNumber` — przy wytworzeniu pliku JPK. Sortowanie po Lp. albo bez
  sortowania pokazuje kolejność pliku; autofiltru po Lp. i po oznaczeniach nie ma (kolumny `Searchable: false`
  odrzuca też serwer).
- Lista „Dokumenty do ujęcia” (przełącznik na tym samym ekranie, tabela `VatPendingDocuments`, sortowanie i filtr
  w pamięci): dokumenty strony bez wierszy, ujęte częściowo, „nie ustalono” i „do sprawdzenia” (stan z
  `VatEntryRules.Coverage`), z brakującym netto i VAT; pomija dokumenty „rozpatrzone w całości”. Dobór po miesiącu:
  sprzedaż — data sprzedaży, inaczej wystawienia; zakup — data wpływu, inaczej wystawienia; dokumenty bez dat zawsze;
  najwyżej 5000 dokumentów naraz (więcej — komunikat, zawęź miesiące).
- „Do ewidencji (zaznaczone)”: dla każdego zaznaczonego dokumentu propozycja programu i zapis bez zmian. Dokument
  jest pomijany (powód w kolumnie „Stan”), gdy propozycja ma uwagi wymagające decyzji (`VatEntryProposal.Blocking`:
  brak rejestru lub dat, pozycja bez kategorii pominięta obok pozycji z kategorią, brak mapy pól, różnice zaokrągleń,
  brak kursu lub współczynnika, brak stawki VAT należnego, termin odliczenia). Uwagi informacyjne (miesiąc
  według zasad ogólnych, kwoty ze stopki przy pozycjach bez kategorii, FP, procedura poza JPK, rejestr 0%, przyjęte
  oznaczenie MK) wpisu nie wstrzymują i trafiają do kolumny „Stan” razem z wynikiem. Zgłoszenie właściciela
  2026-12-11 (Madline, październik: „daję do ewidencji i nic”): uwaga „okres już rozliczony” (liczona z terminu JPK)
  wstrzymywała każdy dokument z minionych okresów. Decyzja właściciela: „to ja decyduję” — program nie uznaje okresu
  za rozliczony sam; uwagę usunięto (zamknięte okresy — osobna tabela w przyszłości, poza ADR-069).
  „Rozpatrzono w całości (zaznaczone)” — ta sama decyzja co w zakładce dokumentu, dla wielu dokumentów (np. ujętych
  importem JPK, których propozycja nie obejmuje).
- Edycja w komórkach (prawo `EditDocuments`): miesiąc, uwagi i kwoty pól K — przez istniejący
  `PUT …/vat-register/entries/{id}` z wersją wiersza; ręczna zmiana kwot ustawia znacznik zmiany ręcznej (§14.2).
  „Pokaż dokument” / podwójne kliknięcie otwiera dokument na ekranie DOKUMENTY.
- **Nie zrobiono w kroku 3 (do decyzji):** zmiana rejestru w komórce (wymaga pytania „zachować kwoty / przeliczyć”)
  i edycja oznaczeń JPK wiersza (API `PUT …/entries/{id}` je przyjmuje, ekranu jeszcze nie ma; oznaczenia wylicza
  propozycja przy „Do ewidencji”).

### 14.4. Krok 4 — korekty, marża, złe długi (wdrożony 2026-12-11)

- **Faktury korygujące (§7.12)** — rodzaj faktury z rodzaju dokumentu (`KOR`, `KOR_ZAL`, `KOR_ROZ`). Korekta daje
  jeden wiersz „Korekta” (`EventKind` `Correction`, bez podziału po datach pozycji, bez FP) z kwotą skutku (pozycje
  „stan przed” ze znakiem przeciwnym). Miesiąc podpowiada `VatEntryCalculator` (Core.Application), wyłącznie
  podpowiedź do zmiany przez użytkownika:
  - sprzedaż, zmniejszenie: faktura w KSeF — miesiąc nadania numeru KSeF (czas polski); poza KSeF — uwaga
    wstrzymująca (potwierdzenie otrzymania korekty, art. 29a ust. 13 i 13a) — miesiąc wybiera użytkownik;
  - sprzedaż, zwiększenie: skutek 1 (`TypKorekty`) i jeden okres VAT faktury pierwotnej — ten okres; kilka okresów
    albo brak wierszy faktury pierwotnej — uwaga wstrzymująca; skutek 2 — miesiąc wystawienia korekty; pozostałe —
    uwaga „według przyczyny” (wstrzymuje);
  - zakup, zmniejszenie: miesiąc daty KSeF, inaczej wpływu, inaczej wystawienia — chyba że faktura pierwotna jest
    w późniejszym miesiącu (art. 86 ust. 19a); bez kontroli terminu odliczenia;
  - nabycia z VAT należnym nabywcy (WNT, import usług, RC): zmniejszenie wstrzymane do decyzji użytkownika (oba skutki
    w okresie przyczyny — art. 30a ust. 1a, 29a ust. 15a, 86 ust. 19c).
  Powiązanie z fakturą pierwotną — `doc.DocumentRelations` (skutek, okres korygowany) i okresy jej wierszy
  `Regular`/`Imported`. Wiersz „Korekta” liczy się do kompletności własnego dokumentu.
- **Marża (§7.7)** — pole „Wartość nabycia (brutto)” i stawka (wybór wymagany przy podaniu kwoty nabycia) w zakładce dokumentu, gdy propozycja
  ma `SprzedazVAT_Marza`. Marża = brutto − nabycie; VAT = marża × p/(100+p), zaokrąglony; podstawa = marża − VAT;
  marża ujemna — podstawa ujemna, VAT 0,00. Pola stawki z mapy kategorii `KR` (np. `K_19`/`K_20`), oznaczenie
  `MR_T`/`MR_UZ` z mapy. Pusta wartość nabycia — wiersz tylko z brutto i uwaga wstrzymująca (suma marż wpisywana
  ręcznie na dowodzie WEW), więc wpis zbiorczy takich dokumentów pomija. Wartość nabycia i opis kalkulacji są w wierszu
  (`MarginPurchaseValue`, `MarginNote`). Kilka kwot marży na jednym dokumencie — uwaga wstrzymująca.
- **Ulga na złe długi (§7.11)** — `VatBadDebtCalculator` (Core.Application) proponuje jeden wiersz korekty tej samej
  faktury; podstawą są wiersze ewidencji dokumentu (`Regular`, `Correction`, `Imported`), kwota brutto rozkładana
  proporcjonalnie na stawki (różnica groszowa w netto ostatniej stawki):
  - wierzyciel (`BadDebt`): pola `K_15`–`K_20` na minus, oznaczenie `KorektaPodstawyOpodt`, termin płatności
    w wierszu; miesiąc 90. dnia od terminu (termin + 90 dni). Termin z dokumentu (`DocumentPayments`, rodzaj `DUE`);
    kilka rat bez wskazanej, brak terminu, 90. dzień w przyszłości, 3 lata od końca roku wystawienia — uwagi
    wstrzymujące; inny miesiąc niż miesiąc 90. dnia — uwaga informacyjna (spóźniona ulga = korekta JPK za miesiąc
    90. dnia, KIS 0112-KDIL1-1.4012.147.2025.2.AR); warunków art. 89a ust. 2 program nie sprawdza (uwaga);
  - zapłata po uldze (`BadDebtPaid`): te pola na plus, data zapłaty, miesiąc zapłaty, `RelatedEntryId` = wiersz ulgi;
    kwota domyślnie pozostała, zwiększenia ponad zmniejszenie — uwaga wstrzymująca;
  - dłużnik (`DebtorCorr`): `K_46` na minus z odliczonego VAT (`K_41` + `K_43`, czyli po procencie rejestru), miesiąc
    90. dnia; po zapłacie (`DebtorPaid`) `K_47`; tylko faktury krajowe (bez VAT należnego nabywcy).
  API: `POST …/documents/{id}/vat-register/bad-debt/proposal` (odczyt `ViewDocuments`, CSRF, nic nie zapisuje), zapis
  wspólnym `POST …/documents/{id}/vat-register`; serwer sprawdza, że zapłata wskazuje zmniejszenie tego samego dokumentu
  i strony, a wycofanie zmniejszenia z powiązaną zapłatą zwraca 409 `vat_entry_related`. Wiersze ulgi nie zmieniają
  kompletności dokumentu. Zakładka „Rejestr VAT” dokumentu: „Złe długi (art. 89a, 89b)” — rodzaj (zapłata dopiero po
  zapisanym zmniejszeniu), której korekty dotyczy, termin albo data zapłaty, kwota, miesiąc, „Przygotuj korektę”;
  zapis — „Zapisz w ewidencji”.
- **Lista podpowiedzi (§7.11)** — ekran Rejestry VAT, przełącznik „Złe długi (90. dzień)”: faktury strony ujęte
  w ewidencji (wiersze zwykłe, korekty, import), których termin płatności (każda rata osobno) ma 90. dzień w wybranych
  miesiącach, bez zmniejszenia z tym terminem; zakupy z VAT należnym nabywcy pominięte. `POST …/vat-register/bad-debt/candidates`
  (`VatEntryService.BadDebtCandidates`, odczyt `ViewDocuments`). Program nie wie o zapłacie — użytkownik zaznacza
  niezapłacone; „Ulga na złe długi (zaznaczone)” / „Korekta niezapłaconych zakupów (zaznaczone)” zapisuje propozycję
  kalkulatora (cała kwota, miesiąc 90. dnia) i pomija tylko propozycje z uwagą wstrzymującą (powód w kolumnie „Stan”).
  Lista działa bez modułu rozrachunków (decyzja właściciela 2026-12-08).
- **Nie zrobiono w kroku 4:** korekty WNT/importu usług wyliczane automatycznie w okresie przyczyny (dziś — uwaga
  wstrzymująca i decyzja użytkownika).

### 14.5. Krok 5 — konflikty ponownego importu JPK (wdrożony 2026-12-11)

- Plan grup liczy `VatImportConflicts` (Core.Application, bez bazy): zastane wiersze to wiersze poprzednich importów
  okresu (także przeniesione do innego miesiąca) i wiersze dokumentów z pliku w importowanym okresie. Grupa = okres +
  dokument + strona + rodzaj zdarzenia (`Correction` w grupie zwykłych wierszy — plik ich nie rozróżnia). „Ręczny”
  wiersz: bez `ImportId`, z importu spoza zastępowanych, z `ManualChangedAtUtc` albo przeniesiony do innego miesiąca.
  Działania grupy: `Replace` (tylko wiersze poprzedniego importu — usunięte, w ich miejsce wiersze pliku), `Conflict`
  (wiersze ręczne i wiersze pliku — decyzja użytkownika), `KeepManual` (wiersze ręczne, plik ich nie ma — zostają),
  `KeepLinked` (wiersz grupy wskazywany przez `RelatedEntryId` wiersza spoza grupy — zostaje bez pytania, wiersze pliku
  pominięte; żeby przyjąć plik, najpierw wycofać powiązany wiersz), `KeepRelief` (od 2026-12-24 — kwoty z pliku byłyby niższe od
  ulgi na złe długi albo korekty dłużnika, która zostaje w ewidencji: jak `KeepLinked`, żeby przyjąć plik, najpierw wycofać ulgę).
- `KeepRelief` wyznacza `VatImportReliefs` z wierszy dokumentu ze wszystkich miesięcy, bo ulga jest zwykle w innym miesiącu niż faktura. Dotyczy
  i konfliktów, i wierszy zastępowanych bez pytania. Ulga zastępowana razem z podstawą przez ten sam plik niczego nie wstrzymuje. Gdy zależy to od
  decyzji przy kilku konfliktach jednej faktury, rozstrzyga wybór użytkownika: niezgodny odrzuca import (409 `vat_bad_debt_basis` z numerami faktur).
- Wszystkie zastane wiersze, które zostają, są **odłączane od importu** (`ImportId` = NULL, wpis audytu
  `VatRegisterEntry` przed/po); usuwane wiersze ręczne (decyzja „zastąp”) mają wpis audytu z `AfterJson` = NULL.
  Usuwanie obejmuje kwoty, oznaczenia, podstawy, przypisane pozycje i źródła marży. Znacznik zmian `jpk-…` jak dotąd.
- Podgląd (`POST …/vat-register/imports/preview`) zwraca `Conflicts` (grupy inne niż `Replace`: numer dokumentu, sumy
  pól K obu wersji, liczby wierszy, powiązany wiersz) i `PlanToken` — odcisk pliku, grup, działań i wersji wierszy.
  Import (`POST …/vat-register/imports`) pod blokadą ewidencji firmy (`sp_getapplock` „VatRegister”, jak „Do ewidencji”)
  liczy plan ponownie: inny odcisk albo brak odcisku przy konfliktach — 409 `vat_import_stale` (nowy podgląd); konflikt
  bez decyzji — 400 `vat_import_decisions_required`. Decyzje `VatImportDecision(Key, Replace)` i odcisk wchodzą do
  skrótu idempotencji operacji.
- Ekran Import z JPK: lista „Dokumenty z wierszami ewidencji z Vatowca” z wyborem przy każdym konflikcie („Zostaw
  wiersz z Vatowca” / „Zastąp wierszem z pliku”) i przyciskami zbiorczymi; „Importuj” aktywne dopiero po decyzjach.
  Odpowiedź 409 odświeża podgląd z zachowaniem wyborów.

### 14.6. Wyliczanie ewidencji dla okresów przed lutym 2026 (decyzja właściciela 2026-12-13)

Właściciel po pustym wierszu ewidencji faktury ze stycznia 2026: „ewidencje VAT prowadzi się od lat, a jedynie zmieniają
się nr pól w deklaracji, później w JPK VAT, później w JPK V7M/K”; „wzór się zmienił, z tego co wiem, o pole nr KSeF”.

Sprawdzenie (oficjalne XSD MF pobrane z crd.gov.pl 2026-12-13, porównane elementy `SprzedazWiersz`/`ZakupWiersz`):

| Wzór | Okresy | Schemat | Różnice względem następnego wzoru |
|---|---|---|---|
| JPK_V7M(1)/V7K(1) | 10.2020–12.2021 | `wzor/2020/05/08/9393` i `9394` | oznaczenia `SW`, `EE`, `MPP` (zakup też `MPP`); brak `IED`, `WSTO_EE`, `TerminPlatnosci`/`DataZaplaty` |
| JPK_V7M(2)/V7K(2) | 01.2022–01.2026 | `wzor/2021/12/27/11148` i `11149` | brak `K_360` oraz `NrKSeF`/`OFF`/`BFK`/`DI` |
| JPK_V7M(3)/V7K(3) | od 02.2026 | `wzor/2025/12/19/14090` i `14089` | — |

Opisy pól `K_10`–`K_47`, `SprzedazVAT_Marza` i `ZakupVAT_Marza` są we wszystkich trzech wzorach takie same (poza
odsyłaczem do przepisu przy `K_36` i redakcją opisu `ZakupVAT_Marza`). Wdrożenie:

- „Do ewidencji” liczy kwoty od października 2020 (`JpkV7Fields.FirstEntryPeriod`) — ta sama mapa `ref.VatFaMappings`
  (wiersze `JPK_V7(3)`), bez osobnych wierszy mapy dla wzorów (1)/(2). Przed październikiem 2020 (JPK_VAT z deklaracją,
  inna numeracja pól) — bez kwot, z uwagą wstrzymującą wpis zbiorczy.
- Różnice wzorów w jednym miejscu (`JpkV7Fields.SchemaFor`, `MissingField`, `MissingMarker`): pola i oznaczenia, których
  wzór miesiąca wiersza nie ma (`K_360` przed 02.2026, `IED`/`WSTO_EE` przed 01.2022, oznaczenia KSeF przed 02.2026),
  kalkulator pomija z uwagą wstrzymującą (decyzja użytkownika), a `VatEntryRules` odrzuca przy ręcznym wpisie i poprawce.
- Bez zmian: plik JPK program wytwarza tylko według wzoru (3) (`JpkV7Fields.FirstPeriod`, ADR-075; od 2026-12-31 także według wzoru (2) za okresy 01.2022–01.2026 — ADR-075 §13); oznaczeń `SW`, `EE`,
  `MPP` wzoru (1) program nie wylicza ani nie przyjmuje — okresy 2020–2021 wymagałyby osobnej decyzji. Zapisanych wierszy
  zmiana nie przelicza (wiersz zapisuje wyliczone kwoty, §4) — pusty wiersz sprzed zmiany poprawia się w komórkach albo
  wycofuje i wpisuje ponownie.

### 14.7. Ta sama propozycja zapisywana dwa razy (2026-12-24)

Propozycja niesie znacznik stanu ewidencji dokumentu (`RegisterState`: wiersze i ich wersje), a zapis porównuje go pod blokadą
„VatRegister”. Gdy ktoś w międzyczasie wpisał, zmienił albo wycofał wiersz tego dokumentu — 409 `vat_register_changed` i nowa
propozycja. Chroni to dokumenty bez pozycji (wcześniej druga osoba mogła zapisać ten sam wpis drugi raz) i ulgę na złe długi.
Żądanie bez znacznika przyjmuje wiersze bez przypisanych pozycji tylko, gdy ta strona ewidencji jest pusta. Świadomy podział kwot
na kilka miesięcy działa bez zmian: kolejny wpis zaczyna się od nowej propozycji.

### 14.8. Wysłany miesiąc i ostatnia rata zapłaty (2026-12-24)

- Zapis, zmiana i wycofanie wierszy miesiąca z wysłanym JPK wymagają zgody użytkownika (ADR-092 §4.4), nigdy nie są blokowane.
- Zwiększenie po zapłacie przy uldze na złe długi (§7.11): zapłata reszty bierze dokładnie pozostałe kwoty pól. Przy zapłacie części
  grosze ponad pozostałą kwotę jednego pola przechodzą do drugiego. Wcześniej ostatnia rata bywała odrzucana o grosz.

### 14.9. Wybór rejestru i kolumna „Do pliku JPK” (zgłoszenie właściciela 2026-12-25)

- Po otwarciu ekranu z zapamiętanym rejestrem zakupu pole wyboru pokazywało „Cała sprzedaż”, a tabela zakup. Ekran podaje teraz najpierw
  listę rejestrów, a dopiero potem wybrany rejestr.
- Wybór odrzucony, bo trwa inna operacja, wraca w polu do obowiązującej wartości. Robi to wyłącznie `RefusedChoice` (Rejestry VAT, Faktury
  z KSeF): samo powiadomienie o niezmienionej wartości Avalonia pomija, więc nowe pole wyboru z odmową ma użyć tej klasy.
- `ExportToJpk` znaczy „wiersz wejdzie do pliku JPK”, a nie „plik istnieje”. Kolumna nazywa się „Do pliku JPK”, tak samo mówi suma pod tabelą
  i wydruk rejestru. Nazwy zmiennych wydruku bez zmian.
