# ADR-073: magazyn plików firmy w osobnych bazach rocznych

Data: 2026-12-11. **Status: PRZYJĘTY i wdrożony** (właściciel: „Według roku akceptuję, wdrażaj.”, 2026-12-11; §5).

Powiązane: ADR-044/045 (provisioning, kopia, odtworzenie i usuwanie firmy — wykonuje usługa Operations), ADR-055
(oryginały XML z KSeF w `ksef.Invoices`), ADR-072 (tabela deklaracji), AGENTS.md §3 pkt 10–12, SPECYFIKACJA.md
(limit rozmiaru bazy SQL Server Express; „załączniki poza tabelami transakcyjnymi”).

## 1. Pytanie właściciela (2026-12-11)

> Zapisujmy plik również w bazie, zastanawiam się tylko, czy nie powinniśmy zrobić oddzielnej bazy na pliki. Dwa
> powody: żeby po 5 latach łatwiej było kasować, żeby można było rotować bazy, gdy będą za duże i trudne do
> backupowania w przyszłości.

## 2. Ocena

Osobna baza na pliki jest uzasadniona:

- **Rozmiar.** Pliki (XML deklaracji, UPO, później PDF, skany, załączniki) rosną szybciej niż dane. SQL Server Express
  ma limit rozmiaru jednej bazy (SPECYFIKACJA.md: 10 GB albo 50 GB zależnie od wydania — nie opieramy się na żadnym);
  limit dotyczy każdej bazy osobno, więc pliki w osobnych bazach nie zabierają miejsca danym firmy.
- **Usuwanie po terminie.** Gdy pliki są podzielone na roczne bazy, pozbycie się starego roku to usunięcie jednej
  bazy, bez wielkiego `DELETE` w bazie firmy. Termin przechowywania liczy się od końca roku, w którym upłynął termin
  płatności podatku (Ordynacja podatkowa art. 70 § 1 — do potwierdzenia przy wdrożeniu dla każdego rodzaju pliku);
  **o usunięciu decyduje użytkownik**, program najwyżej podpowiada, że rok można usunąć.
- **Kopie.** Stary rok plików zmienia się rzadko (np. spóźniona korekta) — kopiujemy go tylko po zmianie; codzienna
  kopia firmy obejmuje w praktyce bazę firmy i bieżący rok plików.

Koszt: zapis w dwóch bazach nie jest jedną transakcją, a odtworzenie firmy musi obejmować jej bazy plików. Rozwiązanie
w §3.

## 3. Propozycja

1. **Baza plików firmy na rok**: `Vatowiec_<Firma>_Pliki_<RRRR>` (nazwa jak ADR-045), na tej samej instancji co baza
   firmy (później dopuszczalnie innej). Rok = rok, którego dotyczy plik (deklaracja: rok okresu; korekta za 2026
   złożona w 2028 trafia do bazy 2026). Bazę zakłada usługa Operations (API nie ma prawa `CREATE DATABASE`, AGENTS
   §3 pkt 12) — przy pierwszej potrzebie albo z wyprzedzeniem na nowy rok.
2. **Tabela `files.Files`** w bazie plików: `Sha256` binary(32) PK, `Content` varbinary(max), `Size`, `ContentType`,
   `FileName`, `CreatedAtUtc`, aktor. Plik jest **niezmienny** (wyzwalacz jak `ksef.Invoices`) i identyfikowany
   skrótem — ten sam plik zapisany drugi raz nie zajmuje miejsca.
3. **Bez transakcji między bazami** (AGENTS §3 pkt 10): najpierw zapis pliku w bazie plików, potem wiersz w bazie
   firmy ze skrótem i rokiem bazy plików. Plik, do którego nic nie wskazuje (przerwany zapis), nie szkodzi; usuwa go
   tylko jawne sprzątanie.
4. **Katalog baz plików** w bazie firmy (`core.FileStores`: rok, nazwa bazy, stan — czynna / usunięta,
   data usunięcia, kto usunął). Usunięty rok zostaje w katalogu, a wiersze wskazujące jego pliki pokazują „plik
   usunięty po terminie”.
5. **Kopia, odtworzenie, usuwanie firmy** (ADR-044/045): kopia firmy obejmuje bazę firmy i bazy plików zmienione
   od ostatniej kopii; odtworzenie odtwarza komplet; usunięcie firmy usuwa także jej bazy plików.
6. **Zakres na start:** pliki deklaracji i UPO (ADR-072). Przeniesienie oryginałów XML z KSeF (`ksef.Invoices`)
   i przyszłych załączników do magazynu — osobna decyzja, nie w tym kroku.

## 4. Decyzja właściciela (2026-12-11)

Podział: **osobna baza plików na każdy rok** — „Według roku akceptuję, wdrażaj.”

## 5. Wdrożenie (2026-12-11)

- **Nazwy:** `CompanyDatabaseNames.FileStore(bazaFirmy, rok)` = `<baza firmy>_Pliki_<RRRR>`; kształt `…_Pliki_RRRR` jest
  zastrzeżony — żadna firma nie dostanie takiej nazwy bazy (`IsCompanyDatabase`).
