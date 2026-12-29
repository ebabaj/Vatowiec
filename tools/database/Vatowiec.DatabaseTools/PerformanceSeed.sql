-- Fikcyjna firma pomiarowa (docs/wydajnosc.md): @n dokumentów jednego roku, zawsze te same dane dla tej samej liczby.
-- Uruchamia wyłącznie DatabaseTools w pustej bazie Vatowiec_Wydajnosc_*; numery podatkowe zaczynają się od 000 (nie istnieją).
SET NOCOUNT ON; SET XACT_ABORT ON;
DECLARE @now datetimeoffset = '2026-12-01T08:00:00+00:00', @first date = '2026-01-01';
DECLARE @contractors int = CASE WHEN @n / 20 < 50 THEN 50 WHEN @n / 20 > 2000 THEN 2000 ELSE @n / 20 END;
BEGIN TRANSACTION;

INSERT core.TaxYearSettings (Year, FromMonth, IncomeTaxForm, AdvancePayments, VatStatus, CreatedAtUtc, UpdatedAtUtc) VALUES (2026, 1, 'Scale', 'Monthly', 'Active', @now, @now);
UPDATE core.Contractors SET TaxId = N'0000000000' WHERE Id = 0;
INSERT core.ContractorAddresses (ContractorId, AddressTypeId, Street, BuildingNo, PostalCode, City, CountryCode, IsDefault, IsActive) VALUES (0, 1, N'Pomiarowa', N'1', N'00-001', N'Przykładowo', 'PL', 1, 1);

-- Kontrahenci: co trzeci w kartotece (z kodem), nazwa w historii nazw, dwa adresy (zmiana w połowie roku).
SET IDENTITY_INSERT core.Contractors ON;
INSERT core.Contractors (Id, Code, CountryCode, TaxId, IsActive, CreatedAtUtc, UpdatedAtUtc)
SELECT c.value, CASE WHEN c.value % 3 = 0 THEN CONCAT(N'KONTR', c.value) END, 'PL', CONCAT(N'000', RIGHT(CONCAT('0000000', c.value), 7)), 1, @now, @now FROM GENERATE_SERIES(1, @contractors) c;
SET IDENTITY_INSERT core.Contractors OFF;
INSERT core.ContractorNames (ContractorId, ValidFrom, Name, CreatedAtUtc, UpdatedAtUtc)
SELECT c.value, '1900-01-01', CONCAT(CHOOSE(c.value % 7 + 1, N'Hurtownia', N'Zakład usługowy', N'Sklep', N'Biuro', N'Warsztat', N'Drukarnia', N'Piekarnia'), N' Fikcyjna ', c.value), @now, @now FROM GENERATE_SERIES(1, @contractors) c;
INSERT core.ContractorAddresses (ContractorId, AddressTypeId, Street, BuildingNo, PostalCode, City, CountryCode, IsDefault, IsActive, ValidFrom)
SELECT c.value, 1, CONCAT(N'Zmyślona ', v.value), CONVERT(nvarchar(10), c.value % 200 + 1), N'00-0' + CONVERT(nvarchar(2), c.value % 90 + 10), CHOOSE(c.value % 5 + 1, N'Przykładowo', N'Nibylandia', N'Zmyślin', N'Fikcjowo', N'Próbno'), 'PL',
       v.value, 1, CASE v.value WHEN 1 THEN CONVERT(date, '2026-07-01') END
FROM GENERATE_SERIES(1, @contractors) c CROSS JOIN GENERATE_SERIES(0, 1) v;

