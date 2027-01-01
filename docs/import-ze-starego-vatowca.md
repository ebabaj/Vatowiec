# Import ze starego VATowca

Ekran: **IMPORTY → Import ze starego VATowca**. Potrzebne są prawa do edycji dokumentów i kontrahentów. Decyzje i szczegóły techniczne:
[ADR-080](adr/ADR-080-import-danych-ze-starego-vatowca.md).

Stary program i jego pliki zostają bez zmian. Vatowiec czyta tylko dane księgowe. Plików kadrowo-płacowych nie wysyła z komputera.

## 1. Przygotowanie

1. Załóż firmę w Vatowcu i wpisz jej NIP na karcie własnej firmy. Bez NIP program nie sprawdzi, czy to dane tej firmy.
2. Najlepiej zamknij stary program na czas odczytu.

## 2. Rozpoznanie danych

1. Kliknij **Wskaż katalog…** i wybierz katalog jednej firmy starego programu — ten, w którym są pliki `KD.DBF`, `RV.DBF` i `DK.DBF`.
2. Program pokaże, co jest w danych:
   - **Uwagi** — „wstrzymuje” nie pozwala przyjąć danych, „do sprawdzenia” nie wstrzymuje, „informacja” niczego nie wymaga;
   - **Lata** — liczba dokumentów i forma opodatkowania w każdym roku;
   - **Pliki** — odczytane tabele, liczba rekordów i rekordy pominięte (usunięte w starym programie i wiersze sum).

Na tym etapie nic nie jest zapisane.

## 3. Przyjęcie danych

**Przyjmij dane** zapisuje kopię plików w bazie plików firmy. Dokumentów ani kontrahentów jeszcze nie przenosi. Przyjęte dane są na liście **Dane** u góry ekranu.
Gdy w starym programie coś dopiszesz albo poprawisz, wskaż katalog jeszcze raz i przyjmij nową kopię.

**Nie potrzebujesz całej historii?** Nad zakładkami wybierz **Importuj od roku**, np. 2025. Domyślnie jest to cała historia.

- Wybór dotyczy całego importu i zapisuje się od razu. Najlepiej zrób to przed pracą ze słownikami, ale możesz go zmienić także później.
- **Słowniki** i **Kontrahenci** pokażą tylko to, czego potrzebują dokumenty od tego roku. Starszych dokumentów program nie przeniesie.
- Dane już przeniesione zostają w Vatowcu, także starsze. Zmiana roku niczego nie usuwa.
- Gdy import jest zakończony, najpierw kliknij **Wznów import** na zakładce **Zakończenie**.

## 4. Słowniki

Stary program ma własne rodzaje dokumentów, kategorie księgi i rodzaje kwot VAT. Na zakładce **Słowniki** wskazujesz, czym każda z tych pozycji jest w Vatowcu.
Na liście są tylko pozycje użyte w danych.

1. Obejrzyj wiersze ze stanem „propozycja”. Jeśli się zgadzają, kliknij **Zatwierdź propozycje**. Program zatwierdza wiersze widoczne w tabeli, więc filtrem możesz je dzielić na części.
2. Wiersze „do decyzji” zaznaczaj po kolei, wybierz odpowiednik pod tabelą i kliknij **Zatwierdź**.
3. Gdy rodzaju dokumentu nie ma w Vatowcu, wybierz „Nowy rodzaj…” i podaj symbol.
4. Zakup środków trwałych wymaga rejestru VAT dla środków trwałych. Najpierw dodaj go w słowniku rejestrów VAT, potem kliknij **Odśwież**.
5. **Faktury do paragonów** — przy rodzaju dokumentu sprzedaży zaznacz pod tabelą „Faktury do paragonów (oznaczenie FP)”. Każdy przenoszony dokument tego rodzaju dostanie
   oznaczenie FP: jest w ewidencji VAT, ale nie wchodzi do sum, bo tę sprzedaż ujmuje raport z kasy fiskalnej. Gdy rodzaj nazywa się „FP” albo jego opis mówi o fakturach do
   paragonów, program sam proponuje to oznaczenie. Zaznacz je przed przeniesieniem dokumentów — już przeniesionych nie zmienia.

6. **Cel i miejsce** — stary program miał pola „Cel” i „Miejsce”, których Vatowiec nie ma. Administrator dodaje dla nich [pola własne](pola-wlasne.md) typu „tekst”:
   **Ustawienia instalacji → Pola własne**, w miejscu „dokument”, „pozycja dokumentu” albo „kontrahent”. Potem w wierszu rodzaju „Pole własne” wybierz takie pole
   albo „nie przenoś”. Dokumenty nie czekają na tę decyzję. Gdy wskażesz pole po ich przeniesieniu, program od razu uzupełni także te przeniesione wcześniej,
   ale nie zastąpi tego, co już wpisano w Vatowcu.

