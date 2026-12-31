# IbanNet

VATowiec wykorzystuje niezmodyfikowany oficjalny pakiet NuGet **IbanNet 6.4.0**.
Autor: **Martijn Bodeman** (skwasjer). Metadane pakietu: Copyright © 2019.
Licencja: **Apache License, Version 2.0**; pełny tekst: [IbanNet/LICENSE.md](IbanNet/LICENSE.md).

- Pakiet: https://www.nuget.org/packages/IbanNet/6.4.0
- Źródło: https://github.com/skwasjer/IbanNet/tree/v6.4.0
- Commit wydania: 8e56484856902d9fa0e88d28cfe57f29b09c6369
- Licencja pochodzi z LICENSE.md tego wydania. Pakiet deklaruje Apache-2.0
  w nuspec; w archiwum NuGet i drzewie wydania nie znaleziono dodatkowego NOTICE.

Kod biblioteki nie został skopiowany ani zmodyfikowany. Informacja dotyczy
tej zależności i nie zmienia licencji własnego kodu VATowca. Biblioteka zawiera
reguły krajowe IBAN (w tym wbudowany rejestr SWIFT r103, wrzesień 2026);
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

# Fluid i Parlot (szablony wydruków, serwer)

VATowiec wykorzystuje niezmodyfikowane pakiety NuGet **Fluid.Core 3.0.1** (silnik szablonów Liquid) i jego
zależność **Parlot 2.5.1** (parser), autor: **Sébastien Ros** (ADR-083).

- Fluid.Core — licencja **MIT**, Copyright (c) 2017 Sébastien Ros: [Fluid/LICENSE.txt](Fluid/LICENSE.txt).
  Pakiet: https://www.nuget.org/packages/Fluid.Core/3.0.1, źródło i licencja z commita
  https://github.com/sebastienros/fluid/tree/bebfcbe68b12f4050aa757214ddb858b12f87666
- Parlot — licencja **BSD-3-Clause**, Copyright (c) 2020 Sébastien Ros: [Parlot/LICENSE.txt](Parlot/LICENSE.txt).
  Pakiet: https://www.nuget.org/packages/Parlot/2.5.1, źródło i licencja z commita
  https://github.com/sebastienros/parlot/tree/af8d8315d8b65a63aa87a696a41938717e49a978

Kodu bibliotek nie skopiowano ani nie zmodyfikowano. Szablony wydruków VATowca są własnym kodem projektu.

# Generator wizualizacji PDF faktur KSeF (`ksef-pdf.exe`, tylko serwer)

Serwer VATowca może zawierać program `ksef-pdf\ksef-pdf.exe` (ADR-064), zbudowany skryptem
`tools/ksef-pdf/Build-KsefPdf.ps1` z niezmienionych składników. Pełne teksty licencji leżą
obok programu w `ksef-pdf\licenses\` (zbierane przy każdej budowie).

- **ksef-pdf-generator 1.1.48** — Ministerstwo Finansów / CIRF, Copyright (c) 2025 CIRF,
  licencja **MIT**. https://github.com/CIRFMF/ksef-pdf-generator, commit
  `d766b7b79486ed401cd40fac27402ffecd672bd7`. Kod nie został zmieniony.
- **Node.js 26.14.0** (środowisko wbudowane w exe) — licencja **MIT** wraz z licencjami
  składników Node.js (plik `node\LICENSE`).
- **pdfmake 0.3.11** (MIT; wraz z dołączonymi w nim bibliotekami MIT/BSD-3-Clause według
  `bundle-legal-comments.txt`), **xml-js 1.6.11** (MIT), **sax 1.6.0** (Blue Oak Model
  License 1.0.0), **i18next 25.8.4** (MIT).
- **Czcionka Roboto 3.014** (wbudowana przez pdfmake w tworzone PDF) — Copyright 2011
  The Roboto Project Authors, licencja **SIL Open Font License 1.1**
  (`Roboto\OFL.txt`, źródło: https://github.com/googlefonts/roboto-3-classic).
  „Roboto” jest znakiem towarowym Google.
- Nakładka `tools/ksef-pdf/cli.ts` jest częścią VATowca (MIT). Do budowy używany jest
  esbuild 0.28.2 (MIT), który nie trafia do programu.

# Biblioteki interfejsu klienta (Avalonia i zależności)

Klient `Vatowiec.Desktop` używa niezmodyfikowanych pakietów NuGet. Licencje według plików
`.nuspec` i tekstów licencji w pakietach wersji przypiętych w `Directory.Packages.props`
(sprawdzone 2026-12-12; wersji nie zmieniano).

- **Figtree** (krój pisma programu; pliki `src/Desktop/Assets/Fonts/Figtree-*.ttf` bez zmian) —
  Copyright 2022 The Figtree Project Authors, licencja **SIL Open Font License 1.1**:
  [Figtree/OFL.txt](Figtree/OFL.txt). Źródło: https://github.com/erikdkennedy/figtree
- **Avalonia 12.1.4** (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent` i pakiety
  zależne: `Avalonia.Skia`, `Avalonia.HarfBuzz`, `Avalonia.Win32`, `Avalonia.X11`,
  `Avalonia.Native`, `Avalonia.FreeDesktop`, `Avalonia.FreeDesktop.AtSpi`,
  `Avalonia.Remote.Protocol`; `Avalonia.BuildServices 11.3.2` tylko przy budowaniu) —
  The AvaloniaUI Project, licencja **MIT**: [Avalonia/LICENSE.txt](Avalonia/LICENSE.txt).
  https://github.com/AvaloniaUI/Avalonia