- **Zakładanie:** rodzaj operacji `FileStore` w `ops.CompanyOperations` (migracja System `FileStoreOperationsAdr073`,
  najwyżej jedna aktywna na bazę). Zleca ją API przy pierwszym zapisie pliku roku (`CompanyFileStorage`), wykonuje
  usługa Operations: `CREATE DATABASE` ze znacznikami `Vatowiec.CompanyId`, `Vatowiec.FileStoreYear`,
  `Vatowiec.InstallationId`, migracje kontekstu `CompanyFilesDbContext` (`FileStoreInitialAdr073`), wiersz tożsamości
  `files.Store`, wpis w `core.FileStores` firmy. Istniejąca baza o tych samych znacznikach firmy i roku jest przyjmowana,
  inna — nigdy.
- **Pliki:** `files.Files` (klucz SHA-256, treść, rozmiar, typ, nazwa, aktor), wyzwalacze odrzucają zmianę pliku
  i tożsamości bazy. Limit 20 MB na plik. API otwiera bazę plików połączeniem bazy firmy z inną nazwą bazy — tylko
  nazwą zgodną z `IsFileStore` i po sprawdzeniu `files.Store`.
- **Kopia firmy** (zwykła i archiwalna przed usunięciem) obejmuje **wszystkie** aktywne bazy plików firmy: pliki
  `{kopia}_Pliki_{rok}.bak` obok kopii bazy firmy, każdy z `RESTORE VERIFYONLY` i SHA-256 w manifeście kopii
  (`fileStores`). Odstępstwo od §3 pkt 5 („tylko zmienione od ostatniej kopii”): komplet jest samodzielny, więc rotacja
  może usuwać kopie w całości, a odtworzenie nie zależy od innych kopii. Pomijanie niezmienionych lat — gdy rozmiar
  baz plików zacznie mieć znaczenie (podział na lata to umożliwia).
- **Rotacja i usuwanie kopii** usuwają kopie baz plików wymienione w manifeście (tylko w katalogu kopii firmy).
- **Odczyt** sprawdza SHA-256 treści (przegląd `98c977d`, R14). Plik niezgodny ze skrótem nie jest pokazywany, wysyłany
  ani porównywany: API zwraca 409 `file_store_corrupt` z radą, żeby odtworzyć go z kopii firmy.
- **Odtworzenie:** baza plików tej firmy, która już istnieje, zostaje i dostaje z kopii pliki, których nie ma (przegląd
  `98c977d`, R16 — mogła być starsza niż kopia). Plik, którego treść nie zgadza się ze skrótem, jest zastępowany plikiem z kopii.
  Gdy plik jest uszkodzony w kopii, a baza plików firmy nie ma jego dobrej treści albo w ogóle nie istnieje (np. odtworzenie usuniętej
  firmy), odtworzenie zatrzymuje się przed przełączeniem z kodem `file_store_damaged` i firma zostaje bez zmian. Uszkodzony plik nowszy od kopii zostaje uszkodzony; naprawia go też ponowne dodanie
  tego samego pliku (`CompanyFileStorage.Put`). Gdy komplet nie ma bazy plików któregoś aktywnego roku odtwarzanej
  firmy, odtworzenie zatrzymuje się z kodem `file_store_backup_missing`, a firma zostaje bez zmian. Brakującą bazę usługa odtwarza z kompletu do bazy roboczej, sprawdza (`DBCC CHECKDB`, znaczniki, `files.Store`,
  historia migracji — starsze schematy są migrowane), potem nadaje właściwą nazwę. Nazwa wynika z nazwy bazy firmy po
  odtworzeniu, a `core.FileStores` w odtwarzanej bazie dostaje tę nazwę. Plik z `_import` (inna instalacja) wymaga
  skopiowania także plików `…_Pliki_RRRR.bak` z manifestu. Kopie sprzed ADR-073 nie mają `fileStores` — odtwarza się
  sama baza firmy.
- **Usunięcie firmy** usuwa jej bazy plików i robocze bazy plików z odtwarzania — wyłącznie ze znacznikiem CompanyId
  usuwanej firmy.
- **Wdrożenie produkcyjne:** konto SQL API potrzebuje w bazach plików tych samych praw do odczytu i zapisu co w bazie
  firmy (zakłada je usługa Operations; w środowisku developerskim — uwierzytelnienie Windows).
- **Nie zrobiono:** usuwanie roku plików po terminie (stan „usunięta” w `core.FileStores` jest przygotowany),
  przeniesienie XML z KSeF do magazynu (§3 pkt 6).
- **Testy:** `DeclarationSqlTests` (zakładanie bazy roku przez Operations, deklaracja, UPO, niezmienność),
  `CompanyRestoreSqlTests.FileStore_IsPartOfTheBackupSet_DroppedWithTheCompany_AndRestoredFromArchive` (kopia z bazą
  plików, usunięcie firmy z archiwum, odtworzenie i odczyt pliku) — `VATOWIEC_PROVISIONING_SQL=1`.
