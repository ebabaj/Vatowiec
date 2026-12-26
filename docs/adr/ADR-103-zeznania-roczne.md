# ADR-103: zeznania roczne PIT-28, PIT-36 i PIT-36L

Data: 2026-12-26. **Status: PRZYJĘTY** — polecenie właściciela 2026-12-26: „Rób wszystkie
punkty od 1 do 7, commituj i pushuj” (punkt 6). Wdrożony tego samego dnia. Instrukcja:
[docs/zeznania-roczne.md](../zeznania-roczne.md). Realizuje `PIT-008` i `RYC-005`.

## 1. Po co

Program liczył zaliczki i ryczałt przez cały rok, ale zeznanie trzeba było przepisać
samemu. Większość pozycji wynika z danych, które program już ma.

## 2. Zakres

1. Zeznania za 2026 r.: PIT-28 (28), PIT-36 (32) i PIT-36L (21) z załącznikami PIT/B (23),
   PIT/O (31), PIT-28/B (20) i ORD-ZU (3). Limity ulg są wpisane we wzory, więc następny rok
   wymaga nowych wzorów. Lata obejmuje `TaxReturnForms.Covers`.
2. Osobne zeznanie dla każdego właściciela. Formularz wynika z jego formy opodatkowania.
   Użytkownik może wybrać inny, np. PIT-28 dla najmu prywatnego obok PIT-36.
3. Wspólne rozliczenie małżonków i ulgi: kwoty wpisuje użytkownik, program je sumuje
   i liczy podatek.

## 3. Pozycje ze wzoru MF

1. Listę pozycji, rodzaje wartości i ograniczenia czyta `TaxReturnSchema` ze schematu.
   W kodzie są tylko części formularza i własne nazwy pozycji nagłówka.
2. Pozycja jest z programu, proponowana, wyliczona, wpisana albo poza programem.
   Wyliczonej się nie zmienia. Pozostałe można wpisać inaczej niż program, a ekran pokazuje
   wtedy obie wartości.
3. Zapisywane są tylko wpisy użytkownika (`tax.TaxReturnEntries`, migracja `TaxReturnsAdr103`)
   z wersją wiersza i historią zmian. Reszta jest liczona od nowa przy każdym odczycie.

## 4. Obliczenie

1. Liczy wyłącznie `TaxReturnCalculator`, bez bazy i bieżącej daty. Dane z księgi, zaliczek,
   ryczałtu, składek i kart składa `TaxReturnReader`.
2. Podatek liczą te same zestawy reguł co zaliczki (ADR-086). Podatek inny niż w rozliczeniu
   grudnia daje uwagę z obiema kwotami.
3. Koszty roku to zapisy księgi skorygowane o różnicę spisów z natury. Bez spisu na
   31 grudnia program liczy dalej i pisze o tym w uwagach.
4. Wstrzymany miesiąc zaliczek wstrzymuje plik. Nieznana kwota jest brakiem, nigdy zerem.
5. Danych, których program nie rozdzieli, nie zgaduje. Chodzi o ulgę zapisaną w zaliczkach
   jako „inne odliczenie”, działalność poza tą firmą, zaliczki sprzed pracy w programie
   i udział zmieniony w ciągu roku.

## 5. Plik

1. Buduje go `TaxReturnWriter` i sprawdza schematem MF. Załącznik powstaje tylko wtedy, gdy
   ma treść.
2. Plik powstaje po zakończeniu roku i po zaznaczeniu, że podatnik zna pouczenie. Trafia do
   Deklaracji, bazy plików i `Raporty\PIT` (`TaxReturnService`).
3. Korekta wskazuje złożone zeznanie tego samego podatnika i formularza. Wymaga rodzaju
   korekty i musi się różnić od złożonego pliku.
4. Zeznanie wysyła użytkownik na stronie MF. Bramka JPK tych plików nie przyjmuje.
   Wspólną listę takich formularzy ma `EDeclarationForms`.
5. Złożone zeznanie bez dopłaty zamyka termin w kalendarzu (ADR-100). Z dopłatą zostaje
   termin wpłaty z kwotą, bo o zapłacie program nie wie.

## 6. Uprawnienia

Odczyt `ViewDocuments`, wpisy i plik `EditDocuments`. Numery PESEL widzi i wpisuje użytkownik
z prawem `ManageContractorPesel`. Bez niego są zasłonięte, a pliku z numerem PESEL nie można
wytworzyć ani otworzyć. W historii zmian numer jest zasłonięty zawsze. Przedsiębiorca
podpisuje zeznanie numerem NIP.

## 7. Poza programem

Załączniki PIT/BR, PIT/D, PIT/DS, PIT/IP, PIT/M, PIT/MIT, PIT/NZI, PIT/PM, PIT/SE, PIT/WOT,
PIT/Z, PIT/ZG i SSE-R, drugi PIT/B (działalność małżonka), przychody określone przez urząd
(art. 17 ustawy o ryczałcie) i działy specjalne. Ich pozycje są na liście z wyjaśnieniem, ale
nie można ich wypełnić.

## 8. Niepotwierdzone

1. Wysyłki prawdziwego zeznania jeszcze nie sprawdzono.
2. Schematy załączników są kopiami z eLiczydła, nieporównanymi z CRD. Trzy główne wzory
   porównano ([README schematów](../../src/Modules/Core/Application/Schemas/PIT/README.md)).
3. Doliczeń z PIT/O (pozycje 63 i 64) program nie przenosi do zeznania. Pisze o tym w uwagach.

Kopie schematów załączników pochodzą z eLiczydła (MIT). Obliczenia napisano od nowa według
formularzy MF.
