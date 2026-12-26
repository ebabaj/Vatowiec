# ADR-099: logowanie certyfikatem KSeF i wysyłka faktur

Data: 2026-12-26. **Status: PRZYJĘTY** — polecenie właściciela 2026-12-26: „Rób wszystkie
punkty od 1 do 7, commituj i pushuj. Certyfikat KSeF już też jakiś mam, więc pobieranie
będziemy mogli sprawdzić na produkcji. Wysyłka do KSeF nie była wykluczona, a odłożona […]
w Parametrach firmy domyślnie w każdej firmie ma być wyłączona.”

Zmienia ADR-055: do logowania obok tokenu jest certyfikat, a program może też wysyłać.

## 1. Po co certyfikat

Rozporządzenie dopuszcza logowanie tokenem do 31 grudnia 2026. MF zapowiada nowe tokeny od
1 stycznia 2027, ale nie wiadomo, czy dotychczasowe będą działać. Certyfikat działa dalej.

## 2. Wczytanie certyfikatu

Ustawienia firmy → Integracje zewnętrzne → KSeF → „Wczytaj certyfikat…”.

1. Przyjmowane są: plik `.p12`/`.pfx`, para `.crt` i `.key` z Aplikacji Podatnika, plik PEM
   z certyfikatem i kluczem. Klucz może być zaszyfrowany hasłem.
2. API od razu sprawdza hasło, zgodność klucza z certyfikatem, ważność, długość klucza
   i rodzaj. Certyfikat „Offline” (tylko do kodu QR faktury offline) jest odrzucany.
3. Hasła pliku program nie zapisuje. Certyfikat z kluczem szyfruje jednorazowy klucz AES-GCM,
   a ten — klucz publiczny usługi Operations (`KsefTokenSeal.SealLarge`). Odszyfruje go tylko
   ta usługa. API oddaje wyłącznie nazwę właściciela i datę ważności.
4. Miesiąc przed końcem ważności okno ustawień pokazuje ostrzeżenie.

## 3. Logowanie

1. Loguje wyłącznie `KsefLogin` (Operations) — wspólnie dla pobierania i wysyłki.
2. Zapisany certyfikat ma pierwszeństwo przed tokenem. Gdy jest nieważny albo nieczytelny,
   program zgłasza błąd. Nie przechodzi po cichu na token.
3. Dokument `AuthTokenRequest` podpisuje `KsefAuthDocument`: XAdES-BES, podpis otaczany,
   RSA-SHA256 albo ECDSA-SHA256. `SignedXml` z .NET nie podpisuje kluczem EC, a certyfikaty
   KSeF mają klucz P-256 — dlatego podpis składa program, a postać kanoniczną liczy .NET.
4. Podmiot rozpoznaje się po NIP albo PESEL z certyfikatu, a gdy certyfikat ich nie ma —
   po odcisku palca.
5. Certyfikat nie daje uprawnień. Jego właściciel musi mieć w KSeF uprawnienia do firmy.

Sprawdzone 2026-12-26 na środowisku TEST MF (losowy NIP, certyfikat samopodpisany): KSeF
przyjął podpis kluczem EC i RSA. Próbę na produkcji robi właściciel.
