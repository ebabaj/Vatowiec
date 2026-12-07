# Wizualizacja PDF faktur z KSeF (ADR-064)

DOKUMENTY → Faktury z KSeF → **Wizualizacja PDF** otwiera PDF wskazanej faktury,
utworzony niezmienionym generatorem Ministerstwa Finansów
([CIRFMF/ksef-pdf-generator](https://github.com/CIRFMF/ksef-pdf-generator)) z kodem QR
(KOD I) i numerem KSeF. Decyzje i uzasadnienie: [ADR-064](adr/ADR-064-wizualizacja-pdf-faktur-ksef.md).

## Wizualizacja dokumentów (ADR-065)

DOKUMENTY → lista albo formularz dokumentu → **Wizualizacja PDF**. Serwer wybiera źródło:

- dokument pobrany z KSeF (powiązany ze skrzynką, która ma oryginał XML) — oryginał z KSeF
  z numerem i kodem QR; komunikat „Wizualizacja oryginału faktury z KSeF (numer).”, plik
  nazwany numerem KSeF;
- pozostałe — plik FA(3) zbudowany z tabel dokumentów (`KsefFaWriter`), sprawdzony
  oficjalnym XSD MF (`src/Modules/Core/Application/Schemas/FA3`), zawsze bez kodu QR; numer KSeF
  z nagłówka dokumentu (np. z FakturaXL) jest pokazany, jeśli dokument go ma. Kodu QR nie da się
  odtworzyć — link zawiera skrót oryginalnego pliku z KSeF, a plik z tabel ma inne bajty.

  Każdy PDF z tabel ma znak wodny: „WERSJA ROBOCZA” (dokument bez numeru KSeF) albo „KOPIA — NIE ORYGINAŁ
  Z KSeF” (numer KSeF jest, oryginału w skrzynce nie ma). Oryginał z KSeF — bez znaku.

Dokument bez powiązania ze skrzynką, ale z numerem KSeF faktury, która jest w skrzynce, też pokazuje
oryginał z KSeF.

Gdy danych nie wystarcza do wysłania do KSeF, przycisk jest nieaktywny, a dymek wylicza
braki (np. „Brak numeru faktury (P_2).”). Formularz ze zmianami pokazuje wersję zapisaną.
Pola FA(3) wynikają ze słowników firmy (rodzaje dokumentów — „Rodzaj faktury FA(3)”,
przypisania VAT do pól FA(3), rodzaje opisów, role stron, formy płatności) — braki
zwykle usuwa uzupełnienie słownika albo danych kontrahenta (NIP, adres rejestrowy).
Szczegóły: [ADR-065](adr/ADR-065-wizualizacja-pdf-dokumentow.md).

API: `GET …/documents/{id}/pdf-check` (dostępność i braki), `GET …/documents/{id}/pdf`
(nagłówek `X-Vatowiec-Pdf-Source: ksef|document`), prawo `ViewDocuments`.

## Budowa `ksef-pdf.exe`

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ksef-pdf\Build-KsefPdf.ps1
dotnet build Vatowiec.slnx -c Debug
```

Skrypt:

1. pobiera przenośny Node.js 26.14.0 do `%LOCALAPPDATA%\Vatowiec\Downloads` i sprawdza
   jego SHA-256 (nic nie instaluje);
2. pobiera generator MF z przypiętego commita i sprawdza wersję oraz licencję;
3. instaluje zależności z plików `package-lock.json` bez skryptów instalacyjnych;
4. łączy kod MF z nakładką `tools/ksef-pdf/cli.ts` (esbuild) i tworzy jeden plik exe
   (`node --build-sea`);
5. zbiera licencje dołączonych składników i sprawdza exe (`--version`).

Wynik jest w `artifacts\ksef-pdf\` (katalog nieśledzony). `dotnet build` kopiuje go do
`src\Server\Api\bin\Debug\net10.0\ksef-pdf\`. Bez zbudowanego exe API działa, a wizualizacja
zwraca błąd 503 „Na serwerze nie zainstalowano generatora wizualizacji PDF”.

## Aktualizacja generatora MF

1. Sprawdź nowe wydanie w repozytorium MF (zakładki/tagi, `changelog.md`).
2. W `Build-KsefPdf.ps1` ustaw `$MfVersion` i `$MfCommit` (pełny skrót commita wydania).
3. Zbuduj exe, uruchom testy (niżej) i obejrzyj kilka wizualizacji.
4. Przejrzyj `artifacts\ksef-pdf\licenses` (nowe pakiety, zmiany licencji), zaktualizuj
   `licenses/THIRD-PARTY-NOTICES.md` i ADR-064.

Aktualizacja Node.js: zmień `$NodeVersion` i `$NodeZipSha256` (wartość z oficjalnego
`https://nodejs.org/dist/v<wersja>/SHASUMS256.txt`). Aktualizacja esbuild: zmień wersję w
`tools/ksef-pdf/package.json` i odśwież `package-lock.json` (`npm install --package-lock-only
--ignore-scripts`).

## Ręczne użycie exe

```bat
ksef-pdf.exe --ksef-number <numer KSeF> --qr-url <link KOD I> < faktura.xml > faktura.pdf
ksef-pdf.exe < faktura.xml > faktura.pdf
ksef-pdf.exe --version
```

Przekierowania wykonuj w `cmd` (z PowerShell: `cmd /c "…"`) — przekierowanie `>` w Windows
PowerShell 5.1 zmienia bajty PDF.

Exe czyta XML ze standardowego wejścia i zapisuje PDF na standardowe wyjście; nie łączy się
z siecią i nie tworzy plików. Link KOD I liczy API (`KsefVerificationLink`).
Bez `--qr-url` PDF nie ma kodu QR, bez `--ksef-number` — numeru KSeF (`--qr-url` wymaga numeru).
Wizualizacja dokumentu z tabel (ADR-065) używa najwyżej samego numeru. `--watermark <tekst>` — znak wodny
(wbudowana opcja generatora MF).

## Konfiguracja API (opcjonalna)

```json
"KsefPdf": { "ExecutablePath": "", "TimeoutSeconds": 30, "MaxConcurrency": 2 }
```

Pusta ścieżka oznacza `ksef-pdf\ksef-pdf.exe` obok programu serwera.

## Testy

- `KsefPdfTests` — link weryfikacyjny (przykład z dokumentacji MF), skrót, brak exe.
- `KsefPdfTests.Renderer_BuildsPdfWithUnmodifiedMfGenerator` — prawdziwy exe na fikcyjnej
  fakturze; wymaga zbudowanego exe i `VATOWIEC_KSEF_PDF=1`.
- `KsefApiSqlTests` — endpoint PDF z atrapą generatora; `VATOWIEC_PRESERVED_VAT_SQL=1`.
- `KsefPdfTests.Renderer_BuildsPdfOfTableDocumentWithoutKsefNumber` — prawdziwy exe na pliku
  FA(3) z tabel (ADR-065); `VATOWIEC_KSEF_PDF=1`.
- `KsefFaWriterTests` — budowa FA(3) z tabel i zgodność z XSD MF (ADR-065).
