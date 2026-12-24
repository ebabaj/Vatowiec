# Przegląd kodu VATowiec — zmiana 98c977d (2026-12-24)

Drugi przegląd z tego dnia, na stanie commita `98c977d`: 33 ustalenia (R01–R33). Raport przygotował Codex, a każde
ustalenie sprawdzono w kodzie przed poprawką. Poprzedni przegląd: [2026-12-24](przeglad-kodu-2026-12-24.md).

Właściciel zlecił poprawki w trzech etapach, z commitem i pushem po każdym („tak, wdrażaj etap 1, rób commity i pushe,
następnie etap 2 i 3”, 2026-12-24).

## Etap 1 — kwoty w ewidencjach i rozpoznawanie faktur (wdrożony 2026-12-24)

| | Co było źle | Co robi program teraz | Opis reguły |
|---|---|---|---|
| R03 | Pozycja bez kwoty netto wchodziła do księgi jako 0 zł albo w kwocie brutto. | Wstrzymuje propozycję i podaje nazwę pozycji. | ADR-082 §4 |
| R06 | Suma ulg na złe długi mogła przekroczyć fakturę. | Proponuje resztę, a serwer odrzuca nadmiar. | ADR-069 §7.11 |
| R07 | JPK_FA rozpoznawał fakturę po samym numerze. | Porównuje też datę i kwotę. | ADR-052 §6.2 |
| R09 | Korekta z JPK_FA wskazywała przypadkową z faktur o tym samym numerze. | Zostawia sam numer i prosi o wskazanie dokumentu. | ADR-052 §6.2 |
| R10 | Uzgodnienie VAT pomijało miesiące obecne tylko w Vatowcu. | Pokazuje je jako różnicę. | ADR-080 §4.8 |
| R19 | Prosty formularz pokazywał poprzedniego kontrahenta po zmianie na zakładce „Strony”. | Pokazuje kontrahenta z dokumentu. | ADR-092 §11.18 |
| R21 | Faktura wpisana bez wystawcy dostawała z importu drugi dokument. | Rozpoznaje ją po sprzedawcy i prosi o wystawcę. | ADR-055 §12 |
| R25 | Zmiana ujętego dokumentu mogła po cichu użyć stawki podstawowej ryczałtu. | Pyta o zgodę. | ADR-085 §3.2 |

Testy: `Review98c977dSqlTests` (na kodzie sprzed poprawek nie przechodzi żaden) oraz przypadki w testach kalkulatorów,
importu ze starego programu i formularza.

## Etap 2 — zgodność zapisu z tym, co widział użytkownik, kopie i pliki (wdrożony 2026-12-24)

| | Co było źle | Co robi program teraz | Opis reguły |
|---|---|---|---|
| R01 | CI pomijało testy instalacji na jednym komputerze, które nie potrzebują LocalDB. | Uruchamia je. | `CONTRIBUTING.md` |
| R05 | Podział groszy odliczenia mógł dać stawce kwotę ujemną. | Dzieli tylko to, co zostało. | ADR-085 §9 |
| R11 | Do deklaracji dało się dołączyć UPO innej deklaracji. | Porównuje numer i skrót pliku. | ADR-074 §6 |
| R12 | Koszt trafiał do księgi z kwotą VAT sprzed zmiany ewidencji. | Odrzuca zapis i prosi o nową propozycję. | ADR-082 §10 |
| R15 | Wznowiona kopia dostawała nowy skrót, także gdy plik się zmienił. | Sprawdza plik z zapisanym manifestem. | ADR-044, ADR-045 |
| R18 | Aktualizacja mogła zmienić bazę programu, zanim znalazła niezgodną bazę firmy. | Najpierw sprawdza wszystkie bazy. | ADR-091 |
| R20 | Prosty formularz nie wymieniał wszystkich niewidocznych danych. | Wymienia je. | ADR-092 §11.18 |
| R22 | Program mógł otworzyć albo nadpisać cudzy plik o tej samej nazwie. | Porównuje SHA-256 i zapisuje obok. | ADR-072 |
| R24 | Arkusz mógł mieć powtórzone albo brakujące wiersze. | Wykrywa zmianę listy i nie zapisuje arkusza. | ADR-057, ADR-094 |
| R26 | Zmiana daty pozycji przenosiła uwagi do innego wpisu przychodu. | Dopasowuje wpis po dacie i kwotach. | ADR-085 §9 |
| R27 | Wpis zbiorczy zapisywał dokument zmieniony po wczytaniu listy. | Pomija go z opisem. | ADR-082 §10, ADR-085 §9 |
| R28 | „Odznacz” zostawiało zaznaczone wiersze ukryte przez filtr. | Odznacza wszystkie. | ADR-082 §10 |

