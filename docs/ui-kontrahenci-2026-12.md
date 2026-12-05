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
