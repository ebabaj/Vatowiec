# ADR-110: Układ ustawień — lista działów i jeden dział naraz

Status: **PRZYJĘTY** 2026-12-31 (właściciel: „Tak, wdrażaj w obu, rób commity i pushe”).

## 1. Problem

Właściciel o Ustawieniach instalacji (2026-12-31): „Nic tu nie widać. Pogrupowałbyś jakoś w zakładki albo rozbił na więcej formularzy”. Ekran był jedną
długą kolumną: skróty do siedmiu ekranów, środowiska i adresy czterech usług, klucz GUS, konto SMS i przyciski zapisu rozrzucone między polami.
Żeby sprawdzić, czy bramka JPK działa na produkcji, trzeba było wybrać ją z listy i przewinąć ekran. Ustawienia firmy były zbudowane tak samo.

## 2. Decyzja

1. **Po lewej lista działów w grupach, po prawej tylko wybrany dział.** Tak samo w Ustawieniach instalacji i w Ustawieniach firmy.
2. **Stan widać na liście** bez otwierania działu: `PRODUKCJA` na zielono, `TEST` i brak wymaganego klucza na pomarańczowo.
3. **Jeden dział to jeden temat.** Rzadko potrzebne rzeczy (adresy serwerów, historia zmian, instrukcja założenia konta) są zwinięte, a objaśnienia pól w dymkach.
4. **Operacje są w kolumnie po prawej** (ADR-079), najpierw zapis, „Zamknij” zawsze ostatni. Zapis jest czynny dopiero po zmianie. „Zamknij” zamyka całe ustawienia.
   Przyciski przy wierszu (np. rok podatkowy, zamknięty okres) zostają przy nim.
5. **Dział z dużą tabelą** (Użytkownicy, Reguły podatkowe, Pliki JPK, Wydruki, Pola własne, Waluty) otwiera własny ekran na całą szerokość, a po zamknięciu lista
   stoi na tym samym dziale.
6. **Niezapisane zmiany:** przejście do innego działu, zamknięcie ustawień i odświeżenie najpierw pytają. Wpisany, niezapisany klucz też jest zmianą.
7. Zmienia się wyłącznie układ. Ustawienia, uprawnienia, potwierdzenia (np. PRODUKCJA według ADR-029) i API pozostają bez zmian.

Zakładki u góry odrzucono: szesnaście działów nie mieści się w jednym rzędzie, a zakładka nie pokaże stanu połączenia.

## 3. Działy

| Ustawienia instalacji | Działy |
|---|---|
| FIRMY | Nowa firma · Kopie i odtwarzanie · Usuwanie firmy |
| UŻYTKOWNICY | Użytkownicy i prawa · Polityka haseł · Certyfikat serwera (tylko w sieci) |
| POŁĄCZENIA | GUS · Wykaz VAT (MF) · VIES · Bramka JPK · SMS-fly · Kursy NBP |
| PODATKI I WYDRUKI | Reguły podatkowe · Pliki JPK · Wydruki · Pola własne |

| Ustawienia firmy | Działy |
|---|---|
| PODATKI | Urzędy i JPK · Forma opodatkowania · Odliczanie VAT · Zamknięte okresy |
| FIRMA | Dokumenty · Waluty |
| POŁĄCZENIA | KSeF · FakturaXL · DataPort · SMS-y |

## 4. Budowa

- Listę pokazuje wyłącznie `SettingsSectionList` (strzałki, Home i End chodzą po działach). Działy instalacji wymienia `InstallationSections`, a działy firmy
  `CompanySections`. Nowe ustawienie dopisuje się tam razem z formularzem i operacjami w `SectionOperations` albo `CompanySectionOperations`.
- Klucze, hasła i tokeny czyta i czyści tylko `ISecretFields` (`SecretFields` okna). Nie trafiają do modeli widoku, a po zapisie, porzuceniu, zmianie działu
  i zamknięciu ustawień pole jest puste.
- Zgłoszenie błędu podaje dział (`ReportPlaces`, stałe nazwy z wykazu).
- Z „Kopii zapasowych” firmy przycisk odtwarzania otwiera od razu dział „Kopie i odtwarzanie”, a „Zamknij” wraca do kopii firmy. Kroki na pulpicie prowadzą do
  właściwego działu Ustawień firmy.