Testy: `Review98c977dSqlTests`, `CompanyBackupSqlTests`, `CompanyDeletionSqlTests`, `DeclarationSqlTests`, `PersonalSetupTests` oraz
testy kalkulatorów i ekranów.

## Etap 3 — sprawdzanie zależności, pliki, ponowienia i testy (wdrożony 2026-12-24)

| | Co było źle | Co robi program teraz | Opis reguły |
|---|---|---|---|
| R02 | CI ogłaszało brak podatności także po niepełnym raporcie. | Niepełny raport jest błędem. | `CONTRIBUTING.md` |
| R04 | Przy małej fakturze odliczenie 50% liczyło się jak pełne i zaniżało koszt. | Porównuje odliczenie ze stopką co do grosza. | ADR-082 §4 |
| R08 | Zgodna stopka zakrywała inną kwotę w nagłówku. | Rozstrzyga nagłówek; stopka tylko przy korekcie. | ADR-055 §12 |
| R13 | Ponowienie wysyłki deklaracji z innymi danymi zwracało stary wynik. | Odrzuca takie żądanie. | ADR-076 §7 |
| R14 | Plik uszkodzony w bazie plików był pokazywany i wysyłany. | Sprawdza SHA-256 i zgłasza uszkodzenie. | ADR-073 §5 |
| R16 | Odtworzenie zostawiało starszą bazę plików bez plików z kopii. | Dopisuje brakujące, a niepełny komplet odrzuca. | ADR-073 §5 |
| R17 | Awaria przy usuwaniu firmy gubiła jej NIP i REGON w rejestrze. | Zapisuje je przed usunięciem bazy. | ADR-045 |
| R23 | Po działaniu dłuższym niż minuta lista zostawała przy starym wyborze. | Czeka do końca działania. | ADR-092 §11.16 |
| R29 | Numer nadany po północy mógł mieć poprzedni rok. | Bierze dzień w Polsce. | ADR-049 §3.2a |
| R30 | Ponowienie zapisu dokumentu gubiło podpowiedź o fakturze z KSeF. | Zwraca całą odpowiedź. | ADR-049 §7.1 |
| R31 | Test pełnego programu mógł wskazać cudzą usługę i zostawiał swoje pliki po błędzie. | Szuka procesu potomnego i zawsze sprząta. | — |
| R32 | Przerwane przygotowanie zostawiało bazy testowe bez znacznika. | Usuwa bazy utworzone w tym przebiegu. | — |
| R33 | Dwóch zapisów reguły „różni się” nic nie porównywało. | Robi to test na tych samych dokumentach. | ADR-092 §5 |

Testy: `Review98c977dTests`, `Review98c977dSqlTests`, `CompanyRestoreSqlTests`, `CompanyDeletionSqlTests`,
`DeclarationSubmissionApiSqlTests` i `KpirEntryCalculatorTests`. Migracja bazy System: `CompanyOperationIdentifiers`.

# Poprawki po weryfikacji (2026-12-24)

Weryfikacja stanu `a151d04` wykazała, że część poprawek była niepełna. Na polecenie właściciela („Tak, wdrażaj”) uzupełniamy je w trzech
etapach.

## Etap 1 — ulga, stawki, UPO i kwoty (wdrożony 2026-12-24)

| | Czego brakowało | Co robi program teraz | Opis reguły |
|---|---|---|---|
| R04 | Bez stopki VAT odliczenie części VAT nadal mogło uchodzić za pełne. | Porównuje odliczenie z VAT pozycji. Gdy pozycje nie mają kwoty VAT, wstrzymuje wpis. | ADR-082 §4 |
| R06 | Po ujęciu ulgi dało się zmniejszyć albo wycofać wiersz, z którego wynikała. | Odrzuca zmianę, po której ulga przekraczałaby kwotę faktury. | ADR-069 §7.11 |
| R11 | Numer referencyjny dało się zmienić przy UPO dołączonym do poprzedniego numeru. | Pyta, czy odłączyć niepasujące UPO. Danych z bramki nie zmienia. | ADR-074 §6 |
| R25 | Zgoda na stawkę podstawową jednej pozycji obejmowała też nową pozycję, jeśli zmienił się układ faktury. | Rozpoznaje pozycję po treści i pyta o każdą nową. | ADR-085 §3.2 |
| R26 | Przy łączeniu wpisów przychodu uwagi znikały bez pytania. | Pokazuje, co by zniknęło, i czeka na zgodę. | ADR-085 §9 |

Migracja bazy firmy: `DeclarationUpoSource`.

