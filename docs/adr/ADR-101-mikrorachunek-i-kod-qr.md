# ADR-101: mikrorachunek podatkowy i kod QR przelewu

Data: 2026-12-26. **Status: PRZYJĘTY** — polecenie właściciela 2026-12-26: „Rób wszystkie
punkty od 1 do 7, commituj i pushuj” (punkt 3). Wdrożony tego samego dnia. Instrukcja:
[docs/terminy-podatkowe.md](../terminy-podatkowe.md).

## 1. Po co

Program liczył zaliczki i VAT, ale rachunek urzędu i tytuł przelewu trzeba było ustalić
samemu. Pomyłka w tytule kieruje wpłatę na inne zobowiązanie.

## 2. Numer rachunku

1. Budowa: dwie cyfry kontrolne, `10100071`, `222`, `2` (oznacza NIP), NIP i `00`. Źródło:
   odpowiedzi Ministerstwa Finansów o mikrorachunku. Dwa wzorce z generatora MF są w testach.
2. Cyfry kontrolne wskazuje wspólny `IBankAccountValidator`. Osobnego rachunku sum nie ma.
3. VAT płaci firma, więc NIP pochodzi z karty Twojej firmy.
4. Podatek dochodowy płaci właściciel. Jego NIP jest w kontakcie „Właściciel”
   (`core.ContractorContacts.TaxId`, migracja `OwnerTaxIdAdr101`). NIP firmy zastępuje go
   tylko wtedy, gdy firma to jedna osoba fizyczna. W innym przypadku program pisze, że NIP
   brakuje, i nie podaje rachunku.
5. Według MF osoba niezarejestrowana do VAT posługuje się numerem PESEL, a przedsiębiorca
   wpłaca na rachunek z NIP. Wpłata na drugi z tych rachunków też zostanie zaksięgowana.
   Program używa NIP, a przy firmie zwolnionej z VAT i przy wspólnikach pokazuje o tym uwagę.

## 3. Tytuł przelewu

`symbol okres / NIP numer`, na przykład `JPK-V7M 26M10 / NIP 1111111111`.

| Wpłata | Symbol |
| --- | --- |
| Zaliczka na skali | PIT |
| Zaliczka przy podatku liniowym | PPL |
| Ryczałt | PPE |
| VAT miesięczny, kwartalny | JPK-V7M, JPK-V7K |
| Dopłata z zeznania | PIT-36, PIT-36L, PIT-28 |

Symbole: Dz.U. 2025 poz. 1305, od 1 stycznia 2027 r. Dz.U. 2026 poz. 1510 (bez zmian w tym
zakresie). Zapis okresu (`26M10`, `26K03`, `26R`): Dz.U. 2026 poz. 537.

## 4. Kod QR

1. Treść według rekomendacji Związku Banków Polskich dla kodu 2D (`TransferQr`). Pole
   identyfikatora odbiorcy jest puste, bo program nie zna NIP urzędów.
2. Nazwę urzędu wolno skrócić do pełnego wyrazu, bo odbiorcę wskazuje rachunek. Tytułu
   program nie skraca.
3. Bez kwoty kodu nie ma. Zero w kodzie oznacza dla banku „wpisz dowolną kwotę”.
4. Kod rysuje `QrCodeView` na podstawie biblioteki Net.Codecrete.QrCodeGenerator (MIT, bez
   zależności). Program niczego nie wysyła do banku ani do urzędu.

## 5. Miejsce w programie

Przelew jest w szczegółach terminu na ekranie „Terminy podatkowe”. Prowadzi do niego też
„Przelew do urzędu” na ekranach zaliczek, ryczałtu i deklaracji. Zapłacony termin nie ma
przelewu.

Poza zakresem: rachunki ZUS (każdy płatnik ma własny numer nadany przez ZUS), wysyłanie
przelewów i oznaczanie wpłat na podstawie wyciągu.