-- Dokumenty: 60% sprzedaży, 40% zakupu, równo przez cały rok; co dziesiąty czeka na ujęcie w ewidencjach, a połowa z nich nie ma kategorii księgowej.
SELECT n = s.value, purchase = CONVERT(bit, CASE WHEN s.value % 5 < 2 THEN 1 ELSE 0 END), open_ = CONVERT(bit, CASE WHEN s.value % 20 IN (3, 10) THEN 1 ELSE 0 END),
       contractor = CONVERT(int, 1 + CONVERT(bigint, s.value) * 7919 % @contractors), issued = DATEADD(day, CONVERT(int, CONVERT(bigint, s.value - 1) * 365 / @n), @first), lines = 1 + s.value % 5
INTO #d FROM GENERATE_SERIES(1, @n) s;
CREATE UNIQUE CLUSTERED INDEX d ON #d (n);
SELECT d.n, line = l.value, rate = CASE WHEN (d.n + l.value) % 4 = 0 THEN 3 ELSE 1 END,
       net = CONVERT(decimal(18, 2), 10 + (CONVERT(bigint, d.n) * 3719 + l.value * 1013) % 200000 / 100.0)
INTO #l FROM #d d CROSS APPLY GENERATE_SERIES(1, d.lines) l;
ALTER TABLE #l ADD vat AS CONVERT(decimal(18, 2), ROUND(net * CASE rate WHEN 1 THEN 0.23 ELSE 0.08 END, 2)) PERSISTED;
SELECT n, rate, net = SUM(net), vat = SUM(vat) INTO #s FROM #l GROUP BY n, rate;
SELECT n, net = SUM(net), vat = SUM(vat) INTO #t FROM #s GROUP BY n;

SET IDENTITY_INSERT doc.Documents ON;
INSERT doc.Documents (Id, DocumentKindId, CurrencyCode, AuthorContractorId, IssueDate, SaleDate, ReceivedDate, Number, InternalNumber, TotalAmount, CreatedAtUtc, UpdatedAtUtc)
SELECT d.n, IIF(d.purchase = 1, 8, 1), 'PLN', IIF(d.purchase = 1, d.contractor, 0), d.issued, d.issued, IIF(d.purchase = 1, d.issued, NULL),
       CONCAT(IIF(d.purchase = 1, N'Z', N'FS'), N'/', d.n, N'/2026'), CONCAT(N'EW/', d.n), t.net + t.vat, @now, @now
FROM #d d JOIN #t t ON t.n = d.n ORDER BY d.n;
SET IDENTITY_INSERT doc.Documents OFF;
INSERT doc.DocumentParties (DocumentId, PartyRoleId, ContractorId)
SELECT d.n, r.value, IIF(r.value = IIF(d.purchase = 1, 1, 2), d.contractor, 0) FROM #d d CROSS JOIN GENERATE_SERIES(1, 2) r ORDER BY d.n, r.value;
INSERT doc.DocumentLines (DocumentId, LineNumber, Name, Unit, Quantity, UnitPriceNet, VatCategoryId, VatRateId, AccountingCategoryId, NetAmount, VatAmount)
SELECT l.n, l.line, CONCAT(CHOOSE(l.line, N'Usługa', N'Materiał', N'Towar', N'Montaż', N'Transport'), N' fikcyjny ', l.n % 97), N'szt.', 1, l.net, 1, l.rate,
       CASE WHEN l.n % 40 IN (3, 10) THEN NULL WHEN d.purchase = 0 THEN 1 WHEN d.n % 2 = 0 THEN 3 ELSE 6 END, l.net, l.vat
FROM #l l JOIN #d d ON d.n = l.n ORDER BY l.n, l.line;
INSERT doc.DocumentVatSummaries (DocumentId, VatCategoryId, VatRateId, NetAmount, VatAmount) SELECT n, 1, rate, net, vat FROM #s ORDER BY n, rate;
INSERT doc.DocumentPayments (DocumentId, PaymentKind, Date, Amount, PaymentMethodCode)
SELECT d.n, p.kind, DATEADD(day, p.days, d.issued), IIF(p.kind = 'PAID', t.net + t.vat, NULL), IIF(d.n % 6 = 0, 'CASH', 'TRANSFER')
FROM #d d JOIN #t t ON t.n = d.n CROSS JOIN (VALUES ('DUE', 14), ('PAID', 10)) p(kind, days) WHERE p.kind = 'DUE' OR d.n % 10 < 7 ORDER BY d.n;

