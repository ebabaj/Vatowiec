# ADR-064: wizualizacja PDF faktur z KSeF generatorem Ministerstwa Finansów

Data: 2026-12-07. **Status: PRZYJĘTY przez właściciela 2026-12-07, wdrożony** (skrzynka
DOKUMENTY → Faktury z KSeF).

Powiązane: ADR-055 (skrzynka faktur z KSeF, oryginał XML w `ksef.Invoices`),
ADR-049 (tabele dokumentów — z nich da się zbudować plik FA(3)), wymagania KSEF-005/006.

## 1. Potrzeba

Po pierwszym teście pobierania z KSeF (2026-12-07, wszystkie faktury firmy pobrane)
właściciel potrzebuje wizualizacji faktury w PDF — czytelnego obrazu XML z kodem
weryfikacyjnym, takiego jak w aplikacjach MF.

## 2. Decyzje właściciela (2026-12-07)

1. **Używamy generatora MF**, nie projektujemy własnego wzoru.
   Źródło: https://github.com/CIRFMF/ksef-pdf-generator (licencja MIT, TypeScript, pdfmake).
2. **Nie przepisujemy kodu MF** (np. na C#) — każda poprawka MF wymagałaby ręcznego
   przenoszenia; MF wydaje poprawki co 2–4 tygodnie.
3. **Nie używamy gotowej binarki z forka** `Dzyszla/ksef-pdf-generator-win64`: exe budowany
   ręcznie poza CI, niepodpisany, z porzuconym narzędziem `pkg` i Node 18 (bez poprawek
   bezpieczeństwa od 2025), z własnymi zmianami kodu MF (format dat bez strefy
   `Europe/Warsaw`, ładowanie tłumaczeń).
4. **Budujemy własny exe z niezmienionego kodu MF.**

## 3. Rozwiązanie

### 3.1. `ksef-pdf.exe`

- `tools/ksef-pdf/Build-KsefPdf.ps1` pobiera kod MF z **przypiętego commita** (wydanie
  1.1.48, `d766b7b79486ed401cd40fac27402ffecd672bd7`), sprawdza licencję MIT i wersję,
  instaluje zależności dokładnie z `package-lock.json` MF (`npm ci --omit=dev
  --ignore-scripts`), łączy kod w jeden plik (esbuild 0.28.2, przypięty w
  `tools/ksef-pdf/package-lock.json`) i tworzy jeden plik wykonywalny oficjalnym
  mechanizmem Node.js `--build-sea` (Node 26.14.0 LTS, archiwum z przypiętym SHA-256,
  bez instalacji w systemie).
- Kod MF nie jest zmieniany. Jedyny nasz kod to nakładka `tools/ksef-pdf/cli.ts`:
  XML na standardowym wejściu, PDF na wyjściu, parametry `--ksef-number`, `--qr-url`,
  `--acquisition-date`, `--creator`, oraz zastępnik `FileReader` (API przeglądarki,
  którego Node nie ma).
- Exe nie przyjmuje opcji z `NODE_OPTIONS` (`execArgvExtension: none`), ma wyłączone
  Web Storage (kod przeglądarkowy sprawdza `localStorage`), nie łączy się z siecią
  i nie zapisuje plików.
- Wynik: `artifacts/ksef-pdf/` (poza repozytorium) — `ksef-pdf.exe`, `ksef-pdf.json`
  (wersje i SHA-256) i `licenses/` (Node.js, generator MF i wyłącznie pakiety, które
  esbuild faktycznie dołączył — według `--metafile`; czcionka Roboto, SIL OFL 1.1).
  Projekt API kopiuje je do `ksef-pdf\` w katalogu wyjściowym, jeżeli zostały zbudowane.
- Aktualizacja generatora MF: zmiana `$MfVersion`/`$MfCommit` w skrypcie, budowa, testy,
  przegląd licencji i wpis w tym ADR — świadomie, jak przy IbanNet.

### 3.2. Link weryfikacyjny (KOD I)

Według dokumentacji MF (https://github.com/CIRFMF/ksef-api/blob/main/kody-qr.md):
`{adres}/invoice/{NIP sprzedawcy}/{P_1 jako DD-MM-RRRR}/{SHA-256 pliku w Base64URL}`,
adresy: TEST `https://qr-test.ksef.mf.gov.pl`, DEMO `https://qr-demo.ksef.mf.gov.pl`,
PROD `https://qr.ksef.mf.gov.pl`. Faktura z numerem KSeF ma tylko KOD I (KOD II dotyczy
trybu offline). Link liczy VATowiec (`KsefVerificationLink`, C#), generator MF tylko
rysuje kod QR i numer KSeF pod nim.

- NIP sprzedawcy (Podmiot1) i P_1 czytamy z treści faktury (`KsefFa.Parse`); metadane
  KSeF tylko wtedy, gdy treści nie da się odczytać.
- Skrót liczymy z zapisanego oryginału `ksef.Invoices.Content`. Na prawdziwych fakturach
  z KSeF zgadza się ze skrótem `InvoiceHash` podanym przez KSeF (sprawdzone 2026-12-07).
- Środowisko KSeF bierzemy z bieżących ustawień firmy. Skrzynka nie zapamiętuje, z którego
  środowiska pobrano fakturę — po zmianie środowiska stare faktury dostaną link nowego.

### 3.3. API i klient

- `GET /api/v1/companies/{companyId}/ksef/invoices/{invoiceId}/pdf` — prawo
  `ViewDocuments`, jak odczyt oryginału XML. PDF powstaje przy każdym żądaniu, nic nie
  zapisujemy. Błędy: 404 `ksef_invoice_missing`, 422 `ksef_pdf_link_missing`,
  503 `ksef_pdf_unavailable` (brak exe na serwerze), 422 `ksef_pdf_failed` (stały opis
  po polsku; tekstu generatora nie pokazujemy — bywa techniczny albo zawiera treść faktury).
- `KsefPdfRenderer` (Infrastructure) uruchamia exe jako osobny proces: bez okna, limit
  czasu 30 s z ubiciem drzewa procesów, najwyżej 2 jednocześnie (`KsefPdf:*`
  w konfiguracji: `ExecutablePath`, `TimeoutSeconds`, `MaxConcurrency`). Treści faktury
  i komunikatów generatora nie zapisujemy w logach.
- API nadal nie łączy się z KSeF (ADR-055) — generator działa lokalnie na zapisanym XML.
- Klient: przycisk „Wizualizacja PDF” w DOKUMENTY → Faktury z KSeF. PDF trafia do
  `%TEMP%\Vatowiec\KSeF\{PID klienta}\{numer KSeF}.pdf` i otwiera się domyślnym programem PDF.
  PDF zawiera dane firmy, więc sprząta go `DocumentTempFiles` razem z innymi danymi firmy:
  przy wylogowaniu, zmianie firmy, wygaśnięciu sesji i odmowie dostępu (`ClearCompanyData`),
  przy zamknięciu programu, a przy starcie także katalogi programów, które już nie działają
  (np. po awarii). Osobny katalog na uruchomienie chroni pliki drugiego otwartego okna VATowca.
  Plik zablokowany przez przeglądarkę PDF zostaje usunięty przy następnym sprzątaniu.

## 4. Konsekwencje

- Serwer zawiera ~105 MB plik exe (cały Node.js). Budowa wymaga sieci (nodejs.org,
  github.com, npm) — robi ją skrypt, nie `dotnet build`. Bez zbudowanego exe API działa,
  a wizualizacja zwraca 503.
- Plik exe nie jest odtwarzalny co do bitu; `ksef-pdf.json` zapisuje skrót zbudowanego pliku.
- Generator obsługuje też FA(1), FA(2), FA_RR, PEF i UPO — udostępniamy na razie tylko
  faktury FA(3) (skrzynka KSeF, a od ADR-065 także dokumenty z tabel).
## 5. Poza zakresem (kolejne kroki do decyzji właściciela)

- ~~PDF dokumentów spoza KSeF i przycisk w formularzu dokumentu~~ — wdrożone w ADR-065
  (plik FA(3) z tabel albo oryginał z KSeF; `--ksef-number` i `--qr-url` w nakładce są
  od tego czasu opcjonalne, podawane razem albo wcale).
- Zapis środowiska KSeF przy pobranej fakturze; UPO; podpis exe; dołączenie exe do
  przyszłego pakietu instalacyjnego serwera.
