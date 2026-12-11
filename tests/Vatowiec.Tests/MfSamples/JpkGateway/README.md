# Przykład MF „JPK_VAT TEST 0001” (ADR-076)

Pliki z archiwum https://www.podatki.gov.pl/media/ebwb1gyq/jpk_vat_test_0001.zip (podatki.gov.pl, „JPK_VAT z deklaracją”
→ „Pliki do pobrania”; SHA-256 archiwum `2effaf7eca6e059222561260fca6422cbcf460ce4d3b0d7a23fb5f0f3e748ac0`), bez zmian
bajt w bajt. Dane fikcyjne MF (NIP 1111111111), klucz i wektor testowe MF, podpis certyfikatem niekwalifikowanym MF.
Specyfikacja 5.8.0 (rozdz. 2.2.1) odwołuje się do tego archiwum w przykładzie odpowiedzi InitUploadSigned.

Testy `JpkGatewayPackageTests` sprawdzają na nich odszyfrowanie części (klucz `.key`, wektor `.vec`), skróty z InitUpload
i sprawdzanie podpisu enveloped/enveloping. Pliki podpisane muszą zostać bajt w bajt (`.gitattributes`: `-text`).