Zatwierdzony odpowiednik możesz zmienić w ten sam sposób.

**Nie wiesz, o który dokument chodzi?** Pod tabelą są numery wewnętrzne i daty pierwszych dokumentów zaznaczonej pozycji. Przycisk **Pokaż dokumenty** otwiera listę
wszystkich, a pod nią pełny zapis zaznaczonego dokumentu ze starego programu. W starym programie odszukasz go po numerze wewnętrznym i dacie.
**Wróć do słowników** wraca do tej samej pozycji. Przy krajach przycisk nazywa się **Pokaż kontrahentów**.

## 5. Kontrahenci

Zakładka **Kontrahenci** pokazuje, co program zrobi z każdym kontrahentem:

| Stan | Znaczenie |
|---|---|
| gotowy | zostanie przeniesiony |
| do decyzji | ten sam numer lub nazwa u kilku kontrahentów, kod powtórzony lub zajęty albo numer z kraju UE bez prefiksu |
| czeka | najpierw zatwierdź kraj na zakładce **Słowniki** |
| pominięty | ma decyzję „Nie przenoś” i zostaje tylko w starym programie |
| przeniesiony | jest już w Vatowcu |
| zmieniony w starym programie | po przeniesieniu ktoś poprawił go w starym programie |

1. Przy kontrahencie „do decyzji” wybierz pod tabelą, czy to nowy kontrahent, istniejący, czy ten sam co inny. Możesz też poprawić kod. Potem **Zapisz decyzję**.
2. **Zatwierdź propozycje** przyjmuje wszystkie propozycje widoczne w tabeli, a gdy zaznaczysz kilka wierszy — tylko propozycje zaznaczonych.
3. **Przenieś kontrahentów** zakłada karty „gotowych”. Pozostali poczekają, przycisku możesz użyć ponownie.

