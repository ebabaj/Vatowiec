# Kartoteka kontrahentów — tylko świadomie zapisani (grudzień 2026)

Status: **WDROŻONE 2026-12-05** — [ADR-058](adr/ADR-058-kartoteka-kontrahentow-z-kodem.md). Rozpoczęto: 2026-12-05.
Osobny etap wdrożenia i osobny commit — po wdrożeniu
[poprawek interfejsu](ui-poprawki-2026-12.md) (punkty 1–4).

## Założenia

- **Założenie właściciela:** dane kontrahenta można dziś zawsze pobrać aktualne z publicznych
  rejestrów, więc kartoteka nie ma być „śmietnikiem” wszystkich kontrahentów z dokumentów.
- **Baza SQL** nadal zapisuje każdego kontrahenta z każdego dokumentu (komplet danych dokumentu
  i historia nazw/adresów na dzień dokumentu — ADR-050 bez zmian).
- **Kartoteka (widok)** pokazuje tylko aktualne dane i tylko kontrahentów, których użytkownik
  świadomie zapisał do kartoteki. Przykład: zakup na Allegro od xyz sp. z o.o. — kontrahent
  zapisany w bazie przy dokumencie, ale niewidoczny w kartotece.
- **Kod kontrahenta** ma być nazwą skróconą nadawaną świadomie przez użytkownika.
  Obecnie import wpisuje do kodu `PL`+NIP.
- **Dodawanie (Nowy):** użytkownik wpisuje NIP → program szuka w bazie firmy; jeśli znajdzie,
  wypełnia formularz znanymi danymi, sprawdza w GUS i proponuje zmiany; jeśli nie znajdzie —
  od razu pobiera z GUS.
- **Obecny problem:** żeby dodać kontrahenta, trzeba najpierw wpisać kod i nazwę, potem NIP,
  i dopiero wtedy można pobrać dane z GUS.

## Ustalenia (2026-12-05)

1. **Widoczność w kartotece = niepusty kod.** Kontrahent z kodem jest w kartotece, bez kodu —
   tylko w bazie (przy dokumentach). Bez osobnego znacznika „w kartotece”.
2. **Kod** jest opcjonalny, nadaje go wyłącznie użytkownik; wpisany musi być unikalny.
   Import i dokumenty nie nadają kodu. **Kody `PL`+NIP nadane automatycznie przez import
   wyczyścić** (migracja: tylko kody równe kraj+NIP nadane przez import).
3. **Kontrahentów spoza kartoteki można znaleźć:** autofiltr kartoteki ma opcję „pokaż także
   spoza kartoteki”; NIP wpisany przy „Nowy” przeszukuje wszystkich kontrahentów w bazie.
4. **„Nowy” zaczyna się od NIP** — jedyne wymagane pole na start; nazwa, adres, REGON
   z bazy albo z GUS. Numer VAT UE → VIES zamiast GUS. Bez NIP (np. osoba prywatna) —
   ręcznie, z nazwą.
5. **„Zapisz dane kontrahenta”** (nadanie kodu) dostępne także z dokumentu, przy stronie
   dokumentu (sprzedawca, nabywca…).

## Docelowy wygląd karty (właściciel, 2026-12-12)

Właściciel pokazał makietę karty kontrahenta (zrzut ekranu z danymi przykładowymi, poza repozytorium) i polecił:
„Właśnie tak powinna wyglądać karta.” Makieta jest wzorem do wdrożenia w osobnym kroku — **jeszcze nie wdrożona**;
wydzielenie modelu karty (stabilizacja 3, §12 krok 10) wyglądu nie zmieniało.

Elementy makiety:

- nagłówek: nazwa kontrahenta z plakietką kodu; pod nią wiersze Dane / Numery / Adres (jak dziś w podglądzie);
- zielony panel „Wynik sprawdzenia w rejestrach — {data}” z podsumowaniem biała lista MF / GUS / VIES;
- zakładki: Adresy, Kontakty, Rachunki, Historia nazwy, Warunki płatności, Weryfikacje, Historia zmian;
- Historia nazwy z kolumną „Na dokumentach” (liczba dokumentów) i uwagą, że dokument pokazuje nazwę i adres
  obowiązujące w dniu wystawienia;
- kolumna działań po prawej: Edytuj, Sprawdź w GUS, Sprawdź na białej liście MF, Sprawdź w VIES, Sprawdź w DataPort,
  Zamknij.

Różnice względem programu (stan 2026-12-12): brak panelu podsumowania rejestrów; zakładki nazywają się „Rachunki
bankowe” i „Finansowe”, w innej kolejności, bez „Historii zmian” (audyt zmian kartoteki nie ma dziś ekranu); historia
nazwy nie pokazuje liczby dokumentów; działania rejestrów mają inne nazwy i podział (np. „Pobierz z GUS”, „Podatnik
VAT (MF)”, „Status VAT (WL2)”). Zakres, który z tych różnic zmienia działanie (podsumowanie rejestrów, liczby
dokumentów, ekran historii zmian), wymaga ustaleń z właścicielem przed wdrożeniem.
