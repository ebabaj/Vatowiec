# ADR-071: co warto przejąć z badań integracji Symfonia FK (SymfoniaConnector)

Data: 2026-12-10. **Status: PROPOZYCJA** — analiza do oceny właściciela. Nic nie jest
wdrożone. Rozwija ADR-070 §3.1 (zapłaty i stan zapłaty).

Powiązane: ADR-031 (warunki finansowe kontrahenta), ADR-048 (kursy), ADR-049
(tabele dokumentów, terminy płatności), ADR-069 (ewidencja VAT, ulga na złe długi),
ADR-070 (inspiracje z wFirma), SPECYFIKACJA PAY-001…004 i §7.

## 1. Źródło i granice

- SymfoniaConnector to lokalny, niepublikowany projekt badawczy właściciela
  (2026-12-10). Sprawdza on doświadczalnie, jak Obiekt Integracji Symfonii ERP
  Finanse i Księgowość 2026.2 obsługuje import wyciągu bankowego i rozliczanie
  rozrachunków. Badania obejmują 18 przypadków rozliczeń, waluty, transakcyjność,
  współbieżność i ochronę przed duplikatami.
- Symfonia FK to pełna księgowość (plan kont, Wn/Ma, dekretacja) — poza zakresem
  Vatowca (SPECYFIKACJA §2.3). Przejmujemy **pojęcia i wnioski**, nie model kont.
- Z projektu badawczego nie przenosimy żadnych danych ani statystyk z baz firmowych.

## 2. Co potwierdza kierunek Vatowca

1. **„Bufor” i „księgi”.** W Symfonii dokument w buforze można zmieniać i usuwać,
   a zaksięgowanego usunąć się już nie da. Badania zalecają, by import zapisywał do
   bufora, a księgowanie zostawiał księgowemu. To ta sama zasada co „nic nie wchodzi
   samo” w ADR-069 §7.1.
2. **Rozliczenia są niezależne od księgowania.** Rozliczenie można dopisać lub
   cofnąć także na dokumencie zaksięgowanym. Zapłaty nie są więc częścią treści
   dokumentu — zgodnie z ADR-049 (dokument jak wystawiony).
3. **Ulga na złe długi jako osobny skutek dokumentu.** Symfonia ma do tego osobny
   rodzaj dokumentu automatycznego; u nas to wiersz ewidencji (ADR-069 §7.11).

## 3. Model rozrachunków — propozycja (rozwinięcie ADR-070 §3.1)

Symfonia trzyma w jednej tabeli dwa pojęcia, a badania potwierdziły, że to działa.
Proponuję te same pojęcia, opisane po naszemu:

1. **Rozrachunek** — należność albo zobowiązanie do zapłaty. Powstaje z terminu
   płatności dokumentu (`doc.DocumentPayments`; przy ratach — jeden rozrachunek na
   ratę). Ma kwotę, walutę, termin i kontrahenta. Kierunek (należność /
   zobowiązanie) wynika z dokumentu.
2. **Zapłata** — wpłata albo wypłata: data, kwota, waluta, rachunek lub kasa,
   kontrahent, opis. Może pochodzić z wyciągu bankowego, raportu kasowego albo
   z ręcznego wpisu.
3. **Rozliczenie** — powiązanie: *ta zapłata spłaca ten rozrachunek tą kwotą*.
   - Jedna zapłata może rozliczyć **wiele** rozrachunków (w całości lub
     częściowo); badania pokazały, że to podstawowa potrzeba przy wyciągach.
   - Rozrachunek wskazujemy **po identyfikatorze**, nie po numerze faktury.
     W Symfonii wskazanie po numerze przy błędnym numerze kończy się po cichu brakiem
     rozliczenia.
4. **Pozostało do zapłaty** = kwota rozrachunku − suma jego rozliczeń. Wartość
   wyliczana, nigdzie nie przepisywana ręcznie.
