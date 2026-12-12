# ADR-077: Microsoft.Data.SqlClient 7.1.x przy EF Core 10 i plan platformy do .NET 12 LTS

Status: PRZYJĘTY (2026-12-12, decyzja właściciela: „Akceptuję wariant A”) — wdrożony 2026-12-12 (§6)
Powiązane: [raport etapu stabilizacyjnego 3](../stabilizacja-etap-3.md) §7.4 i §11 pkt 1 (licencja `msalruntime`),
ADR-025 (zależności zewnętrzne i ich licencje), ADR-047 (certyfikat serwera), AGENTS.md §9 (licencje).

## 1. Kontekst

EF Core 10.0.16 zależy od `Microsoft.Data.SqlClient` 6.1.8. Linia 6.x zawiera w pakiecie głównym uwierzytelnianie
Microsoft Entra ID: `Azure.Core`, `Azure.Identity`, `System.ClientModel`, `Microsoft.Identity.Client` (MSAL, z `Broker`
i `Extensions.Msal`) oraz `Microsoft.Identity.Client.NativeInterop` z biblioteką natywną `msalruntime.dll`. Warunki
licencyjne NativeInterop (pkt 3e) zabraniają jej rozpowszechniania — a trafiała do publikacji API i usługi Operations,
więc do przyszłego instalatora serwera.

**VATowiec nie przewiduje uwierzytelniania SQL Server przez Microsoft Entra ID** (decyzja właściciela 2026-12-12).
Połączenia z SQL Server uwierzytelnia Windows; kod nie używa `Authentication=Active Directory…`,
`SqlAuthenticationProvider` ani `AccessToken` połączenia.

SqlClient 7.0 (marzec 2026) wydzielił uwierzytelnianie Entra ID do osobnego pakietu
`Microsoft.Data.SqlClient.Extensions.Azure`; pakiet główny nie zależy już od Azure ani MSAL.

## 2. Rozważone warianty

**A. EF Core 10 + bezpośrednie odwołanie do SqlClient 7.1.2.** EF Core 10 wymaga SqlClient `>= 6.1.8` (bez górnej
granicy), więc NuGet przyjmuje 7.1.2. Zmiany niezgodne 7.0–7.1 (ukryte wyliczenia `IoControlCodeAccess`
i `IoControlTransferType`, przestarzałe `ActiveDirectoryPassword` i `TransparentNetworkIPResolution`, usunięte
`Type System Version=SQL Server 2000`) nie dotyczą kodu VATowca. `AssemblyVersion` 7.0.0.0 — w .NET bez przekierowań
powiązań.

**B. Migracja do .NET 11 i EF Core 11** (EF Core 11 sam wymaga SqlClient 7.1.2). Odrzucona:

- .NET 11 (STS) i .NET 10 (LTS) mają **ten sam koniec wsparcia — 14.11.2028** (`releases-index.json` dotnet/core).
  Przed tą datą i tak trzeba przejść na .NET 12 LTS (planowany listopad 2027) — droga 10 → 11 → 12 to dwie migracje,
  10 → 12 jedna.
- EF Core 11 działa wyłącznie na `net11.0`; Avalonia obsługuje .NET 11 dopiero od 12.2 (mamy 12.1.4); IbanNet,
  libphonenumber i Avalonia publikują kompilacje tylko dla wersji LTS (net8/net10).
- Nakład 2–4 dni i ryzyko średnie: nowe ostrzeżenia analizatorów przy `TreatWarningsAsErrors`, możliwe różnice modelu
  EF 11 (wyjątek `PendingModelChangesWarning` w `MigrateAsync` usługi Operations), nazwy klas nowych migracji
  `_RRRR…_Nazwa` (CA1707), x86-64-v2 jako minimum procesora, koniec wsparcia Windows Server 2012/2012 R2.
  Poziom zgodności 160 (domyślny w EF 11) nie byłby problemem — bazy VATowca mają 170 (SQL Server 2025).
- Jedyną korzyść EF Core 11 dla problemu licencji — SqlClient 7.x — daje wariant A bez zmiany platformy.

**C. Wykluczenie zasobów `msalruntime` z publikacji przy SqlClient 6.1.x.** Odrzucone: pakiety Azure/MSAL zostałyby
w programie, a wykluczanie plików z zależności jest kruche przy aktualizacjach.

## 3. Decyzja

1. `Microsoft.Data.SqlClient` **7.1.2** jest wskazany w `Directory.Packages.props` i bezpośrednio w
   `Vatowiec.Core.Infrastructure` (projekt z EF Core; API, Operations, DatabaseTools i testy dostają go przechodnio).
   EF Core zostaje w wersji 10.
2. **Utrzymujemy SqlClient w linii 7.1.x.** Aktualizacje poprawkowe i bezpieczeństwa w tej linii (7.1.3, 7.1.4…) są
   dozwolone — po buildzie i pełnej regresji (z runnerem SQL). **Przejście na kolejną linię (7.2, 8.0 i dalsze)
   wymaga analizy zgodności** z EF Core 10 i notatkami wydania; np. 8.0 zmienia domyślnie budżet czasu oczekiwania
   puli połączeń i domyślne `MultiSubnetFailover=true`.
3. **Nie dodajemy** `Microsoft.Data.SqlClient.Extensions.Azure` ani innych pakietów Entra ID bez decyzji właściciela
   i ponownej analizy licencji.
