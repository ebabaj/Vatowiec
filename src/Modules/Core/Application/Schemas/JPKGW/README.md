# Pliki bramki JPK Ministerstwa Finansów (ADR-076)

Pliki pobrane 2026-12-11 bez zmian (bajt w bajt) z podatki.gov.pl („Jednolity Plik Kontrolny” → „JPK_VAT z deklaracją” →
„Pliki do pobrania”). Opis użycia: „Specyfikacja interfejsów usług Jednolitego Pliku Kontrolnego” w wersji 5.8.0.

| Plik | Źródło | SHA-256 |
|---|---|---|
| `initupload.xsd` | https://www.podatki.gov.pl/media/fmdjp0ri/initupload.xsd (schemat pliku metadanych InitUpload, wersja `01.02.01.20160617`) | `ec52beffc70ef42daabe1796b279dd414c5e0213cddeefc619e1bc8b9985493a` |
| `SIG-2008_v2-0.xsd` | https://www.podatki.gov.pl/media/10553/sig-2008_v2-0.xsd (dane autoryzujące `podp:DaneAutoryzujace`) | `33f43c0031110b94ddb26e428f903a860cc55e630dc9f2edf4ce20f34a71b2ad` |
| `PRODUKCJA-3802d1e094e5d51c35e745f9a559eb5d.cer` | https://www.podatki.gov.pl/media/tqid0waq/jpk_e_dokumenty_mf_gov_pl_certum_2025.zip („Certyfikat klucza publicznego (certyfikat produkcyjny) — od 18.07.2025”), ważny do 2027-07-07 | `048ebc26cf1bfccb9e2fb57533cd317fb3bcbb6f2fe4457b811efd46e8371c5d` |
| `TEST-23090b332d381c2e5d84ea33e8fce7e7.cer` | https://www.podatki.gov.pl/media/4qxjgyvn/test_e_dokumenty_mf_gov_pl_certum_2025.zip („Certyfikat klucza publicznego (certyfikat testowy) — od 09.07.2025”), ważny do 2027-07-07 | `c8b14907445dfaa23897e01803e4533b7425e26a60933fd6974d44651f2f26b1` |

Opublikowany `initupload.xsd` nie zawiera elementu `AuthData` opisanego w specyfikacji (rozdz. 1.3.2, 2.2.1):
plik metadanych sprawdzamy tym schematem po usunięciu `AuthData`, a zaszyfrowane dane autoryzujące — schematem
`SIG-2008_v2-0.xsd` przed zaszyfrowaniem.

Certyfikatem (RSA 2048) szyfrujemy klucz AES paczki. Nowy certyfikat MF = nowy plik obok, wpis tutaj, testy i ADR;
po terminie ważności program odmawia przygotowania paczki tym certyfikatem.