5. **Część zapłaty bez przypisania** (nadpłata, wpłata nierozpoznana) zostaje
   widoczna jako saldo do przypisania u kontrahenta. Później przypisuje się ją do
   faktury **bez nowego dokumentu** — samo nowe rozliczenie.
6. **Cofnięcie rozliczenia** bez usuwania zapłaty; potem można rozliczyć ponownie.
7. **Korekta rozlicza fakturę**: faktura korygująca „na minus” może rozliczyć
   rozrachunek faktury pierwotnej (wariant zbadany w Symfonii). Kompensatę
   z innym kontrahentem zostawiamy na PAY-003.
8. Przy fakturze w walucie: rozrachunek pamięta **kurs z dnia powstania**,
   rozliczenie — **kurs z dnia zapłaty**. Różnicę kursową wylicza się przy
   rozliczeniu i zapisuje przy nim. Symfonia robi to automatycznym dokumentem
   różnic powiązanym z rozliczeniem. Skutek w KPiR (przychód lub koszt z różnic
   kursowych) — do opracowania z przepisami w ADR o KPiR. Nie zgadujemy reguły.

Ulga na złe długi (ADR-069 §7.11) nadal działa bez tego modułu. Gdy moduł powstanie,
może podpowiadać, które faktury są niezapłacone.

## 4. Pułapki Symfonii, których Vatowiec ma nie powtórzyć

Badania wykazały, że Symfonia przyjmuje bez błędu sytuacje, które psują salda.
Dla każdej proponuję zachowanie Vatowca. Zgodnie z zasadą „użytkownik wie, co robi”
sprawy merytoryczne są **ostrzeżeniami do świadomego zatwierdzenia**
(`AcceptWarnings`, audyt), a sprawy integralności — twardą regułą.

1. **Rozliczenie większe niż pozostało** — w Symfonii saldo po cichu zmienia znak
   (należność staje się zobowiązaniem). Vatowiec: ostrzeżenie i propozycja, by
   nadwyżkę zostawić jako nadpłatę (pkt 3.5).
2. **Suma rozliczeń większa niż kwota zapłaty** — Symfonia zapisuje dokument
   z flagą błędu. Vatowiec: ostrzeżenie.
3. **Rozliczenie bez kwoty lub z nieznaną fakturą** — Symfonia milczy. Vatowiec:
   zawsze błąd; nie ma zapisu „częściowo udanego”.
4. **Brak transakcji** — w Symfonii nie da się wycofać zapisanego dokumentu.
   Vatowiec: zapłata i jej rozliczenia zapisują się **w jednej transakcji SQL**
   (AGENTS.md §3 pkt 3).
5. **Brak blokad** — dwie osoby w Symfonii mogą jednocześnie rozliczyć tę samą
   fakturę ponad saldo. Vatowiec: kontrola wersji (`rowversion`) rozrachunku;
   drugi zapis dostaje konflikt i widzi nowe saldo (AGENTS.md §3 pkt 4).
6. **Identyfikator zewnętrzny nie jest unikalny** — w Symfonii ten sam import można
   zapisać dwa razy. Vatowiec: identyfikator źródła zapłaty (np. linii wyciągu)
   z **unikalnym indeksem**. Ponowny import tej samej linii niczego nie dubluje.
7. **Identyfikatory zmieniają się po edycji** — w Symfonii id rozrachunku zmienia
   się po modyfikacji dokumentu. Vatowiec: rozrachunek ma stały identyfikator,
   także gdy zmienia się dokument. Uwaga: zapis dokumentu kasuje i tworzy od nowa
   tabele zależne (ADR-049 §7.1). Rozrachunki nie mogą być taką tabelą, bo
   rozliczenia straciłyby punkt zaczepienia — dotyczy to też `DocumentPayments`.
   Do rozstrzygnięcia w projekcie tabel.

## 5. Import wyciągów bankowych (PAY-004, P2)

Z rekomendacji badań dla zamiennika programu do wyciągów:

