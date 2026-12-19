# Import ze starego VATowca

Ekran: **IMPORTY → Import ze starego VATowca**. Potrzebne są prawa do edycji dokumentów i kontrahentów. Decyzje i szczegóły techniczne:
[ADR-080](adr/ADR-080-import-danych-ze-starego-vatowca.md).

Stary program i jego pliki zostają bez zmian. Vatowiec czyta tylko dane księgowe. Plików kadrowo-płacowych nie wysyła z komputera.

## 1. Przygotowanie

1. Załóż firmę w Vatowcu i wpisz jej NIP na karcie własnej firmy. Bez NIP program nie sprawdzi, czy to dane tej firmy.
2. Najlepiej zamknij stary program na czas odczytu.

## 2. Rozpoznanie danych

1. Kliknij **Wskaż katalog…** i wybierz katalog jednej firmy starego programu — ten, w którym są pliki `KD.DBF`, `RV.DBF` i `DK.DBF`.
2. Program pokaże, co jest w danych:
   - **Uwagi** — „wstrzymuje” nie pozwala przyjąć danych, „do sprawdzenia” nie wstrzymuje, „informacja” niczego nie wymaga;
   - **Lata** — liczba dokumentów i forma opodatkowania w każdym roku;
   - **Pliki** — odczytane tabele, liczba rekordów i rekordy pominięte (usunięte w starym programie i wiersze sum).

Na tym etapie nic nie jest zapisane.

## 3. Przyjęcie danych

**Przyjmij dane** zapisuje kopię plików w bazie plików firmy. Dokumentów ani kontrahentów jeszcze nie przenosi. Przyjęte dane są na liście **Dane** u góry ekranu.
Gdy w starym programie coś dopiszesz albo poprawisz, wskaż katalog jeszcze raz i przyjmij nową kopię.
