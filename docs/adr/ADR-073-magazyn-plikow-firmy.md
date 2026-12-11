# ADR-073: magazyn plików firmy w osobnych bazach rocznych

Data: 2026-12-11. **Status: PROPOZYCJA** (do akceptacji właściciela; bez migracji).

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

## 4. Otwarte pytania do właściciela

1. Podział: osobna baza plików na każdy rok (propozycja), czy jedna baza plików na firmę, a nowa dopiero gdy urośnie?