- **MicroCom.Runtime 0.11.6** — Nikita Tsukanov, licencja **MIT**:
  [MicroCom/LICENSE.txt](MicroCom/LICENSE.txt).
- **Tmds.DBus.Protocol 0.94.1** — Tom Deseyn i współautorzy, licencja **MIT**:
  [Tmds.DBus/LICENSE.txt](Tmds.DBus/LICENSE.txt).
- **SkiaSharp 3.119.4** i **HarfBuzzSharp 8.3.1.3** (z pakietami `NativeAssets` dla systemów)
  — Xamarin, Inc. / Microsoft Corporation, licencja **MIT** (oba pakiety mają ten sam tekst):
  [SkiaSharp/LICENSE.txt](SkiaSharp/LICENSE.txt). Biblioteki natywne `libSkiaSharp`
  i `libHarfBuzzSharp` zawierają składniki innych projektów (m.in. Skia, HarfBuzz, FreeType,
  libpng, zlib, libjpeg-turbo, libwebp, Expat) na licencjach wymienionych w pliku
  dostarczonym w pakietach `NativeAssets`:
  [SkiaSharp/THIRD-PARTY-NOTICES.txt](SkiaSharp/THIRD-PARTY-NOTICES.txt)
  (ten sam plik w SkiaSharp i HarfBuzzSharp). https://github.com/mono/SkiaSharp
- **Avalonia.Angle.Windows.Natives 2.1.27548.20260419** (`av_libglesv2.dll`, ANGLE —
  OpenGL ES na Direct3D w Windows) — licencja **BSD-3-Clause** projektu ANGLE, pełny tekst
  w [ANGLE/LICENSE.txt](ANGLE/LICENSE.txt):

```text
Copyright 2018 The ANGLE Project Authors.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

    Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.

    Redistributions in binary form must reproduce the above
    copyright notice, this list of conditions and the following
    disclaimer in the documentation and/or other materials provided
    with the distribution.

    Neither the name of TransGaming Inc., Google Inc., 3DLabs Inc.
    Ltd., nor the names of their contributors may be used to endorse
    or promote products derived from this software without specific
    prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS
FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN
ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.
```

Teksty licencji Avalonii, MicroCom, Tmds.DBus, SkiaSharp (z plikiem informacji o składnikach bibliotek
natywnych) i ANGLE są kopiowane do klienta (`Directory.Build.targets`) i widoczne w POMOC → Licencje
(decyzja właściciela 2026-12-12).

# Pakiety Microsoft (.NET, ASP.NET Core, EF Core, SQL Server)

Serwer (API i usługa Operations) i narzędzia używają niezmodyfikowanych pakietów Microsoft.
Pakiety wskazane bezpośrednio w `Directory.Packages.props` (wersje 10.0.16):
`Microsoft.AspNetCore.OpenApi`, `Microsoft.AspNetCore.Identity.EntityFrameworkCore`,
`Microsoft.EntityFrameworkCore.SqlServer`, `Microsoft.EntityFrameworkCore.Design` (tylko przy
budowaniu), `Microsoft.Extensions.Hosting.WindowsServices`, `System.Security.Cryptography.Pkcs`,
`System.Security.Cryptography.Xml`, oraz `Microsoft.Data.SqlClient 7.1.2` (ADR-077), a także
pakiety zależne: `Microsoft.Data.SqlClient.Extensions.Abstractions 7.1.2`,
`Microsoft.Data.SqlClient.Internal.Logging 7.1.2`, `Microsoft.SqlServer.Server 1.0.0`,
`Microsoft.OpenApi 2.13.0`, `Microsoft.IdentityModel.* 8.16.0` i
`System.IdentityModel.Tokens.Jwt 8.16.0` (w SqlClient — atestacja enklaw Always Encrypted),
`Microsoft.Bcl.Cryptography 9.0.21`, `System.Configuration.ConfigurationManager 9.0.21`,
`System.Security.Cryptography.ProtectedData 9.0.21` — © Microsoft Corporation, licencja **MIT**
(wyrażenie licencji w `.nuspec` każdego pakietu).
Teksty licencji MIT repozytoriów źródłowych (dotnet, SqlClient, IdentityModel, OpenAPI.NET)
zebrano wcześniej dla instalatora Personal — dla wcześniejszych wersji pakietów, z commitami
w `sources.json` — w [Personal/](Personal/).

Od ADR-077 (SqlClient 7.1.x) programy **nie zawierają** pakietów uwierzytelniania Microsoft
Entra ID: `Azure.Core`, `Azure.Identity`, `System.ClientModel`, `Microsoft.Identity.Client`
(z `Broker` i `Extensions.Msal`) ani `Microsoft.Identity.Client.NativeInterop`
(`msalruntime.dll`), której warunki zabraniały rozpowszechniania. Nie dodawaj pakietu
`Microsoft.Data.SqlClient.Extensions.Azure` bez decyzji właściciela i ponownej analizy licencji.

