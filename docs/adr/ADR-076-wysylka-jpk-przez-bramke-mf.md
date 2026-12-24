# ADR-076: Wysyłka plików JPK_V7 przez bramkę MF z podpisem

Status: PRZYJĘTY (2026-12-11, „akceptuję, wdrażaj”) — wdrożone kroki 1–5 z §9 (§12); krok 6 (próby właściciela) i 7 przed nami
Powiązane: ADR-072 (tabela deklaracji), ADR-073 (baza plików), ADR-074 (status i UPO z bramki), ADR-075 (generator
JPK_V7), ADR-055 (klucz publiczny usługi Operations), ADR-046 (miejsce logiki).

## 1. Kontekst

Polecenie właściciela (2026-12-11): „automatyczna wysyłka plików przez bramkę MF, z możliwością podpisania
a) kwotą przychodu z odpowiedniego roku, b) profilem zaufanym, c) certyfikatem podpisu kwalifikowanego” — ze
sprawdzeniem, czy są gotowe biblioteki.

Dziś Vatowiec wytwarza plik (ADR-075), zapisuje go w tabeli deklaracji (ADR-072), a status i UPO pobiera sama usługa
Operations po numerze referencyjnym wpisanym przez użytkownika (ADR-074). Brakuje wysyłki. AGENTS.md §4: wyliczenie
JPK jest oddzielone od podpisu, wysyłki i pobierania UPO — ten ADR dotyczy tylko podpisu i wysyłki.

Źródło: „Specyfikacja interfejsów usług JPK” 5.8.0 (MF, w `materiały/`), rozdz. 1.2–2.2. Nie zgadujemy formatu:
schemat `InitUpload`, certyfikaty klucza publicznego MF (produkcja i test) i schemat danych autoryzujących
`SIG-2008_v2-0.xsd` wbudujemy jako oficjalne pliki MF (bajtowo, SHA-256 w README), tak jak XSD JPK_V7.

## 2. Przebieg wysyłki według specyfikacji MF