## Etap 2 — dane kontrolne zapisu, archiwum i pliki firmy (wdrożony 2026-12-24)

| | Czego brakowało | Co robi program teraz | Opis reguły |
|---|---|---|---|
| R12 | Serwer przyjmował propozycję księgi bez stanu ewidencji VAT i wtedy niczego nie porównywał. | Odrzuca taki zapis. Bez stanu VAT przyjmuje tylko wpis ręczny. | ADR-082 §10 |
| R15 | Wznowione usuwanie firmy ufało liście lat w opisie archiwum. | Porównuje ją z bazą firmy, zanim usunie bazy. | ADR-045 |
| R16 | Odtworzenie zostawiało plik o uszkodzonej treści, choć kopia miała dobry. | Zastępuje go plikiem z kopii. Gdy oba są złe, wstrzymuje odtworzenie. | ADR-073 §5 |
| R27 | Wpis zbiorczy bez wersji dokumentu zapisywał go bez sprawdzenia. | Pomija taki dokument z opisem. | ADR-082 §10, ADR-085 §9 |

Testy: `CompanyRestoreSqlTests`, `Review98c977dSqlTests`.

## Etap 3 — podgląd, arkusz i testy (wdrożony 2026-12-24)

| | Czego brakowało | Co robi program teraz | Opis reguły |
|---|---|---|---|
| R22 | Podgląd HTML wybierała godzina zapisu, a plik bez skrótu — sama nazwa. | Tworzy podgląd przy każdym otwarciu, a plik bez skrótu pobiera z bazy. | ADR-072 |
| R24 | Zamiana wierszy po dwóch stronach granicy porcji nie była widoczna. | Odrzuca powtórzony wiersz i przed zapisem arkusza sprawdza całą listę drugi raz. | ADR-057, ADR-094 |
| R31 | Wczesna awaria testu instalacji zostawiała instancję i katalog, a cztery testy kreatora zostawiały je zawsze. | Każdy test instalacji sprząta według zapisu w swoim katalogu; raport próby zostaje. | — |
| R33 | Zgodność reguły „różni się” nie była sprawdzana bez stopki VAT i dla korekt. | Sprawdza ją test. Dwa zapisy reguły zostają świadomie: jeden w SQL dla listy, drugi dla dokumentu. | ADR-092 §5 |

Testy: `SheetExportTests`, `DeclarationsDesktopTests`, `PersonalFullProgramTests`, `PersonalSetupTests`, `Review98c977dSqlTests`.

# Domknięcie (2026-12-24)

Weryfikacja stanu `1f650e0` wskazała pięć niedomkniętych punktów, a przy poprawkach znalazł się szósty — import JPK. Właściciel zlecił
poprawienie wszystkich.

| | Czego brakowało | Co robi program teraz | Opis reguły |
|---|---|---|---|
| Import JPK_V7 | Plik mógł obniżyć kwoty faktury poniżej ulgi na złe długi ujętej w innym miesiącu, po wyborze „zastąp” i bez pytania. | Zostawia przy takiej fakturze wersję z Vatowca i wyjaśnia, którą ulgę wycofać, żeby przyjąć plik. | ADR-069 §7.11, §14.5 |
| R04 | Gdy żadna pozycja nie miała kwoty VAT, odliczenie znikało bez uwagi. | Wstrzymuje wpis przy każdym odliczeniu z nieznanym VAT pozycji oraz gdy brutto pokazuje VAT, którego pozycja nie podaje. | ADR-082 §4 |
| R15 | Po usunięciu bazy firmy zmiana listy lat w manifeście archiwum nie była widoczna. | Porównuje manifest ze skrótem zapisanym w zleceniu przed każdym dalszym usuwaniem. | ADR-045 |
| R16 | Bez bazy plików firmy uszkodzony plik z kopii był odtwarzany bez sprawdzenia. | Sprawdza pliki przed przełączeniem i wstrzymuje odtworzenie. | ADR-073 §5 |
| R22 | Tworzenie podglądu usuwało plik HTML użytkownika o tej samej nazwie. | Zapisuje podglądy w osobnym katalogu i tylko tam nadpisuje i usuwa pliki HTML. | ADR-072 §2.2 |
| R24 | Wiersz zmieniony przed pierwszym odczytem sum dawał arkusz z niezgodną sumą. | Przed zapisem rejestru VAT czyta ponownie wiersze, a potem sumy. | ADR-094 |

Testy: `VatImportConflictsTests`, `VatRegisterImportSqlTests`, `KpirEntryCalculatorTests`, `CompanyRestoreSqlTests`, `DeclarationsDesktopTests`,
`SheetExportTests`. Migracja bazy System: `ArchiveManifestSha`.