4. Platforma: zostajemy na **.NET 10 LTS i EF Core 10**; kolejna migracja platformy — **bezpośrednio do .NET 12 LTS**
   (EF Core 12), przed końcem wsparcia .NET 10 (14.11.2028). Przy tej migracji SqlClient wróci pod kontrolę wersji
. Dependabot (decyzja właściciela 2026-12-12, „dodaj”) co tydzień proponuje **tylko poprawki** SqlClient w linii
   7.1.x (`.github/dependabot.yml`: `allow` z pominięciem `semver-major` i `semver-minor`), bez automatycznego scalania;
   PR wymaga buildu i pełnej regresji z runnerem SQL przed scaleniem. Nową linię zgłasza tylko analiza z pkt 2.

## 4. Licencje

- SqlClient 7.1.2, `Extensions.Abstractions` 7.1.2, `Internal.Logging` 7.1.2, `Microsoft.Bcl.Cryptography` 9.0.21,
  `Microsoft.IdentityModel.*` 8.16.0 (w SqlClient — atestacja enklaw Always Encrypted) — MIT.
- **`Microsoft.Data.SqlClient.SNI.runtime` 7.1.2** (`Microsoft.Data.SqlClient.SNI.dll`, natywna, tylko Windows) —
  „Microsoft Software License Terms — Microsoft.Data.SqlClient.SNI Library”, tekst identyczny jak w 6.0.3. Biblioteka
  jest „Distributable Code” (pkt 3): wolno ją rozpowszechniać w postaci wynikowej **jako część aplikacji, nie osobno**,
  pod warunkiem: objęcia dystrybutorów i użytkowników końcowych warunkami chroniącymi ją co najmniej tak jak ta
  licencja, zwolnienia Microsoft z odpowiedzialności za roszczenia związane z dystrybucją lub użyciem aplikacji (poza
  roszczeniami dotyczącymi wyłącznie samej niezmienionej biblioteki), nieużywania znaków towarowych Microsoft i
  nieusuwania informacji Microsoft. Pakiet nie ma osobnego pliku ThirdPartyNotices. Tekst licencji jest w
  `licenses/Microsoft.Data.SqlClient.SNI/LICENSE.txt`, opis w `licenses/THIRD-PARTY-NOTICES.md`; `Directory.Build.targets`
  kopiuje go do wyników budowania i publikacji API i Operations. **Przyszły instalator serwera** musi zawierać ten
  tekst i przedstawić go użytkownikowi razem z licencją VATowca (MIT obejmuje tylko kod VATowca). Zwolnienie Microsoft
  z odpowiedzialności jest zobowiązaniem rozpowszechniającego (właściciela), tak jak przy wersji 6.0.3.
- Usunięto wpis i plik licencji `Microsoft.Identity.Client.NativeInterop` — biblioteka nie jest już rozpowszechniana.

## 5. Ryzyko

Microsoft nie deklaruje wprost zgodności EF Core 10 z SqlClient 7.x (EF Core 10 testowano z 6.x). Ryzyko ograniczają:
pełna regresja (§6), brak użycia zmienionych API, to, że 7.1.2 jest wersją wymaganą przez EF Core 11, oraz zasada
§3 pkt 2. Przy każdej aktualizacji EF Core 10.0.x sprawdzić,
czy nie wymaga innej wersji SqlClient (`dotnet list package --include-transitive`).

## 6. Wdrożenie i weryfikacja (2026-12-12)

- `Directory.Packages.props`, `Vatowiec.Core.Infrastructure.csproj`, `Directory.Build.targets`,
  `licenses/THIRD-PARTY-NOTICES.md`, AGENTS.md; raport etapu 3 — sprawa `msalruntime` rozstrzygnięta.
- **Czysta publikacja Release** (`win-x64`, `--self-contained true`, bez przycinania, jak skrypt wydania Personal;
  przed publikacją usunięte `bin/Release` i `obj/Release` projektów serwera) przed i po zmianie:

  | Katalog | Przed (SqlClient 6.1.8) | Po (7.1.2) |
  |---|---|---|
  | API | 403 pliki, 237 MB | 396 plików, 229 MB |
  | Operations | 390 plików, 134 MB | 383 pliki, 127 MB |

  Z obu katalogów zniknęły: `msalruntime.dll`, `Microsoft.Identity.Client.dll`, `…Broker.dll`,
  `…Extensions.Msal.dll`, `…NativeInterop.dll`, `Azure.Core.dll`, `Azure.Identity.dll`, `System.ClientModel.dll`,
  `System.Memory.Data.dll`, `Microsoft.Bcl.AsyncInterfaces.dll`. Doszły: `Microsoft.Data.SqlClient.Extensions.Abstractions.dll`,
  `Microsoft.Data.SqlClient.Internal.Logging.dll`, `Microsoft.Bcl.Cryptography.dll`. W plikach `*.deps.json` brak
  odwołań do Azure/MSAL; `Microsoft.Data.SqlClient.dll` 7.1.2.26316, `Microsoft.Data.SqlClient.SNI.dll` 7.1.2.0.
- Build Debug (także `--no-incremental`): 0 ostrzeżeń, 0 błędów. Testy bez SQL (bez Personal): 954 zaliczone,
  0 niezaliczonych, 195 pominiętych (jak przed zmianą). Pełny runner SQL (`DatabaseTools test`): 184/184 zaliczone, 0 pominiętych, kod wyjścia 0.
  `dotnet list package --vulnerable --include-transitive`: brak podatnych pakietów. `dotnet format --verify-no-changes`
  i `git diff --check`: bez uwag.
