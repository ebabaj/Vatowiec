# IbanNet

VATowiec wykorzystuje niezmodyfikowany oficjalny pakiet NuGet **IbanNet 6.2.1**.
Autor: **Martijn Bodeman** (skwasjer). Metadane pakietu: Copyright © 2019.
Licencja: **Apache License, Version 2.0**; pełny tekst: [IbanNet/LICENSE.md](IbanNet/LICENSE.md).

- Pakiet: https://www.nuget.org/packages/IbanNet/6.2.1
- Źródło: https://github.com/skwasjer/IbanNet/tree/v6.2.1
- Commit wydania: 845cf64e9280facceedd7ebd4be2640edf0e7d5d
- Licencja pochodzi z LICENSE.md tego wydania. Pakiet deklaruje Apache-2.0
  w nuspec; w archiwum NuGet i drzewie wydania nie znaleziono dodatkowego NOTICE.

Kod biblioteki nie został skopiowany ani zmodyfikowany. Informacja dotyczy
tej zależności i nie zmienia licencji własnego kodu VATowca. Biblioteka zawiera
reguły krajowe IBAN (w tym wbudowany rejestr SWIFT r102, czerwiec 2026);
walidacja nie potwierdza istnienia rachunku, banku, właściciela ani BIC.

# libphonenumber-csharp

VATowiec wykorzystuje niezmodyfikowany pakiet NuGet **libphonenumber-csharp 9.0.42**,
port biblioteki Google libphonenumber. Autorzy według pakietu: Patrick Mézard,
Thomas Clegg, Jarrod Alexander, Google i współautorzy libphonenumber.
Licencja **Apache-2.0**: [libphonenumber-csharp/LICENSE.txt](libphonenumber-csharp/LICENSE.txt).

- Pakiet: https://www.nuget.org/packages/libphonenumber-csharp/9.0.42
- Źródło i licencja wydania:
  https://github.com/twcclegg/libphonenumber-csharp/tree/dcaee5a42ab993d26a4bac47ef1cac4f1150ade2
- Pełny tekst LICENSE pobrano z powyższego commita. W głównym katalogu wydania
  nie znaleziono dodatkowego NOTICE. Nie kopiowano ani nie modyfikowano kodu biblioteki.

Biblioteka dostarcza metadane planów numeracji, parsowanie, walidację i format E.164.
Walidacja jest lokalna; nie sprawdza aktywności numeru ani jego właściciela.

# Znaki towarowe i grafiki w oknie „O programie”

Grafiki wymienione w tej sekcji **nie są objęte licencją MIT** programu VATowiec.
Licencja MIT obejmuje wyłącznie kod źródłowy i dokumentację projektu, a nie znaki
towarowe ani grafiki należące do innych podmiotów.

## Logo OpenAI („Blossom”)

- Właściciel: OpenAI. „OpenAI”, „ChatGPT”, „Codex” i logo OpenAI są znakami towarowymi OpenAI.
- Źródło: strona marki OpenAI https://openai.com/brand/ (sekcja logo „Blossom”, odnośnik
  „Download logos”), plik `OAI_OpenAI-Blossom_Black.svg`. Strona nie podaje bezpośredniego
  adresu pobranego pliku; użyto pliku z materiałów marki dostarczonego przez autora projektu.
- Warunki: https://openai.com/brand/ (sekcje „How to use our Logos” i „Usage terms”).
  Logo jest użyte bez zmian (kształt i czarny kolor), wyłącznie w wierszu wskazującym
  narzędzia OpenAI użyte przy tworzeniu programu, mniejsze niż oznaczenie VATowca.
  Zgoda OpenAI jest niewyłączna i może zostać cofnięta — wtedy logo należy usunąć.
- W programie: ścieżka wektorowa w `src/Desktop/AboutLogos.cs`.

## Anthropic / Claude — tylko tekst

Program nie zawiera znaków graficznych Anthropic ani Claude. Wytyczne
https://www.anthropic.com/legal/trademark-guidelines dopuszczają użycie znaków Anthropic
wyłącznie w zakresie przez nią zezwolonym i w materiałach zatwierdzonych wcześniej.
Oficjalny pakiet prasowy (https://www.anthropic.com/press-kit) zawiera logo Claude Code
(gwiazdka z napisem), ale nie zawiera pikselowej maskotki Claude Code ani warunków dalszej
dystrybucji. Grafika maskotki dostępna w serwisie seeklogo.com nie potwierdza takich
uprawnień, dlatego nie została użyta. Okno „O programie” wymienia Anthropic i Claude
wyłącznie tekstem.

## Brak partnerstwa

Wymienienie narzędzi OpenAI (ChatGPT, Codex) i Anthropic (Claude) informuje jedynie, że
zostały użyte przy tworzeniu programu. **Nie oznacza partnerstwa, sponsorowania,
poparcia ani rekomendowania VATowca przez OpenAI lub Anthropic.**

## Ikona programu i ilustracja

Ikona programu (`src/Desktop/Assets/vatowiec.ico`, `src/Desktop/Assets/vatowiec-128.png`)
i ilustracja tła okna „O programie” (`src/Desktop/Assets/about-background.jpg`) zostały
wygenerowane przez ChatGPT na zlecenie autora projektu (potwierdzone przez autora
2026-12-05). Ikonę przygotowano do programu: usunięto białe tło, przycięto obraz
i zapisano rozmiary 16–256 px; ilustrację zmniejszono do 820 px.
