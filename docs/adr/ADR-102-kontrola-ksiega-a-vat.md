# ADR-102: Kontrola zgodności przychodu z ewidencją VAT

- **Status:** PRZYJĘTY i wdrożony 2026-12-26 (polecenie właściciela: „Rób wszystkie punkty od 1 do 7”, punkt 4)
- **Wymagania:** PIT-011
- **Instrukcja:** [ksiega-a-vat.md](../ksiega-a-vat.md)

## 1. Po co

Urząd ma oba zestawy danych: JPK_V7 co miesiąc, JPK_PKPIR albo JPK_EWP raz w roku. Może je
porównać. Kwoty często różnią się zgodnie z prawem, np. o zaliczki, więc sama różnica sum
niczego nie mówi. Program zestawia dokumenty i nazywa przyczynę każdej różnicy.

Pomysł i lista przyczyn pochodzą z programu eLiczydło (MIT). Kod napisano od nowa.

## 2. Co się porównuje

1. Przychód: kolumny przychodu księgi (sprzedaż i pozostałe przychody) albo ewidencja
   przychodów, w wybranym miesiącu.
2. Sprzedaż: pola `K_10`, `K_11`, `K_13`, `K_15`, `K_17`, `K_19`, `K_21`, `K_22` wierszy
   ewidencji VAT, które trafiają do JPK_V7. `K_12` i `K_14` są częścią `K_11` i `K_13`.
3. Faktury do paragonu (`FP`) nie wchodzą do sum, jak w deklaracji. Ich sprzedaż jest
   w raporcie kasy.
4. Nabycia, od których VAT nalicza firma (`K_23`–`K_31`), pokazuje osobna suma. Są
   w deklaracji po stronie sprzedaży, ale nie są przychodem.

Kontrola obejmuje miesiące od października 2020. W miesiącu zwolnienia z VAT porównania nie ma.

## 3. Stany

| Stan | Kiedy |
| --- | --- |
| zgodne | kwoty w miesiącu są równe (dopuszczalne zaokrąglenie: 0,05 zł albo 0,01 zł na pozycję) |
| wyjaśnione | program zna przyczynę i zgadza się ona co do kwoty |
| do sprawdzenia | każda inna różnica |

Podobna kwota nie wystarcza do wyjaśnienia. Wyjątkiem jest metoda kasowa z niezapłaconą
częścią, bo program nie zna zapłat; pokazuje wtedy, ile VAT jeszcze zostało.

Miesiąc jest zgodny tylko wtedy, gdy żaden dokument nie jest „do sprawdzenia”. Dwa błędy,
które znoszą się w sumie, nadal widać.

## 4. Przyczyny wyjaśnione

1. Zaliczka: jest w VAT, a przychodu nie ma (art. 14 ust. 3 pkt 1 ustawy o PIT).
2. Faktura końcowa: przychód to reszta i powiązane faktury zaliczkowe.
3. Dwa kursy waluty: do VAT i do podatku dochodowego (ADR-095).
4. Procedura marży: przychodem jest sprzedaż bez VAT od marży.
5. Ulga na złe długi: zmienia VAT, a wpisu przychodu nie.
6. Sprzedaż poza JPK_V7: OSS i ryczałt taksówkowy.
7. Inny miesiąc, gdy cały dokument się zgadza, a miesiąc wynika z przepisu: korekta, metoda
   kasowa, dostawa do UE i eksport, daty sprzedaży pozycji, wystawienie faktury przy najmie,
   mediach i robotach budowlanych (art. 19a ust. 5 ustawy o VAT).

Miesiąc przychodu musi wynikać z dat dokumentu: dzień sprzedaży, nie później niż wystawienie
faktury, albo koniec okresu rozliczeniowego (art. 14 ust. 1c i 1e). Inny jest „do sprawdzenia”.

## 5. Różnice, które program tylko nazywa

Brak w jednej z ewidencji, przychód razem z VAT, przychód wpisany dwa razy, faktura do
paragonu z własnym przychodem, wiersz wyłączony z JPK, faktura końcowa bez powiązanej
zaliczki, brak kursu, wpis bez dokumentu. Zostają „do sprawdzenia”, bo program nie wie, czy to błąd.

## 6. Miejsce w kodzie

Reguły ma wyłącznie `LedgerVatComparison` (Core.Application, bez bazy). Dane czyta
`LedgerVatService`. Kontrola niczego nie zapisuje i nie zmienia bazy. Ekran RAPORTY → „Księga
a VAT” to `LedgerVatViewModel`; dokument pod listą poprawia się jak na liście dokumentów.

## 7. Ograniczenia

- Dokumentu, którego nie ma w żadnej z dwóch ewidencji, kontrola nie pokaże. Takie dokumenty
  są na listach „Dokumenty do ujęcia”.
- Koszty nie są porównywane z zakupami VAT.