1. Plik JPK → archiwum ZIP (DEFLATE, jeden plik, bez dzielenia ZIP), podział binarny na części po 60 MB.
2. Losowy klucz AES-256 i wektor IV (16 B); każda część szyfrowana AES-256-CBC, PKCS#7.
3. Klucz AES szyfrowany RSA (PKCS#1, „ECB”) certyfikatem klucza publicznego MF właściwego środowiska.
4. Plik metadanych `InitUpload` (XML wg schematu MF): typ `JPK`, wersja `01.02.01.20160617`, zaszyfrowany klucz,
   `FormCode` z `kodSystemowy`/`wersjaSchemy` pliku, nazwa i rozmiar, SHA-256 całego pliku (Base64), IV, lista części
   (nazwa `….xml.zip.001.aes`, długość, MD5 w Base64).
5. Uwierzytelnienie metadanych — **jedno** z: podpis kwalifikowany, podpis zaufany (XAdES-BES, RSA-SHA256, dwie
   referencje: `SignedProperties` i cały dokument) albo element `AuthData` z danymi autoryzującymi (dokument
   `SIG-2008` zaszyfrowany tym samym kluczem AES, Base64). Nie wolno łączyć podpisu z danymi autoryzującymi (kod 137).
   Dla JPK_V7M(3)/V7K(3) MF dopuszcza wszystkie trzy sposoby.
6. `POST api/Storage/InitUploadSigned` (≤ 100 KB) → `ReferenceNumber`, `TimeoutInSec`, adresy i nagłówki
   `Put Blob` dla każdej części.
7. `PUT` każdej części do Azure Storage — wyłącznie adresy pasujące do wzorca ze specyfikacji
   (`https://taxdocumentstorageNN.blob.core.windows.net/…`; inny adres = przerwanie wysyłki).
8. `POST api/Storage/FinishUpload` z numerem referencyjnym i nazwami części.
9. Dalej bez zmian: `Status` i UPO — usługa Operations (ADR-074).

## 3. Gotowe biblioteki — wynik sprawdzenia

| Potrzeba | Wynik | Decyzja |
|---|---|---|
| Szyfrowanie, ZIP, RSA, MD5/SHA-256 | Wbudowane w .NET (`System.Security.Cryptography`, `System.IO.Compression`) | Bez nowych pakietów |
| Podpis XAdES-BES w .NET | FirmaXadesNet / FirmaXadesNetCore — licencja GPL albo niejasna (projekt bazowy GPLv3), ostatnia wersja NuGet z 2018 r.; Chilkat — komercyjny | **Nie używamy.** Najpierw podpis pliku metadanych poza programem (§4.2, jak FakturaXL); później własna, mała implementacja XAdES-BES na `System.Security.Cryptography.Xml` (`SignedXml`, część .NET na licencji MIT): wymagane są tylko dwie referencje i `SignedProperties` |
| Klucz na karcie kwalifikowanej | Polskie karty (np. Certum, KIR Szafir) i podpis w chmurze (np. SimplySign) mają sterowniki Windows, dzięki którym certyfikat jest w magazynie certyfikatów bieżącego użytkownika; PIN pyta sterownik karty | Certyfikat z magazynu Windows (`X509Store CurrentUser\My`). PKCS#11 (`Pkcs11Interop`, Apache-2.0) — dopiero gdy trafi się karta bez sterownika Windows |
| Podpis zaufany (profil zaufany) przez API | Węzeł Podpisu / TpSigning5 (Ministerstwo Cyfryzacji) — integracja wyłącznie dla systemów podmiotów publicznych, po procedurze integracji | **Brak drogi dla Vatowca.** Podpis zaufany ręcznie przez stronę gov.pl „Podpisz dokument elektronicznie” — §4.2 |
| Gotowy klient bramki JPK w C# | Nie znaleziono otwartej biblioteki (są tylko przykłady komercyjnego Chilkat) | Własny klient na podstawie specyfikacji 5.8.0 (jak `JpkGatewayClient` z ADR-074) |

## 4. Sposoby uwierzytelnienia

### 4.1. Dane autoryzujące (kwota przychodu)

- Tylko gdy **podatnik jest osobą fizyczną** (forma działalności kontrahenta 0 = „Osoba fizyczna”, ADR-067). Spółka
  podpisuje kwalifikowanym albo zaufanym. Podstawę prawną (rozporządzenie MF w sprawie sposobu przesyłania deklaracji
  i rodzajów podpisu) sprawdzimy przed wdrożeniem; serwisy branżowe są zgodne co do zasady.
- Dane: NIP, pierwsze imię, nazwisko, data urodzenia — z kontaktu „Właściciel” (te same co w `Podmiot1`, ADR-067);
  **kwota przychodu z zeznania rocznego za rok o dwa lata wcześniejszy niż rok wysyłki** (wysyłka w 2026 r. → przychód
  za 2024 r.), z groszami, bez zaokrąglenia; przy wspólnym rozliczeniu tylko własny przychód. Program podpowiada rok
  w oknie wysyłki. Zasadę roku sprawdzimy w źródle MF przed wdrożeniem.
- **Kwotę program zapamiętuje dla firmy i roku zeznania, bez szyfrowania** (decyzja właściciela 2026-12-11:
  „Zapamiętuj… przecież to będzie łatwe do sprawdzenia w programie za 2 lata, albo jak zaimportujemy stare dane”) —
  kwota wynika z ksiąg firmy, więc kto widzi bazę firmy, i tak ją pozna. Wpis raz w roku: w oknie wysyłki (prawo
  `SubmitDeclarations`) albo w Ustawieniach firmy → Podatki (`ManageCompanyTaxSettings`, administrator instalacji);
  przy kolejnych wysyłkach program podstawia ją sam. Pokazujemy ją tylko z jednym z tych praw (nie z samym odczytem
  dokumentów); zmiana w historii parametrów firmy jak inne parametry podatkowe; nie trafia do logów aplikacji.
  Gdy Vatowiec będzie miał dane PIT firmy (własne albo zaimportowane), może kwotę **podpowiedzieć** — do potwierdzenia,
  bo musi być równa kwocie z złożonego zeznania.
- Operations czyta kwotę z bazy firmy przy budowie `AuthData` (dokument `SIG-2008` istnieje tylko zaszyfrowany kluczem
  paczki); nie potrzeba przekazywania jej przez klucz publiczny usługi.
- Błąd danych (kod bramki 419 i pokrewne) → komunikat po polsku, co sprawdzić (kolejność imienia i nazwiska, data,
  kwota z groszami).

### 4.2. Podpis pliku metadanych poza programem (podpis zaufany albo kwalifikowany)

Bez publicznego API podpisu zaufanego dla firm (§3), więc ręcznie, w programie prowadzonym krok po kroku — **tak samo
robi FakturaXL** (uzupełnienie 2026-12-11: właściciel pokazał plik `metadane_jpk_do_podpisu_….xml` z FakturaXL —
podpisuje się wyłącznie plik metadanych `InitUpload`, nie plik JPK; układ pliku zgodny ze specyfikacją 5.8.0):

1. Program zapisuje plik metadanych `metadane_jpk_do_podpisu_<deklaracja>.xml` w `Raporty\JPK` i otwiera stronę
   podpisu gov.pl albo katalog z plikiem.
2. Użytkownik podpisuje go profilem zaufanym (gov.pl) **albo podpisem kwalifikowanym we własnym programie dostawcy**
   (np. Szafir, proCertum SmartSign) i zapisuje podpisany plik.
3. W programie: „Wskaż podpisany plik” → program sprawdza, że to ten sam `InitUpload` (te same elementy co
   przygotowane; w wersji Enveloped — `ds:Signature` w dokumencie, w Enveloping — dokument wewnątrz podpisu,
   także w Base64) z podpisem XAdES — i zleca wysyłkę.

Plik metadanych nie zawiera danych podatnika (zaszyfrowany klucz, skróty, nazwy plików), więc może leżeć w katalogu
raportów. Podpisany plik pasuje tylko do tej jednej paczki (klucz, IV, MD5 części) — dlatego Operations trzyma
zaszyfrowane części do wysłania, a nowe przygotowanie paczki wymaga nowego podpisu.

Podpis zaufany ma postać XAdES; bramka go przyjmuje (specyfikacja wymienia go wprost). Czy plik z gov.pl i z programów
dostawców przechodzi bez zmian — sprawdzi właściciel na środowisku testowym MF.

### 4.3. Podpis kwalifikowany w programie (wygoda, krok późniejszy)

Droga z §4.2 obsługuje podpis kwalifikowany bez kodu podpisu w Vatowcu. Podpis wprost w programie oszczędza
zapisywanie i wskazywanie pliku:

- Okno wyboru certyfikatu z magazynu Windows (tylko ważne certyfikaty z kluczem prywatnym i RSA — MF wymaga
  RSA-SHA256; certyfikat EC → komunikat). PIN — okno sterownika karty.
- Podpis składa **program na komputerze użytkownika** (karta jest w jego czytniku); serwer nigdy nie dostaje klucza.
  XAdES-BES w wersji Enveloped: `ds:Signature` w `InitUpload`, referencja do całego dokumentu (transformacja enveloped)
  i do `SignedProperties` (czas podpisu, skrót certyfikatu). Bez znacznika czasu (BES-T) — specyfikacja go nie wymaga.
- Zapis w historii: kto podpisał (podmiot i numer certyfikatu, wystawca), bez klucza.
- Podpis spółki przez osobę bez prawa reprezentacji wymaga pełnomocnictwa UPL-1 — to sprawa użytkownika; program tego
  nie sprawdza (MF odrzuci plik, komunikat to wyjaśni).

## 5. Gdzie co się dzieje

| Krok | Kto | Dlaczego |
|---|---|---|
| Przygotowanie paczki (ZIP, AES, RSA, `InitUpload`, `AuthData`) | Usługa **Operations** | Jak ADR-074: tylko Operations łączy się z MF; środowisko bramki z Ustawień instalacji (§6a); zaszyfrowane części trzyma do wysłania |
| Podpis kwalifikowany / podpis zaufany | **Program** użytkownika | Karta i profil zaufany są u użytkownika |
| Zlecenie, prawa, zapis podpisanego `InitUpload`, historia | **API** | API nie łączy się z MF (jak w ADR-055/074) |
| `InitUploadSigned`, `Put Blob`, `FinishUpload` | Usługa **Operations** | Ponowienia i wznowienie po zamknięciu programu; jedno miejsce integracji z MF |
| Status i UPO | Usługa **Operations** (ADR-074) | Bez zmian; status pytany w środowisku zapisanym przy wysyłce |

Przebieg w programie: „Wyślij do MF…” → wybór sposobu → API zleca przygotowanie (409 `jpk_submission_pending`, program
ponawia jak przy bazie plików) → dla podpisu program pobiera `InitUpload`, podpisuje i odsyła → Operations wysyła →
deklaracja ma status „Wysłany”, numer referencyjny i datę; UPO dochodzi samo (ADR-074).

Odrzucona alternatywa: wysyłka wprost z programu. Prostsza, ale rozbiłaby integrację z MF na dwa miejsca, nie dałaby
wznowienia po zamknięciu programu i obeszłaby zasadę, że sieć zewnętrzną obsługuje usługa Operations.

## 6. Dane

- Baza firmy, nowa tabela `tax.DeclarationSubmissions` (jedna wysyłka = jedna próba): deklaracja, sposób (`AuthData`,
  `TrustedProfile`, `Qualified`), środowisko (`Production`/`Test`), stan (przygotowanie → do podpisu → gotowa →
  wysyłanie → wysłana / błąd), niepodpisany i podpisany `InitUpload`, numer referencyjny, kod i opis błędu bramki,
  dane certyfikatu podpisującego, daty, aktor, `RowVersion`.
- Baza firmy, nowa tabela `tax.AuthorizationIncomes`: rok zeznania, kwota przychodu (`decimal(18,2)`), `RowVersion`;
  zmiany w historii parametrów podatkowych firmy (§4.1).
- Zaszyfrowane części paczki — w katalogu roboczym usługi Operations (`Operations:SubmissionRoot`), usuwane po
  `FinishUpload` albo po wygaśnięciu; to dane przejściowe, nie pliki firmy (ADR-073 nie dotyczy). Kopia firmy ich nie
  obejmuje.
- `tax.Declarations` bez nowych kolumn: wysyłka ustawia status „Wysłany”, numer referencyjny i datę wysłania jak dziś
  ręcznie; środowisko testowe zapisujemy, żeby status był pytany tam, gdzie wysłano.
- Zlecenie dla Operations przez `ops.CompanyOperations` (nowy rodzaj, jak `FileStore`).

## 6a. Środowisko bramki (TEST / PRODUKCJA)

Decyzja właściciela 2026-12-11 (zrzut ekranu Ustawień instalacji): środowisko bramki JPK ustawia się **w Ustawieniach
instalacji → Integracje zewnętrzne**, jako kolejna usługa obok GUS, MF, VIES — „Bramka JPK MF”, wiersz
`security.RegistryConfigurations` (ADR-029): środowisko TEST/PRODUKCJA, dozwolone wyłącznie oficjalne adresy
`https://test-e-dokumenty.mf.gov.pl/` i `https://e-dokumenty.mf.gov.pl/`, PRODUKCJA tylko po „Świadomie zatwierdzam
PRODUKCJĘ” przez administratora instalacji, zapis z CSRF, wersją i audytem. Nowy wiersz — TEST (jak pozostałe usługi).

- Usługa Operations czyta to ustawienie z bazy System przy każdym przygotowaniu paczki (świeży odczyt, bez restartu);
  ustawienie `JpkGateway:Environment` z konfiguracji Operations (ADR-074) przestaje sterować wysyłką.
- Wysyłka zapamiętuje środowisko; status i UPO są pytane tam, gdzie wysłano. Numer referencyjny wpisany ręcznie
  (wysyłka poza Vatowcem, ADR-074) — według ustawienia instalacji, jak dziś według konfiguracji.
- Wysyłka na TEST nie jest złożeniem deklaracji: okno wysyłki ma wyraźny napis „TEST”, deklaracja zostaje
  „Wytworzona”, a próba jest widoczna w historii wysyłek z numerem referencyjnym i odpowiedzią bramki.

## 7. Bezpieczeństwo i jednokrotność

- **Bez podwójnej wysyłki:** po `InitUploadSigned` każda próba ma numer referencyjny; gdy zerwie się połączenie przy
  `FinishUpload`, Operations najpierw pyta `Status` po tym numerze, a nie wysyła od nowa. Ponowienie `Put Blob` tylko
  w tej samej sesji (do `TimeoutInSec`). Nową wysyłkę tej samej deklaracji użytkownik zleca świadomie (ostrzeżenie,
  że poprzednia jest w toku albo wysłana).
- Wysłać można tylko deklarację „Wytworzony” w formie JPK_V7M(3)/V7K(3), której plik jest w bazie plików i ma zgodny
  skrót. Pliki dodane z zewnątrz (ADR-072 §2.4) — także, jeśli to JPK_V7(3).
- Ponowienie zlecenia z tym samym kluczem operacji zwraca zapisany wynik tylko dla tej samej deklaracji, sposobu
  podpisu, kwoty i środowiska bramki. Inne dane pod tym samym kluczem to 409 `operation_payload_mismatch`
  (przegląd `98c977d`, R13).
- Żadnych danych podatnika, kwoty ani podpisanych plików w logach; HTTPS bez przekierowań, TLS jak w specyfikacji.
- Środowisko testowe MF jest wyraźnie oznaczone w oknie wysyłki („TEST — nie jest złożeniem deklaracji”).
- Testy automatyczne wyłącznie na atrapie bramki i certyfikacie samopodpisanym; prawdziwe wysyłki (TEST i produkcja)
  wykonuje właściciel.

## 8. Prawa

Nowe prawo firmy **„Wysyłka deklaracji” (`SubmitDeclarations` = 16384)**, wymagające `ViewDocuments`,
nienadawane automatycznie — wysłanie deklaracji do urzędu to czynność prawna, inna niż edycja dokumentów
(**decyzja właściciela 2026-12-11: „Tak, nowe prawo”**; `EditDocuments` nie wystarcza).

## 9. Kroki wdrożenia (po akceptacji)

1. Oficjalne pliki MF (schemat `InitUpload`, certyfikaty klucza publicznego produkcja/test, `SIG-2008_v2-0.xsd`),
   budowa paczki i `InitUpload` w `Core.Application` z testami (w tym przykład podpisanych metadanych z dokumentacji MF).
2. Sprawdzenie podpisanego pliku metadanych (Enveloped/Enveloping, ten sam `InitUpload`) z testami na certyfikacie
   samopodpisanym.
3. Migracja firmy (`tax.DeclarationSubmissions`), API i zlecenia `ops.CompanyOperations`.
4. Klient bramki (`InitUploadSigned`, `Put Blob`, `FinishUpload`) w Operations, na atrapie.
5. Okno wysyłki w programie: dane autoryzujące i podpis pliku metadanych poza programem (§4.2).
6. Próba właściciela na środowisku testowym MF, potem produkcja.
7. Podpis kwalifikowany wprost w programie (§4.3) — po sprawdzeniu kroków 1–6.

## 10. Do decyzji właściciela

1. ~~Prawo do wysyłki~~ — rozstrzygnięte 2026-12-11: nowe `SubmitDeclarations` (§8).
2. ~~Kwota przychodu~~ — rozstrzygnięte 2026-12-11: zapamiętana dla firmy i roku, bez szyfrowania (§4.1).
3. ~~Środowisko testowe MF~~ — rozstrzygnięte 2026-12-11: w Ustawieniach instalacji → Integracje zewnętrzne (§6a).

## 11. Poza zakresem

Inne struktury niż JPK_V7(3), np. JPK_FA (JPK_PKPIR, JPK_EWP i JPK_ST idą tym samym mechanizmem od 2026-12-19, [ADR-088](ADR-088-pliki-jpk-pkpir-ewp-st.md)), PKCS#11, znacznik czasu XAdES-T,
integracja z Węzłem Podpisu, wysyłka KSeF.

## 12. Wdrożenie (2026-12-11)

Wdrożone kroki 1–5 z §9. Odstępstwa od propozycji — świadome, z uzasadnieniem:

1. **Paczkę buduje API, nie Operations.** Budowa paczki to wyłącznie szyfrowanie (ZIP, AES-256, klucz RSA z wbudowanym
   certyfikatem MF) — bez połączenia z MF, więc zasada „sieć zewnętrzną obsługuje Operations” zostaje zachowana. Dzięki
   temu plik metadanych do podpisu jest dostępny od razu, bez zlecenia `ops.CompanyOperations` i bez ponawiania
   `409 jpk_submission_pending` (§5). Wysyłkę (`InitUploadSigned`, `Put Blob`, `FinishUpload`) wykonuje tylko Operations.
2. **Zaszyfrowane części w bazie firmy** (`tax.DeclarationSubmissionParts`), nie w katalogu `Operations:SubmissionRoot`
   (§6). Zapis paczki jest transakcyjny razem z wysyłką i audytem; części są kasowane po wysłaniu, błędzie albo
   anulowaniu. Kopia firmy może je zawierać tylko w czasie trwającej wysyłki (dane zaszyfrowane kluczem MF).
3. **Bez kolejki w System:** Operations co `JpkGateway:SubmissionSeconds` (domyślnie 15 s, 5–300) przegląda czynne
   firmy i wysyła wysyłki „Czeka na wysłanie” (`JpkSubmissionService`). Stany: `ToSign` → `Ready` → `Sending` →
   `Sent` / `Failed`, oraz `Cancelled` (anulować można tylko przed `Sending`); bez osobnego stanu „przygotowanie”.
4. **Sposoby (§6):** `AuthData` i `Signature` — profil zaufany i podpis kwalifikowany to ten sam przebieg (podpisany plik
   metadanych), więc nie rozróżniamy ich w danych; kto podpisał, zapisujemy z certyfikatu podpisu.
5. **Środowisko:** wysyłka zapisuje środowisko z Ustawień instalacji (`security.RegistryConfigurations`, źródło `JPK`)
   w chwili zlecenia. Wysyłka na PRODUKCJĘ po `FinishUpload` przenosi numer referencyjny do deklaracji
   (`Declarations.GatewayEnvironment` = `Production`, status „Wysłany”), dalej status i UPO pobiera ADR-074. Wysyłka na
   TEST zapisuje kod i opis bramki w samej wysyłce, deklaracji nie zmienia. Numer wpisany ręcznie (wysyłka poza
   Vatowcem) — `GatewayEnvironment` puste, status pytany według `JpkGateway:Environment` jak w ADR-074.
6. **Bez podwójnej wysyłki (§7):** numer sesji zapisujemy zaraz po `InitUploadSigned`. Przerwana wysyłka z numerem
   najpierw pyta `Status`: od kodu 120 (poza 300) plik dotarł — wysyłka „Wysłano” bez nowej sesji; przy 100/101 do
   wygaśnięcia sesji (`TimeoutInSec`) próbujemy `FinishUpload`, potem nowa sesja; 300 — błąd. Najwyżej 5 prób, przerwa
   2 min. Odrzucenie bramki (400, kody MF np. 120/130/136/170) kończy wysyłkę błędem z komunikatem MF. Zmiana roku przed
   wysłaniem danych autoryzujących kończy wysyłkę błędem (inny rok zeznania).
   Od 2026-12-24: wyjątkiem jest `FinishUpload` — po jego rozpoczęciu plik mógł już dotrzeć, więc każda odmowa (także HTTP 400
   bez kodu MF) prowadzi do sprawdzenia `Status`, nie do stanu „Nieudana”.
7. **Put Blob tylko do magazynu MF:** host `taxdocumentstorageNN.blob.core.windows.net` (na TEST `…NNtst…`), HTTPS,
   metoda PUT, z nagłówków odpowiedzi tylko `Content-MD5` (musi równać się skrótowi części z paczki) i `x-ms-*`.
8. **Rodzaj pliku:** paczka przyjmuje każdy plik JPK z `KodFormularza` (atrybuty `kodSystemowy`, `wersjaSchemy`) —
   mechanizm jest wspólny dla przyszłych struktur (§11); na PRODUKCJĘ wysyła się deklarację „Wytworzony” albo „Odrzucony”.
   Deklaracji z czynną wysyłką nie można usunąć ani zastąpić (409 `declaration_submitting`).

Kod: `JpkGatewayPackage.cs`, `JpkSignedMetadata.cs`, `JpkGateway.cs` (`JpkUploadRules`) w `Core.Application`;
`DeclarationSubmissionService` (API i część Operations), `JpkGatewayClient` (Infrastructure); `JpkSubmissionService`
(Operations); `DeclarationSubmissionEndpoints` (API: `…/declarations/{id}/submission-options`, `…/submissions`,
`…/declaration-submissions/{id}/init-upload|signed|cancel`); ekran RAPORTY → Deklaracje → „Wyślij do MF…”
(`DeclarationSubmissionViewModel`) i Ustawienia instalacji → Integracje zewnętrzne → „Bramka JPK MF”. Migracje
`SubmissionsAdr076` (firma: `tax.DeclarationSubmissions`, `tax.DeclarationSubmissionParts`, `tax.AuthorizationIncomes`,
`Declarations.GatewayEnvironment`; System: wiersz `JPK` w `security.RegistryConfigurations` i prawo 16384).
Testy wyłącznie na atrapie bramki: `JpkGatewayPackageTests` (paczka, przykłady MF), `JpkGatewayTests` (klient HTTP),
`JpkSubmissionSqlTests` (cały przebieg w Operations), `DeclarationSubmissionDesktopTests` (panel).
