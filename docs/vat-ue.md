# Informacja podsumowująca VAT-UE — instrukcja

Ekran: **RAPORTY → VAT-UE**. Do oglądania wystarcza prawo odczytu dokumentów, do wytworzenia pliku i decyzji przy dokumentach potrzebne jest prawo ich edycji.

VAT-UE składa się za miesiąc, do 25. dnia następnego miesiąca. Dotyczy to także firm, które wysyłają JPK_V7K. Za miesiąc bez transakcji z Unią
niczego się nie składa.

## 1. Skąd są kwoty

Program bierze je z ewidencji VAT wybranego miesiąca. Najpierw więc wpisz dokumenty do rejestrów VAT.

| Część | Co zawiera | Pole w JPK_VAT |
| --- | --- | --- |
| C | dostawy towarów do Unii | K_21 |
| D | nabycia towarów z Unii | K_23 |
| E | usługi dla firm z Unii | K_12 |

Sprzedaż w transakcji trójstronnej trafia do części C, gdy wiersz ewidencji ma oznaczenie TT_D. Zakup usług z Unii do VAT-UE nie wchodzi.

## 2. Wytworzenie pliku

1. Wybierz miesiąc na dole ekranu.
2. Sprawdź kontrahentów u góry i ich dokumenty pod listą. Ctrl+O otwiera dokument, a „Zamknij” wraca do VAT-UE.
3. Popraw pozycje ze stanem „do poprawy”. Najczęściej brakuje numeru VAT UE na karcie kontrahenta. Dopóki takie są, plik nie powstanie.
4. W zakładce **Uwagi i porównanie z JPK_VAT** sprawdź, czy sumy się zgadzają. Każda różnica ma wyjaśnienie.
5. Zaznacz, że znasz pouczenie, i wybierz **Wytwórz plik**.

Plik zapisze się w `Dokumenty\[Firma]\Raporty\VAT-UE` i w **RAPORTY → Deklaracje**.

## 3. Dokument, którego nie wykazujesz

Usług zwolnionych z podatku albo ze stawką 0% w kraju nabywcy nie wykazuje się w VAT-UE. Zaznacz taki dokument, wpisz powód i wybierz **Nie wykazuj**.
Program sam nie pomija żadnego dokumentu. **Cofnij decyzję** przywraca stan początkowy.

Przy nabyciu trójstronnym, w którym Twoja firma jest ostatnim nabywcą, program zapyta, czy je wykazać. Przepisy nie mówią tego wprost, więc w razie
wątpliwości zapytaj doradcę.

## 4. Wysyłka

Program nie wysyła VAT-UE sam. **Strona wysyłki MF** otwiera stronę ministerstwa, na której wskazujesz plik i go podpisujesz. Nie sprawdziliśmy jeszcze
tej drogi na prawdziwym pliku.

Potem w Deklaracjach wpisz numer referencyjny, ustaw status i dołącz UPO. Status jest ważny: z niego program wie, co już złożono.

## 5. Korekta VAT-UEK

Gdy po złożeniu VAT-UE zmieni się ewidencja tego miesiąca, ten sam ekran pokaże kwoty „było” i „jest”, a **Wytwórz plik** przygotuje korektę. Są w niej
tylko zmienione pozycje.

Rabat albo zwrot, który według ewidencji należy do późniejszego miesiąca, wchodzi do zwykłego VAT-UE za tamten miesiąc, także z kwotą ujemną.

Jeżeli VAT-UE złożyłeś w innym programie, dopisz jego plik XML w Deklaracjach i ustaw status. Korekta go uwzględni.

## 6. Czego nie ma

Program nie obsługuje części F (przemieszczenia do magazynu call-off stock). Jeżeli z niej korzystasz, tę informację złóż poza programem.