-- Ewidencja VAT i księga ujętych dokumentów, kwoty równe stopce VAT.
SET IDENTITY_INSERT doc.VatRegisterEntries ON;
INSERT doc.VatRegisterEntries (Id, DocumentId, Register, Period, VatRegisterId, EventKind, ExportToJpk, IssueDate, SaleDate, ReceivedDate, DeductionPercent, CreatedAtUtc, UpdatedAtUtc)
SELECT n, n, IIF(purchase = 1, 'Purchase', 'Sale'), YEAR(issued) * 100 + MONTH(issued), IIF(purchase = 1, 2, 1), 'Regular', 1, issued, issued, IIF(purchase = 1, issued, NULL), IIF(purchase = 1, 100, NULL), @now, @now
FROM #d d WHERE open_ = 0 ORDER BY d.n;
SET IDENTITY_INSERT doc.VatRegisterEntries OFF;
INSERT doc.VatRegisterEntryBases (EntryId, VatCategoryId, VatRateId, NetAmount, VatAmount)
SELECT s.n, 1, s.rate, s.net, s.vat FROM #s s JOIN #d d ON d.n = s.n WHERE d.open_ = 0 ORDER BY s.n, s.rate;
INSERT doc.VatRegisterAmounts (EntryId, Field, Amount)
SELECT s.n, IIF(s.rate = 1, f.normal, f.reduced), IIF(f.vat = 1, s.vat, s.net) FROM #s s JOIN #d d ON d.n = s.n AND d.open_ = 0 AND d.purchase = 0
CROSS JOIN (VALUES ('K_19', 'K_17', 0), ('K_20', 'K_18', 1)) f(normal, reduced, vat) ORDER BY s.n;
INSERT doc.VatRegisterAmounts (EntryId, Field, Amount)
SELECT d.n, f.field, IIF(f.vat = 1, t.vat, t.net) FROM #t t JOIN #d d ON d.n = t.n AND d.open_ = 0 AND d.purchase = 1 CROSS JOIN (VALUES ('K_42', 0), ('K_43', 1)) f(field, vat) ORDER BY d.n;
INSERT doc.VatRegisterMarkers (EntryId, Code) SELECT n, 'GTU_12' FROM #d WHERE open_ = 0 AND purchase = 0 AND n % 4 = 1;
INSERT doc.KpirEntries (DocumentId, Period, EventDate, EntryKind, ProofNumber, CounterpartyCountryCode, CounterpartyTaxId, CounterpartyName, CounterpartyAddress, Description, SalesRevenue, PurchaseGoods, OtherExpenses, CreatedAtUtc, UpdatedAtUtc)
SELECT d.n, YEAR(d.issued) * 100 + MONTH(d.issued), d.issued, 'Regular', CONCAT(IIF(d.purchase = 1, N'Z', N'FS'), N'/', d.n, N'/2026'), 'PL', CONCAT(N'000', RIGHT(CONCAT('0000000', d.contractor), 7)), c.Name,
       CONCAT(N'Zmyślona 1, ', d.contractor % 200 + 1), IIF(d.purchase = 1, N'Zakup', N'Sprzedaż'), IIF(d.purchase = 0, t.net, NULL), IIF(d.purchase = 1 AND d.n % 2 = 0, t.net, NULL), IIF(d.purchase = 1 AND d.n % 2 = 1, t.net, NULL), @now, @now
FROM #d d JOIN #t t ON t.n = d.n JOIN core.ContractorNames c ON c.ContractorId = d.contractor WHERE d.open_ = 0 ORDER BY d.n;
COMMIT;
EXEC sys.sp_updatestats;
