<p align="center"><img src="src/Desktop/Assets/vatowiec-128.png" alt="Znak programu VATowiec" width="96"></p>

<h1 align="center">VATowiec</h1>

<p align="center">Bezpłatny program do księgowości małych firm: KPiR, ryczałt, VAT, JPK i faktury z KSeF.<br>
Działa na Twoim komputerze z Windows, a dane zostają u Ciebie.</p>

<p align="center"><b><a href="https://github.com/ebabaj/Vatowiec/releases">Pobierz wersję próbną</a></b> ·
<a href="docs/personal-windows-installation.md">Instrukcja instalacji</a> ·
<a href="CHANGELOG.md">Co nowego</a> ·
<a href="#szukamy-testerów">Szukamy testerów</a></p>

![Lista dokumentów, a pod nią pozycje i VAT zaznaczonej faktury](docs/images/dokumenty.png)

> **To wersja próbna.** Sprawdzaj w niej prawdziwą pracę, ale równolegle ze swoim obecnym programem.
> Nie prowadź w niej jedynej ewidencji firmy.

## Co potrafi

- **Dokumenty i KSeF.** Pobiera faktury sprzedaży i zakupu z KSeF i z FakturaXL, a po włączeniu wysyła Twoje faktury do KSeF. Kategorię i rejestr VAT wybierasz wprost w tabeli,
  także dla wielu faktur naraz, a program od razu wpisuje je do ewidencji.
- **VAT i JPK.** Rejestry VAT, korekty, marża, ulga na złe długi, plik JPK_V7M lub JPK_V7K, wysyłka do Ministerstwa Finansów i odbiór UPO.
  Informacja VAT-UE i jej korekta z ewidencji VAT.
- **Podatek dochodowy.** Księga przychodów i rozchodów, ryczałt, najem prywatny, zaliczki według skali i liniowe, także dla wspólników spółki cywilnej — wszyscy w jednej tabeli.
  Zeznania PIT-28, PIT-36 i PIT-36L za 2026 rok.
- **Terminy i przelewy.** Kalendarz terminów podatkowych, numer mikrorachunku i kod QR przelewu do urzędu.
  SMS do właściciela z kwotą i terminem podatku, jeśli masz konto w serwisie SMS-fly.
- **Waluty.** Kurs NBP dobierany do dokumentu, osobno do VAT i do podatku dochodowego.
- **Środki trwałe.** Karty, amortyzacja i wyposażenie.
- **Kontrahenci.** Sprawdzanie w wykazie podatników VAT, VIES i GUS, numery rachunków, historia nazw i adresów.
- **Wiele firm.** Każda ma osobną bazę i własne kopie zapasowe. Kilka firm możesz otworzyć obok siebie, każdą w osobnym oknie.
- **Twoje zasady.** Wydruki, stawki podatkowe i definicje plików JPK możesz zmieniać sam, bez czekania na nową wersję. Do dokumentów i kartotek dodasz też własne pola.
- **Przeniesienie danych** ze starego VATowca, z plików JPK_V7 i JPK_FA oraz zapis każdej tabeli do arkusza XLSX.

| | |
|---|---|
| ![Nowy dokument na jednej stronie](docs/images/nowy-dokument.png)<br>Nowy dokument mieści się na jednej stronie | ![Podatkowa księga przychodów i rozchodów](docs/images/ksiega.png)<br>Księga przychodów i rozchodów |
| ![Rejestr VAT z miesiącami na dole](docs/images/rejestry-vat.png)<br>Rejestry VAT | ![Zaliczki na podatek dochodowy z obliczeniem miesiąca](docs/images/zaliczki.png)<br>Zaliczka z pokazanym obliczeniem |

Firma i kontrahenci na zrzutach są wymyśleni.

## Jak zacząć