Jeden pakiet zależny `Microsoft.Data.SqlClient` ma **własne warunki licencyjne Microsoft
(nie MIT)**, dołączone do pakietu:

- **Microsoft.Data.SqlClient.SNI.runtime 7.1.2** (`Microsoft.Data.SqlClient.SNI.dll`, tylko
  Windows) — „Microsoft Software License Terms — Microsoft.Data.SqlClient.SNI Library”:
  [Microsoft.Data.SqlClient.SNI/LICENSE.txt](Microsoft.Data.SqlClient.SNI/LICENSE.txt)
  (tekst jak w wersji 6.0.3). Biblioteka jest „Distributable Code” (pkt 3): wolno ją
  rozpowszechniać w postaci wynikowej **jako część aplikacji, nie osobno**. Rozpowszechniający
  musi: objąć dystrybutorów i użytkowników końcowych warunkami chroniącymi bibliotekę co
  najmniej tak jak ta licencja, zwolnić Microsoft z odpowiedzialności za roszczenia związane
  z dystrybucją lub użyciem aplikacji (poza roszczeniami dotyczącymi wyłącznie samej
  niezmienionej biblioteki), nie używać znaków towarowych Microsoft w nazwie ani w sposób
  sugerujący poparcie Microsoft, nie usuwać informacji Microsoft. Licencja MIT VATowca obejmuje
  tylko kod VATowca; ta biblioteka zachowuje warunki Microsoft. Tekst licencji jest kopiowany
  do `licenses/` w wyniku budowania i publikacji API i usługi Operations
  (`Directory.Build.targets`); przyszły instalator serwera musi go zawierać i wskazać.

Testy (`Microsoft.NET.Test.Sdk`, `Microsoft.AspNetCore.Mvc.Testing`, xUnit, `Avalonia.Headless`)
nie trafiają do programów.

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

# Net.Codecrete.QrCodeGenerator

Klient VATowca rysuje kod QR przelewu podatkowego (ADR-101) niezmodyfikowanym pakietem NuGet
**Net.Codecrete.QrCodeGenerator 3.2.1**. Copyright (c) Manuel Bleichenbacher. Licencja **MIT**:
[QrCodeGenerator/LICENSE.txt](QrCodeGenerator/LICENSE.txt).

- Pakiet: https://www.nuget.org/packages/Net.Codecrete.QrCodeGenerator/3.2.1
- Źródło: https://github.com/manuelbl/QrCodeGenerator, commit `6d9546ee4c8fd514e9aa4a5a65ea7133ab9c19e4`

# PuppeteerSharp i biblioteki zależne

Klient VATowca zapisuje wydruki do PDF (ADR-111), sterując przeglądarką Microsoft Edge albo Google Chrome zainstalowaną
w systemie. Używa niezmodyfikowanych pakietów NuGet na licencji **MIT**: [PuppeteerSharp/LICENSE.txt](PuppeteerSharp/LICENSE.txt).
Przeglądarki nie dołącza.

- **PuppeteerSharp 26.3.0**: https://github.com/hardkoded/puppeteer-sharp, commit `de4284b467eea8585d15782db3bf51d3f975e44d`
- **ReactiveExtensionsSharp 0.3.0**: https://github.com/hardkoded/ReactiveExtensions-Sharp, commit `787712268f4bedf5945d43082d450042be275bce`
- **WebDriverBiDi 0.0.61**: https://github.com/webdriverbidi-net/webdriverbidi-net, commit `2225bef98a499d9564f71c66ba70cf8e8a13902f`
- **Microsoft.IO.RecyclableMemoryStream 4.0.1**: https://github.com/Microsoft/Microsoft.IO.RecyclableMemoryStream, commit `e4f9a2594930e2fdc877d20e9e81c2caf60706f3`

# eLiczydło (przejęte rozwiązania)

Część rozwiązań VATowca powstała na podstawie otwartego programu **eLiczydło**, licencja **MIT**,
Copyright (c) 2026 autorzy eLiczydła: [eLiczydlo/LICENSE.txt](eLiczydlo/LICENSE.txt).

- Źródło: https://github.com/maciejdrazkowski/eliczydlo, commit `786310fa741796488ea1c00355f3c77f9773e8c2`
- Przejęto: listę źródeł i sposób odczytu stron MF w czujce przepisów (`tools/watch`, ADR-098); zestawienie
  terminów i świąt oraz zasady pliku ICS w kalendarzu terminów podatkowych (ADR-100); budowę numeru
  mikrorachunku, tytuły przelewów i treść kodu QR (ADR-101); zestawienie przyczyn różnic między
  przychodem a sprzedażą w JPK_V7 (ADR-102); kopie schematów załączników do zeznań PIT
  Ministerstwa Finansów (`Schemas/PIT`, ADR-103).
  Kod napisano od nowa; tekst licencji dołączamy zgodnie z jej warunkami.
