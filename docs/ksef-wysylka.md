# Wysyłanie faktur do KSeF

Program może wysyłać do KSeF Twoje faktury sprzedaży. Na początku ta możliwość jest wyłączona w każdej firmie.

## Włączenie

1. Otwórz **Ustawienia firmy → Integracje zewnętrzne → KSeF**.
2. Wczytaj certyfikat KSeF typu „Uwierzytelnienie” (plik `.p12` albo `.crt` i `.key`). Właściciel certyfikatu musi mieć
   w KSeF uprawnienie do wystawiania faktur firmy. Token z takim uprawnieniem też działa, ale krócej: nowy najwyżej
   365 dni, a bez wskazania okresu 90 dni. Token utworzony przed 1 stycznia 2027 działa do 30 listopada 2027.
   W tych samych ustawieniach program pokazuje, do kiedy token jest ważny, i ostrzega miesiąc przed końcem.
3. Zaznacz **„Wysyłaj faktury sprzedaży do KSeF z tego programu”** i zapisz ustawienia.

## Wysłanie

1. W **Dokumentach** zaznacz jedną albo kilka faktur sprzedaży i wybierz **„Wyślij do KSeF…”**.
2. Program sprawdzi dane. Przy fakturze, której nie da się wysłać, poda powód — na przykład brak adresu.
3. Naciśnij **„Wyślij”** i potwierdź. Wysłanej faktury nie można zmienić ani wycofać; błąd poprawia tylko korekta.
4. Wynik zobaczysz w panelu i w kolumnie „Wysyłka do KSeF” (prawy przycisk na nagłówku tabeli → „Kolumny”). Przyjęta
   faktura dostaje numer KSeF, a przycisk **„Zapisz UPO”** zapisuje potwierdzenie w katalogu `Raporty\KSeF` firmy.

Możesz zamknąć panel albo program — wysyłka zleconych faktur trwa dalej, jeśli działa serwer VATowca.

## Gdy coś pójdzie nie tak

- **Odrzucona** — KSeF podał powód. Popraw dokument i wyślij go ponownie.
- **Nie wiadomo, czy KSeF przyjął fakturę** — program sam to sprawdza, zwykle do 10 minut. Nie wysyłaj jej w tym czasie
  inną drogą.
- **Zakończ jako niewysłaną…** — pojawia się po godzinie bez odpowiedzi. Użyj tego dopiero, gdy sprawdzisz w Aplikacji
  Podatnika KSeF, że faktury tam nie ma.

## Próba

Środowisko „Test” służy do prób: faktura nie ma skutków prawnych, a dokument nie dostaje numeru KSeF. Dane z faktury mogą
tam zobaczyć inne osoby, więc użyj wymyślonych danych.
