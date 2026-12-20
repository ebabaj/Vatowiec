**Miejsce w programie:** DOKUMENTY → Księga przychodów i rozchodów, widok „Księga”

**Formularz otwarto przez:** przycisk przy komunikacie o błędzie

| Program | Serwer | Schemat | Kod błędu |
| --- | --- | --- | --- |
| 0.1.3 (44626b6, development) | 0.1.3 (44626b6) | 3 | database_timeout |

### Opis problemu

```text
Po wybraniu „Zapisz” pojawia się błąd.
Dotyczy dokumentu dla NIP [numer].
```

### Kroki prowadzące do błędu

```text
1. Otwórz księgę.
2. Dodaj wpis ręczny.
3. Wybierz „Zapisz”.
```

### Oczekiwane działanie

```text
Wpis pojawia się na liście.
```

### Treść komunikatu

```text
Baza danych nie odpowiedziała w oczekiwanym czasie.
```

### Stos wywołań programu

```text
Vatowiec.Desktop.Services.VatowiecApiClient.EnsureSuccess (src/Desktop/Services/VatowiecApiClient.cs:1150)
```

### Stos wywołań serwera

```text
Microsoft.Data.SqlClient.SqlConnection.OnError
Vatowiec.Core.Infrastructure.Documents.KpirEntryService.Save (src/Modules/Core/Infrastructure/Documents/KpirEntryService.cs:120)
Vatowiec.Api.Endpoints.KpirEndpoints.MapKpir (lambda) (src/Server/Api/Endpoints/KpirEndpoints.cs:45)
```

### Dane dla narzędzi

```json
{"schema":"vatowiec-report/1","fingerprint":"fc4b2e6299ce5ffb","client":{"version":"0.1.3","commit":"44626b6a1b2c3d4e5f60718293a4b5c6d7e8f901","build":"development"},"server":{"version":"0.1.3","commit":"44626b6a1b2c3d4e5f60718293a4b5c6d7e8f901","build":"release","source":"current"},"database":{"schema":3,"systemMigration":"20261219120000_JpkDefinitionsAdr089","companyMigration":"20261220080000_LegacyImportAdr080"},"system":{"os":"Microsoft Windows 10.0.26300","architecture":"X64","runtime":".NET 10.0.1"},"screen":"Kpir","openedFrom":"message","error":{"occurredAtUtc":"2026-12-20T14:05:09Z","code":"database_timeout","httpStatus":503,"sqlNumber":-2,"operation":"POST /api/v1/companies/{companyId}/kpir","correlationId":"0HNABCDEFGH12:00000007","exceptionTypes":["Microsoft.EntityFrameworkCore.DbUpdateException","Microsoft.Data.SqlClient.SqlException"]}}
```

<!-- vatowiec-report/1 id=00000000-0000-4000-8000-000000000002 -->