**Numer z kraju UE bez prefiksu.** Gdy kontrahent z UE ma numer bez liter kraju (np. `123456789` zamiast `DE123456789`), program pyta, czy to numer VAT UE, czy krajowy numer
podatkowy. Od tego zależy informacja VAT-UE i sprawdzanie w VIES. Jeżeli nie masz pewności, sprawdź numer na fakturze. Wiele takich wierszy zatwierdzisz naraz przez
**Zatwierdź propozycje**. Numer przeniesiony wcześniej w złe miejsce poprawisz na karcie kontrahenta: [Napraw numer](contractors.md#naprawa-numeru).

**Wiele kontrahentów albo dokumentów naraz**

- Kliknij pierwszy wiersz, a ostatni z wciśniętym Shift — zaznaczysz wszystko pomiędzy. Ctrl i kliknięcie dodaje albo odejmuje jeden wiersz. Ctrl+A zaznacza całą tabelę, także po ustawieniu filtra. Z klawiatury: Shift i strzałki.
- **Nie przenoś**, **Przenoś** i **Cofnij decyzję** działają na wszystkich zaznaczonych. Wiersze, których nie da się zmienić (np. już przeniesione), zostają, a program podaje ich liczbę.
- **Przenoś** przywraca pominięte, a „do decyzji” przyjmuje z propozycją programu. Gdy przywrócony wiersz nadal jest „do decyzji”, sprawdź propozycję i kliknij **Przenoś** jeszcze raz.
- Te przyciski zapisują tylko decyzję. Dane trafiają do Vatowca dopiero po **Przenieś kontrahentów** albo **Przenieś dokumenty**.

**Kontrahent niepotrzebny w Vatowcu**

- Zaznacz go i kliknij **Nie przenoś**. Działa to przed przeniesieniem, także przy kontrahencie „gotowym” albo „czeka”.
- **Pomiń bez dokumentów** robi to samo ze wszystkimi kontrahentami widocznymi w tabeli, którzy nie mają żadnego dokumentu. Program najpierw pokaże, ilu ich jest. Kontrahentów zatwierdzonych wcześniej, także przez **Zatwierdź propozycje**, nie rusza: zaznacz ich i kliknij **Nie przenoś**.
- Kolumna **Dokumenty** pokazuje, ile dokumentów ma kontrahent w starym programie. Jeśli pominiesz kontrahenta z dokumentami, będą one czekać: przywróć go albo ich też nie przenoś.
- Pominiętych przywraca **Przenoś**. Wszystkich naraz: ustaw filtr **Stan** na „pominięty”, naciśnij Ctrl+A i kliknij **Przenoś**.

Kodem w kartotece zostaje nazwa skrócona ze starego programu. Kart, które były już w Vatowcu, import nie zmienia. Może tylko nadać brakujący kod.

Nie są przenoszone: termin i forma zapłaty, rabat, waluta kontrahenta, gmina i powiat. Rachunek o błędnym numerze program pomija i pisze o tym w kolumnie **Uwaga**.

Stary program trzyma kod urzędu skarbowego w polu PESEL kontrahenta, np. przy „Naczelniku US”. Vatowiec rozpoznaje taki kod i zapisuje go z nazwą urzędu w uwagach kontaktu, a pole PESEL zostawia puste.

Gdy kontrahent jest „zmieniony w starym programie”, popraw jego kartę w Vatowcu i kliknij **Zmiana uwzględniona**.

## 6. Dokumenty

Zakładka **Dokumenty** pokazuje każdy dokument starego programu z kwotami z jego rejestru VAT. Przenoszony jest dokument razem z ewidencją VAT.
Wpisy do księgi i ewidencji przychodów przenosi zakładka **Księga** (pkt 8).

1. Sprawdź nad zakładkami, od którego roku importujesz (pkt 3).
2. Sprawdź stany:

| Stan | Znaczenie |
|---|---|
| gotowy | zostanie przeniesiony |
| do decyzji | taki dokument jest już w Vatowcu (np. z KSeF) albo usunięto go tu po przeniesieniu |
| czeka | brakuje odpowiednika na zakładce **Słowniki**, kontrahenta albo miesiąc VAT jest zamknięty — powód jest w kolumnie **Uwaga** |
| pominięty | ma decyzję „Nie przenoś” i zostaje tylko w starym programie |
| przeniesiony | jest już w Vatowcu |
| zmieniony w obu programach | po przeniesieniu poprawiono go i tu, i w starym programie — wybierz, która wersja zostaje |
| poza zakresem lat | jest sprzed wybranego roku |
| usunięty w starym programie | import niczego nie usuwa — sprawdź dokument w Vatowcu |

Forma zapłaty (np. „przelew”) przechodzi do dokumentu także bez terminu płatności. Gdy nie ma jej w słowniku sposobów płatności, program wpisze ją w uwagi dokumentu. Aby trafiła do formy płatności, dodaj ją do słownika przed przeniesieniem.

3. Przy dokumencie „do decyzji” wybierz pod tabelą, co zrobić, i kliknij **Zapisz decyzję**. **Zatwierdź propozycje** przyjmuje propozycje widoczne w tabeli albo, gdy zaznaczysz kilka wierszy, propozycje zaznaczonych.
   „Ten sam co…” zostawia dokument w Vatowcu bez zmian i dopisuje tylko brakującą ewidencję VAT.
4. Kliknij **Przenieś dokumenty**. Program zapisuje je porcjami i pokazuje, ile zostało. Po przerwaniu kliknij przycisk jeszcze raz — nic nie powstanie drugi raz.
5. **Pokaż dokument** otwiera przeniesiony dokument. Zamknięcie wraca do importu.
6. **Zapis w starym programie** pokazuje pod tabelą wszystko, co stary program zapisał o zaznaczonym dokumencie: księgę, rejestr VAT, kwoty, pozycje i notatki.
7. **Nie przenoś** zostawia zaznaczone dokumenty tylko w starym programie, np. pusty wpis założony przez pomyłkę. Nie trafią do księgi ani do ewidencji VAT.
   Uzgodnienie VAT i podatku pokaże różnicę i poda ten powód. Przywraca je **Przenoś**.

Gdy dalej pracujesz w starym programie, wskaż katalog jeszcze raz i przyjmij nową kopię. Nowe dokumenty będą „gotowe”, a poprawione w starym programie odświeżą się przy przenoszeniu.

Co warto wiedzieć:

- Kwoty są dokładnie takie jak w starym programie. Odliczenia 50% program nie stosuje drugi raz, bo stary program już je rozdzielił.
- Miesiące VAT sprzed października 2020 r. są tylko do wglądu. W **Rejestrach VAT** włącz kolumny „Netto według stawek” i „VAT według stawek” (prawy przycisk na nagłówku tabeli → Kolumny).
- Pozycje dokumentu przechodzą tylko wtedy, gdy stary program ma nazwę towaru lub usługi.
- Procedury marży import nie obsługuje. Taki dokument wpisz ręcznie.

## 7. Uzgodnienie VAT

Zakładka **Uzgodnienie VAT** porównuje miesiąc po miesiącu rejestr starego programu z ewidencją Vatowca. „Zgodne” oznacza te same kwoty netto i VAT.
Przy różnicy kolumna **Uwaga** podaje powód: dokumenty jeszcze nieprzeniesione, dokumenty tylko w Vatowcu albo inna kwota. Program sam niczego nie wyrównuje.

Jeśli ostatnie rozliczenie VAT starego programu miało nadwyżkę do przeniesienia, program podpowie ją w **RAPORTY → Plik JPK_VAT** za następny okres.

## 8. Księga i ewidencja przychodów

Zakładka **Księga** przenosi wpisy księgi, ewidencji przychodów i remanenty. Najpierw przenieś dokumenty (pkt 6).

1. Sprawdź formy opodatkowania wypisane pod tabelą. **Przyjmij formy podatku** zapisuje je dla miesięcy, dla których w Vatowcu nic nie ustalono.
   Do tego potrzebne jest prawo „Parametry podatkowe firmy”. Pozostałe formy ustaw w **Ustawieniach firmy → Podatki**.
2. Sprawdź stany:

| Stan | Znaczenie |
|---|---|
| gotowy | zostanie przeniesiony |
| czeka | brakuje formy opodatkowania, kategorii albo dokumentu — powód jest w kolumnie **Uwaga** |
| poza księgą | wpisu nie będzie, np. koszt na ryczałcie albo kategoria bez ujęcia w księdze |
| wpisany w Vatowcu | dokument ma już tutaj swój wpis — zostaje bez zmian |
| przeniesiony | jest już w Vatowcu |
| zmieniony w obu programach | wybierz **Weź ze starego** albo **Zostaw z Vatowca** |
| wycofany w Vatowcu | ktoś usunął tu wpis po przeniesieniu; **Weź ze starego** go przywraca |

3. Kliknij **Przenieś księgę**. Po przerwaniu kliknij jeszcze raz — nic nie powstanie drugi raz.

Co warto wiedzieć:

- O tym, czy wpis trafi do księgi, czy do ewidencji przychodów, decyduje forma opodatkowania w danym miesiącu.
- Lp. zostają takie jak w starym programie, czyli od 1 w każdym miesiącu. Wpis bez Lp. zostaje bez numeru. Nowe wpisy Vatowca mają kolejny numer w roku.
- Plik JPK wymaga numeru w każdym wierszu. Gdy któryś wpis nie ma Lp., program ponumeruje wiersze pliku po kolei i o tym napisze.
- Z remanentu stary program zna tylko wartość. W Vatowcu powstaje spis z jedną pozycją o tej wartości.

## 9. Uzgodnienie podatku

Zakładka **Uzgodnienie podatku** porównuje miesiąc po miesiącu przychody i koszty obu programów. Obok są kwoty dawnego rozliczenia: przychód i koszt od początku roku, podatek, zaliczka i wpłata.
Dochód, składki i podstawę podatku włączysz prawym przyciskiem na nagłówku tabeli → Kolumny.

Dawne rozliczenia są tylko do wglądu. Wpłaty i stratę roku, w którym zmieniasz program, wpisz w **DOKUMENTY → Zaliczki na podatek dochodowy** albo w ryczałcie.

## 10. Środki trwałe

Zakładka **Środki trwałe** zakłada karty środków i wyposażenia. Najpierw przenieś dokumenty i księgę (pkt 6 i 8).

1. Sprawdź stany. Pełna treść uwagi zaznaczonego środka jest pod tabelą.
2. Kliknij **Przenieś środki**.
3. Przy środku wykreślonym wybierz pod tabelą **Rodzaj wykreślenia** i kliknij **Weź ze starego**.
4. Obejrzyj karty w **DOKUMENTY → Środki trwałe**.

Co warto wiedzieć:

- Stary program zapisuje odpisy z góry na wszystkie lata. Przechodzą tylko te, które miały dokument kosztu. Następne zatwierdzisz w Vatowcu jako **Odpisy miesiąca**.
- Koszt nie powstaje drugi raz: odpisy są już w przeniesionej księdze, a karta tylko je pokazuje.
- Gdy uwaga mówi o metodzie amortyzacji, wybierz ją na karcie. Bez metody program nie naliczy dalszych odpisów.
- Zmiany wartości są na karcie jako korekty wartości.

## 11. Zakończenie

Zakładka **Zakończenie** pokazuje miesiące obu programów, osobno dla VAT i podatku dochodowego.

| Stan | Znaczenie |
|---|---|
| do zamknięcia | kwoty są zgodne i nie ma uwag |
| wymaga wyjaśnienia | jest różnica albo uwaga — jej treść zobaczysz pod tabelą |
| miesiąc trwa | zamkniesz go później w Ustawieniach firmy |
| zamknięty | zapis w tym miesiącu jest wstrzymany |

- **Zamknij zgodne** zamyka miesiące „do zamknięcia” widoczne w tabeli. Autofiltr pozwala wybrać np. jeden rok.
- **Zamknij miesiąc** zamyka zaznaczony miesiąc. Przy różnicy najpierw wpisz pod tabelą wyjaśnienie.
- Zamykanie wymaga prawa „Parametry podatkowe firmy”. Miesiąc otworzysz w **Ustawieniach firmy → Podatki**.
- Zamknięty miesiąc wstrzymuje też import, więc zamykaj dopiero to, czego nie będziesz już poprawiać w starym programie.

**Zakończ import** wstrzymuje przenoszenie danych. Wszystko, co przeniesiono, i kopia plików starego programu zostają. Gdy trzeba coś jeszcze przenieść, kliknij **Wznów import**.

## 12. Wycofanie importu

**Wycofaj import** na zakładce **Zakończenie** usuwa z Vatowca dane, które założył import, żeby przenieść je jeszcze raz, np. po poprawieniu odpowiedników słowników. Najpierw program pokazuje pytanie z tym, co zniknie, a co zostanie. Bez zgody nic się nie zmienia.

Usuwane są dokumenty, wiersze ewidencji VAT, wpisy w księdze i w ewidencji przychodów, remanenty i karty środków trwałych założone przez import.

Zostaje:

- wszystko, co zmieniono w Vatowcu po przeniesieniu: dokument zostaje wtedy w całości, razem ze swoją ewidencją VAT i księgą;
- dokument, który ma wpis dodany w Vatowcu albo jest wskazany w danych Vatowca, np. przez środek trwały, korektę albo inny dokument;
- kontrahenci — zostają w kartotece, a import przy ponownym przenoszeniu dalej ich używa; dane kontrahenta poprawisz na jego karcie;
- odpowiedniki słowników, decyzje, rok początkowy i kopia plików starego programu;
- formy opodatkowania i nowe rodzaje dokumentów — zmienisz je w **Ustawieniach firmy**;
- zapisane deklaracje JPK — pytanie wymienia miesiące, których dotyczą.

Gdy usuwane zapisy są w zamkniętych miesiącach, wycofanie otwiera te miesiące, a pytanie je wymienia. Wymaga to prawa „Parametry podatkowe firmy”.

Wycofanie wznawia zakończony import. Usunięte dokumenty i wpisy wracają na listy importu jako „gotowe”. Każde usunięcie jest w historii zmian.

## 13. Same kontrahenci albo same towary i usługi

Nie musisz przenosić całego starego programu. W menu **IMPORTY** są osobno:

- **Kontrahenci ze starego VATowca**,
- **Towary i usługi ze starego VATowca**.

Wskaż katalog firmy i kliknij **Przyjmij dane** (jak w §1–§3). Jeśli dane były już przyjęte, ekran od razu pokazuje listę. Widać wszystkie rekordy starego programu, bez względu na lata.

Na początku nic nie jest zaznaczone. Zaznacz wiersze, które chcesz mieć w Vatowcu (wszystkie — Ctrl+A, kilka — z Shift albo Ctrl), i kliknij **Przenieś zaznaczone** (towary) albo **Przenieś zaznaczonych** (kontrahenci). Pozostałe zostają tylko w starym programie. Istniejących kart program nie zmienia.

Wiersz „do decyzji” nie wstrzymuje pozostałych. Rozstrzygasz go pod tabelą:

- **towar lub usługa** — pod tabelą jest cała pozycja kartoteki z pytaniem programu, np. o stawkę VAT spoza słownika. Popraw pola i kliknij **Zatwierdź**; wiersz dostaje stan „zatwierdzony” i przeniesie się razem z gotowymi;
- **kontrahent bez kraju** — wpisz dwuliterowy kod kraju i kliknij **Zatwierdź kraj**. Dotyczy to wszystkich kontrahentów z tym krajem w starym programie.

Wpisy zastępcze starego programu (nazwa zaczyna się od „!”) nie są na liście towarów.

Pełny import (§5) korzysta z tego, co przeniesiono osobno: nie założy drugiej karty. **Wycofaj import** (§12) usuwa też towary i usługi założone przez import, jeśli nikt ich nie zmienił ani nie użył na dokumencie.