1. Pobierz plik **VATowiec-…-Setup.exe** z [najnowszego wydania](https://github.com/ebabaj/Vatowiec/releases) (część *Assets*) i uruchom go.
2. Windows może ostrzec, że nie zna wydawcy, bo program nie ma jeszcze płatnego podpisu cyfrowego. Wybierz **Więcej informacji**, potem **Uruchom mimo to**.
3. Przy pierwszym uruchomieniu wymyśl login i hasło, podaj nazwę firmy i zacznij pracę.

Potrzebny jest Windows 10 lub 11 (64-bitowy), około 2 GB miejsca i internet przy instalacji. Brakujące bezpłatne składniki Microsoftu instalator
pobierze sam. [Instrukcja krok po kroku](docs/personal-windows-installation.md) opisuje też aktualizację, kopie i odinstalowanie.

Na początku deklaracje trafiają do **testowej** bramki ministerstwa, nie do urzędu. Możesz więc bezpiecznie przećwiczyć całą wysyłkę.

## Szukamy testerów

Program prowadzi już dokumenty, VAT i podatek dochodowy małej firmy. Teraz najbardziej brakuje mu ludzi, którzy sprawdzą go na prawdziwej pracy.
Jeśli prowadzisz firmę na KPiR lub ryczałcie albo biuro rachunkowe, Twoja uwaga po godzinie pracy jest dla nas bardzo cenna.

Najbardziej pomoże nam:

1. **Instalacja** — czy program zainstalował się bez kłopotów, zwłaszcza na nowym komputerze.
2. **Jeden miesiąc równolegle** — wpisz albo pobierz dokumenty miesiąca i porównaj VAT, księgę i zaliczkę ze swoim obecnym programem.
3. **Dane ze starego VATowca** — przenieś firmę według [instrukcji](docs/import-ze-starego-vatowca.md) i sprawdź sumy. Stary program zostaje bez zmian.
4. **Faktury z KSeF** — pobierz je własnym tokenem albo certyfikatem i dodaj do dokumentów.
5. **Wygoda** — co było niejasne, gdzie trzeba było szukać, czego brakuje.

**Jak zgłosić uwagę:** w programie wybierz **POMOC → Zgłoś błąd**. Nie potrzebujesz konta na GitHubie, a całą treść zobaczysz przed wysłaniem.
Zgłoszenia są publiczne, więc nie wpisuj nazw firm, numerów NIP ani kwot. [Więcej o zgłaszaniu](docs/zglaszanie-bledow.md).
Możesz też napisać w [Issues](https://github.com/ebabaj/Vatowiec/issues).

## Czego jeszcze nie ma

- wysyłki zeznań rocznych wprost z programu — plik wysyłasz na stronie ministerstwa,
- zeznań z IP Box, dochodami z zagranicy i odsetkami od kredytu,
- rocznej korekty proporcji VAT i korekt po zmianie przeznaczenia,
- wysyłki VAT-UE wprost z programu — plik wysyłasz na stronie ministerstwa,
- podpisu kartą wprost w programie — plik podpisujesz na gov.pl albo w programie dostawcy podpisu,
- instalatora serwera dla kilku stanowisk,
- rozrachunków, magazynu, kadr i płac.

## Twoje dane

Program działa na Twoim komputerze i nie potrzebuje konta w chmurze. Łączy się z internetem, gdy pobiera lub wysyła faktury, pobiera kursy NBP i komunikaty o przerwach w KSeF,
gdy sprawdza kontrahentów, gdy wysyła i odbiera deklaracje, gdy zlecisz wysłanie SMS-a oraz gdy sam wyślesz zgłoszenie błędu. Kopie zapasowe zrobisz w programie. Przenoś je też na inny dysk.

## Więcej

- **Instrukcje:** [import ze starego VATowca](docs/import-ze-starego-vatowca.md) · [środki trwałe](docs/srodki-trwale.md) ·
  [reguły podatkowe](docs/reguly-podatkowe.md) · [wydruki](docs/wydruki.md) · [zaliczki](docs/zaliczki-na-podatek-dochodowy.md) · [ryczałt](docs/ryczalt.md) · [pola własne](docs/pola-wlasne.md) · [pliki JPK księgi, ryczałtu i środków trwałych](docs/pliki-jpk-ksiega-ryczalt-srodki.md) ·
  [VAT-UE](docs/vat-ue.md) · [SMS do właściciela o podatkach](docs/sms.md) ·
  [kopie zapasowe](docs/company-backups.md)
- **Zmiany:** [rejestr zmian](CHANGELOG.md) · [szczegółowa historia prac](docs/historia-prac.md)
- **Dla programistów:** [budowanie i uruchamianie](docs/dla-programistow.md) · [zasady współpracy](CONTRIBUTING.md) · [specyfikacja](SPECYFIKACJA.md) ·
  [decyzje architektoniczne](docs/adr/) · [bezpieczeństwo](SECURITY.md)

Podoba Ci się pomysł? Zostaw gwiazdkę na GitHubie, powiedz o programie znajomej księgowej albo
[wesprzyj zakup certyfikatu](https://zrzutka.pl/jtcm95), dzięki któremu Windows przestanie ostrzegać przy instalacji.

## Licencja i autorzy

Kod źródłowy jest dostępny na licencji **MIT** ([LICENSE](LICENSE)). Użyte biblioteki mają własne licencje, opisane w
[THIRD-PARTY-NOTICES.md](licenses/THIRD-PARTY-NOTICES.md). Projekt i wymagania: Bartosz Bajkowski. Program powstaje z pomocą sztucznej inteligencji
(OpenAI ChatGPT i Codex, Anthropic Claude).
