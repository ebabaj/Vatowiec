# Księga a VAT

RAPORTY → **„Księga a VAT”** porównuje w wybranym miesiącu przychód z księgi (albo ewidencji
przychodów) ze sprzedażą w ewidencji VAT. Warto zajrzeć tam przed wysłaniem JPK_VAT.

Nad listą widać obie sumy i różnicę. Na liście są tylko dokumenty, które się różnią. Pozostałe
pokaże ptaszek „Pokaż także zgodne”. Liczba przy miesiącu mówi, ile dokumentów jest do
sprawdzenia.

## Co znaczy stan

- **Wyjaśnione** — program zna przyczynę i kwota się zgadza. Nic nie trzeba robić. Przykłady:
  zaliczka, dwa kursy waluty, procedura marży, sprzedaż w OSS, korekta w innym miesiącu.
- **Do sprawdzenia** — zajrzyj do dokumentu. Przyczyna podpowiada, czego szukać.

## Co zrobić

| Przyczyna | Co sprawdzić |
| --- | --- |
| Sprzedaż jest w VAT, a nie ma jej w przychodach | Ujmij dokument w księdze albo ewidencji przychodów. |
| Przychód jest, a dokumentu nie ma w ewidencji VAT | Wybierz rejestr VAT. Odsetki, odszkodowania i dotacje mogą zostać bez niego. |
| W przychodach jest kwota razem z VAT | Popraw wpis na kwotę netto. |
| Przychód jest dwa razy większy | Poszukaj drugiego wpisu tego dokumentu. |
| Faktura końcowa bez powiązanej zaliczki | Wskaż fakturę zaliczkową w dokumencie. |
| Miesiąc nie wynika z dat dokumentu | Popraw datę dokumentu albo miesiąc wpisu. |

Dokument poprawisz od razu w szczegółach pod listą. Ctrl+O otwiera pełny formularz.

Kontrola niczego sama nie zmienia. Nie pokazuje dokumentów, których nie ma ani w księdze, ani
w ewidencji VAT — te znajdziesz na listach „Dokumenty do ujęcia”.