1. **Jedna linia wyciągu = jedna zapłata.** Rozliczenia (jedno lub wiele) są
   przypięte do tej zapłaty.
2. **Klucz linii wyciągu**: rachunek, data, kwota, tytuł, numer referencyjny banku.
   Zapisany przy zapłacie, unikalny (pkt 4.6).
3. **Dziennik importu ze stanami**: wczytany → dopasowany → zapisany. Po przerwaniu
   import wznawia się od miejsca przerwania, bez duplikatów (SPECYFIKACJA §5.3).
4. **Podpowiedź dopasowania** do zatwierdzenia przez użytkownika: numer faktury
   w tytule, kwota, kontrahent rozpoznany po **rachunku z kartoteki**
   (`ContractorBankAccounts`). Nic nie rozlicza się samo.
5. Pierwszy format: CSV (SPECYFIKACJA PAY-004), docelowo ISO 20022 (camt.053);
   walidacja numerów rachunków wspólnym walidatorem (AGENTS.md §2).

## 6. Opis ograniczeń zewnętrznych systemów

Metoda badań jest warta przejęcia przy integracjach Vatowca (KSeF, NBP, GUS, VIES,
MF, FakturaXL, DataPort):

1. dla każdego systemu plik `docs/integrations/<system>.md` z listą **zaobserwowanych
   ograniczeń i pułapek**, każda ze statusem: sprawdzone w próbie / opisane przez
   dostawcę / przypuszczenie;
2. testy na atrapach odtwarzają **zaobserwowane** zachowanie dostawcy (np.
   fałszywe 404 z NBP — ADR-048), a opis wskazuje, która próba to wykazała;
3. nieudane próby też są zapisywane, żeby nie powtarzać ich w kolejnych zadaniach.

Część takiej wiedzy jest dziś rozproszona po ADR (np. ADR-048, ADR-055, ADR-068).
Katalog `docs/integrations/` przewiduje już szkielet z AGENTS.md §7.

## 7. Możliwy dodatek: przekazanie dokumentów do Symfonii FK

Biura rachunkowe (docelowi odbiorcy Vatowca, ORG-006) często prowadzą pełną
księgowość w Symfonii. Badania pokazały, że dokument można zapisać do bufora
Symfonii przez Obiekt Integracji. Możliwy jest więc **dodatek** (SPECYFIKACJA §7.2,
poziom 2): dokumenty i zapłaty z Vatowca → bufor Symfonii FK. Kontrola dekretacji
i księgowania zostaje u księgowego.

Uwarunkowania techniczne: biblioteka Symfonii jest 32-bitowa i działa w modelu
jednowątkowym (x86, STA), wymaga licencji modułu integracji i działa tylko na
Windows. Pasuje to do wymogu uruchamiania dodatków w osobnym procesie
(SPECYFIKACJA §7.6). Rdzeń Vatowca nie zależy od Symfonii. Decyzja, czy w ogóle
to robić, należy do właściciela. Na pewno nie przed 1.0.

## 8. Rozważone i nie proponowane

1. **Plan kont, zapisy Wn/Ma, dekretacja** — pełna księgowość, poza zakresem.
2. **Rozliczanie „po kolei” według numeru dokumentu** (tak działa import specjalny
   Symfonii) — tylko wskazanie po identyfikatorze rozrachunku (pkt 3.3).
3. **Automatyczne dokumenty różnic kursowych jako osobne dokumenty** — u nas różnica
   kursowa jest zapisana przy rozliczeniu (pkt 3.8). Skutek w KPiR to sprawa ADR
   o KPiR.

## 9. Do decyzji właściciela

1. Czy przyjąć model z pkt 3 (rozrachunek — zapłata — rozliczenie) jako podstawę
   projektu tabel zapłat (ADR-070 §3.1)?
2. Czy dodatek do Symfonii FK (pkt 7) ma w ogóle trafić na listę prac po 1.0?
