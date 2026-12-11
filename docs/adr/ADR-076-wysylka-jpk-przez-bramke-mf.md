# ADR-076: Wysyłka plików JPK_V7 przez bramkę MF z podpisem

Status: PROPOZYCJA (2026-12-11)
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
| Podpis XAdES-BES w .NET | FirmaXadesNet / FirmaXadesNetCore — licencja GPL albo niejasna (projekt bazowy GPLv3), ostatnia wersja NuGet z 2018 r.; Chilkat — komercyjny | **Nie używamy.** Własna, mała implementacja XAdES-BES na `System.Security.Cryptography.Xml` (`SignedXml`, część .NET na licencji MIT): wymagane są tylko dwie referencje i `SignedProperties` |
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
  w oknie wysyłki; kwotę wpisuje użytkownik. Zasadę roku sprawdzimy w źródle MF przed wdrożeniem.
- Kwota jest daną uwierzytelniającą (jak hasło): **nie trafia do logów ani audytu**, nie jest zapisywana jawnie.
  Program wysyła ją do API; API szyfruje ją kluczem publicznym usługi Operations (`ops.ServiceKeys`, jak token KSeF
  w ADR-055); Operations buduje `AuthData` i usuwa zaszyfrowaną kwotę zaraz po zbudowaniu paczki.
- Błąd danych (kod bramki 419 i pokrewne) → komunikat po polsku, co sprawdzić (kolejność imienia i nazwiska, data,
  kwota z groszami).

### 4.2. Podpis zaufany

Bez publicznego API dla firm (§3), więc ręcznie, w programie prowadzonym krok po kroku:

1. Program zapisuje plik metadanych `InitUpload_<deklaracja>.xml` w `Raporty\JPK` i otwiera stronę podpisu gov.pl.
2. Użytkownik podpisuje go profilem zaufanym i zapisuje podpisany plik.
3. W programie: „Wskaż podpisany plik” → program sprawdza, że to ten sam `InitUpload` (te same elementy co
   przygotowane), z podpisem XAdES — i zleca wysyłkę.

Podpis zaufany ma najpewniej postać XAdES; bramka go przyjmuje (specyfikacja wymienia go wprost). Czy plik z gov.pl
przechodzi bez zmian — sprawdzi właściciel na środowisku testowym MF.

### 4.3. Podpis kwalifikowany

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
| Przygotowanie paczki (ZIP, AES, RSA, `InitUpload`, `AuthData`) | Usługa **Operations** | Jak ADR-074: tylko Operations łączy się z MF i zna środowisko bramki (`JpkGateway:Environment`); zaszyfrowane części trzyma do wysłania |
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
  dane certyfikatu podpisującego, zaszyfrowana kwota (czyszczona po zbudowaniu paczki), daty, aktor, `RowVersion`.
- Zaszyfrowane części paczki — w katalogu roboczym usługi Operations (`Operations:SubmissionRoot`), usuwane po
  `FinishUpload` albo po wygaśnięciu; to dane przejściowe, nie pliki firmy (ADR-073 nie dotyczy). Kopia firmy ich nie
  obejmuje.
- `tax.Declarations` bez nowych kolumn: wysyłka ustawia status „Wysłany”, numer referencyjny i datę wysłania jak dziś
  ręcznie; środowisko testowe zapisujemy, żeby status był pytany tam, gdzie wysłano.
- Zlecenie dla Operations przez `ops.CompanyOperations` (nowy rodzaj, jak `FileStore`).

## 7. Bezpieczeństwo i jednokrotność

- **Bez podwójnej wysyłki:** po `InitUploadSigned` każda próba ma numer referencyjny; gdy zerwie się połączenie przy
  `FinishUpload`, Operations najpierw pyta `Status` po tym numerze, a nie wysyła od nowa. Ponowienie `Put Blob` tylko
  w tej samej sesji (do `TimeoutInSec`). Nową wysyłkę tej samej deklaracji użytkownik zleca świadomie (ostrzeżenie,
  że poprzednia jest w toku albo wysłana).
- Wysłać można tylko deklarację „Wytworzony” w formie JPK_V7M(3)/V7K(3), której plik jest w bazie plików i ma zgodny
  skrót. Pliki dodane z zewnątrz (ADR-072 §2.4) — także, jeśli to JPK_V7(3).
- Żadnych danych podatnika, kwoty ani podpisanych plików w logach; HTTPS bez przekierowań, TLS jak w specyfikacji.
- Środowisko testowe MF jest wyraźnie oznaczone w oknie wysyłki („TEST — nie jest złożeniem deklaracji”).
- Testy automatyczne wyłącznie na atrapie bramki i certyfikacie samopodpisanym; prawdziwe wysyłki (TEST i produkcja)
  wykonuje właściciel.

## 8. Prawa

Proponowane nowe prawo firmy **„Wysyłka deklaracji” (`SubmitDeclarations` = 16384)**, wymagające `ViewDocuments`,
nienadawane automatycznie — wysłanie deklaracji do urzędu to czynność prawna, inna niż edycja dokumentów. Alternatywa:
wystarczy `EditDocuments` (decyzja właściciela).

## 9. Kroki wdrożenia (po akceptacji)

1. Oficjalne pliki MF (schemat `InitUpload`, certyfikaty klucza publicznego produkcja/test, `SIG-2008_v2-0.xsd`),
   budowa paczki i `InitUpload` w `Core.Application` z testami (w tym przykład podpisanych metadanych z dokumentacji MF).
2. XAdES-BES w programie (podpis i sprawdzenie podpisu) z testami na certyfikacie samopodpisanym.
3. Migracja firmy (`tax.DeclarationSubmissions`), API i zlecenia `ops.CompanyOperations`.
4. Klient bramki (`InitUploadSigned`, `Put Blob`, `FinishUpload`) w Operations, na atrapie.
5. Okno wysyłki w programie: dane autoryzujące, podpis zaufany (krok po kroku), podpis kwalifikowany.
6. Próba właściciela na środowisku testowym MF dla trzech sposobów, potem produkcja.

## 10. Do decyzji właściciela

1. Prawo do wysyłki: nowe `SubmitDeclarations` czy `EditDocuments` (§8).
2. Kwota przychodu: wpisywana przy każdej wysyłce czy zapamiętana dla firmy i roku (zaszyfrowana) — §4.1.
3. Środowisko testowe MF: tylko ustawienie usługi Operations (dziś `JpkGateway:Environment`) czy wybór w oknie
   wysyłki dla pojedynczej próby.

## 11. Poza zakresem

Inne struktury niż JPK_V7(3) (JPK_FA, JPK_PKPIR — później tym samym mechanizmem), PKCS#11, znacznik czasu XAdES-T,
integracja z Węzłem Podpisu, wysyłka KSeF.
