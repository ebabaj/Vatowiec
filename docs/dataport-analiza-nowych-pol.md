# Analiza nowych pól odpowiedzi DataPort

Data analizy: 2026-12-04.

DataPort poinformował o dodaniu opcjonalnych pól `wojewodztwo` i `powiat`
do odpowiedzi `format=full` endpointu `/api/v1/company/{nip}`. Według
przekazanego komunikatu pola pojawiają się tylko wtedy, gdy GUS zwróci dane;
format domyślny `simple` oraz adres endpointu pozostają bez zmian.

Zmiana daje Vatowcowi niewielką, konkretną korzyść: możliwość uzupełniania
województwa w adresie kontrahenta bez ręcznego wpisywania i bez dodatkowego
zapytania do DataPort. Wymaga to rozszerzenia integracji po naszej stronie.
Obecnie oba nowe pola są pomijane, a dotychczasowe pobieranie działa dalej.

## Obecna integracja

- [DataPortClient](../src/Modules/Core/Infrastructure/Registries/DataPortClient.cs)
  już wysyła żądanie z `?format=full`. Odczytuje konkretne pola JSON po nazwach,
  więc dodatkowe pola i ich kolejność nie zakłócają dotychczasowego mapowania.
- [RegistryData](../src/SharedContracts/VerificationContracts.cs) nie zawiera
  województwa ani powiatu. Nowe wartości nie trafiają do podglądu ani historii
  pobrania. Historia przechowuje uporządkowany wynik adaptera, bez całej
  odpowiedzi dostawcy.
- [Przenoszenie danych do szkicu](../src/Desktop/ViewModels/ContractorCardViewModel.Verifications.cs)
  obejmuje wybrane pola nazwy i adresu, ale nie województwo ani powiat.
  Zapis wymaga osobnego działania użytkownika; pobranie nie nadpisuje
  istniejących adresów.

## Korzyść z poszczególnych pól

**Województwo:** adres kontrahenta ma już opcjonalne pole `Region`, widoczne
w formularzu jako „Województwo/region”. Można do niego przenosić
`wojewodztwo` po wyborze użytkownika. Nie wymaga to migracji bazy danych.
Potrzebne są rozszerzenie kontraktu wyniku, mapowanie w adapterze, podgląd
oraz wybór pola przy przenoszeniu do szkicu. Brak wartości w odpowiedzi
powinien pozostać dopuszczalny.

**Powiat:** w obecnym modelu adresu nie ma osobnego pola ani funkcji, która
wykorzystuje tę informację. Sam podgląd wymagałby rozszerzenia kontraktu
wyniku i interfejsu, a trwały zapis w kartotece także zmiany modelu,
migracji i obsługi edycji. Obecne zastosowania nie uzasadniają tego zakresu.

## Rekomendacja

Wykorzystać województwo przy najbliższej drobnej aktualizacji integracji,
z zachowaniem wyboru użytkownika i zwykłego zapisu szkicu adresu.
Powiat na razie pominąć. Pilna poprawka zgodności z API nie jest potrzebna.

Analiza opiera się na kodzie repozytorium i komunikacie dostawcy przekazanym
przez właściciela. Nie zmieniano implementacji i nie wykonywano rzeczywistych
wywołań DataPort. Opis obecnej integracji i jej zasad:
[docs/dataport.md](dataport.md) oraz
[ADR-022](adr/ADR-022-dataport-i-sekrety-firmy.md).
